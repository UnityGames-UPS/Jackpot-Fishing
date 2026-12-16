using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

// The fish tide overlay, started by game:formation_alert (game:fish_clear is gone: the server now
// rushes the old fish off through their own spawn keyframes). A dim panel and the "school of fish
// coming" banner fade in and hold, then a wave sweeps the screen right to left; once it covers the
// banner, the banner and panel fade out under it. The wave is timed so that fade ends at the
// tide's duration; the formation's fish follow.
//
// It also holds locked and auto fire during the rush (see "Shot hold" below): the server sends no warning,
// but the rush is already in the old fish's keyframes, often 30 s ahead.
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

  [Header("Shot Hold (tide rush)")]
  [Tooltip("A fish is rushing off when one of its keyframe segments is at least this many times its normal speed. The server uses 6x today (more soon); normal fish stay around 1x.")]
  [SerializeField, Min(1.5f)] private float rushSpeedRatio = 3f;
  [Tooltip("How many fish must start rushing at the same moment before shots are held. With fewer, the formation alert starts the hold.")]
  [SerializeField, Min(1)] private int rushMinFish = 5;
  [Tooltip("Seconds before the rush starts that shooting stops.")]
  [SerializeField, Min(0f)] private float rushLeadSeconds = 0.2f;
  [Tooltip("Safety: shooting comes back after this many seconds of hold even if no formation fish shows up. Time while the room is frozen doesn't count.")]
  [SerializeField, Min(1f)] private float maxHoldSeconds = 20f;

  private Coroutine waveRoutine;
  private Sequence fadeSequence;

  private void Awake()
  {
    Instance = this;
  }

  private void Update()
  {
    UpdateShotHold();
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

  #region Shot hold
  // The server rushes every fish on screen off at one moment (T), a few times faster, through their
  // game:fish_spawned keyframes, then sends game:formation_alert at about T. Shots at rushing fish
  // only get refunded, so locked and auto fire holds from just before T until the first formation
  // fish enters. Its fish_spawned arrives with the alert, but its spawnTime is about 10 s later,
  // so the hold lasts until that spawnTime, not the event. Auto fishing pauses, the laser drops
  // its beam and torpedo lock mode waits; their locks stay set and fire again after. Manual shots
  // (normal gun, no-lock torpedo taps) are not held.

  // Two fish rush "at the same moment" when their rush starts are this close (live: within 10 ms).
  private const double RushGroupWindowMs = 300;
  // Rushes this far in the past are forgotten.
  private const double RushForgetMs = 60000;

  private sealed class RushFish
  {
    internal string id;
    internal ServerPath path;
    internal double rushAfterMs; // ms after spawn
    internal bool armed;         // part of a group of rushMinFish
    internal double RushAt => path.SpawnTime + rushAfterMs; // server ms (shifts with a freeze)
  }

  private readonly List<RushFish> rushFish = new();
  private readonly List<ServerPath> formationPaths = new();
  private double holdRushAt = double.NaN; // T of the current hold; NaN = not holding
  private float holdSeconds;

  // Laser and torpedo lock mode hold fire while true; auto fishing is paused. Manual shots aren't held.
  internal bool HoldsLockedFire { get; private set; }

  // FishManager.SpawnFromServer, for every fish (init's too). live = a game:fish_spawned.
  internal void OnFishSpawned(BaseFish fish, SpawnedFish dto, bool live)
  {
    if (fish == null || fish.Path == null || dto == null)
      return;

    ServerPath path = fish.Path;
    double rushAfter = path.FindSpeedUpMs(dto.speed, rushSpeedRatio);
    if (rushAfter < 0)
    {
      // The formation's fish: a fish without a rush, sent once the rush moment is known.
      double rushAt = HoldsLockedFire ? holdRushAt : ArmedRushAt();
      if (live && !double.IsNaN(rushAt) && path.SpawnTime >= rushAt)
        formationPaths.Add(path);
      return;
    }

    var entry = new RushFish { id = dto.id, path = path, rushAfterMs = rushAfter };
    rushFish.Add(entry);
    if (CountGroup(entry) >= rushMinFish)
    {
      entry.armed = true;
      bool firstArmed = true;
      foreach (var other in rushFish)
      {
        if (other == entry || System.Math.Abs(other.RushAt - entry.RushAt) > RushGroupWindowMs)
          continue;
        firstArmed &= !other.armed;
        other.armed = true;
      }
      if (firstArmed)
        GameLog.Info(LogCategory.Fish,
          $"Fish tide predicted: {rushMinFish} fish rush off at {entry.RushAt:F0} (in {(entry.RushAt - ServerClock.NowMs) / 1000.0:F1}s)");
    }
  }

  // game:formation_alert (not the editor mock): the rush is now. Starts the hold if the keyframes
  // didn't (fewer than rushMinFish fish on screen).
  internal void OnFormationAlert()
  {
    if (HoldsLockedFire)
      return;
    double armed = ArmedRushAt();
    BeginHold(double.IsNaN(armed) ? ServerClock.NowMs : armed, "formation alert");
  }

  // Every init: a hold from the old room ends.
  internal void ResetShotHold()
  {
    EndHold(null);
    rushFish.Clear();
    formationPaths.Clear();
  }

  private void UpdateShotHold()
  {
    if (!ServerClock.IsSynced)
      return;
    double now = ServerClock.NowMs;

    if (HoldsLockedFire)
    {
      if (!RoomFreeze.IsFrozen)
        holdSeconds += Time.unscaledDeltaTime;
      foreach (var path in formationPaths)
      {
        if (path.ElapsedAt(now) >= 0)
        {
          EndHold("first formation fish entered");
          return;
        }
      }
      if (holdSeconds >= maxHoldSeconds)
        EndHold($"no formation fish after {maxHoldSeconds:F0}s");
      return;
    }

    if (rushFish.Count == 0)
      return;

    rushFish.RemoveAll(e => now - e.RushAt > RushForgetMs);
    if (RoomFreeze.IsFrozen)
      return;

    // The armed fish still on screen decide (their paths shift with a freeze). Only when all of
    // them are gone (killed) do the dead ones' unshifted paths stand in.
    RushFish due = FindDue(now, true, out bool anyAlive);
    if (!anyAlive)
      due = FindDue(now, false, out _);
    if (due != null)
      BeginHold(due.RushAt, "fish rush keyframes");
  }

  // The first armed fish (alive or not, as asked) whose rush is rushLeadSeconds away or less.
  private RushFish FindDue(double now, bool alive, out bool anyMatched)
  {
    anyMatched = false;
    double leadMs = rushLeadSeconds * 1000.0;
    foreach (var entry in rushFish)
    {
      if (!entry.armed || IsAlive(entry) != alive)
        continue;
      anyMatched = true;
      if (entry.path.ElapsedAt(now) >= entry.rushAfterMs - leadMs)
        return entry;
    }
    return null;
  }

  private static bool IsAlive(RushFish entry) =>
    FishManager.Instance != null && FishManager.Instance.TryGetFish(entry.id, out var fish) && fish.Path == entry.path;

  private int CountGroup(RushFish entry)
  {
    int count = 0;
    foreach (var other in rushFish)
      if (System.Math.Abs(other.RushAt - entry.RushAt) <= RushGroupWindowMs)
        count++;
    return count;
  }

  // The rush moment of an armed group, or NaN.
  private double ArmedRushAt()
  {
    double best = double.NaN;
    foreach (var entry in rushFish)
      if (entry.armed && (double.IsNaN(best) || entry.RushAt < best))
        best = entry.RushAt;
    return best;
  }

  private void BeginHold(double rushAt, string reason)
  {
    if (HoldsLockedFire)
      return;
    HoldsLockedFire = true;
    holdRushAt = rushAt;
    holdSeconds = 0f;
    // Formation fish sent before the hold started (event order) still count.
    rushFish.RemoveAll(e => e.armed);
    AutoFishManager.Instance?.SetPaused(AutoFishPause.FishTide, true);
    GameLog.Info(LogCategory.UI, $"Fish tide: locked / auto fire held ({reason}), rush at {rushAt:F0}");
  }

  private void EndHold(string reason)
  {
    if (!HoldsLockedFire)
      return;
    HoldsLockedFire = false;
    holdRushAt = double.NaN;
    formationPaths.Clear();
    AutoFishManager.Instance?.SetPaused(AutoFishPause.FishTide, false);
    if (reason != null)
      GameLog.Info(LogCategory.UI, $"Fish tide: locked / auto fire back ({reason}, held {holdSeconds:F1}s)");
  }
  #endregion
}
