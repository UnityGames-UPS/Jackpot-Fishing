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
// Server-driven fish (ML-FG) position themselves every frame from ServerClock.NowMs and their
// ServerPath.
internal class BaseFish : MonoBehaviour
{
  private const double HeadingLookAhead = 0.01; // matches the reference client's heading sample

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
  [Tooltip("Hit circles, one per server segment. Missing ones are added at spawn.")]
  [SerializeField] private List<CircleCollider2D> hitColliders = new List<CircleCollider2D>();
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
  internal bool PendingVisualDeath;
  // An effect should finish its fish in well under this. Past it, the effect was cut short
  // (released early, or its routine threw) and the fish would sit there forever, frozen and
  // unshootable, since every despawn ignores it. The watchdog fades it out instead.
  private const float MaxPendingDeathSeconds = 15f;
  private float pendingDeathSince;
  // Torpedoes still flying at this fish.
  internal int ActiveTorpedoCount { get; private set; }
  private readonly List<Action> onNextTorpedoImpact = new List<Action>();

  // Shorthands for State checks.
  internal bool isDespawning => State != FishState.Alive;
  internal bool finalized => State == FishState.Pooled;

  // Center of the hit circles as last placed (the pivot for single-circle fish). Uses the
  // colliders, not the path, so it stays put once the fish is frozen by a kill.
  internal Vector3 ColliderMidPoint
  {
    get
    {
      if (activeColliderCount <= 1)
        return transform.position;
      Vector3 sum = Vector3.zero;
      for (int i = 0; i < activeColliderCount; i++)
        sum += transform.TransformPoint(hitColliders[i].offset);
      return sum / activeColliderCount;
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
  private const double DefaultDashLifespanMs = 30000;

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

  // Hitboxes come from the spawn (hitboxRadius, or segments on multi-circle fish). One
  // CircleCollider2D per circle, used for pointer picking and target lock; bullets test
  // the same circles in server space via GetHitCircles.
  private const float DefaultHitboxRadius = 40f; // mock client's fallback
  private static readonly List<HitCircle> circleScratch = new List<HitCircle>(8);
  private HitSegment[] segments;
  private int activeColliderCount;

  protected virtual void Awake()
  {
    ResolveReferences();
    // The old hand-sized box doesn't match the server hitbox; keep it out of picking.
    if (TryGetComponent<BoxCollider2D>(out var legacyBox))
      legacyBox.enabled = false;
  }

#if UNITY_EDITOR
  protected virtual void OnValidate() => ResolveReferences();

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

    float scale = Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y));
    for (int i = 0; i < activeColliderCount && i < hitColliders.Count; i++)
    {
      var col = hitColliders[i];
      if (col == null)
        continue;
      Vector3 center = transform.TransformPoint(col.offset);
      float radius = col.radius * scale;
      Gizmos.DrawWireSphere(center, radius);
      if (Gizmos.color == GizmoDoomed)
        Gizmos.DrawWireSphere(center, radius * 0.85f); // thicker ring so doomed fish stand out
    }
  }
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
    if (hitColliders.Count == 0)
      GetComponents(hitColliders);
  }

  // --------------------------------------------------------
  // SPAWN
  // --------------------------------------------------------

  // Server-driven spawn (ML-FG backend). The fish is placed on its path before its first frame.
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
    PrepareColliders();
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

    restAlpha = UIManager.Instance.activeGun == UIManager.GunType.Torpedo && !UIManager.Instance.IsValidTorpedoTarget(this)
      ? 0.25f : 1f;
    fishGraphic.color = new Color(1, 1, 1, 0);
    fadeInTween = fishGraphic.DOFade(restAlpha, 0.2f).SetUpdate(true);
  }

  // --------------------------------------------------------
  // SPINE
  // --------------------------------------------------------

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

  // --------------------------------------------------------
  // PER FRAME
  // --------------------------------------------------------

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

    transform.position = Playfield.ServerToWorld(pos);

    // Near/past the end a clamped look-ahead lands behind the (extrapolated) position and
    // reverses the heading, so sample backwards there instead.
    Vector2 dir = progress >= 1.0 - HeadingLookAhead
      ? pos - Path.PositionAt(progress - HeadingLookAhead)
      : Path.PositionAt(progress + HeadingLookAhead) - pos;
    if (dir.sqrMagnitude > 0.0001f)
      ApplyHeading(Playfield.ServerDirToLocal(dir.normalized));

    // After the pose is applied, so the collider offsets account for rotation and flip.
    PlaceColliders();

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

  // --------------------------------------------------------
  // HIT TESTING (server space, same rule as the server)
  // --------------------------------------------------------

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
    int count = GetHitCircles(nowMs, circleScratch);
    for (int i = 0; i < count; i++)
    {
      HitCircle c = circleScratch[i];
      if ((point - c.center).sqrMagnitude <= c.radius * c.radius)
        return true;
    }
    return false;
  }

  // --------------------------------------------------------
  // HITBOX COLLIDERS (pointer picking / target lock)
  // --------------------------------------------------------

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
  }

  private void PrepareColliders()
  {
    hitColliders.RemoveAll(c => c == null);

    // Only fish with more circles than the prefab holds (segmented fish) add any, once per instance.
    int needed = segments?.Length ?? 0;
    while (hitColliders.Count < needed)
    {
      var col = gameObject.AddComponent<CircleCollider2D>();
      col.isTrigger = true;
      hitColliders.Add(col);
    }

    activeColliderCount = needed;
    for (int i = 0; i < hitColliders.Count; i++)
    {
      hitColliders[i].enabled = i < needed;
      hitColliders[i].offset = Vector2.zero;
    }
  }

  // Server px -> this fish's collider units. Goes through the playfield and the fish's own
  // scale, so canvas scaling, portrait rotation and the facing flip can't distort it.
  private float PxToColliderUnits()
  {
    float worldPerPx = (Playfield.ServerToWorld(Vector2.right) - Playfield.ServerToWorld(Vector2.zero)).magnitude;
    Vector3 s = transform.lossyScale;
    float scale = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y)); // CircleCollider2D scales by the larger axis
    return scale > 0f ? worldPerPx / scale : worldPerPx;
  }

  private void PlaceColliders()
  {
    if (activeColliderCount == 0)
      return;

    float pxToUnits = PxToColliderUnits();
    int count = GetHitCircles(ServerClock.NowMs, circleScratch);
    for (int i = 0; i < count && i < activeColliderCount; i++)
    {
      CircleCollider2D col = hitColliders[i];
      float radius = circleScratch[i].radius * pxToUnits;
      if (!Mathf.Approximately(col.radius, radius))
        col.radius = radius;

      // The head sits on the pivot; only trailing segments need an offset.
      if (segments[i].offset != 0f)
        col.offset = transform.InverseTransformPoint(Playfield.ServerToWorld(circleScratch[i].center));
    }
  }

  // --------------------------------------------------------
  // EXITS
  // --------------------------------------------------------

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
  // dashing), speedMultiplier times its average path speed, then releases it. maxSeconds > 0
  // speeds it up further if needed so it reaches the path end within that time. Not hittable or
  // pickable meanwhile (State Leaving).
  internal void DashToPathEnd(float speedMultiplier, float maxSeconds = 0f)
  {
    if (State == FishState.Pooled || !IsServerDriven)
    {
      Leave();
      return;
    }

    double start = Math.Max(0.0, dashProgress ?? frozenProgress ?? Path.ProgressAt(ServerClock.NowMs));
    double lifespanMs = Path.Lifespan > 0 ? Path.Lifespan : DefaultDashLifespanMs;
    double rate = Mathf.Max(0.01f, speedMultiplier) * 1000.0 / lifespanMs;
    if (maxSeconds > 0f)
      rate = Math.Max(rate, (1.0 - start) / maxSeconds);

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

  // --------------------------------------------------------
  // TORPEDO BOOKKEEPING
  // --------------------------------------------------------

  internal virtual void OnTorpedoImpact()
  {
    if (onNextTorpedoImpact.Count == 0)
      return;

    var callbacks = onNextTorpedoImpact.ToArray();
    onNextTorpedoImpact.Clear();
    for (int i = 0; i < callbacks.Length; i++)
      callbacks[i]?.Invoke();
  }

  internal void RegisterIncomingTorpedo()
  {
    ActiveTorpedoCount++;
  }

  internal void UnregisterIncomingTorpedo()
  {
    if (ActiveTorpedoCount > 0)
      ActiveTorpedoCount--;
  }

  // Laser hit VFX on this fish. TODO(art): no impact effect yet; LazerGun already calls these.
  internal void PlayLaserImpact() { }
  internal void StopLaserImpact() { }

  // --------------------------------------------------------
  // RESET (POOL SAFE)
  // --------------------------------------------------------

  private void ResetDeathState()
  {
    PendingVisualDeath = false;
    deathCause = DeathCause.None;
    ActiveTorpedoCount = 0;
    onNextTorpedoImpact.Clear();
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

    transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
    transform.localScale = Vector3.one;

    data = null;
    Path = null;
    HitboxRadius = 0f;
    segments = null;
    for (int i = 0; i < hitColliders.Count; i++)
    {
      hitColliders[i].enabled = false;
      hitColliders[i].offset = Vector2.zero;
    }
    activeColliderCount = 0;
    IsVisibleInViewport = false;
    movementFrozen = false;
    hasPose = false;
  }

  // --------------------------------------------------------
  // VISUAL HELPERS
  // --------------------------------------------------------

  protected void FlipSprite(bool faceRight)
  {
    Vector3 scale = transform.localScale;
    scale.x = Mathf.Abs(scale.x) * (faceRight ? -1 : 1);
    transform.localScale = scale;
  }

  private void SetPickable(bool pickable)
  {
    for (int i = 0; i < activeColliderCount; i++)
      hitColliders[i].enabled = pickable;
  }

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

    float speed = baseAnimationSpeed > 0f ? baseAnimationSpeed : imageAnimation.AnimationSpeed;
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

  // Torpedo/laser aim point in server px: the center of the hit circle nearest the fish's middle
  // segment that is inside the playfield (middle first, then outward: mid-1, mid+1, ...), so a long
  // fish is aimed at its body rather than whichever end is on screen first. Always a circle center,
  // so the SHOOT aimTarget stays inside a hitbox. False when no circle is inside; `point` is then
  // the first circle's center.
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
      for (int i = 0; i < activeColliderCount; i++)
        circleScratch.Add(new HitCircle { center = Playfield.WorldToServer(transform.TransformPoint(hitColliders[i].offset)) });
      count = circleScratch.Count;
    }

    if (count == 0)
    {
      point = Playfield.WorldToServer(transform.position);
      return false;
    }

    float padX = viewportPadding * Playfield.Width;
    float padY = viewportPadding * Playfield.Height;
    int mid = (count - 1) / 2;
    for (int step = 0; step < 2 * count; step++) // 2x: out-of-range sides are skipped
    {
      // Center-out: mid, mid-1, mid+1, mid-2, mid+2, ...
      int half = (step + 1) / 2;
      int i = step % 2 == 1 ? mid - half : mid + half;
      if (i < 0 || i >= count)
        continue;

      Vector2 c = circleScratch[i].center;
      if (c.x >= padX && c.x <= Playfield.Width - padX && c.y >= padY && c.y <= Playfield.Height - padY)
      {
        point = c;
        return true;
      }
    }

    point = circleScratch[0].center;
    return false;
  }

  internal Vector2 AimServerPointAt(double nowMs)
  {
    TryGetAimServerPoint(nowMs, out Vector2 point);
    return point;
  }

  // World-space aim point for torpedo/laser visuals (same point the SHOOT reports).
  internal Vector3 GetAimPoint() => Playfield.ServerToWorld(AimServerPointAt(ServerClock.NowMs));

  // --------------------------------------------------------
  // OLD BACKEND (used only by LegacyHitResultHandler, which nothing calls; kept so it compiles)
  // --------------------------------------------------------

  internal enum DeathCause
  {
    None,
    Torpedo,
    Bullet,
    Lazer,
    ServerCleanup
  }

  internal DeathCause deathCause = DeathCause.None;

  // Old name for the release callback. Assigning replaces any callbacks already registered.
  internal Action OnFishDespawned
  {
    get => released;
    set => released = value;
  }

  // Old-backend spawn: visuals only, no path, so the fish doesn't move. ML-JF spawns use
  // InitializeFromServer.
  internal virtual void Initialize(FishData data)
  {
    Path = null;
    SetSegments(0f, null); // default circle so the fish stays pickable
    BeginLife(data);
  }

  internal void Die()
  {
    PendingVisualDeath = false;
    Kill();
  }

  // Runs onReady now, or at the next torpedo impact if torpedoes are still flying at this fish.
  internal void WaitForLastTorpedo(Action onReady, float timeout)
  {
    if (onReady == null)
      return;

    if (ActiveTorpedoCount <= 0)
    {
      onReady.Invoke();
      return;
    }

    onNextTorpedoImpact.Add(onReady);
  }
}
