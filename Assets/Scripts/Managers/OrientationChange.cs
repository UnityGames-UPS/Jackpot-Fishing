using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;
using System.Collections;
using UnityEngine.Serialization;

// The host calls SendMessage('OC', 'SwitchDisplay', "<w>,<h>") on resize/rotation.
// The GameObject must stay named "OC".
public class OrientationChange : MonoBehaviour
{
  public static OrientationChange Instance;
  [Tooltip("Main UI root that turns for portrait or landscape.")]
  [SerializeField] private RectTransform UIWrapperPrimary;
  [Tooltip("Second UI root that turns with it.")]
  [SerializeField] private RectTransform UIWrapperSecondary;
  [Tooltip("Main canvas scaler, changed on rotate.")]
  [SerializeField] private CanvasScaler CanvasScalerPrimary;
  [Tooltip("Second canvas scaler, changed on rotate.")]
  [SerializeField] private CanvasScaler CanvasScalerSecondary;
  [Tooltip("Widest both UI roots can stretch to on screens wider than their base width (height stays fixed).")]
  [FormerlySerializedAs("secondaryMaxWidth")]
  [SerializeField] private float wrapperMaxWidth = 2047f;
  [Tooltip("Seconds for the turn animation.")]
  [SerializeField] private float transitionDuration = 0.2f;
  [Tooltip("Seconds to wait for the device to finish turning before changing the UI.")]
  [SerializeField] private float waitForRotation = 0.2f;

  private Tween matchTweenPrimary;
  private Tween matchTweenSecondary;
  private Tween rotationTweenPrimary;
  private Tween rotationTweenSecondary;
  private Tween widthTweenPrimary;
  private Tween widthTweenSecondary;
  private float primaryBaseWidth;
  private float secondaryBaseWidth;
  private Coroutine rotationRoutine;
  internal bool IsLandscape;
  internal int CurrentWidth;
  internal int CurrentHeight;

  private void Awake()
  {
    Instance = this;
    if (UIWrapperPrimary != null) primaryBaseWidth = UIWrapperPrimary.sizeDelta.x;
    if (UIWrapperSecondary != null) secondaryBaseWidth = UIWrapperSecondary.sizeDelta.x;
  }

  private void Start()
  {
    ApplyMatch(Screen.width, Screen.height);
  }

  private void SwitchDisplay(string dimensions)
  {
    if (rotationRoutine != null) StopCoroutine(rotationRoutine);
    rotationRoutine = StartCoroutine(RotationCoroutine(dimensions));
  }

  private IEnumerator RotationCoroutine(string dimensions)
  {
    yield return new WaitForSecondsRealtime(waitForRotation);
    string[] parts = dimensions.Split(',');
    if (parts.Length == 2 && int.TryParse(parts[0], out int width) && int.TryParse(parts[1], out int height) && width > 0 && height > 0)
    {
      ApplyMatch(width, height);
    }
    else
    {
      GameLog.Warn(LogCategory.Lifecycle, "Invalid format received in SwitchDisplay: " + dimensions);
    }
  }

  private void ApplyMatch(int width, int height)
  {
    IsLandscape = width > height;
    GameLog.Info(LogCategory.Lifecycle, $"Display {width}x{height} ({(IsLandscape ? "landscape" : "portrait")})");
    CurrentWidth = IsLandscape ? width : height;
    CurrentHeight = IsLandscape ? height : width;

    Quaternion targetRotation = IsLandscape ? Quaternion.identity : Quaternion.Euler(0, 0, -90);
    RotateWrapper(UIWrapperPrimary, targetRotation, ref rotationTweenPrimary);
    RotateWrapper(UIWrapperSecondary, targetRotation, ref rotationTweenSecondary);

    TweenMatch(CanvasScalerPrimary, width, height, ref matchTweenPrimary);
    TweenMatch(CanvasScalerSecondary, width, height, ref matchTweenSecondary);
    TweenWrapperWidth(UIWrapperPrimary, CanvasScalerPrimary, primaryBaseWidth, ref widthTweenPrimary);
    TweenWrapperWidth(UIWrapperSecondary, CanvasScalerSecondary, secondaryBaseWidth, ref widthTweenSecondary);
  }

  // Stretches a wrapper into the spare width of wide screens, from its base width
  // (1920) up to wrapperMaxWidth. The canvas scale fits the reference rect inside
  // the screen, so the room available in canvas units is the long screen side
  // divided by that scale. The primary wrapper is the playfield (Parent1): its pivot
  // is centred, so widening it doesn't move server coordinates (see Playfield).
  private void TweenWrapperWidth(RectTransform wrapper, CanvasScaler scaler, float baseWidth, ref Tween tween)
  {
    if (wrapper == null || scaler == null) return;

    Vector2 refRes = scaler.referenceResolution;
    float scale = Mathf.Min(CurrentWidth / refRes.x, CurrentHeight / refRes.y);
    if (scale <= 0f) return;

    float maxWidth = Mathf.Max(baseWidth, wrapperMaxWidth);
    float targetWidth = Mathf.Clamp(CurrentWidth / scale, baseWidth, maxWidth);

    if (tween != null && tween.IsActive()) tween.Kill();
    tween = wrapper.DOSizeDelta(new Vector2(targetWidth, wrapper.sizeDelta.y), transitionDuration).SetEase(Ease.InOutQuad);
  }

  private void RotateWrapper(RectTransform wrapper, Quaternion targetRotation, ref Tween tween)
  {
    if (wrapper == null) return;
    if (tween != null && tween.IsActive()) tween.Kill();
    tween = wrapper.DOLocalRotateQuaternion(targetRotation, transitionDuration).SetEase(Ease.OutCubic);
  }

  private void TweenMatch(CanvasScaler scaler, int width, int height, ref Tween tween)
  {
    if (scaler == null) return;

    float targetMatch = GetTargetMatch(scaler.referenceResolution, width, height);
    if (tween != null && tween.IsActive()) tween.Kill();
    tween = DOTween.To(() => scaler.matchWidthOrHeight, x => scaler.matchWidthOrHeight = x, targetMatch, transitionDuration).SetEase(Ease.InOutQuad);
  }

  // Continuous log-space match: picks the match value whose canvas scale fits the
  // reference rect fully inside the screen (rotated in portrait).
  private float GetTargetMatch(Vector2 referenceResolution, int width, int height)
  {
    float refW = referenceResolution.x;
    float refH = referenceResolution.y;

    float widthScale = (float)width / refW;
    float heightScale = (float)height / refH;

    float targetScale;
    if (IsLandscape)
    {
      targetScale = Mathf.Min(widthScale, heightScale);
    }
    else
    {
      float portraitWidthScale = (float)height / refW;
      float portraitHeightScale = (float)width / refH;
      targetScale = Mathf.Min(portraitWidthScale, portraitHeightScale);
    }

    if (Mathf.Abs(heightScale - widthScale) < 0.0001f)
      return 0.5f;

    float logRatio = Mathf.Log(heightScale / widthScale);
    float targetMatch = Mathf.Log(targetScale / widthScale) / logRatio;
    return Mathf.Clamp01(targetMatch);
  }

#if UNITY_EDITOR
  private void Update()
  {
    if (Input.GetKeyDown(KeyCode.Space))
    {
      SwitchDisplay(Screen.width + "," + Screen.height);
    }
  }
#endif
}
