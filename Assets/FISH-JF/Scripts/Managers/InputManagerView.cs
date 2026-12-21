using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

// Pointer input on the playfield: aims and fires the current gun, and applies the tap / drag rules
// for picking and locking fish (torpedo, laser). One pointer drives the guns at a time.
internal class InputManagerView : MonoBehaviour,
    IPointerDownHandler,
    IDragHandler,
    IPointerUpHandler
{
  private const int NoPointer = int.MinValue;
  private const float GhostMouseWindow = 0.5f; // seconds after a touch ends in which mouse events are ignored

  internal static InputManagerView Instance;

  [Tooltip("The aim crosshair.")]
  [SerializeField] private RectTransform crosshairRect;
  [Tooltip("Canvas the crosshair is on. Empty = found from the crosshair.")]
  [SerializeField] private Canvas crosshairCanvas;

  // Fractions of the screen's short side, so the feel is the same on desktop and high-DPI phones.
  [Header("Tap / Drag")]
  [Tooltip("Laser / locked torpedo: a press shorter than this (seconds) is a tap and locks the fish pressed.")]
  [SerializeField] private float tapMaxDuration = 0.25f;
  [Tooltip("Move needed to count as deliberate (part of the short side). Below it: a tap, no torpedo retarget.")]
  [SerializeField] private float moveThreshold = 0.03f;
  [Tooltip("Touch only: a near miss picks the nearest fish within this (part of the short side). 0 = exact.")]
  [SerializeField] private float touchPickSlack = 0.035f;

  private Vector2 lastPointerScreenPos;
  private bool pointerHeld;

  // Only one pointer drives the guns. Other fingers (a second touch, a palm) are ignored until it
  // lifts, and so are emulated mouse events that some mobile browsers send right after a touch.
  private int activePointerId = NoPointer;
  private float lastTouchEndTime = -10f;

  // Fish under the pointer when it was pressed, for the tap rule.
  private BaseFish pressFish;
  private string pressFishId; // fish are pooled: the object may become another fish during the press
  private float pressTime;
  private Vector2 pressScreenPos;
  private bool pressIsTouch;
  // No-lock torpedo: where the pointer last settled. Only a move this far from it may retarget,
  // so finger jitter, or a fish swimming under a still finger, never switches the target.
  private Vector2 moveAnchor;

  private static readonly List<HitCircle> circleScratch = new List<HitCircle>(8);
  private static readonly List<int> orderA = new List<int>(16); // DrawnAbove scratch
  private static readonly List<int> orderB = new List<int>(16);
  private static Camera cachedCamera;
  private static Camera MainCamera => cachedCamera != null ? cachedCamera : (cachedCamera = Camera.main);

  private float MoveThresholdPx => moveThreshold * Mathf.Min(Screen.width, Screen.height);
  private static bool WheelBlocksShots => JackpotWheelManager.Instance != null && JackpotWheelManager.Instance.BlocksShots;

  void Awake()
  {
    Instance = this;
    if (crosshairRect != null && crosshairCanvas == null)
      crosshairCanvas = crosshairRect.GetComponentInParent<Canvas>();
  }

  // The browser can lose a touch's end (notification, edge swipe, focus change), and then
  // OnPointerUp never comes: the gun would keep firing and every later press would be ignored.
  // A pointer that is no longer down ends the press here, without changing any lock.
  void Update()
  {
    if (activePointerId == NoPointer || IsPointerStillDown(activePointerId))
      return;

    GameLog.Info(LogCategory.UI, $"Pointer {activePointerId} lost its release; ending the press");
    CancelPointer();
  }

  private static bool IsPointerStillDown(int pointerId)
  {
    if (pointerId < 0) // mouse: -1 left, -2 right, -3 middle
    {
      int button = -1 - pointerId;
      return Input.GetMouseButton(button) || Input.GetMouseButtonUp(button);
    }

    // A touch is still listed on the frame it ends, so its OnPointerUp gets a chance first.
    for (int i = 0; i < Input.touchCount; i++)
    {
      if (Input.GetTouch(i).fingerId == pointerId)
        return true;
    }
    return false;
  }

  // Takes the press if no other pointer owns the input. The mouse is left button only.
  private bool TryClaimPointer(PointerEventData eventData)
  {
    if (activePointerId != NoPointer)
      return false;

    bool isMouse = eventData.pointerId < 0;
    if (isMouse && eventData.button != PointerEventData.InputButton.Left)
      return false;
    if (isMouse && Time.unscaledTime - lastTouchEndTime < GhostMouseWindow)
      return false;

    activePointerId = eventData.pointerId;
    return true;
  }

  private bool IsActivePointer(PointerEventData eventData) =>
    activePointerId != NoPointer && eventData.pointerId == activePointerId;

  private void ReleasePointer()
  {
    if (activePointerId >= 0)
      lastTouchEndTime = Time.unscaledTime;
    activePointerId = NoPointer;
  }

  // Laser (always lock mode) or torpedo with target lock on: the lock changes only on release.
  private static bool IsLockMode(BaseGun gun) =>
    gun is LazerGun || (gun is TorpedoGun && GunModeManager.Instance.IsTargetLockOn);

  // Auto fishing owns the guns: a directional run takes presses and drags as its new aim point,
  // the other modes only show the crosshair. True = the event was handled here.
  private bool HandleAutoFishing(PointerEventData eventData)
  {
    var auto = AutoFishManager.Instance;
    if (auto == null || !auto.IsRunning)
      return false;

    pointerHeld = true;
    lastPointerScreenPos = eventData.position;
    if (auto.IsDirectional)
    {
      UpdatePointer(eventData.position);
      auto.SetDirectionalPoint(lastPointerScreenPos);
    }
    else
    {
      // Fish / torpedo run: the crosshair follows the tap, nothing else happens.
      SetCrosshairActive(true);
      UpdateCrosshairPosition(lastPointerScreenPos);
    }
    return true;
  }

  public void OnPointerDown(PointerEventData eventData)
  {
    // Our jackpot wheel holds every gun: no aiming, firing or new locks until it closes.
    if (WheelBlocksShots || !TryClaimPointer(eventData))
      return;

    // Any playfield press means the player has found their cannon.
    UIManager.Instance?.HideSeatMarker();

    if (HandleAutoFishing(eventData))
      return;

    pointerHeld = true;
    UpdatePointer(eventData.position);

    BaseGun gun = GunManager.Instance.currentGun;
    pressIsTouch = eventData.pointerId >= 0;
    BaseFish hitFish = PickFish(gun, lastPointerScreenPos, pressIsTouch);
    pressFish = hitFish;
    pressFishId = hitFish != null ? hitFish.Id : null;
    pressTime = Time.unscaledTime;
    pressScreenPos = lastPointerScreenPos;
    moveAnchor = lastPointerScreenPos;

    // Lock mode: a press keeps any current lock firing; nothing changes until release.
    if (IsLockMode(gun))
      return;

    // No-lock torpedo: fire at the pressed fish while held. Empty space does nothing.
    if (gun is TorpedoGun torpedoGun)
    {
      if (hitFish != null && !BlockedByBalance(gun, hitFish))
        torpedoGun.UpdateUnlockedFire(hitFish);
      return;
    }

    // Short of balance: the popup shows and the crosshair still follows, but the gun neither fires nor turns.
    if (BetBalanceManager.Instance.CanAffordShot())
      GunManager.Instance.SetBulletFiring(true);
  }

  public void OnDrag(PointerEventData eventData)
  {
    if (!IsActivePointer(eventData))
      return;

    if (HandleAutoFishing(eventData))
      return;

    pointerHeld = true;
    UpdatePointer(eventData.position);

    BaseGun gun = GunManager.Instance.currentGun;
    if (IsLockMode(gun) || gun is not TorpedoGun torpedoGun)
      return;

    // No-lock torpedo: retarget only on a deliberate move step (the pointer travelled
    // MoveThresholdPx from where it last settled) that lands on a different fish. Jitter stays
    // inside the threshold, and a fish swimming under a still pointer is no move at all, so after
    // the target dies nothing takes its place until the player actually drags. Empty space keeps
    // the current target. Same rule for mouse and touch.
    float threshold = MoveThresholdPx;
    if ((lastPointerScreenPos - moveAnchor).sqrMagnitude < threshold * threshold)
      return;
    moveAnchor = lastPointerScreenPos;

    BaseFish hitFish = PickFish(gun, lastPointerScreenPos, pressIsTouch);
    if (hitFish != null && hitFish != torpedoGun.GetLockedFish() && !BlockedByBalance(gun, hitFish))
      torpedoGun.UpdateUnlockedFire(hitFish);
  }

  public void OnPointerUp(PointerEventData eventData)
  {
    if (!IsActivePointer(eventData))
      return;

    EndPress(eventData.position);
  }

  // Ends the press as if released, but leaves any lock as it is. Also used when the page loses
  // focus, since the release may never arrive then.
  internal void CancelPointer()
  {
    if (activePointerId == NoPointer)
      return;
    EndPress(null);
  }

  // releaseScreenPos null = cancelled: no tap or lock decision is made.
  private void EndPress(Vector2? releaseScreenPos)
  {
    ReleasePointer();
    pointerHeld = false;

    // A directional run keeps the crosshair on its aim point after release.
    var auto = AutoFishManager.Instance;
    if (auto != null && auto.IsRunning)
    {
      if (!auto.IsDirectional)
        SetCrosshairActive(false);
      ClearPress();
      return;
    }

    SetCrosshairActive(false);

    BaseGun gun = GunManager.Instance.currentGun;

    if (IsLockMode(gun))
    {
      // A press begun before the wheel opened must not lock a fish once it's open.
      if (releaseScreenPos.HasValue && !WheelBlocksShots)
      {
        BaseFish releaseFish = PickReleaseFish(gun, releaseScreenPos.Value);
        // Short of balance, a fish isn't locked and any old lock drops; empty space just clears as usual.
        if (BlockedByBalance(gun, releaseFish))
          GunManager.Instance.StopLocalFire();
        else if (gun is LazerGun lazerGun)
          lazerGun.HandleRelease(releaseFish);
        else if (gun is TorpedoGun lockedTorpedo)
          lockedTorpedo.HandleRelease(releaseFish);
      }
      ClearPress();
      return;
    }

    ClearPress();

    if (gun is TorpedoGun torpedoGun)
    {
      torpedoGun.StopFiring();
      return;
    }

    if (gun is SimpleGun)
      GunManager.Instance.SetBulletFiring(false);
  }

  // A quick tap locks the fish pressed on, even if it swam out from under the pointer during
  // the tap. A hold or drag locks the fish under the release point.
  private BaseFish PickReleaseFish(BaseGun gun, Vector2 releaseScreenPos)
  {
    float threshold = MoveThresholdPx;
    bool isTap = Time.unscaledTime - pressTime <= tapMaxDuration &&
                 (releaseScreenPos - pressScreenPos).sqrMagnitude <= threshold * threshold;

    if (isTap && pressFish != null && pressFish.Id == pressFishId && pressFish.State == FishState.Alive)
      return pressFish;

    return PickFish(gun, releaseScreenPos, pressIsTouch);
  }

  private void ClearPress()
  {
    pressFish = null;
    pressFishId = null;
  }

  // The fish under the pointer. Only the torpedo and the laser pick fish. A touch that just
  // misses falls back to the nearest fish this gun can shoot, within touchPickSlack.
  private BaseFish PickFish(BaseGun gun, Vector2 screenPos, bool isTouch)
  {
    if (gun is not TorpedoGun && gun is not LazerGun)
      return null;

    BaseFish fish = RaycastFish(screenPos);
    if (fish != null || !isTouch || touchPickSlack <= 0f)
      return fish;

    return NearestShootableFish(gun, screenPos, touchPickSlack * Mathf.Min(Screen.width, Screen.height));
  }

  // Nearest fish (by the edge of its closest hit circle, in server px) within radiusPx screen
  // pixels of screenPos that this gun can shoot.
  private static BaseFish NearestShootableFish(BaseGun gun, Vector2 screenPos, float radiusPx)
  {
    Camera cam = MainCamera;
    if (cam == null || !Playfield.IsReady || FishManager.Instance == null)
      return null;

    Vector2 point = ScreenToServer(cam, screenPos);
    float radius = (ScreenToServer(cam, screenPos + Vector2.right * radiusPx) - point).magnitude;
    double now = ServerClock.NowMs;

    BaseFish best = null;
    float bestGap = radius;
    var fishes = FishManager.Instance.GetActiveFishes();
    for (int i = 0; i < fishes.Count; i++)
    {
      BaseFish fish = fishes[i];
      if (!CanGunTarget(gun, fish))
        continue;

      int count = fish.GetHitCircles(now, circleScratch);
      for (int c = 0; c < count; c++)
      {
        float gap = Vector2.Distance(circleScratch[c].center, point) - circleScratch[c].radius;
        if (gap <= bestGap)
        {
          bestGap = gap;
          best = fish;
        }
      }
    }
    return best;
  }

  private static bool CanGunTarget(BaseGun gun, BaseFish fish) => gun switch
  {
    TorpedoGun torpedo => torpedo.IsFishValidForShot(fish) && GunModeManager.Instance.IsValidTorpedoTarget(fish),
    LazerGun laser => laser.IsFishValidForBeam(fish),
    _ => false
  };

  // A fish this gun would shoot, but the balance can't cover the shot: shows the low balance popup.
  // Empty space or a fish the gun can't target is never blocked (it only clears or does nothing).
  private static bool BlockedByBalance(BaseGun gun, BaseFish fish) =>
    fish != null && CanGunTarget(gun, fish) && !BetBalanceManager.Instance.CanAffordShot();

  private static Vector2 ScreenToServer(Camera cam, Vector2 screenPos)
  {
    float z = Mathf.Abs(cam.transform.position.z);
    return Playfield.WorldToServer(cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, z)));
  }

  // The fish whose hit circles contain the tap (same circles bullets use). With fish overlapping,
  // the one drawn on top (highest sibling) wins.
  private BaseFish RaycastFish(Vector2 screenPos)
  {
    Camera cam = MainCamera;
    if (cam == null || !Playfield.IsReady || FishManager.Instance == null)
      return null;

    Vector2 point = ScreenToServer(cam, screenPos);
    double now = ServerClock.NowMs;
    BaseFish best = null;
    var fishes = FishManager.Instance.GetActiveFishes();
    for (int i = 0; i < fishes.Count; i++)
    {
      BaseFish fish = fishes[i];
      if (!fish.IsPickedAt(point, now))
        continue;
      if (best == null || DrawnAbove(fish.transform, best.transform))
        best = fish;
    }
    return best;
  }

  // UI draws in hierarchy order, so the later one in the hierarchy is on top. Each fish type has
  // its own pool parent, so compare the full sibling-index paths, not just the fish's own index.
  private static bool DrawnAbove(Transform a, Transform b)
  {
    HierarchyOrder(a, orderA);
    HierarchyOrder(b, orderB);
    int n = Mathf.Min(orderA.Count, orderB.Count);
    for (int i = 0; i < n; i++)
      if (orderA[i] != orderB[i])
        return orderA[i] > orderB[i];
    return orderA.Count > orderB.Count;
  }

  private static void HierarchyOrder(Transform t, List<int> into)
  {
    into.Clear();
    for (; t != null; t = t.parent)
      into.Add(t.GetSiblingIndex());
    into.Reverse();
  }

  private void UpdatePointer(Vector2 screenPos)
  {
    lastPointerScreenPos = screenPos;
    // Only the normal gun follows the pointer, and only while a shot is affordable; the torpedo
    // and laser turn toward their target while they are actually shooting.
    if (GunManager.Instance.currentGun is SimpleGun && BetBalanceManager.Instance.HasBalanceForShot())
      GunManager.Instance.UpdateAim(lastPointerScreenPos);
    SetCrosshairActive(true);
    UpdateCrosshairPosition(lastPointerScreenPos);
  }

  // Auto fishing's directional aim point (server px) shown with the tap crosshair.
  internal void ShowCrosshairAtServer(Vector2 server)
  {
    Camera cam = MainCamera;
    if (cam == null || !Playfield.IsReady)
      return;
    SetCrosshairActive(true);
    UpdateCrosshairPosition(RectTransformUtility.WorldToScreenPoint(cam, Playfield.ServerToWorld(server)));
  }

  internal void HideCrosshair()
  {
    if (!pointerHeld)
      SetCrosshairActive(false);
  }

  private void SetCrosshairActive(bool active)
  {
    if (crosshairRect == null)
      return;

    if (crosshairRect.gameObject.activeSelf != active)
      crosshairRect.gameObject.SetActive(active);
  }

  private void UpdateCrosshairPosition(Vector2 screenPos)
  {
    if (crosshairRect == null)
      return;

    RectTransform canvasRect = crosshairCanvas != null
      ? crosshairCanvas.transform as RectTransform
      : null;
    Camera uiCamera = null;

    if (crosshairCanvas != null &&
        crosshairCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
      uiCamera = crosshairCanvas.worldCamera;

    if (canvasRect != null &&
        RectTransformUtility.ScreenPointToWorldPointInRectangle(
          canvasRect, screenPos, uiCamera, out Vector3 worldPos))
    {
      crosshairRect.position = worldPos;
      return;
    }

    crosshairRect.position = screenPos;
  }

}
