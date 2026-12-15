using UnityEngine;

// Payout feedback on screen: floating refund / win text near our gun, the coin blast where a fish
// died, and the rainbow win popup for big fish.
internal class RewardEffectsManager : MonoBehaviour
{
  internal static RewardEffectsManager Instance;

  [Header("Floating Text")]
  [Tooltip("Pool for the floating win text (+amount). Its own prefab, not the refund one.")]
  [SerializeField] private WinTextPool winTextPool;
  [Tooltip("Where refund and win text show up.")]
  [SerializeField] private Transform floatingTextAnchor;
  [Tooltip("Each text starts a random 0..this distance right of the anchor, so stacked texts don't overlap.")]
  [SerializeField] private float floatingTextJitterX = 0.5f;
  [Tooltip("Each text starts a random 0..this distance above the anchor, so stacked texts don't overlap.")]
  [SerializeField] private float floatingTextJitterY = 0.5f;

  [Header("Rainbow Win")]
  [Tooltip("Pool for the rainbow win popup. Falls back to RainbowAnimationPool.Instance.")]
  [SerializeField] private RainbowAnimationPool rainbowWinPool;

  private void Awake()
  {
    Instance = this;
  }

  // A locked shot whose target was gone: the cost comes back.
  internal void PlayRefundText(float amount) => PlayFloatingText(amount, "", RefundTextPool.Instance);

  // e.g. "+500" (jackpot wheel / jackpot win). Placeholder until the win art.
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
    if (amount <= 0f || floatingTextAnchor == null || pool == null)
      return;

    var popup = pool.GetFromPool();
    if (popup == null)
      return;

    var jitter = new Vector3(Random.Range(0f, floatingTextJitterX), Random.Range(0f, floatingTextJitterY), 0f);
    popup.Play(floatingTextAnchor.position + jitter, amount, prefix, pool);
  }

  // Coins bursting from the fish's middle, for the fish types FishManager.PlaysCoinBlast picks.
  internal void PlayCoinBlast(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return;
    var fishManager = FishManager.Instance;
    if (fishManager == null || !fishManager.PlaysCoinBlast(fish.data) || CoinBlastAnimPool.Instance == null)
      return;

    var coinBlast = CoinBlastAnimPool.Instance.GetFromPool();
    coinBlast.transform.SetPositionAndRotation(fish.ColliderMidPoint, Quaternion.identity);
    float scale = fishManager.GetCoinBlastScale(fish.data.fishType);
    coinBlast.transform.localScale = Vector3.one * (scale > 0f ? scale : 1f);
  }

  // Which fish show it: FishManager.PlaysRainbowWin. force = show it for any fish (editor mock).
  internal void PlayRainbowWin(BaseFish fish, FishData fishData, float winAmount, bool force = false)
  {
    if (fish == null || fishData == null || winAmount <= 0)
      return;
    if (!force && (FishManager.Instance == null || !FishManager.Instance.PlaysRainbowWin(fishData)))
      return;

    PlayRainbowWinAt(fish.ColliderMidPoint, fishData, winAmount);
  }

  // The rainbow win popup for a fish that may be gone (jackpot wheel). fishPoint: where it was.
  internal void PlayRainbowWinAt(Vector3 fishPoint, FishData fishData, float winAmount)
  {
    if (fishData == null || winAmount <= 0)
      return;

    var pool = rainbowWinPool != null ? rainbowWinPool : RainbowAnimationPool.Instance;
    if (pool == null)
    {
      GameLog.Error(LogCategory.UI, "RainbowAnimationPool not found");
      return;
    }

    var popup = pool.GetFromPool();
    if (popup == null)
      return;

    // TODO(art): pick a popup variant per reward label (e.g. Super Win, Critical Hit Jackpot) once that art exists.
    RectTransform area = GunManager.Instance?.LocalRig?.winPopupArea;
    popup.Play(fishPoint, fishData, winAmount, area);
  }
}
