using System;
using UnityEngine;

// The laser weapon: a continuous beam on a locked fish. No FIRE; each tick sends a SHOOT, and one
// LASER_STOP goes out when the beam stops. Also draws opponents' beams from their shot results.
internal class LazerGun : BaseGun
{
  private const float RemoteBeamTimeout = 0.5f; // an opponent's beam goes away without a shot_result this long
  private const float RemoteKillHold = 0.12f; // longest an opponent's beam stays on the fish its tick killed (s)
  private const float MinCanvasScale = 0.0001f;

  [Header("Beam")]
  [Tooltip("The beam image.")]
  [SerializeField] private RectTransform laserBeam;
  [Tooltip("Longest the beam can be (canvas px, before the canvas scale).")]
  [SerializeField] private float maxLength = 2500f;
  [Tooltip("Canvas the beam is on. Used to size the beam right.")]
  [SerializeField] private Canvas canvas;
  [Tooltip("Camera used to turn world positions into screen positions.")]
  [SerializeField] private Camera worldCamera;

  [Header("Impact")]
  [Tooltip("The hit effect at the end of the beam.")]
  [SerializeField] private RectTransform laserImpactAnimation;
  [Tooltip("The glow behind the hit effect.")]
  [SerializeField] private RectTransform laserImpactBGAnimation;
  [Tooltip("Size of the hit effect.")]
  [SerializeField] private float impactScaleFactor = 0.8f;
  [Header("Hit")]
  [Tooltip("Flash color on a fish hit by the beam.")]
  [SerializeField] private Color fishDamageColor = new Color(1f, 0.35f, 0.35f, 1f);
  [Tooltip("Time between red hit flashes on the beamed fish (seconds). One flash lasts 0.22 s.")]
  [SerializeField] private float minDamageAnimationInterval = 0.5f;

  [Header("Firing")]
  [Tooltip("Seconds between laser ticks, used only until init sends the weapon's fireIntervalMs.")]
  [SerializeField] private float fallbackHitInterval = 0.2f;
  [Tooltip("SHOOTs still waiting for an ack before the beam stops sending more.")]
  [SerializeField] private int maxPendingShots = 3;

  // Fish are pooled, so the lock is also checked by id: a released fish reused for a new spawn
  // reads as no lock.
  private BaseFish lockedFishRef;
  private string lockedFishId;
  internal BaseFish LockedFish
  {
    get => lockedFishRef != null && lockedFishRef.Id == lockedFishId ? lockedFishRef : null;
    private set { lockedFishRef = value; lockedFishId = value != null ? value.Id : null; }
  }
  private RectTransform lockedFishRect;
  private bool laserActive;
  private bool isFiring;
  private string lockedVariant;
  private int pendingShots;
  private bool remote; // drawing an opponent's beam
  private float remoteBeamUntil;
  private float remoteKillHoldUntil; // > 0: the beam is held on a fish the opponent's tick killed
  private Vector3 remoteKillPoint;
  private string streamFishId; // fish of our last laser SHOOT; LASER_STOP is owed while set
  private float nextAllowedHitTime;
  private float nextAllowedDamageAnimationTime;
  private Vector3 lastLockedPosition;
  private bool hasLastLockedPosition;
  private Vector2 impactInitSize;
  private Vector2 impactBgInitSize;
  private string impactSizedFishId; // fish the impact was last sized for

  // On the beam and the glow, so the opacity covers their children and Spine. The impact itself is
  // never faded: a faded impact shows the beam's top edge through it.
  private CanvasGroup beamFade;
  private CanvasGroup impactBgFade;
  private float appliedBeamAlpha = -1f;
  private float appliedGlowAlpha = -1f;

  internal void Awake()
  {
    if (worldCamera == null)
      worldCamera = Camera.main;

    impactInitSize = laserImpactAnimation.sizeDelta;
    impactBgInitSize = laserImpactBGAnimation.sizeDelta;
    impactSizedFishId = null;

    // The beam mask grows from the muzzle: its bottom edge stays on the gun mouth and only its
    // height changes, so the fixed-size laser strip inside is revealed, never stretched.
    laserBeam.pivot = new Vector2(0.5f, 0f);

    laserBeam.gameObject.SetActive(false);
    laserImpactAnimation.gameObject.SetActive(false);
    laserImpactBGAnimation.gameObject.SetActive(false);

    beamFade = FadeGroupOf(laserBeam);
    impactBgFade = FadeGroupOf(laserImpactBGAnimation);
  }

  private void OnDisable()
  {
    StopAndClear();
  }

  private void Update()
  {
    if (!isFiring)
      return;

    if (remote && Time.time > remoteBeamUntil)
    {
      StopAndClear();
      return;
    }

    // The killed fish is dying and its path point keeps moving, so the beam stays on where it died.
    if (remote && remoteKillHoldUntil > 0f)
    {
      if (Time.time < remoteKillHoldUntil)
        DrawBeam(remoteKillPoint);
      else
        StopAndClear();
      return;
    }

    // Fish tide rush: no beam (LASER_STOP goes out once), but the lock stays and the beam comes
    // back on its own once the hold ends.
    if (!remote && FishTideManager.Instance != null && FishTideManager.Instance.HoldsLockedFire)
    {
      if (laserActive || streamFishId != null)
        StopLaser();
      return;
    }

    if (!IsFishValidForBeam(LockedFish))
    {
      if (LockedFish != null)
      {
        lastLockedPosition = LockedFish.HitMidPoint;
        hasLastLockedPosition = true;
      }

      LockedFish = ResolveVariantTarget();

      if (LockedFish == null)
      {
        if (lockedVariant != null)
        {
          StopLaser();
          return;
        }

        StopAndClear();
        return;
      }
    }

    EnsureLaserActive(LockedFish);
    UpdateBeam();
    TrySendHit();
  }

  internal override void Fire()
  {
    // Laser does not use fire loop
  }

  // The laser is always in lock mode, and the lock is decided when the pointer is released.
  // A valid fish becomes the new lock (its variant too); empty space clears the lock and stops
  // the beam. Switching fish is not a stop: EnsureLaserActive moves the beam and the next SHOOT
  // carries the new targetFishId.
  internal void HandleRelease(BaseFish hitFish)
  {
    // Our jackpot wheel cleared the lock when it opened; no new lock until it closes.
    if (JackpotWheelManager.Instance != null && JackpotWheelManager.Instance.BlocksShots)
      return;

    if (!IsFishValidForBeam(hitFish))
    {
      StopAndClear();
      return;
    }

    remote = false;
    lockedVariant = hitFish.data.variant;
    if (LockedFish != hitFish)
    {
      LockedFish = hitFish;
      lockedFishRect = null;
      laserActive = false; // EnsureLaserActive restarts the impact on the new fish
    }
    lastLockedPosition = hitFish.HitMidPoint;
    hasLastLockedPosition = true;
    StartFiring();
  }

  internal void StopFiring()
  {
    isFiring = false;
    StopLaser();
  }

  internal void DisableTargetLock()
  {
    StopAndClear();
  }

  internal void StopLaser()
  {
    EndStream();
    laserActive = false;

    ToggleLaserImpact(false);

    // Also runs from OnDisable while exiting Play mode, when the beam may already be destroyed.
    if (laserBeam != null)
      laserBeam.gameObject.SetActive(false);
    impactSizedFishId = null;
  }

  private void UpdateBeam()
  {
    if (LockedFish != null)
      DrawBeam(LockedFish.GetAimPoint());
  }

  private void DrawBeam(Vector3 worldEnd)
  {
    Vector3 worldStart = muzzle.position;

    // Rotate gun
    UpdateAim(worldEnd);

    Vector3 worldDir = worldEnd - worldStart;
    float worldDistance = worldDir.magnitude;

    if (worldDistance <= 0.01f)
      return;

    Vector2 screenStart = RectTransformUtility.WorldToScreenPoint(worldCamera, worldStart);
    Vector2 screenEnd = RectTransformUtility.WorldToScreenPoint(worldCamera, worldEnd);

    Vector2 dirScreen = screenEnd - screenStart;
    float screenDistance = Mathf.Min(dirScreen.magnitude, maxLength);

    if (screenDistance <= 1f)
      return;

    RectTransform beamParent = laserBeam != null ? laserBeam.parent as RectTransform : null;
    Camera uiCamera = GetCanvasCamera();
    if (beamParent != null &&
        RectTransformUtility.ScreenPointToLocalPointInRectangle(beamParent, screenStart, uiCamera, out Vector2 localStart) &&
        RectTransformUtility.ScreenPointToLocalPointInRectangle(beamParent, screenEnd, uiCamera, out Vector2 localEnd))
    {
      Vector2 localDir = localEnd - localStart;
      float canvasScale = canvas != null ? Mathf.Max(canvas.scaleFactor, MinCanvasScale) : 1f;
      float maxLengthLocal = maxLength / canvasScale;
      float localDistance = Mathf.Min(localDir.magnitude, maxLengthLocal);

      if (localDistance <= 1f)
        return;

      float angle = Mathf.Atan2(localDir.y, localDir.x) * Mathf.Rad2Deg - 90f;
      laserBeam.localRotation = Quaternion.Euler(0, 0, angle);

      Vector2 size = laserBeam.sizeDelta;
      size.y = localDistance;
      laserBeam.sizeDelta = size;

      laserBeam.anchoredPosition = localStart;

      SetImpactPosition(screenEnd);
    }
    else
    {
      float angle = Mathf.Atan2(dirScreen.y, dirScreen.x) * Mathf.Rad2Deg - 90f;
      laserBeam.rotation = Quaternion.Euler(0, 0, angle);

      Vector2 size = laserBeam.sizeDelta;
      size.y = screenDistance;
      laserBeam.sizeDelta = size;

      laserImpactBGAnimation.position = worldEnd;
      laserImpactAnimation.position = worldEnd;
      laserBeam.position = worldStart;
    }
  }

  private void SetImpactPosition(Vector2 screenEnd)
  {
    Camera uiCamera = GetCanvasCamera();
    SetRectTransformScreenPosition(laserImpactAnimation, screenEnd, uiCamera);
    SetRectTransformScreenPosition(laserImpactBGAnimation, screenEnd, uiCamera);
  }

  private void SetRectTransformScreenPosition(RectTransform target, Vector2 screenPosition, Camera uiCamera)
  {
    if (target == null)
      return;

    RectTransform parent = target.parent as RectTransform;
    if (parent == null)
      return;

    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPosition, uiCamera, out Vector2 localPoint))
      target.anchoredPosition = localPoint;
  }

  private Camera GetCanvasCamera()
  {
    if (canvas == null)
      return worldCamera;

    if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
      return null;

    return canvas.worldCamera != null ? canvas.worldCamera : worldCamera;
  }

  private void ToggleLaserImpact(bool enable)
  {
    if (laserImpactBGAnimation != null)
      laserImpactBGAnimation.gameObject.SetActive(enable);
    if (laserImpactAnimation != null)
      laserImpactAnimation.gameObject.SetActive(enable);
  }

  // Sized once per locked fish: its own laserImpact.size, else the type default × its art size.
  private void UpdateLaserImpactScale()
  {
    if (!laserImpactBGAnimation.gameObject.activeInHierarchy ||
        !laserImpactAnimation.gameObject.activeInHierarchy ||
        LockedFish == null ||
        LockedFish.data == null)
      return;

    if (impactSizedFishId == LockedFish.Id)
      return;

    float bgSize = LockedFish.data.laserImpact != null ? LockedFish.data.laserImpact.size : 0f;
    Vector2 bgSizeDelta;
    if (bgSize > 0f)
    {
      bgSizeDelta = new Vector2(bgSize, bgSize);
    }
    else
    {
      float typeScale = FishManager.Instance != null
        ? FishManager.Instance.GetLaserImpactScale(LockedFish.data.fishType)
        : 1f;
      float fishScale = 1f;
      if (lockedFishRect != null)
      {
        float refSize = Mathf.Max(impactBgInitSize.x, impactBgInitSize.y);
        if (refSize > 0f)
          fishScale = Mathf.Max(lockedFishRect.sizeDelta.x, lockedFishRect.sizeDelta.y) / refSize;
      }
      bgSizeDelta = impactBgInitSize * typeScale * fishScale;
    }

    // The impact keeps its own aspect, scaled with the glow.
    float bgRef = Mathf.Max(impactBgInitSize.x, impactBgInitSize.y);
    float ratio = bgRef > 0f ? Mathf.Max(bgSizeDelta.x, bgSizeDelta.y) / bgRef : 1f;
    laserImpactBGAnimation.sizeDelta = bgSizeDelta;
    laserImpactAnimation.sizeDelta = impactInitSize * ratio * impactScaleFactor;
    impactSizedFishId = LockedFish.Id;
  }

  internal bool IsFishValidForBeam(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return false;

    if (fish.isDespawning || fish.PendingVisualDeath || fish.finalized)
      return false;

    if (!fish.gameObject.activeInHierarchy)
      return false;

    // Kill / Leave end Alive and turn picking off together.
    if (fish.State != FishState.Alive)
      return false;

    return fish.IsVisibleInViewport;
  }

  private BaseFish ResolveVariantTarget()
  {
    if (lockedVariant == null)
      return null;

    BaseFish closestFish = null;
    float closestSqrDistance = float.MaxValue;

    var fishes = FishManager.Instance.GetActiveFishes();
    for (int f = 0; f < fishes.Count; f++)
    {
      BaseFish fish = fishes[f];
      if (!IsFishValidForBeam(fish))
        continue;
      if (fish.data.variant != lockedVariant)
        continue;

      if (!hasLastLockedPosition)
        return fish;

      float sqrDistance = (fish.HitMidPoint - lastLockedPosition).sqrMagnitude;
      if (sqrDistance < closestSqrDistance)
      {
        closestSqrDistance = sqrDistance;
        closestFish = fish;
      }
    }

    return closestFish;
  }

  private void EnsureLaserActive(BaseFish fish)
  {
    if (LockedFish != fish || !laserActive)
    {
      LockedFish = fish;
      lockedFishRect = LockedFish.Rect;
      lastLockedPosition = LockedFish.HitMidPoint;
      hasLastLockedPosition = true;
      laserActive = true;
      laserBeam.gameObject.SetActive(true);
      ToggleLaserImpact(true);
    }
    else if (lockedFishRect == null || lockedFishRect.gameObject != LockedFish.gameObject)
    {
      lockedFishRect = LockedFish.Rect;
    }

    UpdateLaserImpactScale();
    float shotAlpha = GunManager.ShotAlpha(remote);
    float fishAlpha = LockedFish.data?.laserImpact != null && LockedFish.data.laserImpact.alpha > 0f
      ? Mathf.Clamp01(LockedFish.data.laserImpact.alpha)
      : 1f;
    ApplyAlpha(shotAlpha, shotAlpha * fishAlpha);
  }

  // The fish's laserImpact.alpha only touches the glow, never the beam.
  private void ApplyAlpha(float beamAlpha, float glowAlpha)
  {
    if (beamFade == null)
      return;
    if (beamAlpha != appliedBeamAlpha)
    {
      appliedBeamAlpha = beamAlpha;
      beamFade.alpha = beamAlpha;
    }
    if (glowAlpha != appliedGlowAlpha)
    {
      appliedGlowAlpha = glowAlpha;
      impactBgFade.alpha = glowAlpha;
    }
  }

  private static CanvasGroup FadeGroupOf(RectTransform rect)
  {
    if (!rect.TryGetComponent(out CanvasGroup group))
    {
      group = rect.gameObject.AddComponent<CanvasGroup>();
      group.interactable = false;
      group.blocksRaycasts = false;
    }
    return group;
  }

  private void TrySendHit()
  {
    if (LockedFish == null)
      return;

    if (Time.time >= nextAllowedDamageAnimationTime)
    {
      StartCoroutine(LockedFish.DamageAnimation(fishDamageColor));
      nextAllowedDamageAnimationTime = Time.time + minDamageAnimationInterval;
    }

    if (remote || Time.time < nextAllowedHitTime || pendingShots >= maxPendingShots)
      return;

    var socket = SocketIOManager.Instance;
    if (socket == null || !socket.CanShoot || !Playfield.IsReady)
      return;

    double now = ServerClock.NowMs;
    if (!LockedFish.IsHittable(now))
      return;

    if (!BetBalanceManager.Instance.CanAffordShot())
    {
      StopAndClear();
      return;
    }

    // The laser sends no FIRE: the server charges each SHOOT directly (a FIRE would charge twice).
    string bulletId = "laser_" + Guid.NewGuid().ToString("N").Substring(0, 12);
    string fishId = LockedFish.Id;
    int betIndex = BetBalanceManager.Instance.BetIndex;
    Vector2 origin = socket.SeatOrigin;
    Vector2 aimTarget = LockedFish.AimServerPointAt(now);

    pendingShots++;
    streamFishId = fishId;
    nextAllowedHitTime = Time.time + socket.FireIntervalFor(MLFGWeaponIds.Laser, fallbackHitInterval);

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"Laser {bulletId} -> {fishId} ({LockedFish.data?.variant}) at ({aimTarget.x:F0},{aimTarget.y:F0})");

    socket.SendShoot(MLFGWeaponIds.Laser, bulletId, origin, origin, aimTarget, 0, betIndex, fishId, now,
      _ => pendingShots = Mathf.Max(0, pendingShots - 1));
    AutoFishManager.Instance?.OnLocalShot(); // may stop the run (and this beam)
  }

  // Tells the server the beam stopped, once per stop. Moving to a new target is not a stop:
  // the next SHOOT just carries the new targetFishId.
  private void EndStream()
  {
    if (streamFishId == null)
      return;

    string fishId = streamFishId;
    streamFishId = null;
    // Also runs from OnDisable while exiting Play mode.
    if (SocketIOManager.Instance != null)
      SocketIOManager.Instance.SendLaserStop(fishId);
  }

  private void StartFiring()
  {
    isFiring = true;
  }

  // Opponent's laser tick (their shot_result): beam only, never sends anything. Each tick keeps
  // the beam up for RemoteBeamTimeout, so steady ticks look continuous and it goes away once they stop.
  // killed: the tick killed the fish, which is already dying by now (a one-tick kill would otherwise
  // never show the beam), so the beam lands on it until the next tick or RemoteKillHold.
  internal void PlayRemoteTick(BaseFish fish, bool killed)
  {
    bool holdOnKill = killed && IsDyingFishForBeam(fish);
    if (!holdOnKill && !IsFishValidForBeam(fish))
      return;

    remote = true;
    lockedVariant = null;
    EnsureLaserActive(fish);
    remoteBeamUntil = Time.time + RemoteBeamTimeout;
    remoteKillHoldUntil = holdOnKill ? Time.time + RemoteKillHold : 0f;
    if (holdOnKill)
    {
      remoteKillPoint = fish.GetAimPoint();
      DrawBeam(remoteKillPoint);
    }
    StartFiring();
  }

  // Effect kills (PendingVisualDeath) are left out: the effect plays instead of the beam.
  private static bool IsDyingFishForBeam(BaseFish fish)
  {
    return fish != null && fish.data != null && fish.State == FishState.Dying &&
      !fish.PendingVisualDeath && fish.gameObject.activeInHierarchy;
  }

  // game:laser_stopped from the opponent on this rig.
  internal void StopRemote()
  {
    if (!remote)
      return;
    // A kill with nothing left to beam is followed at once by laser_stopped; the hold ends the beam itself.
    if (remoteKillHoldUntil > 0f && Time.time < remoteKillHoldUntil)
      return;
    StopAndClear();
  }

  private void StopAndClear()
  {
    isFiring = false;
    remote = false;
    remoteKillHoldUntil = 0f;
    StopLaser();
    LockedFish = null;
    lockedFishRect = null;
    lockedVariant = null;
    hasLastLockedPosition = false;
  }

  // Server: this fish is gone. Drop it; Update moves to the next fish of the locked variant or
  // stops. serverStopped: the server already ended the stream (laser_stopped), so no LASER_STOP.
  internal void OnTargetLost(string fishId, bool serverStopped)
  {
    if (serverStopped && streamFishId == fishId)
      streamFishId = null;

    if (LockedFish == null || LockedFish.Id != fishId)
      return;

    lastLockedPosition = LockedFish.HitMidPoint;
    hasLastLockedPosition = true;
    LockedFish = null;
    lockedFishRect = null;
  }
}
