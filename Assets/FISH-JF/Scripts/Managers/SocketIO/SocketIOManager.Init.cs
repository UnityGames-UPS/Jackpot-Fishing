using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json.Linq;

// game:init, room join, weapons from init, balance sync, and players joining or leaving.
internal partial class SocketIOManager
{
  // Broadcast to the room on every join (ours and other players'). game:init also carries roomId.
  private void OnRoomJoined(JObject payload)
  {
    string roomId = payload.Value<string>("roomId");
    string userId = payload.Value<string>("userId");
    bool own = string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(UserId) || userId == UserId;
    if (own && !string.IsNullOrEmpty(roomId))
      RoomId = roomId;
  }

  private void OnInit(JObject payload)
  {
    var init = payload.ToObject<MLFGInitData>();
    if (init != null)
      ApplyInit(init, "Init", inboundJson);
  }

  // game:init, or a JOIN_LEVEL_ACK (which carries the same full snapshot of the new room).
  private void ApplyInit(MLFGInitData init, string source, string json)
  {
    if (!string.IsNullOrEmpty(init.roomId))
      RoomId = init.roomId;
    UserId = init.player?.userId;
    SeatIndex = init.seatIndex;
    seats = init.gameData?.seats;
    // Before the seats and fish are placed: they map through the playfield width.
    var mapBounds = init.gameData?.mapBounds;
    if (mapBounds != null && mapBounds.width > 0f)
    {
      OrientationChange.Instance?.SetPlayfieldWidth(mapBounds.width);
      if (mapBounds.height > 0f && !Mathf.Approximately(mapBounds.height, Playfield.Height))
        GameLog.Warn(LogCategory.Socket, $"mapBounds height {mapBounds.height} differs from the client's {Playfield.Height}; only the width is applied");
    }
    defaultMaxBounces = init.gameData?.maxBulletBounces ?? 3;
    ApplyWeapons(init.gameData);
    var torpedoIneligible = Weapon(MLFGWeaponIds.Torpedo)?.ineligibleFishes;
    TorpedoIneligibleFishes = torpedoIneligible != null
      ? new HashSet<string>(torpedoIneligible)
      : new HashSet<string>(DefaultTorpedoIneligibleFishes);
    float freezeCost = init.gameData?.capabilities?.freeze?.cost ?? 0f;
    FreezeCost = freezeCost > 0f ? freezeCost : DefaultFreezeCost;
    double freezeDuration = init.gameData?.capabilities?.freeze?.durationMs ?? 0;
    FreezeDurationMs = freezeDuration > 0 ? freezeDuration : DefaultFreezeDurationMs;
    ApplyInitEnergy(init);

    bets = init.gameData?.bets != null && init.gameData.bets.Count > 0
      ? init.gameData.bets
      : new List<float> { 1f };

    BetBalanceManager.Instance.ResetBalance(init.player?.balance ?? 0);
    BetBalanceManager.Instance.ResetBet(); // each hall has its own bet list
    FishTideManager.Instance.Hide(); // new room: drop a tide from the old one
    FishTideManager.Instance.ResetShotHold();
    EnergyBoostManager.Instance.CancelDischarge();
    FreezeManager.Instance.RefreshCost();
    PaytableManager.Instance.ApplyPaytable(init.gameData, init.halls);
    FishManager.Instance.ApplyFishPayouts(init.gameData?.fishes);
    AutoFishManager.Instance?.ApplyFishPayouts(init.gameData?.fishes);
    EnergyBoostManager.Instance.OnEnergyChanged();
    var jackpotConfig = init.JackpotConfig;
    JackpotManager.Instance.ApplyInit(jackpotConfig, init.jackpotPools);
    // A wheel open in the old room is gone: the server would reject its spin.
    ResetJackpotWheel();
    GunManager.Instance?.SetupSeats(seats, SeatIndex, init.players, init.roomSeats, UserId, init.player?.username);

    // A re-init (reconnect) starts from the server's fish list, not ours.
    var activeFish = init.activeFish;
    var activeFreeze = init.activeFreeze;
    // On a hall switch init comes just before the ack with the new room id: RoomId is still the old
    // room, so our freeze cooldown is left to RestoreFreezeCooldown on the ack.
    bool roomIdPending = pendingJoinLevel != null && string.IsNullOrEmpty(init.roomId);
    RunWhenClockReady(() =>
    {
      FishManager.Instance.ClearAllFish();
      // Before the fish spawn, so they come in frozen. During a freeze the server keeps init's
      // spawnTimes unshifted (anchored to startTime) and shifts them only on unfreeze, like ours.
      FishManager.Instance.ResetRoomFreeze();
      // Init has no userCooldownExpiresAt, and after an extension activatorUserId is the last
      // extender, so our cooldown in this room comes from what we remembered this session.
      // Without that (page reload): if we're the activator, it runs to endTime.
      double cooldown = roomIdPending ? 0 : FreezeManager.Instance.RememberedCooldown(RoomId);
      bool ownFreeze = !roomIdPending && (cooldown > 0 || IsOwnUser(activeFreeze?.activatorUserId));
      if (activeFreeze != null)
        FishManager.Instance.BeginRoomFreeze(activeFreeze, source, ownFreeze, cooldown, joined: true);
      else if (cooldown > 0)
        FreezeManager.Instance.StartOwnCooldown(cooldown);
      if (activeFish != null)
      {
        foreach (var fish in activeFish)
          FishManager.Instance.SpawnFromServer(fish, false);
      }
    });

    GameLog.Info(LogCategory.Socket, WithJson(
      $"{source}: hall {init.currentHall}, room {RoomId}, seat {SeatIndex}, map {Playfield.Width}x{Playfield.Height}{(mapBounds != null ? "" : " (no mapBounds)")}, user {UserId}, players {init.players?.Count ?? 0}, weapon '{NormalWeaponId}', " +
      $"torpedo ineligible [{string.Join(", ", TorpedoIneligibleFishes)}], freeze cost {FreezeCost} active {(activeFreeze != null ? "yes" : "no")}, jackpot config {(jackpotConfig != null ? "yes" : "no")} pools {(init.jackpotPools != null ? "yes" : "no")}, maxBounces {BouncesFor(NormalWeaponId)}, bulletSpeed {BulletSpeedFor(NormalWeaponId)?.ToString() ?? "default"}, " +
      $"fire intervals (with margin) normal {FireIntervalFor(NormalWeaponId, 0f) * 1000f:F0} / torpedo {FireIntervalFor(MLFGWeaponIds.Torpedo, 0f) * 1000f:F0} / laser {FireIntervalFor(MLFGWeaponIds.Laser, 0f) * 1000f:F0} ms, balance {init.player?.balance}, activeFish {activeFish?.Count ?? 0}",
      json));

    IsInitialized = true;
    bool firstInit = !isLoaded;
    isLoaded = true;
    HallSwitcherManager.Instance?.OnInit(init.currentHall, init.halls, init.gameData?.levels);
    AudioController.Instance?.RestartBackground();

    blocker.SetActive(false);
#if UNITY_WEBGL && !UNITY_EDITOR
    if (firstInit) // the host only needs it once, to drop its loader
      jsManager.SendCustomMessage("OnEnter");
#endif
  }

  // JOIN_LEVEL ack: RoomId is the new room now, so show our cooldown there if one is still running.
  private void RestoreFreezeCooldown()
  {
    RunWhenClockReady(() =>
    {
      double cooldown = FreezeManager.Instance.RememberedCooldown(RoomId);
      if (cooldown > 0)
        FreezeManager.Instance.StartOwnCooldown(cooldown);
    });
  }

  private void ApplyWeapons(MLFGGameData gameData)
  {
    weapons = gameData?.weapons;
    if (weapons != null && weapons.Count > 0)
      NormalWeaponId = weapons.ContainsKey("normal") ? "normal" : FirstKey(weapons);

    ApplyGunCost(0, NormalWeaponId);
    ApplyGunCost(1, MLFGWeaponIds.Torpedo);
    ApplyGunCost(2, MLFGWeaponIds.Laser);
  }

  private void ApplyGunCost(int index, string weaponId)
  {
    MLFGWeapon weapon = Weapon(weaponId);
    GunCosts[index] = weapon != null && weapon.cost > 0f ? weapon.cost : DefaultGunCosts[index];
  }

  // How many bounces this client simulates for a weapon's bullet before it counts as a miss.
  internal int BouncesFor(string weaponId) =>
    Weapon(weaponId)?.maxBounces ?? defaultMaxBounces;

  // Null = BulletView's serialized default speed.
  internal float? BulletSpeedFor(string weaponId)
  {
    float? speed = Weapon(weaponId)?.bulletSpeed;
    return speed > 0f ? speed : null;
  }

  // Seconds between shots. The server rejects a FIRE that arrives sooner than fireIntervalMs after
  // the last one, and network jitter can bunch FIREs sent exactly that far apart, so add a margin.
  private const float FireIntervalMargin = 1.1f;

  internal float FireIntervalFor(string weaponId, float fallback)
  {
    float? ms = Weapon(weaponId)?.fireIntervalMs;
    return (ms > 0f ? ms.Value / 1000f : fallback) * FireIntervalMargin;
  }

  private MLFGWeapon Weapon(string weaponId) =>
    weapons != null && !string.IsNullOrEmpty(weaponId) && weapons.TryGetValue(weaponId, out var w) ? w : null;

  private static string FirstKey(Dictionary<string, MLFGWeapon> map)
  {
    foreach (var key in map.Keys)
      return key;
    return "normal";
  }

  private void OnBalanceSync(JObject payload)
  {
    var sync = payload.ToObject<BalanceSyncPayload>();
    if (sync != null)
      BetBalanceManager.Instance.SyncBalance(sync.balance);
  }

  // Our own join is also broadcast; game:init already set up our seat, so skip it.
  private void OnPlayerJoined(JObject payload)
  {
    var joined = payload.ToObject<PlayerSeatPayload>();
    if (joined == null || string.IsNullOrEmpty(joined.userId) || joined.userId == UserId)
      return;

    GameLog.Info(LogCategory.Socket, WithJson($"Player joined: {joined.username} ({joined.userId}) seat {joined.seatIndex}", inboundJson));
    GunManager.Instance?.OccupySeat(joined.userId, joined.username, joined.seatIndex, joined.balance, joined.betIndex);
  }

  private void OnPlayerLeft(JObject payload)
  {
    var left = payload.ToObject<PlayerSeatPayload>();
    if (left == null || string.IsNullOrEmpty(left.userId) || left.userId == UserId)
      return;

    GameLog.Info(LogCategory.Socket, WithJson($"Player left: {left.username} ({left.userId}) seat {left.seatIndex}", inboundJson));
    GunManager.Instance?.VacateSeat(left.userId);
  }
}
