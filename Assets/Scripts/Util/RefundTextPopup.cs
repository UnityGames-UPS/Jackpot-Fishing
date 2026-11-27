using UnityEngine;
using DG.Tweening;
using TMPro;

public class RefundTextPopup : MonoBehaviour
{
  [Tooltip("The refund text.")]
  [SerializeField] private TMP_Text label;
  [Tooltip("How far the text floats up.")]
  [SerializeField] private float riseDistance = 0.6f;
  [Tooltip("Seconds to float up.")]
  [SerializeField] private float riseDuration = 0.45f;
  [Tooltip("Seconds to fade out.")]
  [SerializeField] private float fadeDuration = 0.2f;
  [Tooltip("Seconds the text waits before fading.")]
  [SerializeField] private float fadeOutDealy = 1f;

  private Tween tween;
  private CanvasGroup canvasGroup;
  private GenericObjectPool<RefundTextPopup> owner; // the pool this came from; null = RefundTextPool

  private void Awake()
  {
    if (label == null)
      label = GetComponentInChildren<TMP_Text>();

    canvasGroup = GetComponent<CanvasGroup>();
    if (canvasGroup == null)
      canvasGroup = gameObject.AddComponent<CanvasGroup>();
  }

  internal void Play(Vector3 worldPos, float amount, string prefix = "", GenericObjectPool<RefundTextPopup> pool = null)
  {
    tween?.Kill();
    owner = pool;

    transform.position = worldPos;
    transform.localScale = Vector3.one;

    if (label != null)
      label.text = $"{prefix}{amount:0.##}";

    canvasGroup.alpha = 0f;
    gameObject.SetActive(true);

    Vector3 endPos = worldPos + Vector3.up * riseDistance;
    tween = DOTween.Sequence()
      .Append(canvasGroup.DOFade(1f, fadeDuration))
      .AppendInterval(fadeOutDealy)
      .Append(transform.DOMove(endPos, riseDuration).SetEase(Ease.OutQuad))
      .Join(canvasGroup.DOFade(0f, fadeDuration))
      .OnComplete(ReturnToPool);
  }

  private void ReturnToPool()
  {
    tween?.Kill();
    if (owner != null)
      owner.ReturnToPool(this);
    else
      RefundTextPool.Instance.ReturnToPool(this);
  }
}
