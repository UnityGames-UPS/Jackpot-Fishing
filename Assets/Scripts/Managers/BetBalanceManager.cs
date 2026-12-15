using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The local player's bet and balance, shown on our seat's gun panel.
//   Bet: an index into the hall's bet list (SocketIOManager.bets). It never loops: + stops at the
//        last bet, - at the first. Every change goes through SetBetIndex, which tells everything
//        that depends on the bet (gun art, torpedo cost, jackpot locks, energy charge).
//   Balance: always the last value the server sent (init, acks, own shot_result, balance:sync,
//        freeze / boost / wheel results). Never calculated here.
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
  private float shownBalance; // what the balance text shows (rolls to serverBalance)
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
    RollBalanceText((float)serverBalance);
  }

  // balance:sync: an outside correction, so snap (no roll) and re-check the fire gate.
  internal void SyncBalance(double balance)
  {
    GameLog.Info(LogCategory.Balance, $"balance:sync {balance:N2}");
    serverBalance = balance;
    SnapBalanceText();
    if (serverBalance < (GunModeManager.Instance?.ShotCost ?? 0f))
      UIManager.Instance?.ShowLowBalancePopup();
  }

  // Fire gate for every gun. The server makes the final call and sends the new balance in the
  // FIRE ack (or SHOOT ack for the laser).
  internal bool CanAffordShot()
  {
    float cost = GunModeManager.Instance?.ShotCost ?? 0f;
    if (serverBalance >= cost)
      return true;

    GameLog.Info(LogCategory.Balance, $"Can't afford shot {cost:N2} (balance {serverBalance:N2})");
    UIManager.Instance?.ShowLowBalancePopup();
    return false;
  }

  // Gate for anything else that costs coins (freeze). Shows the low balance popup when short.
  internal bool CanAfford(float cost, string what)
  {
    if (serverBalance >= cost)
      return true;

    GameLog.Info(LogCategory.Balance, $"Can't afford {what} {cost:N2} (balance {serverBalance:N2})");
    UIManager.Instance?.ShowLowBalancePopup();
    return false;
  }

  // A FIRE (or laser SHOOT) the server turned down.
  internal void OnFireRejected(string message)
  {
    if (!string.IsNullOrEmpty(message) && message.Contains("Insufficient balance"))
      UIManager.Instance?.ShowLowBalancePopup();
  }

  private void RollBalanceText(float target)
  {
    if (Mathf.Approximately(shownBalance, target))
      return;
    balanceRollTween?.Kill();
    balanceRollTween = DOTween.To(() => shownBalance, SetBalanceText, target, BalanceRollSeconds);
  }

  private void SnapBalanceText()
  {
    balanceRollTween?.Kill();
    SetBalanceText((float)serverBalance);
  }

  private void SetBalanceText(float value)
  {
    shownBalance = value;
    if (balanceText) balanceText.text = value.ToString("N2");
  }
  #endregion
}
