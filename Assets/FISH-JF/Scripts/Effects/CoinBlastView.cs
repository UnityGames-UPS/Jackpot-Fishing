using Spine;
using Spine.Unity;
using UnityEngine;

// One-shot Spine coin blast. Plays when taken from CoinBlastAnimPool and goes back to the pool when the animation ends.
internal class CoinBlastView : MonoBehaviour
{
  [Header("Spine")]
  [Tooltip("The coin blast Spine graphic (coin_blast_SkeletonData).")]
  [SerializeField] private SkeletonGraphic skeleton;
  [Tooltip("Animation to play once.")]
  [SerializeField] private string animationName = "coin_blast";
  [Tooltip("Animation speed (1 = normal).")]
  [SerializeField] private float timeScale = 1f;

  private TrackEntry entry;
  private float baseAlpha = 1f; // the prefab's own opacity

  private void Awake()
  {
    if (skeleton == null)
      skeleton = GetComponent<SkeletonGraphic>();
    if (skeleton != null)
    {
      skeleton.raycastTarget = false;
      baseAlpha = skeleton.color.a;
    }
  }

  private void OnEnable() => Play();

  // Call on every use: blasts are pooled and an opponent's is faded.
  internal void SetAlpha(float alpha)
  {
    if (skeleton == null)
      return;
    Color color = skeleton.color;
    color.a = baseAlpha * alpha;
    skeleton.color = color;
  }

  private void OnDisable() => StopTrack();

  private void Play()
  {
    if (skeleton == null)
    {
      GameLog.Error(LogCategory.UI, "CoinBlastView: SkeletonGraphic not assigned");
      Release();
      return;
    }

    if (!skeleton.IsValid)
      skeleton.Initialize(false);
    if (!skeleton.IsValid || skeleton.AnimationState == null)
    {
      Release();
      return;
    }

    StopTrack();
    skeleton.freeze = false;
    skeleton.timeScale = timeScale;
    skeleton.Skeleton.SetToSetupPose();
    entry = skeleton.AnimationState.SetAnimation(0, animationName, false);
    entry.Complete += OnComplete;
    // Draw the first frame now so the setup pose doesn't flash for one frame.
    skeleton.Update(0f);
  }

  private void StopTrack()
  {
    if (entry != null)
    {
      entry.Complete -= OnComplete;
      entry = null;
    }
    if (skeleton != null && skeleton.AnimationState != null)
      skeleton.AnimationState.ClearTracks();
  }

  private void OnComplete(TrackEntry _) => Release();

  private void Release()
  {
    StopTrack();
    if (CoinBlastAnimPool.Instance != null)
      CoinBlastAnimPool.Instance.ReturnToPool(this);
    else
      gameObject.SetActive(false);
  }
}
