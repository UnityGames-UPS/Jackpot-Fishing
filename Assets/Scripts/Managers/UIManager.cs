using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

// Generic screen UI: the popups (low balance, quit, reconnecting, disconnected, help), the left
// menu (help, sound, quit), the help screen's tabs and info pages, the "your seat" marker, and the
// page focus bridge. Gameplay UI lives in its own managers: BetBalanceManager, GunModeManager,
// FreezeManager, EnergyBoostManager, JackpotManager, JackpotWheelManager, FishTideManager,
// RewardEffectsManager and PaytableManager.
public class UIManager : MonoBehaviour
{
  internal static UIManager Instance;

  [Header("Popups")]
  [Tooltip("Dark full-screen backdrop behind every popup. Tap it to close the open popup.")]
  [FormerlySerializedAs("PopupPanelBGButton")]
  [SerializeField] private Button popupBackdropButton;
  [Tooltip("The help popup (features, paytable and controls tabs).")]
  [FormerlySerializedAs("InfoObject")]
  [SerializeField] private GameObject helpPopup;
  [Tooltip("The quit confirmation popup.")]
  [FormerlySerializedAs("QuitPopupObject")]
  [SerializeField] private GameObject quitPopup;
  [Tooltip("Popup shown when the balance can't cover a shot or a freeze.")]
  [FormerlySerializedAs("LowBalancePopupObject")]
  [SerializeField] private GameObject lowBalancePopup;
  [Tooltip("Popup shown while the connection is shaky (pongs missed).")]
  [FormerlySerializedAs("ReconnectionPopupObject")]
  [SerializeField] private GameObject reconnectingPopup;
  [Tooltip("Popup shown when the connection is lost. Its button leaves the game.")]
  [FormerlySerializedAs("DisconnectPopupObject")]
  [SerializeField] private GameObject disconnectedPopup;
  [Tooltip("Closes the low balance popup.")]
  [FormerlySerializedAs("LowBalanceCloseBtn")]
  [SerializeField] private Button lowBalanceCloseButton;
  [Tooltip("The disconnected popup's button: leaves the game.")]
  [FormerlySerializedAs("DisconnectPopupCloseBtn")]
  [SerializeField] private Button disconnectedLeaveButton;
  [Tooltip("Quit popup: yes, leave the game.")]
  [FormerlySerializedAs("QuitYesBtn")]
  [SerializeField] private Button quitConfirmButton;
  [Tooltip("Quit popup: no, stay.")]
  [FormerlySerializedAs("QuitNoBtn")]
  [SerializeField] private Button quitCancelButton;

  [Header("Left Menu")]
  [Tooltip("Opens and closes the left menu.")]
  [FormerlySerializedAs("LeftPanelopenbtn")]
  [SerializeField] private Button menuToggleButton;
  [Tooltip("Invisible full-screen button behind the open menu: a tap outside the menu closes it.")]
  [FormerlySerializedAs("LeftPanelBGCloseButton")]
  [SerializeField] private Button menuBackdropButton;
  [Tooltip("The left menu that slides in.")]
  [FormerlySerializedAs("Leftpanel")]
  [SerializeField] private RectTransform menuPanel;
  [Tooltip("Menu's anchored X when open.")]
  [FormerlySerializedAs("leftPanelOpenX")]
  [SerializeField] private float menuOpenX = 0f;
  [Tooltip("Menu's anchored X when closed (hidden off-screen).")]
  [FormerlySerializedAs("leftPanelClosedX")]
  [SerializeField] private float menuClosedX = -229.78f;
  [Tooltip("Seconds to slide the menu open or closed.")]
  [FormerlySerializedAs("leftPanelSlideDuration")]
  [SerializeField] private float menuSlideSeconds = 0.4f;
  [Tooltip("Opens the help popup.")]
  [FormerlySerializedAs("InfoBtn")]
  [SerializeField] private Button helpButton;
  [Tooltip("Shown while the sound is on. Tap to mute.")]
  [FormerlySerializedAs("SoundOnBtn")]
  [SerializeField] private Button soundOnButton;
  [Tooltip("Shown while the sound is muted. Tap to unmute.")]
  [FormerlySerializedAs("SoundOffBtn")]
  [SerializeField] private Button soundOffButton;
  [Tooltip("Opens the quit popup.")]
  [FormerlySerializedAs("QuitBtn")]
  [SerializeField] private Button quitButton;

  [Header("Help Popup")]
  [Tooltip("Closes the help popup.")]
  [FormerlySerializedAs("CloseHelp")]
  [SerializeField] private Button helpCloseButton;
  [Tooltip("Shows the Features tab.")]
  [FormerlySerializedAs("FeatureBtn")]
  [SerializeField] private Button featuresTabButton;
  [Tooltip("Highlight on the Features tab while it's picked.")]
  [FormerlySerializedAs("FeatureHighlight")]
  [SerializeField] private GameObject featuresTabHighlight;
  [Tooltip("The Features tab content.")]
  [FormerlySerializedAs("FeaturePanel")]
  [SerializeField] private GameObject featuresTabContent;
  [Tooltip("Shows the Paytable tab.")]
  [FormerlySerializedAs("PaytableBtn")]
  [SerializeField] private Button paytableTabButton;
  [Tooltip("Highlight on the Paytable tab while it's picked.")]
  [FormerlySerializedAs("PaytableHighlight")]
  [SerializeField] private GameObject paytableTabHighlight;
  [Tooltip("The Paytable tab content (its pages: PaytableManager).")]
  [FormerlySerializedAs("PaytablePanel")]
  [SerializeField] private GameObject paytableTabContent;
  [Tooltip("Shows the Controls tab.")]
  [FormerlySerializedAs("UIBtn")]
  [SerializeField] private Button controlsTabButton;
  [Tooltip("Highlight on the Controls tab while it's picked.")]
  [FormerlySerializedAs("UIHighlight")]
  [SerializeField] private GameObject controlsTabHighlight;
  [Tooltip("The Controls tab content.")]
  [FormerlySerializedAs("UIPanel")]
  [SerializeField] private GameObject controlsTabContent;

  [Header("Help Info Pages")]
  [Tooltip("Previous info page.")]
  [FormerlySerializedAs("HNavPrev")]
  [SerializeField] private Button infoPreviousButton;
  [Tooltip("Next info page.")]
  [FormerlySerializedAs("HNavNext")]
  [SerializeField] private Button infoNextButton;
  [Tooltip("Shows the info page number (\"2 / 8\").")]
  [FormerlySerializedAs("pageCount")]
  [SerializeField] private TMP_Text infoPageCounterText;
  [Tooltip("The info pages, in order.")]
  [FormerlySerializedAs("InfoPages")]
  [SerializeField] private List<GameObject> infoPages;

  [Header("Your Seat Marker")]
  [Tooltip("Right-panel buttons that hide the seat marker when clicked (target lock, torpedo, freeze, auto fish, ...).")]
  [SerializeField] private Button[] seatMarkerDismissButtons;

  [Header("Lifecycle")]
  [Tooltip("Talks to the web page / app that hosts the game.")]
  [SerializeField] private JSFunctCalls jsFunctCalls;
  [Tooltip("Mutes and unmutes the game sound.")]
  [SerializeField] private AudioController audioController;

  // Help tabs: each tab button with its highlight and content.
  private Dictionary<Button, (GameObject highlight, GameObject content)> helpTabs;
  private int infoPageIndex;
  private bool isMenuOpen;
  private bool isSoundOn = true;
  private bool hasQuit; // the player left (quit or disconnected popup): ignore later disconnects

  // Seat marker
  private SeatRig markedRig;
  private bool seatMarkerButtonsBound;

  private void Awake()
  {
    Instance = this;
    if (jsFunctCalls != null)
      jsFunctCalls.RegisterVisibilityListener(gameObject.name);
  }

  private void Start()
  {
    // Popups
    Bind(popupBackdropButton, CloseAllPopups);
    Bind(lowBalanceCloseButton, CloseAllPopups);
    Bind(disconnectedLeaveButton, QuitGame);
    Bind(quitConfirmButton, QuitGame);
    Bind(quitCancelButton, CloseAllPopups);

    // Left menu
    Bind(menuToggleButton, ToggleMenu);
    Bind(menuBackdropButton, ToggleMenu);
    Bind(helpButton, OpenHelpPopup);
    Bind(quitButton, OpenQuitPopup);
    Bind(soundOnButton, () => SetSound(false));
    Bind(soundOffButton, () => SetSound(true));
    if (menuPanel)
      menuPanel.anchoredPosition = new Vector2(menuClosedX, menuPanel.anchoredPosition.y);

    // Help popup
    Bind(helpCloseButton, CloseAllPopups);
    helpTabs = new Dictionary<Button, (GameObject, GameObject)>();
    AddHelpTab(featuresTabButton, featuresTabHighlight, featuresTabContent);
    AddHelpTab(paytableTabButton, paytableTabHighlight, paytableTabContent);
    AddHelpTab(controlsTabButton, controlsTabHighlight, controlsTabContent);
    SelectHelpTab(featuresTabButton);
    Bind(infoNextButton, () => ShowInfoPage(infoPageIndex + 1));
    Bind(infoPreviousButton, () => ShowInfoPage(infoPageIndex - 1));
    ShowInfoPage(0);
  }

  // Replaces the button's listeners with action.
  private static void Bind(Button button, UnityEngine.Events.UnityAction action)
  {
    if (button == null)
      return;
    button.onClick.RemoveAllListeners();
    button.onClick.AddListener(action);
  }

  #region Focus
  // Called from JS via SendMessage(<this GameObject's name>, 'OnFocusChanged', '1'|'0'). Must stay public.
  public void OnFocusChanged(string value)
  {
    bool focused = value == "1";
    GameLog.Info(LogCategory.Lifecycle, "Focus changed: " + (focused ? "focused" : "blurred"));
    audioController?.SetMuteAll(focused ? !isSoundOn : true);
    // A press held while the page loses focus may never get its release.
    if (!focused)
      InputManagerView.Instance?.CancelPointer();
    SocketIOManager.Instance?.HandleFocusChange(focused);
  }
  #endregion

  #region Popups
  // Closes every popup the player can close. The backdrop stays while the reconnecting or
  // disconnected popup is up (those are closed by the connection, not the player).
  private void CloseAllPopups()
  {
    if (!disconnectedPopup.activeInHierarchy && !reconnectingPopup.activeInHierarchy)
      popupBackdropButton.gameObject.SetActive(false);
    lowBalancePopup.SetActive(false);
    quitPopup.SetActive(false);
    helpPopup.SetActive(false);
  }

  private void OpenPopup(GameObject popup)
  {
    if (!popupBackdropButton || !popup)
      return;
    popupBackdropButton.gameObject.SetActive(true);
    popup.SetActive(true);
  }

  // A shot or freeze the balance can't cover. Stops auto fishing.
  internal void ShowLowBalancePopup()
  {
    AutoFishManager.Instance?.Stop();
    OpenPopup(lowBalancePopup);
  }

  // 3 missed pongs.
  internal void ShowReconnectingPopup()
  {
    AutoFishManager.Instance?.Stop();
    CloseAllPopups();
    OpenPopup(reconnectingPopup);
  }

  // Connection lost (socket closed, 15 missed pongs, or the page hidden too long).
  internal void ShowDisconnectedPopup()
  {
    if (hasQuit)
      return;
    AutoFishManager.Instance?.Stop();
    CloseAllPopups();
    OpenPopup(disconnectedPopup);
  }

  // The connection is back: drops the reconnecting or disconnected popup.
  internal void CloseConnectionPopups()
  {
    if (!popupBackdropButton.gameObject.activeInHierarchy)
      return;
    if (disconnectedPopup.activeInHierarchy)
    {
      disconnectedPopup.SetActive(false);
      popupBackdropButton.gameObject.SetActive(false);
    }
    else if (reconnectingPopup.activeInHierarchy)
    {
      reconnectingPopup.SetActive(false);
      popupBackdropButton.gameObject.SetActive(false);
    }
  }

  private void OpenQuitPopup()
  {
    ToggleMenu();
    OpenPopup(quitPopup);
  }

  private void QuitGame()
  {
    if (hasQuit)
      return;
    hasQuit = true;
    SocketIOManager.Instance.CloseGame();
  }
  #endregion

  #region Left menu
  private void ToggleMenu()
  {
    isMenuOpen = !isMenuOpen;
    if (isMenuOpen)
    {
      JackpotManager.Instance?.CloseTopPanel();
      menuPanel.DOAnchorPosX(menuOpenX, menuSlideSeconds).SetEase(Ease.OutCubic);
    }
    else
      menuPanel.DOAnchorPosX(menuClosedX, menuSlideSeconds).SetEase(Ease.InCubic);
    menuBackdropButton.gameObject.SetActive(isMenuOpen);
  }

  private void SetSound(bool soundOn)
  {
    isSoundOn = soundOn;
    GameLog.Info(LogCategory.UI, isSoundOn ? "🔊 Sound on" : "🔇 Sound off");
    audioController?.SetUserMute(!isSoundOn);
    if (soundOnButton) soundOnButton.gameObject.SetActive(isSoundOn);
    if (soundOffButton) soundOffButton.gameObject.SetActive(!isSoundOn);
  }
  #endregion

  #region Help popup
  private void OpenHelpPopup()
  {
    ToggleMenu();
    OpenPopup(helpPopup);
  }

  private void AddHelpTab(Button tabButton, GameObject highlight, GameObject content)
  {
    if (tabButton == null)
      return;
    helpTabs[tabButton] = (highlight, content);
    Bind(tabButton, () => SelectHelpTab(tabButton));
  }

  // Shows the picked tab's highlight and content, hides the others.
  private void SelectHelpTab(Button picked)
  {
    foreach (var tab in helpTabs)
    {
      bool isPicked = tab.Key == picked;
      if (tab.Value.highlight) tab.Value.highlight.SetActive(isPicked);
      if (tab.Value.content) tab.Value.content.SetActive(isPicked);
    }
  }

  // Out of range: stays on the current page.
  private void ShowInfoPage(int index)
  {
    if (infoPages == null || infoPages.Count == 0 || index < 0 || index >= infoPages.Count)
      return;
    infoPageIndex = index;
    for (int i = 0; i < infoPages.Count; i++)
      infoPages[i].SetActive(i == infoPageIndex);
    if (infoPageCounterText)
      infoPageCounterText.text = $"{infoPageIndex + 1} / {infoPages.Count}";
  }
  #endregion

  #region Your seat marker
  // "Your seat" marker: on every join the local rig shows a looping halo, a bobbing arrow and a
  // "Your Location" label (SeatRig.ShowSeatMarker). The first playfield press (InputManagerView) or a
  // click on one of the dismiss buttons (seatMarkerDismissButtons, plus the local rig's bet +/- added
  // in BetBalanceManager.BindGunPanel) hides it. The left menu, jackpot and hall switcher buttons
  // leave it up.
  internal void ShowSeatMarker(SeatRig rig)
  {
    BindSeatMarkerDismissButtons();
    if (markedRig != null && markedRig != rig)
      markedRig.HideSeatMarker();
    markedRig = rig;
    rig?.ShowSeatMarker();
  }

  internal void HideSeatMarker()
  {
    if (markedRig == null)
      return;
    markedRig.HideSeatMarker();
    markedRig = null;
  }

  // Adds to the buttons' own listeners. Bound on the first show (game:init), after every Start has
  // run, because some owners (e.g. AutoFishManager) RemoveAllListeners on their buttons in Start.
  private void BindSeatMarkerDismissButtons()
  {
    if (seatMarkerButtonsBound || seatMarkerDismissButtons == null)
      return;
    seatMarkerButtonsBound = true;
    foreach (var button in seatMarkerDismissButtons)
    {
      if (button)
        button.onClick.AddListener(HideSeatMarker);
    }
  }
  #endregion
}
