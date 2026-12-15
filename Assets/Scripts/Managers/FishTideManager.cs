using System.Collections;
using DG.Tweening;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

// The fish tide overlay, started by game:formation_alert (game:fish_clear is gone: the server now
// rushes the old fish off through their own spawn keyframes). A dim panel and the "school of fish
// coming" banner fade in and hold, then a wave sweeps the screen right to left; once it covers the
// banner, the banner and panel fade out under it. The wave is timed so that fade ends at the
// tide's duration; the formation's fish follow.
internal class FishTideManager : MonoBehaviour
{
  internal static FishTideManager Instance;

  [Header("Dim Panel and Banner")]
  [Tooltip("Black full-screen panel (BgPanel) that dims the screen during the tide. Raycast Target off.")]
  [SerializeField] private Image dimPanel;
  [Tooltip("Dim panel alpha while the tide is on.")]
  [SerializeField, Range(0f, 1f)] private float dimPanelAlpha = 0.2f;
  [Tooltip("CanvasGroup on TextBgImg: the 'school of fish coming' banner.")]
  [SerializeField] private CanvasGroup banner;
  [Tooltip("Seconds the panel and banner take to fade in.")]
  [SerializeField, Min(0f)] private float fadeInSeconds = 0.3f;
  [Tooltip("Seconds the banner takes to fade out under the wave.")]
  [SerializeField, Min(0f)] private float bannerFadeOutSeconds = 0.2f;
  [Tooltip("Seconds the dim panel takes to fade out.")]
  [SerializeField, Min(0f)] private float dimPanelFadeOutSeconds = 0.5f;
  [Tooltip("Seconds from the alert until the panel and banner are gone (config formationPhaseConfig.textAnimationDurationMs). The wave starts so its wipe ends here; the wave's tail plays on after. The alert's startInMs, when sent, wins.")]
  [SerializeField, Min(0.5f)] private float defaultDurationSeconds = 3f;

  [Header("Wave")]
  [Tooltip("Full-screen wave Spine (water_wave_screen), above the banner. Leave it inactive in the scene.")]
  [SerializeField] private SkeletonGraphic waveSpine;
  [Tooltip("Animation played on the wave Spine.")]
  [SerializeField] private string waveAnimation = "animation";
  [Tooltip("Seconds into the wave when it covers the banner; the banner and panel start fading out then. The wave crosses the screen's middle at about 0.55 s.")]
  [SerializeField, Min(0f)] private float waveCoversBannerAt = 0.55f;

  private Coroutine waveRoutine;
  private Sequence fadeSequence;

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    // The tide overlay must never swallow taps.
    if (waveSpine) waveSpine.raycastTarget = false;
    if (banner)
    {
      banner.interactable = false;
      banner.blocksRaycasts = false;
    }
    Hide();
  }

  // durationSeconds <= 0: defaultDurationSeconds.
  internal void Play(float durationSeconds = 0f)
  {
    float duration = durationSeconds > 0f ? durationSeconds : defaultDurationSeconds;
    float fadeOut = Mathf.Max(bannerFadeOutSeconds, dimPanelFadeOutSeconds);
    float fadeIn = Mathf.Min(fadeInSeconds, duration);
    // The wipe starts no earlier than the end of the fade in (a short duration runs over).
    float waveAt = Mathf.Max(fadeIn, duration - waveCoversBannerAt - fadeOut);
    float fadeOutAt = waveAt + waveCoversBannerAt;

    Hide();
    fadeSequence = DOTween.Sequence();
    if (dimPanel)
    {
      dimPanel.gameObject.SetActive(true);
      fadeSequence.Insert(0f, dimPanel.DOFade(dimPanelAlpha, fadeIn));
      fadeSequence.Insert(fadeOutAt, dimPanel.DOFade(0f, dimPanelFadeOutSeconds));
    }
    if (banner)
    {
      banner.gameObject.SetActive(true);
      fadeSequence.Insert(0f, banner.DOFade(1f, fadeIn));
      fadeSequence.Insert(fadeOutAt, banner.DOFade(0f, bannerFadeOutSeconds));
    }
    fadeSequence.InsertCallback(waveAt, StartWave);
    fadeSequence.OnComplete(HidePanelAndBanner);
    GameLog.Info(LogCategory.UI, $"Fish tide overlay ({duration:F1}s, wave at {waveAt:F2}s)");
  }

  // Every init: a new room drops a tide from the old one.
  internal void Hide()
  {
    HidePanelAndBanner();
    StopWave();
  }

  private void StartWave()
  {
    if (waveSpine == null)
    {
      GameLog.Warn(LogCategory.UI, "Fish tide wave: waveSpine isn't assigned on FishTideManager");
      return;
    }
    StopWave();

    waveSpine.gameObject.SetActive(true);
    if (!waveSpine.gameObject.activeInHierarchy)
      GameLog.Warn(LogCategory.UI, "Fish tide wave: a parent of the wave Spine is inactive, so it won't show");
    if (!waveSpine.IsValid)
      waveSpine.Initialize(false);
    var animation = waveSpine.IsValid ? waveSpine.Skeleton.Data.FindAnimation(waveAnimation) : null;
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Fish tide wave: Spine has no animation '{waveAnimation}' (or no SkeletonDataAsset)");
      waveSpine.gameObject.SetActive(false);
      return;
    }

    waveSpine.freeze = false;
    waveSpine.AnimationState.ClearTracks();
    waveSpine.Skeleton.SetToSetupPose();
    waveSpine.AnimationState.SetAnimation(0, animation, false);
    waveSpine.Update(0f); // first frame now, so the setup pose doesn't flash
    float seconds = animation.Duration / Mathf.Max(0.01f, waveSpine.timeScale);
    GameLog.Info(LogCategory.UI, $"Fish tide wave ({seconds:F1}s)");
    waveRoutine = StartCoroutine(StopWaveAfter(seconds));
  }

  private IEnumerator StopWaveAfter(float seconds)
  {
    yield return new WaitForSecondsRealtime(seconds);
    waveRoutine = null;
    StopWave();
  }

  private void StopWave()
  {
    if (waveRoutine != null)
    {
      StopCoroutine(waveRoutine);
      waveRoutine = null;
    }
    if (waveSpine == null)
      return;
    if (waveSpine.AnimationState != null)
      waveSpine.AnimationState.ClearTracks();
    waveSpine.gameObject.SetActive(false);
  }

  // Panel and banner off at alpha 0 (off rather than just transparent, so the full-screen panel
  // isn't drawn every frame).
  private void HidePanelAndBanner()
  {
    fadeSequence?.Kill();
    fadeSequence = null;
    if (dimPanel)
    {
      var color = dimPanel.color;
      color.a = 0f;
      dimPanel.color = color;
      dimPanel.gameObject.SetActive(false);
    }
    if (banner)
    {
      banner.alpha = 0f;
      banner.gameObject.SetActive(false);
    }
  }
}
