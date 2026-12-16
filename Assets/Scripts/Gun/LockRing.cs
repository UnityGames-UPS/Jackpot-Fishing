using DG.Tweening;
using UnityEngine;

// The lock-on ring over a gun's target fish: shrinks onto a new target, then spins while it follows.
// Plain class owned by a gun (TorpedoGun, LazerGun); the ring itself is a RectTransform in the scene.
internal class LockRing
{
  private readonly RectTransform rect;
  private readonly Canvas canvas;
  private readonly float scaleMultiplier;
  private readonly float scaleDuration;
  private readonly float rotateDuration;
  private Vector3 initScale;
  private bool scaleCached;
  private Tween scaleTween;
  private Tween rotateTween;
  private Camera worldCamera; // Camera.main, looked up once

  internal BaseFish Target { get; private set; }

  internal LockRing(RectTransform rect, float scaleMultiplier, float scaleDuration, float rotateDuration)
  {
    this.rect = rect;
    this.scaleMultiplier = scaleMultiplier;
    this.scaleDuration = scaleDuration;
    this.rotateDuration = rotateDuration;
    if (rect == null)
      return;
    canvas = rect.GetComponentInParent<Canvas>();
    rect.gameObject.SetActive(false);
  }

  // Same fish: follow it. New fish: replay the lock-on. Null: hide.
  internal void Track(BaseFish target)
  {
    if (rect == null)
      return;

    if (Target == target)
    {
      if (Target != null)
        SetPosition(Target.GetAimPoint());
      return;
    }

    if (target == null)
    {
      Clear();
      return;
    }

    Target = target;
    Play();
    SetPosition(target.GetAimPoint());
  }

  // Only hides a ring this owner is showing, so two guns may share one ring rect.
  internal void Clear()
  {
    bool showing = Target != null;
    Target = null;
    if (rect == null || !showing)
      return;

    scaleTween?.Kill();
    rotateTween?.Kill();
    rect.localRotation = Quaternion.identity;
    if (scaleCached)
      rect.localScale = initScale;
    if (rect.gameObject.activeSelf)
      rect.gameObject.SetActive(false);
  }

  private void Play()
  {
    if (!scaleCached)
    {
      initScale = rect.localScale;
      scaleCached = true;
    }

    rect.gameObject.SetActive(true);
    rect.localRotation = Quaternion.identity;
    rect.localScale = initScale * scaleMultiplier;

    scaleTween?.Kill();
    rotateTween?.Kill();

    scaleTween = rect
      .DOScale(initScale, scaleDuration)
      .SetEase(Ease.OutQuad);

    rotateTween = rect
      .DORotate(new Vector3(0f, 0f, 360f), rotateDuration, RotateMode.FastBeyond360)
      .SetLoops(-1, LoopType.Restart)
      .SetEase(Ease.Linear);
  }

  private void SetPosition(Vector3 worldPos)
  {
    if (worldCamera == null)
      worldCamera = Camera.main;
    Camera cam = worldCamera;
    if (cam == null)
      return;

    Vector3 screenPos = cam.WorldToScreenPoint(worldPos);
    RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : null;
    Camera uiCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
      ? canvas.worldCamera
      : null;

    if (canvasRect != null &&
        RectTransformUtility.ScreenPointToWorldPointInRectangle(canvasRect, screenPos, uiCamera, out Vector3 uiPos))
    {
      rect.position = uiPos;
      return;
    }

    rect.position = screenPos;
  }
}
