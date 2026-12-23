using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Our bet and balance on our seat's gun panel. The bet is an index into SocketIOManager.bets (no
// wrap-around; every change goes through SetBetIndex). The balance is only ever the server's last value.
internal class BetBalanceManager : MonoBehaviour
{
  internal static BetBalanceManager Instance;

  [Header("Gun Panel (replaced by our seat's own on every init)")]
  [Tooltip("Shows our balance. Replaced by the local seat rig's text in BindGunPanel.")]
  [SerializeField] private TMP_Text balanceText;
  [Tooltip("Shows our bet. Replaced by the local seat rig's text in BindGunPanel.")]
  [SerializeField] private TMP_Text betText;
  [Tooltip("Raises the bet. Replaced by the local seat rig's button in BindGunPanel.")]
  [SerializeField] private Button raiseBetButton;
  [Tooltip("Lowers the bet. Replaced by the local seat rig's button in BindGunPanel.")]
  [SerializeField] private Button lowerBetButton;

  private const float BalanceRollSeconds = 0.1f;

  // Index into SocketIOManager.bets.
  internal int BetIndex { get; private set; }
  // The bet amount at BetIndex.
  internal float CurrentBet { get; private set; }
  // The last balance the server sent.
  internal double Balance => serverBalance;

  private double serverBalance;
  private double shownBalance; // what the balance text shows (rolls to serverBalance)
  private Tween balanceRollTween;

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    BindBetButtons(addSeatMarkerDismiss: false);
  }

  // The local player's seat rig owns the gun panel: rebind to it on every init.
  internal void BindGunPanel(SeatRig rig)
  {
    if (rig == null)
      return;

    if (rig.plusBetButton) raiseBetButton = rig.plusBetButton;
    if (rig.minusBetButton) lowerBetButton = rig.minusBetButton;
    if (rig.betText) betText = rig.betText;
    if (rig.balanceText) balanceText = rig.balanceText;

    // The local rig's bet buttons also dismiss the seat marker (like UIManager.seatMarkerDismissButtons).
    // Bound here because the rig is only known at runtime and can change on every init.
    BindBetButtons(addSeatMarkerDismiss: true);
    RefreshBetText();
    RefreshBetButtons();
    SnapBalanceText();
  }

  private void BindBetButtons(bool addSeatMarkerDismiss)
  {
    if (raiseBetButton)
    {
      raiseBetButton.onClick.RemoveAllListeners();
      raiseBetButton.onClick.AddListener(() => StepBet(true));
      if (addSeatMarkerDismiss)
        raiseBetButton.onClick.AddListener(() => UIManager.Instance?.HideSeatMarker());
    }
    if (lowerBetButton)
    {
      lowerBetButton.onClick.RemoveAllListeners();
      lowerBetButton.onClick.AddListener(() => StepBet(false));
      if (addSeatMarkerDismiss)
        lowerBetButton.onClick.AddListener(() => UIManager.Instance?.HideSeatMarker());
    }
  }

  #region Bet
  // Every init: each hall has its own bet list, so the index from the last room may not exist.
  internal void ResetBet() => SetBetIndex(0);

  // raise: one bet up, else one bet down. Stops at either end.
  private void StepBet(bool raise)
  {
    int betCount = SocketIOManager.Instance?.bets?.Count ?? 0;
    int next = Mathf.Clamp(BetIndex + (raise ? 1 : -1), 0, Mathf.Max(0, betCount - 1));
    if (next == BetIndex)
      return;
    SetBetIndex(next);
  }

  // Every change of the local bet goes through here, including the reset on each init.
  private void SetBetIndex(int betIndex)
  {
    BetIndex = betIndex;
    RefreshBetText();
    RefreshBetButtons();
    GunModeManager.Instance?.RefreshTorpedoCost();
    JackpotManager.Instance?.RefreshLocks();
    GunManager.Instance?.ApplyLocalBet(betIndex);
    SocketIOManager.Instance?.RequestEnergyState(betIndex);
  }

  private void RefreshBetText()
  {
    var bets = SocketIOManager.Instance?.bets;
    CurrentBet = bets != null && BetIndex < bets.Count ? bets[BetIndex] : 0f;
    if (betText) betText.text = CurrentBet.ToString("N2");
  }

  // + is off on the last bet, - on the first.
  private void RefreshBetButtons()
  {
    int betCount = SocketIOManager.Instance?.bets?.Count ?? 0;
    if (raiseBetButton) raiseBetButton.interactable = BetIndex < betCount - 1;
    if (lowerBetButton) lowerBetButton.interactable = BetIndex > 0;
  }
  #endregion

  #region Balance
  // game:init / JOIN_LEVEL ack: snap, no roll.
  internal void ResetBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"Init balance {balance:N2}");
    serverBalance = balance;
    SnapBalanceText();
  }

  // FIRE ack, SHOOT ack, own shot_result, and the freeze / boost / jackpot results: rolls to it.
  internal void ApplyServerBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"Server balance {balance:N2}");
    serverBalance = balance;
    RollBalanceText(serverBalance);
  }

  // balance:sync: an outside correction, so snap (no roll) and re-check the fire gate.
  internal void SyncBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"balance:sync {balance:N2}");
    serverBalance = balance;
    SnapBalanceText();
    if (!HasBalanceForShot())
    {
      GunManager.Instance?.StopLocalFire();
      UIManager.Instance?.ShowLowBalancePopup();
    }
  }

  // Fire gate for every gun: shows the low balance popup when short. Call it once per shot or
  // player action, never from a per-frame retry, or the popup reopens as soon as it's closed.
  // The server makes the final call and sends the new balance in the FIRE ack (SHOOT for the laser).
  internal bool CanAffordShot()
  {
    if (HasBalanceForShot())
      return true;

    GameLog.Info(LogCategory.Balance, $"Can't afford shot {GunModeManager.Instance?.ShotCost ?? 0f:N2} (balance {serverBalance:N2})");
    UIManager.Instance?.ShowLowBalancePopup();
    return false;
  }

  // The same check without the popup (aiming, every frame).
  internal bool HasBalanceForShot() => serverBalance >= (GunModeManager.Instance?.ShotCost ?? 0f);

  // Gate for anything else that costs coins (freeze). Shows the low balance popup when short.
  internal bool CanAfford(float cost, string what)
  {
    if (serverBalance >= cost)
      return true;

    GameLog.Info(LogCategory.Balance, $"Can't afford {what} {cost:N2} (balance {serverBalance:N2})");
    UIManager.Instance?.ShowLowBalancePopup();
    return false;
  }

  // A FIRE (or laser SHOOT) the server turned down; sentAt is Time.unscaledTime when it went out.
  // Shots go out ahead of their acks, so refusals of shots sent before the player closed the
  // popup are ignored: they'd reopen it, or drop a lock made since at a lower bet.
  internal void OnFireRejected(string message, float sentAt)
  {
    if (string.IsNullOrEmpty(message) || !message.Contains("Insufficient balance"))
      return;
    if (UIManager.Instance != null && sentAt < UIManager.Instance.LowBalanceClosedAt)
      return;
    GunManager.Instance?.StopLocalFire();
    UIManager.Instance?.ShowLowBalancePopup();
  }

  // Rolled as a 0-1 blend of doubles: a float balance loses its cents above about a million.
  private void RollBalanceText(double target)
  {
    if (shownBalance == target)
      return;
    balanceRollTween?.Kill();
    double from = shownBalance;
    balanceRollTween = DOVirtual.Float(0f, 1f, BalanceRollSeconds, t => SetBalanceText(t >= 1f ? target : from + (target - from) * t));
  }

  private void SnapBalanceText()
  {
    balanceRollTween?.Kill();
    SetBalanceText(serverBalance);
  }

  private void SetBalanceText(double value)
  {
    shownBalance = value;
    if (balanceText) balanceText.text = value.ToString("N2");
  }
  #endregion
}
