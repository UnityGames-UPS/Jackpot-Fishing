using UnityEngine;
using DG.Tweening;
using UnityEngine.UI;

// The marker shown where a bullet hits a fish, coloured by the bullet's bet tier.
internal class HitMarker : MonoBehaviour
{
  [Tooltip("The hit marker image.")]
  [SerializeField] private Image image;
  [Tooltip("Seconds for the marker to pop in.")]
  [SerializeField] private float scaleDuration = 0.08f;
  [Tooltip("Seconds the marker waits before fading.")]
  [SerializeField] private float fadeDelay = 0.05f;
  [Tooltip("Seconds for the marker to fade out.")]
  [SerializeField] private float fadeDuration = 0.15f;

  [Header("Bet Tier Art")]
  [Tooltip("Marker art for each bet level.")]
  [SerializeField] private TierSprites markerSprites;

  private Tween tween;
  
  // tier: the bet tier of the bullet that hit, which picks the marker's colour.
  // opponent: an opponent's bullet, drawn at GunManager's opponent opacity.
  internal void Play(Vector3 worldPos, GunTier tier = GunTier.Base, bool opponent = false)
  {
    tween?.Kill();
    markerSprites.ApplyTo(image, tier);

    transform.position = worldPos;
    transform.localScale = Vector3.zero;

    image.color = new Color(1f, 1f, 1f, GunManager.OpponentAlpha(opponent));
    gameObject.SetActive(true);

    tween = DOTween.Sequence()
        .Append(transform.DOScale(1f, scaleDuration).SetEase(Ease.OutBack))
        .AppendInterval(fadeDelay)
        .Append(image.DOFade(0f, fadeDuration))
        .OnComplete(ReturnToPool);
  }

  private void ReturnToPool()
  {
    tween?.Kill();
    HitMarkerPool.Instance.ReturnToPool(this);
  }
}
