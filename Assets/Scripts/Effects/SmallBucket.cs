  using UnityEngine;
  using UnityEngine.UI;
  
  [RequireComponent(typeof(ImageAnimation))]
  [RequireComponent(typeof(RectTransform))]
  internal class SmallBucket : MonoBehaviour
  {
    [Tooltip("This bucket's RectTransform.")]
    [SerializeField] internal RectTransform rect;
    [Tooltip("This bucket's animation.")]
    [SerializeField] internal ImageAnimation anim;
    internal Vector3 baseScale;
    private void OnValidate() {
      rect = this.transform as RectTransform;
      anim = GetComponent<ImageAnimation>();
    }
  }
