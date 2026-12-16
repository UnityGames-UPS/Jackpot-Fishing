using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

internal class EffectFish : BaseFish
{
  [Tooltip("The bubble whirlpool shown when the bubble crab dies.")]
  [SerializeField] private BubbleWhirlpoolController bubbleWhirlpool;
  [Header("Effect Fish Shared")]
  [Tooltip("Moves the blue blast effect from the fish center.")]
  [SerializeField] private Vector3 blueBlastLocalOffset = Vector3.zero;
  // Was effectScaleMultiplier, which also sized the coin blast; the old blueBlastScaleMultiplier (1) is folded in.
  [Tooltip("Size of the blue blast effect.")]
  [FormerlySerializedAs("effectScaleMultiplier")]
  [SerializeField] private float blueBlastScale = 1.6f;
  [Tooltip("Size of the coin blast on this fish and on every fish its effect kills.")]
  [SerializeField] private float coinBlastScale = 0.6f;
  [Tooltip("Max seconds to wait for torpedoes still flying at this fish.")]
  [SerializeField] private float effectFishTorpedoWaitTimeout = 2f;
  [Tooltip("Flash color on fish that were hit by the effect but did not die.")]
  [SerializeField] private Color splashDamageColor = new Color(1f, 0.35f, 0.35f, 1f); // MISS_GATE splash fish flash
  [Header("Bubble Crab Death")]
  [Tooltip("How far the bubble crab shakes when it dies (pixels).")]
  [SerializeField] private float bubbleCrabShakeRadius = 12f;
  [Tooltip("How fast the bubble crab shakes.")]
  [SerializeField] private float bubbleCrabShakeSpeed = 45f;
  [Tooltip("The whirlpool image under the bubble crab.")]
  [SerializeField] private Image bubbleCrabWhirlpoolImage;
  [Tooltip("Seconds for the whirlpool to fade in.")]
  [SerializeField] private float bubbleCrabWhirlpoolFadeInDuration = 0.2f;
  [Tooltip("Seconds for the whirlpool to spin once.")]
  [SerializeField] private float bubbleCrabWhirlpoolRotateDuration = 1.2f;
  [Tooltip("Shortest time the whirlpool stays (seconds), even if no fish is caught.")]
  [SerializeField] private float bubbleCrabMinWhirlpoolDuration = 1.5f; // whirlpool hold when no fish is caught
  [Tooltip("Makes the bubble ring bigger while the crab dies (x normal).")]
  [SerializeField] private float bubbleCrabSpawnRadiusMultiplier = 2.2f;
  [Tooltip("Seconds to speed up how fast bubbles move inward.")]
  [SerializeField] private float bubbleCrabRadialSpeedLerpDuration = 0.2f;
  [Tooltip("Seconds to speed up how fast bubbles spin.")]
  [SerializeField] private float bubbleCraAngularSpeedLerpDuration = 0.4f;
  [Tooltip("Time between bubbles while the crab dies (x normal). Smaller = more bubbles.")]
  [SerializeField] private float bubbleCrabSpawnIntervalMultiplier = 0.5f;
  [Tooltip("How fast bubbles move inward while the crab dies (x normal).")]
  [SerializeField] private float bubbleCrabRadialSpeedMultiplier = 1.2f;
  [Tooltip("How fast bubbles spin while the crab dies (x normal).")]
  [SerializeField] private float bubbleCrabAngularSpeedMultiplier = 7f;
  [Tooltip("Seconds caught fish swirl around the crab.")]
  [SerializeField] private float affectedFishTravelDuration = 1.2f;
  [Tooltip("How much the swirl circle grows for caught fish (pixels). Negative = pulled in.")]
  [SerializeField] private float affectedFishRadiusOffset = 6f;
  [Tooltip("Seconds caught fish pulse in size at the start.")]
  [SerializeField] private float affectedFishPulseDuration = 0.7f;
  [Tooltip("How much caught fish grow when they pulse (0.08 = 8%).")]
  [SerializeField] private float affectedFishPulseScale = 0.08f;
  [Tooltip("How fast caught fish pulse.")]
  [SerializeField] private float affectedFishPulseScaleSpeed = 8f;
  [Tooltip("How much faster caught fish animate.")]
  [SerializeField] private float affectedFishAnimationSpeedMultiplier = 2f;
  [Tooltip("How fast caught fish circle the crab (degrees per second).")]
  [SerializeField] private float affectedFishAngularSpeed = 720f;
  [Tooltip("Circle speed at the start of the swirl (x the speed above).")]
  [SerializeField] private float affectedFishAngularSpeedMinMultiplier = 0.35f;
  [Tooltip("Circle speed at the end of the swirl (x the speed above).")]
  [SerializeField] private float affectedFishAngularSpeedMaxMultiplier = 1.2f;
  [Tooltip("How fast caught fish spin on the spot (degrees per second).")]
  [SerializeField] private float affectedFishSelfSpinSpeed = 360f;
  [Tooltip("Max seconds to wait for the killing torpedo to land on the bubble crab.")]
  [SerializeField] private float bubbleCrabTorpedoImpactTimeout = 2f;
  [Tooltip("The torpedo shown on the rock crab's back.")]
  [SerializeField] private GameObject rockCrabTorpedoVisual;
  [Header("Rock Crab Death")]
  [Tooltip("How far the rock crab shakes when it dies (pixels).")]
  [SerializeField] private float rockCrabShakeRadius = 10f;
  [Tooltip("How fast the rock crab shakes.")]
  [SerializeField] private float rockCrabShakeSpeed = 40f;
  [Tooltip("Seconds before the rock crab starts firing torpedoes.")]
  [SerializeField] private float rockCrabPreFireDelay = 0.4f;
  [Tooltip("Seconds between each rock crab torpedo.")]
  [SerializeField] private float rockCrabTorpedoInterval = 0.08f;
  [Tooltip("Max seconds to wait for all rock crab torpedoes to land.")]
  [SerializeField] private float rockCrabTorpedoHitTimeout = 2f;
  [Tooltip("How much bigger the rock crab gets before it runs off.")]
  [SerializeField] private float rockCrabEscapeScaleMultiplier = 1.15f;
  [Tooltip("Seconds for that grow.")]
  [SerializeField] private float rockCrabEscapeScaleDuration = 0.2f;
  [Tooltip("Size of the coin blast where each rock crab torpedo lands.")]
  [SerializeField] private float rockCrabTorpedoCoinBlastScaleMultiplier = 1.2f;
  [Tooltip("How fast the rock crab runs off (x its normal swim speed).")]
  [SerializeField] private float rockCrabEscapeSpeedMultiplier = 10f;    // × average path speed (path length / lifespan)
  [Tooltip("How much faster the rock crab animates while running off.")]
  [SerializeField] private float rockCrabEscapeAnimSpeedMultiplier = 2f;
  [Header("Rock Crab Torpedo Visual")]
  [Tooltip("How far the back torpedo rocks side to side (degrees).")]
  [SerializeField] private float rockCrabTorpedoRockAngle = 6f;
  [Tooltip("Seconds for one rock of the back torpedo.")]
  [SerializeField] private float rockCrabTorpedoRockDuration = 0.16f;
  [Header("Blue Fish Death")]
  [Tooltip("How far the blue shark shakes when it dies (pixels).")]
  [SerializeField] private float blueFishShakeRadius = 10f;
  [Tooltip("How fast the blue shark shakes.")]
  [SerializeField] private float blueFishShakeSpeed = 45f;
  [Tooltip("How much faster the blue shark animates when it dies.")]
  [SerializeField] private float blueFishAnimationSpeedMultiplier = 2f;
  [Tooltip("The finish blast starts when the last pulled fish is this close (pixels).")]
  [SerializeField] private float blueFishExplosionDistance = 60f;
  [Tooltip("Seconds to pull caught fish to the blue shark.")]
  [SerializeField] private float blueFishAttractDuration = 1.2f;
  [Tooltip("Shortest pull time (seconds), even for a fish right next to the shark.")]
  [SerializeField] private float blueFishMinAttractDuration = 0.8f; // pull time before the finish can fire, even for a fish right next to the shark
  [Tooltip("How fast pulled fish spin (degrees per second).")]
  [SerializeField] private float blueFishAffectedSpinSpeed = 360f;
  [Tooltip("How thick the lightning between fish is (pixels).")]
  [SerializeField] private float electricLinkHeight = 200f;
  [Tooltip("Seconds each lightning link stays.")]
  [SerializeField] private float electricLinkDuration = 0.35f;
  [Tooltip("Seconds between each new lightning link.")]
  [SerializeField] private float electricChainDelay = 0.1f;
  [Tooltip("How big the electric ball starts before it shrinks (x end size).")]
  [SerializeField] private float electricBallStartScaleMultiplier = 1.4f;
  [Tooltip("End size of the electric ball (x the fish's width).")]
  [SerializeField] private float electricBallTargetSizeMultiplier = 1.5f;
  [Tooltip("Seconds for the electric ball to shrink.")]
  [SerializeField] private float electricBallScaleDownDuration = 0.25f;
  [Tooltip("Extra seconds added after the lightning chain, before the pull ends.")]
  [SerializeField] private float blueFishChainExtraDelayBuffer = 0.15f;
  private Coroutine bubbleCrabShakeRoutine;
  private Coroutine bubbleCrabEffectRoutine;
  private Coroutine blueFishShakeRoutine;
  private Coroutine blueFishEffectRoutine;
  private Coroutine blueBlastRoutine;
  private Coroutine rockCrabShakeRoutine;
  private Coroutine rockCrabEffectRoutine;
  private Tween rockCrabTorpedoRockTween;
  private Tween bubbleCrabWhirlpoolRotateTween;
  private Tween bubbleCrabWhirlpoolFadeTween;
  private Vector3 bubbleCrabBaseLocalPos;
  private Vector3 blueFishBaseLocalPos;
  private Vector3 rockCrabBaseLocalPos;
  private bool bubbleCrabDeathActive;
  private bool bubbleCrabAwaitingTorpedoImpact;
  private bool bubbleCrabTorpedoImpactReceived;
  private bool rockCrabDeathActive;
  private bool rockCrabEscaping;
  private bool rockCrabFinishing;
  private int rockCrabPendingTorpedos;
  private const string BubbleCrabVariant = "sea_anemone";
  private const string BlueFishVariant = "thunder_shark";
  private const string RockCrabVariant = "torpedo_crab";
  private bool blueFishDeathActive;
  private float pendingWinAmount;
  // This effect's star coin sets (own kills only); the gun win text waits for all of them.
  private CoinArrivalGroup effectCoins;
  private enum EffectKind
  {
    BlueBlast,
    ElectricBall
  }

  private struct PooledEffect
  {
    internal ImageAnimation anim;
    internal bool pooled;
    internal EffectKind kind;
  }
  private struct PooledLink
  {
    internal ElectricLinkEffectView view;
    internal bool pooled;
  }
  private readonly Dictionary<BaseFish, PooledEffect> blueFishBallByTarget = new Dictionary<BaseFish, PooledEffect>();
  private readonly List<PooledEffect> blueFishTransientEffects = new List<PooledEffect>();
  private readonly List<PooledLink> blueFishLinkEffects = new List<PooledLink>();
  private readonly Dictionary<BaseFish, Coroutine> blueFishMoveRoutines = new Dictionary<BaseFish, Coroutine>();
  private readonly Dictionary<BaseFish, Coroutine> blueFishSpinRoutines = new Dictionary<BaseFish, Coroutine>();
  private int blueFishMovingCount;
  private float blueFishMoveStartTime;
  private bool blueFishMoveWindowStarted;
  private float blueFishMoveArrivalTime;
  private bool blueFishFinishTriggered;
  private bool blueFishCoinBlastPlayed;
  private BaseFish blueFishLastTarget;
  private List<BaseFish> blueFishEffectTargets = new List<BaseFish>();
  private readonly List<float> pendingEffectBonusWins = new List<float>();
  private float pendingEffectTotalBet;
  private int rockCrabBonusWinIndex;
  private int rockCrabTorpedoFiredCount;

  // Set per kill by PlayServerKillEffect. Defaults suit the legacy callers (own kill, no extras).
  private bool effectIsOwn = true;                                  // coins and win only for our kills
  private readonly List<BaseFish> damagedFishes = new List<BaseFish>(); // MISS_GATE splash fish
  // Fish this effect kills, with their ids (fish are pooled). If the effect ends early (this fish
  // released mid-routine), the ones it never finished are faded out on reset, instead of staying
  // frozen and unshootable for good.
  private readonly List<(BaseFish fish, string id)> effectVictims = new List<(BaseFish, string)>();
  private const float BlueBlastMaxSeconds = 3f; // the blast's completion callback is the only other way out

  internal static bool IsEffectVariant(string variant) =>
    variant == RockCrabVariant || variant == BlueFishVariant || variant == BubbleCrabVariant;

  // ML-JF: the server already decided who dies (killed) and who survived the roll (damaged);
  // this only plays the effect, with client-side targets and timings. payout is the
  // consolidated win (0 for an opponent's kill).
  internal void PlayServerKillEffect(List<BaseFish> killed, List<BaseFish> damaged, bool own, float payout)
  {
    if (data == null)
      return;

    effectIsOwn = own;
    effectVictims.Clear();
    if (killed != null)
      foreach (var fish in killed)
        if (fish != null)
          effectVictims.Add((fish, fish.Id));
    damagedFishes.Clear();
    if (damaged != null)
      damagedFishes.AddRange(damaged);
    SetPendingWinAmount(own ? payout : 0f);
    effectCoins = own ? new CoinArrivalGroup() : null;

    switch (data.variant)
    {
      case RockCrabVariant: TriggerRockCrabDeath(killed); break;
      case BlueFishVariant: TriggerBlueFishDeath(killed); break; // damaged fish get no flash
      case BubbleCrabVariant: TriggerBubbleCrabDeath(killed); break;
    }
  }

  private void PlayDamageOnSurvivors()
  {
    foreach (var fish in damagedFishes)
    {
      if (fish != null && fish.State == FishState.Alive)
        fish.StartCoroutine(fish.DamageAnimation(splashDamageColor));
    }
    damagedFishes.Clear();
  }

  internal override void Initialize(FishData data)
  {
    base.Initialize(data);
    SetupEffectVisuals();
  }

  // ML-JF spawns go through InitializeFromServer, which never calls Initialize.
  protected override void OnServerSpawned()
  {
    SetupEffectVisuals();
  }

  private void SetupEffectVisuals()
  {
    pendingWinAmount = 0f;
    effectCoins = null;
    pendingEffectBonusWins.Clear();
    pendingEffectTotalBet = 0f;
    rockCrabBonusWinIndex = 0;
    rockCrabTorpedoFiredCount = 0;
    UpdateRockCrabTorpedoVisual(data.variant == RockCrabVariant);
    StartBubbleCrabWhirlpool();
  }

  internal override void ResetFish()
  {
    FinishStrandedVictims();
    bubbleCrabDeathActive = false;
    bubbleCrabAwaitingTorpedoImpact = false;
    bubbleCrabTorpedoImpactReceived = false;
    rockCrabDeathActive = false;
    rockCrabEscaping = false;
    rockCrabFinishing = false;
    rockCrabPendingTorpedos = 0;
    StopRockCrabTorpedoRocking();
    StopBubbleCrabWhirlpoolImage();
    if (bubbleCrabShakeRoutine != null)
    {
      StopCoroutine(bubbleCrabShakeRoutine);
      bubbleCrabShakeRoutine = null;
    }
    if (bubbleCrabEffectRoutine != null)
    {
      StopCoroutine(bubbleCrabEffectRoutine);
      bubbleCrabEffectRoutine = null;
    }
    if (rockCrabShakeRoutine != null)
    {
      StopCoroutine(rockCrabShakeRoutine);
      rockCrabShakeRoutine = null;
    }
    if (rockCrabEffectRoutine != null)
    {
      StopCoroutine(rockCrabEffectRoutine);
      rockCrabEffectRoutine = null;
    }
    ResetBlueFishEffects();
    if (blueBlastRoutine != null)
    {
      StopCoroutine(blueBlastRoutine);
      blueBlastRoutine = null;
    }
    if (bubbleWhirlpool != null)
    {
      bubbleWhirlpool.SetSpawnRadiusMultiplier(1f);
      bubbleWhirlpool.ResetSpawnInterval();
      bubbleWhirlpool.ResetRadialSpeed();
      bubbleWhirlpool.ResetAngularSpeed();
    }
    bubbleWhirlpool?.StopAndClear();
    UpdateRockCrabTorpedoVisual(false);
    pendingWinAmount = 0f;
    effectCoins = null;
    pendingEffectBonusWins.Clear();
    pendingEffectTotalBet = 0f;
    rockCrabBonusWinIndex = 0;
    rockCrabTorpedoFiredCount = 0;
    effectIsOwn = true;
    damagedFishes.Clear();
    base.ResetFish();
  }

  private void FinishStrandedVictims()
  {
    foreach (var (fish, id) in effectVictims)
    {
      if (fish == null || fish.Id != id || fish.State != FishState.Alive || !fish.PendingVisualDeath)
        continue;

      GameLog.Warn(LogCategory.Fish, $"Effect {Id} ({data?.variant}) ended early; fading out its victim {id} ({fish.data?.variant})");
      fish.PendingVisualDeath = false;
      fish.ForceDespawn();
    }
    effectVictims.Clear();
  }

  private void UpdateRockCrabTorpedoVisual(bool setActive)
  {
    if (rockCrabTorpedoVisual == null)
      return;

    rockCrabTorpedoVisual.SetActive(setActive);
    if (setActive)
      StartRockCrabTorpedoRocking();
    else
      StopRockCrabTorpedoRocking();
  }

  private void StartRockCrabTorpedoRocking()
  {
    if (rockCrabTorpedoVisual == null)
      return;
    if (rockCrabDeathActive || isDespawning)
      return;
    if (!rockCrabTorpedoVisual.activeInHierarchy)
      return;

    StopRockCrabTorpedoRocking();

    Transform visualTransform = rockCrabTorpedoVisual.transform;
    visualTransform.localRotation = Quaternion.Euler(0f, 0f, -rockCrabTorpedoRockAngle);
    rockCrabTorpedoRockTween = visualTransform
      .DOLocalRotate(new Vector3(0f, 0f, rockCrabTorpedoRockAngle), rockCrabTorpedoRockDuration)
      .SetEase(Ease.Linear)
      .SetLoops(-1, LoopType.Yoyo);
  }

  private void StopRockCrabTorpedoRocking()
  {
    if (rockCrabTorpedoRockTween != null)
    {
      rockCrabTorpedoRockTween.Kill();
      rockCrabTorpedoRockTween = null;
    }
    if (rockCrabTorpedoVisual != null)
      rockCrabTorpedoVisual.transform.localRotation = Quaternion.identity;
  }

  private void StartBubbleCrabWhirlpool()
  {
    if (data == null || data.variant != BubbleCrabVariant)
      return;

    if (bubbleWhirlpool == null)
      bubbleWhirlpool = GetComponent<BubbleWhirlpoolController>();

    if (bubbleWhirlpool == null)
      return;

    bubbleWhirlpool.Begin();
  }

  internal void TriggerBubbleCrabDeath(List<BaseFish> affectedFishes)
  {
    if (data == null || data.variant != BubbleCrabVariant)
      return;

    if (bubbleCrabDeathActive)
      return;

    bubbleCrabDeathActive = true;
    bubbleCrabAwaitingTorpedoImpact = false;
    bubbleCrabTorpedoImpactReceived = false;
    MarkPendingDeath();
    StopPathMovement();
    FishManager.Instance?.MoveToAnimParent(this);


    if (bubbleCrabEffectRoutine != null)
      StopCoroutine(bubbleCrabEffectRoutine);
    bubbleCrabEffectRoutine = StartCoroutine(BubbleCrabEffectRoutine(affectedFishes));
  }

  internal void TriggerRockCrabDeath(List<BaseFish> affectedFishes)
  {
    if (data == null || data.variant != RockCrabVariant)
      return;

    if (rockCrabDeathActive)
      return;

    rockCrabTorpedoFiredCount = 0;
    rockCrabDeathActive = true;
    MarkPendingDeath();
    StopPathMovement();
    FishManager.Instance?.MoveToAnimParent(this);
    StopRockCrabTorpedoRocking();

    if (rockCrabEffectRoutine != null)
      StopCoroutine(rockCrabEffectRoutine);
    rockCrabEffectRoutine = StartCoroutine(RockCrabEffectRoutine(affectedFishes));
  }

  internal override void OnTorpedoImpact()
  {
    base.OnTorpedoImpact();
  }

  private IEnumerator BubbleCrabShakeRoutine()
  {
    while (bubbleCrabDeathActive)
    {
      float x = Mathf.PerlinNoise(Time.time * bubbleCrabShakeSpeed, 0f) * 2f - 1f;
      float y = Mathf.PerlinNoise(0f, Time.time * bubbleCrabShakeSpeed) * 2f - 1f;
      Vector3 offset = new Vector3(x, y, 0f) * bubbleCrabShakeRadius;
      transform.localPosition = bubbleCrabBaseLocalPos + offset;
      yield return null;
    }

    transform.localPosition = bubbleCrabBaseLocalPos;
  }

  private IEnumerator BubbleCrabEffectRoutine(List<BaseFish> affectedFishes)
  {
    yield return StartCoroutine(WaitForIncomingTorpedos());
    bubbleCrabBaseLocalPos = transform.localPosition;
    if (blueBlastRoutine != null)
      StopCoroutine(blueBlastRoutine);
    blueBlastRoutine = StartCoroutine(PlayBlueBlastEffectRoutine());
    yield return blueBlastRoutine;
    yield return new WaitForSecondsRealtime(0.5f);

    if (bubbleWhirlpool == null)
      bubbleWhirlpool = GetComponent<BubbleWhirlpoolController>();

    if (bubbleWhirlpool != null)
    {
      bubbleWhirlpool.StopAndClear();
      bubbleWhirlpool.SetSpawnRadiusMultiplier(bubbleCrabSpawnRadiusMultiplier);
      bubbleWhirlpool.SetSpawnIntervalMultiplier(bubbleCrabSpawnIntervalMultiplier);
      bubbleWhirlpool.LerpRadialSpeedMultiplier(
        bubbleCrabRadialSpeedMultiplier,
        bubbleCrabRadialSpeedLerpDuration
      );
      bubbleWhirlpool.LerpAngularSpeedMultiplier(
        bubbleCrabAngularSpeedMultiplier,
        bubbleCraAngularSpeedLerpDuration
      );
      bubbleWhirlpool.Begin();
    }
    
    StartBubbleCrabWhirlpoolImage();
    float whirlpoolStartTime = Time.time;
    PlayDamageOnSurvivors();
    if (bubbleCrabShakeRoutine != null)
      StopCoroutine(bubbleCrabShakeRoutine);
    bubbleCrabShakeRoutine = StartCoroutine(BubbleCrabShakeRoutine());

    if (bubbleCrabAwaitingTorpedoImpact)
    {
      float timer = 0f;
      float timeout = Mathf.Max(0f, bubbleCrabTorpedoImpactTimeout);
      while (!bubbleCrabTorpedoImpactReceived && timer < timeout)
      {
        timer += Time.deltaTime;
        yield return null;
      }
    }

    SetAnimationSpeedMultiplier(3f);
    List<BaseFish> validTargets = CollectAffectedTargets(affectedFishes);

    int remaining = validTargets.Count;
    if (remaining > 0)
    {
      foreach (var fish in validTargets)
        StartCoroutine(OrbitAffectedFishAroundCrab(fish, () => remaining--));

      yield return new WaitUntil(() => remaining <= 0);
    }

    // The whirlpool stays up for a minimum time even when nothing was caught (all MISS_GATE).
    float hold = bubbleCrabMinWhirlpoolDuration - (Time.time - whirlpoolStartTime);
    if (hold > 0f)
      yield return new WaitForSeconds(hold);

    // Coins first, so the win (played by the coin blast) waits for them.
    if (effectIsOwn)
      FishManager.Instance?.PlayEffectFishStarCoins(this, validTargets.Count, effectCoins);
    PlayCoinBlast(this);

    foreach (var fish in validTargets)
    {
      fish.PendingVisualDeath = false;
      PlayCoinBlast(fish);
      fish.ForceDespawn();
    }

    bubbleCrabDeathActive = false;
    PendingVisualDeath = false;
    ForceDespawn();
  }

  private IEnumerator RockCrabShakeRoutine()
  {
    while (rockCrabDeathActive)
    {
      float x = Mathf.PerlinNoise(Time.time * rockCrabShakeSpeed, 0f) * 2f - 1f;
      float y = Mathf.PerlinNoise(0f, Time.time * rockCrabShakeSpeed) * 2f - 1f;
      Vector3 offset = new Vector3(x, y, 0f) * rockCrabShakeRadius;
      transform.localPosition = rockCrabBaseLocalPos + offset;
      yield return null;
    }

    transform.localPosition = rockCrabBaseLocalPos;
  }

  private IEnumerator RockCrabEffectRoutine(List<BaseFish> affectedFishes)
  {
    yield return StartCoroutine(WaitForIncomingTorpedos());

    rockCrabBaseLocalPos = transform.localPosition;
    if (rockCrabShakeRoutine != null)
      StopCoroutine(rockCrabShakeRoutine);
    rockCrabShakeRoutine = StartCoroutine(RockCrabShakeRoutine());

    List<BaseFish> validTargets = CollectAffectedTargets(affectedFishes);

    if (rockCrabPreFireDelay > 0f)
      yield return new WaitForSeconds(rockCrabPreFireDelay);

    if (isDespawning || !rockCrabDeathActive)
      yield break;

    rockCrabPendingTorpedos = 0;
    int targetCount = validTargets.Count;
    // Screen grid: one point per column (FishManager.RockCrabTorpedoGridTargets). Server positions are ignored.
    List<Vector3> torpedoTargets = GetRockCrabTorpedoTargets();
    // No targets: skip the launch but still finish, so the killed fish don't hang.
    int torpedoCount = torpedoTargets.Count > 0 ? 3 : 0;
    for (int i = 0; i < torpedoCount; i++)
    {
      if (isDespawning || !rockCrabDeathActive)
        break;

      rockCrabPendingTorpedos++;
      Vector3 targetPos = torpedoTargets[i % torpedoTargets.Count];
      FireRockCrabTorpedo(targetPos);
      if (i == torpedoCount - 1 && rockCrabTorpedoVisual != null)
      {
        rockCrabTorpedoVisual.SetActive(false);
        StopRockCrabTorpedoRocking();
      }
      if (rockCrabTorpedoInterval > 0f)
        yield return new WaitForSeconds(rockCrabTorpedoInterval);
    }

    if (rockCrabPendingTorpedos > 0)
    {
      float timer = 0f;
      float timeout = Mathf.Max(0f, rockCrabTorpedoHitTimeout);
      while (rockCrabPendingTorpedos > 0 && timer < timeout)
      {
        if (isDespawning || !rockCrabDeathActive)
          yield break;
        timer += Time.deltaTime;
        yield return null;
      }
    }

    TryPlayPendingWin();
    PlayDamageOnSurvivors();

    for (int i = 0; i < targetCount; i++)
    {
      var fish = validTargets[i];
      if (fish == null)
        continue;
      fish.PendingVisualDeath = false;
      fish.ForceDespawn();
    }

    if (rockCrabTorpedoVisual != null)
    {
      rockCrabTorpedoVisual.SetActive(false);
      StopRockCrabTorpedoRocking();
    }

    rockCrabFinishing = true;
    rockCrabDeathActive = false;
    // PendingVisualDeath stays set until the dash, so a late kill or despawn can't fade the crab.
    yield return new WaitForSecondsRealtime(1f);
    yield return StartCoroutine(RockCrabEscapeScaleRoutine());
    StartRockCrabEscape();
  }

  private void FireRockCrabTorpedo(Vector3 targetPos)
  {
    if (CrabTorpedoPool.Instance == null)
      return;

    if (isDespawning || !rockCrabDeathActive)
      return;

    var torpedo = CrabTorpedoPool.Instance.GetFromPool();
    if (torpedo == null)
      return;

    Vector3 launchPos = rockCrabTorpedoVisual != null
      ? rockCrabTorpedoVisual.transform.position
      : transform.position;
    torpedo.transform.SetPositionAndRotation(launchPos, Quaternion.identity);
    torpedo.SetCoinBlastScaleMultiplier(rockCrabTorpedoCoinBlastScaleMultiplier);
    rockCrabTorpedoFiredCount++;
    // Fish are pooled: a torpedo still flying after this crab is gone must not count toward (or
    // drop star coins for) whatever fish reuses this object.
    string crabId = Id;
    torpedo.InitToPosition(targetPos, pos =>
    {
      if (Id == crabId)
        OnRockCrabTorpedoHit(pos);
    });
    PlayRockCrabLaunchBlast(launchPos);
  }

  private void OnRockCrabTorpedoHit(Vector3 impactPosition)
  {
    if (rockCrabPendingTorpedos > 0)
      rockCrabPendingTorpedos--;

    if (effectIsOwn)
      FishManager.Instance?.PlayRockCrabTorpedoStarCoins(impactPosition, effectCoins);
  }

  private List<Vector3> GetRockCrabTorpedoTargets()
  {
    if (FishManager.Instance == null)
      return new List<Vector3>();

    Transform[] gridTargets = FishManager.Instance.RockCrabTorpedoGridTargets;
    if (gridTargets == null || gridTargets.Length == 0)
      return new List<Vector3>();

    int columns = Mathf.Max(1, FishManager.Instance.RockCrabTorpedoGridColumns);
    int rows = gridTargets.Length / columns;
    if (rows <= 0)
      return new List<Vector3>();

    Vector3 crabPos = transform.position;
    Vector2 offsetMin = FishManager.Instance.RockCrabTorpedoOffsetMin;
    Vector2 offsetMax = FishManager.Instance.RockCrabTorpedoOffsetMax;
    float minX = Mathf.Min(offsetMin.x, offsetMax.x);
    float maxX = Mathf.Max(offsetMin.x, offsetMax.x);
    float minY = Mathf.Min(offsetMin.y, offsetMax.y);
    float maxY = Mathf.Max(offsetMin.y, offsetMax.y);

    int closestColumn = FindClosestRockCrabColumn(columns, rows, crabPos, gridTargets);
    List<int> columnOrder = BuildRockCrabColumnOrder(columns, rows, crabPos, gridTargets);
    List<Vector3> targets = new List<Vector3>(columns);
    for (int orderIndex = 0; orderIndex < columnOrder.Count; orderIndex++)
    {
      int col = columnOrder[orderIndex];
      int chosenRow = col == closestColumn
        ? FindFarthestRowForColumn(col, rows, columns, crabPos, gridTargets)
        : Random.Range(0, rows);
      if (chosenRow < 0)
        continue;

      int index = chosenRow * columns + col;
      if (index < 0 || index >= gridTargets.Length)
        continue;

      Transform anchor = gridTargets[index];
      if (anchor == null)
        continue;

      Vector3 pos = anchor.position;
      float offsetX = Random.Range(minX, maxX);
      float offsetY = Random.Range(minY, maxY);
      if (offsetX != 0f)
        offsetX *= Random.value < 0.5f ? -1f : 1f;
      if (offsetY != 0f)
        offsetY *= Random.value < 0.5f ? -1f : 1f;
      pos += new Vector3(offsetX, offsetY, 0f);

      targets.Add(pos);
    }

    return targets;
  }

  private int FindClosestRockCrabColumn(
    int columns,
    int rows,
    Vector3 crabPos,
    Transform[] gridTargets
  )
  {
    float minDistance = float.MaxValue;
    List<int> bestColumns = new List<int>();

    for (int col = 0; col < columns; col++)
    {
      float sum = 0f;
      int count = 0;
      for (int row = 0; row < rows; row++)
      {
        int index = row * columns + col;
        if (index < 0 || index >= gridTargets.Length)
          continue;
        Transform anchor = gridTargets[index];
        if (anchor == null)
          continue;
        sum += Vector3.Distance(crabPos, anchor.position);
        count++;
      }

      float avg = count > 0 ? sum / count : float.MaxValue;
      if (avg < minDistance - 0.01f)
      {
        minDistance = avg;
        bestColumns.Clear();
        bestColumns.Add(col);
      }
      else if (Mathf.Abs(avg - minDistance) <= 0.01f)
      {
        bestColumns.Add(col);
      }
    }

    if (bestColumns.Count == 0)
      return -1;

    return bestColumns[Random.Range(0, bestColumns.Count)];
  }

  private List<int> BuildRockCrabColumnOrder(
    int columns,
    int rows,
    Vector3 crabPos,
    Transform[] gridTargets
  )
  {
    List<float> columnDistances = new List<float>(columns);
    List<int> columnIndices = new List<int>(columns);

    for (int col = 0; col < columns; col++)
    {
      float sum = 0f;
      int count = 0;
      for (int row = 0; row < rows; row++)
      {
        int index = row * columns + col;
        if (index < 0 || index >= gridTargets.Length)
          continue;
        Transform anchor = gridTargets[index];
        if (anchor == null)
          continue;
        sum += Vector3.Distance(crabPos, anchor.position);
        count++;
      }

      float avg = count > 0 ? sum / count : 0f;
      columnDistances.Add(avg);
      columnIndices.Add(col);
    }

    float min = float.MaxValue;
    float max = float.MinValue;
    for (int i = 0; i < columnDistances.Count; i++)
    {
      min = Mathf.Min(min, columnDistances[i]);
      max = Mathf.Max(max, columnDistances[i]);
    }

    const float nearEqualThreshold = 0.5f;
    if (Mathf.Abs(max - min) <= nearEqualThreshold)
    {
      for (int i = columnIndices.Count - 1; i > 0; i--)
      {
        int swapIndex = Random.Range(0, i + 1);
        int temp = columnIndices[i];
        columnIndices[i] = columnIndices[swapIndex];
        columnIndices[swapIndex] = temp;
      }
      return columnIndices;
    }

    columnIndices.Sort((a, b) => columnDistances[b].CompareTo(columnDistances[a]));
    return columnIndices;
  }

  private int FindFarthestRowForColumn(
    int col,
    int rows,
    int columns,
    Vector3 crabPos,
    Transform[] gridTargets
  )
  {
    float maxDist = float.MinValue;
    List<int> bestRows = new List<int>();
    for (int row = 0; row < rows; row++)
    {
      int index = row * columns + col;
      if (index < 0 || index >= gridTargets.Length)
        continue;
      Transform anchor = gridTargets[index];
      if (anchor == null)
        continue;

      float dist = Vector3.Distance(crabPos, anchor.position);
      if (dist > maxDist + 0.01f)
      {
        maxDist = dist;
        bestRows.Clear();
        bestRows.Add(row);
      }
      else if (Mathf.Abs(dist - maxDist) <= 0.01f)
      {
        bestRows.Add(row);
      }
    }

    if (bestRows.Count == 0)
      return -1;

    return bestRows[Random.Range(0, bestRows.Count)];
  }


  private IEnumerator RockCrabEscapeScaleRoutine()
  {
    float duration = Mathf.Max(0.01f, rockCrabEscapeScaleDuration);
    float halfDuration = duration * 0.5f;
    Vector3 baseScale = transform.localScale;
    Vector3 targetScale = baseScale * Mathf.Max(0.01f, rockCrabEscapeScaleMultiplier);

    Tween upTween = transform
      .DOScale(targetScale, halfDuration)
      .SetEase(Ease.OutBack);
    yield return upTween.WaitForCompletion();

    Tween downTween = transform
      .DOScale(baseScale, halfDuration)
      .SetEase(Ease.InBack);
    yield return downTween.WaitForCompletion();
  }

  private void PlayRockCrabLaunchBlast(Vector3 pos)
  {
    if (OrangeBlastEffectPool.Instance == null)
      return;

    var blast = OrangeBlastEffectPool.Instance.GetFromPool();
    blast.transform.SetPositionAndRotation(pos, Quaternion.identity);
    blast.PlayOnce(() =>
    {
      if (OrangeBlastEffectPool.Instance != null)
        OrangeBlastEffectPool.Instance.ReturnToPool(blast);
    });
  }

  // The crab doesn't die: it races off along the rest of its server path, animation sped up.
  private void StartRockCrabEscape()
  {
    rockCrabEscaping = true;
    rockCrabFinishing = false;
    SetAnimationSpeedMultiplier(rockCrabEscapeAnimSpeedMultiplier);
    DashToPathEnd(rockCrabEscapeSpeedMultiplier); // Leaving from here: Kill() is a no-op
    PendingVisualDeath = false;
  }

  internal bool IsTorpedoTargetable =>
    !rockCrabDeathActive && !rockCrabFinishing && !rockCrabEscaping;
    
  internal bool IgnoreExpiredCleanup =>
    PendingVisualDeath ||
    bubbleCrabDeathActive ||
    blueFishDeathActive ||
    rockCrabDeathActive ||
    rockCrabFinishing ||
    rockCrabEscaping;

  private IEnumerator WaitForIncomingTorpedos()
  {
    if (ActiveTorpedoCount <= 0)
      yield break;

    float timer = 0f;
    float timeout = Mathf.Max(0f, effectFishTorpedoWaitTimeout);
    while (ActiveTorpedoCount > 0 && timer < timeout)
    {
      if (isDespawning)
        yield break;
      timer += Time.deltaTime;
      yield return null;
    }
  }

  internal void TriggerBlueFishDeath(List<BaseFish> affectedFishes)
  {
    if (data == null || data.variant != BlueFishVariant)
      return;

    if (blueFishDeathActive)
      return;

    blueFishDeathActive = true;
    MarkPendingDeath();
    StopPathMovement();
    FishManager.Instance?.MoveToAnimParent(this);

    blueFishBaseLocalPos = transform.localPosition;

    if (blueFishEffectRoutine != null)
      StopCoroutine(blueFishEffectRoutine);
    blueFishEffectRoutine = StartCoroutine(BlueFishEffectRoutine(affectedFishes));
  }

  private void CacheAndReparentAffectedFish(BaseFish fish)
  {
    if (fish == null)
      return;

    FishManager.Instance?.MoveToAnimParent(fish);
  }

  private List<BaseFish> CollectAffectedTargets(List<BaseFish> affectedFishes)
  {
    List<BaseFish> validTargets = new List<BaseFish>();
    if (affectedFishes == null)
      return validTargets;

    foreach (var fish in affectedFishes)
    {
      if (fish == null || fish == this || fish.State != FishState.Alive)
        continue;

      fish.MarkPendingDeath();
      fish.SetAlpha(1f);
      fish.StopPathMovement();
      CacheAndReparentAffectedFish(fish);
      validTargets.Add(fish);
    }

    return validTargets;
  }

  private IEnumerator OrbitAffectedFishAroundCrab(BaseFish fish, System.Action onComplete)
  {
    if (fish == null)
    {
      onComplete?.Invoke();
      yield break;
    }

    Vector3 crabPos = transform.position;
    Vector3 startPos = fish.transform.position;
    Vector3 offset = startPos - crabPos;
    float startRadius = Mathf.Max(0.01f, offset.magnitude);
    float targetRadius = startRadius + affectedFishRadiusOffset;
    float angle = Mathf.Atan2(offset.y, offset.x);
    int angularSign = bubbleWhirlpool != null
      ? bubbleWhirlpool.GetAngularDirectionSign()
      : 1;
    int scaleSign = 1;
    if (bubbleWhirlpool != null)
    {
      Vector3 lossyScale = bubbleWhirlpool.transform.lossyScale;
      float xSign = Mathf.Sign(lossyScale.x);
      float ySign = Mathf.Sign(lossyScale.y);
      if (xSign == 0f) xSign = 1f;
      if (ySign == 0f) ySign = 1f;
      scaleSign = xSign * ySign < 0f ? -1 : 1;
    }
    float angularSpeedRad = affectedFishAngularSpeed * angularSign * scaleSign * Mathf.Deg2Rad;
    Vector3 baseScale = fish.transform.localScale;
    fish.SetAnimationSpeedMultiplier(affectedFishAnimationSpeedMultiplier);
    float timer = 0f;
    float duration = Mathf.Max(0.01f, affectedFishTravelDuration);

    while (timer < duration && fish != null)
    {
      timer += Time.deltaTime;
      crabPos = transform.position;
      float t = Mathf.Clamp01(timer / duration);
      float radius = Mathf.Lerp(startRadius, targetRadius, t);
      float angularSpeedScale = Mathf.Lerp(
        affectedFishAngularSpeedMinMultiplier,
        affectedFishAngularSpeedMaxMultiplier,
        t
      );
      angle += angularSpeedRad * angularSpeedScale * Time.deltaTime;

      Vector3 pos = crabPos + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
      fish.transform.position = pos;
      fish.transform.Rotate(0f, 0f, affectedFishSelfSpinSpeed * Time.deltaTime);

      if (timer <= affectedFishPulseDuration)
      {
        float pulse01 = (Mathf.Sin(timer * affectedFishPulseScaleSpeed - (Mathf.PI * 0.5f)) + 1f) * 0.5f;
        float scalePulse = 1f + pulse01 * affectedFishPulseScale;
        fish.transform.localScale = baseScale * scalePulse;
      }
      else
      {
        fish.transform.localScale = baseScale;
      }

      yield return null;
    }

    if (fish != null)
    {
      fish.transform.localScale = baseScale;
      fish.SetAnimationSpeedMultiplier(1f);
    }

    onComplete?.Invoke();
  }

  private IEnumerator BlueFishEffectRoutine(List<BaseFish> affectedFishes)
  {
    yield return StartCoroutine(WaitForIncomingTorpedos());

    List<BaseFish> validTargets = CollectAffectedTargets(affectedFishes);
    blueFishFinishTriggered = false;
    blueFishCoinBlastPlayed = false;
    blueFishLastTarget = validTargets.Count > 0 ? validTargets[validTargets.Count - 1] : null;
    blueFishEffectTargets = validTargets;

    if (blueBlastRoutine != null)
      StopCoroutine(blueBlastRoutine);
    blueBlastRoutine = StartCoroutine(PlayBlueBlastEffectRoutine());
    yield return blueBlastRoutine;
    StartBlueFishShake();
    blueBlastRoutine = null;

    SetAnimationSpeedMultiplier(blueFishAnimationSpeedMultiplier);

    if (validTargets.Count > 0)
      yield return StartCoroutine(ChainLightningRoutine(validTargets));

    if (!blueFishCoinBlastPlayed)
    {
      if (effectIsOwn)
        FishManager.Instance?.PlayEffectFishStarCoins(this, validTargets.Count, effectCoins);
      PlayCoinBlast(this);
      foreach (var fish in validTargets)
        PlayCoinBlast(fish);
    }

    foreach (var fish in validTargets)
    {
      if (fish == null)
        continue;
      fish.PendingVisualDeath = false;
      fish.ForceDespawn();
    }

    blueFishDeathActive = false;
    PendingVisualDeath = false;
    ForceDespawn();
    StopBlueFishShake();
  }

  private IEnumerator ChainLightningRoutine(List<BaseFish> targets)
  {
    blueFishMovingCount = 0;
    blueFishMoveStartTime = 0f;
    blueFishMoveWindowStarted = false;
    blueFishMoveArrivalTime = 0f;

    float chainStepDuration = electricLinkDuration + Mathf.Max(0f, electricChainDelay);
    float chainTime = targets.Count * chainStepDuration;
    blueFishMoveArrivalTime = Time.time + blueFishAttractDuration + chainTime + blueFishChainExtraDelayBuffer;

    BaseFish source = this;
    for (int i = 0; i < targets.Count; i++)
    {
      if (blueFishFinishTriggered)
        break;
      BaseFish target = targets[i];
      if (target == null)
        continue;

      SpawnElectricBall(target);
      yield return StartCoroutine(PlayElectricLinkRoutine(source, target));
      StartMovingAffectedFish(source);

      source = target;

      if (electricChainDelay > 0f)
        yield return new WaitForSeconds(electricChainDelay);
    }

    if (!blueFishFinishTriggered)
      StartMovingAffectedFish(source);

    if (!blueFishFinishTriggered && blueFishMovingCount > 0)
      yield return new WaitUntil(() => blueFishMovingCount <= 0);
  }

  private void StartBlueFishShake()
  {
    if (blueFishShakeRoutine != null)
      StopCoroutine(blueFishShakeRoutine);
    blueFishShakeRoutine = StartCoroutine(BlueFishShakeRoutine());
  }

  private void StopBlueFishShake()
  {
    if (blueFishShakeRoutine != null)
    {
      StopCoroutine(blueFishShakeRoutine);
      blueFishShakeRoutine = null;
    }
    transform.localPosition = blueFishBaseLocalPos;
  }

  private IEnumerator BlueFishShakeRoutine()
  {
    while (blueFishDeathActive)
    {
      float x = Mathf.PerlinNoise(Time.time * blueFishShakeSpeed, 0f) * 2f - 1f;
      float y = Mathf.PerlinNoise(0f, Time.time * blueFishShakeSpeed) * 2f - 1f;
      Vector3 offset = new Vector3(x, y, 0f) * blueFishShakeRadius;
      transform.localPosition = blueFishBaseLocalPos + offset;
      yield return null;
    }

    transform.localPosition = blueFishBaseLocalPos;
  }

  private IEnumerator PlayBlueBlastEffectRoutine()
  {
    if (BlueBlastEffectPool.Instance == null)
    {
      yield break;
    }

    bool pooled;
    ImageAnimation effect = GetBlueBlastEffect(out pooled);
    if (effect == null)
    {
      yield break;
    }

    effect.transform.SetParent(transform, false);
    effect.transform.localPosition = blueBlastLocalOffset;
    effect.transform.localScale = Vector3.one * blueBlastScale;
    blueFishTransientEffects.Add(new PooledEffect
    {
      anim = effect,
      pooled = pooled,
      kind = EffectKind.BlueBlast
    });

    bool finished = false;
    System.Action handleComplete = () => finished = true;
    effect.OnAnimationComplete = null;
    effect.OnAnimationComplete += handleComplete;
    effect.StartAnimation();

    // Bounded: if the blast never reports completion (disabled mid-play, no frames), the effect
    // would wait here forever and its victims would never be finished.
    float giveUpAt = Time.time + BlueBlastMaxSeconds;
    yield return new WaitUntil(() => finished || Time.time > giveUpAt);
    if (!finished)
      GameLog.Warn(LogCategory.Fish, $"Effect {Id} ({data?.variant}): blue blast never completed, going on");

    effect.OnAnimationComplete -= handleComplete;
    ReturnBlueBlastEffect(effect, pooled);
    blueFishTransientEffects.RemoveAll(entry => entry.anim == effect);
  }

  private IEnumerator PlayElectricLinkRoutine(BaseFish from, BaseFish to)
  {
    if (ElectricLinkEffectPool.Instance == null || from == null || to == null)
      yield break;

    bool pooled;
    ElectricLinkEffectView linkView = GetElectricLinkEffect(out pooled);
    if (linkView == null)
      yield break;

    Transform parent = FishManager.Instance != null && FishManager.Instance.AnimParent != null
      ? FishManager.Instance.AnimParent
      : (transform.parent != null ? transform.parent : transform);
    linkView.transform.SetParent(parent, false);
    linkView.transform.SetAsLastSibling();
    linkView.StartAnimation();
    blueFishLinkEffects.Add(new PooledLink { view = linkView, pooled = pooled });

    float timer = 0f;
    float duration = Mathf.Max(0.01f, electricLinkDuration);
    while (timer < duration && from != null && to != null)
    {
      timer += Time.deltaTime;
      Vector3 start = from.ColliderMidPoint;
      Vector3 end = to.ColliderMidPoint;
      linkView.UpdateLink(start, end, electricLinkHeight);

      yield return null;
    }

    ReturnElectricLinkEffect(linkView, pooled);
    blueFishLinkEffects.RemoveAll(entry => entry.view == linkView);
  }

  private void SpawnElectricBall(BaseFish target)
  {
    if (ElectricBallEffectPool.Instance == null || target == null)
      return;

    if (blueFishBallByTarget.ContainsKey(target))
      return;

    bool pooled;
    ImageAnimation anim = GetElectricBallEffect(out pooled);
    if (anim == null)
      return;

    anim.transform.SetParent(target.transform, false);
    RectTransform ballRect = anim.GetComponent<RectTransform>();
    if (ballRect != null)
    {
      ballRect.localPosition = Vector3.zero;
      ballRect.localRotation = Quaternion.identity;

      Vector3 targetScale = GetElectricBallTargetScale(target, ballRect);
      Vector3 startScale = targetScale * Mathf.Max(0.01f, electricBallStartScaleMultiplier);
      ballRect.localScale = startScale;
      StartCoroutine(ScaleElectricBallRoutine(ballRect, startScale, targetScale));
    }

    anim.StartAnimation();
    blueFishBallByTarget[target] = new PooledEffect
    {
      anim = anim,
      pooled = pooled,
      kind = EffectKind.ElectricBall
    };

    StartSpinForTarget(target);
  }

  private Vector3 GetElectricBallTargetScale(BaseFish target, RectTransform ballRect)
  {
    Vector2 fishSize = target.Rect != null ? target.Rect.sizeDelta : Vector2.one * 100f;
    Vector2 ballSize = ballRect.sizeDelta;
    if (ballSize.x <= 0f || ballSize.y <= 0f)
      ballSize = Vector2.one * 100f;

    float targetWidth = fishSize.x * Mathf.Max(0.01f, electricBallTargetSizeMultiplier);
    float scale = targetWidth / ballSize.x;
    return Vector3.one * Mathf.Max(0.01f, scale);
  }

  private ImageAnimation GetBlueBlastEffect(out bool pooled)
  {
    var pool = BlueBlastEffectPool.Instance;
    if (pool != null)
    {
      pooled = true;
      return pool.GetFromPool();
    }

    pooled = false;
    return null;
  }

  private void ReturnBlueBlastEffect(ImageAnimation effect, bool pooled)
  {
    if (effect == null)
      return;

    if (pooled && BlueBlastEffectPool.Instance != null)
    {
      effect.StopAnimation();
      BlueBlastEffectPool.Instance.ReturnToPool(effect);
      return;
    }

    Destroy(effect.gameObject);
  }

  private ElectricLinkEffectView GetElectricLinkEffect(out bool pooled)
  {
    var pool = ElectricLinkEffectPool.Instance;
    if (pool != null)
    {
      pooled = true;
      return pool.GetFromPool();
    }

    pooled = false;
    return null;
  }

  private void ReturnElectricLinkEffect(ElectricLinkEffectView effect, bool pooled)
  {
    if (effect == null)
      return;

    if (pooled && ElectricLinkEffectPool.Instance != null)
    {
      effect.StopAnimation();
      ElectricLinkEffectPool.Instance.ReturnToPool(effect);
      return;
    }

    Destroy(effect.gameObject);
  }

  private ImageAnimation GetElectricBallEffect(out bool pooled)
  {
    var pool = ElectricBallEffectPool.Instance;
    if (pool != null)
    {
      pooled = true;
      return pool.GetFromPool();
    }

    pooled = false;
    return null;
  }

  private void ReturnElectricBallEffect(ImageAnimation effect, bool pooled)
  {
    if (effect == null)
      return;

    if (pooled && ElectricBallEffectPool.Instance != null)
    {
      effect.StopAnimation();
      ElectricBallEffectPool.Instance.ReturnToPool(effect);
      return;
    }

    Destroy(effect.gameObject);
  }

  private IEnumerator ScaleElectricBallRoutine(RectTransform ballRect, Vector3 start, Vector3 target)
  {
    float timer = 0f;
    float duration = Mathf.Max(0.01f, electricBallScaleDownDuration);
    while (timer < duration && ballRect != null)
    {
      timer += Time.deltaTime;
      float t = Mathf.Clamp01(timer / duration);
      ballRect.localScale = Vector3.Lerp(start, target, t);
      yield return null;
    }

    if (ballRect != null)
      ballRect.localScale = target;
  }

  private void StartSpinForTarget(BaseFish target)
  {
    if (target == null || blueFishSpinRoutines.ContainsKey(target))
      return;

    Coroutine routine = StartCoroutine(SpinAffectedFishRoutine(target));
    blueFishSpinRoutines[target] = routine;
  }

  private void StopSpinForTarget(BaseFish target)
  {
    if (target == null)
      return;

    if (blueFishSpinRoutines.TryGetValue(target, out var routine) && routine != null)
      StopCoroutine(routine);
    blueFishSpinRoutines.Remove(target);
  }

  private IEnumerator SpinAffectedFishRoutine(BaseFish target)
  {
    while (blueFishDeathActive && target != null)
    {
      target.transform.Rotate(0f, 0f, blueFishAffectedSpinSpeed * Time.deltaTime);
      yield return null;
    }
    if (target != null)
      blueFishSpinRoutines.Remove(target);
  }

  private void StartMovingAffectedFish(BaseFish fish)
  {
    if (fish == null || fish == this)
      return;

    if (blueFishMoveRoutines.ContainsKey(fish))
      return;

    if (!blueFishMoveWindowStarted)
    {
      blueFishMoveWindowStarted = true;
      blueFishMoveStartTime = Time.time;
      if (blueFishMoveArrivalTime <= 0f)
        blueFishMoveArrivalTime = blueFishMoveStartTime + blueFishAttractDuration;
    }

    float remaining = blueFishMoveArrivalTime - Time.time;
    float duration = Mathf.Max(0.1f, remaining);
    Coroutine routine = StartCoroutine(MoveAffectedFishToBlueRoutine(fish, duration));
    blueFishMoveRoutines[fish] = routine;
    blueFishMovingCount++;
  }

  private IEnumerator MoveAffectedFishToBlueRoutine(BaseFish fish, float duration)
  {
    Vector3 startPos = fish.transform.position;
    Vector3 targetPos = transform.position;
    float timer = 0f;

    while (timer < duration && fish != null)
    {
      timer += Time.deltaTime;
      float t = Mathf.Clamp01(timer / duration);
      fish.transform.position = Vector3.Lerp(startPos, targetPos, t);
      // The min pull time keeps a fish that starts right next to the shark from finishing at once.
      if (!blueFishFinishTriggered &&
          fish == blueFishLastTarget &&
          Time.time - blueFishMoveStartTime >= blueFishMinAttractDuration &&
          blueFishExplosionDistance > 0f &&
          Vector3.Distance(fish.transform.position, targetPos) <= blueFishExplosionDistance)
      {
        TriggerBlueFishFinish();
      }
      yield return null;
    }

    if (fish != null)
      fish.transform.position = targetPos;

    StopSpinForTarget(fish);

    blueFishMoveRoutines.Remove(fish);
    blueFishMovingCount = Mathf.Max(0, blueFishMovingCount - 1);
  }

  private void TriggerBlueFishFinish()
  {
    if (blueFishCoinBlastPlayed)
      return;

    blueFishFinishTriggered = true;
    blueFishCoinBlastPlayed = true;

    foreach (var pair in blueFishMoveRoutines)
    {
      if (pair.Value != null)
        StopCoroutine(pair.Value);
    }
    blueFishMoveRoutines.Clear();
    blueFishMovingCount = 0;

    foreach (var pair in blueFishSpinRoutines)
    {
      if (pair.Value != null)
        StopCoroutine(pair.Value);
    }
    blueFishSpinRoutines.Clear();

    if (blueFishEffectTargets != null)
    {
      if (effectIsOwn)
        FishManager.Instance?.PlayEffectFishStarCoins(this, blueFishEffectTargets.Count, effectCoins);
      PlayCoinBlast(this);
      foreach (var fish in blueFishEffectTargets)
        PlayCoinBlast(fish);
    }
  }

  private void ResetBlueFishEffects()
  {
    blueFishDeathActive = false;

    if (blueFishShakeRoutine != null)
    {
      StopCoroutine(blueFishShakeRoutine);
      blueFishShakeRoutine = null;
    }
    if (blueFishEffectRoutine != null)
    {
      StopCoroutine(blueFishEffectRoutine);
      blueFishEffectRoutine = null;
    }

    foreach (var pair in blueFishMoveRoutines)
    {
      if (pair.Value != null)
        StopCoroutine(pair.Value);
    }
    blueFishMoveRoutines.Clear();

    foreach (var pair in blueFishSpinRoutines)
    {
      if (pair.Value != null)
        StopCoroutine(pair.Value);
    }
    blueFishSpinRoutines.Clear();

    foreach (var pair in blueFishBallByTarget)
    {
      ReturnElectricBallEffect(pair.Value.anim, pair.Value.pooled);
    }
    blueFishBallByTarget.Clear();
    blueFishMovingCount = 0;
    blueFishMoveStartTime = 0f;
    blueFishMoveWindowStarted = false;
    blueFishMoveArrivalTime = 0f;

    for (int i = blueFishTransientEffects.Count - 1; i >= 0; i--)
    {
      var entry = blueFishTransientEffects[i];
      if (entry.kind == EffectKind.BlueBlast)
        ReturnBlueBlastEffect(entry.anim, entry.pooled);
    }
    blueFishTransientEffects.Clear();

    for (int i = blueFishLinkEffects.Count - 1; i >= 0; i--)
    {
      var entry = blueFishLinkEffects[i];
      ReturnElectricLinkEffect(entry.view, entry.pooled);
    }
    blueFishLinkEffects.Clear();
  }

  private void PlayCoinBlast(BaseFish fish)
  {
    if (!effectIsOwn) // opponents' kills: effect visuals only
      return;

    if (fish == null || fish.data == null)
    {
      Debug.LogError("Fish Data not found");
      return;
    }

    var coinAnimation = CoinBlastAnimPool.Instance.GetFromPool();
    if (coinAnimation == null)
    {
      Debug.LogError("coinAnimation not found");
      return;
    }

    Vector3 pos = fish.ColliderMidPoint;
    coinAnimation.transform.SetPositionAndRotation(pos, Quaternion.identity);
    coinAnimation.transform.localScale = Vector3.one * coinBlastScale;
    TryPlayPendingWin();
  }

  private void PlayCoinBlast(BaseFish fish, float scaleMultiplier)
  {
    if (!effectIsOwn) // opponents' kills: effect visuals only
      return;

    if (fish == null || fish.data == null)
    {
      Debug.LogError("Fish Data not found");
      return;
    }

    var coinAnimation = CoinBlastAnimPool.Instance.GetFromPool();
    if (coinAnimation == null)
    {
      Debug.LogError("coinAnimation not found");
      return;
    }

    Vector3 pos = fish.ColliderMidPoint;
    coinAnimation.transform.SetPositionAndRotation(pos, Quaternion.identity);
    coinAnimation.transform.localScale = Vector3.one * Mathf.Max(0.01f, scaleMultiplier);
    TryPlayPendingWin();
  }

  internal void SetPendingWinAmount(float amount)
  {
    pendingWinAmount = amount;
  }

  private void TryPlayPendingWin()
  {
    if (pendingWinAmount <= 0f)
      return;

    float amount = pendingWinAmount;
    pendingWinAmount = 0f;
    RewardEffectsManager.Instance?.PlayRainbowWin(this, this.data, amount);
    RewardEffectsManager.Instance?.PlayFishWinText(ColliderMidPoint, data, amount);
    // Gun text once every coin set this effect launched has landed (torpedo impacts included).
    (effectCoins ?? new CoinArrivalGroup()).SetWin(amount);
  }

  internal void SetPendingEffectBonusWins(List<float> bonusWins, float totalBet)
  {
    pendingEffectBonusWins.Clear();
    if (bonusWins != null)
      pendingEffectBonusWins.AddRange(bonusWins);
    pendingEffectTotalBet = totalBet;
    rockCrabBonusWinIndex = 0;
  }

  private float GetNextRockCrabBonusWin()
  {
    if (pendingEffectBonusWins.Count == 0)
      return 0f;

    if (rockCrabBonusWinIndex >= pendingEffectBonusWins.Count)
      return 0f;

    float amount = pendingEffectBonusWins[rockCrabBonusWinIndex];
    rockCrabBonusWinIndex++;
    return amount;
  }

  private void StartBubbleCrabWhirlpoolImage()
  {
    if (bubbleCrabWhirlpoolImage == null)
      return;

    bubbleCrabWhirlpoolImage.gameObject.SetActive(true);
    bubbleCrabWhirlpoolImage.color = new Color(
      bubbleCrabWhirlpoolImage.color.r,
      bubbleCrabWhirlpoolImage.color.g,
      bubbleCrabWhirlpoolImage.color.b,
      0f
    );
    bubbleCrabWhirlpoolImage.rectTransform.localRotation = Quaternion.identity;

    bubbleCrabWhirlpoolFadeTween?.Kill();
    bubbleCrabWhirlpoolRotateTween?.Kill();

    bubbleCrabWhirlpoolFadeTween = bubbleCrabWhirlpoolImage
      .DOFade(0.8f, bubbleCrabWhirlpoolFadeInDuration)
      .SetEase(Ease.OutQuad);
    bubbleCrabWhirlpoolRotateTween = bubbleCrabWhirlpoolImage.rectTransform
      .DORotate(new Vector3(0f, 0f, -360f), bubbleCrabWhirlpoolRotateDuration, RotateMode.FastBeyond360)
      .SetEase(Ease.Linear)
      .SetLoops(-1);
  }

  private void StopBubbleCrabWhirlpoolImage()
  {
    bubbleCrabWhirlpoolFadeTween?.Kill();
    bubbleCrabWhirlpoolRotateTween?.Kill();
    bubbleCrabWhirlpoolFadeTween = null;
    bubbleCrabWhirlpoolRotateTween = null;

    if (bubbleCrabWhirlpoolImage == null)
      return;

    bubbleCrabWhirlpoolImage.rectTransform.localRotation = Quaternion.identity;
    bubbleCrabWhirlpoolImage.gameObject.SetActive(false);
  }
}
