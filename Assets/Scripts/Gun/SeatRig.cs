using DG.Tweening;
using Spine.Unity;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using TMPro;

// One of the room's cannon rigs (one per server seat). Placed at gameData.seats[i].x, keeping
// the gap to the screen edge it was laid out with in the scene. Top seats (y = 0) are turned
// 180° so the rig faces down.
public class SeatRig : MonoBehaviour
{
  [Header("Guns")]
  [Tooltip("All guns on this seat.")]
  [SerializeField] internal BaseGun[] guns;
  [Tooltip("The gun shown first (the normal gun).")]
  [SerializeField] internal BaseGun defaultGun;
  [Tooltip("Spine effect played on a gun switch or bet change. Plays its Starting Animation once; hidden while idle.")]
  [SerializeField] private SkeletonGraphic gunSwitchSpine;

  [Header("Gun Panel")]
  [Tooltip("Bet/balance panel. Shown on every occupied rig; it fills the gap between the cannon and the screen edge.")]
  [FormerlySerializedAs("localOnlyUI")]
  [SerializeField] private GameObject gunPanel;
  [Tooltip("Button to raise the bet.")]
  [SerializeField] internal Button plusBetButton;
  [Tooltip("Button to lower the bet.")]
  [SerializeField] internal Button minusBetButton;
  [Tooltip("Shows this seat's bet.")]
  [SerializeField] internal TMP_Text betText;
  [Tooltip("Shows this seat's balance.")]
  [SerializeField] internal TMP_Text balanceText;
  [Tooltip("Shows the player's name.")]
  [SerializeField] private TMP_Text nameText;

  [Header("Win Popups")]
  [Tooltip("Area where the local player's big-win popups appear, at random spots kept apart. Only the local seat uses it.")]
  [SerializeField] internal RectTransform winPopupArea;
  [Tooltip("Where the local player's win text (after the coins land) and refund text appear. Only the local seat uses it.")]
  [SerializeField] internal Transform winTextAnchor;

  [Header("Star Coins")]
  [Tooltip("Where the local player's star coins fly to at the end. Only the local seat uses it.")]
  [SerializeField] internal Transform starCoinTarget;
  [Tooltip("Where the local player's star coins stop first, on the way.")]
  [SerializeField] internal Transform starCoinFirstTarget;

  [Header("Your Seat Marker")]
  [Tooltip("Looping halo around the cannon (plays its Starting Animation). Off by default; only the local rig shows it.")]
  [SerializeField] private SkeletonGraphic seatHalo;
  [Tooltip("Arrow pointing at the cannon. Off by default; bobs up and down while shown.")]
  [SerializeField] private RectTransform seatArrow;
  [Tooltip("'Your Location' label. Off by default; stays still and upright.")]
  [SerializeField] private GameObject seatLocationText;
  [Tooltip("How far the arrow bobs (local units).")]
  [SerializeField] private float arrowBobDistance = 20f;
  [Tooltip("Seconds for one bob up (or down).")]
  [SerializeField] private float arrowBobDuration = 0.5f;

  internal int SeatIndex { get; private set; } = -1;
  internal string OccupantId { get; private set; }
  internal bool IsLocal { get; private set; }
  internal bool IsOccupied => IsLocal || !string.IsNullOrEmpty(OccupantId);
  internal Vector2 ServerSeat { get; private set; }

  // Seats sit on the screen edge, but the rig's pivot is its center. Keep the gap to the edge
  // the rig was laid out with in the scene, measured once before the first placement.
  private float? edgeInset;

  private float? arrowBaseY;
  private Tween arrowTween;

  private BaseGun visibleGun;
  private int betIndex = -1;
  private Spine.TrackEntry gunSwitchEntry;
  private SimpleGun cachedSimpleGun;
  private bool simpleGunCached;

  // The rig's normal gun, which carries the bet-tier art.
  internal SimpleGun NormalGun
  {
    get
    {
      if (!simpleGunCached)
      {
        cachedSimpleGun = defaultGun as SimpleGun ?? GunOf<SimpleGun>();
        simpleGunCached = true;
      }
      return cachedSimpleGun;
    }
  }

  internal bool ShowingSimpleGun => visibleGun != null && visibleGun == NormalGun;

  private void Awake()
  {
    // The marker sits over the playfield: it must never take a press.
    if (seatHalo) seatHalo.raycastTarget = false;
    if (seatArrow)
      foreach (var graphic in seatArrow.GetComponentsInChildren<Graphic>(true))
        graphic.raycastTarget = false;
    if (seatLocationText)
      foreach (var graphic in seatLocationText.GetComponentsInChildren<Graphic>(true))
        graphic.raycastTarget = false;
    if (gunSwitchSpine)
    {
      gunSwitchSpine.raycastTarget = false;
      gunSwitchSpine.gameObject.SetActive(false); // idle: hidden, so its setup pose never shows over the gun
    }
  }

  // Plays the gun switch effect from the start (restarts it if it's already playing), then hides it.
  internal void PlayGunSwitch()
  {
    if (!gunSwitchSpine)
      return;

    StopGunSwitch();
    gunSwitchSpine.gameObject.SetActive(true);
    if (!gunSwitchSpine.IsValid)
      gunSwitchSpine.Initialize(false);
    string animationName = gunSwitchSpine.startingAnimation;
    if (!gunSwitchSpine.IsValid || gunSwitchSpine.AnimationState == null || string.IsNullOrEmpty(animationName))
    {
      GameLog.Warn(LogCategory.UI, "SeatRig: gun switch Spine has no skeleton or Starting Animation");
      gunSwitchSpine.gameObject.SetActive(false);
      return;
    }

    gunSwitchSpine.freeze = false;
    gunSwitchSpine.Skeleton.SetToSetupPose();
    gunSwitchEntry = gunSwitchSpine.AnimationState.SetAnimation(0, animationName, false);
    gunSwitchEntry.Complete += OnGunSwitchComplete;
    gunSwitchSpine.Update(0f); // first frame now, so the setup pose doesn't flash
  }

  private void OnGunSwitchComplete(Spine.TrackEntry _)
  {
    StopGunSwitch();
    if (gunSwitchSpine)
      gunSwitchSpine.gameObject.SetActive(false);
  }

  private void StopGunSwitch()
  {
    if (gunSwitchEntry != null)
    {
      gunSwitchEntry.Complete -= OnGunSwitchComplete;
      gunSwitchEntry = null;
    }
    if (gunSwitchSpine && gunSwitchSpine.AnimationState != null)
      gunSwitchSpine.AnimationState.ClearTracks();
  }

  internal void PlaceAt(int seatIndex, Vector2 serverSeat)
  {
    SeatIndex = seatIndex;
    ServerSeat = serverSeat;

    if (edgeInset == null)
    {
      float designedY = Playfield.WorldToServer(transform.position).y;
      edgeInset = Mathf.Min(designedY, Playfield.Height - designedY);
    }

    bool top = serverSeat.y < Playfield.Height * 0.5f;
    Vector2 placed = serverSeat + new Vector2(0f, top ? edgeInset.Value : -edgeInset.Value);
    Vector3 world = Playfield.ServerToWorld(placed);
    transform.position = new Vector3(world.x, world.y, transform.position.z);
    transform.localRotation = top ? Quaternion.Euler(0, 0, 180f) : Quaternion.identity;
  }

  internal void SetLocal(string userId, string username)
  {
    IsLocal = true;
    OccupantId = userId;
    Show(username, true);
  }

  internal void SetOpponent(string userId, string username)
  {
    IsLocal = false;
    OccupantId = userId;
    HideSeatMarker();
    Show(username, false);
  }

  internal void Clear()
  {
    HideSeatMarker();
    IsLocal = false;
    OccupantId = null;
    gameObject.SetActive(false);
  }

  // Back to the pool: not a seat in this room, so joins and shot origins can't match it.
  internal void Retire()
  {
    Clear();
    SeatIndex = -1;
  }

  private void Show(string username, bool local)
  {
    gameObject.SetActive(true);
    if (gunPanel) gunPanel.SetActive(true);
    if (nameText) nameText.text = username ?? "";
    // Only the local player changes their bet. A rig can switch roles across inits, so set both ways.
    if (plusBetButton) plusBetButton.gameObject.SetActive(local);
    if (minusBetButton) minusBetButton.gameObject.SetActive(local);
    if (!local)
    {
      // No opponent info until their first shot: balance 0, the hall's lowest bet.
      if (balanceText) balanceText.text = 0.0.ToString("N2");
      betIndex = -1;
      SetBetIndex(0, false);
      // Opponents' bet buttons do nothing (they may still hold BetBalanceManager's default listeners).
      if (plusBetButton) plusBetButton.onClick.RemoveAllListeners();
      if (minusBetButton) minusBetButton.onClick.RemoveAllListeners();
    }
    ShowOnly(defaultGun);
  }

  private void ShowOnly(BaseGun visible)
  {
    visibleGun = visible;
    if (guns == null)
      return;
    foreach (var gun in guns)
      SetGunVisible(gun, gun == visible);
  }

  // The lazer gun's visuals live on its parent, so toggle that instead.
  internal static void SetGunVisible(BaseGun gun, bool visible)
  {
    if (gun == null)
      return;
    if (gun is LazerGun)
      gun.transform.parent.gameObject.SetActive(visible);
    else
      gun.gameObject.SetActive(visible);
  }

  // "This is your cannon" marker, shown on join until the player's first press / right-panel click.
  internal void ShowSeatMarker()
  {
    if (seatHalo)
    {
      seatHalo.gameObject.SetActive(true);
      if (!seatHalo.IsValid)
        seatHalo.Initialize(false);
      string animationName = seatHalo.startingAnimation;
      if (seatHalo.IsValid && seatHalo.AnimationState != null && !string.IsNullOrEmpty(animationName))
      {
        seatHalo.freeze = false;
        seatHalo.Skeleton.SetToSetupPose();
        seatHalo.AnimationState.SetAnimation(0, animationName, true);
      }
    }

    if (seatArrow)
    {
      arrowBaseY ??= seatArrow.anchoredPosition.y;
      arrowTween?.Kill();
      SetArrowY(arrowBaseY.Value);
      seatArrow.gameObject.SetActive(true);
      arrowTween = seatArrow.DOAnchorPosY(arrowBaseY.Value + arrowBobDistance, arrowBobDuration)
        .SetEase(Ease.InOutSine)
        .SetLoops(-1, LoopType.Yoyo)
        .SetLink(seatArrow.gameObject);
    }

    if (seatLocationText)
    {
      seatLocationText.SetActive(true);
      // Top seats are turned 180°; keep the label readable.
      seatLocationText.transform.rotation = Quaternion.identity;
    }
  }

  internal void HideSeatMarker()
  {
    arrowTween?.Kill();
    arrowTween = null;
    if (seatArrow)
    {
      if (arrowBaseY.HasValue)
        SetArrowY(arrowBaseY.Value);
      seatArrow.gameObject.SetActive(false);
    }
    if (seatHalo) seatHalo.gameObject.SetActive(false);
    if (seatLocationText) seatLocationText.SetActive(false);
  }

  private void SetArrowY(float y)
  {
    Vector2 pos = seatArrow.anchoredPosition;
    seatArrow.anchoredPosition = new Vector2(pos.x, y);
  }

  // Opponent balance from their shots (ours comes from BetBalanceManager).
  internal void SetBalance(double balance)
  {
    if (balanceText && !IsLocal)
      balanceText.text = balance.ToString("N2");
  }

  // Opponent bet from the betIndex of their joins and shots (ours comes from BetBalanceManager).
  // A real change swaps the normal gun's tier art, with the switch transition while it is out.
  internal void SetBetIndex(int index, bool animate = true)
  {
    var bets = SocketIOManager.Instance?.bets;
    if (IsLocal || bets == null || index < 0 || index >= bets.Count)
      return;

    if (betText)
      betText.text = bets[index].ToString("N2");
    if (index == betIndex)
      return;

    betIndex = index;
    NormalGun?.SetTier(GunTiers.ForBet(index));
    if (animate)
      PlayBetChangeTransition();
  }

  // Opponent bet changes only animate the normal gun, never the torpedo or laser.
  // (The local rig's guns are switched by GunManager, so it checks currentGun instead.)
  private void PlayBetChangeTransition()
  {
    if (ShowingSimpleGun)
      PlayGunSwitch();
  }

  // Opponent shots are visual only. The rig switches instantly (no switch animation) to the gun
  // they fired; torpedo and laser aim at targetFishId.
  internal void PlayRemoteFire(BulletFiredPayload fired)
  {
    BaseFish target = null;
    FishManager.Instance?.TryGetFish(fired.targetFishId, out target);

    switch (fired.weaponType)
    {
      case MLFGWeaponIds.Torpedo when GunOf<TorpedoGun>() is TorpedoGun torpedoGun:
        ShowOnly(torpedoGun);
        torpedoGun.PlayRemoteShot(target, fired.angle);
        break;
      case MLFGWeaponIds.Laser when GunOf<LazerGun>() is LazerGun lazerGun:
        ShowOnly(lazerGun);
        lazerGun.PlayRemoteTick(target);
        break;
      default:
        ShowOnly(defaultGun);
        if (defaultGun is SimpleGun simpleGun)
          simpleGun.PlayRemoteShot(fired.bulletId, fired.weaponType, fired.angle, fired.bulletSpeed, fired.firedAt, fired.betIndex);
        break;
    }
  }

  // Opponent laser tick, from their shot_result.
  internal void PlayRemoteLaser(string fishId)
  {
    if (GunOf<LazerGun>() is not LazerGun lazerGun)
      return;

    BaseFish target = null;
    FishManager.Instance?.TryGetFish(fishId, out target);
    ShowOnly(lazerGun);
    lazerGun.PlayRemoteTick(target);
  }

  internal void StopRemoteLaser()
  {
    GunOf<LazerGun>()?.StopRemote();
  }

  private T GunOf<T>() where T : BaseGun
  {
    if (guns == null)
      return null;
    foreach (var gun in guns)
    {
      if (gun is T match)
        return match;
    }
    return null;
  }
}
