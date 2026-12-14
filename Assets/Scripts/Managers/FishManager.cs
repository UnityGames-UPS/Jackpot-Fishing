using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json;
using Spine.Unity;

internal class FishManager : MonoBehaviour
{
  internal static FishManager Instance;

  [Header("Editor Mock (M spawns, K kills, F toggles a room freeze, Shift+F extends it, C plays a fish tide alert, Shift+C also clears every fish)")]
  [Tooltip("Editor only: turn on the M / K / F test keys.")]
  [SerializeField] private bool enableMockSpawning = true;
  [Tooltip("Editor only: which entry in Fish Visual Definitions M spawns.")]
  [SerializeField] private int mockFishIndex = 25;
  [Tooltip("Optional: Config.json. Mock fish then use its hitboxRadius/segments per type (for tuning hitboxes).")]
  [SerializeField] private TextAsset mockConfig;
  private Dictionary<string, MockHitbox> mockHitboxes;

  [Header("Fish Visual Definitions")]
  [Tooltip("Art and settings for each fish kind. Variant must match the server's fish type.")]
  [SerializeField] private List<FishData> fishesData;

  [Header("Spine")]
  [Tooltip("UI material for Spine fish: SkeletonGraphicDefault (Spine/Runtime/spine-unity/Materials/UI-PMATexture).")]
  [SerializeField] private Material spineFishMaterial;
  private bool spineMaterialMissingLogged;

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

  [Header("Fish pools")]
  [Tooltip("Pool for normal fish.")]
  [SerializeField] internal GenericObjectPool<NormalFish> normalFishPool;
  [Tooltip("Pool for golden fish.")]
  [SerializeField] internal GenericObjectPool<GoldenFish> goldenFishPool;
  [Tooltip("Pool for special fish.")]
  [SerializeField] internal GenericObjectPool<SpecialFish> specialFishPool;
  [Tooltip("Pool for effect fish (crabs, blue shark).")]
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
  [Header("Laser Impact Scales")]
  [Tooltip("Laser hit effect size on normal fish.")]
  [SerializeField] private float normalLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on special fish.")]
  [SerializeField] private float specialLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on golden fish.")]
  [SerializeField] private float goldenLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on effect fish.")]
  [SerializeField] private float effectLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on immortal fish.")]
  [SerializeField] private float immortalLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on jackpot fish.")]
  [SerializeField] private float jackpotFishLaserImpactScale = 1f;
  [Tooltip("Laser hit effect size on the jackpot dragon.")]
  [SerializeField] private float jackpotDragonLaserImpactScale = 1f;
  [Header("Star Coins")]
  [Tooltip("Where star coins fly to at the end.")]
  [SerializeField] private Transform starCoinTarget;
  [Tooltip("Where star coins stop first, on the way.")]
  [SerializeField] private Transform starCoinFirstTarget;
  [Tooltip("Big star coin set. Used for big fish and non-normal fish.")]
  [SerializeField] private StarCoinSetPool starCoinBigPool;
  [Tooltip("Smallest star coin set.")]
  [SerializeField] private StarCoinSetPool starCoinSmallPoolA;
  [Tooltip("Middle star coin set.")]
  [SerializeField] private StarCoinSetPool starCoinSmallPoolB;
  [Tooltip("The first this many normal fish in the list use the smallest coin set.")]
  [SerializeField, Min(0)] private int normalSmallPoolAThreshold = 3;
  [Tooltip("The next this many normal fish use the middle coin set.")]
  [SerializeField, Min(0)] private int normalSmallPoolBThreshold = 5;
  [Tooltip("Normal fish at this list number or later use the big coin set. 0 = off.")]
  [SerializeField, Min(0)] private int normalBigPoolThreshold = 8;
  [Tooltip("Seconds to wait before star coins show.")]
  [SerializeField, Min(0f)] private float starCoinDelay = 0.5f;
  [Tooltip("How far from an effect fish its star coins appear (pixels).")]
  [SerializeField] private float effectStarCoinOffsetRadius = 30f;
  [Tooltip("Extra distance per pixel of fish width (bigger fish = further).")]
  [SerializeField] private float effectStarCoinOffsetRadiusPerFishWidth = 0.4f;
  [Tooltip("Most distance star coins can appear from an effect fish (pixels).")]
  [SerializeField] private float effectStarCoinOffsetRadiusMax = 120f;
  private bool starCoinTargetMissingLogged;
  internal Transform AnimParent => animParent;

  [Header("Fish Clear (fish tide)")]
  [Tooltip("Cleared fish swim off at least this many times their normal speed (faster if needed to leave in time).")]
  [SerializeField, Min(1f)] private float fishClearSpeedMultiplier = 4f;
  [Tooltip("Cleared fish play their frames this many times faster while rushing off.")]
  [SerializeField, Min(0.1f)] private float fishClearAnimSpeedMultiplier = 2f;
  private const float DefaultFishClearSeconds = 2f; // exitMs when the server leaves it out

  [Header("Playfield")]
  [Tooltip("Playfield rect (Parent1, centred pivot) that server coordinates map onto.")]
  [SerializeField] private RectTransform playfieldRect;

  [Tooltip("Debug view: the fish alive right now. Do not edit.")]
  [SerializeField] private List<BaseFish> activeFishes = new();
  private readonly Dictionary<string, BaseFish> fishById = new();
  private readonly Dictionary<BaseFish, Transform> cachedParents = new();
  private readonly Dictionary<BaseFish, int> cachedSiblingIndices = new();
  private readonly HashSet<string> warnedVariants = new();
  private int mockCounter;

  // Where recently released fish were, so a shot_result that arrives after the
  // fish is gone can still play its payout at the right spot.
  private const float RecentlyRemovedTtl = 5f;
  private readonly Dictionary<string, RemovedFish> recentlyRemoved = new();
  private readonly Queue<(string id, float time)> recentlyRemovedOrder = new();

  private struct RemovedFish
  {
    internal Vector3 position;
    internal FishData data;
  }

  internal Transform[] RockCrabTorpedoGridTargets => rockCrabTorpedoGridTargets;
  internal int RockCrabTorpedoGridColumns => rockCrabTorpedoGridColumns;
  internal Vector2 RockCrabTorpedoOffsetMin => rockCrabTorpedoOffsetMin;
  internal Vector2 RockCrabTorpedoOffsetMax => rockCrabTorpedoOffsetMax;

  private void Awake()
  {
    Instance = this;

    if (playfieldRect != null)
      Playfield.Init(playfieldRect);
    else
      GameLog.Error(LogCategory.Fish, "FishManager.playfieldRect is not assigned. Server fish can't be positioned.");
  }

#if UNITY_EDITOR
  private void Update()
  {
    if (!enableMockSpawning)
      return;

    if (Input.GetKeyDown(KeyCode.M))
      SpawnMockFish();

    if (Input.GetKeyDown(KeyCode.K))
      MockKillRandomFish();

    if (Input.GetKeyDown(KeyCode.F))
      MockToggleFreeze();

    // Shift+E steps the cannon charge 0 -> 25 -> 50 -> 75 -> 100 -> 0 (bar, ball stages, ready button).
    if (Input.GetKeyDown(KeyCode.E) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
      SocketIOManager.Instance?.MockStepEnergy(25.0);
    else if (Input.GetKeyDown(KeyCode.E))
      MockEnergyBoost();

    // A fish tide alert (overlay and wave); M spawns during an F freeze then count as formation
    // fish. Shift+C also runs the old game:fish_clear on every fish.
    if (Input.GetKeyDown(KeyCode.C))
    {
      if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
        ClearFish(activeFishes.ConvertAll(f => f.Id), 2000, "mock");
      OnFormationAlert("mock", 0f);
    }
  }
#endif

  // --------------------------------------------------------
  // SERVER-DRIVEN FISH (ML-FG)
  // --------------------------------------------------------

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

    fish.InitializeFromServer(CreateRuntimeData(template, dto.id, (int)dto.lifespan), path, dto.hitboxRadius, dto.segments);
    Track(fish);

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

    GameLog.Info(LogCategory.Fish, WithEventJson($"Kill {fishId} ({fish.data?.variant}, state {fish.State})"));
    fish.Kill();
  }

  // Effect fish KILL (shot_result with splashHits). The server already resolved every fish:
  // KILL splash fish die inside the effect, MISS_GATE ones flash, REWARD ones are only paid.
  // Everything that dies is locked (unhittable, unpickable) right away.
  internal void PlayEffectKill(EffectFish effectFish, ShotResultPayload result, bool own, float payout)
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
          if (own)
            PlayRewardPayout(hit.fishId, (float)(hit.payout ?? 0));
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
      $"{killed.Count} killed, {damaged.Count} damaged{(own ? "" : " (opponent)")}"));
    effectFish.PlayServerKillEffect(killed, damaged, own, payout);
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

  private const float KilledDespawnGrace = 0.5f; // seconds a killed despawn waits for its shot_result

  private IEnumerator KillAfterDespawnGrace(BaseFish fish, string fishId)
  {
    yield return new WaitForSecondsRealtime(KilledDespawnGrace);

    // Same fish still on screen (not pooled and reused) and not taken over by an effect.
    if (fish == null || fish.Id != fishId || fish.State != FishState.Alive || fish.PendingVisualDeath)
      yield break;

    GameLog.Info(LogCategory.Fish, $"Despawn {fishId} ({fish.data?.variant}): no shot_result in {KilledDespawnGrace:F1}s, killing");
    fish.Kill();
  }

  // game:fish_clear (old fish tide, no longer sent: the server now speeds the old fish up in their
  // own fish_spawned keyframes before a formation). Kept in case it comes back; it no longer
  // starts the tide overlay (game:formation_alert does). The server already removed these fish and sends no
  // fish_despawned for them. Each one stops being hittable or pickable right away (State
  // Leaving, so locks and lasers drop it like any fish that swims off) and rushes along the rest
  // of its path like the escaping torpedo crab, reaching the end within exitMs. Fish already
  // dying, or held by an effect (PendingVisualDeath), finish what they're doing.
  // fishIds null = every fish on screen (the spec always sends the list).
  internal void ClearFish(List<string> fishIds, double exitMs, string reason)
  {
    float exitSeconds = exitMs > 0 ? (float)(exitMs / 1000.0) : DefaultFishClearSeconds;
    IEnumerable<BaseFish> targets = fishIds != null ? ResolveFish(fishIds) : activeFishes.ToArray();

    int rushed = 0, skipped = 0, dropped = 0;
    foreach (var fish in targets)
    {
      if (fish == null || fish.State == FishState.Pooled || fish.State == FishState.Dying || fish.PendingVisualDeath)
      {
        skipped++;
        continue;
      }

      // Not on its path yet (still queued off-screen): nothing to animate.
      if (!fish.IsServerDriven || fish.Path.ProgressAt(ServerClock.NowMs) <= 0.0)
      {
        fish.Release();
        dropped++;
        continue;
      }

      fish.SetAnimationSpeedMultiplier(fishClearAnimSpeedMultiplier);
      fish.DashToPathEnd(fishClearSpeedMultiplier, exitSeconds);
      rushed++;
    }

    int missing = fishIds != null ? fishIds.Count - rushed - skipped - dropped : 0;
    if (RoomFreeze.IsFrozen)
      GameLog.Warn(LogCategory.Fish, WithEventJson(
        $"{FormationFreezeTag} Fish tide clear ({reason ?? "no reason"}) during a room freeze ({RoomFreeze.EndMs - ServerClock.NowMs:F0} ms left): " +
        $"{rushed} frozen fish rush off. The server should hold formations while frozen; any fish it spawns now won't be held"));
    GameLog.Info(LogCategory.Fish, WithEventJson(
      $"Fish clear ({reason ?? "no reason"}, {exitSeconds:F1}s): {rushed} rushed off, {dropped} dropped, " +
      $"{skipped} left to finish, {missing} not on screen{(fishIds == null ? " (no fishIds: cleared all)" : "")}"));
  }

  private IEnumerable<BaseFish> ResolveFish(List<string> fishIds)
  {
    foreach (var id in fishIds)
      if (TryGetFish(id, out var fish))
        yield return fish;
  }

  // Own-shot KILL payout. Works whether the fish is alive, mid-death, or already released.
  internal void PlayKillPayout(string fishId, float payout)
  {
    if (TryGetFish(fishId, out var fish))
    {
      PlayStarCoinsForFish(fish);
      UIManager.Instance?.PlayRainbowWinAnimation(fish, fish.data, payout);
      fish.AddReleaseCallback(() => UIManager.Instance?.PlayCoinBlastForFish(fish));
      return;
    }

    if (!string.IsNullOrEmpty(fishId) && recentlyRemoved.TryGetValue(fishId, out var removed))
      PlayStarCoinsAtPosition(removed.data, removed.position);
  }

  // Own-shot REWARD: the fish stays alive. Coins and the big win on every paid hit
  // (the big win skips normal fish and zero payouts).
  internal void PlayRewardPayout(string fishId, float payout)
  {
    if (!TryGetFish(fishId, out var fish))
      return;

    PlayStarCoinsAtPosition(fish.data, fish.ColliderMidPoint);
    if (fish is ImmortalFish immortal)
    {
      immortal.TriggerWinAnimSpeedBoost();
      // Treasure bowl: the bucket jumps out of its back (no-op for the other immortal fish).
      if (payout > 0f)
        immortal.PlayTreasureBucket();
    }
    UIManager.Instance?.PlayRainbowWinAnimation(fish, fish.data, payout);
  }

  // One fish caught by an electric cannon discharge (ours or an opponent's). Coins only for ours.
  internal void ApplyEnergyBoostKill(EnergyBoostKill kill, bool own)
  {
    if (kill == null || string.IsNullOrEmpty(kill.fishId))
      return;

    float payout = (float)(kill.payout ?? 0);
    // The new kills list omits isDespawned; an immortal fish is still paid and kept.
    bool stays = kill.isDespawned == false ||
      (kill.isDespawned == null && TryGetFish(kill.fishId, out var target) && target is ImmortalFish);
    if (stays)
    {
      // Immortal or special fish: paid, never removed.
      if (own)
        PlayRewardPayout(kill.fishId, payout);
      return;
    }

    if (own)
      PlayKillPayout(kill.fishId, payout);
    KillFish(kill.fishId);
  }

  // --------------------------------------------------------
  // ROOM FREEZE
  // --------------------------------------------------------

  // game:room_unfrozen is sent once, when the room's (possibly extended) freeze ends. One this
  // far before our EndMs means the clocks disagree; it's logged and ignored (endTime ends it).
  private const double UnfreezeToleranceMs = 250;

  // FREEZE ack, game:room_frozen or init's activeFreeze: a new freeze or an extension (same
  // startTime, later endTime). own = we clicked it; cooldownEndMs = userCooldownExpiresAt.
  internal void BeginRoomFreeze(MLFGActiveFreeze freeze, string source, bool own, double cooldownEndMs)
  {
    if (freeze == null || freeze.startTime <= 0)
      return;

    double end = freeze.EndMs;

    // Our personal cooldown, even when the room part below is a repeat.
    if (own)
      UIManager.Instance?.StartFreezeCooldown(cooldownEndMs > 0 ? cooldownEndMs : end);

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
      ReportFormationFreeze(true, source);
    }
    else
    {
      RoomFreeze.Begin(freeze.startTime, freeze.startTime, end, freeze.activatorUserId);
      GameLog.Info(LogCategory.Fish, WithEventJson(
        $"Room frozen ({source}) by {freeze.activatorUserId}: {RoomFreeze.ServerStartMs:F0} -> {RoomFreeze.EndMs:F0} ({RoomFreeze.HeldSpanMs:F0} ms), " +
        $"now {ServerClock.NowMs:F0}, {activeFishes.Count} fish{remaining}"));
      ReportFormationFreeze(true, source);
    }

    UIManager.Instance?.OnRoomFrozen();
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
    ReportFormationFreeze(false, source);
    UIManager.Instance?.OnRoomFreezeEnded(false);
  }

  // A re-init replaces the fish, so there is nothing to shift.
  internal void ResetRoomFreeze()
  {
    RoomFreeze.Clear();
    formationSpawnsDuringFreeze = 0;
    formationSpawnTypesDuringFreeze = null;
    UIManager.Instance?.OnRoomFreezeEnded(true);
  }

  // --------------------------------------------------------
  // FREEZE DURING A FORMATION (diagnostics only)
  // --------------------------------------------------------
  // The server stops its fish simulation during a freeze, formations included. Formation fish we
  // already have but that are queued to spawn later are held unspawned until the unfreeze
  // (ServerPath.IsHeldByFreeze); that's logged here. If the server still spawns or starts a
  // formation while frozen (it shouldn't), those fish swim while the rest are held: we don't drop
  // them (the server owns them and they stay hittable for everyone), we warn. Every line starts
  // with FormationFreezeTag so the case is easy to find in Editor.log or the host's log.
  // Spawned fish carry no formation tag and init doesn't send formationPhaseConfig, so "in a
  // formation" means "within FormationPhaseMs of the last game:formation_alert".
  private const string FormationFreezeTag = "[Freeze in formation]";
  private const double FormationPhaseMs = 55000; // Config.json formationPhaseConfig.phaseDurationMs
  private double formationAlertAtMs = -1;
  private int formationSpawnsDuringFreeze;
  private string formationSpawnTypesDuringFreeze;

  private bool InFormation(out double sinceAlertMs)
  {
    sinceAlertMs = formationAlertAtMs >= 0 ? ServerClock.NowMs - formationAlertAtMs : -1;
    return sinceAlertMs >= 0 && sinceAlertMs < FormationPhaseMs;
  }

  // game:formation_alert: plays the tide overlay (dim, banner, wave wipe) over overlaySeconds
  // (<= 0: UIManager.fishTideDuration); the formation's fish arrive after it.
  internal void OnFormationAlert(string message, float overlaySeconds)
  {
    formationAlertAtMs = ServerClock.NowMs;
    UIManager.Instance?.PlayFishTide(overlaySeconds);
    if (RoomFreeze.IsFrozen)
      GameLog.Warn(LogCategory.Fish, WithEventJson(
        $"{FormationFreezeTag} Formation alert \"{message}\" during a room freeze ({RoomFreeze.EndMs - ServerClock.NowMs:F0} ms left): " +
        "the server should hold formations while frozen; any fish it spawns now won't be held"));
  }

  // A live spawn during the freeze (spawnTime at or after its start), not held. In a formation that's
  // one fish of a wave (up to 20), so only the first is a warning; the rest are counted and summed up
  // at unfreeze.
  private void WarnSpawnDuringFreeze(SpawnedFish dto, ServerPath path)
  {
    string timing = $"spawnTime {path.SpawnTime:F0} >= freeze start {RoomFreeze.HoldMs:F0}, freeze ends {RoomFreeze.EndMs:F0}";
    if (!InFormation(out double sinceAlertMs))
    {
      GameLog.Warn(LogCategory.Fish, WithFishJson($"Fish {dto.id} ({dto.type}) spawned during a room freeze ({timing}); the server should have held it. It won't be frozen", dto));
      return;
    }

    formationSpawnsDuringFreeze++;
    if (formationSpawnTypesDuringFreeze == null)
      formationSpawnTypesDuringFreeze = dto.type;
    else if (!formationSpawnTypesDuringFreeze.Contains(dto.type))
      formationSpawnTypesDuringFreeze += ", " + dto.type;

    string summary = $"{FormationFreezeTag} Formation fish {dto.id} ({dto.type}, {dto.pathType}) spawned during a room freeze, " +
      $"{sinceAlertMs:F0} ms after the formation alert ({timing}). Server didn't pause the formation; this fish swims while the rest are frozen";
    if (formationSpawnsDuringFreeze == 1)
      GameLog.Warn(LogCategory.Fish, WithFishJson(summary + ". Further formation spawns in this freeze are counted and summed up at unfreeze", dto));
    else
      GameLog.Info(LogCategory.Fish, WithFishJson(summary, dto));
  }

  // On every freeze start (which queued fish it holds) and every end (the summary of live spawns).
  private void ReportFormationFreeze(bool starting, string source)
  {
    if (starting)
    {
      formationSpawnsDuringFreeze = 0;
      formationSpawnTypesDuringFreeze = null;
      bool inFormation = InFormation(out double sinceAlertMs);

      // Already received but queued past the freeze start (a staggered wave, spawnDelayMs): held
      // unspawned until the unfreeze, then they come in with the same spacing.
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
      string queuedNote = queued > 0
        ? $"holding {queued} queued fish ({queuedTypes}) unspawned until the unfreeze"
        : "no queued fish to hold";

      if (inFormation)
        GameLog.Warn(LogCategory.Fish, WithEventJson(
          $"{FormationFreezeTag} Room frozen ({source}) by {RoomFreeze.ActivatorUserId} {sinceAlertMs:F0} ms into a formation " +
          $"(phase ~{FormationPhaseMs:F0} ms): {queuedNote}. The server should hold the rest of the formation too"));
      else if (queued > 0)
        GameLog.Info(LogCategory.Fish, WithEventJson($"Room frozen ({source}): {queuedNote}"));
      return;
    }

    if (formationSpawnsDuringFreeze > 0)
      GameLog.Warn(LogCategory.Fish, WithEventJson(
        $"{FormationFreezeTag} Freeze ended ({source}): {formationSpawnsDuringFreeze} formation fish ({formationSpawnTypesDuringFreeze}) " +
        "spawned during it (the server didn't hold the formation) and were never frozen"));
    formationSpawnsDuringFreeze = 0;
    formationSpawnTypesDuringFreeze = null;
  }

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

    recentlyRemoved[id] = new RemovedFish { position = fish.ColliderMidPoint, data = fish.data };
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

  private FishData FindTemplate(string variant)
  {
    if (string.IsNullOrEmpty(variant))
      return null;
    return fishesData.Find(t => t != null && t.variant == variant);
  }

  private FishData CreateRuntimeData(FishData template, string fishId, int duration)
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
      coinBlastScaleMult = template.coinBlastScaleMult,
      fishType = template.fishType,
      fishId = fishId,
      duration = duration
    };
  }

  // --------------------------------------------------------
  // EDITOR MOCK (no backend): same spawn path as the server.
  // M spawns a fish, K kills a random one with a payout.
  // --------------------------------------------------------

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

  [Serializable]
  private class MockConfigRoot
  {
    public List<MockHitbox> fishes;
  }

  private bool TryGetMockHitbox(string type, out MockHitbox hitbox)
  {
    hitbox = null;
    if (mockConfig == null || string.IsNullOrEmpty(type))
      return false;

    if (mockHitboxes == null)
    {
      mockHitboxes = new Dictionary<string, MockHitbox>();
      try
      {
        var root = JsonConvert.DeserializeObject<MockConfigRoot>(mockConfig.text);
        if (root?.fishes != null)
          foreach (var f in root.fishes)
            if (f != null && !string.IsNullOrEmpty(f.type))
              mockHitboxes[f.type] = f;
      }
      catch (Exception e)
      {
        GameLog.Warn(LogCategory.Fish, "mockConfig could not be parsed: " + e.Message);
      }
    }

    return mockHitboxes.TryGetValue(type, out hitbox);
  }

  private const string MockSource = "mock";

  // Counts as our own freeze, so the button timer runs too.
  private void MockToggleFreeze()
  {
    double now = ServerClock.NowMs;
    const double duration = 10000; // matches Config.json freeze.durationMs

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

  private void MockKillRandomFish()
  {
    var alive = activeFishes.FindAll(f => f.State == FishState.Alive);
    if (alive.Count == 0)
      return;

    BaseFish fish = alive[UnityEngine.Random.Range(0, alive.Count)];
    string id = fish.Id;
    fish.Kill();
    PlayKillPayout(id, 10f);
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
      kills.Add(new EnergyBoostKill
      {
        fishId = fish.Id,
        type = fish.data?.variant,
        payout = 10,
        isDespawned = !(fish is ImmortalFish)
      });
    }
    UIManager.Instance?.PlayEnergyBoost(kills, true);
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

  internal void PlayStarCoinsForFish(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return;

    if (fish.data.fishType == FishType.Immortal || fish.data.fishType == FishType.Effect)
      return;

    PlayStarCoinsAtPosition(fish.data, fish.ColliderMidPoint);
  }

  internal void PlayStarCoinsAtPosition(FishData fishData, Vector3 position)
  {
    StarCoinSetPool pool = ResolveStarCoinPool(fishData);
    PlayStarCoinsFromPool(pool, position);
  }

  internal void PlayEffectFishStarCoins(BaseFish effectFish, int affectedCount)
  {
    if (effectFish == null || effectFish.data == null)
      return;

    if (effectFish.data.fishType != FishType.Effect)
      return;

    PlayStarCoinsFromPool(starCoinBigPool, effectFish.ColliderMidPoint);

    int extraCount = Mathf.Clamp(affectedCount, 0, 3);
    float radius = GetEffectStarCoinOffsetRadius(effectFish);
    for (int i = 0; i < extraCount; i++)
    {
      Vector2 offset2D = UnityEngine.Random.insideUnitCircle * radius;
      Vector3 pos = effectFish.ColliderMidPoint + new Vector3(offset2D.x, offset2D.y, 0f);
      PlayStarCoinsFromPool(starCoinBigPool, pos);
    }
  }

  internal void PlayRockCrabTorpedoStarCoins(Vector3 position)
  {
    PlayStarCoinsFromPool(starCoinBigPool, position);
  }

  private StarCoinSetPool ResolveStarCoinPool(FishData fishData)
  {
    if (fishData == null)
      return null;

    if (fishData.fishType != FishType.Normal)
      return starCoinBigPool ?? starCoinSmallPoolA ?? starCoinSmallPoolB;

    int normalIndex = GetNormalVariantIndex(fishData.variant);
    int firstTierCount = Mathf.Max(0, normalSmallPoolAThreshold);
    int secondTierCount = Mathf.Max(0, normalSmallPoolBThreshold);
    int secondTierStart = firstTierCount;
    int secondTierEnd = firstTierCount + secondTierCount;

    if (normalIndex >= 0 && normalIndex < firstTierCount)
      return starCoinSmallPoolA ?? starCoinSmallPoolB ?? starCoinBigPool;

    if (normalIndex >= secondTierStart && normalIndex < secondTierEnd)
      return starCoinSmallPoolB ?? starCoinSmallPoolA ?? starCoinBigPool;

    if (normalBigPoolThreshold > 0 && normalIndex >= normalBigPoolThreshold)
      return starCoinBigPool ?? starCoinSmallPoolB ?? starCoinSmallPoolA;

    return starCoinSmallPoolB ?? starCoinSmallPoolA ?? starCoinBigPool;
  }

  private int GetNormalVariantIndex(string variant)
  {
    if (string.IsNullOrEmpty(variant) || fishesData == null || fishesData.Count == 0)
      return -1;

    int index = 0;
    for (int i = 0; i < fishesData.Count; i++)
    {
      if (fishesData[i] == null || fishesData[i].fishType != FishType.Normal)
        continue;

      if (fishesData[i].variant == variant)
        return index;

      index++;
    }

    return -1;
  }

  private void PlayStarCoinsFromPool(StarCoinSetPool pool, Vector3 position)
  {
    if (starCoinDelay > 0f)
    {
      StartCoroutine(PlayStarCoinsAfterDelay(pool, position, starCoinDelay));
      return;
    }

    PlayStarCoinsFromPoolImmediate(pool, position);
  }

  private IEnumerator PlayStarCoinsAfterDelay(StarCoinSetPool pool, Vector3 position, float delay)
  {
    yield return new WaitForSeconds(delay);
    PlayStarCoinsFromPoolImmediate(pool, position);
  }

  private void PlayStarCoinsFromPoolImmediate(StarCoinSetPool pool, Vector3 position)
  {
    if (!TryEnsureStarCoinTargets())
      return;

    if (pool == null)
      return;

    var view = pool.GetFromPool();
    if (view == null)
      return;

    view.Play(
      position,
      starCoinFirstTarget.position,
      starCoinTarget.position,
      v => pool.ReturnToPool(v)
    );
  }

  private bool TryEnsureStarCoinTargets()
  {
    if (starCoinTarget != null && starCoinFirstTarget != null)
      return true;

    if (!starCoinTargetMissingLogged)
    {
      GameLog.Warn(LogCategory.UI, "Star coin targets not assigned");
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

  // --------------------------------------------------------
  // OLD BACKEND (paused): spawns without a server path (fish do not move).
  // --------------------------------------------------------

  internal FishData ToFishData(Fish backendFish)
  {
    var baseData = FindTemplate(backendFish.variant);
    return baseData != null ? CreateRuntimeData(baseData, backendFish.id, backendFish.lifespan) : null;
  }

  private FishType ParseFishType(string type)
  {
    return type.ToLower() switch
    {
      "normal" => FishType.Normal,
      "special" => FishType.Special,
      "golden" => FishType.Golden,
      "effect" => FishType.Effect,
      "immortal" => FishType.Immortal,
      "jackpot_fish" => FishType.Jackpot_Fish,
      "jackpot_dragon" => FishType.Jackpot_Dragon,
      _ => FishType.Normal
    };
  }

  internal BaseFish SpawnFishFromBackend(FishData data)
  {
    BaseFish fish = GetFishFromType(data.fishType);

    if (fish == null)
    {
      GameLog.Error(LogCategory.Legacy, "Fish Not Found! " + data.variant);
      return null;
    }

    fish.Initialize(data);

    Track(fish);
    return fish;
  }



  internal IReadOnlyList<BaseFish> GetActiveFishes()
  {
    return activeFishes;
  }

}

[Serializable]
public class FishData
{
  [Tooltip("Fish kind. Must match the server's fish type (e.g. king_squid).")]
  public string variant;                 // e.g. "angelfish"
  [Tooltip("Set by the server at spawn. Leave empty.")]
  public string fishId;
  [Tooltip("The fish's swim frames.")]
  public Sprite[] animationFrames;
  [Tooltip("Frames per second.")]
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
  [Tooltip("Old backend: how long the fish lives (ms). Set by the server.")]
  public int duration = 10000;
  [Tooltip("Which group the fish is in. Picks the pool and behavior.")]
  public FishType fishType = FishType.Normal;
  [Tooltip("Show a Spine animation instead of the swim frames.")]
  public FishSpineSettings spine = new FishSpineSettings();
}

// Spine art for a fish. The skeleton is drawn by a SkeletonGraphic child of the fish, placed
// relative to the path point (where the hit circles are), so move it with offset, never the hitbox.
// In the Editor, changes here during Play mode apply to live fish right away (copy them back after).
[Serializable]
public class FishSpineSettings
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

public enum FishType
{
  Normal,
  Golden,
  Special,
  Effect,
  Immortal,
  Jackpot_Fish,
  Jackpot_Dragon
}
