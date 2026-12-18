using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

// The help popup's content: its close button, the three tabs (Special, Paytable, Controls), page
// flipping on the Special and Paytable tabs, and every payout / rule number on those two tabs.
// Opening the popup (left menu) and the shared popup backdrop stay in UIManager.
// The numbers are filled from init (gameData.fishes, weapons, halls, jackpotTiers). The texts are
// looked up by fish type, so the server's fish order doesn't matter. A fish or text missing from
// init keeps the text it has in the scene.
internal class PaytableManager : MonoBehaviour
{
  internal static PaytableManager Instance;

  [Header("Popup")]
  [Tooltip("Closes the help popup (and any other open popup).")]
  [SerializeField] private Button closeButton;

  [Header("Tabs")]
  [Tooltip("Shows the Special tab (shown when the game starts).")]
  [SerializeField] private Button specialTabButton;
  [Tooltip("Highlight on the Special tab button while it's picked.")]
  [SerializeField] private GameObject specialTabHighlight;
  [Tooltip("The Special tab content.")]
  [SerializeField] private GameObject specialTabContent;
  [Tooltip("Shows the Paytable tab.")]
  [SerializeField] private Button paytableTabButton;
  [Tooltip("Highlight on the Paytable tab button while it's picked.")]
  [SerializeField] private GameObject paytableTabHighlight;
  [Tooltip("The Paytable tab content.")]
  [SerializeField] private GameObject paytableTabContent;
  [Tooltip("Shows the Controls tab.")]
  [SerializeField] private Button controlsTabButton;
  [Tooltip("Highlight on the Controls tab button while it's picked.")]
  [SerializeField] private GameObject controlsTabHighlight;
  [Tooltip("The Controls tab content.")]
  [SerializeField] private GameObject controlsTabContent;

  [Header("Special Tab Pages")]
  [Tooltip("Previous Special page.")]
  [SerializeField] private Button specialPreviousButton;
  [Tooltip("Next Special page.")]
  [SerializeField] private Button specialNextButton;
  [Tooltip("Shows the Special page number (\"2 / 8\").")]
  [SerializeField] private TMP_Text specialPageCounterText;
  [Tooltip("The Special pages, in order.")]
  [SerializeField] private List<GameObject> specialPages;

  [Header("Paytable Tab Pages")]
  [Tooltip("Previous Paytable page.")]
  [FormerlySerializedAs("previousPageButton")]
  [SerializeField] private Button paytablePreviousButton;
  [Tooltip("Next Paytable page.")]
  [FormerlySerializedAs("nextPageButton")]
  [SerializeField] private Button paytableNextButton;
  [Tooltip("Shows the Paytable page number (\"2 / 9\").")]
  [FormerlySerializedAs("pageCounterText")]
  [SerializeField] private TMP_Text paytablePageCounterText;
  [Tooltip("The Paytable pages, in order.")]
  [FormerlySerializedAs("pages")]
  [SerializeField] private List<GameObject> paytablePages;

  [Header("Payout Texts")]
  [Tooltip("Payout text for each normal fish, in NormalPaytableFish order (\"2 X\").")]
  [SerializeField] private List<TMP_Text> normalFishPayoutTexts;
  [Tooltip("Payout text for each golden fish, in GoldenPaytableFish order (\"50 X\").")]
  [SerializeField] private List<TMP_Text> goldenFishPayoutTexts;
  [Tooltip("Paytable page: base and super win ranges for each special fish (\"20-30 X\\n100-150 X\").")]
  [SerializeField] private List<TMP_Text> specialFishPayoutTexts;
  [Tooltip("Special tab page: base range only for each special fish (\"20-30 X\").")]
  [SerializeField] private List<TMP_Text> specialFishBaseRangeTexts;
  [Tooltip("Paytable page subtitle: \"(Chance to have five times the Super Win)\".")]
  [SerializeField] private TMP_Text superWinSubtitle;
  [Tooltip("Payout text for each effect fish: Thunder Shark, Torpedo Crab, Sea Anemone (\"70, 90 X\").")]
  [SerializeField] private List<TMP_Text> effectFishPayoutTexts;
  [Tooltip("Payout text for King Squid and Golden Shark (\"60, 120, 180 X\"). Extra entries are ignored.")]
  [SerializeField] private List<TMP_Text> immortalFishPayoutTexts;
  [Tooltip("Treasure Bowl payout text: one line per hall.")]
  [SerializeField] private TMP_Text treasureBowlPayoutText;
  [Tooltip("Payout text for the jackpot fish (\"66x, 88x, 168x, Jackpots\").")]
  [SerializeField] private TMP_Text jackpotFishPayoutText;
  [Tooltip("Payout text for the jackpot dragon (\"160x, 240x, 320x, Jackpots\").")]
  [SerializeField] private TMP_Text jackpotDragonPayoutText;

  [Header("Special Tab Texts")]
  [Tooltip("Torpedo page paragraph (torpedo cost from init).")]
  [SerializeField] private TMP_Text torpedoInfoText;
  [Tooltip("Special Fish page paragraph (super win factor from init).")]
  [SerializeField] private TMP_Text specialInfoText;
  [Tooltip("Treasure Bowl page paragraph (small prize from init).")]
  [SerializeField] private TMP_Text treasureBowlInfoText;
  [Tooltip("Jackpot System page: the \"Rules for getting Jackpots\" paragraph (bets from init).")]
  [SerializeField] private TMP_Text jackpotRulesText;

  // Art order of each page. Must match the order the texts are wired in.
  private static readonly string[] NormalPaytableFish =
  {
    "flying_fish", "clownfish", "angelfish", "blowfish", "pufferfish", "sea_turtle", "jellyfish",
    "lobster", "hermit_crab", "octopus", "lanternfish", "manta_ray", "hammerhead_shark"
  };
  private static readonly string[] GoldenPaytableFish = { "golden_angelfish", "golden_clownfish", "golden_manta_ray" };
  private static readonly string[] SpecialPaytableFish = { "armored_fish", "anglerfish", "fortune_terrapin" };
  private static readonly string[] EffectPaytableFish = { "thunder_shark", "torpedo_crab", "sea_anemone" };
  private static readonly string[] ImmortalPaytableFish = { "king_squid", "golden_shark" };
  private const string TreasureBowlType = "treasure_bowl";
  private const string JackpotFishType = "jackpot_fish";
  private const string JackpotDragonType = "jackpot_dragon";
  // Jackpot rules page order (top to bottom).
  private static readonly string[] JackpotRulesOrder = { MLFGJackpotTierIds.Prize, MLFGJackpotTierIds.Lucky, MLFGJackpotTierIds.Speed };

  private const string HighlightColor = "yellow";
  private static readonly Regex FactorInLabel = new(@"(\d+(?:\.\d+)?)\s*x", RegexOptions.IgnoreCase);

  private readonly HashSet<string> warnedMissingTypes = new(); // fish types already warned about
  private int specialPageIndex;
  private int paytablePageIndex;

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    Bind(closeButton, () => UIManager.Instance?.CloseAllPopups());

    Bind(specialTabButton, () => SelectTab(specialTabButton));
    Bind(paytableTabButton, () => SelectTab(paytableTabButton));
    Bind(controlsTabButton, () => SelectTab(controlsTabButton));

    Bind(specialNextButton, () => ShowPage(specialPages, specialPageCounterText, ref specialPageIndex, specialPageIndex + 1));
    Bind(specialPreviousButton, () => ShowPage(specialPages, specialPageCounterText, ref specialPageIndex, specialPageIndex - 1));

    Bind(paytableNextButton, () => ShowPage(paytablePages, paytablePageCounterText, ref paytablePageIndex, paytablePageIndex + 1));
    Bind(paytablePreviousButton, () => ShowPage(paytablePages, paytablePageCounterText, ref paytablePageIndex, paytablePageIndex - 1));
    ShowFirstPage();
  }

  // Replaces the button's listeners with action.
  private static void Bind(Button button, UnityEngine.Events.UnityAction action)
  {
    if (button == null)
      return;
    button.onClick.RemoveAllListeners();
    button.onClick.AddListener(action);
  }

  #region Tabs and pages
  // Every time the popup opens (UIManager), and at startup: the Special tab, and page 1 of both
  // paged tabs.
  internal void ShowFirstPage()
  {
    SelectTab(specialTabButton);
    ShowPage(specialPages, specialPageCounterText, ref specialPageIndex, 0);
    ShowPage(paytablePages, paytablePageCounterText, ref paytablePageIndex, 0);
  }

  // Shows the picked tab's highlight and content, hides the other two.
  private void SelectTab(Button picked)
  {
    SetTabShown(specialTabHighlight, specialTabContent, picked == specialTabButton);
    SetTabShown(paytableTabHighlight, paytableTabContent, picked == paytableTabButton);
    SetTabShown(controlsTabHighlight, controlsTabContent, picked == controlsTabButton);
  }

  private static void SetTabShown(GameObject highlight, GameObject content, bool shown)
  {
    if (highlight) highlight.SetActive(shown);
    if (content) content.SetActive(shown);
  }

  // Shows pages[index] and hides the rest, for either tab. Out of range: stays on the current page.
  private static void ShowPage(List<GameObject> pages, TMP_Text counter, ref int currentIndex, int index)
  {
    if (pages == null || pages.Count == 0 || index < 0 || index >= pages.Count)
      return;
    currentIndex = index;
    for (int i = 0; i < pages.Count; i++)
      if (pages[i]) pages[i].SetActive(i == index);
    if (counter)
      counter.text = $"{index + 1} / {pages.Count}";
  }
  #endregion

  #region Payouts
  // From game:init / a JOIN_LEVEL ack. Jackpot rules are refreshed separately, from JackpotManager.ApplyInit.
  internal void ApplyPaytable(MLFGGameData gameData, Dictionary<string, MLFGHall> halls)
  {
    var fishes = new Dictionary<string, MLFGFishInfo>();
    if (gameData?.fishes != null)
      foreach (var fish in gameData.fishes)
        if (fish != null && !string.IsNullOrEmpty(fish.type))
          fishes[fish.type] = fish;

    if (fishes.Count == 0)
    {
      GameLog.Warn(LogCategory.UI, "Paytable: init has no gameData.fishes, keeping the scene texts");
      return;
    }

    FillList(normalFishPayoutTexts, NormalPaytableFish, fishes, f => $"{Num(TopMultiplier(f))} X");
    FillList(goldenFishPayoutTexts, GoldenPaytableFish, fishes, f => $"{Num(TopMultiplier(f))} X");
    FillList(specialFishPayoutTexts, SpecialPaytableFish, fishes, f =>
    {
      SplitCritical(f, out var baseRolls, out var superRolls);
      return superRolls.Count > 0 ? $"{Range(baseRolls)} X\n{Range(superRolls)} X" : $"{Range(baseRolls)} X";
    });
    FillList(specialFishBaseRangeTexts, SpecialPaytableFish, fishes, f =>
    {
      SplitCritical(f, out var baseRolls, out _);
      return $"{Range(baseRolls)} X";
    });
    FillList(effectFishPayoutTexts, EffectPaytableFish, fishes, f => $"{JoinNums(Sorted(f), ", ")} X");
    FillList(immortalFishPayoutTexts, ImmortalPaytableFish, fishes, f => $"{JoinNums(Sorted(f), ", ")} X");
    FillText(jackpotFishPayoutText, JackpotFishType, fishes, JackpotLine);
    FillText(jackpotDragonPayoutText, JackpotDragonType, fishes, JackpotLine);
    FillText(treasureBowlPayoutText, TreasureBowlType, fishes, f => TreasureBowlLines(f, halls));

    string superWin = SuperWinFactorWord(fishes);
    if (superWinSubtitle && superWin != null)
      superWinSubtitle.text = $"(Chance to have {superWin} times the Super Win)";
    if (specialInfoText && superWin != null)
      specialInfoText.text = "When special fish species appear on the scene, players can consecutively gain the base " +
        $"multiplier rate by shooting and have a chance to win {Hi($"{superWin} times the Super Win")}.";

    if (treasureBowlInfoText && fishes.TryGetValue(TreasureBowlType, out var bowl) && Sorted(bowl).Count > 0)
    {
      string critical = string.IsNullOrEmpty(bowl.criticalLabel) ? "Critical Hit Jackpot" : bowl.criticalLabel;
      treasureBowlInfoText.text = "When the Treasure Bowl appears on the scene, you have a chance to consecutively win " +
        $"the Small Prize ({Num(Sorted(bowl)[0])}x), or the {Hi(critical)} by shooting.";
    }

    if (torpedoInfoText && gameData.weapons != null && gameData.weapons.TryGetValue(MLFGWeaponIds.Torpedo, out var torpedo) &&
        torpedo != null && torpedo.cost > 0)
      torpedoInfoText.text = "Click on the Torpedo to switch to the Torpedo Artillery, and the torpedoes will be able to " +
        $"inflict {Hi("greater damage")} to the large fish, {Num(torpedo.cost)} times the current bet is deducted for each torpedo.";
  }

  private void FillList(List<TMP_Text> texts, string[] types, Dictionary<string, MLFGFishInfo> fishes,
    System.Func<MLFGFishInfo, string> format)
  {
    if (texts == null)
      return;
    for (int i = 0; i < texts.Count && i < types.Length; i++)
      FillText(texts[i], types[i], fishes, format);
  }

  private void FillText(TMP_Text text, string type, Dictionary<string, MLFGFishInfo> fishes,
    System.Func<MLFGFishInfo, string> format)
  {
    if (text == null)
      return;
    if (!fishes.TryGetValue(type, out var fish) || Sorted(fish).Count == 0)
    {
      if (warnedMissingTypes.Add(type))
        GameLog.Warn(LogCategory.UI, $"Paytable: init has no payout for '{type}', keeping the scene text");
      return;
    }
    text.text = format(fish);
  }

  // "66x, 88x, 168x, Jackpots"
  private static string JackpotLine(MLFGFishInfo fish) =>
    string.Join(", ", Sorted(fish).Select(m => $"{Num(m)}x")) + ", Jackpots";

  // "Joy Hall 3x / 168x, 666x\nRegal Hall 3x / 168x, 666x, 888x".
  // TODO(backend): init sends one multiplier list for every hall. Until it sends them per hall,
  // Joy Hall leaves out the top critical multiplier, as in the reference game.
  private static string TreasureBowlLines(MLFGFishInfo fish, Dictionary<string, MLFGHall> halls)
  {
    SplitCritical(fish, out var small, out var critical);
    string smallPart = string.Join(", ", small.Select(m => $"{Num(m)}x"));
    string Line(string hallId, string fallbackName, List<float> crits)
    {
      string name = halls != null && halls.TryGetValue(hallId, out var hall) && !string.IsNullOrEmpty(hall?.name)
        ? hall.name : fallbackName;
      string critPart = string.Join(", ", crits.Select(m => $"{Num(m)}x"));
      if (smallPart.Length == 0) return $"{name} {critPart}";
      return critPart.Length == 0 ? $"{name} {smallPart}" : $"{name} {smallPart} / {critPart}";
    }
    var joyCrits = critical.Count > 1 ? critical.Take(critical.Count - 1).ToList() : critical;
    return Line(MLFGHallIds.Joy, "Joy Hall", joyCrits) + "\n" + Line(MLFGHallIds.Regal, "Regal Hall", critical);
  }

  // The special fish super win factor as a word ("five"), from criticalLabel "Super Win (5x)",
  // else from the first special fish's super / base ratio. Null when neither is known.
  private static string SuperWinFactorWord(Dictionary<string, MLFGFishInfo> fishes)
  {
    foreach (string type in SpecialPaytableFish)
    {
      if (!fishes.TryGetValue(type, out var fish))
        continue;
      if (!string.IsNullOrEmpty(fish.criticalLabel))
      {
        var match = FactorInLabel.Match(fish.criticalLabel);
        if (match.Success && float.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float factor))
          return NumberWord(factor);
      }
      SplitCritical(fish, out var baseRolls, out var superRolls);
      if (baseRolls.Count > 0 && superRolls.Count > 0 && baseRolls[0] > 0)
        return NumberWord(superRolls[0] / baseRolls[0]);
    }
    return null;
  }

  private static string NumberWord(float value)
  {
    string[] words = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };
    int whole = Mathf.RoundToInt(value);
    return Mathf.Abs(value - whole) < 0.001f && whole >= 0 && whole < words.Length ? words[whole] : Num(value);
  }

  // Base rolls are below criticalThresholdMultiplier, critical rolls at or above it. Without a
  // threshold, the second half of the list is critical.
  private static void SplitCritical(MLFGFishInfo fish, out List<float> baseRolls, out List<float> criticalRolls)
  {
    var all = Sorted(fish);
    if (fish.criticalThresholdMultiplier is float threshold)
    {
      baseRolls = all.Where(m => m < threshold).ToList();
      criticalRolls = all.Where(m => m >= threshold).ToList();
    }
    else
    {
      int half = all.Count / 2;
      baseRolls = all.Take(all.Count - half).ToList();
      criticalRolls = all.Skip(all.Count - half).ToList();
    }
  }

  // All of a fish's payouts, ascending: multipliers[], else the single multiplier.
  private static List<float> Sorted(MLFGFishInfo fish)
  {
    if (fish.multipliers != null && fish.multipliers.Count > 0)
      return fish.multipliers.OrderBy(m => m).ToList();
    return fish.multiplier.HasValue ? new List<float> { fish.multiplier.Value } : new List<float>();
  }

  private static float TopMultiplier(MLFGFishInfo fish) => Sorted(fish).LastOrDefault();

  // "20-30", or "20" when every roll is the same.
  private static string Range(List<float> rolls)
  {
    if (rolls.Count == 0) return "";
    float min = rolls.Min(), max = rolls.Max();
    return Mathf.Approximately(min, max) ? Num(min) : $"{Num(min)}-{Num(max)}";
  }

  private static string JoinNums(List<float> values, string separator) => string.Join(separator, values.Select(m => Num(m)));
  #endregion

  #region Jackpot rules
  // "Rules for getting Jackpots :" paragraph, one entry per tier, from init's jackpotTiers (else the
  // top bar's Inspector fallbacks). Called from JackpotManager.ApplyInit.
  internal void RefreshJackpotRules()
  {
    if (jackpotRulesText == null)
      return;

    var jackpots = JackpotManager.Instance;
    var sb = new StringBuilder("Rules for getting Jackpots :");
    int number = 0;
    foreach (string tierId in JackpotRulesOrder)
    {
      var view = jackpots?.FindTierView(tierId);
      MLFGJackpotTier config = null;
      if (jackpots?.Config?.tiers != null)
        jackpots.Config.tiers.TryGetValue(tierId, out config);
      if (config == null && view == null)
        continue;

      double minBet = config?.minBet ?? view?.fallbackMinBet ?? 0;
      double multiplied = config != null ? config.multipliedBet ?? 0 : view.fallbackMultipliedBet;
      double reMultiplied = config != null ? config.reMultipliedBet ?? 0 : view.fallbackReMultipliedBet;
      string name = !string.IsNullOrEmpty(config?.name) ? config.name : DefaultTierName(tierId);

      sb.Append($"\n{++number}. {name}: Place a bet of {Hi($"more than {Num(minBet)}")}");
      if (reMultiplied > 0)
      {
        // Prize tier layout: each step on its own indented line.
        sb.Append('.');
        if (multiplied > 0)
          sb.Append($"\n\t\t{Hi($"more than {Num(multiplied)}")} for {Hi("multiplied")} Jackpots,");
        sb.Append($"\n\t\t{Hi($"more than {Num(reMultiplied)}")} for {Hi("re-multiplied")} Jackpots.");
      }
      else if (multiplied > 0)
        sb.Append($" and have a chance\n\t\tto win, {Hi($"more than {Num(multiplied)}")} for {Hi("multiplied")} Jackpots.");
      else
        sb.Append(" and have a chance to win.");
    }
    jackpotRulesText.text = sb.ToString();
  }

  private static string DefaultTierName(string tierId) => tierId switch
  {
    MLFGJackpotTierIds.Prize => "Prize Jackpot",
    MLFGJackpotTierIds.Lucky => "Lucky Jackpot",
    MLFGJackpotTierIds.Speed => "Speed Jackpot",
    _ => tierId
  };
  #endregion

  // Yellow words inside a white paragraph.
  private static string Hi(string text) => $"<color={HighlightColor}>{text}</color>";

  private static string Num(double value) => value.ToString("#,0.##", CultureInfo.InvariantCulture);
}
