using DG.Tweening;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

// Generic screen UI: popups (low balance, quit, reconnecting, disconnected, help open/close), the left
// menu, the "your seat" marker and the page focus bridge. Gameplay UI has its own managers.
internal class UIManager : MonoBehaviour
{
  internal static UIManager Instance;

  [Header("Popups")]
  [Tooltip("Dark full-screen backdrop behind every popup. Tap it to close the open popup.")]
  [FormerlySerializedAs("PopupPanelBGButton")]
  [SerializeField] private Button popupBackdropButton;
  [Tooltip("The help popup. Its content (tabs, pages, texts) is PaytableManager.")]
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

  [Header("Your Seat Marker")]
  [Tooltip("Right-panel buttons that hide the seat marker when clicked (target lock, torpedo, freeze, auto fish, ...).")]
  [SerializeField] private Button[] seatMarkerDismissButtons;

  [Header("Lifecycle")]
  [Tooltip("Talks to the web page / app that hosts the game.")]
  [SerializeField] private JSFunctCalls jsFunctCalls;
  [Tooltip("Mutes and unmutes the game sound.")]
  [SerializeField] private AudioController audioController;

  private bool isMenuOpen;
  private bool isSoundOn = true;
  private bool hasQuit; // the player left (quit or disconnected popup): ignore later disconnects
  private float lowBalanceClosedAt = float.NegativeInfinity; // Time.unscaledTime

  // Seat marker
  private SeatRig markedRig;
  private bool seatMarkerButtonsBound;

  // When the low balance popup was last closed (Time.unscaledTime). Refusals of shots sent
  // before it don't reopen it.
  internal float LowBalanceClosedAt => lowBalanceClosedAt;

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
  // Closes every popup the player can close (also the help popup's close button, PaytableManager).
  // The backdrop stays while the reconnecting or disconnected popup is up (those are closed by the
  // connection, not the player).
  internal void CloseAllPopups()
  {
    if (!disconnectedPopup.activeInHierarchy && !reconnectingPopup.activeInHierarchy)
      popupBackdropButton.gameObject.SetActive(false);
    if (lowBalancePopup.activeSelf)
      lowBalanceClosedAt = Time.unscaledTime;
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

  internal void CloseMenu()
  {
    if (isMenuOpen)
      ToggleMenu();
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
  // The left menu's Help button. What's inside the popup (tabs, pages, texts) is PaytableManager.
  private void OpenHelpPopup()
  {
    ToggleMenu();
    PaytableManager.Instance?.ShowFirstPage(); // always opens on the Special tab, page 1
    OpenPopup(helpPopup);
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
