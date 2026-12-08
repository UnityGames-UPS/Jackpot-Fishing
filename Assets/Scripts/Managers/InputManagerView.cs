using UnityEngine;
using UnityEngine.EventSystems;
public class InputManagerView : MonoBehaviour,
    IPointerDownHandler,
    IDragHandler,
    IPointerUpHandler
{
  public static InputManagerView Instance;
  private BaseFish currentPointerFish;
  private Vector2 lastPointerScreenPos;
  private bool pointerHeld;
  [Tooltip("The aim crosshair.")]
  [SerializeField] private RectTransform crosshairRect;
  [Tooltip("Canvas the crosshair is on. Empty = found from the crosshair.")]
  [SerializeField] private Canvas crosshairCanvas;

  [Header("Tap / Drag")]
  [Tooltip("Laser / locked torpedo: a press shorter than this (seconds) counts as a tap, and locks the fish that was under the pointer when it was pressed.")]
  [SerializeField] private float tapMaxDuration = 0.25f;
  [Tooltip("How far the pointer must move to count as a deliberate move, as a fraction of the screen's short side (so it's the same physical feel on desktop and on high-DPI phones). Below it: still a tap, and the no-lock torpedo won't retarget.")]
  [SerializeField] private float moveThreshold = 0.03f;

  // Fish under the pointer when it was pressed, for the tap rule.
  private BaseFish pressFish;
  private string pressFishId; // fish are pooled: the object may become another fish during the press
  private float pressTime;
  private Vector2 pressScreenPos;
  // No-lock torpedo: where the pointer last settled. Only a move this far from it may retarget,
  // so finger jitter, or a fish swimming under a still finger, never switches the target.
  private Vector2 moveAnchor;

  private float MoveThresholdPx => moveThreshold * Mathf.Min(Screen.width, Screen.height);

  void Awake()
  {
    Instance = this;
    if (crosshairRect != null && crosshairCanvas == null)
      crosshairCanvas = crosshairRect.GetComponentInParent<Canvas>();
  }

  // Laser (always lock mode) or torpedo with target lock on: the lock changes only on release.
  private static bool IsLockMode(BaseGun gun) =>
    gun is LazerGun || (gun is TorpedoGun && UIManager.Instance.IsTargetLockEnabled);

  // Auto fishing owns the guns: a directional run takes presses and drags as its new aim point,
  // the other modes only show the crosshair. True = the event was handled here.
  private bool HandleAutoFishing(PointerEventData eventData)
  {
    var auto = AutoFishManager.Instance;
    if (auto == null || !auto.IsRunning)
      return false;

    pointerHeld = true;
    lastPointerScreenPos = AdjustScreenPos(eventData.position);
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
    // Any playfield press means the player has found their cannon.
    UIManager.Instance?.HideSeatMarker();

    if (HandleAutoFishing(eventData))
      return;

    pointerHeld = true;
    UpdatePointer(eventData.position);

    BaseFish hitFish = RaycastFish(lastPointerScreenPos);
    currentPointerFish = hitFish;
    pressFish = hitFish;
    pressFishId = hitFish != null ? hitFish.Id : null;
    pressTime = Time.unscaledTime;
    pressScreenPos = lastPointerScreenPos;
    moveAnchor = lastPointerScreenPos;

    BaseGun gun = GunManager.Instance.currentGun;

    // Lock mode: a press keeps any current lock firing; nothing changes until release.
    if (IsLockMode(gun))
      return;

    // No-lock torpedo: fire at the pressed fish while held. Empty space does nothing.
    if (gun is TorpedoGun torpedoGun)
    {
      if (hitFish != null)
        torpedoGun.UpdateUnlockedFire(hitFish);
      return;
    }

    GunManager.Instance.SetBulletFiring(true);
  }


  public void OnDrag(PointerEventData eventData)
  {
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

    BaseFish hitFish = RaycastFish(lastPointerScreenPos);
    currentPointerFish = hitFish;
    if (hitFish != null && hitFish != torpedoGun.GetLockedFish())
      torpedoGun.UpdateUnlockedFire(hitFish);
  }


  public void OnPointerUp(PointerEventData eventData)
  {
    pointerHeld = false;
    currentPointerFish = null;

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
      BaseFish releaseFish = PickReleaseFish(AdjustScreenPos(eventData.position));
      if (gun is LazerGun lazerGun)
        lazerGun.HandleRelease(releaseFish);
      else if (gun is TorpedoGun lockedTorpedo)
        lockedTorpedo.HandleRelease(releaseFish);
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
  private BaseFish PickReleaseFish(Vector2 releaseScreenPos)
  {
    float threshold = MoveThresholdPx;
    bool isTap = Time.unscaledTime - pressTime <= tapMaxDuration &&
                 (releaseScreenPos - pressScreenPos).sqrMagnitude <= threshold * threshold;

    if (isTap && pressFish != null && pressFish.Id == pressFishId && pressFish.State == FishState.Alive)
      return pressFish;

    return RaycastFish(releaseScreenPos);
  }

  private void ClearPress()
  {
    pressFish = null;
    pressFishId = null;
  }

  private BaseFish RaycastFish(Vector2 screenPos)
  {
    Ray ray = Camera.main.ScreenPointToRay(screenPos);
    RaycastHit2D hit = Physics2D.GetRayIntersection(ray);

    if (hit.collider == null)
      return RaycastFishAtPoint(screenPos);

    BaseFish fish = hit.collider.GetComponent<BaseFish>();
    return fish != null ? fish : RaycastFishAtPoint(screenPos);
  }

  private BaseFish RaycastFishAtPoint(Vector2 screenPos)
  {
    Camera cam = Camera.main;
    if (cam == null)
      return null;

    float z = Mathf.Abs(cam.transform.position.z);
    Vector3 worldPoint = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, z));
    Collider2D[] hits = Physics2D.OverlapPointAll(worldPoint);
    for (int i = 0; i < hits.Length; i++)
    {
      BaseFish fish = hits[i].GetComponent<BaseFish>();
      if (fish != null)
        return fish;
    }

    return null;
  }

  internal BaseFish GetCurrentPointerFish()
  {
    return pointerHeld ? currentPointerFish : null;
  }

  private void UpdatePointer(Vector2 screenPos)
  {
    lastPointerScreenPos = AdjustScreenPos(screenPos);
    // Only the normal gun follows the pointer; the torpedo and laser turn toward their target
    // while they are actually shooting.
    if (GunManager.Instance.currentGun is SimpleGun)
      GunManager.Instance.UpdateAim(lastPointerScreenPos);
    SetCrosshairActive(true);
    UpdateCrosshairPosition(lastPointerScreenPos);
  }

  private Vector2 AdjustScreenPos(Vector2 screenPos)
  {
    if (OrientationChange.Instance == null || OrientationChange.Instance.IsLandscape)
      return screenPos;

    Camera mainCamera = Camera.main;
    if (mainCamera == null)
      return screenPos;

    Vector3 viewportPos = mainCamera.ScreenToViewportPoint(screenPos);

    // Keep axes aligned with touch; just map into the camera's pixel rect.
    float rotatedX = viewportPos.x;
    float rotatedY = viewportPos.y;

    return new Vector2(
      rotatedX * mainCamera.pixelWidth,
      rotatedY * mainCamera.pixelHeight
    );
  }

  // Auto fishing's directional aim point (server px) shown with the tap crosshair.
  internal void ShowCrosshairAtServer(Vector2 server)
  {
    Camera cam = Camera.main;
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
