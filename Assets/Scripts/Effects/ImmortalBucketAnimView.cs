using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

internal class ImmortalBucketAnimView : MonoBehaviour
{
  [Header("Big Bucket")]
  [Tooltip("The big bucket.")]
  [SerializeField] private RectTransform bigBucketRect;
  [Tooltip("The big bucket's animation.")]
  [SerializeField] private ImageAnimation bigBucketAnim;
  [Tooltip("The glow behind the big bucket.")]
  [SerializeField] private ImageAnimation glowAnim;
  [Tooltip("How high the big bucket jumps up (pixels).")]
  [SerializeField] private float bigRiseY = 120f;
  [Tooltip("How low the big bucket drops after the jump (pixels).")]
  [SerializeField] private float bigFallY = -40f;
  [Tooltip("Seconds for the big bucket to go up.")]
  [SerializeField] private float bigRiseDuration = 0.35f;
  [Tooltip("Seconds for the big bucket to come down.")]
  [SerializeField] private float bigFallDuration = 0.35f;
  [Tooltip("How much bigger the big bucket gets (x its normal size).")]
  [SerializeField] private float bigScaleMultiplier = 1.3f;

  [Header("Small Buckets")]
  [Tooltip("The small buckets that fly out around the big one.")]
  [SerializeField] private List<SmallBucket> smallBuckets = new List<SmallBucket>();
  [Tooltip("How far apart the small buckets spread sideways (pixels).")]
  [SerializeField] private float smallSpreadX = 80f;
  [Tooltip("How high the small buckets jump (pixels).")]
  [SerializeField] private float smallRiseY = 50f;
  [Tooltip("How low the small buckets drop after the jump (pixels).")]
  [SerializeField] private float smallFallY = -20f;
  [Tooltip("Seconds for small buckets to go up.")]
  [SerializeField] private float smallRiseDuration = 0.3f;
  [Tooltip("Seconds for small buckets to come down.")]
  [SerializeField] private float smallFallDuration = 0.3f;
  [Tooltip("Random sideways change for each small bucket (pixels).")]
  [SerializeField] private float smallRandomX = 90f;
  [Tooltip("Random up/down change for each small bucket (pixels).")]
  [SerializeField] private float smallRandomY = 60f;
  [Tooltip("Random extra jump height for each small bucket (pixels).")]
  [SerializeField] private float smallRandomRiseY = 45f;
  [Tooltip("Random extra drop for each small bucket (pixels).")]
  [SerializeField] private float smallRandomFallY = 30f;
  [Tooltip("Random extra seconds added to each small bucket's rise.")]
  [SerializeField] private float smallRandomRiseDuration = 0.12f;
  [Tooltip("Random extra seconds added to each small bucket's fall.")]
  [SerializeField] private float smallRandomFallDuration = 0.12f;

  private Vector3 bigBaseScale;
  private Tween bigTween;
  private readonly List<Tween> smallTweens = new List<Tween>();
  private Coroutine returnRoutine;

  private System.Action onReturned;

  private void Awake()
  {
    CacheScales();
  }

  private void OnDisable()
  {
    Cleanup();
  }

  // The fish the bucket jumps out of. It follows the fish's back until the fish stops being
  // that fish (pooled and reused) or starts leaving / dying, then stays where it was.
  private ImmortalFish followFish;
  private string followFishId;

  internal void Play(ImmortalFish fish, System.Action onComplete)
  {
    Cleanup();
    onReturned = onComplete;

    followFish = fish;
    followFishId = fish != null ? fish.Id : null;
    if (fish != null)
      transform.position = fish.BucketOriginWorld;
    ResetBuckets();

    StartBucketAnimations();
    StartBucketMovement();

  }

  private void LateUpdate()
  {
    if (followFish == null)
      return;
    if (followFish.Id != followFishId || followFish.isDespawning)
    {
      followFish = null;
      return;
    }
    transform.position = followFish.BucketOriginWorld;
  }

  internal void ReturnToPool()
  {
    Cleanup();
    onReturned?.Invoke();
    onReturned = null;

    var pool = ImmortalBucketAnimPool.Instance;
    if (pool != null)
      pool.ReturnToPool(this);
    else
      gameObject.SetActive(false);
  }

  private void StartBucketAnimations()
  {
    if (glowAnim != null)
    {
      glowAnim.doLoopAnimation = false;
      glowAnim.OnAnimationComplete = HandleGlowComplete;
      glowAnim.StartAnimation();
    }

    if (bigBucketAnim != null)
    {
      bigBucketAnim.doLoopAnimation = true;
      bigBucketAnim.StartAnimation();
    }

    for (int i = 0; i < smallBuckets.Count; i++)
    {
      var bucket = smallBuckets[i];
      if (bucket.anim == null)
        continue;
      bucket.anim.doLoopAnimation = true;
      bucket.anim.StartAnimation();
    }
  }

  private void StartBucketMovement()
  {
    if (bigBucketRect != null)
    {
      bigTween = DOTween.Sequence()
        .Append(bigBucketRect.DOLocalMoveY(bigRiseY, bigRiseDuration).SetEase(Ease.OutQuad))
        .Append(bigBucketRect.DOLocalMoveY(bigFallY, bigFallDuration).SetEase(Ease.InQuad))
        .OnComplete(() =>
        {
          returnRoutine = StartCoroutine(ReturnAfterDelay(1f));
        });
    }

    int count = smallBuckets.Count;
    for (int i = 0; i < count; i++)
    {
      var bucket = smallBuckets[i];
      if (bucket.rect == null)
        continue;

      float sign = (i % 2 == 0) ? -1f : 1f;
      float spreadStep = 1f + (i / 2) * 0.1f;
      float randomX = Random.Range(-smallRandomX, smallRandomX);
      float randomY = Random.Range(-smallRandomY, smallRandomY);
      float randomRise = Random.Range(-smallRandomRiseY, smallRandomRiseY);
      float randomFall = Random.Range(-smallRandomFallY, smallRandomFallY);
      float targetX = smallSpreadX * sign * spreadStep + randomX;
      float riseY = smallRiseY + randomY + randomRise;
      float fallY = smallFallY + randomY * 0.5f + randomFall;
      float riseDuration = Mathf.Max(0.01f, smallRiseDuration + Random.Range(-smallRandomRiseDuration, smallRandomRiseDuration));
      float fallDuration = Mathf.Max(0.01f, smallFallDuration + Random.Range(-smallRandomFallDuration, smallRandomFallDuration));

      bucket.rect.gameObject.SetActive(true);
      Tween tween = DOTween.Sequence()
        .Append(bucket.rect.DOLocalMove(new Vector3(targetX, riseY, 0f), riseDuration)
          .SetEase(Ease.OutQuad))
        .Append(bucket.rect.DOLocalMove(new Vector3(targetX, fallY, 0f), fallDuration)
          .SetEase(Ease.InQuad))
        .OnComplete(() => bucket.rect.gameObject.SetActive(false));

      smallTweens.Add(tween);
    }
  }

  private IEnumerator ReturnAfterDelay(float delay)
  {
    yield return new WaitForSecondsRealtime(delay);
    ReturnToPool();
  }

  private void ResetBuckets()
  {
    if (bigBucketRect != null)
    {
      bigBucketRect.localPosition = Vector3.zero;
      bigBucketRect.localScale = bigBaseScale * Mathf.Max(0.01f, bigScaleMultiplier);
      bigBucketRect.gameObject.SetActive(true);
    }

    for (int i = 0; i < smallBuckets.Count; i++)
    {
      var bucket = smallBuckets[i];
      if (bucket.rect == null)
        continue;
      bucket.rect.localPosition = Vector3.zero;
      bucket.rect.localScale = bucket.baseScale;
      bucket.rect.gameObject.SetActive(true);
    }
  }

  private void CacheScales()
  {
    if (bigBucketRect != null)
      bigBaseScale = bigBucketRect.localScale;

    for (int i = 0; i < smallBuckets.Count; i++)
    {
      var bucket = smallBuckets[i];
      if (bucket.rect == null)
        continue;
      bucket.baseScale = bucket.rect.localScale;
    }
  }

  private void Cleanup()
  {
    followFish = null;
    followFishId = null;

    if (returnRoutine != null)
    {
      StopCoroutine(returnRoutine);
      returnRoutine = null;
    }

    bigTween?.Kill();
    bigTween = null;

    for (int i = 0; i < smallTweens.Count; i++)
      smallTweens[i]?.Kill();
    smallTweens.Clear();

    if (bigBucketAnim != null)
      bigBucketAnim.StopAnimation();
    if (glowAnim != null)
    {
      glowAnim.OnAnimationComplete = null;
      glowAnim.StopAnimation();
    }

    for (int i = 0; i < smallBuckets.Count; i++)
    {
      var bucket = smallBuckets[i];
      if (bucket.anim != null)
        bucket.anim.StopAnimation();
    }
  }

  private void HandleGlowComplete()
  {
    if (glowAnim == null)
      return;
    glowAnim.StopAnimation();
  }
}
