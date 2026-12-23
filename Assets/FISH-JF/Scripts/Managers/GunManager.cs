using UnityEngine;
using System.Collections;
using System.Collections.Generic;

// Seat rigs (one SeatRig per server seat), the local rig's guns and fire loop, aiming, and
// opponents' joins, leaves and shots.
internal class GunManager : MonoBehaviour
{
  private const float SeatMatchTolerance = 2f; // server px, when matching a shot origin to a seat

  internal static GunManager Instance;
  [Tooltip("Area that turns taps into aim points (taps aim anywhere). Empty = the playfield (Parent1).")]
  [SerializeField] private RectTransform bgRect;
  [Tooltip("Camera used to turn taps into world positions.")]
  [SerializeField] private Camera worldCamera;

  [Header("Seats")]
  [Tooltip("A rig laid out in the scene and left inactive. Every seat is a clone of it.")]
  [SerializeField] private SeatRig seatRigTemplate;
  [Tooltip("Where the cloned rigs are parented. Empty = the template's own parent.")]
  [SerializeField] private RectTransform seatRigParent;
  [Tooltip("Rigs cloned on Awake. More are made if an init has more seats.")]
  [SerializeField] private int prewarmSeats = 4;

  [Header("Opponents")]
  [Tooltip("Opacity of opponents' shots, star coins, coin blasts and win texts (0–1). 1 = same as ours.")]
  [SerializeField, Range(0f, 1f)] private float opponentAlpha = 0.9f;
  [Tooltip("Speed of opponents' star coins (× ours).")]
  [SerializeField, Min(0.01f)] private float opponentCoinSpeed = 1.25f;

  // Pooled rigs, index = seatIndex. Rigs past the room's seat count stay inactive.
  private readonly List<SeatRig> seatRigs = new();

  // Always the local player's rig, taken from its SeatRig on init. Null until then.
  internal BaseGun currentGun { get; private set; }
  internal BaseGun[] Guns { get; private set; }

  private Coroutine bulletFiringRoutine;
  private SeatRig localRig;
  internal SeatRig LocalRig => localRig;

  // The one fade for everything of an opponent's. Read on every use, so an Inspector change applies from the next one.
  internal static float OpponentAlpha(bool opponent) =>
    opponent && Instance != null ? Instance.opponentAlpha : 1f;

  internal static float CoinSpeed(bool opponent) =>
    opponent && Instance != null ? Instance.opponentCoinSpeed : 1f;

  void Awake()
  {
    Instance = this;
    if (seatRigTemplate != null)
      seatRigTemplate.gameObject.SetActive(false);
    EnsureRigs(prewarmSeats);
  }

  private void EnsureRigs(int count)
  {
    if (seatRigTemplate == null)
      return;

    while (seatRigs.Count < count)
    {
      // Keep the template's world pose under the chosen parent, so PlaceAt still reads
      // the designed edge gap from the clone's position.
      Transform parent = seatRigParent != null ? seatRigParent : seatRigTemplate.transform.parent;
      SeatRig rig = Instantiate(seatRigTemplate, parent, true);
      rig.name = $"GunRig (seat {seatRigs.Count})";
      rig.gameObject.SetActive(false);
      // Clones don't copy code-added listeners; null for the Awake prewarm, which AudioController.Start covers.
      AudioController.Instance?.BindButtons(rig.gameObject);
      seatRigs.Add(rig);
    }
  }

  // Unassigned (e.g. the background it pointed at was replaced): the playfield rect, which is
  // the same area. Without one, no tap could aim and the normal gun would only fire straight.
  private RectTransform AimRect
  {
    get
    {
      if (bgRect == null && Playfield.IsReady)
      {
        GameLog.Warn(LogCategory.UI, "GunManager: Bg Rect is not assigned; aiming on the playfield rect instead");
        bgRect = Playfield.Rect;
      }
      return bgRect;
    }
  }

  // Any tap aims, also on the decorative background beside the play area on wide screens: the
  // gun turns toward it and the bullet bounces at the play area's edge. Only the direction matters,
  // so the point is taken on the play area's plane even outside its rect.
  internal void UpdateAim(Vector3 screenPos)
  {
    RectTransform aimRect = AimRect;
    if (currentGun == null || aimRect == null)
      return;
    if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(
          aimRect, screenPos, worldCamera, out Vector3 worldPos))
      return;

    worldPos.z = 0;
    currentGun.UpdateAim(worldPos);
  }

  // A screen point in server px, clamped onto the play area (a tap on the side background maps
  // to the nearest edge point). False only if it can't be mapped at all.
  internal bool TryScreenToServer(Vector3 screenPos, out Vector2 server)
  {
    server = default;
    RectTransform aimRect = AimRect;
    if (!Playfield.IsReady || aimRect == null)
      return false;
    if (!RectTransformUtility.ScreenPointToWorldPointInRectangle(aimRect, screenPos, worldCamera, out Vector3 worldPos))
      return false;
    server = Playfield.WorldToServer(worldPos);
    server.x = Mathf.Clamp(server.x, 0f, Playfield.Width);
    server.y = Mathf.Clamp(server.y, 0f, Playfield.Height);
    return true;
  }

  internal void SetBulletFiring(bool bulletFiring)
  {
    if (bulletFiring)
    {
      if (bulletFiringRoutine == null)
        bulletFiringRoutine = StartCoroutine(BulletFireLoop());
    }
    else
    {
      if (bulletFiringRoutine != null)
      {
        StopCoroutine(bulletFiringRoutine);
        bulletFiringRoutine = null;
      }
    }
  }

  // Stops the normal gun's fire loop and drops any torpedo or laser lock.
  internal void StopLocalFire()
  {
    SetBulletFiring(false);
    if (currentGun is TorpedoGun torpedo)
      torpedo.DisableTargetLock();
    else if (currentGun is LazerGun laser)
      laser.DisableTargetLock();
  }

  // Hall switch: auto fishing ends, our firing stops and its locks drop, Torpedo / Target go off (the
  // new hall starts on the normal gun), and every bullet and torpedo in flight vanishes unsettled.
  // Runs before JOIN_LEVEL, so a laser's LASER_STOP still goes out first.
  internal void StopForHallSwitch()
  {
    AutoFishManager.Instance?.Stop(); // may restore the pre-run gun mode, so the reset comes after
    StopLocalFire();
    GunModeManager.Instance?.SetGunMode(false, false);
    BulletView.StopAll();
    TorpedoBulletView.StopAll();
  }

  private IEnumerator BulletFireLoop()
  {
    while (true)
    {
      if (currentGun is SimpleGun SimpleGun)
      {
        SimpleGun.TryFire();
      }
      yield return null;
    }
  }

  private void SwitchGun(BaseGun newGun)
  {
    if (newGun == null || newGun == currentGun)
      return;

    SetBulletFiring(false);

    SeatRig.SetGunVisible(currentGun, false);

    if (localRig != null)
      localRig.PlayGunSwitch();
    currentGun = newGun;

    SeatRig.SetGunVisible(currentGun, true);
  }

  internal void SwitchGun<T>() where T : BaseGun
  {
    if (Guns == null)
      return;

    foreach (var gun in Guns)
    {
      if (gun is T)
      {
        SwitchGun(gun);
        return;
      }
    }

    GameLog.Error(LogCategory.Bullet, $"Gun of type {typeof(T)} not found");
  }

  // The server says a locked shot's fish is gone (REFUND, TARGET_NOT_FOUND or our laser_stopped).
  // Fish are pooled, so match by id: the object may already be another fish.
  internal void OnTargetLost(string fishId, bool serverStoppedLaser = false)
  {
    if (string.IsNullOrEmpty(fishId))
      return;
    if (currentGun is TorpedoGun torpedoGun)
      torpedoGun.OnTargetLost(fishId);
    else if (currentGun is LazerGun lazerGun)
      lazerGun.OnTargetLost(fishId, serverStoppedLaser);
  }

  #region Seats

  // game:init (and every re-init): place all rigs, take over ours, show the room's opponents.
  internal void SetupSeats(List<MLFGVec3> seats, int localSeat, List<MLFGRoomPlayer> players, Dictionary<string, int> roomSeats, string userId, string username)
  {
    if (seatRigTemplate == null || !Playfield.IsReady)
    {
      GameLog.Warn(LogCategory.Socket, "No seat rig template or playfield; seats not set up");
      return;
    }

    OrientationChange.Instance?.StopShake(); // seats placed mid-shake would stay off by the shake
    AutoFishManager.Instance?.OnSeatsReset(); // new seat, maybe a new hall: auto fishing ends
    SetBulletFiring(false);
    localRig = null;

    // One rig per seat of this room; the rest go back to the pool.
    int seatCount = seats?.Count ?? 0;
    EnsureRigs(seatCount);
    for (int i = 0; i < seatRigs.Count; i++)
    {
      SeatRig rig = seatRigs[i];
      if (i < seatCount && seats[i] != null)
      {
        rig.Clear();
        rig.PlaceAt(i, seats[i].ToVector2());
      }
      else
      {
        rig.Retire();
      }
    }

    SeatRig mine = RigAt(localSeat, seats);
    if (mine != null)
    {
      mine.SetLocal(userId, username);
      TakeOver(mine);
    }
    else
    {
      GameLog.Error(LogCategory.Socket, $"No rig for local seat {localSeat}");
    }

    // players has names, balances and bets; roomSeats (ids only) is the fallback.
    if (players != null && players.Count > 0)
    {
      foreach (var player in players)
      {
        if (player == null || player.userId == userId)
          continue;

        OccupySeat(player.userId, player.username, player.seatIndex, player.balance, player.betIndex);
      }
    }
    else if (roomSeats != null)
    {
      foreach (var entry in roomSeats)
      {
        if (entry.Key != userId)
          OccupySeat(entry.Key, null, entry.Value);
      }
    }
  }

#if UNITY_EDITOR
  // Editor mocks with no backend (no game:init, so no seats): sit us on seat 0 of the live room's
  // bottom row, so star coins, win text and refund text have our rig to go to. A real init
  // later sets the seats up again.
  internal void EnsureMockLocalSeat()
  {
    if (localRig != null || seatRigTemplate == null || !Playfield.IsReady)
      return;

    var seats = new List<MLFGVec3>
    {
      new MLFGVec3 { x = 416f, y = Playfield.Height },
      new MLFGVec3 { x = Playfield.Width * 0.5f, y = Playfield.Height },
      new MLFGVec3 { x = Playfield.Width - 419f, y = Playfield.Height },
    };
    GameLog.Info(LogCategory.UI, "Mock: no seat yet, seating us on seat 0 for the editor mocks");
    SetupSeats(seats, 0, null, null, "mock_user", "Mock");
  }

  // Shift+K: an opponent on the first other seat (whoever sits there, else a mock player).
  internal SeatRig EnsureMockOpponent()
  {
    foreach (var rig in seatRigs)
    {
      if (rig == null || rig == localRig || rig.SeatIndex < 0)
        continue;
      if (string.IsNullOrEmpty(rig.OccupantId))
        OccupySeat("mock_opponent", "Opponent", rig.SeatIndex);
      return rig;
    }
    return null;
  }
#endif

  private SeatRig RigAt(int seatIndex, List<MLFGVec3> seats)
  {
    if (seatIndex < 0 || seatIndex >= seatRigs.Count)
      return null;
    if (seats == null || seatIndex >= seats.Count || seats[seatIndex] == null)
      return null;
    return seatRigs[seatIndex];
  }

  private void TakeOver(SeatRig rig)
  {
    localRig = rig;
    Guns = rig.guns;
    currentGun = rig.defaultGun;
    BetBalanceManager.Instance.BindGunPanel(rig);
    UIManager.Instance.ShowSeatMarker(rig);
    // The rig starts on its normal gun; switch to whatever the panel shows (Torpedo / Target can be
    // toggled before init, and stay on across a re-init; a hall switch turns them off first).
    GunModeManager.Instance.ReapplyGunMode();
    // The bet was reset before the seats were set up, so the new rig picks up its tier here.
    rig.NormalGun?.SetTier(GunTiers.ForBet(BetBalanceManager.Instance.BetIndex));
  }

  // game:init roster, game:player_joined, or an unknown shooter's first shot.
  internal void OccupySeat(string userId, string username, int seatIndex, double? balance = null, int? betIndex = null)
  {
    if (string.IsNullOrEmpty(userId) || seatIndex < 0 || seatIndex >= seatRigs.Count)
      return;

    SeatRig rig = seatRigs[seatIndex];
    if (rig == null || rig == localRig || rig.SeatIndex < 0)
      return;

    // Re-showing the rig resets its balance to 0, so only set it up when the occupant changes
    // (e.g. a join that repeats the init roster, or a shot that already claimed the seat).
    if (rig.OccupantId != userId || !rig.gameObject.activeSelf)
    {
      VacateSeat(userId); // a player can only hold one seat
      rig.SetOpponent(userId, username);
      GameLog.Info(LogCategory.Socket, $"Seat {seatIndex}: opponent {userId}");
    }

    if (balance.HasValue)
      rig.SetBalance(balance.Value);
    ApplyOpponentBet(rig, betIndex);
  }

  internal void VacateSeat(string userId)
  {
    SeatRig rig = FindOpponentRig(userId);
    if (rig != null)
      rig.Clear();
  }

  internal SeatRig FindOpponentRig(string userId)
  {
    foreach (var rig in seatRigs)
    {
      if (rig != null && rig != localRig && rig.OccupantId == userId)
        return rig;
    }
    return null;
  }

  // No join events yet, so an unknown shooter claims the seat their shot came from.
  internal SeatRig ResolveOpponentRig(string shooterId, MLFGVec3 origin)
  {
    if (string.IsNullOrEmpty(shooterId))
      return null;

    SeatRig known = FindOpponentRig(shooterId);
    if (known != null)
      return known;

    if (origin != null)
    {
      Vector2 o = origin.ToVector2();
      foreach (var rig in seatRigs)
      {
        if (rig == null || rig == localRig || rig.SeatIndex < 0)
          continue;
        if ((rig.ServerSeat - o).sqrMagnitude <= SeatMatchTolerance * SeatMatchTolerance)
        {
          OccupySeat(shooterId, null, rig.SeatIndex);
          return rig;
        }
      }
    }

    GameLog.Warn(LogCategory.Bullet, SocketIOManager.Instance.WithInboundJson($"No seat for shooter {shooterId} at ({origin?.x},{origin?.y})"));
    return null;
  }

  // An opponent paid for something without a shot (e.g. FREEZE). Unknown or own user: ignored.
  internal void SetOpponentBalance(string userId, double balance)
  {
    if (string.IsNullOrEmpty(userId))
      return;
    FindOpponentRig(userId)?.SetBalance(balance);
  }

  internal void HandleRemoteFire(BulletFiredPayload fired)
  {
    SeatRig rig = ResolveOpponentRig(fired.shooterId, fired.origin);
    if (rig == null)
      return;

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, SocketIOManager.Instance.WithInboundJson($"Opponent fire {fired.bulletId} by {fired.shooterId} seat {rig.SeatIndex} from ({fired.origin?.x:F0},{fired.origin?.y:F0}) angle {fired.angle:F1} bet #{fired.betIndex?.ToString() ?? "-"}"));
    ApplyOpponentBet(rig, fired.betIndex);
    double? balance = fired.ShooterBalance;
    if (balance.HasValue)
      rig.SetBalance(balance.Value);
    rig.PlayRemoteFire(fired);
  }

  internal void HandleRemoteShot(ShotResultPayload result)
  {
    SeatRig rig = ResolveOpponentRig(result.shooterId, result.origin);
    if (rig == null)
      return;

    // Aim comes from bullet_fired only: aimTarget is where the bullet ended up (after bounces),
    // not where the cannon pointed, so turning toward it swings the barrel sideways.
    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, SocketIOManager.Instance.WithInboundJson($"Opponent shot {result.shotId} by {result.shooterId} seat {rig.SeatIndex}: {result.outcome} at ({result.aimTarget?.x:F0},{result.aimTarget?.y:F0})"));
    ApplyOpponentBet(rig, result.betIndex);
    double? balance = result.ShooterBalance;
    if (balance.HasValue)
      rig.SetBalance(balance.Value);

    // The laser sends no FIRE (so no bullet_fired): each tick's shot_result draws the beam.
    if (result.weaponType == MLFGWeaponIds.Laser)
    {
      bool killed = result.outcome == MLFGShotOutcome.Kill && result.isDespawned != false;
      rig.PlayRemoteLaser(string.IsNullOrEmpty(result.targetFishId) ? result.fishId : result.targetFishId, killed);
    }
  }

  // game:laser_stopped for an opponent.
  internal void StopRemoteLaser(string shooterId)
  {
    FindOpponentRig(shooterId)?.StopRemoteLaser();
  }

  // betIndex points into the current hall's bets, which every player in the room shares.
  private static void ApplyOpponentBet(SeatRig rig, int? betIndex)
  {
    if (betIndex.HasValue)
      rig.SetBetIndex(betIndex.Value);
  }

  // Every local bet change (BetBalanceManager.SetBetIndex): the normal gun's tier art follows the bet,
  // and the switch transition plays only while the normal gun is out.
  internal void ApplyLocalBet(int betIndex)
  {
    if (localRig == null)
      return;

    localRig.NormalGun?.SetTier(GunTiers.ForBet(betIndex));
    if (currentGun is SimpleGun)
      localRig.PlayGunSwitch();
  }
  #endregion
}
