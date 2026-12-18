using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Which of our guns is out.
internal enum GunMode
{
  Normal,  // SimpleGun: bouncing bullets
  Laser,   // LazerGun: Target lock on, torpedo off
  Torpedo  // TorpedoGun: torpedo on (with or without Target lock)
}

// The right panel's Target lock and Torpedo toggles, and the gun they pick:
//   neither on -> normal gun, Target only -> laser, Torpedo (with or without Target) -> torpedo.
// Also the shot cost of the active gun, and the dimming of fish a torpedo can't target.
internal class GunModeManager : MonoBehaviour
{
  internal static GunModeManager Instance;

  [Header("Target Lock")]
  [Tooltip("Turns Target lock on or off (laser gun).")]
  [SerializeField] private Button targetLockButton;
  [Tooltip("Glow shown while Target lock is on.")]
  [SerializeField] private GameObject targetLockGlow;

  [Header("Torpedo")]
  [Tooltip("Turns the torpedo gun on or off.")]
  [SerializeField] private Button torpedoButton;
  [Tooltip("Glow shown while the torpedo gun is on.")]
  [SerializeField] private GameObject torpedoGlow;
  [Tooltip("\"Torpedo\" label, shown while the torpedo gun is off.")]
  [SerializeField] private GameObject torpedoOffLabel;
  [Tooltip("Torpedo cost box, shown while the torpedo gun is on.")]
  [SerializeField] private GameObject torpedoCostBox;
  [Tooltip("Shows the cost of one torpedo at the current bet.")]
  [SerializeField] private TMP_Text torpedoCostText;

  // Alpha of a fish the torpedo can't target, while the torpedo gun is out.
  private const float IneligibleFishAlpha = 0.25f;

  internal GunMode ActiveMode { get; private set; } = GunMode.Normal;
  internal bool IsTargetLockOn { get; private set; }
  internal bool IsTorpedoOn { get; private set; }

  // Cost of one shot of the active gun at the current bet (bet x the weapon's cost multiplier).
  internal float ShotCost
  {
    get
    {
      var socket = SocketIOManager.Instance;
      if (socket == null || socket.GunCosts == null)
        return 0f;
      float bet = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.CurrentBet : 0f;
      return ActiveMode switch
      {
        GunMode.Normal => bet * socket.GunCosts[0],
        GunMode.Torpedo => bet * socket.GunCosts[1],
        GunMode.Laser => bet * socket.GunCosts[2],
        _ => 0f
      };
    }
  }

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    if (targetLockButton)
    {
      targetLockButton.onClick.RemoveAllListeners();
      targetLockButton.onClick.AddListener(() => OnClickGunButton(torpedoButtonClicked: false));
    }
    if (torpedoButton)
    {
      torpedoButton.onClick.RemoveAllListeners();
      torpedoButton.onClick.AddListener(() => OnClickGunButton(torpedoButtonClicked: true));
    }
  }

  private void OnClickGunButton(bool torpedoButtonClicked)
  {
    // During auto fishing the buttons steer the run instead (AutoFishManager.OnGunButton).
    var auto = AutoFishManager.Instance;
    if (auto != null && auto.IsRunning)
    {
      auto.OnGunButton(torpedoButtonClicked);
      return;
    }

    if (torpedoButtonClicked)
      SetGunMode(IsTargetLockOn, !IsTorpedoOn);
    else
      SetGunMode(!IsTargetLockOn, IsTorpedoOn);
  }

  // Sets the Target / Torpedo toggles and switches to the matching gun.
  // Also used by auto fishing to pick its gun and to restore the player's afterwards.
  internal void SetGunMode(bool targetLock, bool torpedo)
  {
    GunMode previousMode = ActiveMode;
    bool clearedLock = false;

    if (IsTargetLockOn && !targetLock)
    {
      ClearCurrentGunLock();
      clearedLock = true;
    }

    IsTargetLockOn = targetLock;
    IsTorpedoOn = torpedo;

    // Auto fishing runs the laser in lock mode, but the Target glow stays off: it's not the player's lock.
    bool autoRunning = AutoFishManager.Instance != null && AutoFishManager.Instance.IsRunning;
    if (targetLockGlow) targetLockGlow.SetActive(IsTargetLockOn && !autoRunning);
    if (torpedoGlow) torpedoGlow.SetActive(IsTorpedoOn);
    if (torpedoOffLabel) torpedoOffLabel.SetActive(!IsTorpedoOn);
    if (torpedoCostBox) torpedoCostBox.SetActive(IsTorpedoOn);

    ActiveMode = IsTorpedoOn ? GunMode.Torpedo : IsTargetLockOn ? GunMode.Laser : GunMode.Normal;
    RefreshTorpedoFishDimming();

    if (previousMode != ActiveMode && !clearedLock)
      ClearCurrentGunLock();

    if (GunManager.Instance == null)
      return;
    switch (ActiveMode)
    {
      case GunMode.Torpedo: GunManager.Instance.SwitchGun<TorpedoGun>(); break;
      case GunMode.Laser: GunManager.Instance.SwitchGun<LazerGun>(); break;
      default: GunManager.Instance.SwitchGun<SimpleGun>(); break;
    }
  }

  // A new local rig (init) starts on its normal gun: put it back on the panel's gun.
  internal void ReapplyGunMode() => SetGunMode(IsTargetLockOn, IsTorpedoOn);

  // Every bet change.
  internal void RefreshTorpedoCost()
  {
    if (torpedoCostText == null)
      return;
    var socket = SocketIOManager.Instance;
    float bet = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.CurrentBet : 0f;
    float cost = socket != null && socket.GunCosts != null ? bet * socket.GunCosts[1] : 0f;
    torpedoCostText.text = cost.ToString();
  }

  private void ClearCurrentGunLock()
  {
    var gun = GunManager.Instance != null ? GunManager.Instance.currentGun : null;
    if (gun is TorpedoGun torpedoGun)
      torpedoGun.DisableTargetLock();
    else if (gun is LazerGun lazerGun)
      lazerGun.DisableTargetLock();
  }

  #region Torpedo targets
  // While the torpedo gun is out, fish it can't target are dimmed. A fish mid-death stays at full alpha.
  internal void RefreshTorpedoFishDimming()
  {
    if (FishManager.Instance == null)
      return;
    bool torpedoOut = ActiveMode == GunMode.Torpedo;
    var fishes = FishManager.Instance.GetActiveFishes();
    for (int f = 0; f < fishes.Count; f++)
    {
      BaseFish fish = fishes[f];
      if (fish == null || fish.data == null)
        continue;
      if (fish.PendingVisualDeath)
      {
        fish.SetAlpha(1f);
        continue;
      }
      fish.SetAlpha(torpedoOut && !IsValidTorpedoTarget(fish) ? IneligibleFishAlpha : 1f);
    }
  }

  // The alpha a fish should rest at right now (BaseFish uses it on spawn and after hit tints).
  internal float RestAlphaFor(BaseFish fish) =>
    ActiveMode == GunMode.Torpedo && !IsValidTorpedoTarget(fish) ? IneligibleFishAlpha : 1f;

  // Server-driven: weapons.torpedo.ineligibleFishes from init.
  internal bool IsValidTorpedoTarget(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return false;
    var ineligible = SocketIOManager.Instance != null ? SocketIOManager.Instance.TorpedoIneligibleFishes : null;
    return ineligible == null || !ineligible.Contains(fish.data.variant);
  }
  #endregion
}
