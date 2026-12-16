using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Auto fishing: the setup panel and the run that fires on its own after Confirm.
// Client-only; the server just sees ordinary FIRE / SHOOT / LASER_STOP / ENERGY_BOOST requests.
//   Fish mode (Torpedo off, Directional off): laser on the best selected fish.
//   Torpedo mode: torpedoes on the best selected fish.
//   Directional mode: normal gun firing nonstop at one point the player can move.
// Must sit on an always-active object (not the panel root, which is hidden in Awake).
internal class AutoFishManager : MonoBehaviour
{
  private const int DefaultShotCount = 3000;
  private const int MaxShotCount = 99999;

  internal static AutoFishManager Instance;

  [Header("Panel")]
  [Tooltip("The auto fishing panel. Hidden on start.")]
  [SerializeField] private GameObject panelRoot;
  [Tooltip("Optional close (X) button. Closing never starts auto fishing.")]
  [SerializeField] private Button closeButton;
  [Tooltip("Clears every fish card.")]
  [SerializeField] private Button reselectButton;
  [Tooltip("Selects every fish card.")]
  [SerializeField] private Button selectAllButton;
  [Tooltip("Starts auto fishing with these settings.")]
  [SerializeField] private Button confirmButton;
  [Tooltip("The 16 fish cards.")]
  [SerializeField] private AutoFishView[] fishViews;
  [Tooltip("Dark cover over the fish cards, shown while Directional shooting is on.")]
  [SerializeField] private GameObject fishViewsBlackOverlay;

  [Header("Toggles")]
  [Tooltip("'25 odds below the fish': also shoot every fish with odds of 25 or less.")]
  [SerializeField] private Button lowOddsToggle;
  [Tooltip("'Auto Use Electric Cannon': fire the energy boost as soon as it's ready.")]
  [SerializeField] private Button electricCannonToggle;
  [Tooltip("'Use Torpedo'. Turns Directional shooting off.")]
  [SerializeField] private Button torpedoToggle;
  [Tooltip("'Total Shots': stop after a set number of shots.")]
  [SerializeField] private Button totalShotsToggle;
  [Tooltip("'Directional shooting'. Turns Use Torpedo off.")]
  [SerializeField] private Button directionalToggle;
  [Tooltip("Toggle image while on.")]
  [SerializeField] private Sprite toggleOnSprite;
  [Tooltip("Toggle image while off.")]
  [SerializeField] private Sprite toggleOffSprite;

  [Header("Shot Counter")]
  [Tooltip("Lowers the shot count. Hold to repeat.")]
  [SerializeField] private Button minusButton;
  [Tooltip("Raises the shot count. Hold to repeat.")]
  [SerializeField] private Button plusButton;
  [Tooltip("Shows the shot count.")]
  [SerializeField] private TMP_Text numberText;
  [Tooltip("Shots added or removed per click (and per repeat while held).")]
  [SerializeField] private int shotStep = 10;

  [Header("Running")]
  [Tooltip("Right-panel button: opens the panel, and stops auto fishing while it runs.")]
  [SerializeField] private Button autoShootButton;
  [Tooltip("Looping animation on the button while auto fishing runs.")]
  [SerializeField] private ImageAnimation runningAnimation;
  [Tooltip("Shots-left box, shown while a Total Shots run is going.")]
  [SerializeField] private GameObject shotsLeftPanel;
  [Tooltip("Shows the shots left.")]
  [SerializeField] private TMP_Text shotsLeftText;
  [Tooltip("Seconds between target re-picks in fish and torpedo mode.")]
  [SerializeField] private float retargetInterval = 0.25f;
  [Tooltip("Seconds a new target is kept before a higher-priority fish may take over, so the torpedo lock ring gets to play and the laser does not flick between fish. A dead or departed target is replaced at once.")]
  [SerializeField] private float minLockSeconds = 1.25f;

  [Header("Directional")]
  [Tooltip("Default aim point: this many server px straight out from our gun.")]
  [SerializeField] private float directionalDefaultDistance = 450f;

  [Header("Low Odds Toggle")]
  [Tooltip("The low-odds toggle adds every fish paying this much or less (from init).")]
  [SerializeField] private int lowOddsThreshold = 25;
  [Tooltip("The low-odds toggle's label.")]
  [SerializeField] private TMP_Text lowOddsText;
  [Tooltip("Label format; {0} is the threshold.")]
  [SerializeField] private string lowOddsFormat = "{0} odds below the fish";

  // Panel settings; kept between opens.
  private bool lowOddsOn;
  private bool electricCannonOn;
  private bool torpedoOn;
  private bool totalShotsOn;
  private bool directionalOn;
  private int shotCount = DefaultShotCount;

  // Run state.
  internal bool IsRunning { get; private set; }
  private bool runTorpedo;
  private bool runDirectional;
  private bool runTotalShots;
  private bool runElectricCannon;
  private bool savedTargetLock;
  private bool savedTorpedo;
  // Fish type -> highest payout from init (gameData.fishes); picks the 25-odds fish.
  private readonly Dictionary<string, float> payouts = new();
  // Fish type -> targeting priority for this run (higher is shot first).
  private readonly Dictionary<string, float> poolPriority = new();
  private const float LowOddsPriorityBase = -100000f;
  private float nextRetargetTime;
  private string lockedFishId; // fish are pooled: track the lock by id
  private float lockedSince;
  private Sprite idleButtonSprite;

  // Directional aim point, server px. Reset when the seats change.
  private Vector2 directionalPoint;
  private bool hasDirectionalPoint;

  internal bool IsDirectional => IsRunning && runDirectional;
  internal bool ShouldAutoBoost => IsRunning && runElectricCannon;

  void Awake()
  {
    Instance = this;
    if (autoShootButton && autoShootButton.image) idleButtonSprite = autoShootButton.image.sprite;
    if (panelRoot) panelRoot.SetActive(false);
    SetRunningVisuals(false);

    if (minusButton) BindHold(minusButton, steps => ChangeShotCount(-shotStep * steps));
    if (plusButton) BindHold(plusButton, steps => ChangeShotCount(shotStep * steps));

    if (fishViews != null)
    {
      foreach (var view in fishViews)
      {
        if (view == null) continue;
        view.Bind(OnFishViewClicked);
        view.SetSelected(true);
      }
    }
  }

  void OnValidate() => RefreshLowOddsLabel();

  private void RefreshLowOddsLabel()
  {
    if (lowOddsText) lowOddsText.text = string.Format(lowOddsFormat, lowOddsThreshold);
  }

  // game:init: payouts for the card texts and the 25-odds pick.
  internal void ApplyFishPayouts(List<MLFGFishInfo> fishes)
  {
    payouts.Clear();
    if (fishes != null)
    {
      foreach (var fish in fishes)
      {
        if (fish != null && !string.IsNullOrEmpty(fish.type))
          payouts[fish.type] = fish.MaxMultiplier;
      }
    }

    if (fishViews == null)
      return;
    foreach (var view in fishViews)
    {
      if (view == null) continue;
      MLFGFishInfo info = fishes?.Find(f => f != null && f.type == view.Variant);
      if (info != null)
        view.SetPayout(info.MinMultiplier, info.MaxMultiplier);
      else
        GameLog.Warn(LogCategory.UI, $"Auto fishing card '{view.Variant}' has no payout in init");
    }
  }

  private bool HasCard(string variant)
  {
    if (fishViews != null)
      foreach (var view in fishViews)
        if (view != null && view.Variant == variant) return true;
    return false;
  }

  void Start()
  {
    RefreshLowOddsLabel();
    AddClick(autoShootButton, OnClickAutoShoot);
    AddClick(closeButton, ClosePanel);
    AddClick(reselectButton, () => SetAllSelected(false));
    AddClick(selectAllButton, () => SetAllSelected(true));
    AddClick(confirmButton, OnClickConfirm);
    AddClick(lowOddsToggle, () => { lowOddsOn = !lowOddsOn; RefreshPanel(); });
    AddClick(electricCannonToggle, () => { electricCannonOn = !electricCannonOn; RefreshPanel(); });
    AddClick(totalShotsToggle, () => { totalShotsOn = !totalShotsOn; RefreshPanel(); });
    AddClick(torpedoToggle, () =>
    {
      torpedoOn = !torpedoOn;
      if (torpedoOn) directionalOn = false;
      RefreshPanel();
    });
    AddClick(directionalToggle, () =>
    {
      directionalOn = !directionalOn;
      if (directionalOn) torpedoOn = false;
      RefreshPanel();
    });
  }

  private static void AddClick(Button button, UnityEngine.Events.UnityAction action)
  {
    if (button == null)
      return;
    button.onClick.RemoveAllListeners();
    button.onClick.AddListener(action);
  }

  private static void BindHold(Button button, Action<int> onStep)
  {
    // Plus / minus step through HoldRepeatButton, not onClick, so a press isn't counted twice.
    button.onClick.RemoveAllListeners();
    if (!button.TryGetComponent(out HoldRepeatButton hold))
      hold = button.gameObject.AddComponent<HoldRepeatButton>();
    hold.OnStep = onStep;
  }

  // --------------------------------------------------------
  // PANEL
  // --------------------------------------------------------

  private void OnClickAutoShoot()
  {
    if (IsRunning)
    {
      Stop();
      return;
    }
    OpenPanel();
  }

  private void OpenPanel()
  {
    if (panelRoot == null)
      return;
    RefreshPanel();
    panelRoot.SetActive(true);
  }

  private void ClosePanel()
  {
    if (panelRoot) panelRoot.SetActive(false);
  }

  private void OnFishViewClicked(AutoFishView view)
  {
    if (directionalOn) // the overlay should block this anyway
      return;
    view.SetSelected(!view.Selected);
  }

  private void SetAllSelected(bool selected)
  {
    if (fishViews == null)
      return;
    foreach (var view in fishViews)
      if (view != null) view.SetSelected(selected);
  }

  private void ChangeShotCount(int delta)
  {
    shotCount = Mathf.Clamp(shotCount + delta, 0, MaxShotCount);
    if (numberText) numberText.text = shotCount.ToString();
  }

  private void RefreshPanel()
  {
    SetToggle(lowOddsToggle, lowOddsOn);
    SetToggle(electricCannonToggle, electricCannonOn);
    SetToggle(torpedoToggle, torpedoOn);
    SetToggle(totalShotsToggle, totalShotsOn);
    SetToggle(directionalToggle, directionalOn);

    if (fishViewsBlackOverlay) fishViewsBlackOverlay.SetActive(directionalOn);

    // The counter is always shown and editable; it only limits a run confirmed with Total Shots on.
    if (numberText) numberText.text = shotCount.ToString();
  }

  private void SetToggle(Button toggle, bool on)
  {
    if (toggle == null || toggle.image == null)
      return;
    Sprite sprite = on ? toggleOnSprite : toggleOffSprite;
    if (sprite != null)
      toggle.image.sprite = sprite;
  }

  private void OnClickConfirm()
  {
    // A zero-shot run or an empty fish pool fires nothing, so the panel just stays open.
    if (totalShotsOn && shotCount <= 0)
      return;

    BuildPool();
    if (!directionalOn && poolPriority.Count == 0)
      return;

    ClosePanel();
    StartRun();
  }

  private void BuildPool()
  {
    poolPriority.Clear();
    // Priority: card i ranks i + 1, so the last card in fishViews is shot first.
    if (fishViews != null)
    {
      for (int i = 0; i < fishViews.Length; i++)
      {
        var view = fishViews[i];
        if (view != null && view.Selected && !string.IsNullOrEmpty(view.Variant))
          poolPriority[view.Variant] = i + 1;
      }
    }

    if (lowOddsOn)
    {
      foreach (var entry in payouts)
      {
        // Only fish without a card: a deselected card stays out even under the threshold.
        if (entry.Value <= lowOddsThreshold && !HasCard(entry.Key))
          poolPriority[entry.Key] = LowOddsPriorityBase + entry.Value; // below every card, by payout
      }
    }
  }

  // --------------------------------------------------------
  // RUN
  // --------------------------------------------------------

  private void StartRun()
  {
    var gunMode = GunModeManager.Instance;
    var guns = GunManager.Instance;
    if (gunMode == null || guns == null || guns.currentGun == null)
      return;

    runTorpedo = torpedoOn;
    runDirectional = directionalOn;
    runTotalShots = totalShotsOn;
    runElectricCannon = electricCannonOn;
    savedTargetLock = gunMode.IsTargetLockOn;
    savedTorpedo = gunMode.IsTorpedoOn;

    // Running first, so SetGunMode leaves the Target glow off during the run.
    IsRunning = true;
    StopAllFiring();
    ApplyRunGun();
    SetRunningVisuals(true);

    if (runDirectional)
    {
      if (!hasDirectionalPoint)
        ResetDirectionalPoint();
      UpdateDirectionalMarker();
      guns.SetBulletFiring(true);
    }

    GameLog.Info(LogCategory.UI, $"Auto fishing on: {(runDirectional ? "directional" : runTorpedo ? "torpedo" : "laser")}, " +
      $"{(runTotalShots ? shotCount + " shots" : "no shot limit")}, {poolPriority.Count} fish types, electric cannon {(runElectricCannon ? "on" : "off")}");

    // Fires the energy boost now if it's already full.
    if (runElectricCannon)
      EnergyBoostManager.Instance?.OnEnergyChanged();
  }

  // The run's gun: normal gun for directional, else torpedo or laser. Starts targeting afresh.
  private void ApplyRunGun()
  {
    var gunMode = GunModeManager.Instance;
    if (gunMode == null)
      return;
    if (runDirectional)
      gunMode.SetGunMode(false, false);
    else if (runTorpedo)
      gunMode.SetGunMode(false, true);
    else
      gunMode.SetGunMode(true, false); // laser
    nextRetargetTime = 0f;
    lockedFishId = null;
  }

  // Stop button, shots used up, low balance, popups or re-init: brings back the gun the player
  // had before the run.
  internal void Stop() => Stop(true);

  // Held while the jackpot wheel plays (JackpotWheelManager) or a fish tide rushes the fish off
  // (FishTideManager): the run stays on but nothing fires. Paused while any reason holds it.
  internal bool IsPaused => pauseReasons != 0;
  private AutoFishPause pauseReasons;

  internal void SetPaused(AutoFishPause reason, bool paused)
  {
    bool wasPaused = IsPaused;
    pauseReasons = paused ? pauseReasons | reason : pauseReasons & ~reason;
    if (IsPaused == wasPaused)
      return;
    if (paused)
    {
      StopAllFiring();
      lockedFishId = null;
    }
    else
    {
      nextRetargetTime = 0f; // pick a target right away
    }
    GameLog.Info(LogCategory.UI, $"Auto fishing {(paused ? "paused" : "resumed")} (running {IsRunning})");
  }

  // restoreGun false: the caller sets the next gun mode itself, so the gun switches only once.
  private void Stop(bool restoreGun)
  {
    if (!IsRunning)
      return;

    IsRunning = false;
    StopAllFiring();
    SetRunningVisuals(false);
    if (restoreGun)
      GunModeManager.Instance?.SetGunMode(savedTargetLock, savedTorpedo);
    GameLog.Info(LogCategory.UI, $"Auto fishing off ({(runTotalShots ? shotCount + " shots left" : "no shot limit")})");
  }

  // Right-panel Target / Torpedo while a run is going (GunModeManager.OnClickGunButton).
  //   Laser run:       Torpedo -> torpedo run.  Target -> stop, back to the pre-run gun.
  //   Torpedo run:     Torpedo -> laser run.    Target -> stop, manual laser (target) mode.
  //   Directional run: either -> stop, manual mode of the clicked button.
  internal void OnGunButton(bool torpedoButton)
  {
    if (!IsRunning)
      return;

    var gunMode = GunModeManager.Instance;
    if (runDirectional)
    {
      Stop(false);
      gunMode?.SetGunMode(!torpedoButton, torpedoButton);
      return;
    }

    if (torpedoButton)
    {
      runTorpedo = !runTorpedo;
      torpedoOn = runTorpedo; // the panel shows what's running next time it opens
      StopAllFiring();
      ApplyRunGun();
      GameLog.Info(LogCategory.UI, $"Auto fishing switched to {(runTorpedo ? "torpedo" : "laser")}");
      return;
    }

    if (runTorpedo)
    {
      Stop(false);
      gunMode?.SetGunMode(true, false);
    }
    else
    {
      Stop();
    }
  }

  // game:init / hall switch: new seat, so the aim point goes back to the default.
  internal void OnSeatsReset()
  {
    Stop();
    hasDirectionalPoint = false;
  }

  private void StopAllFiring()
  {
    var guns = GunManager.Instance;
    if (guns == null)
      return;
    guns.SetBulletFiring(false);
    if (guns.currentGun is TorpedoGun torpedo)
      torpedo.DisableTargetLock();
    else if (guns.currentGun is LazerGun laser)
      laser.DisableTargetLock();
  }

  private void SetRunningVisuals(bool running)
  {
    if (runningAnimation)
    {
      // On the button itself: only the component toggles, and the button's own art comes back on stop.
      // On a child: the child is shown only while running.
      bool onButton = autoShootButton && runningAnimation.gameObject == autoShootButton.gameObject;
      if (running)
      {
        if (!onButton) runningAnimation.gameObject.SetActive(true);
        runningAnimation.enabled = true;
        runningAnimation.doLoopAnimation = true;
        runningAnimation.StartAnimation();
      }
      else
      {
        runningAnimation.StopAnimation();
        runningAnimation.enabled = false;
        if (onButton && autoShootButton.image && idleButtonSprite) autoShootButton.image.sprite = idleButtonSprite;
        if (!onButton) runningAnimation.gameObject.SetActive(false);
      }
    }

    bool showShotsLeft = running && runTotalShots;
    if (shotsLeftPanel) shotsLeftPanel.SetActive(showShotsLeft);
    if (showShotsLeft) RefreshShotsLeft();

    // The aim point reuses the tap crosshair (InputManagerView).
    if (!running) InputManagerView.Instance?.HideCrosshair();
  }

  private void RefreshShotsLeft()
  {
    if (shotsLeftText) shotsLeftText.text = shotCount.ToString();
  }

  // Every local shot actually sent (normal FIRE, torpedo FIRE, laser SHOOT tick).
  internal void OnLocalShot()
  {
    if (!IsRunning || !runTotalShots)
      return;

    shotCount = Mathf.Max(0, shotCount - 1);
    RefreshShotsLeft();
    if (shotCount > 0)
      return;

    // Used up: the next open starts from the default again.
    shotCount = DefaultShotCount;
    Stop();
  }

  void Update()
  {
    if (!IsRunning || IsPaused)
      return;

    var guns = GunManager.Instance;
    if (guns == null || guns.currentGun == null)
    {
      Stop();
      return;
    }

    if (runDirectional)
    {
      if (guns.currentGun is not SimpleGun gun || !Playfield.IsReady)
        return;
      gun.UpdateAim(Playfield.ServerToWorld(directionalPoint));
      UpdateDirectionalMarker();
      guns.SetBulletFiring(true);
      return;
    }

    if (Time.unscaledTime < nextRetargetTime)
      return;
    nextRetargetTime = Time.unscaledTime + retargetInterval;
    Retarget(guns.currentGun);
  }

  // --------------------------------------------------------
  // TARGETING
  // --------------------------------------------------------

  // The highest-priority fish in the pool (later fishViews card first, then the low-odds fish by payout);
  // ties go to the one closest to our gun. The current target is kept unless it's gone or a
  // strictly higher-priority fish shows up (after minLockSeconds).
  private void Retarget(BaseGun gun)
  {
    BaseFish current = gun switch
    {
      LazerGun laser => laser.LockedFish,
      TorpedoGun torpedo => torpedo.GetLockedFish(),
      _ => null
    };

    // A new lock (ours, or the gun moving on to the next fish of the same type) restarts the hold.
    string currentId = current != null ? current.Id : null;
    if (currentId != lockedFishId)
    {
      lockedFishId = currentId;
      lockedSince = Time.unscaledTime;
    }

    bool currentUsable = current != null && IsCandidate(gun, current);
    if (currentUsable && Time.unscaledTime - lockedSince < minLockSeconds)
      return; // let the lock ring play before trading up

    BaseFish best = PickBest(gun);
    if (best == null)
      return;

    if (currentUsable && poolPriority[current.data.variant] >= poolPriority[best.data.variant])
      return;

    // Lock mode on both guns (the torpedo shows its ring). After a kill the gun moves on to the next
    // fish of the same type by itself until the next re-pick.
    if (gun is LazerGun lazerGun)
      lazerGun.HandleRelease(best);
    else if (gun is TorpedoGun torpedoGun)
      torpedoGun.HandleRelease(best);

    lockedFishId = best.Id;
    lockedSince = Time.unscaledTime;
  }

  private BaseFish PickBest(BaseGun gun)
  {
    var fishes = FishManager.Instance?.GetActiveFishes();
    if (fishes == null || SocketIOManager.Instance == null)
      return null;

    Vector2 origin = SocketIOManager.Instance.SeatOrigin;
    double now = ServerClock.NowMs;
    BaseFish best = null;
    float bestOdds = float.MinValue;
    float bestSqr = float.MaxValue;

    foreach (var fish in fishes)
    {
      if (!IsCandidate(gun, fish))
        continue;

      float odds = poolPriority[fish.data.variant];
      float sqr = (fish.AimServerPointAt(now) - origin).sqrMagnitude;
      if (odds > bestOdds || (odds == bestOdds && sqr < bestSqr))
      {
        best = fish;
        bestOdds = odds;
        bestSqr = sqr;
      }
    }
    return best;
  }

  private bool IsCandidate(BaseGun gun, BaseFish fish)
  {
    if (fish == null || fish.data == null || string.IsNullOrEmpty(fish.data.variant))
      return false;
    if (!poolPriority.ContainsKey(fish.data.variant) || !fish.IsVisibleInViewport)
      return false;

    return gun switch
    {
      LazerGun laser => laser.IsFishValidForBeam(fish),
      TorpedoGun torpedo => GunModeManager.Instance.IsValidTorpedoTarget(fish) && torpedo.IsFishValidForShot(fish),
      _ => false
    };
  }

  // --------------------------------------------------------
  // DIRECTIONAL
  // --------------------------------------------------------

  // A press or drag on the playfield while a directional run is going.
  internal void SetDirectionalPoint(Vector2 screenPos)
  {
    if (!IsDirectional || GunManager.Instance == null)
      return;
    if (!GunManager.Instance.TryScreenToServer(screenPos, out Vector2 server))
      return;

    directionalPoint = server;
    hasDirectionalPoint = true;
    UpdateDirectionalMarker();
  }

  // Straight out from our seat, toward the middle of the playfield (up for bottom seats, down for top).
  private void ResetDirectionalPoint()
  {
    Vector2 origin = SocketIOManager.Instance != null ? SocketIOManager.Instance.SeatOrigin : new Vector2(Playfield.Width * 0.5f, Playfield.Height);
    float dirY = origin.y > Playfield.Height * 0.5f ? -1f : 1f;
    directionalPoint = origin + new Vector2(0f, dirY * directionalDefaultDistance);
    directionalPoint.y = Mathf.Clamp(directionalPoint.y, 0f, Playfield.Height);
    hasDirectionalPoint = true;
  }

  private void UpdateDirectionalMarker()
  {
    if (IsDirectional)
      InputManagerView.Instance?.ShowCrosshairAtServer(directionalPoint);
  }
}

// Why auto fishing is paused (AutoFishManager.SetPaused).
[System.Flags]
internal enum AutoFishPause
{
  JackpotWheel = 1,
  FishTide = 2,
}
