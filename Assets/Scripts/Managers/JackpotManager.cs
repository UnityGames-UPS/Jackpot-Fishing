using System;
using System.Collections;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The jackpot bar on the top of the screen (art pending): one view per tier (speed, lucky, prize)
// with its pool amount, a lock overlay while the bet is below the tier's minBet, and an info box
// ("Bet 0.6 Double") that slides down when the top panel opens.
// The tiers come from init (jackpotConfig); until then, or for a tier init leaves out, the
// Inspector fallbacks apply. The multiplied fallbacks are 0 on purpose: a missing row on screen
// shows that the backend didn't send the tier.
internal class JackpotManager : MonoBehaviour
{
  internal static JackpotManager Instance;

  [Serializable]
  internal class JackpotTierView
  {
    [Tooltip("speed, lucky or prize.")]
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
    [Tooltip("Row \"Bet X Quadruple\" (X = reMultipliedBet). Hidden if the tier has none (Prize only today).")]
    public TMP_Text reMultipliedText;
    [Tooltip("multipliedBet when init doesn't send jackpotTiers. 0 = no row.")]
    public float fallbackMultipliedBet;
    [Tooltip("multipliedFactor when init doesn't send jackpotTiers (2 = Double). 0 = no row.")]
    public float fallbackMultipliedFactor;
    [Tooltip("reMultipliedBet when init doesn't send jackpotTiers. 0 = no row.")]
    public float fallbackReMultipliedBet;
    [Tooltip("reMultipliedFactor when init doesn't send jackpotTiers (4 = Quadruple). 0 = no row.")]
    public float fallbackReMultipliedFactor;
  }

  [Header("Tiers")]
  [Tooltip("One entry per jackpot tier on the top bar. Tier id: speed, lucky or prize.")]
  [SerializeField] private JackpotTierView[] tiers =
  {
    new() { tierId = MLFGJackpotTierIds.Speed, fallbackMinBet = 0.2f },
    new() { tierId = MLFGJackpotTierIds.Lucky, fallbackMinBet = 0.8f },
    new() { tierId = MLFGJackpotTierIds.Prize, fallbackMinBet = 5f },
  };
  [Tooltip("Seconds a pool amount takes to roll to a new value.")]
  [SerializeField] private float poolRollSeconds = 0.6f;
  [Tooltip("Color of the bet number in the info box rows (\"Bet 0.6 Double\").")]
  [SerializeField] private Color betValueColor = new(1f, 0.882f, 0.302f); // #FFE14D
  [Tooltip("Size of the bet number in the info box rows, in % of the row's font size. 100 = same size.")]
  [SerializeField] private float betValueSizePercent = 120f;

  [Header("Top Panel")]
  [Tooltip("Opens and closes the top panel (the tiers' info boxes).")]
  [SerializeField] private Button topPanelButton;
  [Tooltip("Seconds to slide the top panel open.")]
  [SerializeField] private float topPanelOpenSeconds = 0.4f;
  [Tooltip("Seconds to slide the top panel closed.")]
  [SerializeField] private float topPanelCloseSeconds = 0.3f;
  [Tooltip("Closes the top panel by itself after this many seconds. 0 = stays open.")]
  [SerializeField] private float topPanelAutoCloseSeconds = 3f;

  // From init; null until the server sends it.
  internal MLFGJackpotConfig Config { get; private set; }

  private double[] poolShown;   // per tier: the amount on screen
  private Tween[] poolTweens;   // per tier: the running roll
  private float[] infoClosedY;  // per tier: the info box's Y in the scene (= closed)
  private bool isTopPanelOpen;
  private Tween topPanelTween;
  private Coroutine topPanelAutoClose;

  private void Awake()
  {
    Instance = this;
    // The scene holds the info boxes closed.
    if (tiers != null)
    {
      infoClosedY = new float[tiers.Length];
      for (int i = 0; i < tiers.Length; i++)
      {
        var tier = tiers[i];
        infoClosedY[i] = tier?.infoBox ? tier.infoBox.anchoredPosition.y : 0f;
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
    RefreshInfoRows(); // Inspector fallbacks until init sends the tiers
  }

  private void Start()
  {
    if (topPanelButton)
    {
      topPanelButton.onClick.RemoveAllListeners();
      topPanelButton.onClick.AddListener(() => SetTopPanelOpen(!isTopPanelOpen));
    }
  }

  // From game:init (or a JOIN_LEVEL ack). Either argument may be null.
  internal void ApplyInit(MLFGJackpotConfig config, MLFGJackpotPools pools)
  {
    Config = config;
    RefreshLocks();
    RefreshInfoRows();
    PaytableManager.Instance?.RefreshJackpotRules();
    if (pools != null)
      SetPools(pools, false);
  }

  // The view for tierId, or null.
  internal JackpotTierView FindTierView(string tierId) =>
    tiers == null ? null : Array.Find(tiers, t => t != null && t.tierId == tierId);

  // The tier's config from init, or null (then the Inspector fallbacks apply).
  private MLFGJackpotTier TierConfig(JackpotTierView tier) =>
    Config?.tiers != null && !string.IsNullOrEmpty(tier.tierId) &&
    Config.tiers.TryGetValue(tier.tierId, out var config) ? config : null;

  #region Locks and info rows
  // A tier is unlocked at bet >= its minBet. Every bet change and init.
  internal void RefreshLocks()
  {
    if (tiers == null)
      return;
    foreach (var tier in tiers)
    {
      if (tier == null || tier.lockedOverlay == null)
        continue;
      tier.lockedOverlay.SetActive(!IsUnlocked(tier));
    }
  }

  // Whether the current bet unlocks this tier (speed | lucky | prize). Unknown tier: false.
  internal bool IsTierUnlocked(string tierId)
  {
    var tier = FindTierView(tierId);
    return tier != null && IsUnlocked(tier);
  }

  private bool IsUnlocked(JackpotTierView tier)
  {
    bool enabled = Config?.enabled ?? true;
    float bet = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.CurrentBet : 0f;
    double minBet = TierConfig(tier)?.minBet ?? tier.fallbackMinBet;
    return enabled && bet >= minBet - 0.0001;
  }

  // Info box rows: "Bet 5 Unlock", "Bet 10 Double", "Bet 80 Quadruple". A row with no bet or
  // factor is hidden.
  private void RefreshInfoRows()
  {
    if (tiers == null)
      return;
    foreach (var tier in tiers)
    {
      if (tier == null)
        continue;
      var config = TierConfig(tier);
      SetInfoRow(tier.unlockText, config?.minBet ?? tier.fallbackMinBet, "Unlock");
      SetInfoRow(tier.multipliedText, config?.multipliedBet ?? (config != null ? 0 : tier.fallbackMultipliedBet),
        FactorLabel(config?.multipliedFactor ?? tier.fallbackMultipliedFactor));
      SetInfoRow(tier.reMultipliedText, config?.reMultipliedBet ?? (config != null ? 0 : tier.fallbackReMultipliedBet),
        FactorLabel(config?.reMultipliedFactor ?? tier.fallbackReMultipliedFactor));
    }
  }

  private void SetInfoRow(TMP_Text row, double bet, string label)
  {
    if (row == null)
      return;
    bool show = bet > 0 && !string.IsNullOrEmpty(label);
    row.gameObject.SetActive(show);
    if (!show)
      return;
    string color = ColorUtility.ToHtmlStringRGBA(betValueColor);
    string size = betValueSizePercent.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    row.text = $"Bet <color=#{color}><size={size}%>{bet:0.##}</size></color> {label}";
  }

  // 2 -> "Double", 4 -> "Quadruple", 2.5 -> "x2.5". Null (no row) for 0.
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
  #endregion

  #region Pools
  // Init snaps the amounts; game:jackpot_pools_update rolls them. Tiers missing from pools keep their text.
  internal void SetPools(MLFGJackpotPools pools, bool animate)
  {
    if (pools == null || tiers == null)
      return;
    if (poolShown == null || poolShown.Length != tiers.Length)
    {
      poolShown = new double[tiers.Length];
      poolTweens = new Tween[tiers.Length];
    }

    for (int i = 0; i < tiers.Length; i++)
    {
      var tier = tiers[i];
      double? target = tier != null ? pools.For(tier.tierId) : null;
      if (!target.HasValue || tier.poolText == null)
        continue;

      int index = i;
      poolTweens[index]?.Kill();
      if (!animate || poolRollSeconds <= 0f)
      {
        SetPoolText(index, target.Value);
        continue;
      }
      poolTweens[index] = DOTween.To(() => poolShown[index], v => SetPoolText(index, v), target.Value, poolRollSeconds)
        .SetEase(Ease.OutQuad);
    }
  }

  private void SetPoolText(int index, double value)
  {
    poolShown[index] = value;
    tiers[index].poolText.text = value.ToString("N2");
  }
  #endregion

  #region Top panel
  internal void CloseTopPanel() => SetTopPanelOpen(false);

  // Each tier's info box slides to its own open Y (Prize's differs) and fades with its CanvasGroup.
  // A new tap replaces the running slide and fade, so fast taps never stack tweens.
  private void SetTopPanelOpen(bool open)
  {
    if (tiers == null || infoClosedY == null || open == isTopPanelOpen)
      return;
    isTopPanelOpen = open;

    topPanelTween?.Kill();
    var slide = DOTween.Sequence();
    for (int i = 0; i < tiers.Length && i < infoClosedY.Length; i++)
    {
      var box = tiers[i]?.infoBox;
      if (!box)
        continue;
      slide.Join(open
        ? box.DOAnchorPosY(tiers[i].infoOpenY, topPanelOpenSeconds).SetEase(Ease.OutCubic)
        : box.DOAnchorPosY(infoClosedY[i], topPanelCloseSeconds).SetEase(Ease.InCubic));

      var fade = tiers[i].infoCanvasGroup;
      if (fade == null)
        continue;
      fade.blocksRaycasts = open;
      slide.Join(open
        ? fade.DOFade(1f, topPanelOpenSeconds).SetEase(Ease.OutCubic)
        : fade.DOFade(0f, topPanelCloseSeconds).SetEase(Ease.InCubic));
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
}
