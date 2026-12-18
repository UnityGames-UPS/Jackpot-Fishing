using UnityEngine;
using DG.Tweening;
using TMPro;
using UnityEngine.Serialization;

// Refund text (a locked shot whose target was gone). Always returns to RefundTextPool.
internal class RefundTextPopup : MonoBehaviour
{
  [Tooltip("The refund text.")]
  [SerializeField] private TMP_Text label;
  [Tooltip("Slow drift up after it appears: a random distance between these two (pixels).")]
  [SerializeField] private Vector2 slowDriftRange = new Vector2(20f, 40f);
  [Tooltip("Seconds for the slow drift up.")]
  [FormerlySerializedAs("fadeOutDealy")]
  [SerializeField] private float slowRiseDuration = 1f;
  [Tooltip("Then the fast rise while fading out: how far (world units), from wherever the drift ended.")]
  [SerializeField] private float riseDistance = 0.6f;
  [Tooltip("Seconds for the fast rise and fade out.")]
  [SerializeField] private float riseDuration = 0.45f;
  [Tooltip("Seconds to fade in.")]
  [SerializeField] private float fadeDuration = 0.2f;

  private Tween tween;
  private CanvasGroup canvasGroup;

  private void Awake()
  {
    if (label == null)
      label = GetComponentInChildren<TMP_Text>();

    canvasGroup = GetComponent<CanvasGroup>();
    if (canvasGroup == null)
      canvasGroup = gameObject.AddComponent<CanvasGroup>();
  }

  internal void Play(Vector3 worldPos, float amount)
  {
    tween?.Kill();

    transform.position = worldPos;
    transform.localScale = Vector3.one;

    if (label != null)
      label.text = $"{amount:0.##}";

    canvasGroup.alpha = 0f;
    gameObject.SetActive(true);

    tween = WinTextPopup.FloatUpSequence(transform, canvasGroup, slowDriftRange, slowRiseDuration, fadeDuration, riseDistance, riseDuration)
      .OnComplete(ReturnToPool);
  }

  private void ReturnToPool()
  {
    tween?.Kill();
    if (RefundTextPool.Instance != null)
      RefundTextPool.Instance.ReturnToPool(this);
    else
      gameObject.SetActive(false);
  }
}
