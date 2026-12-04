using System.Collections;
using DG.Tweening;
using Spine.Unity;
using TMPro;
using UnityEngine;

internal class RainbowWinAnimationView : MonoBehaviour
{
  [Header("Animations")]
  [Tooltip("The spinning rainbow circle (Spine). Plays its Starting Animation from the start on every win.")]
  [SerializeField] private SkeletonGraphic rainbowCircleSpine;
  [Tooltip("The blast behind the circle.")]
  [SerializeField] private ImageAnimation blastAnimation;
  [Tooltip("The fish shown in the middle.")]
  [SerializeField] private ImageAnimation fishAnimation;

  [Header("Win Text")]
  [Tooltip("Text that shows how much was won.")]
  [SerializeField] private TMP_Text winAmountLabel;

  [Header("Timing")]
  [Tooltip("Seconds for the circle to pop in.")]
  [SerializeField] private float appearDuration = 0.18f;
  [Tooltip("How the circle pop-in moves.")]
  [SerializeField] private Ease appearEase = Ease.OutBack;
  [Tooltip("Seconds for the win text to pop in.")]
  [SerializeField] private float textAppearDuration = 0.22f;
  [Tooltip("How the win text pop-in moves.")]
  [SerializeField] private Ease textAppearEase = Ease.OutBack;
  [Tooltip("How much the win text grows when it pulses (0.12 = 12% bigger).")]
  [SerializeField] private float pulseScale = 0.12f;
  [Tooltip("Seconds for one text pulse.")]
  [SerializeField] private float pulseDuration = 0.55f;
  [Tooltip("Seconds the whole thing stays on screen. 0 = never hides by itself.")]
  [SerializeField] private float ttl = 2.5f;
  [Tooltip("How much faster the middle fish animates than normal.")]
  [SerializeField] private float fishSpeedMultiplier = 2f;

  private Vector3 rainbowInitScale;
  private Vector3 blastInitScale;
  private Vector3 fishInitScale;
  private Vector3 textInitScale;
  private Tween rainbowTween;
  private Tween blastTween;
  private Tween fishTween;
  private Tween textTween;
  private Tween pulseTween;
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
    CleanupTweens();
    StopAnimations();
    StopTtlRoutine();
  }

  internal void Play(BaseFish fish, FishData fishData, float winAmount)
  {
    if (fish == null || fishData == null || winAmount <= 0)
      return;

    CleanupTweens();
    StopAnimations();
    StopTtlRoutine();

    CacheScales();
    ResetVisuals();

    Vector3 spawnPos = ResolveSpawnPosition(fish);
    transform.position = spawnPos;

    if (winAmountLabel != null)
      winAmountLabel.text = winAmount.ToString("0.##");

    if (fishAnimation != null && fishData.animationFrames != null && fishData.animationFrames.Length > 0)
    {
      float speed = Mathf.Max(0.01f, fishData.animationSpeed * Mathf.Max(0.01f, fishSpeedMultiplier));
      fishAnimation.SetAnimationData(fishData.animationFrames, speed, fishData.loop);
      fishAnimation.StartAnimation();
    }

    PlayRainbowSpine();

    if (blastAnimation != null)
    {
      blastAnimation.doLoopAnimation = false;
      blastAnimation.OnAnimationComplete = HandleBlastComplete;
      blastAnimation.StartAnimation();
    }
    else
    {
      HandleBlastComplete();
    }

    rainbowTween = ScaleUp(rainbowCircleSpine, rainbowInitScale);
    blastTween = ScaleUp(blastAnimation, blastInitScale);
    fishTween = ScaleUp(fishAnimation, fishInitScale);

    if (ttl > 0f)
      ttlRoutine = StartCoroutine(TtlReturnRoutine(ttl));
  }

  private Vector3 ResolveSpawnPosition(BaseFish fish)
  {
    RectTransform spawnArea = transform.parent as RectTransform;
    if (spawnArea == null)
      return fish.ColliderMidPoint;

    Vector3[] corners = new Vector3[4];
    spawnArea.GetWorldCorners(corners);
    float minX = corners[0].x;
    float maxX = corners[2].x;
    float minY = corners[0].y;
    float maxY = corners[2].y;
    float x = Random.Range(minX, maxX);
    float y = Random.Range(minY, maxY);
    return new Vector3(x, y, fish.ColliderMidPoint.z);
  }

  internal void ReturnToPool()
  {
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

  private void HandleBlastComplete()
  {
    if (winAmountLabel == null)
      return;

    winAmountLabel.gameObject.SetActive(true);
    winAmountLabel.transform.localScale = Vector3.zero;

    textTween = winAmountLabel.transform
      .DOScale(textInitScale, textAppearDuration)
      .SetEase(textAppearEase)
      .OnComplete(StartPulse);
  }

  private void StartPulse()
  {
    if (winAmountLabel == null)
      return;

    pulseTween?.Kill();
    Vector3 pulseTarget = textInitScale * (1f + Mathf.Max(0f, pulseScale));
    pulseTween = winAmountLabel.transform
      .DOScale(pulseTarget, pulseDuration)
      .SetEase(Ease.InOutSine)
      .SetLoops(-1, LoopType.Yoyo);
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
    if (blastAnimation != null)
      blastInitScale = blastAnimation.transform.localScale;
    if (fishAnimation != null)
      fishInitScale = fishAnimation.transform.localScale;
    if (winAmountLabel != null)
      textInitScale = winAmountLabel.transform.localScale;

    scalesCached = true;
  }

  private void ResetVisuals()
  {
    SetScale(rainbowCircleSpine, Vector3.zero);
    SetScale(blastAnimation, Vector3.zero);
    SetScale(fishAnimation, Vector3.zero);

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
    if (blastAnimation != null)
    {
      blastAnimation.OnAnimationComplete = null;
      blastAnimation.StopAnimation();
    }

    if (rainbowCircleSpine != null && rainbowCircleSpine.AnimationState != null)
      rainbowCircleSpine.AnimationState.ClearTracks();
    fishAnimation?.StopAnimation();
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
    blastTween?.Kill();
    fishTween?.Kill();
    textTween?.Kill();
    pulseTween?.Kill();
    rainbowTween = null;
    blastTween = null;
    fishTween = null;
    textTween = null;
    pulseTween = null;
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
