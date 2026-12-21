using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Serialization;
using DG.Tweening;
using Spine.Unity;

// A server hit circle in server px (point-in-circle, same test as the backend).
internal struct HitCircle
{
  internal Vector2 center;
  internal float radius;
}

internal enum FishState
{
  Pooled,  // in the pool, not on screen
  Alive,   // swimming and hittable
  Dying,   // server confirmed a kill; playing the death animation
  Leaving  // left the screen / expired; fading out while still swimming
}

// Fish lifecycle:  Pooled -> Alive -> (Dying | Leaving) -> Release() -> Pooled
//
// - Kill()  : the server said the fish is dead. Only from Alive.
// - Leave() : the fish expired or swam off. Only from Alive.
// - Release(): the single, idempotent exit back to the pool. Death/leave tweens call it from
//   OnKill, which DOTween also fires on completion, so it runs even if a tween is killed early.
//   A watchdog in Update releases fish whose death animation never reported back.
//
// Server-driven fish position themselves every frame from ServerClock.NowMs and their
// ServerPath.
internal class BaseFish : MonoBehaviour
{
  private const double HeadingLookAhead = 0.01; // matches the reference client's heading sample
  private const double DefaultDashLifespanMs = 30000;
  private const float DefaultHitboxRadius = 40f; // mock client's fallback
  // How far the head may move between this frame's sample and a hit test later in the frame (px).
  private const float HeadSampleSlackPx = 120f;
  // An effect should finish its fish in well under this. Past it the effect was cut short and the
  // fish would sit frozen and unshootable for good, so the watchdog fades it out.
  private const float MaxPendingDeathSeconds = 15f;

  [Tooltip("This fish's art and settings. Filled when the fish spawns.")]
  [SerializeField] internal FishData data;

  // Wire these on the prefab. Missing ones are filled from this object in Awake/OnValidate.
  [Header("References")]
  [Tooltip("The image that shows the fish.")]
  [SerializeField] protected Image fishImage;
  [Tooltip("Plays the fish's frames.")]
  [SerializeField] protected ImageAnimation imageAnimation;
  [Tooltip("Optional: draws Spine fish. Empty = made the first time this fish shows Spine art.")]
  [SerializeField] private SkeletonGraphic spineGraphic;
  [Tooltip("This fish's RectTransform.")]
  [SerializeField] private RectTransform rect;
  [FormerlySerializedAs("torpedoViewportPadding")]
  [Tooltip("Extra space around the screen edge for counting the fish as on screen (part of the screen, tiny number).")]
  [SerializeField] private float viewportPadding = 0.0005f;

  [Header("Server Movement")]
  [Tooltip("How fast the fish turns at path corners (degrees per second).")]
  [SerializeField] private float turnSpeed = 540f;      // deg/s, smooths heading changes at path corners
  [Tooltip("How much the fish must move sideways before it flips to face the other way.")]
  [SerializeField] private float flipThreshold = 0.15f; // |dir.x| needed to flip facing, avoids flapping on vertical runs

  [Header("Despawn")]
  [Tooltip("Seconds to fade out when the fish swims off.")]
  [SerializeField] private float leaveFadeDuration = 0.25f;
  [Tooltip("Seconds to fade out after dying.")]
  [SerializeField] private float deathFadeDuration = 0.15f;
  [Tooltip("Safety limit: remove the fish after this many seconds if its death animation gets stuck.")]
  [SerializeField] private float maxDeathDuration = 8f; // watchdog for death animations that never complete

  internal FishState State { get; private set; } = FishState.Pooled;
  internal string Id => data?.fishId;
  internal ServerPath Path { get; private set; }
  internal bool IsServerDriven => Path != null;
  internal float HitboxRadius { get; private set; } // head radius, server px
  // A hit circle overlaps the playfield (Playfield.Width x 1080) (server space, same as the server and bullets).
  internal bool IsVisibleInViewport { get; private set; }

  internal RectTransform Rect => rect;

  // An effect (or a kill waiting on its shot result) has claimed this fish: KillFish / RemoveFish
  // ignore it so a late despawn can't cut the effect short.
  internal bool PendingVisualDeath { get; set; }
  private float pendingDeathSince;
  // Torpedoes still flying at this fish.
  internal int ActiveTorpedoCount { get; private set; }

  // Shorthands for State checks.
  internal bool isDespawning => State != FishState.Alive;
  internal bool finalized => State == FishState.Pooled;

  // Center of the hit circles as last placed (the pivot for single-circle fish). Uses the placed
  // circles, not the path, so it stays put once the fish is frozen by a kill.
  internal Vector3 HitMidPoint
  {
    get
    {
      if (activeCircleCount <= 1)
        return transform.position;
      Vector3 sum = Vector3.zero;
      for (int i = 0; i < activeCircleCount; i++)
        sum += transform.TransformPoint(circleLocal[i]);
      return sum / activeCircleCount;
    }
  }

  protected Tween damageTween;
  // Resting alpha (0.25 when the torpedo can't lock this fish). The spawn fade-in and the hit
  // flash end on it, so neither undims a dimmed fish.
  private float restAlpha = 1f;
  private Tween fadeInTween;
  protected bool movementFrozen;

  // Path dash (torpedo crab escape): a local progress that runs ahead of the server clock.
  private double? frozenProgress; // where StopPathMovement held the fish
  private double? dashProgress;
  private double dashRate;        // progress per second

  private Tween lifecycleTween;
  private Action released;
  private float baseAnimationSpeed;
  private int aliveSinceFrame;
  private float exitStartedAt;
  private bool facingRight;
  private bool hasPose;

  // Spine fish draw with spineGraphic instead of fishImage/imageAnimation (FishData.spine).
  private bool spineActive;
  private float spineSpeedMultiplier = 1f;
  private float spineCueLastTime; // swim-loop time last frame, to catch the frame it passes data.spine.cueTime
  private static readonly HashSet<string> spineWarnedVariants = new HashSet<string>();

  // The graphic that shows the fish right now: fades, hit tints and alpha go through it.
  protected Graphic fishGraphic => spineActive ? (Graphic)spineGraphic : fishImage;

  // True when the Spine swim loop times this fish's effect (data.spine.cueTime): OnSpineCue fires.
  protected bool HasSpineCue => spineActive && data.spine.cueTime >= 0f;

  // Held in place by a room freeze. Its swim animation keeps playing, but effects (bubbles) stop.
  protected bool IsRoomFrozen => IsServerDriven && Path.IsHeldByFreeze;

  // Hitboxes come from the spawn (hitboxRadius, or segments on multi-circle fish). Bullets, picking
  // and aiming all test them in server space (GetHitCircles); no physics colliders.
  private static readonly List<HitCircle> circleScratch = new List<HitCircle>(8);
  private HitSegment[] segments;
  // Each circle's center in this fish's local space as last placed (the head is the pivot), so a
  // fish frozen by a kill or an effect keeps its circles where it stopped.
  private Vector2[] circleLocal = new Vector2[1];
  private int activeCircleCount;
  private bool pickable;
  // Every circle lies within reach (offset + radius) of the head; with this frame's head position
  // a hit test can skip fish that are clearly too far away.
  private float reach;
  // Torpedo/laser aim circle: the biggest trailing segment (the body), not the head.
  private int aimCircleIndex;
  private Vector2 headServerPos;
  private int headSampleFrame = -1;

  protected virtual void Awake()
  {
    ResolveReferences();
  }

#if UNITY_EDITOR
  protected virtual void OnValidate() => ResolveReferences();
#endif

  // Fallbacks for references not wired on the prefab (null-checked, never per spawn).
  private void ResolveReferences()
  {
    if (fishImage == null)
      fishImage = GetComponent<Image>();
    if (imageAnimation == null)
      imageAnimation = GetComponent<ImageAnimation>();
    if (rect == null)
      rect = GetComponent<RectTransform>();
  }

  #region Spawn

  // Server-driven spawn. The fish is placed on its path before its first frame.
  internal void InitializeFromServer(FishData visual, ServerPath path, float hitboxRadius, List<HitSegment> serverSegments)
  {
    Path = path;
    SetSegments(hitboxRadius, serverSegments);
    BeginLife(visual);
    UpdateServerMovement();
    OnServerSpawned();
  }

  protected virtual void OnServerSpawned() { }

  private void BeginLife(FishData visual)
  {
    data = visual;
    released = null;
    State = FishState.Alive;
    aliveSinceFrame = Time.frameCount;
    movementFrozen = false;
    hasPose = false;
    IsVisibleInViewport = false;
    PrepareCircles();
    ResetDeathState();
    SetupVisuals();
  }

  private void SetupVisuals()
  {
    imageAnimation.StopAnimation();
    baseAnimationSpeed = data.animationSpeed;

    // The pivot moves the art relative to the path point; the hit circles stay on it.
    // Spine fish keep the rect too: effects read its size.
    rect.pivot = data.pivot;
    rect.sizeDelta = data.spriteSize;

    spineActive = TrySetupSpine();
    fishImage.enabled = !spineActive;
    if (!spineActive)
    {
      if (spineGraphic != null)
        spineGraphic.gameObject.SetActive(false);
      imageAnimation.SetAnimationData(data.animationFrames, data.animationSpeed, data.loop);
      imageAnimation.StartAnimation();
    }

    restAlpha = GunModeManager.Instance != null ? GunModeManager.Instance.RestAlphaFor(this) : 1f;
    fishGraphic.color = new Color(1, 1, 1, 0);
    fadeInTween = fishGraphic.DOFade(restAlpha, 0.2f).SetUpdate(true);
  }
  #endregion

  #region Spine

  // Shows data.spine's skeleton playing its swim loop. False (sprite frames are used) when Spine
  // is off for this fish or its settings are incomplete.
  private bool TrySetupSpine()
  {
    FishSpineSettings settings = data.spine;
    if (settings == null || !settings.enabled)
      return false;

    if (settings.skeletonData == null || string.IsNullOrEmpty(settings.swimAnimation))
    {
      WarnSpineOnce("Skeleton Data or Swim Animation is empty");
      return false;
    }

    Spine.SkeletonData skeletonData = settings.skeletonData.GetSkeletonData(true);
    Spine.Animation swim = skeletonData?.FindAnimation(settings.swimAnimation);
    if (swim == null)
    {
      WarnSpineOnce($"swim animation '{settings.swimAnimation}' not found");
      return false;
    }

    EnsureSpineGraphic(settings.skeletonData);
    spineGraphic.gameObject.SetActive(true);
    // One pool holds several kinds (e.g. king squid and golden shark), so swap skeletons as needed.
    if (spineGraphic.skeletonDataAsset != settings.skeletonData || !spineGraphic.IsValid)
    {
      spineGraphic.skeletonDataAsset = settings.skeletonData;
      spineGraphic.Initialize(true);
    }

    Spine.Skeleton skeleton = spineGraphic.Skeleton;
    Spine.Skin skin = string.IsNullOrEmpty(settings.skin) ? null : skeletonData.FindSkin(settings.skin);
    if (skin == null && !string.IsNullOrEmpty(settings.skin))
      WarnSpineOnce($"skin '{settings.skin}' not found, using the default");
    skeleton.SetSkin(skin);
    skeleton.SetSlotsToSetupPose();

    Spine.AnimationState state = spineGraphic.AnimationState;
    state.ClearTracks();
    skeleton.SetToSetupPose();
    Spine.TrackEntry entry = state.SetAnimation(0, swim, true);
    if (settings.randomStartTime && swim.Duration > 0f)
      entry.TrackTime = UnityEngine.Random.Range(0f, swim.Duration);

    spineSpeedMultiplier = 1f;
    spineGraphic.timeScale = settings.timeScale;
    spineGraphic.color = Color.white;
    ApplySpineLayout();
    spineGraphic.Update(0f); // pose it before the first draw
    spineCueLastTime = entry.AnimationTime;
    return true;
  }

  // Made once per fish instance, the first time it shows Spine art (fish are pooled and reused).
  private void EnsureSpineGraphic(SkeletonDataAsset skeletonData)
  {
    if (spineGraphic != null)
      return;

    Material material = FishManager.Instance != null ? FishManager.Instance.SpineFishMaterial : null;
    spineGraphic = SkeletonGraphic.NewSkeletonGraphicGameObject(skeletonData, transform, material);
    spineGraphic.name = "Spine";
    spineGraphic.gameObject.layer = gameObject.layer;
    spineGraphic.transform.SetAsFirstSibling(); // child VFX (bubbles etc.) stay on top
    spineGraphic.raycastTarget = false;          // picking uses the hit circles
    spineGraphic.UnscaledTime = true;
  }

  // Places the skeleton relative to the fish's center point (the path point, where the hit circles
  // are). The fish's facing flip and path rotation apply on top.
  private void ApplySpineLayout()
  {
    FishSpineSettings settings = data.spine;
    Transform t = spineGraphic.transform;
    t.localPosition = new Vector3(settings.offset.x, settings.offset.y, 0f);
    t.localRotation = Quaternion.Euler(0f, 0f, settings.rotation);
    t.localScale = new Vector3(settings.flipX ? -settings.scale : settings.scale, settings.scale, 1f);
  }

  private void WarnSpineOnce(string problem)
  {
    if (spineWarnedVariants.Add(data.variant ?? ""))
      GameLog.Warn(LogCategory.Fish, $"Spine fish '{data.variant}': {problem}; showing its sprite frames instead");
  }

  private void ResetSpine()
  {
    spineActive = false;
    spineSpeedMultiplier = 1f;
    if (spineGraphic == null)
      return;

    spineGraphic.DOKill();
    spineGraphic.color = Color.white;
    if (spineGraphic.IsValid)
      spineGraphic.AnimationState.ClearTracks();
    spineGraphic.gameObject.SetActive(false);
  }
  #endregion

  #region Per frame

  private void Update()
  {
    if (State == FishState.Pooled)
      return;

    if (IsServerDriven && !movementFrozen && (State == FishState.Alive || State == FishState.Leaving))
      UpdateServerMovement();

    if ((State == FishState.Dying || State == FishState.Leaving) &&
        Time.unscaledTime - exitStartedAt > maxDeathDuration)
    {
      GameLog.Warn(LogCategory.Fish, $"Exit watchdog released fish | variant={data?.variant} | id={Id} | state={State}");
      Release();
      return;
    }

    // Time.time, not unscaled: a hidden browser tab doesn't advance it, so effects paused in
    // the background aren't cut short when the tab comes back.
    if (PendingVisualDeath && State == FishState.Alive && Time.time - pendingDeathSince > MaxPendingDeathSeconds)
    {
      GameLog.Warn(LogCategory.Fish, $"Effect watchdog: {Id} ({data?.variant}) held by an effect for over {MaxPendingDeathSeconds:F0}s, fading it out");
      PendingVisualDeath = false;
      ForceDespawn();
      return;
    }

#if UNITY_EDITOR
    // Live tuning: data.spine is the template's settings, so Inspector edits in Play mode show at once.
    if (spineActive && data?.spine != null)
    {
      ApplySpineLayout();
      spineGraphic.timeScale = data.spine.timeScale * spineSpeedMultiplier;
    }
#endif

    if (HasSpineCue && (State == FishState.Alive || State == FishState.Leaving))
      UpdateSpineCue();

    UpdateViewportVisibility();
    OnCustomUpdate();
  }

  protected virtual void OnCustomUpdate() { }

  // Calls OnSpineCue once per swim loop, on the frame the loop passes data.spine.cueTime. It reads
  // the skeleton's own clock, so it stays in step with timeScale, speed boosts and the random start.
  // Skipped (not saved for later) while the room freeze holds the fish.
  private void UpdateSpineCue()
  {
    Spine.TrackEntry entry = spineGraphic.AnimationState.GetCurrent(0);
    if (entry == null)
      return;

    float now = entry.AnimationTime; // wraps back to 0 each loop
    float last = spineCueLastTime;
    spineCueLastTime = now;
    float cue = data.spine.cueTime;
    bool passed = now >= last
      ? last < cue && cue <= now   // same loop
      : last < cue || cue <= now;  // wrapped into the next loop
    if (passed && !IsRoomFrozen)
      OnSpineCue();
  }

  // The swim loop reached data.spine.cueTime (Spine fish with a cue only).
  protected virtual void OnSpineCue() { }

  private void UpdateServerMovement()
  {
    double progress;
    if (dashProgress.HasValue)
    {
      progress = dashProgress.Value + dashRate * Time.unscaledDeltaTime;
      dashProgress = progress;
      if (progress >= 1.0)
      {
        Release();
        return;
      }
    }
    else
    {
      progress = Path.ProgressAt(ServerClock.NowMs);
    }
    Vector2 pos = Path.PositionAt(progress);
    if (!dashProgress.HasValue)
    {
      headServerPos = pos;
      headSampleFrame = Time.frameCount;
    }

    transform.position = Playfield.ServerToWorld(pos);

    // Near/past the end a clamped look-ahead lands behind the (extrapolated) position and
    // reverses the heading, so sample backwards there instead.
    Vector2 dir = progress >= 1.0 - HeadingLookAhead
      ? pos - Path.PositionAt(progress - HeadingLookAhead)
      : Path.PositionAt(progress + HeadingLookAhead) - pos;
    if (dir.sqrMagnitude > 0.0001f)
      ApplyHeading(Playfield.ServerDirToLocal(dir.normalized));

    // After the pose is applied, so the local offsets account for rotation and flip.
    PlaceCircles();

    if (State == FishState.Alive && progress >= 1.0)
      Leave();
  }

  // Sprites face left natively (see FlipSprite). Facing flips with hysteresis; rotation is
  // smoothed so the polyline's corners don't snap the fish.
  private void ApplyHeading(Vector2 localDir)
  {
    bool wantRight = facingRight;
    if (!hasPose)
      wantRight = localDir.x >= 0f;
    else if (localDir.x > flipThreshold)
      wantRight = true;
    else if (localDir.x < -flipThreshold)
      wantRight = false;

    float angle = Mathf.Atan2(localDir.y, localDir.x) * Mathf.Rad2Deg;
    if (!wantRight)
      angle -= 180f;

    Quaternion target = Quaternion.Euler(0f, 0f, angle);
    bool snap = !hasPose || wantRight != facingRight;

    facingRight = wantRight;
    FlipSprite(faceRight: wantRight);
    transform.localRotation = snap
      ? target
      : Quaternion.RotateTowards(transform.localRotation, target, turnSpeed * Time.unscaledDeltaTime);
    hasPose = true;
  }
  #endregion

  #region Hit testing
  // Server space, same rule as the server.

  internal bool IsHittable(double nowMs) =>
    State == FishState.Alive && IsServerDriven && !movementFrozen && !Path.IsBeforeSpawn(nowMs);

  // The fish's hit circles at nowMs in server px. segments[0] (offset 0) is the head at the
  // path position; each other circle sits `offset` px behind it along the path (extrapolated
  // before the path start, so the tail trails the head even off-screen).
  internal int GetHitCircles(double nowMs, List<HitCircle> into)
  {
    into.Clear();
    if (Path == null || segments == null)
      return 0;

    if (segments.Length == 1 && segments[0].offset == 0f)
    {
      into.Add(new HitCircle { center = Path.PositionAtTime(nowMs), radius = segments[0].radius });
      return 1;
    }

    double head = Path.DistanceAt(nowMs);
    for (int i = 0; i < segments.Length; i++)
      into.Add(new HitCircle { center = Path.PositionAtDistance(head - segments[i].offset), radius = segments[i].radius });
    return into.Count;
  }

  // Point-in-circle against every hit circle, like the server.
  internal bool ContainsServerPoint(Vector2 point, double nowMs)
  {
    if (headSampleFrame == Time.frameCount)
    {
      float limit = reach + HeadSampleSlackPx;
      if ((point - headServerPos).sqrMagnitude > limit * limit)
        return false;
    }

    int count = GetHitCircles(nowMs, circleScratch);
    for (int i = 0; i < count; i++)
    {
      HitCircle c = circleScratch[i];
      if ((point - c.center).sqrMagnitude <= c.radius * c.radius)
        return true;
    }
    return false;
  }
  #endregion

  #region Hit circle setup

  private void SetSegments(float hitboxRadius, List<HitSegment> serverSegments)
  {
    float headRadius = hitboxRadius > 0f ? hitboxRadius : DefaultHitboxRadius;

    if (serverSegments != null && serverSegments.Count > 0)
    {
      segments = new HitSegment[serverSegments.Count];
      for (int i = 0; i < segments.Length; i++)
      {
        HitSegment src = serverSegments[i];
        segments[i] = new HitSegment
        {
          offset = src?.offset ?? 0f,
          radius = src != null && src.radius > 0f ? src.radius : headRadius
        };
      }
      HitboxRadius = segments[0].radius;
    }
    else
    {
      segments = new[] { new HitSegment { offset = 0f, radius = headRadius } };
      HitboxRadius = headRadius;
    }

    reach = 0f;
    foreach (var seg in segments)
      reach = Mathf.Max(reach, Mathf.Abs(seg.offset) + seg.radius);
    aimCircleIndex = PickAimCircle(segments);
    headSampleFrame = -1;
  }

  // Biggest circle behind the head; ties go to the one nearest the middle (equal-sized dragon
  // segments). Single-circle fish aim at the head.
  private static int PickAimCircle(HitSegment[] segs)
  {
    if (segs.Length < 2)
      return 0;

    int mid = (segs.Length - 1) / 2;
    int best = 1;
    for (int i = 2; i < segs.Length; i++)
    {
      float diff = segs[i].radius - segs[best].radius;
      if (diff > 0f || (diff == 0f && Mathf.Abs(i - mid) < Mathf.Abs(best - mid)))
        best = i;
    }
    return best;
  }

  private void PrepareCircles()
  {
    int needed = segments?.Length ?? 0;
    if (circleLocal.Length < needed)
      circleLocal = new Vector2[needed]; // segmented fish, once per instance
    for (int i = 0; i < circleLocal.Length; i++)
      circleLocal[i] = Vector2.zero;
    activeCircleCount = needed;
    pickable = needed > 0;
  }

  // Records where each circle sits this frame, in local space. The head sits on the pivot; only
  // trailing segments need an offset.
  private void PlaceCircles()
  {
    if (activeCircleCount == 0 || segments == null || (activeCircleCount == 1 && segments[0].offset == 0f))
      return;

    int count = GetHitCircles(ServerClock.NowMs, circleScratch);
    for (int i = 0; i < count && i < activeCircleCount; i++)
      if (segments[i].offset != 0f)
        circleLocal[i] = transform.InverseTransformPoint(Playfield.ServerToWorld(circleScratch[i].center));
  }

  // A tap at this server point picks this fish (torpedo / laser lock). Off once it dies, leaves
  // or is held by an effect.
  internal bool IsPickedAt(Vector2 serverPoint, double nowMs) =>
    pickable && State == FishState.Alive && ContainsServerPoint(serverPoint, nowMs);
  #endregion

  #region Exits

  internal void Kill()
  {
    if (State != FishState.Alive)
      return;

    State = FishState.Dying;
    exitStartedAt = Time.unscaledTime;
    movementFrozen = true;
    SetPickable(false);
    fishGraphic.DOKill();
    FishManager.Instance?.MoveToAnimParent(this);
    PlayDeath(Release);
  }

  internal void Leave()
  {
    if (State != FishState.Alive)
      return;

    State = FishState.Leaving;
    exitStartedAt = Time.unscaledTime;
    SetPickable(false);
    fishGraphic.DOKill();
    BindLifecycle(fishGraphic.DOFade(0f, leaveFadeDuration), Release);
  }

  // Fade out and release, skipping the death animation.
  internal void ForceDespawn()
  {
    if (State != FishState.Alive)
      return;

    State = FishState.Leaving;
    exitStartedAt = Time.unscaledTime;
    movementFrozen = true;
    SetPickable(false);
    fishGraphic.DOKill();
    FishManager.Instance?.MoveToAnimParent(this);
    BindLifecycle(fishGraphic.DOFade(0f, deathFadeDuration), Release);
  }

  internal void MarkPendingDeath()
  {
    if (!PendingVisualDeath)
      pendingDeathSince = Time.time;
    PendingVisualDeath = true;
  }

  // Holds the fish where it is (no longer pickable) while an effect plays on it.
  internal void StopPathMovement()
  {
    SetPickable(false);
    if (!movementFrozen && IsServerDriven)
      frozenProgress = Path.ProgressAt(ServerClock.NowMs);
    movementFrozen = true;
  }

  // Runs the rest of the server path from where the fish is (stopped, swimming or already
  // dashing), speedMultiplier times its average path speed, then releases it. Not hittable or
  // pickable meanwhile (State Leaving).
  internal void DashToPathEnd(float speedMultiplier)
  {
    if (State == FishState.Pooled || !IsServerDriven)
    {
      Leave();
      return;
    }

    double start = Math.Max(0.0, dashProgress ?? frozenProgress ?? Path.ProgressAt(ServerClock.NowMs));
    double lifespanMs = Path.Lifespan > 0 ? Path.Lifespan : DefaultDashLifespanMs;
    double rate = Mathf.Max(0.01f, speedMultiplier) * 1000.0 / lifespanMs;

    State = FishState.Leaving;
    exitStartedAt = Time.unscaledTime;
    SetPickable(false);
    dashRate = rate;
    dashProgress = start;
    movementFrozen = false;
  }

  // Must call onComplete exactly once when the death visuals are done (Release is idempotent,
  // so calling it twice is harmless; never calling it is caught by the watchdog).
  protected virtual void PlayDeath(Action onComplete)
  {
    if (!TryPlaySpineDeath(() => FadeOutDeath(onComplete)))
      FadeOutDeath(onComplete);
  }

  // A small hop on the spot, then the fade (normal, golden and jackpot fish).
  protected void HopThenFade(Action onComplete)
  {
    const float jumpHeight = 100f;
    float currentY = transform.localPosition.y;

    Sequence dieSeq = DOTween.Sequence()
      .AppendInterval(0.1f)
      .Append(transform.DOLocalMoveY(currentY + jumpHeight, 0.15f).SetEase(Ease.OutQuad))
      .Append(transform.DOLocalMoveY(currentY, 0.15f).SetEase(Ease.InQuad))
      .Append(fishGraphic.DOFade(0f, 0.15f));

    BindLifecycle(dieSeq, onComplete);
  }

  // The short fade every death ends with.
  protected void FadeOutDeath(Action onComplete)
  {
    BindLifecycle(fishGraphic.DOFade(0f, deathFadeDuration), onComplete);
  }

  // Plays data.spine.deathAnimation once, then calls onComplete. False (nothing played) when this
  // fish isn't showing Spine art or has no death animation, so the caller plays its own death.
  protected bool TryPlaySpineDeath(Action onComplete)
  {
    string name = data?.spine?.deathAnimation;
    if (!spineActive || string.IsNullOrEmpty(name) || !spineGraphic.IsValid)
      return false;

    Spine.Animation death = spineGraphic.Skeleton.Data.FindAnimation(name);
    if (death == null)
    {
      GameLog.Warn(LogCategory.Fish, $"Spine fish '{data.variant}': death animation '{name}' not found; fading out instead");
      return false;
    }

    string id = Id;
    Spine.TrackEntry entry = spineGraphic.AnimationState.SetAnimation(0, death, false);
    entry.Complete += _ =>
    {
      // Same fish, still dying (not released and reused meanwhile).
      if (Id == id && State == FishState.Dying)
        onComplete?.Invoke();
    };
    return true;
  }

  protected void BindLifecycle(Tween tween, Action onComplete)
  {
    lifecycleTween = tween.SetUpdate(true).OnKill(() => onComplete?.Invoke());
  }

  internal void AddReleaseCallback(Action callback)
  {
    released += callback;
  }

  internal void Release()
  {
    if (State == FishState.Pooled)
      return;
    State = FishState.Pooled;

    Action callbacks = released;
    released = null;
    callbacks?.Invoke(); // still positioned here, e.g. coin blast at the final spot

    OnReleased();
    FishManager.Instance?.OnFishReleased(this);
    ResetFish();
  }

  protected virtual void OnReleased() { }
  #endregion

  #region Torpedo bookkeeping

  internal virtual void OnTorpedoImpact() { }

  internal void RegisterIncomingTorpedo()
  {
    ActiveTorpedoCount++;
  }

  internal void UnregisterIncomingTorpedo()
  {
    if (ActiveTorpedoCount > 0)
      ActiveTorpedoCount--;
  }
  #endregion

  #region Reset
  // POOL SAFE.

  private void ResetDeathState()
  {
    PendingVisualDeath = false;
    ActiveTorpedoCount = 0;
  }

  internal virtual void ResetFish()
  {
    released = null;
    StopAllCoroutines();
    CancelInvoke();

    lifecycleTween?.Kill();
    lifecycleTween = null;
    damageTween?.Kill();
    fadeInTween?.Kill();
    fadeInTween = null;
    restAlpha = 1f;
    DOTween.Kill(transform);
    if (fishImage != null)
    {
      fishImage.DOKill();
      fishImage.color = Color.white;
      fishImage.enabled = true;
    }
    ResetSpine();

    if (imageAnimation != null && baseAnimationSpeed > 0f)
      imageAnimation.SetAnimationSpeed(baseAnimationSpeed);

    ResetDeathState();
    frozenProgress = null;
    dashProgress = null;
    dashRate = 0;
    FishManager.Instance?.RestoreFromAnimParent(this);

    transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); // local: world identity is sideways in portrait
    transform.localScale = Vector3.one;

    data = null;
    Path = null;
    HitboxRadius = 0f;
    segments = null;
    for (int i = 0; i < circleLocal.Length; i++)
      circleLocal[i] = Vector2.zero;
    activeCircleCount = 0;
    pickable = false;
    headSampleFrame = -1;
    IsVisibleInViewport = false;
    movementFrozen = false;
    hasPose = false;
  }
  #endregion

  #region Visual helpers

  protected void FlipSprite(bool faceRight)
  {
    Vector3 scale = transform.localScale;
    scale.x = Mathf.Abs(scale.x) * (faceRight ? -1 : 1);
    transform.localScale = scale;
  }

  private void SetPickable(bool on) => pickable = on && activeCircleCount > 0;

  internal virtual IEnumerator DamageAnimation(Color damageColor)
  {
    Graphic graphic = fishGraphic;
    if (graphic == null)
    {
      GameLog.Error(LogCategory.Fish, "fish graphic not found for " + data?.variant);
      yield break;
    }

    if (damageTween != null && damageTween.IsPlaying())
      yield return damageTween.WaitForCompletion();

    if (State != FishState.Alive)
      yield break;

    graphic = fishGraphic; // the wait may have spanned a pool reuse (sprite <-> Spine)
    damageTween?.Kill();
    damageTween = DOTween.Sequence()
      .Append(graphic.DOColor(WithAlpha(damageColor, restAlpha), 0.06f).SetEase(Ease.OutQuad))
      .AppendInterval(0.08f)
      .Append(graphic.DOColor(WithAlpha(Color.white, restAlpha), 0.08f).SetEase(Ease.OutQuad));
  }

  // Sets the resting alpha. Stops a running spawn fade-in or hit flash, which would otherwise end
  // on their old alpha and override this.
  internal void SetAlpha(float alpha)
  {
    restAlpha = alpha;
    Graphic graphic = fishGraphic;
    if (graphic == null)
      return;

    bool flashing = damageTween != null && damageTween.IsActive();
    fadeInTween?.Kill();
    fadeInTween = null;
    damageTween?.Kill();
    damageTween = null;

    Color c = flashing ? Color.white : graphic.color;
    c.a = alpha;
    graphic.color = c;
  }

  private static Color WithAlpha(Color c, float alpha)
  {
    c.a = alpha;
    return c;
  }

  internal void SetAnimationSpeedMultiplier(float multiplier)
  {
    if (spineActive)
    {
      spineSpeedMultiplier = Mathf.Max(0.01f, multiplier);
      spineGraphic.timeScale = data.spine.timeScale * spineSpeedMultiplier;
      return;
    }

    if (imageAnimation == null)
      return;

    float speed = baseAnimationSpeed > 0f ? baseAnimationSpeed : imageAnimation.animationSpeed;
    imageAnimation.SetAnimationSpeed(speed * Mathf.Max(0.01f, multiplier));
  }

  // Targetable (torpedo/laser lock) when a hit circle's center is inside the Playfield.Width x 1080
  // playfield, tested in server px like the server and bullets, independent of the camera.
  // viewportPadding is a fraction of the playfield. Skips the first two frames so a freshly
  // pooled fish isn't reported at its pre-spawn position.
  private void UpdateViewportVisibility()
  {
    IsVisibleInViewport = false;

    if (State != FishState.Alive || PendingVisualDeath || !IsServerDriven || Time.frameCount - aliveSinceFrame < 2)
      return;

    IsVisibleInViewport = TryGetAimServerPoint(ServerClock.NowMs, out _);
  }

  // Torpedo/laser aim point in server px: the center of the aim circle (biggest trailing segment)
  // if it's inside the playfield, else the nearest trailing circle that is (outward from it), and
  // the head only when no body circle is on screen. Always a circle center, so the SHOOT aimTarget
  // stays inside a hitbox. False when no circle is inside; `point` is then the first circle's center.
  // Frozen or dying fish use the circles as last placed, since their path keeps advancing.
  internal bool TryGetAimServerPoint(double nowMs, out Vector2 point)
  {
    int count;
    if (IsServerDriven && !movementFrozen)
    {
      count = GetHitCircles(nowMs, circleScratch);
    }
    else
    {
      circleScratch.Clear();
      for (int i = 0; i < activeCircleCount; i++)
        circleScratch.Add(new HitCircle { center = Playfield.WorldToServer(transform.TransformPoint(circleLocal[i])) });
      count = circleScratch.Count;
    }

    if (count == 0)
    {
      point = Playfield.WorldToServer(transform.position);
      return false;
    }

    float padX = viewportPadding * Playfield.Width;
    float padY = viewportPadding * Playfield.Height;
    int start = aimCircleIndex < count ? aimCircleIndex : 0;
    for (int step = 0; step < 2 * count; step++) // 2x: out-of-range sides are skipped
    {
      // Outward from the aim circle: start, start-1, start+1, ...; the head (0) is tried last.
      int half = (step + 1) / 2;
      int i = step % 2 == 1 ? start - half : start + half;
      if (i < 1 || i >= count)
        continue;

      if (InsidePlayfield(circleScratch[i].center, padX, padY))
      {
        point = circleScratch[i].center;
        return true;
      }
    }

    if (InsidePlayfield(circleScratch[0].center, padX, padY))
    {
      point = circleScratch[0].center;
      return true;
    }

    point = circleScratch[0].center;
    return false;
  }

  private static bool InsidePlayfield(Vector2 c, float padX, float padY) =>
    c.x >= padX && c.x <= Playfield.Width - padX && c.y >= padY && c.y <= Playfield.Height - padY;

  internal Vector2 AimServerPointAt(double nowMs)
  {
    TryGetAimServerPoint(nowMs, out Vector2 point);
    return point;
  }

  // World-space aim point for torpedo/laser visuals (same point the SHOOT reports).
  internal Vector3 GetAimPoint() => Playfield.ServerToWorld(AimServerPointAt(ServerClock.NowMs));
  #endregion

  #region Editor gizmos
#if UNITY_EDITOR
  // Testing aid: hit circles coloured by state, in the Scene view (and the Game view with Gizmos on).
  // Green alive, red doomed (locked by an effect or dying), yellow leaving (expired, crab dash).
  // Toggle per class in the Gizmos dropdown.
  private static readonly Color GizmoAlive = new Color(0f, 1f, 0.3f, 0.9f);
  private static readonly Color GizmoDoomed = new Color(1f, 0.1f, 0.1f, 1f);
  private static readonly Color GizmoLeaving = new Color(1f, 0.85f, 0f, 0.9f);

  private void OnDrawGizmos()
  {
    if (!Application.isPlaying || State == FishState.Pooled)
      return;

    Gizmos.color = PendingVisualDeath || State == FishState.Dying ? GizmoDoomed
      : State == FishState.Leaving ? GizmoLeaving
      : GizmoAlive;

    if (segments == null || !Playfield.IsReady)
      return;
    float worldPerPx = (Playfield.ServerToWorld(Vector2.right) - Playfield.ServerToWorld(Vector2.zero)).magnitude;
    for (int i = 0; i < activeCircleCount && i < segments.Length; i++)
    {
      Vector3 center = transform.TransformPoint(circleLocal[i]);
      float radius = segments[i].radius * worldPerPx;
      Gizmos.DrawWireSphere(center, radius);
      if (Gizmos.color == GizmoDoomed)
        Gizmos.DrawWireSphere(center, radius * 0.85f); // thicker ring so doomed fish stand out
    }
  }
#endif
  #endregion
}
