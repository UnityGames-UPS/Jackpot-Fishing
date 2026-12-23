using System.Collections;
using UnityEngine;

// Payout feedback on screen, ours and opponents': refund text, win text (on the dead fish and at the gun rig), the
// coin blast where a fish died, and the rainbow win popup for big fish.
internal class RewardEffectsManager : MonoBehaviour
{
  private const float DefaultFishWinTextSize = 100f;

  internal static RewardEffectsManager Instance;

  [Header("Win Text")]
  [Tooltip("Pool for the win text (+amount), on the fish and at the gun. Falls back to WinTextPool.Instance.")]
  [SerializeField] private WinTextPool winTextPool;
  [Tooltip("The fish's win text shows at a random spot up to this far from where it died (playfield px, each way).")]
  [SerializeField] private Vector2 fishWinTextRange = new Vector2(100f, 100f);
  [Tooltip("Font size of the win text at the gun.")]
  [SerializeField] private float gunWinTextSize = 75f;

  [Header("Floating Text")]
  [Tooltip("Each text starts a random 0..this far right of the anchor (world units), so stacked texts don't overlap.")]
  [SerializeField] private float floatingTextJitterX = 0.5f;
  [Tooltip("Each text starts a random 0..this far above the anchor (world units), so stacked texts don't overlap.")]
  [SerializeField] private float floatingTextJitterY = 0.5f;

  [Header("Rainbow Win")]
  [Tooltip("Pool for the rainbow win popup. Falls back to RainbowAnimationPool.Instance.")]
  [SerializeField] private RainbowAnimationPool rainbowWinPool;

  private void Awake()
  {
    Instance = this;
  }

  private WinTextPool WinPool => winTextPool != null ? winTextPool : WinTextPool.Instance;

  // A locked shot whose target was gone: the cost comes back.
  internal void PlayRefundText(float amount)
  {
    if (amount <= 0f || RefundTextPool.Instance == null)
      return;
    Transform anchor = GunTextAnchor(GunManager.Instance?.LocalRig, $"Refund text {amount:0.##}");
    if (anchor == null)
      return;
    var popup = RefundTextPool.Instance.GetFromPool();
    if (popup != null)
      popup.Play(anchor.position + Jitter(), amount);
    AudioController.Instance?.Play(Sfx.Refund);
  }

  // Win text where a fish died, at a random spot within fishWinTextRange, sized per fish.
  internal void PlayFishWinText(Vector3 fishPoint, FishData data, float amount, bool opponent = false)
  {
    if (amount <= 0f)
      return;
    var popup = GetWinPopup(amount);
    if (popup == null)
      return;

    float size = FishManager.Instance != null ? FishManager.Instance.GetWinTextSize(data) : DefaultFishWinTextSize;
    var offset = new Vector2(
      Random.Range(-fishWinTextRange.x, fishWinTextRange.x),
      Random.Range(-fishWinTextRange.y, fishWinTextRange.y));
    popup.PlayOnFish(fishPoint, offset, amount, size, GunManager.OpponentAlpha(opponent));
  }

  // Win text at our own gun (jackpot wins, the wheel).
  internal void PlayGunWinText(float amount) => PlayGunWinText(amount, GunManager.Instance?.LocalRig);

  // Win text at the winner's gun rig (SeatRig.winTextAnchor). For a fish payout, CoinArrivalGroup
  // calls it once that payout's star coins have landed. No rig (the winner left): nothing.
  internal void PlayGunWinText(float amount, SeatRig rig)
  {
    if (amount <= 0f || rig == null)
      return;

    Transform anchor = GunTextAnchor(rig, $"Gun win text +{amount:0.##}");
    if (anchor == null)
      return;

    var popup = GetWinPopup(amount);
    if (popup != null)
      popup.PlayAtGun(anchor.position + Jitter(), amount, gunWinTextSize, GunManager.OpponentAlpha(!rig.IsLocal));
    if (rig.IsLocal)
      AudioController.Instance?.Play(Sfx.CoinLand);
  }

  internal void RunAfterRealtime(float seconds, System.Action action) => StartCoroutine(RunAfterRealtimeRoutine(seconds, action));

  private IEnumerator RunAfterRealtimeRoutine(float seconds, System.Action action)
  {
    yield return new WaitForSecondsRealtime(seconds);
    action?.Invoke();
  }

  // Where refund and gun win text start: the seat's SeatRig.winTextAnchor.
  private Transform GunTextAnchor(SeatRig rig, string what)
  {
    Transform anchor = rig != null ? rig.winTextAnchor : null;
    if (anchor == null)
      GameLog.Warn(LogCategory.UI, $"{what} not shown: no seat, or it has no Win Text Anchor");
    return anchor;
  }

  private WinTextPopup GetWinPopup(float amount)
  {
    var pool = WinPool;
    if (pool == null)
    {
      GameLog.Warn(LogCategory.UI, $"Win text +{amount:0.##} not shown: no WinTextPool");
      return null;
    }
    return pool.GetFromPool();
  }

  private Vector3 Jitter() =>
    Playfield.Upright * new Vector3(Random.Range(0f, floatingTextJitterX), Random.Range(0f, floatingTextJitterY), 0f);

  // Coins bursting from the fish's middle, for the fish types FishManager.PlaysCoinBlast picks.
  internal void PlayCoinBlast(BaseFish fish, bool opponent = false)
  {
    if (fish == null || fish.data == null)
      return;
    var fishManager = FishManager.Instance;
    if (fishManager == null || !fishManager.PlaysCoinBlast(fish.data) || CoinBlastAnimPool.Instance == null)
      return;

    var coinBlast = CoinBlastAnimPool.Instance.GetFromPool();
    coinBlast.transform.SetPositionAndRotation(fish.HitMidPoint, Playfield.Upright);
    coinBlast.SetAlpha(GunManager.OpponentAlpha(opponent));
    float scale = fishManager.GetCoinBlastScale(fish.data.fishType);
    coinBlast.transform.localScale = Vector3.one * (scale > 0f ? scale : 1f);
  }

  // Every paid fish shows it; FishManager.ShowsFishInRainbowWin decides whether its art does.
  // winner: the popup shows in that rig's area, at full opacity for opponents too.
  internal void PlayRainbowWin(BaseFish fish, FishData fishData, float winAmount, SeatRig winner)
  {
    if (fish == null || fishData == null || winAmount <= 0 || winner == null)
      return;

    PlayRainbowWinAt(fish.HitMidPoint, fishData, winAmount, winner);
  }

  // The rainbow win popup for a fish that may be gone (jackpot wheel). fishPoint: where it was. No winner = us.
  internal void PlayRainbowWinAt(Vector3 fishPoint, FishData fishData, float winAmount, SeatRig winner = null)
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

    SeatRig localRig = GunManager.Instance?.LocalRig;
    SeatRig rig = winner != null ? winner : localRig;
    RectTransform area = rig != null ? rig.winPopupArea : null;
    bool showFish = FishManager.Instance == null || FishManager.Instance.ShowsFishInRainbowWin(fishData);
    popup.Play(fishPoint, fishData, winAmount, area, showFish, ours: rig == localRig);
  }
}
