using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json;
using Spine.Unity;
using UnityEngine.Serialization;

// Fish pools, spawns and removal by server id, kill / reward / effect payouts, the room freeze,
// star coins and coin blasts. Editor test keys are at the end.
internal class FishManager : MonoBehaviour
{
  private const float KilledDespawnGrace = 0.5f;     // seconds a killed despawn waits for its shot_result
  // game:room_unfrozen this far before our EndMs means the clocks disagree: logged and ignored.
  private const double UnfreezeToleranceMs = 250;
  // Recently released fish, so a shot_result for a fish already gone pays out at the right spot.
  private const float RecentlyRemovedTtl = 5f;
  // Star coin limits (bet multipliers) until init's fish payouts set them.
  private const float DefaultMediumCoinMultiplier = 5f;
  private const float DefaultBigCoinMultiplier = 15f;
  private const string MockSource = "mock"; // freeze source of the editor mock (F key)

  internal static FishManager Instance;

  [Header("Fish Visual Definitions")]
  [Tooltip("Art and settings for each fish kind. Variant must match the server's fish type.")]
  [SerializeField] private List<FishData> fishesData;

  [Header("Spine")]
  [Tooltip("UI material for Spine fish: SkeletonGraphicDefault (Spine/Runtime/spine-unity/Materials/UI-PMATexture).")]
  [SerializeField] private Material spineFishMaterial;

  [Header("Fish pools")]
  [Tooltip("Pool for normal fish.")]
  [SerializeField] internal GenericObjectPool<NormalFish> normalFishPool;
  [Tooltip("Pool for golden fish.")]
  [SerializeField] internal GenericObjectPool<GoldenFish> goldenFishPool;
  [Tooltip("Pool for special fish.")]
  [SerializeField] internal GenericObjectPool<SpecialFish> specialFishPool;
  [Tooltip("Pool for effect fish: torpedo crab, sea anemone, thunder shark.")]
  [SerializeField] internal GenericObjectPool<EffectFish> effectFishPool;
  [Tooltip("Pool for immortal fish.")]
  [SerializeField] internal GenericObjectPool<ImmortalFish> immortalFishPool;
  [Tooltip("Pool for jackpot fish.")]
  [SerializeField] internal GenericObjectPool<JackpotFish> jackpotFishPool;
  [Tooltip("Pool for the jackpot dragon.")]
  [SerializeField] internal GenericObjectPool<JackpotDragon> jackpotDragonPool;
  [Header("Rock Crab Torpedo Targets")]
  [Tooltip("Screen points the rock crab torpedoes fly to, in rows.")]
  [SerializeField] private Transform[] rockCrabTorpedoGridTargets;
  [Tooltip("How many points are in each row of the list above.")]
  [SerializeField, Min(1)] private int rockCrabTorpedoGridColumns = 3;
  [Tooltip("Smallest random shift added to each torpedo target.")]
  [SerializeField] private Vector2 rockCrabTorpedoOffsetMin = Vector2.zero;
  [Tooltip("Largest random shift added to each torpedo target.")]
  [SerializeField] private Vector2 rockCrabTorpedoOffsetMax = Vector2.zero;
  [Header("Fish Anim Parent")]
  [Tooltip("Dying fish are moved here so their effects draw on top.")]
  [SerializeField] private Transform animParent;
  [Header("Rainbow Win Popup")]
  [Tooltip("Normal fish whose art shows in the rainbow win popup (server fish type). Other normal fish show only the win text, centered.")]
  [FormerlySerializedAs("normalFishWithRainbowWin")]
  [SerializeField] private List<string> normalFishInRainbowWin = new List<string> { "hammerhead_shark", "manta_ray" };
  [Header("Coin Blast Scales")]
  [Tooltip("Normal fish that still play a coin blast when killed (server fish type). Other normal fish don't.")]
  [SerializeField] private List<string> normalFishWithCoinBlast = new List<string> { "hammerhead_shark", "manta_ray" };
  [Tooltip("Coin blast size for normal fish (only the ones listed above).")]
  [SerializeField] private float normalCoinBlastScale = 1f;
  [Tooltip("Coin blast size for special fish.")]
  [SerializeField] private float specialCoinBlastScale = 1f;
  [Tooltip("Coin blast size for golden fish.")]
  [SerializeField] private float goldenCoinBlastScale = 1f;
  [Tooltip("Coin blast size for immortal fish.")]
  [SerializeField] private float immortalCoinBlastScale = 1f;
  [Tooltip("Coin blast size for jackpot fish.")]
  [SerializeField] private float jackpotFishCoinBlastScale = 1f;
  [Tooltip("Coin blast size for the jackpot dragon.")]
  [SerializeField] private float jackpotDragonCoinBlastScale = 1f;
  [Header("Laser Impact Defaults")]
  [Tooltip("Laser hit effect size on normal fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float normalLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on special fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float specialLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on golden fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float goldenLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on effect fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float effectLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on immortal fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float immortalLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on jackpot fish with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float jackpotFishLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on the jackpot dragon with no laserImpact.size of their own (× fish art size).")]
  [SerializeField] private float jackpotDragonLaserImpactScale = 1f;
  [Header("Star Coins")]
  [Tooltip("Big star coin set (high multipliers and effect fish).")]
  [SerializeField] private StarCoinSetPool starCoinBigPool;
  [Tooltip("Smallest star coin set.")]
  [SerializeField] private StarCoinSetPool starCoinSmallPoolA;
  [Tooltip("Middle star coin set.")]
  [SerializeField] private StarCoinSetPool starCoinSmallPoolB;
  [Tooltip("Normal fish, sorted by payout, whose multipliers use the smallest coin set (first this many).")]
  [SerializeField, Min(0)] private int smallCoinNormalFish = 3;
  [Tooltip("The next this many use the middle set, the rest the big one. Fish with several payouts: big on critical only.")]
  [SerializeField, Min(0)] private int mediumCoinNormalFish = 5;
  [Tooltip("Seconds to wait before star coins show.")]
  [SerializeField, Min(0f)] private float starCoinDelay = 0.5f;
  [Tooltip("How far from an effect fish its star coins appear (pixels).")]
  [SerializeField] private float effectStarCoinOffsetRadius = 30f;
  [Tooltip("Extra distance per pixel of fish width (bigger fish = further).")]
  [SerializeField] private float effectStarCoinOffsetRadiusPerFishWidth = 0.4f;
  [Tooltip("Most distance star coins can appear from an effect fish (pixels).")]
  [SerializeField] private float effectStarCoinOffsetRadiusMax = 120f;

  [Header("Playfield")]
  [Tooltip("Playfield rect (Parent1, centred pivot) that server coordinates map onto.")]
  [SerializeField] private RectTransform playfieldRect;

  [Header("Editor Mock")]
  [Tooltip("Editor only: test keys M K J F E R C (Shift variants too, see CLAUDE.md).")]
  [SerializeField] private bool enableMockSpawning = true;
  [Tooltip("Editor only: which entry in Fish Visual Definitions M spawns.")]
  [SerializeField] private int mockFishIndex = 25;
  [Tooltip("Optional: Config.json. Mock fish then use its hitboxRadius / segments per type.")]
  [SerializeField] private TextAsset mockConfig;

  [Tooltip("Debug view: the fish alive right now. Do not edit.")]
  [SerializeField] private List<BaseFish> activeFishes = new();
  private readonly Dictionary<string, BaseFish> fishById = new();
  private readonly Dictionary<BaseFish, Transform> cachedParents = new();
  private readonly Dictionary<BaseFish, int> cachedSiblingIndices = new();
  private readonly HashSet<string> warnedVariants = new();

  private bool spineMaterialMissingLogged;
  private bool starCoinTargetMissingLogged;

  // From init (ApplyFishPayouts): wins from these multipliers up use the middle / big coin set.
  private float mediumCoinMultiplier = DefaultMediumCoinMultiplier;
  private float bigCoinMultiplier = DefaultBigCoinMultiplier;
  private readonly Dictionary<string, float> lowestPayouts = new(); // by fish type, for wins without a multiplier
  private readonly Dictionary<string, float> bigCoinFromByFish = new(); // fish with several payouts: their own big set limit

  // Where recently released fish were (see RecentlyRemovedTtl).
  private readonly Dictionary<string, RemovedFish> recentlyRemoved = new();
  private readonly Queue<(string id, float time)> recentlyRemovedOrder = new();

  private struct RemovedFish
  {
    // Kept in server space, so a screen rotation after the fish left doesn't move it.
    internal Vector2 serverPosition;
    internal FishData data;
    internal Vector3 Position => Playfield.IsReady ? Playfield.ServerToWorld(serverPosition) : Vector3.zero;
  }

  internal Transform AnimParent => animParent;
  internal Transform[] RockCrabTorpedoGridTargets => rockCrabTorpedoGridTargets;
  internal int RockCrabTorpedoGridColumns => rockCrabTorpedoGridColumns;
  internal Vector2 RockCrabTorpedoOffsetMin => rockCrabTorpedoOffsetMin;
  internal Vector2 RockCrabTorpedoOffsetMax => rockCrabTorpedoOffsetMax;

  // The UI material for Spine fish. Warns once if it isn't assigned (the atlases are PMA, so the
  // default UI material would draw dark edges).
  internal Material SpineFishMaterial
  {
    get
    {
      if (spineFishMaterial == null && !spineMaterialMissingLogged)
      {
        GameLog.Warn(LogCategory.Fish, "FishManager: Spine Fish Material not assigned; Spine fish use the default UI material");
        spineMaterialMissingLogged = true;
      }
      return spineFishMaterial;
    }
  }

  private void Awake()
  {
    Instance = this;
    // Runtime state shown in the Inspector: drop anything the scene saved into it (e.g. an empty slot).
    activeFishes.Clear();

    if (playfieldRect != null)
      Playfield.Init(playfieldRect);
    else
      GameLog.Error(LogCategory.Fish, "FishManager.playfieldRect is not assigned. Server fish can't be positioned.");
  }

  #region Server-driven fish
  // live = a game:fish_spawned (or mock) spawn; false for a game:init snapshot, whose fish are
  // the server's state, so a freeze holds them even when they're queued past its start.
  internal BaseFish SpawnFromServer(SpawnedFish dto, bool live)
  {
    if (dto == null || string.IsNullOrEmpty(dto.id))
      return null;

    if (!Playfield.IsReady)
    {
      GameLog.Error(LogCategory.Fish, WithFishJson("Playfield not initialized; dropping fish " + dto.id, dto));
      return null;
    }

    // init.activeFish and game:fish_spawned can overlap on join.
    if (fishById.ContainsKey(dto.id))
      return null;

    var path = new ServerPath(dto);
    if (!path.IsValid)
    {
      GameLog.Warn(LogCategory.Fish, WithFishJson($"Fish {dto.id} ({dto.type}) has no usable path", dto));
      return null;
    }

    // Spawned during the freeze: not expected, since the server stops its fish simulation. It's
    // moving on the server, so the freeze doesn't hold it (or it would wait until the unfreeze).
    if (live && RoomFreeze.IsFrozen && path.SpawnTime >= RoomFreeze.HoldMs)
    {
      path.ExemptFromCurrentFreeze();
      WarnSpawnDuringFreeze(dto, path);
    }

    // Already swam off (stale event or late join).
    if (path.ProgressAt(ServerClock.NowMs) >= 1.0)
    {
      GameLog.Info(LogCategory.Fish, WithFishJson($"Skip expired spawn {dto.id} ({dto.type})", dto));
      return null;
    }

    FishData template = ResolveTemplate(dto.type, dto.variant);
    if (template == null)
      return null;

    BaseFish fish = GetFishFromType(template.fishType);
    if (fish == null)
    {
      GameLog.Error(LogCategory.Fish, WithFishJson("No pooled fish for type " + template.fishType + " (" + template.variant + ")", dto));
      return null;
    }

    fish.InitializeFromServer(CreateRuntimeData(template, dto.id), path, dto.hitboxRadius, dto.segments);
    Track(fish);
    FishTideManager.Instance?.OnFishSpawned(fish, dto, live); // fish tide rush in its keyframes

    if (GameLog.IsOn(LogCategory.Fish))
      GameLog.Info(LogCategory.Fish, WithFishJson(
        $"Spawn {dto.id} {dto.type} -> {template.variant} | r={fish.HitboxRadius} segments={dto.segments?.Count ?? 0} life={dto.lifespan:F0}ms " +
        $"points={dto.pathParams.points.Count} keyframes={dto.motionKeyframes?.Count ?? 0} progress={path.ProgressAt(ServerClock.NowMs):F2}", dto));
    return fish;
  }

  // The fish's own JSON, not the whole event: game:init carries every active fish.
  private static string WithFishJson(string summary, SpawnedFish dto) =>
    summary + "\n" + JsonConvert.SerializeObject(dto, Formatting.None);

  // Kills and despawns come from socket events; mock kills have no JSON.
  private static string WithEventJson(string summary) =>
    SocketIOManager.Instance != null ? SocketIOManager.Instance.WithInboundJson(summary) : summary;

  internal bool TryGetFish(string fishId, out BaseFish fish)
  {
    fish = null;
    return !string.IsNullOrEmpty(fishId) && fishById.TryGetValue(fishId, out fish);
  }

  // Where a fish is, or was if released in the last few seconds, and its data, for effects that
  // outlive it (jackpot wheel). Unknown fish: the template for fishType at the playfield center.
  internal bool TryGetFishSnapshot(string fishId, string fishType, out Vector3 position, out FishData data)
  {
    if (TryGetFish(fishId, out var fish) && fish.State != FishState.Pooled)
    {
      position = fish.HitMidPoint;
      data = fish.data;
      return true;
    }
    if (!string.IsNullOrEmpty(fishId) && recentlyRemoved.TryGetValue(fishId, out var removed))
    {
      position = removed.Position;
      data = removed.data;
      return true;
    }
    position = Playfield.IsReady ? Playfield.Rect.position : Vector3.zero;
    data = FindTemplate(fishType);
    return false;
  }

  internal void KillFish(string fishId)
  {
    if (!TryGetFish(fishId, out var fish))
    {
      GameLog.Info(LogCategory.Fish, WithEventJson($"Kill {fishId}: not on screen"));
      return;
    }

    if (fish.PendingVisualDeath)
    {
      GameLog.Info(LogCategory.Fish, WithEventJson($"Kill {fishId} ({fish.data?.variant}): ignored, effect in progress"));
      return;
    }

    if (GameLog.IsOn(LogCategory.Fish))
      GameLog.Info(LogCategory.Fish, WithEventJson($"Kill {fishId} ({fish.data?.variant}, state {fish.State})"));
    fish.Kill();
  }

  // Effect fish KILL (shot_result with splashHits). The server already resolved every fish:
  // KILL splash fish die inside the effect, MISS_GATE ones flash, REWARD ones are only paid.
  // Everything that dies is locked (unhittable, unpickable) right away.
  internal void PlayEffectKill(EffectFish effectFish, ShotResultPayload result, SeatRig winner, float payout)
  {
    var killed = new List<BaseFish>();
    var damaged = new List<BaseFish>();
    if (result.splashHits != null)
    {
      foreach (var hit in result.splashHits)
      {
        if (hit == null || !TryGetFish(hit.fishId, out var fish) || fish == effectFish || fish.State != FishState.Alive)
          continue;

        if (hit.outcome == MLFGShotOutcome.Reward || (hit.outcome == MLFGShotOutcome.Kill && hit.isDespawned == false))
        {
          PlayRewardPayout(hit.fishId, (float)(hit.payout ?? 0), (float?)hit.multiplier, winner);
        }
        else if (hit.outcome == MLFGShotOutcome.Kill)
        {
          // Already held by another effect: that one finishes it. Two effects moving the same
          // fish fight over it, and the first to end would despawn it under the other.
          if (fish.PendingVisualDeath)
            GameLog.Warn(LogCategory.Fish, $"Effect kill {effectFish.Id}: splash victim {fish.Id} ({fish.data?.variant}) is already in another effect, skipped");
          else
            killed.Add(fish);
        }
        else if (hit.outcome == MLFGShotOutcome.MissGate)
        {
          damaged.Add(fish);
        }
      }
    }

    effectFish.MarkPendingDeath();
    effectFish.StopPathMovement();
    foreach (var fish in killed)
    {
      fish.MarkPendingDeath();
      fish.StopPathMovement();
    }

    GameLog.Info(LogCategory.Fish, WithEventJson(
      $"Effect kill {effectFish.Id} ({effectFish.data?.variant}, {result.killEffect?.type ?? "no killEffect"}): " +
      $"{killed.Count} killed, {damaged.Count} damaged{(winner == null ? " (no winner rig)" : winner.IsLocal ? "" : " (opponent)")}"));
    effectFish.PlayServerKillEffect(killed, damaged, winner, payout);
  }

  // game:fish_despawned. Expired fish swim off and fade; anything else is treated as killed.
  internal void RemoveFish(string fishId, string reason)
  {
    if (!TryGetFish(fishId, out var fish))
      return;

    if (fish.PendingVisualDeath)
    {
      GameLog.Info(LogCategory.Fish, WithEventJson($"Despawn {fishId} ({fish.data?.variant}) reason={reason ?? "none"}: ignored, effect in progress"));
      return;
    }

    if (GameLog.IsOn(LogCategory.Fish))
      GameLog.Info(LogCategory.Fish, WithEventJson($"Despawn {fishId} ({fish.data?.variant}) reason={reason ?? "none"} state={fish.State}"));
    if (reason == MLFGDespawnReason.Expired)
    {
      fish.Leave();
      return;
    }

    // fish_despawned (killed) arrives before the shot_result that explains the kill. Wait briefly so
    // the result can claim the fish (effect fish routines, splash victims); kill it only if not.
    StartCoroutine(KillAfterDespawnGrace(fish, fishId));
  }

  private IEnumerator KillAfterDespawnGrace(BaseFish fish, string fishId)
  {
    yield return new WaitForSecondsRealtime(KilledDespawnGrace);

    // Same fish still on screen (not pooled and reused) and not taken over by an effect.
    if (fish == null || fish.Id != fishId || fish.State != FishState.Alive || fish.PendingVisualDeath)
      yield break;

    GameLog.Info(LogCategory.Fish, $"Despawn {fishId} ({fish.data?.variant}): no shot_result in {KilledDespawnGrace:F1}s, killing");
    fish.Kill();
  }
  #endregion

  #region Payouts
  // KILL payout, ours or an opponent's. Works whether the fish is alive, mid-death, or already released.
  // multiplier picks the coin set. winner: the rig it pays; null = nothing to show.
  // skipRainbow: no popup or win text (a jackpot wheel kill: the wheel shows the win at its end).
  internal void PlayKillPayout(string fishId, float payout, float? multiplier, SeatRig winner, bool skipRainbow = false)
  {
    if (winner == null)
      return;

    // The gun win text plays once this kill's star coins have landed at the winner's gun.
    var coins = new CoinArrivalGroup(winner);
    bool opponent = coins.IsOpponent;
    if (TryGetFish(fishId, out var fish))
    {
      PlayStarCoinsForFish(fish, multiplier, coins);
      if (!opponent)
        PlayWinSound(fish.data, multiplier);
      if (!skipRainbow)
      {
        RewardEffectsManager.Instance?.PlayRainbowWin(fish, fish.data, payout, winner);
        RewardEffectsManager.Instance?.PlayFishWinText(fish.HitMidPoint, fish.data, payout, opponent);
        coins.SetWin(payout);
      }
      fish.AddReleaseCallback(() => RewardEffectsManager.Instance?.PlayCoinBlast(fish, opponent));
      return;
    }

    // The fish is already gone: coins and the win text where it was, then the gun text.
    RemovedFish removed = default;
    bool known = !string.IsNullOrEmpty(fishId) && recentlyRemoved.TryGetValue(fishId, out removed);
    if (known)
    {
      PlayStarCoinsAtPosition(removed.data, removed.Position, multiplier, coins);
      if (!opponent)
        PlayWinSound(removed.data, multiplier);
    }
    if (skipRainbow)
      return;
    if (known)
      RewardEffectsManager.Instance?.PlayFishWinText(removed.Position, removed.data, payout, opponent);
    coins.SetWin(payout);
  }

  // REWARD, ours or an opponent's: the fish stays alive and keeps its normal speed. Star coins and the
  // rainbow win popup on every paid hit (no popup for zero payouts), plus the treasure bowl's bucket.
  internal void PlayRewardPayout(string fishId, float payout, float? multiplier, SeatRig winner)
  {
    if (winner == null || !TryGetFish(fishId, out var fish))
      return;

    var coins = new CoinArrivalGroup(winner);
    PlayStarCoinsAtPosition(fish.data, fish.HitMidPoint, multiplier, coins);
    if (!coins.IsOpponent && payout > 0f)
      PlayWinSound(fish.data, multiplier);
    // Treasure bowl: the bucket jumps out of its back (no-op for the other immortal fish).
    if (fish is ImmortalFish immortal && payout > 0f)
      immortal.PlayTreasureBucket();
    RewardEffectsManager.Instance?.PlayRainbowWin(fish, fish.data, payout, winner);
    coins.SetWin(payout); // gun text only (none on a fish that stays alive), once the coins land
  }

  // This kill opens the jackpot wheel: call before KillFish, so the fish fades instead of hopping.
  internal void MarkOpensWheel(string fishId)
  {
    if (TryGetFish(fishId, out var fish) && fish is JackpotFish jackpotFish)
      jackpotFish.OpensWheel = true;
  }

  // One fish caught by an electric cannon discharge. opponentId: who fired it, null = us.
  internal void ApplyEnergyBoostKill(EnergyBoostKill kill, string opponentId)
  {
    if (kill == null || string.IsNullOrEmpty(kill.fishId))
      return;

    SeatRig winner = opponentId == null
      ? GunManager.Instance?.LocalRig
      : GunManager.Instance?.FindOpponentRig(opponentId);
    float payout = (float)(kill.payout ?? 0);
    float? multiplier = (float?)kill.multiplier;
    // The new kills list omits isDespawned; an immortal fish is still paid and kept.
    bool stays = kill.isDespawned == false ||
      (kill.isDespawned == null && TryGetFish(kill.fishId, out var target) && target is ImmortalFish);
    if (stays)
    {
      // Immortal or special fish: paid, never removed.
      PlayRewardPayout(kill.fishId, payout, multiplier, winner);
      return;
    }

    PlayKillPayout(kill.fishId, payout, multiplier, winner);
    KillFish(kill.fishId);
  }
  #endregion

  #region Room freeze

  // FREEZE ack, game:room_frozen or init's activeFreeze: a new freeze or an extension (same
  // startTime, later endTime). own = we clicked it; cooldownEndMs = userCooldownExpiresAt.
  // joined: init's activeFreeze, already running when we came in, so no freeze start sound.
  internal void BeginRoomFreeze(MLFGActiveFreeze freeze, string source, bool own, double cooldownEndMs, bool joined = false)
  {
    if (freeze == null || freeze.startTime <= 0)
      return;

    double end = freeze.EndMs;

    // Our personal cooldown, even when the room part below is a repeat.
    if (own)
      FreezeManager.Instance?.StartOwnCooldown(cooldownEndMs > 0 ? cooldownEndMs : end);

    if (RoomFreeze.Covers(freeze.startTime, end))
      return;

    string remaining = freeze.remainingMs.HasValue
      ? $", server remainingMs {freeze.remainingMs:F0} vs ours {end - ServerClock.NowMs:F0}"
      : "";

    if (RoomFreeze.IsFrozen)
    {
      if (freeze.startTime != RoomFreeze.ServerStartMs)
        GameLog.Warn(LogCategory.Fish, WithEventJson(
          $"Freeze ({source}) start {freeze.startTime:F0} differs from the room's {RoomFreeze.ServerStartMs:F0}; treated as an extension"));
      double before = RoomFreeze.EndMs;
      RoomFreeze.Extend(end, freeze.activatorUserId);
      GameLog.Info(LogCategory.Fish, WithEventJson(
        $"Freeze extended ({source}) by {freeze.activatorUserId}: end {before:F0} -> {RoomFreeze.EndMs:F0} (+{RoomFreeze.EndMs - before:F0} ms), " +
        $"held {RoomFreeze.HeldSpanMs:F0} ms in all{remaining}"));
    }
    else if (RoomFreeze.IsLateExtension(freeze.startTime, end, out double resumeHoldMs))
    {
      // Our endTime fallback already let the fish go; hold them again where they stopped.
      RoomFreeze.Begin(freeze.startTime, resumeHoldMs, end, freeze.activatorUserId);
      GameLog.Warn(LogCategory.Fish, WithEventJson(
        $"Late freeze extension ({source}) by {freeze.activatorUserId} after our local end: frozen again until {end:F0}, " +
        $"fish moved {ServerClock.NowMs - resumeHoldMs:F0} ms in between{remaining}"));
      LogHeldQueuedFish(source);
    }
    else
    {
      RoomFreeze.Begin(freeze.startTime, freeze.startTime, end, freeze.activatorUserId);
      if (!joined)
        AudioController.Instance?.Play(Sfx.FreezeStart);
      GameLog.Info(LogCategory.Fish, WithEventJson(
        $"Room frozen ({source}) by {freeze.activatorUserId}: {RoomFreeze.ServerStartMs:F0} -> {RoomFreeze.EndMs:F0} ({RoomFreeze.HeldSpanMs:F0} ms), " +
        $"now {ServerClock.NowMs:F0}, {activeFishes.Count} fish{remaining}"));
      LogHeldQueuedFish(source);
    }

    FreezeManager.Instance?.OnRoomFrozen();
  }

  // game:room_unfrozen (atMs = unfrozenAt, final = true), the local fallback once EndMs has passed,
  // or the mock. Fish move on by the time they were held: the whole span, or less on an early end.
  internal void EndRoomFreeze(double atMs, string source, bool final = false)
  {
    if (!RoomFreeze.IsFrozen)
    {
      if (final)
        RoomFreeze.ForgetEnded();
      return;
    }

    if (atMs > 0 && atMs < RoomFreeze.EndMs - UnfreezeToleranceMs && source != MockSource)
    {
      GameLog.Warn(LogCategory.Fish, WithEventJson(
        $"Unfreeze ({source}) at {atMs:F0} before our end {RoomFreeze.EndMs:F0}; still frozen until then"));
      return;
    }

    // The server shifts every spawnTime by totalFrozenMs (= endTime - startTime, extensions
    // included), so the shift is always the whole span, even when room_unfrozen lands a little
    // before EndMs. Only the mock can end early, by the time actually held.
    double hold = RoomFreeze.HoldMs;
    double shift = source == MockSource && atMs > 0
      ? Math.Min(RoomFreeze.HeldSpanMs, Math.Max(0, atMs - hold))
      : RoomFreeze.HeldSpanMs;
    int shifted = 0;
    foreach (var fish in activeFishes)
    {
      // Queued fish (not spawned yet) move on too, so a staggered wave keeps its spacing.
      // Fish spawned during the freeze were never held, so they don't.
      if (fish.Path != null && fish.Path.IsHeldByFreeze)
      {
        fish.Path.ShiftSpawnTime(shift);
        shifted++;
      }
    }

    RoomFreeze.End(hold + shift);
    if (final)
      RoomFreeze.ForgetEnded();
    GameLog.Info(LogCategory.Fish, WithEventJson(
      $"Room unfrozen ({source}): shifted {shifted}/{activeFishes.Count} fish by {shift:F0} ms, now {ServerClock.NowMs:F0}"));
    FreezeManager.Instance?.OnRoomFreezeEnded(false);
  }

  // A re-init replaces the fish, so there is nothing to shift.
  internal void ResetRoomFreeze()
  {
    RoomFreeze.Clear();
    FreezeManager.Instance?.OnRoomFreezeEnded(true);
  }

  // A live spawn during the freeze (spawnTime at or after its start): not expected, so it's logged.
  private void WarnSpawnDuringFreeze(SpawnedFish dto, ServerPath path)
  {
    GameLog.Warn(LogCategory.Fish, WithFishJson(
      $"Fish {dto.id} ({dto.type}) spawned during a room freeze (spawnTime {path.SpawnTime:F0} >= freeze start {RoomFreeze.HoldMs:F0}, " +
      $"freeze ends {RoomFreeze.EndMs:F0}); the server should have held it. It won't be frozen", dto));
  }
  
  // On freeze start: fish already received but queued past the freeze start (a staggered wave) are
  // held unspawned until the unfreeze, then come in with the same spacing.
  private void LogHeldQueuedFish(string source)
  {
    int queued = 0;
    string queuedTypes = null;
    foreach (var fish in activeFishes)
    {
      if (fish.Path == null || !fish.Path.IsHeldByFreeze || !fish.Path.IsBeforeSpawn(ServerClock.NowMs))
        continue;
      queued++;
      string type = fish.data?.variant;
      if (queuedTypes == null)
        queuedTypes = type;
      else if (type != null && !queuedTypes.Contains(type))
        queuedTypes += ", " + type;
    }
    if (queued > 0)
      GameLog.Info(LogCategory.Fish, WithEventJson(
        $"Room frozen ({source}): holding {queued} queued fish ({queuedTypes}) unspawned until the unfreeze"));
  }
  #endregion

  #region Tracking and templates
  // Releases every fish immediately (re-init after a reconnect).
  internal void ClearAllFish()
  {
    var fishes = activeFishes.ToArray();
    foreach (var fish in fishes)
      fish.Release();
  }

  // Called by BaseFish.Release while the fish still has its data and position.
  internal void OnFishReleased(BaseFish fish)
  {
    activeFishes.Remove(fish);
    if (GameLog.IsOn(LogCategory.Fish))
      GameLog.Info(LogCategory.Fish, $"Release {fish.Id} ({fish.data?.variant}), {activeFishes.Count} on screen");

    string id = fish.Id;
    if (!string.IsNullOrEmpty(id))
    {
      if (fishById.TryGetValue(id, out var tracked) && tracked == fish)
        fishById.Remove(id);
      RememberRemoved(id, fish);
    }

    switch (fish)
    {
      case NormalFish nf: normalFishPool.ReturnToPool(nf); break;
      case GoldenFish gf: goldenFishPool.ReturnToPool(gf); break;
      case SpecialFish sf: specialFishPool.ReturnToPool(sf); break;
      case EffectFish ef: effectFishPool.ReturnToPool(ef); break;
      case ImmortalFish im: immortalFishPool.ReturnToPool(im); break;
      case JackpotFish jf: jackpotFishPool.ReturnToPool(jf); break;
      case JackpotDragon jd: jackpotDragonPool.ReturnToPool(jd); break;
    }
  }

  private void Track(BaseFish fish)
  {
    activeFishes.Add(fish);
    if (!string.IsNullOrEmpty(fish.Id))
      fishById[fish.Id] = fish;
  }

  private void RememberRemoved(string id, BaseFish fish)
  {
    float now = Time.unscaledTime;
    while (recentlyRemovedOrder.Count > 0 && now - recentlyRemovedOrder.Peek().time > RecentlyRemovedTtl)
      recentlyRemoved.Remove(recentlyRemovedOrder.Dequeue().id);

    Vector2 serverPosition = Playfield.IsReady ? Playfield.WorldToServer(fish.HitMidPoint) : Vector2.zero;
    recentlyRemoved[id] = new RemovedFish { serverPosition = serverPosition, data = fish.data };
    recentlyRemovedOrder.Enqueue((id, now));
  }

  // fishesData is the source of truth: each FishData.variant is the server's species type.
  // The server's variant field is only a fallback for older payloads.
  private FishData ResolveTemplate(string type, string variant)
  {
    FishData template = FindTemplate(type) ?? FindTemplate(variant);
    if (template == null && warnedVariants.Add(type ?? variant ?? ""))
      GameLog.Error(LogCategory.Fish, $"No FishData for server type '{type}' (variant '{variant}')");
    return template;
  }

  // Font size of the win text on this fish. Read from the template, so Play-mode edits to
  // fishesData show on the next kill. 0 or less = 100.
  internal float GetWinTextSize(FishData data)
  {
    const float DefaultSize = 100f;
    if (data == null)
      return DefaultSize;
    float size = FindTemplate(data.variant)?.winFontSize ?? data.winFontSize;
    return size > 0f ? size : DefaultSize;
  }

  // The fish's template by server type (variant). Null when there is none.
  internal FishData FindTemplate(string variant)
  {
    if (string.IsNullOrEmpty(variant))
      return null;
    return fishesData.Find(t => t != null && t.variant == variant);
  }

  private FishData CreateRuntimeData(FishData template, string fishId)
  {
    return new FishData
    {
      variant = template.variant,
      animationFrames = template.animationFrames,
      animationSpeed = template.animationSpeed,
      loop = template.loop,
      spriteSize = template.spriteSize,
      pivot = template.pivot,
      spine = template.spine, // shared on purpose: Play-mode edits to the template reach live fish
      rainbow = template.rainbow, // shared too, so Play-mode tuning shows on the next win popup
      bigWin = template.bigWin,
      laserImpact = template.laserImpact,
      coinBlastScaleMult = template.coinBlastScaleMult,
      winFontSize = template.winFontSize,
      fishType = template.fishType,
      fishId = fishId
    };
  }
  #endregion

  #region Coin blast, laser impact and star coins
  // Every fish shows the rainbow win popup, but most normal fish are too small to show in it:
  // only the ones in normalFishInRainbowWin do.
  internal bool ShowsFishInRainbowWin(FishData data)
  {
    if (data == null)
      return false;
    if (data.fishType != FishType.Normal)
      return true;
    return normalFishInRainbowWin != null && normalFishInRainbowWin.Contains(data.variant);
  }

  // Normal and immortal fish skip the coin blast, except the normal fish listed in normalFishWithCoinBlast.
  internal bool PlaysCoinBlast(FishData data)
  {
    if (data == null)
      return false;
    return data.fishType switch
    {
      FishType.Immortal => false,
      FishType.Normal => normalFishWithCoinBlast != null && normalFishWithCoinBlast.Contains(data.variant),
      _ => true
    };
  }

  internal float GetCoinBlastScale(FishType fishType)
  {
    return fishType switch
    {
      FishType.Normal => normalCoinBlastScale,
      FishType.Special => specialCoinBlastScale,
      FishType.Golden => goldenCoinBlastScale,
      FishType.Immortal => immortalCoinBlastScale,
      FishType.Jackpot_Fish => jackpotFishCoinBlastScale,
      FishType.Jackpot_Dragon => jackpotDragonCoinBlastScale,
      _ => 1f
    };
  }

  internal float GetLaserImpactScale(FishType fishType)
  {
    return fishType switch
    {
      FishType.Normal => normalLaserImpactScale,
      FishType.Special => specialLaserImpactScale,
      FishType.Golden => goldenLaserImpactScale,
      FishType.Effect => effectLaserImpactScale,
      FishType.Immortal => immortalLaserImpactScale,
      FishType.Jackpot_Fish => jackpotFishLaserImpactScale,
      FishType.Jackpot_Dragon => jackpotDragonLaserImpactScale,
      _ => 1f
    };
  }

  // Star coins fly to the winner's gun (their SeatRig's coin targets). coins holds the winner and
  // tracks every set until it has landed or couldn't play.

  private void PlayStarCoinsForFish(BaseFish fish, float? multiplier, CoinArrivalGroup coins)
  {
    if (fish == null || fish.data == null)
      return;

    if (fish.data.fishType == FishType.Immortal || fish.data.fishType == FishType.Effect)
      return;

    PlayStarCoinsAtPosition(fish.data, fish.HitMidPoint, multiplier, coins);
  }

  private void PlayStarCoinsAtPosition(FishData fishData, Vector3 position, float? multiplier, CoinArrivalGroup coins)
  {
    StarCoinSetPool pool = ResolveStarCoinPool(fishData, multiplier);
    PlayStarCoinsFromPool(pool, position, coins);
  }

  // Our payout's sound: special, immortal and jackpot fish have their own, the rest follow their coin
  // set. Effect fish play theirs at the end of the effect (EffectFish).
  private void PlayWinSound(FishData fishData, float? multiplier)
  {
    if (fishData == null || fishData.fishType == FishType.Effect)
      return;

    Sfx sfx;
    if (fishData.fishType == FishType.Special)
      sfx = Sfx.WinSpecial;
    else if (fishData.fishType == FishType.Immortal)
      sfx = Sfx.WinImmortal;
    else if (fishData.fishType == FishType.Jackpot_Fish || fishData.fishType == FishType.Jackpot_Dragon)
      sfx = Sfx.WinJackpot;
    else
    {
      StarCoinSetPool pool = ResolveStarCoinPool(fishData, multiplier, log: false);
      sfx = pool == starCoinBigPool ? Sfx.WinBig : pool == starCoinSmallPoolB ? Sfx.WinMedium : Sfx.WinSmall;
    }
    AudioController.Instance?.Play(sfx);
  }

  internal void PlayEffectFishStarCoins(BaseFish effectFish, int affectedCount, CoinArrivalGroup coins)
  {
    if (effectFish == null || effectFish.data == null)
      return;

    if (effectFish.data.fishType != FishType.Effect)
      return;

    PlayStarCoinsFromPool(starCoinBigPool, effectFish.HitMidPoint, coins);

    int extraCount = Mathf.Clamp(affectedCount, 0, 3);
    float radius = GetEffectStarCoinOffsetRadius(effectFish);
    for (int i = 0; i < extraCount; i++)
    {
      Vector2 offset2D = UnityEngine.Random.insideUnitCircle * radius;
      Vector3 pos = effectFish.HitMidPoint + new Vector3(offset2D.x, offset2D.y, 0f);
      PlayStarCoinsFromPool(starCoinBigPool, pos, coins);
    }
  }

  internal void PlayRockCrabTorpedoStarCoins(Vector3 position, CoinArrivalGroup coins)
  {
    PlayStarCoinsFromPool(starCoinBigPool, position, coins);
  }

  // The coin set for a win, by its multiplier. Fish with several payouts (special, immortal, jackpot)
  // get the big set only for their critical rolls; the rest use the limits from the normal fish.
  private StarCoinSetPool ResolveStarCoinPool(FishData fishData, float? multiplier, bool log = true)
  {
    if (fishData == null)
      return null;

    float value = multiplier ?? 0f;
    if (value <= 0f && !lowestPayouts.TryGetValue(fishData.variant ?? "", out value))
      GameLog.Warn(LogCategory.Fish, $"Star coins for {fishData.variant}: no multiplier in the win or in init, smallest set used");

    if (!bigCoinFromByFish.TryGetValue(fishData.variant ?? "", out float bigFrom))
      bigFrom = bigCoinMultiplier;
    StarCoinSetPool pool = value >= bigFrom ? starCoinBigPool
      : value >= mediumCoinMultiplier ? starCoinSmallPoolB
      : starCoinSmallPoolA;
    if (log && GameLog.IsOn(LogCategory.Fish))
      GameLog.Info(LogCategory.Fish, $"Star coins {fishData.variant} {value:0.##}x -> {(pool != null ? pool.name : "no pool")}");
    return pool;
  }

  // Init's fish payouts. Splits the normal fish, sorted by multiplier, by count into small / medium /
  // big sets: the medium and big groups' first multipliers are the limits. Fish with several payouts
  // get their own big limit, where their critical rolls start.
  internal void ApplyFishPayouts(List<MLFGFishInfo> fishes)
  {
    lowestPayouts.Clear();
    bigCoinFromByFish.Clear();
    mediumCoinMultiplier = DefaultMediumCoinMultiplier;
    bigCoinMultiplier = DefaultBigCoinMultiplier;

    var normal = new List<float>();
    if (fishes != null)
    {
      foreach (var fish in fishes)
      {
        if (fish == null || string.IsNullOrEmpty(fish.type) || fish.MinMultiplier <= 0f)
          continue;
        lowestPayouts[fish.type] = fish.MinMultiplier;
        FishType? fishType = FindTemplate(fish.type)?.fishType;
        // Effect fish always get the big set, also when they're gone before their payout arrives.
        if (fishType != FishType.Effect && fish.multipliers != null && fish.multipliers.Count > 1 &&
            fish.CriticalFrom is float criticalFrom)
          bigCoinFromByFish[fish.type] = criticalFrom;
        if (fishType == FishType.Normal)
          normal.Add(fish.MinMultiplier);
      }
    }
    normal.Sort();

    int bigStart = smallCoinNormalFish + mediumCoinNormalFish;
    if (normal.Count > bigStart)
    {
      mediumCoinMultiplier = normal[smallCoinNormalFish];
      bigCoinMultiplier = normal[bigStart];
    }
    else
    {
      GameLog.Warn(LogCategory.Fish, $"Star coins: init has {normal.Count} normal fish payouts, need more than {bigStart}; using the default limits");
    }
    GameLog.Info(LogCategory.Fish, $"Star coin limits: medium from {mediumCoinMultiplier:0.##}x, big from {bigCoinMultiplier:0.##}x; own big limit: {string.Join(", ", bigCoinFromByFish)}");
  }

  private void PlayStarCoinsFromPool(StarCoinSetPool pool, Vector3 position, CoinArrivalGroup coins)
  {
    Action landed = coins.Track();
    if (starCoinDelay > 0f && Playfield.IsReady)
    {
      // Held in server space: a screen rotation during the delay moves the fish's world spot.
      StartCoroutine(PlayStarCoinsAfterDelay(pool, Playfield.WorldToServer(position), starCoinDelay, coins, landed));
      return;
    }

    PlayStarCoinsFromPoolImmediate(pool, position, coins, landed);
  }

  private IEnumerator PlayStarCoinsAfterDelay(StarCoinSetPool pool, Vector2 serverPosition, float delay, CoinArrivalGroup coins, Action landed)
  {
    yield return new WaitForSeconds(delay);
    PlayStarCoinsFromPoolImmediate(pool, Playfield.ServerToWorld(serverPosition), coins, landed);
  }

  private void PlayStarCoinsFromPoolImmediate(StarCoinSetPool pool, Vector3 position, CoinArrivalGroup coins, Action landed)
  {
    SeatRig rig = coins.Rig; // null when the winner left meanwhile
    if (pool == null || rig == null || !TryGetStarCoinTargets(rig))
    {
      landed?.Invoke();
      return;
    }

    var view = pool.GetFromPool();
    if (view == null)
    {
      landed?.Invoke();
      return;
    }

    view.Play(
      position,
      rig.starCoinFirstTarget,
      rig.starCoinTarget,
      GunManager.OpponentAlpha(coins.IsOpponent),
      GunManager.CoinSpeed(coins.IsOpponent),
      v =>
      {
        pool.ReturnToPool(v);
        landed?.Invoke();
      }
    );
  }

  private bool TryGetStarCoinTargets(SeatRig rig)
  {
    if (rig.starCoinTarget != null && rig.starCoinFirstTarget != null)
      return true;

    if (!starCoinTargetMissingLogged)
    {
      GameLog.Warn(LogCategory.UI, "Star coins not shown: Star Coin Target / Star Coin First Target not assigned on the seat rig");
      starCoinTargetMissingLogged = true;
    }
    return false;
  }

  private float GetEffectStarCoinOffsetRadius(BaseFish fish)
  {
    float radius = Mathf.Max(0f, effectStarCoinOffsetRadius);
    if (fish == null || fish.data == null)
      return Mathf.Min(radius, effectStarCoinOffsetRadiusMax);

    if (fish.Rect != null)
    {
      float width = fish.Rect.rect.width;
      radius += width * Mathf.Max(0f, effectStarCoinOffsetRadiusPerFishWidth);
    }

    return Mathf.Min(radius, effectStarCoinOffsetRadiusMax);
  }
  #endregion

  #region Anim parent and pools
  internal void MoveToAnimParent(BaseFish fish)
  {
    if (fish == null || animParent == null)
      return;

    if (!cachedParents.ContainsKey(fish))
    {
      cachedParents[fish] = fish.transform.parent;
      cachedSiblingIndices[fish] = fish.transform.GetSiblingIndex();
    }

    fish.transform.SetParent(animParent, true);
    fish.transform.SetAsLastSibling();
  }

  internal void RestoreFromAnimParent(BaseFish fish)
  {
    if (fish == null)
      return;

    if (!cachedParents.TryGetValue(fish, out var parent))
      return;

    fish.transform.SetParent(parent, true);
    if (cachedSiblingIndices.TryGetValue(fish, out var index) && index >= 0)
      fish.transform.SetSiblingIndex(index);

    cachedParents.Remove(fish);
    cachedSiblingIndices.Remove(fish);
  }

  private BaseFish GetFishFromType(FishType type)
  {
    return type switch
    {
      FishType.Normal => normalFishPool.GetFromPool(),
      FishType.Special => specialFishPool.GetFromPool(),
      FishType.Golden => goldenFishPool.GetFromPool(),
      FishType.Effect => effectFishPool.GetFromPool(),
      FishType.Immortal => immortalFishPool.GetFromPool(),
      FishType.Jackpot_Fish => jackpotFishPool.GetFromPool(),
      FishType.Jackpot_Dragon => jackpotDragonPool.GetFromPool(),
      _ => null
    };
  }

  internal IReadOnlyList<BaseFish> GetActiveFishes()
  {
    return activeFishes;
  }
  #endregion

  #region Editor mock
#if UNITY_EDITOR
  // No backend needed: M spawns on a mock server path, K kills, J opens a mock wheel, F freezes,
  // E discharges the cannon, R shows the refund text, C plays the fish tide.
  private Dictionary<string, MockHitbox> mockHitboxes;
  private readonly Dictionary<string, MLFGFishInfo> mockPayouts = new();
  private int mockCounter;

  private void Update()
  {
    if (!enableMockSpawning)
      return;

    // No backend: the first mock key seats us, so coins and gun texts have a rig to go to.
    if (Input.anyKeyDown && GunManager.Instance != null && GunManager.Instance.LocalRig == null)
      GunManager.Instance.EnsureMockLocalSeat();

    // R: the refund text at our rig (the current bet, or 1 with no bets).
    if (Input.GetKeyDown(KeyCode.R))
    {
      float bet = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.CurrentBet : 0f;
      RewardEffectsManager.Instance?.PlayRefundText(bet > 0f ? bet : 1f);
    }

    if (Input.GetKeyDown(KeyCode.M))
      SpawnMockFish();

    if (Input.GetKeyDown(KeyCode.K))
      MockKillRandomFish(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

    if (Input.GetKeyDown(KeyCode.J))
      MockJackpotWheel();

    if (Input.GetKeyDown(KeyCode.F))
      MockToggleFreeze();

    // Shift+E steps the cannon charge 0 -> 25 -> 50 -> 75 -> 100 -> 0 (bar, ball stages, ready button).
    if (Input.GetKeyDown(KeyCode.E) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
      SocketIOManager.Instance?.MockStepEnergy(25.0);
    else if (Input.GetKeyDown(KeyCode.E))
      MockEnergyBoost();

    // A fish tide alert (overlay and wave).
    if (Input.GetKeyDown(KeyCode.C))
      FishTideManager.Instance?.Play(0f);
  }

  internal void SpawnMockFish()
  {
    if (fishesData == null || mockFishIndex < 0 || mockFishIndex >= fishesData.Count)
    {
      GameLog.Warn(LogCategory.Fish, "mockFishIndex is out of range");
      return;
    }

    bool rightToLeft = UnityEngine.Random.value > 0.5f;
    float baseY = UnityEngine.Random.Range(200f, Playfield.Height - 200f);
    float amplitude = UnityEngine.Random.Range(40f, 140f);

    var points = new List<MLFGVec3>();
    const int pointCount = 5;
    for (int i = 0; i < pointCount; i++)
    {
      float t = i / (float)(pointCount - 1);
      float x = Mathf.Lerp(-100f, Playfield.Width + 100f, rightToLeft ? 1f - t : t);
      float y = baseY + Mathf.Sin(t * Mathf.PI * 2f) * amplitude;
      points.Add(new MLFGVec3(new Vector2(x, y)));
    }

    var dto = new SpawnedFish
    {
      id = "mock-" + (++mockCounter),
      type = fishesData[mockFishIndex].variant,
      pathType = "spline",
      pathParams = new SplinePathParams { points = points },
      spawnTime = (long)ServerClock.NowMs,
      lifespan = 12000,
      hitboxRadius = 50f
    };

    if (TryGetMockHitbox(dto.type, out MockHitbox hitbox))
    {
      dto.hitboxRadius = hitbox.hitboxRadius;
      dto.segments = hitbox.segments;
    }

    // Half the mocks pause mid-path, like the server's crab/tortoise speed profiles.
    if (UnityEngine.Random.value > 0.5f)
    {
      float total = 0f;
      for (int i = 1; i < points.Count; i++)
        total += Vector2.Distance(points[i - 1].ToVector2(), points[i].ToVector2());

      dto.motionKeyframes = new List<MotionKeyframe>
      {
        new MotionKeyframe { t = 0, d = 0 },
        new MotionKeyframe { t = 5000, d = total * 0.45 },
        new MotionKeyframe { t = 6500, d = total * 0.45 + 10 },
        new MotionKeyframe { t = 12000, d = total }
      };
    }

    SpawnFromServer(dto, true);
  }

  [Serializable]
  private class MockHitbox
  {
    public string type;
    public float hitboxRadius;
    public List<HitSegment> segments;
  }

  // Hitboxes are read from fishBehaviors (keyed by type); the old layout's fishes list is a fallback.
  [Serializable]
  private class MockConfigRoot
  {
    public Dictionary<string, MockHitbox> fishBehaviors;
    public List<MockHitbox> fishes;
    public Dictionary<string, MLFGFishInfo> fishPayouts;
  }

  private bool TryGetMockHitbox(string type, out MockHitbox hitbox)
  {
    hitbox = null;
    LoadMockConfig();
    return !string.IsNullOrEmpty(type) && mockHitboxes.TryGetValue(type, out hitbox);
  }

  // Once: hitboxes and payouts by fish type.
  private void LoadMockConfig()
  {
    if (mockHitboxes == null)
    {
      mockHitboxes = new Dictionary<string, MockHitbox>();
      if (mockConfig == null)
        return;
      try
      {
        var root = JsonConvert.DeserializeObject<MockConfigRoot>(mockConfig.text);
        if (root?.fishPayouts != null)
          foreach (var pair in root.fishPayouts)
            if (pair.Value != null)
            {
              pair.Value.type = pair.Key; // the config has it only as the key
              mockPayouts[pair.Key] = pair.Value;
            }
        if (lowestPayouts.Count == 0) // no init: the mocks' coin sets follow the config
          ApplyFishPayouts(new List<MLFGFishInfo>(mockPayouts.Values));
        if (root?.fishBehaviors != null)
        {
          foreach (var pair in root.fishBehaviors)
            if (pair.Value != null)
              mockHitboxes[pair.Key] = pair.Value;
        }
        else if (root?.fishes != null)
        {
          foreach (var f in root.fishes)
            if (f != null && !string.IsNullOrEmpty(f.type))
              mockHitboxes[f.type] = f;
        }
      }
      catch (Exception e)
      {
        GameLog.Warn(LogCategory.Fish, "mockConfig could not be parsed: " + e.Message);
      }
    }
  }

  // Counts as our own freeze, so the button timer runs too.
  private void MockToggleFreeze()
  {
    double now = ServerClock.NowMs;
    const double duration = 10000; // matches config freeze.durationMs

    // Shift+F while frozen: an opponent's rolling extension (end = max(end, now + duration)).
    if (RoomFreeze.IsFrozen && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
    {
      BeginRoomFreeze(new MLFGActiveFreeze { startTime = RoomFreeze.ServerStartMs, durationMs = duration, endTime = Math.Max(RoomFreeze.EndMs, now + duration), activatorUserId = "mock_opponent" }, MockSource, false, 0);
      return;
    }

    if (RoomFreeze.IsFrozen)
    {
      EndRoomFreeze(now, MockSource);
      return;
    }

    BeginRoomFreeze(new MLFGActiveFreeze { startTime = now, durationMs = duration, endTime = now + duration, activatorUserId = MockSource }, MockSource, true, now + duration);
  }

  // K: a random fish wins one of its real multipliers (mockConfig's fishPayouts, bet 1) and always shows
  // the rainbow win popup (small normal fish too) and the win text on the fish, so each fish's popup,
  // coin set and winFontSize can be checked. Immortal fish are paid and keep swimming, like the server.
  // opponent (Shift+K): the win is a mock opponent's.
  private void MockKillRandomFish(bool opponent)
  {
    var alive = activeFishes.FindAll(f => f.State == FishState.Alive);
    SeatRig winner = opponent ? GunManager.Instance?.EnsureMockOpponent() : GunManager.Instance?.LocalRig;
    if (alive.Count == 0 || winner == null)
      return;

    BaseFish fish = alive[UnityEngine.Random.Range(0, alive.Count)];
    string id = fish.Id;
    float multiplier = MockMultiplier(fish.data?.variant);
    if (fish is ImmortalFish)
    {
      PlayRewardPayout(id, multiplier, multiplier, winner);
      return;
    }
    fish.Kill();
    PlayKillPayout(id, multiplier, multiplier, winner);
  }

  private float MockMultiplier(string type)
  {
    const float fallback = 10f;
    LoadMockConfig();
    if (string.IsNullOrEmpty(type) || !mockPayouts.TryGetValue(type, out MLFGFishInfo info))
      return fallback;
    if (info.multipliers != null && info.multipliers.Count > 0)
      return info.multipliers[UnityEngine.Random.Range(0, info.multipliers.Count)];
    return info.multiplier ?? fallback;
  }

  // Editor mock of a jackpot wheel kill: a random alive fish dies with no payout and opens the
  // wheel (9 mock segments, answered locally).
  private void MockJackpotWheel()
  {
    var alive = activeFishes.FindAll(f => f.State == FishState.Alive && !(f is ImmortalFish));
    if (alive.Count == 0 || JackpotWheelManager.Instance == null)
      return;

    BaseFish fish = alive[UnityEngine.Random.Range(0, alive.Count)];
    string id = fish.Id;
    JackpotWheelManager.Instance.MockTrigger(id, fish.data?.variant);
    MarkOpensWheel(id);
    PlayKillPayout(id, 0f, MockMultiplier(fish.data?.variant), GunManager.Instance?.LocalRig, skipRainbow: true);
    fish.Kill();
  }

  // Editor mock of our own electric cannon: up to 5 random alive fish caught, immortal ones paid only.
  private void MockEnergyBoost()
  {
    var alive = activeFishes.FindAll(f => f.State == FishState.Alive);
    var kills = new List<EnergyBoostKill>();
    for (int i = 0; i < 5 && alive.Count > 0; i++)
    {
      int pick = UnityEngine.Random.Range(0, alive.Count);
      BaseFish fish = alive[pick];
      alive.RemoveAt(pick);
      float multiplier = MockMultiplier(fish.data?.variant);
      kills.Add(new EnergyBoostKill
      {
        fishId = fish.Id,
        type = fish.data?.variant,
        multiplier = multiplier,
        payout = multiplier,
        isDespawned = !(fish is ImmortalFish)
      });
    }
    EnergyBoostManager.Instance?.PlayDischarge(kills);
  }
#endif
  #endregion
}

[Serializable]
internal class FishData
{
  [Tooltip("Fish kind. Must match the server's fish type (e.g. king_squid).")]
  public string variant;                 // e.g. "angelfish"
  [Tooltip("Set by the server at spawn. Leave empty.")]
  public string fishId;
  [Tooltip("The fish's swim frames.")]
  public Sprite[] animationFrames;
  [Tooltip("Swim frame speed: 1 = the whole loop in frameCount/24 s; higher is faster.")]
  public float animationSpeed = 5f;
  [Tooltip("On = keep looping the swim frames.")]
  public bool loop = true;
  [Tooltip("Size of the fish image (pixels). Spine fish: set it to roughly the art's size, effects use it.")]
  public Vector2 spriteSize;
  // Normalized RectTransform pivot. The path point (and the server hit circle) sits on it, so
  // shift it to center the art on the hitbox. Hitboxes themselves come from the server.
  [Tooltip("Center point of the art. Change this to line the art up with the hitbox (0.5, 0.5 = middle).")]
  public Vector2 pivot = new Vector2(0.5f, 0.5f);
  [Tooltip("Size of the coin blast when this fish dies.")]
  public float coinBlastScaleMult = 1.8f;
  [Tooltip("Font size of the win text shown on this fish when it dies (0 = 100).")]
  public float winFontSize = 100f;
  [Tooltip("Which group the fish is in. Picks the pool and behavior.")]
  public FishType fishType = FishType.Normal;
  [Tooltip("Show a Spine animation instead of the swim frames.")]
  public FishSpineSettings spine = new FishSpineSettings();
  [Tooltip("How this fish looks in the rainbow win popup.")]
  public FishRainbowSettings rainbow = new FishRainbowSettings();
  [Tooltip("How this fish looks in the big win notification.")]
  public FishBigWinSettings bigWin = new FishBigWinSettings();
  [Tooltip("How the laser's hit effect looks on this fish.")]
  public FishLaserImpactSettings laserImpact = new FishLaserImpactSettings();
}

// How a fish is drawn in the middle of the rainbow win popup (RainbowWinAnimationView). The fish
// shows at its in-game size (spriteSize, or the Spine skeleton at spine.scale), shrunk to fit the
// popup's Fish Max Size if bigger, then multiplied by scale here. In the Editor, Play-mode edits
// apply to the next popup; press K (mock kill) to see one for any fish.
[Serializable]
internal class FishRainbowSettings
{
  [Tooltip("Size in the win popup after the automatic fit (1 = as fitted, 0.8 = 20% smaller).")]
  public float scale = 1f;
  [Tooltip("Moves the fish in the win popup (pixels): +x right, +y up.")]
  public Vector2 offset;
  [Tooltip("Turns the fish in the win popup (degrees).")]
  public float rotation;
  [Tooltip("How fast the fish animates in the win popup, compared to in the game (1 = same, 2 = twice as fast).")]
  public float animationSpeed = 1f;
}

// The fish's size in the big win notification (centered on its FishPos). Its speed comes from
// rainbow.animationSpeed. In the Editor, press B (mock big win) to see one.
[Serializable]
internal class FishBigWinSettings
{
  [Tooltip("Spine fish: the skeleton's local scale in the big win popup (0 = 1).")]
  public float scale = 1f;
  [Tooltip("Sprite fish: width and height in the big win popup (px). 0 = its spriteSize.")]
  public Vector2 size;
}

// The laser's hit effect (glow + impact) at the end of the beam on this fish. Size is set per fish,
// so big fish don't get a glow scaled up to their whole art.
[Serializable]
internal class FishLaserImpactSettings
{
  [Tooltip("Glow size on this fish (px). The impact is this × Impact Scale Factor. 0 = type default × art size.")]
  public float size;
}

// Spine art for a fish. The skeleton is drawn by a SkeletonGraphic child of the fish, placed
// relative to the path point (where the hit circles are), so move it with offset, never the hitbox.
// In the Editor, changes here during Play mode apply to live fish right away (copy them back after).
[Serializable]
internal class FishSpineSettings
{
  [Tooltip("On = show the Spine skeleton instead of the swim frames.")]
  public bool enabled;
  [Tooltip("The fish's Spine skeleton (the _SkeletonData asset).")]
  public SkeletonDataAsset skeletonData;
  [Tooltip("Looping swim animation.")]
  [SpineAnimation(dataField: "skeletonData")]
  public string swimAnimation;
  [Tooltip("Played once when the fish dies, before it fades out. Empty = just fade out.")]
  [SpineAnimation(dataField: "skeletonData")]
  public string deathAnimation;
  [Tooltip("Skin to show. Empty = default.")]
  [SpineSkin(dataField: "skeletonData", defaultAsEmptyString: true)]
  public string skin;
  [Tooltip("Size of the skeleton (1 = its exported size).")]
  public float scale = 1f;
  [Tooltip("Moves the art from the fish's center point (pixels): +x toward the tail, +y up. Use it to line the art up with the hitbox.")]
  public Vector2 offset;
  [Tooltip("Turns the art (degrees), if it was drawn tilted.")]
  public float rotation;
  [Tooltip("On if the art faces right. Fish face left by default.")]
  public bool flipX;
  [Tooltip("Animation speed (1 = normal).")]
  public float timeScale = 1f;
  [Tooltip("On = each fish starts at a random point in its swim loop, so a group doesn't move in step.")]
  public bool randomStartTime = true;
  [Tooltip("Seconds into the swim loop when the fish plays its effect, e.g. the king squid's bubbles (1 = when its head squeezes). Below 0 = no effect.")]
  public float cueTime = -1f;
}

internal enum FishType
{
  Normal,
  Golden,
  Special,
  Effect,
  Immortal,
  Jackpot_Fish,
  Jackpot_Dragon
}
