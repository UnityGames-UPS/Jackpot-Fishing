using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;
using TMPro;
using System.Linq;
using Spine.Unity;

public partial class UIManager : MonoBehaviour
{
  public enum GunType
  {
    Simple,
    Laser,
    Torpedo
  }

  internal static UIManager Instance;

  [Header("Gun Panel")]
  [Tooltip("Shows your balance. Filled from your seat.")]
  [SerializeField] private TMP_Text BalanceText;
  [Tooltip("Shows your bet. Filled from your seat.")]
  [SerializeField] private TMP_Text TotalBetText;
  [Tooltip("Raise bet. Filled from your seat.")]
  [SerializeField] private Button PlusBetButton;
  [Tooltip("Lower bet. Filled from your seat.")]
  [SerializeField] private Button MinusBetButton;
  internal float currentBet;
  internal float currentBalance;

  [Header("Refund / Win Text")]
  [Tooltip("Pool for the floating win text (+amount). Its own prefab, not the refund one.")]
  [SerializeField] private WinTextPool winTextPool;
  [Tooltip("Where refund and win text show up.")]
  [SerializeField] private Transform refundTextAnchor;
  [Tooltip("Moves the refund text left or right.")]
  [SerializeField] private float refundTextOffsetX;
  [Tooltip("Moves the refund text up or down.")]
  [SerializeField] private float refundTextOffsetY;

  [Header("Win Animation")]
  [Tooltip("Pool for the big win animation.")]
  [SerializeField] private RainbowAnimationPool rainbowAnimationPool;

  [Header("LEFT PANEL")]
  [Tooltip("Opens the left menu.")]
  [SerializeField] private Button LeftPanelopenbtn;
  [Tooltip("Tap outside the left menu to close it.")]
  [SerializeField] private Button LeftPanelBGCloseButton;
  [Tooltip("The left menu that slides in.")]
  [SerializeField] private RectTransform Leftpanel;
  [Tooltip("Left menu's anchored X when open.")]
  [SerializeField] private float leftPanelOpenX = 0f;
  [Tooltip("Left menu's anchored X when closed (hidden off-screen).")]
  [SerializeField] private float leftPanelClosedX = -280f;
  [Tooltip("Seconds to slide the left menu open or closed.")]
  [SerializeField] private float leftPanelSlideDuration = 0.4f;
  [Tooltip("Opens the info / help screen.")]
  [SerializeField] private Button InfoBtn;
  [Tooltip("Turns sound on.")]
  [SerializeField] private Button SoundOnBtn;
  [Tooltip("Turns sound off.")]
  [SerializeField] private Button SoundOffBtn;
  [Tooltip("Opens the rooster panel.")]
  [SerializeField] private Button RoosterBtn;

  [Header("Top PANEL")]
  [Tooltip("Opens the top panel.")]
  [SerializeField] private Button TopBtn;
  [Tooltip("Seconds to slide the top panel open.")]
  [SerializeField] private float topPanelOpenDuration = 0.4f;
  [Tooltip("Seconds to slide the top panel closed.")]
  [SerializeField] private float topPanelCloseDuration = 0.3f;
  [Tooltip("Closes the top panel by itself after this many seconds. 0 = stays open.")]
  [SerializeField] private float topPanelAutoCloseSeconds = 0f;
  private float[] tierInfoClosedY; // each tier's info box Y in the scene = closed
  private Tween topPanelTween;
  private Coroutine topPanelAutoClose;

  [Header("Jackpot (art pending)")]
  [Tooltip("One entry per jackpot tier on the top bar. Tier id: speed, lucky or jili.")]
  [SerializeField] private JackpotTierView[] jackpotTiers =
  {
    new() { tierId = MLFGJackpotTierIds.Speed, fallbackMinBet = 0.2f, fallbackMultipliedBet = 0.6f, fallbackMultipliedFactor = 2f },
    new() { tierId = MLFGJackpotTierIds.Lucky, fallbackMinBet = 0.8f, fallbackMultipliedBet = 2f, fallbackMultipliedFactor = 2f },
    new()
    {
      tierId = MLFGJackpotTierIds.Jili, fallbackMinBet = 5f, fallbackMultipliedBet = 10f, fallbackMultipliedFactor = 2f,
      fallbackReMultipliedBet = 80f, fallbackReMultipliedFactor = 4f
    },
  };
  [Tooltip("Seconds a pool amount takes to roll to a new value.")]
  [SerializeField] private float jackpotPoolRollDuration = 0.6f;
  [Tooltip("Color of the bet number in the info box rows (\"Bet 0.6 Double\").")]
  [SerializeField] private Color jackpotBetValueColor = new(1f, 0.882f, 0.302f); // #FFE14D
  [Tooltip("Size of the bet number in the info box rows, in % of the row's font size. 100 = same size.")]
  [SerializeField] private float jackpotBetValueSizePercent = 120f;
  private MLFGJackpotConfig jackpotConfig; // from init; null until the server sends it
  private double[] jackpotPoolShown;
  private Tween[] jackpotPoolTweens;

  [Serializable]
  private class JackpotTierView
  {
    [Tooltip("speed, lucky or jili.")]
    public string tierId;
    [Tooltip("Shows this tier's pool amount.")]
    public TMP_Text poolText;
    [Tooltip("Black overlay, on while the current bet is too low for this tier.")]
    public GameObject lockedOverlay;
    [Tooltip("Bet that unlocks this tier when init doesn't send jackpotTiers.")]
    public float fallbackMinBet;
    [Tooltip("This tier's info box in the top panel. Its position in the scene is the closed position.")]
    public RectTransform infoBox;
    [Tooltip("anchoredPosition.y of the info box when the top panel is open.")]
    public float infoOpenY;
    [Tooltip("Fades the info box in while opening and out while closing. Optional: found on the info box if empty.")]
    public CanvasGroup infoCanvasGroup;

    [Header("Info box rows")]
    [Tooltip("Row \"Bet X Unlock\" (X = minBet).")]
    public TMP_Text unlockText;
    [Tooltip("Row \"Bet X Double\" (X = multipliedBet). Hidden if the tier has none.")]
    public TMP_Text multipliedText;
    [Tooltip("Row \"Bet X Quadruple\" (X = reMultipliedBet). Hidden if the tier has none (JILI only today).")]
    public TMP_Text reMultipliedText;
    [Tooltip("multipliedBet when init doesn't send jackpotTiers. 0 = no row.")]
    public float fallbackMultipliedBet;
    [Tooltip("multipliedFactor when init doesn't send jackpotTiers (2 = Double).")]
    public float fallbackMultipliedFactor;
    [Tooltip("reMultipliedBet when init doesn't send jackpotTiers. 0 = no row.")]
    public float fallbackReMultipliedBet;
    [Tooltip("reMultipliedFactor when init doesn't send jackpotTiers (4 = Quadruple).")]
    public float fallbackReMultipliedFactor;
  }

  [Header("Jackpot Wheel (art pending)")]
  [Tooltip("Full-screen invisible button: a tap stops the wheel. Off by default.")]
  [SerializeField] private Button jackpotWheelTapCatcher;
  [Tooltip("Wheel root: the 'tap to stop' text now, the wheel art later. Off by default.")]
  [SerializeField] private GameObject jackpotWheelRoot;
  [Tooltip("Longest wait for the fish's death animation before the wheel shows anyway (seconds).")]
  [SerializeField] private float jackpotWheelMaxDeathWait = 4f;
  [Tooltip("The wheel spins by itself this many seconds before the server's timeout.")]
  [SerializeField] private float jackpotWheelTimeoutMargin = 0.5f;
  private const float DefaultWheelTimeoutSeconds = 10f;
  private JackpotWheelTriggeredPayload activeWheel;
  private float wheelDeadline; // unscaled time when the wheel spins by itself
  private bool wheelShown;
  private bool wheelSpinSent;
  private Coroutine wheelRoutine;

  [Header("Right PANEL")]
  [Tooltip("Turns target lock on or off.")]
  [SerializeField] private Button TargetLockBttn;
  [Tooltip("Glow shown while target lock is on.")]
  [SerializeField] private GameObject TargetLockFGAnim;
  [Tooltip("Turns the torpedo gun on or off.")]
  [SerializeField] private Button TorpedoBttn;
  [Tooltip("Glow shown while the torpedo gun is on.")]
  [SerializeField] private GameObject TorpedoFGAnim;
  [Tooltip("Label shown while the torpedo gun is off.")]
  [SerializeField] private GameObject TorpedoText;
  [Tooltip("Torpedo cost box, shown while the torpedo gun is on.")]
  [SerializeField] private GameObject TorpedoBulletValueGO;
  [Tooltip("Shows the torpedo cost.")]
  [SerializeField] private TMP_Text TorpedoBulletValueText;
  [Tooltip("Auto aim button. Not used right now.")]
  [SerializeField] private Button AutoAimBtn;
  [Tooltip("Auto select button. Not used right now.")]
  [SerializeField] private Button AutoSelectBtn;

  [Header("Fish Tide (formation_alert: panel + banner fade in, then the wave wipes them off)")]
  [Tooltip("Black full-screen panel (BgPanel) that dims the screen during the tide. Raycast Target off.")]
  [SerializeField] private Image fishTidePanel;
  [Tooltip("Panel alpha while the tide is on.")]
  [SerializeField, Range(0f, 1f)] private float fishTidePanelAlpha = 0.2f;
  [Tooltip("CanvasGroup on TextBgImg: the 'school of fish coming' banner.")]
  [SerializeField] private CanvasGroup fishTideBanner;
  [Tooltip("Seconds the panel and banner take to fade in.")]
  [SerializeField, Min(0f)] private float fishTideFadeIn = 0.3f;
  [Tooltip("Seconds from the alert until the panel and banner are gone (config formationPhaseConfig.textAnimationDurationMs). The wave starts so its wipe ends here; the wave's tail plays on after. The alert's startInMs, when sent, wins.")]
  [SerializeField, Min(0.5f)] private float fishTideDuration = 3f;
  [Tooltip("Full-screen wave Spine (water_wave_screen), above the banner. Leave it inactive in the scene.")]
  [SerializeField] private SkeletonGraphic fishTideWaveSpine;
  [Tooltip("Animation played on fishTideWaveSpine.")]
  [SerializeField] private string fishTideWaveAnimation = "animation";
  [Tooltip("Seconds into the wave when it covers the banner; the banner and panel start fading out then. The wave crosses the screen's middle at about 0.55 s.")]
  [SerializeField, Min(0f)] private float fishTideFadeOutAt = 0.55f;
  [Tooltip("Seconds the banner takes to fade out under the wave.")]
  [SerializeField, Min(0f)] private float fishTideBannerFadeOut = 0.2f;
  [Tooltip("Seconds the panel takes to fade out.")]
  [SerializeField, Min(0f)] private float fishTidePanelFadeOut = 0.5f;
  private Coroutine fishTideWaveRoutine;
  private Sequence fishTideFade;

  [Header("Freeze (art pending, all optional)")]
  [Tooltip("Freezes all fish. Costs coins.")]
  [SerializeField] private Button freezeButton;
  [Tooltip("Shows the freeze cost.")]
  [SerializeField] private TMP_Text freezeCostText;
  [Tooltip("Black Filled (Radial 360) image over the button: the freeze timer. Off by default; fillAmount 1 -> 0 over the freeze.")]
  [SerializeField] private Image freezeOverlay;
  [Tooltip("Full-screen freeze Spine (frozen_bg) above the fish: 'in', then 'loop' while the room is frozen, 'out' so it finishes as the freeze ends. Raycast Target off.")]
  [SerializeField] private SkeletonGraphic freezeScreenSpine;
  private const string FreezeSpineIn = "in";
  private const string FreezeSpineLoop = "loop";
  private const string FreezeSpineOut = "out";
  private enum FreezeSpineState { Hidden, Showing, Out }
  private FreezeSpineState freezeSpineState;
  private Coroutine freezeSpineRoutine;
  private Coroutine freezeCountdown;
  private double ownFreezeEndMs; // our personal freeze cooldown (userCooldownExpiresAt)
  // Our cooldown per roomId, so leaving and rejoining a room (hall switch) keeps it. Session only.
  private readonly Dictionary<string, double> freezeCooldownByRoom = new();
  private bool freezeRequestPending;
  private bool OwnFreezeActive => ServerClock.NowMs < ownFreezeEndMs;

  [Header("Energy Boost")]
  [Tooltip("Charge bar on the cannon button: an Image with Type Filled (Vertical, origin Bottom). fillAmount = progressPercent / 100.")]
  [SerializeField] private Image energyFillImage;
  [Tooltip("Seconds the fill takes to slide to a new charge. 0 = snap.")]
  [SerializeField] private float energyFillDuration = 0.35f;
  private Tween energyFillTween;
  private float energyFillShown = -1f;  // fill on screen (0-1), -1 = nothing shown yet
  private float energyFillTarget = -1f; // fill the tween is heading to
  [Tooltip("Glow kept centered on the fill's top edge. Flashes (fade in, hold, fade out) each time the charge goes up.")]
  [SerializeField] private Image energyGlowImage;
  [Tooltip("Glow flash in seconds: x = fade in, y = hold, z = fade out.")]
  [SerializeField] private Vector3 energyGlowTiming = new(0.08f, 0.1f, 0.3f);
  [Tooltip("Glow's vertical offset from the fill's top edge, in the fill's units. Negative = lower.")]
  [SerializeField] private float energyGlowOffsetY = -10f;
  [Tooltip("Glowing copy of the fill, stretched over it. Pulses (alpha 0 -> 1 -> 0) while the cannon is ready, hidden otherwise.")]
  [SerializeField] private Image energyReadyGlowImage;
  [Tooltip("Seconds for one fade (0 -> 1 or 1 -> 0) of the ready pulse.")]
  [SerializeField] private float energyReadyPulseDuration = 0.6f;
  private Tween energyReadyPulseTween;
  private bool energyReadyPulsing;
  [Tooltip("Tap hint (hand) on the cannon: an ImageAnimation looping its 2 frames (Loop on, set the frame rate there). Shown while the cannon is ready until the player discharges it once this session.")]
  [SerializeField] private ImageAnimation energyTapHint;
  private bool energyTapHintDone; // the player has discharged once: never show the hint again
  private Tween energyGlowTween;
  private float lastEnergyPercent = -1f; // -1 = nothing shown yet (no flash on the first value)
  [Tooltip("Sends ENERGY_BOOST at the current bet. Interactable only while the server says isReady (100%).")]
  [SerializeField] private Button energyBoostButton;
  [Tooltip("Charge ball on the cannon button (electric_ball Spine). Loops Idle while charging and Ready once the cannon is at 100%.")]
  [SerializeField] private SkeletonGraphic energyBallSpine;
  [Tooltip("Looping ball animation while the cannon is charging.")]
  [SerializeField] private string energyBallIdleAnimation = "idle";
  [Tooltip("Looping ball animation while the cannon is ready (100%).")]
  [SerializeField] private string energyBallReadyAnimation = "action";
  private string energyBallAnimation; // the animation playing on the ball, null = not applied yet
  [Tooltip("Full-screen electric blast Spine (electric blast/electric_ball_SkeletonData), above the fish. Off by default.")]
  [SerializeField] private SkeletonGraphic energyBoostSpine;
  [Tooltip("Spine animation played once per discharge. Empty = the graphic's Starting Animation.")]
  [SerializeField] private string energyBoostAnimation = "animation";
  [Tooltip("Spine playback speed (1 = normal). The effect lasts animation length / speed.")]
  [SerializeField] private float energyBoostTimeScale = 1f;
  [Tooltip("Seconds the effect stays on screen if the Spine animation can't be read.")]
  [SerializeField] private float energyBoostFallbackDuration = 1f;
  private Coroutine energyBoostRoutine;
  private readonly List<(EnergyBoostKill kill, bool own, float at)> energyBoostQueue = new();
  private const float AutoBoostRetrySeconds = 3f;
  private float nextAutoBoostTime;

  [Header("Popup PANEL")]

  [Tooltip("Tap the dark background to close the open popup.")]
  [SerializeField] private Button PopupPanelBGButton;
  [Tooltip("The rooster popup.")]
  [SerializeField] private GameObject RoosterObject;
  [Tooltip("The info / help popup.")]
  [SerializeField] private GameObject InfoObject;
  [Tooltip("The quit popup.")]
  [SerializeField] private GameObject QuitPopupObject;
  [Tooltip("Popup shown when you do not have enough balance.")]
  [SerializeField] private GameObject LowBalancePopupObject;
  [Tooltip("Popup shown while reconnecting.")]
  [SerializeField] private GameObject ReconnectionPopupObject;
  [Tooltip("Popup shown when the connection is lost.")]
  [SerializeField] private GameObject DisconnectPopupObject;

  [Header("Low Balance Panel")]
  [Tooltip("Closes the low balance popup.")]
  [SerializeField] private Button LowBalanceCloseBtn;

  [Header("Disconnect Panel")]
  [Tooltip("Closes the disconnect popup.")]
  [SerializeField] private Button DisconnectPopupCloseBtn;

  [Header("Quit Panel")]
  [Tooltip("Opens the quit popup.")]
  [SerializeField] private Button QuitBtn;
  [Tooltip("Yes: leave the game.")]
  [SerializeField] private Button QuitYesBtn;
  [Tooltip("No: stay in the game.")]
  [SerializeField] private Button QuitNoBtn;

  [Header("Help Panel")]
  [Tooltip("Closes the help screen.")]
  [SerializeField] private Button CloseHelp;

  [Tooltip("Shows the features tab.")]
  [SerializeField] private Button FeatureBtn;
  [Tooltip("Highlight on the features tab when picked.")]
  [SerializeField] private GameObject FeatureHighlight;
  [Tooltip("The features tab content.")]
  [SerializeField] private GameObject FeaturePanel;

  [Tooltip("Shows the paytable tab.")]
  [SerializeField] private Button PaytableBtn;
  [Tooltip("Highlight on the paytable tab when picked.")]
  [SerializeField] private GameObject PaytableHighlight;
  [Tooltip("The paytable tab content.")]
  [SerializeField] private GameObject PaytablePanel;

  [Tooltip("Shows the controls tab.")]
  [SerializeField] private Button UIBtn;
  [Tooltip("Highlight on the controls tab when picked.")]
  [SerializeField] private GameObject UIHighlight;
  [Tooltip("The controls tab content.")]
  [SerializeField] private GameObject UIPanel;

  [Header("Info Panel")]
  [Tooltip("Previous info page.")]
  [SerializeField] private Button HNavPrev;
  [Tooltip("Next info page.")]
  [SerializeField] private Button HNavNext;
  [Tooltip("Shows the info page number.")]
  [SerializeField] private TMP_Text pageCount;
  [Tooltip("The info pages, in order.")]
  [SerializeField] private List<GameObject> InfoPages;

  [Header("Close Panel Btn")]
  [Tooltip("Closes the rooster popup.")]
  [SerializeField] private Button CloseRooster;

  [Header("Lifecycle")]
  [Tooltip("Talks to the web page / app that hosts the game.")]
  [SerializeField] private JSFunctCalls jsFunctCalls;
  [Tooltip("Mutes and unmutes the game sound.")]
  [SerializeField] private AudioController audioController;

  private int infoPageIndex = 0;
  private float slideDistance = 1080f;
  private Dictionary<Button, (GameObject highlight, GameObject panel)> helpMap;
  private bool isLeftPanelOpen = false;
  private bool isTopPanelOpen = false;
  private bool isTargetLock = false;
  private bool isTorpedoGun = false;
  private Tween balanceTween;
  private double serverBalance;
  internal GunType activeGun = GunType.Simple;
  internal int BetCounter = 0;
  internal bool IsTargetLockEnabled => isTargetLock;
  internal bool IsTorpedoOn => isTorpedoGun;
  private bool UserExited = false;
  private bool isSound = true;

  void Awake()
  {
    Instance = this;
    if (energyReadyGlowImage)
      SetImageAlpha(energyReadyGlowImage, 0f);
    if (energyTapHint)
      energyTapHint.gameObject.SetActive(false);
    // The scene holds the info boxes closed.
    if (jackpotTiers != null)
    {
      tierInfoClosedY = new float[jackpotTiers.Length];
      for (int i = 0; i < jackpotTiers.Length; i++)
      {
        var tier = jackpotTiers[i];
        tierInfoClosedY[i] = tier?.infoBox ? tier.infoBox.anchoredPosition.y : 0f;
        if (tier?.infoBox == null)
          continue;
        if (tier.infoCanvasGroup == null)
          tier.infoCanvasGroup = tier.infoBox.GetComponent<CanvasGroup>();
        if (tier.infoCanvasGroup != null)
        {
          tier.infoCanvasGroup.alpha = 0f;
          tier.infoCanvasGroup.blocksRaycasts = false;
        }
      }
    }
    RefreshJackpotInfoTexts(); // Inspector fallbacks until init sends the tiers
    if (jsFunctCalls != null)
      jsFunctCalls.RegisterVisibilityListener(gameObject.name);
  }

  // Called from JS via SendMessage('UIManager', 'OnFocusChanged', '1'|'0'). Must stay public.
  public void OnFocusChanged(string value)
  {
    bool focused = value == "1";
    GameLog.Info(LogCategory.Lifecycle, "Focus changed: " + (focused ? "focused" : "blurred"));
    audioController?.SetMuteAll(focused ? !isSound : true);
    // A press held while the page loses focus may never get its release.
    if (!focused)
      InputManagerView.Instance?.CancelPointer();
    SocketIOManager.Instance?.HandleFocusChange(focused);
  }

  void Start()
  {
    if (freezeButton)
    {
      freezeButton.onClick.RemoveAllListeners();
      freezeButton.onClick.AddListener(OnClickFreeze);
    }
    if (freezeOverlay) freezeOverlay.gameObject.SetActive(false);
    HideFreezeSpine();
    // The tide overlay must never swallow taps.
    if (fishTideWaveSpine) fishTideWaveSpine.raycastTarget = false;
    if (fishTideBanner)
    {
      fishTideBanner.interactable = false;
      fishTideBanner.blocksRaycasts = false;
    }
    HideFishTide();

    if (energyBoostButton)
    {
      energyBoostButton.onClick.RemoveAllListeners();
      energyBoostButton.onClick.AddListener(OnClickEnergyBoost);
    }
    if (energyBoostSpine)
    {
      energyBoostSpine.raycastTarget = false;
      energyBoostSpine.gameObject.SetActive(false);
    }
    if (energyGlowImage)
    {
      energyGlowImage.raycastTarget = false;
      SetEnergyGlowAlpha(0f);
    }
    OnEnergyChanged();

    if (LowBalanceCloseBtn)
    {
      LowBalanceCloseBtn.onClick.RemoveAllListeners();
      LowBalanceCloseBtn.onClick.AddListener(OnClickClosePopup);
    }

    if (DisconnectPopupCloseBtn)
    {
      DisconnectPopupCloseBtn.onClick.RemoveAllListeners();
      DisconnectPopupCloseBtn.onClick.AddListener(OnClickQuitYes);
    }
    // --- Quit Panel ---
    if (QuitBtn)
    {
      QuitBtn.onClick.RemoveAllListeners();
      QuitBtn.onClick.AddListener(OnClickQuitPopup);
    }
    if (QuitYesBtn)
    {
      QuitYesBtn.onClick.RemoveAllListeners();
      QuitYesBtn.onClick.AddListener(OnClickQuitYes);
    }

    if (QuitNoBtn)
    {
      QuitNoBtn.onClick.RemoveAllListeners();
      QuitNoBtn.onClick.AddListener(OnClickQuitNo);
    }

    if (InfoBtn) InfoBtn.onClick.RemoveAllListeners();
    if (InfoBtn) InfoBtn.onClick.AddListener(OnClickInfo);

    if (LeftPanelopenbtn) LeftPanelopenbtn.onClick.RemoveAllListeners();
    if (LeftPanelopenbtn) LeftPanelopenbtn.onClick.AddListener(OnClickOpenLeftpanel);

    if (TopBtn)
    {
      TopBtn.onClick.RemoveAllListeners();
      TopBtn.onClick.AddListener(OnClickOpenTopPanel);
    }

    if (jackpotWheelTapCatcher)
    {
      jackpotWheelTapCatcher.onClick.RemoveAllListeners();
      jackpotWheelTapCatcher.onClick.AddListener(SpinJackpotWheel);
      jackpotWheelTapCatcher.gameObject.SetActive(false);
    }
    if (jackpotWheelRoot) jackpotWheelRoot.SetActive(false);

    if (PopupPanelBGButton)
    {
      PopupPanelBGButton.onClick.RemoveAllListeners();
      PopupPanelBGButton.onClick.AddListener(OnClickClosePopup);
    }

    if (LeftPanelBGCloseButton)
    {
      LeftPanelBGCloseButton.onClick.RemoveAllListeners();
      LeftPanelBGCloseButton.onClick.AddListener(OnClickOpenLeftpanel);
    }

    if (CloseHelp)
    {
      CloseHelp.onClick.RemoveAllListeners();
      CloseHelp.onClick.AddListener(OnClickClosePopup);
    }
    if (CloseRooster)
    {
      CloseRooster.onClick.RemoveAllListeners();
      CloseRooster.onClick.AddListener(OnClickClosePopup);
    }
    // --- Left Panel Inner Buttons ---
    if (InfoBtn)
    {
      InfoBtn.onClick.RemoveAllListeners();
      InfoBtn.onClick.AddListener(OnClickInfo);
    }

    if (RoosterBtn)
    {
      RoosterBtn.onClick.RemoveAllListeners();
      RoosterBtn.onClick.AddListener(OnClickRooster);
    }

    if (SoundOnBtn)
    {
      SoundOnBtn.onClick.RemoveAllListeners();
      SoundOnBtn.onClick.AddListener(OnClickSoundOn);
    }

    if (SoundOffBtn)
    {
      SoundOffBtn.onClick.RemoveAllListeners();
      SoundOffBtn.onClick.AddListener(OnClickSoundOff);
    }

    // --- Help panel ---
    helpMap = new Dictionary<Button, (GameObject, GameObject)>()
        {
            { FeatureBtn, (FeatureHighlight, FeaturePanel) },
            { PaytableBtn, (PaytableHighlight, PaytablePanel) },
            { UIBtn, (UIHighlight, UIPanel) },
        };

    foreach (var kvp in helpMap)
    {
      Button btn = kvp.Key;
      btn.onClick.RemoveAllListeners();
      btn.onClick.AddListener(() => OnHelpTabClicked(btn));
    }

    OnHelpTabClicked(FeatureBtn);

    // --- info panel ---
    // Info navigation
    if (HNavNext) HNavNext.onClick.AddListener(NextInfoPage);
    if (HNavPrev) HNavPrev.onClick.AddListener(PrevInfoPage);
    ShowInfoPage();

    // Paytable navigation
    if (INavNext) INavNext.onClick.AddListener(NextPaytablePage);
    if (INavPrev) INavPrev.onClick.AddListener(PrevPaytablePage);
    ShowPaytablePage();

    // --- Initial states ---
    if (Leftpanel)
      Leftpanel.anchoredPosition = new Vector2(leftPanelClosedX, Leftpanel.anchoredPosition.y);


    if (TargetLockBttn)
    {
      TargetLockBttn.onClick.AddListener(() => OnClickGunSwitch(0));
    }

    if (TorpedoBttn)
    {
      TorpedoBttn.onClick.AddListener(() => OnClickGunSwitch(1));
    }

    if (PlusBetButton)
    {
      PlusBetButton.onClick.RemoveAllListeners();
      PlusBetButton.onClick.AddListener(() => ChangeBet(true));
    }

    if (MinusBetButton)
    {
      MinusBetButton.onClick.RemoveAllListeners();
      MinusBetButton.onClick.AddListener(() => ChangeBet(false));
    }
  }

  // The local player's seat rig owns the gun panel; rebind to it on every init.
  internal void BindGunPanel(SeatRig rig)
  {
    if (rig == null)
      return;

    if (rig.plusBetButton) PlusBetButton = rig.plusBetButton;
    if (rig.minusBetButton) MinusBetButton = rig.minusBetButton;
    if (rig.betText) TotalBetText = rig.betText;
    if (rig.balanceText) BalanceText = rig.balanceText;

    // The local rig's bet buttons also dismiss the seat marker (like seatMarkerDismissButtons).
    // Bound here because the rig is only known at runtime and can change on every init.
    if (PlusBetButton)
    {
      PlusBetButton.onClick.RemoveAllListeners();
      PlusBetButton.onClick.AddListener(() => ChangeBet(true));
      PlusBetButton.onClick.AddListener(HideSeatMarker);
    }

    if (MinusBetButton)
    {
      MinusBetButton.onClick.RemoveAllListeners();
      MinusBetButton.onClick.AddListener(() => ChangeBet(false));
      MinusBetButton.onClick.AddListener(HideSeatMarker);
    }

    SetBetText();
    RefreshBetButtons();
    SnapBalanceDisplay();
  }

  internal void HandeGameInit()
  {
    // Each hall has its own bet list, so an index from the last init may not exist.
    OnBetChanged(0);
    HideFishTide(); // new room: drop a tide from the old one
    if (freezeCostText && SocketIOManager.Instance != null)
      freezeCostText.text = SocketIOManager.Instance.FreezeCost.ToString("0.##");
  }

  // Bets don't loop: + stops at the last bet and - at the first.
  void ChangeBet(bool IncDec)
  {
    int count = SocketIOManager.Instance?.bets?.Count ?? 0;
    int next = Mathf.Clamp(BetCounter + (IncDec ? 1 : -1), 0, Mathf.Max(0, count - 1));
    if (next == BetCounter)
      return;
    OnBetChanged(next);
  }

  // + is off on the last bet, - on the first.
  private void RefreshBetButtons()
  {
    int count = SocketIOManager.Instance?.bets?.Count ?? 0;
    if (PlusBetButton) PlusBetButton.interactable = BetCounter < count - 1;
    if (MinusBetButton) MinusBetButton.interactable = BetCounter > 0;
  }

  // Every change of the local bet goes through here, including the reset on each init.
  private void OnBetChanged(int betIndex)
  {
    BetCounter = betIndex;
    SetBetText();
    SetTorpedoBulletValue();
    RefreshBetButtons();
    RefreshJackpotLocks();
    GunManager.Instance?.ApplyLocalBet(betIndex);
    SocketIOManager.Instance?.RequestEnergyState(betIndex);
  }

  void SetBetText()
  {
    currentBet = SocketIOManager.Instance?.bets[BetCounter] ?? 0;
    if (TotalBetText) TotalBetText.text = currentBet.ToString("N2");
  }

  void SetTorpedoBulletValue()
  {
    float torpedoBulletValue = SocketIOManager.Instance?.bets[BetCounter] * SocketIOManager.Instance?.GunCosts[1] ?? 0;
    TorpedoBulletValueText.text = torpedoBulletValue.ToString();
  }

  internal void UpdateBalance(float bal)
  {
    if (currentBalance != bal)
    {
      float UiBalance = currentBalance;
      balanceTween?.Kill();
      balanceTween = DOTween.To(() => UiBalance, (val) => UiBalance = val, bal, 0.1f).OnUpdate(() =>
      {
        SetBalanceText(UiBalance);
      });
      currentBalance = bal;
    }
  }

  void SetBalanceText(float val)
  {
    if (BalanceText) BalanceText.text = val.ToString("N2");
  }

  // --------------------------------------------------------
  // BALANCE: always the last value the server sent, never calculated here.
  // --------------------------------------------------------

  // game:init
  internal void ResetBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"Init balance {balance:N2}");
    serverBalance = balance;
    SnapBalanceDisplay();
  }

  // FIRE ack, SHOOT ack or own shot_result.
  internal void ApplyServerBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"Server balance {balance:N2}");
    serverBalance = balance;
    UpdateBalance((float)serverBalance);
  }

  // balance:sync: an external correction, so snap (no tween) and re-check the fire gate.
  internal void SyncBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"balance:sync {balance:N2}");
    serverBalance = balance;
    SnapBalanceDisplay();
    if (serverBalance < GetGunCost())
      ShowLowBalancePopup();
  }

  // Fire gate only; the server makes the final call and sends the new balance in the FIRE ack.
  internal bool CanAffordShot()
  {
    if (serverBalance >= GetGunCost())
      return true;

    GameLog.Info(LogCategory.Balance, $"Can't afford {GetGunCost():N2} (balance {serverBalance:N2})");
    ShowLowBalancePopup();
    return false;
  }

  internal void OnFireRejected(string message)
  {
    if (!string.IsNullOrEmpty(message) && message.Contains("Insufficient balance"))
      ShowLowBalancePopup();
  }

  // --------------------------------------------------------
  // ELECTRIC CANNON (ENERGY BOOST)
  // --------------------------------------------------------

  // Init, every energy update (acks, shot_result, boost) and request settles.
  internal void OnEnergyChanged()
  {
    var socket = SocketIOManager.Instance;
    var energy = socket?.Energy;
    float percent = EnergyPercent(energy);
    UpdateEnergyFill(percent);
    UpdateEnergyGlow(percent);
    bool energyFull = energy != null && (energy.isReady || percent >= 100f);
    UpdateEnergyBall(energyFull);
    UpdateEnergyReadyPulse(energyFull);
    UpdateEnergyTapHint(energyFull);
    // Off while the charge for a new bet is on its way: 100% at a low bet drops on a raise.
    bool boostReady = socket != null && socket.EnergyBoostEnabled && energy != null &&
      energy.isReady && socket.EnergyIsForCurrentBet && !socket.EnergyClaimPending && !socket.EnergyStatePending &&
      energyBoostRoutine == null;
    if (energyBoostButton)
      energyBoostButton.interactable = boostReady;

    // Auto fishing with 'Auto Use Electric Cannon': fire it as soon as it's ready.
    // The cooldown keeps a rejected claim (e.g. turnover short) from being re-sent on every settle.
    if (boostReady && AutoFishManager.Instance != null && AutoFishManager.Instance.ShouldAutoBoost &&
        Time.unscaledTime >= nextAutoBoostTime)
    {
      nextAutoBoostTime = Time.unscaledTime + AutoBoostRetrySeconds;
      OnClickEnergyBoost();
    }
  }

  // Flashes the glow when the charge rises; a drop (boost, bet change) doesn't. Its position
  // follows the sliding fill (SetEnergyFillShown).
  private void UpdateEnergyGlow(float percent)
  {
    if (energyGlowImage == null)
      return;
    bool rose = lastEnergyPercent >= 0f && percent > lastEnergyPercent + 0.001f;
    lastEnergyPercent = percent;

    if (!rose || percent <= 0f)
    {
      if (percent <= 0f)
      {
        energyGlowTween?.Kill();
        SetEnergyGlowAlpha(0f);
      }
      return;
    }
    energyGlowTween?.Kill();
    // From the current alpha, so a rise during a flash doesn't blink.
    energyGlowTween = DOTween.Sequence()
      .Append(energyGlowImage.DOFade(1f, Mathf.Max(0f, energyGlowTiming.x)).SetEase(Ease.OutQuad))
      .AppendInterval(Mathf.Max(0f, energyGlowTiming.y))
      .Append(energyGlowImage.DOFade(0f, Mathf.Max(0f, energyGlowTiming.z)).SetEase(Ease.InQuad))
      .SetLink(energyGlowImage.gameObject);
  }

  // Slides the fill to the new charge. Each update retargets from where the fill is on screen,
  // so quick bet changes (charge per bet, up and down) never jump: the running slide is
  // replaced, not finished first. The same target keeps the running slide. The first value snaps.
  private void UpdateEnergyFill(float percent)
  {
    float target = Mathf.Clamp01(percent / 100f);
    if (energyFillShown < 0f || energyFillDuration <= 0f || !isActiveAndEnabled)
    {
      energyFillTween?.Kill();
      energyFillTarget = target;
      SetEnergyFillShown(target);
      return;
    }
    if (Mathf.Approximately(target, energyFillTarget) && energyFillTween != null && energyFillTween.IsActive())
      return;
    energyFillTarget = target;
    energyFillTween?.Kill();
    if (Mathf.Approximately(target, energyFillShown))
    {
      SetEnergyFillShown(target);
      return;
    }
    energyFillTween = DOTween.To(() => energyFillShown, SetEnergyFillShown, target, energyFillDuration)
      .SetEase(Ease.OutCubic)
      .SetLink(gameObject)
      .OnKill(() => energyFillTween = null);
  }

  // Fill and glow move together, so the glow stays on the fill's top edge during a slide.
  private void SetEnergyFillShown(float fill)
  {
    energyFillShown = fill;
    if (energyFillImage == null)
      return;
    energyFillImage.fillAmount = fill;
    if (energyGlowImage == null)
      return;
    // World space, so the glow can sit inside the fill (clipped by its Mask) or outside it.
    var fillRect = energyFillImage.rectTransform;
    var rect = fillRect.rect;
    var edge = fillRect.TransformPoint(new Vector3(rect.center.x, rect.yMin + rect.height * fill + energyGlowOffsetY, 0f));
    var glow = energyGlowImage.rectTransform;
    glow.position = new Vector3(glow.position.x, edge.y, glow.position.z);
  }

  // Pulses the fill's glow copy while the cannon is ready. It starts once the fill has slid
  // up to full, and only a change of state touches it, so the pulse isn't restarted on every
  // energy update. Leaving ready fades it out from wherever the pulse is.
  private void UpdateEnergyReadyPulse(bool ready)
  {
    if (energyReadyGlowImage == null || ready == energyReadyPulsing)
      return;
    energyReadyPulsing = ready;
    energyReadyPulseTween?.Kill();
    float fade = Mathf.Max(0.05f, energyReadyPulseDuration);
    if (!ready)
    {
      energyReadyPulseTween = energyReadyGlowImage.DOFade(0f, Mathf.Min(fade, 0.2f))
        .SetLink(energyReadyGlowImage.gameObject);
      return;
    }
    float delay = energyFillTween != null && energyFillTween.IsActive()
      ? Mathf.Max(0f, energyFillTween.Duration(false) - energyFillTween.Elapsed(false))
      : 0f;
    SetImageAlpha(energyReadyGlowImage, 0f);
    energyReadyPulseTween = energyReadyGlowImage.DOFade(1f, fade)
      .SetEase(Ease.InOutSine)
      .SetLoops(-1, LoopType.Yoyo)
      .SetDelay(delay)
      .SetLink(energyReadyGlowImage.gameObject);
  }

  // The hand that tells a new player to tap the ready cannon. Shown while ready, hidden when the
  // charge drops (bet change), and gone for the session after the first discharge.
  private void UpdateEnergyTapHint(bool ready)
  {
    if (energyTapHint == null)
      return;
    bool show = ready && !energyTapHintDone;
    var hint = energyTapHint.gameObject;
    if (show == hint.activeSelf)
      return;
    if (show)
    {
      hint.SetActive(true);
      energyTapHint.StartAnimation();
    }
    else
    {
      energyTapHint.StopAnimation();
      hint.SetActive(false);
    }
  }

  private static void SetImageAlpha(Image image, float alpha)
  {
    var color = image.color;
    color.a = alpha;
    image.color = color;
  }

  private void SetEnergyGlowAlpha(float alpha)
  {
    var color = energyGlowImage.color;
    color.a = alpha;
    energyGlowImage.color = color;
  }

  // Idle loop while charging, action loop once the cannon is ready. Only a change of animation
  // touches the Spine, so the loop isn't restarted on every energy update.
  private void UpdateEnergyBall(bool ready)
  {
    if (energyBallSpine == null)
      return;
    string animationName = ready ? energyBallReadyAnimation : energyBallIdleAnimation;
    if (animationName == energyBallAnimation)
      return;

    if (!energyBallSpine.IsValid)
      energyBallSpine.Initialize(false);
    if (!energyBallSpine.IsValid || energyBallSpine.AnimationState == null)
    {
      GameLog.Warn(LogCategory.UI, "Energy ball Spine isn't valid (SkeletonDataAsset missing?)");
      return;
    }
    var animation = string.IsNullOrEmpty(animationName)
      ? null
      : energyBallSpine.Skeleton.Data.FindAnimation(animationName);
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Energy ball Spine has no animation '{animationName}'");
      return;
    }
    energyBallAnimation = animationName;
    energyBallSpine.gameObject.SetActive(true);
    // The two animations key different slots and bones: reset to the setup pose so nothing
    // from the previous one lingers.
    energyBallSpine.AnimationState.ClearTracks();
    energyBallSpine.Skeleton.SetToSetupPose();
    energyBallSpine.AnimationState.SetAnimation(0, animation, true);
    GameLog.Info(LogCategory.UI, $"Energy ball: '{animationName}' (ready {ready})");
  }

  // The server's progressPercent; older payloads without it fall back to currentCharge / maxCharge.
  private static float EnergyPercent(MLFGEnergyState energy)
  {
    if (energy == null)
      return 0f;
    double percent = energy.progressPercent ??
      (energy.maxCharge > 0 ? energy.currentCharge / energy.maxCharge * 100.0 : 0.0);
    return Mathf.Clamp((float)percent, 0f, 100f);
  }

  // Free: no balance check. The server rejects if the turnover doesn't cover the current bet.
  private void OnClickEnergyBoost()
  {
    var socket = SocketIOManager.Instance;
    if (socket == null || socket.EnergyClaimPending || socket.EnergyStatePending || !socket.EnergyIsForCurrentBet ||
        energyBoostRoutine != null)
      return;

    if (energyBoostButton) energyBoostButton.interactable = false;
    energyTapHintDone = true;
    UpdateEnergyTapHint(false);
    socket.SendEnergyBoost(BetCounter, _ => OnEnergyChanged());
  }

  // Our ENERGY_BOOST result or an opponent's game:energy_boost_triggered. Plays the full-screen
  // electric blast once and kills the caught fish left to right across it. A discharge arriving
  // while it's playing restarts the animation and joins the queue.
  internal void PlayEnergyBoost(List<EnergyBoostKill> kills, bool own)
  {
    // TODO(art): electric discharge sound.
    float duration = StartEnergyBoostSpine();
    float now = Time.unscaledTime;
    if (kills != null)
    {
      double nowMs = ServerClock.NowMs;
      foreach (var kill in kills)
      {
        if (kill == null)
          continue;
        float x = 0f;
        if (FishManager.Instance != null && FishManager.Instance.TryGetFish(kill.fishId, out var fish))
          x = Mathf.Clamp01(fish.AimServerPointAt(nowMs).x / Playfield.Width);
        energyBoostQueue.Add((kill, own, now + x * duration * 0.9f));
      }
    }

    GameLog.Info(LogCategory.UI, $"Energy boost ({(own ? "own" : "opponent")}): {kills?.Count ?? 0} fish");
    if (energyBoostRoutine != null)
      StopCoroutine(energyBoostRoutine);
    energyBoostRoutine = StartCoroutine(EnergyBoostRoutine(now + duration));
    OnEnergyChanged();
  }

  // Shows the blast and plays it from the start. Returns how long it lasts on screen.
  private float StartEnergyBoostSpine()
  {
    float fallback = Mathf.Max(0.01f, energyBoostFallbackDuration);
    if (energyBoostSpine == null)
      return fallback;

    energyBoostSpine.gameObject.SetActive(true);
    if (!energyBoostSpine.IsValid)
      energyBoostSpine.Initialize(false);
    if (!energyBoostSpine.IsValid || energyBoostSpine.AnimationState == null)
    {
      GameLog.Warn(LogCategory.UI, "Energy boost Spine isn't valid (SkeletonDataAsset missing?)");
      return fallback;
    }

    string animationName = string.IsNullOrEmpty(energyBoostAnimation)
      ? energyBoostSpine.startingAnimation
      : energyBoostAnimation;
    var animation = string.IsNullOrEmpty(animationName)
      ? null
      : energyBoostSpine.Skeleton.Data.FindAnimation(animationName);
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Energy boost Spine has no animation '{animationName}'");
      return fallback;
    }

    float speed = Mathf.Max(0.01f, energyBoostTimeScale);
    energyBoostSpine.freeze = false;
    energyBoostSpine.timeScale = speed;
    energyBoostSpine.AnimationState.ClearTracks();
    energyBoostSpine.Skeleton.SetToSetupPose();
    energyBoostSpine.AnimationState.SetAnimation(0, animation, false);
    // Draw the first frame now so the setup pose doesn't flash for one frame.
    energyBoostSpine.Update(0f);
    return Mathf.Max(0.01f, animation.Duration / speed);
  }

  private void StopEnergyBoostSpine()
  {
    if (energyBoostSpine == null)
      return;
    if (energyBoostSpine.AnimationState != null)
      energyBoostSpine.AnimationState.ClearTracks();
    energyBoostSpine.gameObject.SetActive(false);
  }

  private IEnumerator EnergyBoostRoutine(float endTime)
  {
    while (Time.unscaledTime < endTime || energyBoostQueue.Count > 0)
    {
      float now = Time.unscaledTime;
      for (int i = energyBoostQueue.Count - 1; i >= 0; i--)
      {
        var entry = energyBoostQueue[i];
        if (entry.at > now)
          continue;
        energyBoostQueue.RemoveAt(i);
        FishManager.Instance?.ApplyEnergyBoostKill(entry.kill, entry.own);
      }
      yield return null;
    }
    StopEnergyBoostSpine();
    energyBoostRoutine = null;
    OnEnergyChanged();
  }

  // --------------------------------------------------------
  // ROOM FREEZE
  // --------------------------------------------------------

  private void OnClickFreeze()
  {
    if (freezeRequestPending || OwnFreezeActive || SocketIOManager.Instance == null)
      return;

    float cost = SocketIOManager.Instance.FreezeCost;
    if (serverBalance < cost)
    {
      GameLog.Info(LogCategory.Balance, $"Can't afford freeze {cost:N2} (balance {serverBalance:N2})");
      ShowLowBalancePopup();
      return;
    }

    freezeRequestPending = true;
    if (freezeButton) freezeButton.interactable = false;
    SocketIOManager.Instance.SendFreeze(ok =>
    {
      freezeRequestPending = false;
      // On success StartFreezeCooldown keeps it off until our cooldown ends.
      if (freezeButton) freezeButton.interactable = !OwnFreezeActive;
    });
  }

  // cooldownExpiresAt comes with the "Freeze cooldown active" rejection.
  internal void OnFreezeRejected(string message, double cooldownExpiresAt)
  {
    if (!string.IsNullOrEmpty(message) && message.Contains("Insufficient balance"))
      ShowLowBalancePopup();
    if (cooldownExpiresAt > ServerClock.NowMs)
      StartFreezeCooldown(cooldownExpiresAt);
    // TODO: show other rejection messages to the player.
  }

  // Room frozen or extended, by anyone (ack, game:room_frozen, init / JOIN_LEVEL ack).
  internal void OnRoomFrozen()
  {
    // TODO (art pending): freeze sound, and show "frozen by {username}" for opponents.
    ShowFreezeSpine();
  }

  // reset = re-init (new room), which also drops our cooldown display.
  internal void OnRoomFreezeEnded(bool reset)
  {
    GameLog.Info(LogCategory.UI, "Freeze ended" + (reset ? " (re-init)" : ""));
    // A normal end needs nothing here: 'out' already started outDuration before EndMs, and an
    // early end (mock) starts it next frame, since FreezeSpineRoutine sees IsFrozen go false.
    if (!reset)
      return;

    HideFreezeSpine();
    StopFreezeTimer();
    ownFreezeEndMs = 0;
    if (freezeButton) freezeButton.interactable = !freezeRequestPending;
  }

  // Freeze begun, extended, or found running on init: 'in' then 'loop'. Already showing: keep
  // looping (an extension only moves EndMs). During 'out' (an extension or a late extension
  // arrived): back to 'loop'.
  private void ShowFreezeSpine()
  {
    if (freezeScreenSpine == null)
      return;

    if (freezeSpineState != FreezeSpineState.Showing)
    {
      bool fromHidden = freezeSpineState == FreezeSpineState.Hidden;
      if (fromHidden)
      {
        freezeScreenSpine.gameObject.SetActive(true);
        if (!freezeScreenSpine.IsValid)
          freezeScreenSpine.Initialize(false);
      }
      if (!freezeScreenSpine.IsValid || freezeScreenSpine.AnimationState == null)
      {
        GameLog.Warn(LogCategory.UI, "Freeze Spine isn't valid (SkeletonDataAsset missing?)");
        HideFreezeSpine();
        return;
      }

      var state = freezeScreenSpine.AnimationState;
      freezeScreenSpine.freeze = false;
      if (fromHidden)
      {
        state.ClearTracks();
        freezeScreenSpine.Skeleton.SetToSetupPose();
        if (FindFreezeAnimation(FreezeSpineIn) != null)
        {
          state.SetAnimation(0, FreezeSpineIn, false);
          state.AddAnimation(0, FreezeSpineLoop, true, 0f);
        }
        else
          state.SetAnimation(0, FreezeSpineLoop, true);
        // Draw the first frame now so the setup pose doesn't flash for one frame.
        freezeScreenSpine.Update(0f);
      }
      else
        state.SetAnimation(0, FreezeSpineLoop, true);
      freezeSpineState = FreezeSpineState.Showing;
    }

    if (freezeSpineRoutine != null)
      StopCoroutine(freezeSpineRoutine);
    freezeSpineRoutine = StartCoroutine(FreezeSpineRoutine());
  }

  // Waits until 'out' would end right at RoomFreeze.EndMs (read every frame, so extensions count),
  // or until the freeze ends early, then plays 'out' and hides. If the remaining freeze is
  // shorter than 'out' (joined near the end), 'out' cuts 'in' short.
  private IEnumerator FreezeSpineRoutine()
  {
    var outAnimation = FindFreezeAnimation(FreezeSpineOut);
    float timeScale = Mathf.Max(0.01f, freezeScreenSpine.timeScale);
    double outMs = outAnimation != null ? outAnimation.Duration / timeScale * 1000.0 : 0;

    while (RoomFreeze.IsFrozen && ServerClock.NowMs < RoomFreeze.EndMs - outMs)
      yield return null;

    freezeSpineState = FreezeSpineState.Out;
    if (outAnimation != null)
    {
      freezeScreenSpine.AnimationState.SetAnimation(0, outAnimation, false);
      yield return new WaitForSecondsRealtime((float)(outMs / 1000.0));
    }
    freezeSpineRoutine = null;
    HideFreezeSpine();
  }

  private Spine.Animation FindFreezeAnimation(string name)
  {
    if (freezeScreenSpine == null || !freezeScreenSpine.IsValid)
      return null;
    var animation = freezeScreenSpine.Skeleton.Data.FindAnimation(name);
    if (animation == null)
      GameLog.Warn(LogCategory.UI, $"Freeze Spine has no animation '{name}'");
    return animation;
  }

  // FISH TIDE
  // game:formation_alert starts the whole overlay (game:fish_clear is gone: the server now rushes
  // the old fish off through their own spawn keyframes). The panel dims the screen and the banner
  // fades in, both hold, then the wave sweeps right to left; once it covers the banner
  // (fishTideFadeOutAt) the banner and panel fade out under it. The wave is timed so that fade
  // ends at durationSeconds (fishTideDuration when <= 0); the formation's fish follow.
  internal void PlayFishTide(float durationSeconds = 0f)
  {
    float duration = durationSeconds > 0f ? durationSeconds : fishTideDuration;
    float fadeOut = Mathf.Max(fishTideBannerFadeOut, fishTidePanelFadeOut);
    float fadeIn = Mathf.Min(fishTideFadeIn, duration);
    // The wipe starts no earlier than the end of the fade in (a short duration runs over).
    float waveAt = Mathf.Max(fadeIn, duration - fishTideFadeOutAt - fadeOut);
    float fadeOutAt = waveAt + fishTideFadeOutAt;

    HideFishTide();
    fishTideFade = DOTween.Sequence();
    if (fishTidePanel)
    {
      fishTidePanel.gameObject.SetActive(true);
      fishTideFade.Insert(0f, fishTidePanel.DOFade(fishTidePanelAlpha, fadeIn));
      fishTideFade.Insert(fadeOutAt, fishTidePanel.DOFade(0f, fishTidePanelFadeOut));
    }
    if (fishTideBanner)
    {
      fishTideBanner.gameObject.SetActive(true);
      fishTideFade.Insert(0f, fishTideBanner.DOFade(1f, fadeIn));
      fishTideFade.Insert(fadeOutAt, fishTideBanner.DOFade(0f, fishTideBannerFadeOut));
    }
    fishTideFade.InsertCallback(waveAt, StartFishTideWave);
    fishTideFade.OnComplete(HideFishTideBanner);
    GameLog.Info(LogCategory.UI, $"Fish tide overlay ({duration:F1}s, wave at {waveAt:F2}s)");
  }

  private void StartFishTideWave()
  {
    if (fishTideWaveSpine == null)
    {
      GameLog.Warn(LogCategory.UI, "Fish tide wave: fishTideWaveSpine isn't assigned on UIManager");
      return;
    }
    StopFishTideWave();

    fishTideWaveSpine.gameObject.SetActive(true);
    if (!fishTideWaveSpine.gameObject.activeInHierarchy)
      GameLog.Warn(LogCategory.UI, "Fish tide wave: a parent of the wave Spine is inactive, so it won't show");
    if (!fishTideWaveSpine.IsValid)
      fishTideWaveSpine.Initialize(false);
    var animation = fishTideWaveSpine.IsValid ? fishTideWaveSpine.Skeleton.Data.FindAnimation(fishTideWaveAnimation) : null;
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Fish tide wave: Spine has no animation '{fishTideWaveAnimation}' (or no SkeletonDataAsset)");
      fishTideWaveSpine.gameObject.SetActive(false);
      return;
    }

    fishTideWaveSpine.freeze = false;
    fishTideWaveSpine.AnimationState.ClearTracks();
    fishTideWaveSpine.Skeleton.SetToSetupPose();
    fishTideWaveSpine.AnimationState.SetAnimation(0, animation, false);
    fishTideWaveSpine.Update(0f); // first frame now, so the setup pose doesn't flash
    float seconds = animation.Duration / Mathf.Max(0.01f, fishTideWaveSpine.timeScale);
    GameLog.Info(LogCategory.UI, $"Fish tide wave ({seconds:F1}s)");
    fishTideWaveRoutine = StartCoroutine(StopFishTideWaveAfter(seconds));
  }

  private IEnumerator StopFishTideWaveAfter(float seconds)
  {
    yield return new WaitForSecondsRealtime(seconds);
    fishTideWaveRoutine = null;
    StopFishTideWave();
  }

  private void StopFishTideWave()
  {
    if (fishTideWaveRoutine != null)
    {
      StopCoroutine(fishTideWaveRoutine);
      fishTideWaveRoutine = null;
    }
    if (fishTideWaveSpine == null)
      return;
    if (fishTideWaveSpine.AnimationState != null)
      fishTideWaveSpine.AnimationState.ClearTracks();
    fishTideWaveSpine.gameObject.SetActive(false);
  }

  // Panel and banner off at alpha 0 (off rather than just transparent, so the full-screen panel
  // isn't drawn every frame).
  private void HideFishTideBanner()
  {
    fishTideFade?.Kill();
    fishTideFade = null;
    if (fishTidePanel)
    {
      var color = fishTidePanel.color;
      color.a = 0f;
      fishTidePanel.color = color;
      fishTidePanel.gameObject.SetActive(false);
    }
    if (fishTideBanner)
    {
      fishTideBanner.alpha = 0f;
      fishTideBanner.gameObject.SetActive(false);
    }
  }

  private void HideFishTide()
  {
    HideFishTideBanner();
    StopFishTideWave();
  }

  private void HideFreezeSpine()
  {
    if (freezeSpineRoutine != null)
    {
      StopCoroutine(freezeSpineRoutine);
      freezeSpineRoutine = null;
    }
    freezeSpineState = FreezeSpineState.Hidden;
    if (freezeScreenSpine == null)
      return;
    if (freezeScreenSpine.AnimationState != null)
      freezeScreenSpine.AnimationState.ClearTracks();
    freezeScreenSpine.gameObject.SetActive(false);
  }

  // Our personal cooldown after we freeze or extend (userCooldownExpiresAt). The button is off and
  // its radial overlay counts it down; other players' freezes don't touch it.
  internal void StartFreezeCooldown(double endMs)
  {
    if (endMs <= ServerClock.NowMs || (endMs == ownFreezeEndMs && freezeCountdown != null))
      return;

    GameLog.Info(LogCategory.UI, $"Freeze cooldown until {endMs:F0}");
    StopFreezeTimer();
    ownFreezeEndMs = endMs;
    string roomId = SocketIOManager.Instance?.RoomId;
    if (!string.IsNullOrEmpty(roomId))
      freezeCooldownByRoom[roomId] = endMs;
    if (freezeButton) freezeButton.interactable = false;
    double durationMs = SocketIOManager.Instance != null ? SocketIOManager.Instance.FreezeDurationMs : endMs - ServerClock.NowMs;
    freezeCountdown = StartCoroutine(FreezeTimer(endMs, durationMs));
  }

  // Our cooldown in roomId if it's still running, else 0.
  internal double RememberedFreezeCooldown(string roomId)
  {
    if (string.IsNullOrEmpty(roomId) || !freezeCooldownByRoom.TryGetValue(roomId, out double endMs))
      return 0;
    if (endMs > ServerClock.NowMs)
      return endMs;
    freezeCooldownByRoom.Remove(roomId);
    return 0;
  }

  private void StopFreezeTimer()
  {
    if (freezeCountdown != null)
    {
      StopCoroutine(freezeCountdown);
      freezeCountdown = null;
    }
    if (freezeOverlay) freezeOverlay.gameObject.SetActive(false);
  }

  // The black radial overlay goes 1 -> 0. Driven by the server clock, not a tween, so a rejoin
  // starts part-revealed and a hidden tab catches up. Fill direction is set on the Image.
  private IEnumerator FreezeTimer(double endMs, double durationMs)
  {
    if (freezeOverlay)
    {
      freezeOverlay.fillAmount = 1f;
      freezeOverlay.gameObject.SetActive(true);
    }

    while (ServerClock.NowMs < endMs)
    {
      double leftMs = endMs - ServerClock.NowMs;
      if (freezeOverlay)
        freezeOverlay.fillAmount = durationMs > 0 ? (float)Math.Min(1.0, leftMs / durationMs) : 0f;
      yield return null;
    }

    if (freezeOverlay) freezeOverlay.gameObject.SetActive(false);
    if (freezeButton) freezeButton.interactable = !freezeRequestPending;
    freezeCountdown = null;
  }

  private void SnapBalanceDisplay()
  {
    balanceTween?.Kill();
    currentBalance = (float)serverBalance;
    SetBalanceText(currentBalance);
  }

  internal void PlayRefundText(float amount) => PlayFloatingText(amount, "", RefundTextPool.Instance);

  // e.g. "+500" floating up near our gun (jackpot wheel / jackpot win). Placeholder until the win art.
  internal void PlayWinText(float amount)
  {
    if (winTextPool == null)
    {
      GameLog.Warn(LogCategory.UI, $"Win text +{amount:0.##} not shown: winTextPool not assigned");
      return;
    }
    PlayFloatingText(amount, "+", winTextPool);
  }

  private void PlayFloatingText(float amount, string prefix, GenericObjectPool<RefundTextPopup> pool)
  {
    if (amount <= 0f)
      return;
    if (refundTextAnchor == null || pool == null)
      return;

    var popup = pool.GetFromPool();
    if (popup == null)
      return;

    float offsetX = UnityEngine.Random.Range(0f, refundTextOffsetX);
    float offsetY = UnityEngine.Random.Range(0f, refundTextOffsetY);
    Vector3 pos = refundTextAnchor.position +
                  new Vector3(offsetX, offsetY, 0f);
    popup.Play(pos, amount, prefix, pool);
  }

  internal void PlayCoinBlastForFish(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return;

    if (FishManager.Instance == null || !FishManager.Instance.PlaysCoinBlast(fish.data))
      return;
    if (CoinBlastAnimPool.Instance == null)
      return;

    var coinAnimation = CoinBlastAnimPool.Instance.GetFromPool();
    coinAnimation.transform.SetPositionAndRotation(
      fish.ColliderMidPoint,
      Quaternion.identity
    );
    float scale = FishManager.Instance != null
      ? FishManager.Instance.GetCoinBlastScale(fish.data.fishType)
      : 1f;
    if (scale <= 0f)
      scale = 1f;
    coinAnimation.transform.localScale = Vector3.one * scale;
  }

  // Which fish show it: FishManager.PlaysRainbowWin. force = show it for any fish (editor mock).
  internal void PlayRainbowWinAnimation(BaseFish fish, FishData fishData, float winAmount, bool force = false)
  {
    if (fish == null || fishData == null || winAmount <= 0)
      return;
    if (!force && (FishManager.Instance == null || !FishManager.Instance.PlaysRainbowWin(fishData)))
      return;

    var pool = rainbowAnimationPool != null ? rainbowAnimationPool : RainbowAnimationPool.Instance;
    if (pool == null)
    {
      GameLog.Error(LogCategory.UI, "RainbowAnimationPool not found");
      return;
    }

    var anim = pool.GetFromPool();
    if (anim == null)
      return;

    // TODO(art): pick a popup variant per reward label (e.g. Super Win, Critical Hit Jackpot) once that art exists.
    RectTransform area = GunManager.Instance?.LocalRig?.winPopupArea;
    anim.Play(fish, fishData, winAmount, area);
  }

  void OnClickGunSwitch(int index) //0: target lock 1: torpedo
  {
    // During auto fishing the buttons steer the run instead (AutoFishManager.OnGunButton).
    var auto = AutoFishManager.Instance;
    if (auto != null && auto.IsRunning)
    {
      auto.OnGunButton(index == 1);
      return;
    }

    if (index == 0)
      SetGunMode(!isTargetLock, isTorpedoGun);
    else
      SetGunMode(isTargetLock, !isTorpedoGun);
  }

  // Sets the right-panel Target / Torpedo state and switches to the matching gun.
  // Also used by auto fishing to pick its gun and to restore the player's afterwards.
  internal void SetGunMode(bool targetLock, bool torpedo)
  {
    GunType previousGun = activeGun;
    bool clearedLock = false;

    if (isTargetLock && !targetLock)
    {
      ClearCurrentGunLock();
      clearedLock = true;
    }

    isTargetLock = targetLock;
    isTorpedoGun = torpedo;

    // Auto fishing runs the laser in lock mode, but the Target button stays unlit: it's not the player's lock.
    bool autoRunning = AutoFishManager.Instance != null && AutoFishManager.Instance.IsRunning;
    if (TargetLockFGAnim) TargetLockFGAnim.SetActive(isTargetLock && !autoRunning);
    if (TorpedoFGAnim) TorpedoFGAnim.SetActive(isTorpedoGun);
    if (TorpedoText) TorpedoText.SetActive(!isTorpedoGun);
    if (TorpedoBulletValueGO) TorpedoBulletValueGO.SetActive(isTorpedoGun);

    UpdateActiveGun();

    if (previousGun != activeGun && !clearedLock)
      ClearCurrentGunLock();

    if (GunManager.Instance == null)
      return;
    if (isTorpedoGun)
      GunManager.Instance.SwitchGun<TorpedoGun>();
    else if (isTargetLock)
      GunManager.Instance.SwitchGun<LazerGun>();
    else
      GunManager.Instance.SwitchGun<SimpleGun>();
  }

  // A new local rig (init) starts on its normal gun: put it back on the panel's gun.
  internal void ReapplyGunMode() => SetGunMode(isTargetLock, isTorpedoGun);

  private void ClearCurrentGunLock()
  {
    if (GunManager.Instance == null || GunManager.Instance.currentGun == null)
      return;

    if (GunManager.Instance.currentGun is TorpedoGun torpedoGun)
      torpedoGun.DisableTargetLock();
    else if (GunManager.Instance.currentGun is LazerGun lazerGun)
      lazerGun.DisableTargetLock();
  }

  // Torpedo and laser fire gate; the server charges the shot in the FIRE ack.
  internal bool OnGunFired()
  {
    return CanAffordShot();
  }

  internal float GetGunCost()
  {
    float bet = currentBet;

    return activeGun switch
    {
      GunType.Simple => bet * SocketIOManager.Instance.GunCosts[0],
      GunType.Torpedo => bet * SocketIOManager.Instance.GunCosts[1],
      GunType.Laser => bet * SocketIOManager.Instance.GunCosts[2],
      _ => 0f
    };
  }

  void UpdateActiveGun()
  {
    if (!isTargetLock && !isTorpedoGun)
      activeGun = GunType.Simple;
    else if (isTorpedoGun)
      activeGun = GunType.Torpedo;
    else
      activeGun = GunType.Laser;

    UpdateTorpedoFishVisuals();
  }

  void OnClickClosePopup()
  {
    if (!DisconnectPopupObject.activeInHierarchy && !ReconnectionPopupObject.activeInHierarchy)
      PopupPanelBGButton.gameObject.SetActive(false);
    LowBalancePopupObject.SetActive(false);
    QuitPopupObject.SetActive(false);
    InfoObject.SetActive(false);
    RoosterObject.SetActive(false);
  }
  #region LEftpanel

  void OnClickOpenLeftpanel()
  {
    if (!isLeftPanelOpen)
    {
      CloseTopPanel();
      Leftpanel.DOAnchorPosX(leftPanelOpenX, leftPanelSlideDuration).SetEase(Ease.OutCubic);
      isLeftPanelOpen = true;
      LeftPanelBGCloseButton.gameObject.SetActive(true);
    }
    else
    {
      Leftpanel.DOAnchorPosX(leftPanelClosedX, leftPanelSlideDuration).SetEase(Ease.InCubic);
      isLeftPanelOpen = false;
      LeftPanelBGCloseButton.gameObject.SetActive(false);
    }
  }

  void ShowLowBalancePopup()
  {
    AutoFishManager.Instance?.Stop();
    if (!PopupPanelBGButton || !LowBalancePopupObject) return;
    PopupPanelBGButton.gameObject.SetActive(true);
    LowBalancePopupObject.SetActive(true);
  }

  void OnClickQuitPopup()
  {
    if (!PopupPanelBGButton || !QuitPopupObject) return;
    OnClickOpenLeftpanel();
    PopupPanelBGButton.gameObject.SetActive(true);
    QuitPopupObject.SetActive(true);
  }

  void OnClickQuitYes()
  {
    if (UserExited)
      return;
    UserExited = true;
    SocketIOManager.Instance.CloseGame();
  }

  void OnClickQuitNo()
  {
    OnClickClosePopup();
  }

  void OnClickInfo()
  {
    if (!PopupPanelBGButton || !InfoObject) return;
    OnClickOpenLeftpanel();
    PopupPanelBGButton.gameObject.SetActive(true);
    InfoObject.SetActive(true);
  }

  void OnClickRooster()
  {
    if (!PopupPanelBGButton || !RoosterObject) return;
    OnClickOpenLeftpanel();
    PopupPanelBGButton.gameObject.SetActive(true);
    RoosterObject.SetActive(true);
  }

  void OnClickSoundOn()
  {
    // Turn sound OFF mode
    SetSound(false);
  }

  void OnClickSoundOff()
  {
    // Turn sound ON mode
    SetSound(true);
  }

  private void SetSound(bool soundOn)
  {
    isSound = soundOn;
    GameLog.Info(LogCategory.UI, isSound ? "🔊 Sound on" : "🔇 Sound off");
    audioController?.SetUserMute(!isSound);
    if (SoundOnBtn) SoundOnBtn.gameObject.SetActive(isSound);
    if (SoundOffBtn) SoundOffBtn.gameObject.SetActive(!isSound);
  }
  #endregion

  #region Top Panel
  void OnClickOpenTopPanel() => SetTopPanelOpen(!isTopPanelOpen);

  internal void CloseTopPanel() => SetTopPanelOpen(false);

  // Each tier's info box slides to its own open Y (JILI's differs) and fades with its CanvasGroup.
  // A new tap replaces the running slide and fade, so fast taps never stack tweens.
  private void SetTopPanelOpen(bool open)
  {
    if (jackpotTiers == null || tierInfoClosedY == null || open == isTopPanelOpen)
      return;
    isTopPanelOpen = open;

    topPanelTween?.Kill();
    var slide = DOTween.Sequence();
    for (int i = 0; i < jackpotTiers.Length && i < tierInfoClosedY.Length; i++)
    {
      var box = jackpotTiers[i]?.infoBox;
      if (!box)
        continue;
      slide.Join(open
        ? box.DOAnchorPosY(jackpotTiers[i].infoOpenY, topPanelOpenDuration).SetEase(Ease.OutCubic)
        : box.DOAnchorPosY(tierInfoClosedY[i], topPanelCloseDuration).SetEase(Ease.InCubic));

      var fade = jackpotTiers[i].infoCanvasGroup;
      if (fade == null)
        continue;
      fade.blocksRaycasts = open;
      slide.Join(open
        ? fade.DOFade(1f, topPanelOpenDuration).SetEase(Ease.OutCubic)
        : fade.DOFade(0f, topPanelCloseDuration).SetEase(Ease.InCubic));
    }
    topPanelTween = slide;

    if (topPanelAutoClose != null)
    {
      StopCoroutine(topPanelAutoClose);
      topPanelAutoClose = null;
    }
    if (open && topPanelAutoCloseSeconds > 0f)
      topPanelAutoClose = StartCoroutine(AutoCloseTopPanel());
  }

  private IEnumerator AutoCloseTopPanel()
  {
    yield return new WaitForSecondsRealtime(topPanelAutoCloseSeconds);
    topPanelAutoClose = null;
    CloseTopPanel();
  }
  #endregion

  #region Jackpot
  // From game:init (or a JOIN_LEVEL ack). Either argument may be null.
  internal void ApplyJackpotInit(MLFGJackpotConfig config, MLFGJackpotPools pools)
  {
    jackpotConfig = config;
    RefreshJackpotLocks();
    RefreshJackpotInfoTexts();
    RefreshJackpotRulesText();
    if (pools != null)
      SetJackpotPools(pools, false);
  }

  // The tier's config from init, or null (then the Inspector fallbacks apply).
  private MLFGJackpotTier TierConfig(JackpotTierView tier) =>
    jackpotConfig?.tiers != null && !string.IsNullOrEmpty(tier.tierId) &&
    jackpotConfig.tiers.TryGetValue(tier.tierId, out var config) ? config : null;

  // A tier is unlocked at bet >= its minBet (config from init, else the Inspector fallback).
  private void RefreshJackpotLocks()
  {
    if (jackpotTiers == null)
      return;
    bool enabled = jackpotConfig?.enabled ?? true;
    foreach (var tier in jackpotTiers)
    {
      if (tier == null || tier.lockedOverlay == null)
        continue;
      double minBet = TierConfig(tier)?.minBet ?? tier.fallbackMinBet;
      bool unlocked = enabled && currentBet >= minBet - 0.0001;
      tier.lockedOverlay.SetActive(!unlocked);
    }
  }

  // Info box rows: "Bet 5 Unlock", "Bet 10 Double", "Bet 80 Quadruple". Values from init's tiers,
  // else the Inspector fallbacks. A row with no bet / factor is hidden.
  private void RefreshJackpotInfoTexts()
  {
    if (jackpotTiers == null)
      return;
    foreach (var tier in jackpotTiers)
    {
      if (tier == null)
        continue;
      var config = TierConfig(tier);
      SetJackpotInfoRow(tier.unlockText, config?.minBet ?? tier.fallbackMinBet, "Unlock");
      SetJackpotInfoRow(tier.multipliedText, config?.multipliedBet ?? (config != null ? 0 : tier.fallbackMultipliedBet),
        FactorLabel(config?.multipliedFactor ?? tier.fallbackMultipliedFactor));
      SetJackpotInfoRow(tier.reMultipliedText, config?.reMultipliedBet ?? (config != null ? 0 : tier.fallbackReMultipliedBet),
        FactorLabel(config?.reMultipliedFactor ?? tier.fallbackReMultipliedFactor));
    }
  }

  private void SetJackpotInfoRow(TMP_Text row, double bet, string label)
  {
    if (row == null)
      return;
    bool show = bet > 0 && !string.IsNullOrEmpty(label);
    row.gameObject.SetActive(show);
    if (!show)
      return;
    string color = ColorUtility.ToHtmlStringRGBA(jackpotBetValueColor);
    string size = jackpotBetValueSizePercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    row.text = $"Bet <color=#{color}><size={size}%>{bet:0.##}</size></color> {label}";
  }

  private static string FactorLabel(double factor)
  {
    if (factor <= 0)
      return null;
    if (Math.Abs(factor - Math.Round(factor)) > 0.0001)
      return $"x{factor:0.##}";
    return (int)Math.Round(factor) switch
    {
      2 => "Double",
      3 => "Triple",
      4 => "Quadruple",
      5 => "Quintuple",
      int n => $"x{n}"
    };
  }

  // Init snaps the amounts; game:jackpot_pools_update rolls them. Tiers missing from pools keep their text.
  internal void SetJackpotPools(MLFGJackpotPools pools, bool animate)
  {
    if (pools == null || jackpotTiers == null)
      return;
    if (jackpotPoolShown == null || jackpotPoolShown.Length != jackpotTiers.Length)
    {
      jackpotPoolShown = new double[jackpotTiers.Length];
      jackpotPoolTweens = new Tween[jackpotTiers.Length];
    }

    for (int i = 0; i < jackpotTiers.Length; i++)
    {
      var tier = jackpotTiers[i];
      double? target = tier != null ? pools.For(tier.tierId) : null;
      if (!target.HasValue || tier.poolText == null)
        continue;

      int index = i;
      jackpotPoolTweens[index]?.Kill();
      if (!animate || jackpotPoolRollDuration <= 0f)
      {
        SetPoolText(index, target.Value);
        continue;
      }
      jackpotPoolTweens[index] = DOTween.To(() => jackpotPoolShown[index], v => SetPoolText(index, v), target.Value, jackpotPoolRollDuration)
        .SetEase(Ease.OutQuad);
    }
  }

  private void SetPoolText(int index, double value)
  {
    jackpotPoolShown[index] = value;
    jackpotTiers[index].poolText.text = value.ToString("N2");
  }

  // game:jackpot_wheel_triggered for us. The wheel shows once the killed fish's death finishes
  // (or after jackpotWheelMaxDeathWait), and spins by itself before the server's timeout.
  internal void ShowJackpotWheel(JackpotWheelTriggeredPayload trigger)
  {
    CloseJackpotWheel();
    activeWheel = trigger;
    float timeout = trigger.timeoutSeconds > 0 ? (float)trigger.timeoutSeconds.Value : DefaultWheelTimeoutSeconds;
    wheelDeadline = Time.unscaledTime + Mathf.Max(0f, timeout - jackpotWheelTimeoutMargin);

    string wheelSpinId = trigger.wheelSpinId;
    float maxWait = 0f;
    if (FishManager.Instance != null && FishManager.Instance.TryGetFish(trigger.fishId, out var fish) && fish.State != FishState.Pooled)
    {
      fish.AddReleaseCallback(() => RevealJackpotWheel(wheelSpinId));
      maxWait = jackpotWheelMaxDeathWait;
    }
    wheelRoutine = StartCoroutine(JackpotWheelRoutine(wheelSpinId, maxWait));
  }

  private IEnumerator JackpotWheelRoutine(string wheelSpinId, float maxWait)
  {
    float revealAt = Time.unscaledTime + maxWait;
    while (!wheelShown && Time.unscaledTime < revealAt && Time.unscaledTime < wheelDeadline)
      yield return null;
    RevealJackpotWheel(wheelSpinId);

    while (Time.unscaledTime < wheelDeadline)
      yield return null;
    wheelRoutine = null;
    SpinJackpotWheel();
  }

  private void RevealJackpotWheel(string wheelSpinId)
  {
    if (activeWheel == null || activeWheel.wheelSpinId != wheelSpinId || wheelShown)
      return;
    wheelShown = true;
    CloseTopPanel();
    if (jackpotWheelRoot) jackpotWheelRoot.SetActive(true);
    if (jackpotWheelTapCatcher)
    {
      jackpotWheelTapCatcher.gameObject.SetActive(true);
      jackpotWheelTapCatcher.interactable = true;
    }
    // TODO(art): fill each slice's TMP label from activeWheel.segments[i].label (6 live: MULTIPLIER
    // slices "66X"/"88X"/"168X", JACKPOT slices "Speed Jackpot") and start the idle spin.
  }

  // The player's tap, or the countdown running out. Sends JACKPOT_WHEEL_SPIN once.
  private void SpinJackpotWheel()
  {
    if (activeWheel == null || wheelSpinSent)
      return;
    wheelSpinSent = true;
    if (jackpotWheelTapCatcher) jackpotWheelTapCatcher.interactable = false;
    // TODO(art): keep spinning until the result's targetSegmentIndex arrives.
    SocketIOManager.Instance?.SendJackpotWheelSpin(activeWheel.wheelSpinId);
  }

  // Our wheel's result (ack or broadcast, applied once by SocketIOManager). Balance is already applied.
  internal void OnJackpotWheelResult(JackpotWheelResultPayload result)
  {
    // TODO(art): ease the wheel to the slice whose index == result.targetSegmentIndex, then show the
    // outcome (result.outcome.IsJackpot ? tierName : multiplier, result.message) before closing.
    CloseJackpotWheel();
    PlayWinText((float)(result.outcome?.winAmount ?? 0));
  }

  internal void CloseJackpotWheel()
  {
    if (wheelRoutine != null)
    {
      StopCoroutine(wheelRoutine);
      wheelRoutine = null;
    }
    activeWheel = null;
    wheelShown = false;
    wheelSpinSent = false;
    if (jackpotWheelRoot) jackpotWheelRoot.SetActive(false);
    if (jackpotWheelTapCatcher) jackpotWheelTapCatcher.gameObject.SetActive(false);
  }
  #endregion

  // Hall Selection panel: moved to HallSwitcherManager.

  internal void DisconnectionPopup()
  {
    if (UserExited)
      return;

    AutoFishManager.Instance?.Stop();

    OnClickClosePopup();
    PopupPanelBGButton.gameObject.SetActive(true);
    DisconnectPopupObject.SetActive(true);
  }

  internal void ReconnectionPopup()
  {
    AutoFishManager.Instance?.Stop();
    OnClickClosePopup();
    PopupPanelBGButton.gameObject.SetActive(true);
    ReconnectionPopupObject.SetActive(true);
  }

  internal void CheckAndClosePopups()
  {
    if (PopupPanelBGButton.gameObject.activeInHierarchy == false)
      return;
    if (DisconnectPopupObject.activeInHierarchy)
    {
      DisconnectPopupObject.SetActive(false);
      PopupPanelBGButton.gameObject.SetActive(false);
    }
    else if (ReconnectionPopupObject.activeInHierarchy)
    {
      ReconnectionPopupObject.SetActive(false);
      PopupPanelBGButton.gameObject.SetActive(false);
    }
  }
  #region Infopanel


  void OnHelpTabClicked(Button clickedButton)
  {
    foreach (var kvp in helpMap)
    {
      bool isActive = kvp.Key == clickedButton;

      kvp.Value.highlight.SetActive(isActive);
      kvp.Value.panel.SetActive(isActive);
    }
  }
  void ShowPage(List<GameObject> pages, int index, TMP_Text counter)
  {
    if (pages == null || pages.Count == 0)
    {
      if (counter) counter.text = "0 / 0";
      return;
    }

    for (int i = 0; i < pages.Count; i++)
      pages[i].SetActive(i == index);

    if (counter)
      counter.text = $"{index + 1} / {pages.Count}";
  }

  int SlidePage(List<GameObject> pages, int index, TMP_Text counter, int direction)
  {
    if (pages == null || pages.Count == 0) return index;

    int newIndex = index + direction;
    if (newIndex < 0 || newIndex >= pages.Count)
      return index; // stay the same if out of range

    RectTransform current = pages[index].GetComponent<RectTransform>();
    RectTransform next = pages[newIndex].GetComponent<RectTransform>();

    float outPos = direction > 0 ? -slideDistance : slideDistance;
    float inPos = direction > 0 ? slideDistance : -slideDistance;

    next.gameObject.SetActive(true);
    next.anchoredPosition = new Vector2(inPos, 0);

    // Animate slide
    current.DOAnchorPosX(outPos, 0.4f).SetEase(Ease.InOutCubic);
    next.DOAnchorPosX(0f, 0.4f).SetEase(Ease.InOutCubic).OnComplete(() =>
    {
      current.gameObject.SetActive(false);

      if (counter)
        counter.text = $"{newIndex + 1} / {pages.Count}";
    });

    return newIndex;
  }

  #endregion

  // ---------------- INFO PANEL ----------------
  void ShowInfoPage()
  {
    for (int i = 0; i < InfoPages.Count; i++)
      InfoPages[i].SetActive(i == infoPageIndex);

    if (pageCount)
      pageCount.text = $"{infoPageIndex + 1} / {InfoPages.Count}";
  }

  void NextInfoPage()
  {
    if (infoPageIndex < InfoPages.Count - 1)
    {
      infoPageIndex++;
      ShowInfoPage();
    }
  }

  void PrevInfoPage()
  {
    if (infoPageIndex > 0)
    {
      infoPageIndex--;
      ShowInfoPage();
    }
  }

  internal void UpdateTorpedoFishVisuals()
  {
    bool torpedoActive = activeGun == GunType.Torpedo;

    foreach (var fish in FishManager.Instance.GetActiveFishes())
    {
      if (fish == null || fish.data == null)
        continue;

      if (fish.PendingVisualDeath)
      {
        fish.SetAlpha(1f);
        continue;
      }

      bool valid = IsValidTorpedoTarget(fish);

      fish.SetAlpha(
        torpedoActive && !valid ? 0.25f : 1f
      );
    }
  }

  internal bool IsValidTorpedoTarget(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return false;

    // Server-driven: weapons.torpedo.ineligibleFishes from init.
    var ineligible = SocketIOManager.Instance != null ? SocketIOManager.Instance.TorpedoIneligibleFishes : null;
    return ineligible == null || !ineligible.Contains(fish.data.variant);
  }
}
