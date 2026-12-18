using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Spine.Unity;
using TMPro;
using UnityEngine;

// The rainbow win popup: the killed fish (sprite or Spine) on a spinning rainbow, with the win amount.
internal class RainbowWinAnimationView : MonoBehaviour
{
  [Header("Animations")]
  [Tooltip("The spinning rainbow circle (Spine). Plays its Starting Animation from the start on every win.")]
  [SerializeField] private SkeletonGraphic rainbowCircleSpine;
  [Tooltip("The fish shown in the middle (sprite fish). Sized from the fish's spriteSize at scale 1.")]
  [SerializeField] private ImageAnimation fishAnimation;
  [Tooltip("Shows Spine fish in the middle instead (Layout Scale Mode: None). Drawn at scale 1, centered on its rect.")]
  [SerializeField] private SkeletonGraphic fishSpine;
  [Tooltip("Panel behind the fish. Hidden for normal fish. Empty = none.")]
  [SerializeField] private GameObject bgPanel;
  [Tooltip("Largest the fish may be drawn (pixels). A fish is shown at its in-game size, shrunk to fit this if bigger. " +
    "Per-fish tweaks: FishManager > Fishes Data > Rainbow.")]
  [SerializeField] private Vector2 fishMaxSize = new Vector2(180f, 120f);

  [Header("Win Text")]
  [Tooltip("Text that shows how much was won.")]
  [SerializeField] private TMP_Text winAmountLabel;
  [Tooltip("Win text position (px from the popup's center) when the fish art isn't shown (small normal fish).")]
  [SerializeField] private Vector2 textPositionWithoutFish = Vector2.zero;
  [Tooltip("Win text scale when the fish art isn't shown (× the prefab's text scale, which is used with the fish).")]
  [SerializeField, Min(0.01f)] private float textScaleWithoutFish = 1f;
  [Tooltip("Smallest win text size in its pulse loop (× its shown size).")]
  [SerializeField, Min(0.01f)] private float pulseMinScale = 0.97f;
  [Tooltip("Largest win text size in its pulse loop (× its shown size). Equal to min = no pulse.")]
  [SerializeField, Min(0.01f)] private float pulseMaxScale = 1.03f;
  [Tooltip("Pulse speed: seconds for one swing from smallest to largest. Not a delay; the pulse starts at once.")]
  [SerializeField, Min(0.01f)] private float pulseDuration = 0.6f;

  [Header("Timing")]
  [Tooltip("Seconds for the circle to pop in.")]
  [SerializeField] private float appearDuration = 0.18f;
  [Tooltip("How the circle pop-in moves.")]
  [SerializeField] private Ease appearEase = Ease.OutBack;
  [Tooltip("Seconds the whole thing stays on screen. 0 = never hides by itself.")]
  [SerializeField] private float ttl = 2.5f;

  [Header("Placement")]
  [Tooltip("How far apart two popups' centers must be, as a share of the popup's size. Below 1 they may overlap (0.5 = up to half covered); 1 = edges just touch.")]
  [SerializeField, Range(0.2f, 1.5f)] private float spacing = 0.5f;
  [Tooltip("Random spots tried to find one clear of the other popups. If none is clear, the most open one is used.")]
  [SerializeField, Min(1)] private int placementTries = 16;

  // Popups on screen now, so a new one can keep clear of them.
  private static readonly List<RainbowWinAnimationView> showing = new List<RainbowWinAnimationView>();
  private static readonly Vector3[] cornerBuffer = new Vector3[4];

  private Vector3 rainbowInitScale;
  private Vector2 fishInitPosition;
  private Vector2 fishSpineInitPosition;
  private float[] spineBoundsBuffer = new float[8];
  private Vector3 textInitScale;
  private Vector2 textInitPosition;
  private Tween rainbowTween;
  private Tween pulseTween;
  private Tween fishTween;
  private Tween fishSpineTween;
  private Coroutine ttlRoutine;
  private bool scalesCached;
  private bool lastLandscape;

  private void Awake()
  {
    CacheScales();
    ResetVisuals();
  }

  private void OnDisable()
  {
    showing.Remove(this);
    CleanupTweens();
    StopAnimations();
    StopTtlRoutine();
  }

  // fishPoint: where the fish is or was (it may be gone: jackpot wheel). area: where the popup may
  // appear (the local seat rig's winPopupArea); null = the pool's parent rect. showFish false: no
  // fish art (small normal fish), the win text moves to textPositionWithoutFish.
  internal void Play(Vector3 fishPoint, FishData fishData, float winAmount, RectTransform area, bool showFish = true)
  {
    if (fishData == null || winAmount <= 0)
      return;

    CleanupTweens();
    StopAnimations();
    StopTtlRoutine();

    CacheScales();
    ResetVisuals();

    showing.Remove(this);
    transform.position = ResolveSpawnPosition(fishPoint, area);
    showing.Add(this);

    if (winAmountLabel != null)
    {
      winAmountLabel.text = winAmount.ToString("0.##");
      winAmountLabel.rectTransform.anchoredPosition = showFish ? textInitPosition : textPositionWithoutFish;
      // Shown at once at full size, no pop-in.
      Vector3 textScale = showFish ? textInitScale : textInitScale * textScaleWithoutFish;
      winAmountLabel.gameObject.SetActive(true);
      StartPulse(textScale);
    }
    if (bgPanel != null)
      bgPanel.SetActive(fishData.fishType != FishType.Normal);

    // Spine fish show their skeleton; the rest (or a Spine fish that can't load) show their frames.
    bool showSpine = false;
    if (showFish)
    {
      FishRainbowSettings look = fishData.rainbow ?? new FishRainbowSettings();
      showSpine = PlayFishSpine(fishData, look);
      if (!showSpine)
        PlayFishFrames(fishData, look);
    }

    PlayRainbowSpine();

    rainbowTween = ScaleUp(rainbowCircleSpine, rainbowInitScale);
    // The fish are sized by their rect (frames) or skeleton (Spine), so they pop in to scale 1.
    if (showSpine)
      fishSpineTween = ScaleUp(fishSpine, Vector3.one);
    else if (showFish)
      fishTween = ScaleUp(fishAnimation, Vector3.one);

    if (ttl > 0f)
      ttlRoutine = StartCoroutine(TtlReturnRoutine(ttl));
  }

  // A random spot inside the area that keeps the whole popup in it, as far as possible from the
  // popups already showing: tries several spots, takes the first clear one, else the most open.
  private Vector3 ResolveSpawnPosition(Vector3 fishPoint, RectTransform area)
  {
    float z = fishPoint.z;
    if (area == null)
      area = transform.parent as RectTransform;
    if (area == null)
      return fishPoint;

    // Popup size in world units, then in the area's own units (the area may be scaled or turned).
    Vector2 popupWorld = WorldSize((RectTransform)transform);
    Vector2 areaWorld = WorldSize(area);
    Rect rect = area.rect;
    Vector2 worldToArea = new Vector2(
      areaWorld.x > 0f ? rect.width / areaWorld.x : 0f,
      areaWorld.y > 0f ? rect.height / areaWorld.y : 0f);
    // The area may be turned 180° (top seat) but not 90°, so width stays width.
    Vector2 half = Vector2.Scale(popupWorld * 0.5f, worldToArea);
    float halfX = Mathf.Min(half.x, rect.width * 0.5f);
    float halfY = Mathf.Min(half.y, rect.height * 0.5f);

    float minGap = Mathf.Max(popupWorld.x, popupWorld.y) * spacing;
    float minGapSqr = minGap * minGap;

    Vector3 best = area.TransformPoint(rect.center);
    float bestGapSqr = -1f;
    for (int i = 0; i < placementTries; i++)
    {
      Vector2 local = new Vector2(
        Random.Range(rect.xMin + halfX, rect.xMax - halfX),
        Random.Range(rect.yMin + halfY, rect.yMax - halfY));
      Vector3 candidate = area.TransformPoint(local);
      float gapSqr = NearestShowingSqr(candidate);
      if (gapSqr > bestGapSqr)
      {
        best = candidate;
        bestGapSqr = gapSqr;
      }
      if (gapSqr >= minGapSqr)
        break;
    }

    if (bestGapSqr >= 0f && bestGapSqr < minGapSqr)
      GameLog.Info(LogCategory.UI, $"Win popup: no clear spot among {showing.Count} showing, using the most open one");
    return new Vector3(best.x, best.y, z);
  }

  // Squared distance (2D) from point to the nearest popup on screen. Infinity when there is none.
  private static float NearestShowingSqr(Vector3 point)
  {
    float nearest = float.PositiveInfinity;
    for (int i = showing.Count - 1; i >= 0; i--)
    {
      var other = showing[i];
      if (other == null || !other.isActiveAndEnabled)
      {
        showing.RemoveAt(i);
        continue;
      }
      Vector2 d = (Vector2)(other.transform.position - point);
      nearest = Mathf.Min(nearest, d.sqrMagnitude);
    }
    return nearest;
  }

  // Width and height of a rect in world units (unaffected by a 180° turn).
  private static Vector2 WorldSize(RectTransform rt)
  {
    rt.GetWorldCorners(cornerBuffer);
    return new Vector2(
      Mathf.Abs(cornerBuffer[2].x - cornerBuffer[0].x),
      Mathf.Abs(cornerBuffer[2].y - cornerBuffer[0].y));
  }

  internal void ReturnToPool()
  {
    showing.Remove(this);
    CleanupTweens();
    StopAnimations();
    StopTtlRoutine();

    var pool = RainbowAnimationPool.Instance;
    if (pool != null)
    {
      pool.ReturnToPool(this);
      return;
    }

    gameObject.SetActive(false);
  }

  // Barely-there breathing loop on the win text, between pulseMinScale and pulseMaxScale of its size.
  private void StartPulse(Vector3 baseScale)
  {
    Transform text = winAmountLabel.transform;
    text.localScale = baseScale * pulseMinScale;
    if (Mathf.Approximately(pulseMinScale, pulseMaxScale))
      return;
    pulseTween = text.DOScale(baseScale * pulseMaxScale, pulseDuration)
      .SetEase(Ease.InOutSine)
      .SetLoops(-1, LoopType.Yoyo);
    // Start mid-swing, already moving, so the pulse shows on the very first frame (sine eases are still at the ends).
    pulseTween.Goto(pulseDuration * 0.5f, true);
  }

  private Tween ScaleUp(Component target, Vector3 targetScale)
  {
    if (target == null)
      return null;

    target.transform.localScale = Vector3.zero;
    return target.transform.DOScale(targetScale, appearDuration).SetEase(appearEase);
  }

  private IEnumerator TtlReturnRoutine(float wait)
  {
    yield return new WaitForSeconds(wait);
    ReturnToPool();
  }

  private void CacheScales()
  {
    if (scalesCached)
      return;

    if (rainbowCircleSpine != null)
      rainbowInitScale = rainbowCircleSpine.transform.localScale;
    if (fishAnimation != null)
      fishInitPosition = ((RectTransform)fishAnimation.transform).anchoredPosition;
    if (fishSpine != null)
      fishSpineInitPosition = fishSpine.rectTransform.anchoredPosition;
    if (winAmountLabel != null)
    {
      textInitScale = winAmountLabel.transform.localScale;
      textInitPosition = winAmountLabel.rectTransform.anchoredPosition;
    }

    scalesCached = true;
  }

  private void ResetVisuals()
  {
    SetScale(rainbowCircleSpine, Vector3.zero);
    SetScale(fishAnimation, Vector3.zero);
    SetScale(fishSpine, Vector3.zero);

    if (winAmountLabel != null)
    {
      winAmountLabel.gameObject.SetActive(false);
      winAmountLabel.transform.localScale = Vector3.zero;
    }
  }

  private void SetScale(Component target, Vector3 scale)
  {
    if (target == null)
      return;
    target.transform.localScale = scale;
  }

  private void StopAnimations()
  {
    if (rainbowCircleSpine != null && rainbowCircleSpine.AnimationState != null)
      rainbowCircleSpine.AnimationState.ClearTracks();
    fishAnimation?.StopAnimation();
    if (fishSpine != null && fishSpine.IsValid)
      fishSpine.AnimationState.ClearTracks();
  }

  // Shrink factor that fits a fish of this size inside fishMaxSize (never enlarges), times the
  // fish's own rainbow scale.
  private float FitScale(Vector2 size, FishRainbowSettings look)
  {
    float fit = 1f;
    if (size.x > 0f && fishMaxSize.x > 0f)
      fit = Mathf.Min(fit, fishMaxSize.x / size.x);
    if (size.y > 0f && fishMaxSize.y > 0f)
      fit = Mathf.Min(fit, fishMaxSize.y / size.y);
    return fit * (look.scale > 0f ? look.scale : 1f);
  }

  // The fish's own rainbow speed, times its in-game speed (0 or less = 1).
  private static float SpeedFor(FishRainbowSettings look) =>
    look.animationSpeed > 0f ? look.animationSpeed : 1f;

  // The fish's per-fish offset and turn, on top of where the prefab puts it.
  private static void PlaceFish(RectTransform rt, Vector2 initPosition, FishRainbowSettings look)
  {
    rt.anchoredPosition = initPosition + look.offset;
    rt.localRotation = Quaternion.Euler(0f, 0f, look.rotation);
  }

  // Sprite fish: the frames at the fish's in-game size (spriteSize, else the first frame's own
  // size), shrunk to fit. The rect is resized and the scale stays 1.
  private void PlayFishFrames(FishData fishData, FishRainbowSettings look)
  {
    if (fishAnimation == null || fishData.animationFrames == null || fishData.animationFrames.Length == 0)
      return;

    Vector2 size = fishData.spriteSize;
    Sprite first = fishData.animationFrames[0];
    if ((size.x <= 0f || size.y <= 0f) && first != null)
      size = first.rect.size;

    var rt = (RectTransform)fishAnimation.transform;
    if (size.x > 0f && size.y > 0f)
    {
      size *= FitScale(size, look);
      rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
      rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
    }
    PlaceFish(rt, fishInitPosition, look);

    float speed = Mathf.Max(0.01f, fishData.animationSpeed * SpeedFor(look));
    fishAnimation.SetAnimationData(fishData.animationFrames, speed, fishData.loop);
    fishAnimation.StartAnimation();
  }

  // Spine fish: the swim loop at the fish's in-game size (skeleton bounds at spine.scale), shrunk
  // to fit and centered on fishSpine's rect. False when the fish isn't Spine or can't be shown.
  private bool PlayFishSpine(FishData fishData, FishRainbowSettings look)
  {
    FishSpineSettings settings = fishData.spine;
    if (fishSpine == null || settings == null || !settings.enabled ||
        settings.skeletonData == null || string.IsNullOrEmpty(settings.swimAnimation))
      return false;

    Spine.SkeletonData skeletonData = settings.skeletonData.GetSkeletonData(true);
    Spine.Animation swim = skeletonData?.FindAnimation(settings.swimAnimation);
    if (swim == null)
      return false;

    if (fishSpine.skeletonDataAsset != settings.skeletonData || !fishSpine.IsValid)
    {
      fishSpine.skeletonDataAsset = settings.skeletonData;
      fishSpine.Initialize(true);
    }
    if (!fishSpine.IsValid)
      return false;

    Spine.Skeleton skeleton = fishSpine.Skeleton;
    skeleton.SetSkin(string.IsNullOrEmpty(settings.skin) ? null : skeletonData.FindSkin(settings.skin));
    skeleton.ScaleX = settings.flipX ? -1f : 1f; // face the same way as in the game
    skeleton.ScaleY = 1f;
    skeleton.X = 0f;
    skeleton.Y = 0f;
    skeleton.SetToSetupPose();

    Spine.AnimationState state = fishSpine.AnimationState;
    state.ClearTracks();
    state.SetAnimation(0, swim, true);
    fishSpine.timeScale = Mathf.Max(0.01f, settings.timeScale * SpeedFor(look));
    fishSpine.freeze = false;
    fishSpine.Update(0f); // first swim frame, so the bounds below match what's drawn

    PlaceFish(fishSpine.rectTransform, fishSpineInitPosition, look);
    FitFishSpine(skeleton, Mathf.Abs(settings.scale) > 0f ? Mathf.Abs(settings.scale) : 1f, look);
    fishSpine.Update(0f); // re-pose at the fitted scale and position
    return true;
  }

  // Scales the skeleton (not the transform, which the pop-in tween owns) to the fish's in-game
  // size, shrunk to fit fishMaxSize, and centers it on fishSpine's rect.
  private void FitFishSpine(Spine.Skeleton skeleton, float gameScale, FishRainbowSettings look)
  {
    skeleton.GetBounds(out float x, out float y, out float width, out float height, ref spineBoundsBuffer);
    if (width <= 0f || height <= 0f)
      return;

    RectTransform box = fishSpine.rectTransform;
    // With Layout Scale Mode None, one skeleton unit is referencePixelsPerUnit rect pixels.
    float pixelsPerUnit = fishSpine.canvas != null ? fishSpine.canvas.referencePixelsPerUnit : 100f;
    Vector2 gameSize = new Vector2(width, height) * pixelsPerUnit * gameScale;
    float scale = gameScale * FitScale(gameSize, look);

    // Bounds were measured at scale +-1 with the skeleton at the origin.
    float centerX = x + width * 0.5f;
    float centerY = y + height * 0.5f;
    skeleton.ScaleX *= scale;
    skeleton.ScaleY *= scale;
    Vector2 boxCenter = box.rect.center / pixelsPerUnit;
    skeleton.X = boxCenter.x - centerX * scale;
    skeleton.Y = boxCenter.y - centerY * scale;
  }

  // Restarts the circle's Starting Animation (set on the SkeletonGraphic) from its first frame.
  private void PlayRainbowSpine()
  {
    if (rainbowCircleSpine == null)
      return;

    if (!rainbowCircleSpine.IsValid)
      rainbowCircleSpine.Initialize(false);
    if (!rainbowCircleSpine.IsValid || rainbowCircleSpine.AnimationState == null)
      return;

    string animationName = rainbowCircleSpine.startingAnimation;
    if (string.IsNullOrEmpty(animationName))
      return;

    rainbowCircleSpine.freeze = false;
    rainbowCircleSpine.Skeleton.SetToSetupPose();
    rainbowCircleSpine.AnimationState.SetAnimation(0, animationName, rainbowCircleSpine.startingLoop);
  }

  private void CleanupTweens()
  {
    rainbowTween?.Kill();
    pulseTween?.Kill();
    fishTween?.Kill();
    fishSpineTween?.Kill();
    rainbowTween = null;
    pulseTween = null;
    fishTween = null;
    fishSpineTween = null;
  }

  private void StopTtlRoutine()
  {
    if (ttlRoutine != null)
    {
      StopCoroutine(ttlRoutine);
      ttlRoutine = null;
    }
  }
}
