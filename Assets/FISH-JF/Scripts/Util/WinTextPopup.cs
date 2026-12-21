using System.Collections;
using UnityEngine;
using DG.Tweening;
using TMPro;
using UnityEngine.Serialization;

// "+amount" win text, from WinTextPool. Two styles: on the fish (stays still, fades in and out)
// and at the gun rig (fades in, then floats up and fades out). Always returns to WinTextPool.
internal class WinTextPopup : MonoBehaviour
{
  [Header("Text")]
  [Tooltip("The win text. Turn Auto Size off: the font size is set per popup.")]
  [SerializeField] private TMP_Text label;
  [Tooltip("Seconds to fade in, and to fade out.")]
  [SerializeField] private float fadeDuration = 0.2f;

  [Header("On The Fish")]
  [Tooltip("Seconds the text stays on the fish before fading out.")]
  [SerializeField] private float holdSeconds = 1.5f;

  [Header("At The Gun")]
  [Tooltip("Slow drift up after it appears: a random distance between these two (pixels).")]
  [SerializeField] private Vector2 slowDriftRange = new Vector2(20f, 40f);
  [Tooltip("Seconds for the slow drift up.")]
  [FormerlySerializedAs("riseDelay")]
  [SerializeField] private float slowRiseDuration = 1f;
  [Tooltip("Then the fast rise while fading out: how far (world units), from wherever the drift ended.")]
  [SerializeField] private float riseDistance = 0.6f;
  [Tooltip("Seconds for the fast rise and fade out.")]
  [SerializeField] private float riseDuration = 0.45f;

  private Tween tween;
  private CanvasGroup canvasGroup;

  private void Awake()
  {
    if (label == null)
      label = GetComponentInChildren<TMP_Text>();

    canvasGroup = GetComponent<CanvasGroup>();
    if (canvasGroup == null)
      canvasGroup = gameObject.AddComponent<CanvasGroup>();
    canvasGroup.blocksRaycasts = false;
    canvasGroup.interactable = false;
  }

  // localOffset: in the parent's units (playfield px), added after placing at worldPos.
  // alpha: its full opacity (opponents' texts are faded).
  internal void PlayOnFish(Vector3 worldPos, Vector2 localOffset, float amount, float fontSize, float alpha)
  {
    Setup(worldPos, amount, fontSize);
    transform.localPosition += (Vector3)localOffset;

    tween = DOTween.Sequence()
      .Append(canvasGroup.DOFade(alpha, fadeDuration))
      .AppendInterval(holdSeconds)
      .Append(canvasGroup.DOFade(0f, fadeDuration))
      .OnComplete(ReturnToPool);
  }

  internal void PlayAtGun(Vector3 worldPos, float amount, float fontSize, float alpha)
  {
    Setup(worldPos, amount, fontSize);
    tween = FloatUpSequence(transform, canvasGroup, slowDriftRange, slowRiseDuration, fadeDuration, riseDistance, riseDuration, alpha)
      .OnComplete(ReturnToPool);
  }

  // Shared with RefundTextPopup: fade in while drifting slowly up a random slowDriftRange (local
  // px), then a fast rise from wherever the drift ended, fading out.
  internal static Sequence FloatUpSequence(Transform target, CanvasGroup group, Vector2 slowDriftRange,
    float slowRiseDuration, float fadeDuration, float riseDistance, float riseDuration, float alpha = 1f)
  {
    float drift = Random.Range(Mathf.Min(slowDriftRange.x, slowDriftRange.y), Mathf.Max(slowDriftRange.x, slowDriftRange.y));
    return DOTween.Sequence()
      .Append(target.DOLocalMoveY(drift, Mathf.Max(0.01f, slowRiseDuration)).SetRelative().SetEase(Ease.OutSine))
      .Join(group.DOFade(alpha, fadeDuration))
      .Append(target.DOMove(Playfield.Upright * Vector3.up * riseDistance, riseDuration).SetRelative().SetEase(Ease.OutQuad))
      .Join(group.DOFade(0f, riseDuration));
  }

  private void Setup(Vector3 worldPos, float amount, float fontSize)
  {
    tween?.Kill();
    transform.position = worldPos;
    transform.rotation = Playfield.Upright;   // upright in both orientations, also on the turned top seats
    transform.localScale = Vector3.one;
    transform.SetAsLastSibling();             // newest on top when they stack

    if (label != null)
    {
      label.text = $"+{amount:0.##}";
      if (fontSize > 0f)
        label.fontSize = fontSize;
    }

    canvasGroup.alpha = 0f;
    gameObject.SetActive(true);
  }

  private void ReturnToPool()
  {
    tween?.Kill();
    tween = null;
    if (WinTextPool.Instance != null)
      WinTextPool.Instance.ReturnToPool(this);
    else
      gameObject.SetActive(false);
  }

  // Disabled mid-animation (a parent turned off): the tween's OnComplete won't run, so give the
  // popup back a frame later (Unity refuses reparenting while a parent is deactivating).
  private void OnDisable()
  {
    if (tween == null)
      return;
    tween.Kill();
    tween = null;
    var pool = WinTextPool.Instance;
    if (pool != null && pool.isActiveAndEnabled)
      pool.StartCoroutine(ReturnNextFrame(pool));
  }

  private IEnumerator ReturnNextFrame(WinTextPool pool)
  {
    yield return null;
    if (this != null && tween == null)
      pool.ReturnToPool(this);
  }
}
