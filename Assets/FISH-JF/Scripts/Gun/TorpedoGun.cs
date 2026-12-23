using System;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

// The torpedo weapon. Lock mode: tap a fish to lock it and its kind, then fire until released.
// No-lock mode: one torpedo per tap. FIRE goes out on launch, SHOOT on impact (TorpedoShot).
internal class TorpedoGun : BaseGun
{
  private const float OwedShotGrace = 0.3f; // seconds past the cooldown an owed shot may still go out

  [Header("Recoil")]
  [Tooltip("How far the gun kicks back when firing (local units).")]
  [SerializeField] private float recoilDistance = 0.15f;
  [Tooltip("Seconds for the kick back.")]
  [SerializeField] private float recoilDuration = 0.08f;
  [Tooltip("Seconds for the gun to come back.")]
  [SerializeField] private float returnDuration = 0.12f;
  [Tooltip("How the kick back moves.")]
  [SerializeField] private Ease recoilEase = Ease.OutQuad;

  [Header("Muzzle Flash")]
  [Tooltip("Seconds for the muzzle flash to show.")]
  [SerializeField] private float muzzleFadeIn = 0.03f;
  [Tooltip("Seconds for the muzzle flash to hide.")]
  [SerializeField] private float muzzleFadeOut = 0.08f;
  [Tooltip("Seconds the muzzle flash stays fully on.")]
  [SerializeField] private float muzzleFadeInterval = 0.05f;

  [Header("Torpedo Fire Intervals")]
  [Tooltip("Seconds between torpedoes, used only until init sends the weapon's fireIntervalMs.")]
  [SerializeField] private float minFireCooldown = 0.25f;
  [Tooltip("Seconds before the lock can jump to another fish of the same kind.")]
  [SerializeField] private float variantSwitchCooldown = 0.35f;

  [Header("Torpedo Lock Visual")]
  [Tooltip("The lock-on ring shown on the target fish.")]
  [SerializeField] private RectTransform torpedoLockRect;
  [Tooltip("How big the lock ring starts before it shrinks onto the fish.")]
  [SerializeField] private float torpedoLockScaleMultiplier = 1.2f;
  [Tooltip("Seconds for the lock ring to shrink onto the fish.")]
  [SerializeField] private float torpedoLockScaleDuration = 0.2f;
  [Tooltip("Seconds for the lock ring to spin once.")]
  [SerializeField] private float torpedoLockRotateDuration = 1.25f;

  [Header("Torpedo Spawn Point")]
  [Tooltip("Where torpedoes start from.")]
  [SerializeField] private Transform torpedoSpawnPoint;

  private bool isFiring;
  // No-lock torpedo: one tap = one torpedo. A press that hasn't fired yet (e.g. tapped during the
  // cooldown) still owes its torpedo after the finger lifts; firing it ends the press.
  private bool pressShotOwed;
  private bool stopAfterOwedShot;
  private float owedShotDeadline;

  private string lockedVariant; // lock mode: the kind of fish the lock follows
  // The fish being shot. Fish are pooled, so it's also checked by id: a released fish reused for
  // a new spawn reads as no target.
  private BaseFish target;
  private string targetId;
  private Vector3 lastLockedPosition;
  private bool hasLastLockedPosition;
  private LockRing lockRing;

  private float nextAllowedFireTime;
  private float nextAllowedVariantSwitchTime;
  private Tween recoilTween;
  private Tween muzzleTween;
  private Image muzzleImage;
  private Vector3 initialLocalPos;

  private BaseFish CurrentTarget
  {
    get => target != null && target.Id == targetId ? target : null;
    set { target = value; targetId = value != null ? value.Id : null; }
  }

  internal void Awake()
  {
    initialLocalPos = transform.localPosition;
    muzzleImage = muzzle.GetComponent<Image>();
    if (muzzleImage != null)
      muzzleImage.color = new Color(1f, 1f, 1f, 0f);
    lockRing = new LockRing(torpedoLockRect, torpedoLockScaleMultiplier, torpedoLockScaleDuration, torpedoLockRotateDuration);
  }

  private void OnDisable()
  {
    StopAndClear();
  }

  internal override void Fire() { } // fires from Update while a target is held

  #region Input

  // Lock mode: the lock is decided when the pointer is released. A valid fish becomes the new
  // lock (its variant too); empty space or an invalid fish clears the lock and stops firing.
  internal void HandleRelease(BaseFish hitFish)
  {
    // Our jackpot wheel cleared the lock when it opened; no new lock until it closes.
    if (JackpotWheelManager.Instance != null && JackpotWheelManager.Instance.BlocksShots)
      return;

    if (!GunModeManager.Instance.IsValidTorpedoTarget(hitFish) || !IsFishValidForShot(hitFish))
    {
      StopAndClear();
      return;
    }

    if (hitFish != CurrentTarget)
      ClearLock(); // re-tapping the locked fish keeps its ring animation going
    ClearOwedShot();
    lockedVariant = hitFish.data.variant;
    CurrentTarget = hitFish;
    lastLockedPosition = hitFish.HitMidPoint;
    hasLastLockedPosition = true;
    nextAllowedVariantSwitchTime = Time.time + variantSwitchCooldown;
    UpdateTorpedoLockTarget(CurrentTarget);

    StartFiring();
  }

  // No-lock mode, pointer held: target this fish and fire at it until it dies, leaves or the
  // pointer is released. An invalid fish is ignored and the current target is kept.
  internal void UpdateUnlockedFire(BaseFish hitFish)
  {
    if (!GunModeManager.Instance.IsValidTorpedoTarget(hitFish) || !IsFishValidForShot(hitFish))
      return;

    // unlocked = no variant lock
    lockedVariant = null;
    CurrentTarget = hitFish;
    lastLockedPosition = hitFish.HitMidPoint;
    hasLastLockedPosition = true;
    ClearTorpedoLockVisual();

    pressShotOwed = true;
    stopAfterOwedShot = false;
    StartFiring();
  }

  // Pointer released. A press that hasn't fired yet still sends its one torpedo, as soon as the
  // cooldown allows (or gives up shortly after, if it can't: no balance, rate-limit pause).
  internal void StopFiring()
  {
    if (isFiring && pressShotOwed && lockedVariant == null && IsFishValidForShot(CurrentTarget))
    {
      stopAfterOwedShot = true;
      owedShotDeadline = Mathf.Max(Time.time, nextAllowedFireTime) + OwedShotGrace;
      return;
    }

    isFiring = false;
    ClearOwedShot();
  }

  private void ClearOwedShot()
  {
    pressShotOwed = false;
    stopAfterOwedShot = false;
  }

  internal void DisableTargetLock()
  {
    StopAndClear();
  }
  #endregion

  #region Loop

  private void Update()
  {
    MaintainLockTarget();

    if (!isFiring)
      return;

    if (stopAfterOwedShot && Time.time > owedShotDeadline)
    {
      GameLog.Info(LogCategory.Bullet, "Torpedo: tapped shot could not go out in time, dropped");
      isFiring = false;
      ClearOwedShot();
      return;
    }

    // The gun turns only while shooting, and tracks the target between shots.
    if (IsFishValidForShot(CurrentTarget))
      RotateGun(CurrentTarget.GetAimPoint());

    // Local cooldown; the server also enforces fireIntervalMs.
    if (Time.time < nextAllowedFireTime)
      return;

    if (!IsFishValidForShot(CurrentTarget))
    {
      if (lockedVariant != null)
        return;

      StopAndClear();
      return;
    }

    FireAtCurrentTarget();
  }

  internal void StartFiring()
  {
    isFiring = true;
  }
  #endregion

  #region Fire

  private void FireAtCurrentTarget()
  {
    if (!IsFishValidForShot(CurrentTarget))
    {
      BaseFish invalidTarget = CurrentTarget;
      CurrentTarget = null;
      if (lockRing?.Target == invalidTarget)
        ClearTorpedoLockVisual();
      if (lockedVariant != null)
        return;
      StopAndClear();
      return;
    }

    var socket = SocketIOManager.Instance;
    if (socket == null || !socket.CanShoot || !Playfield.IsReady)
      return;

    // Fish tide rush: lock mode waits (the lock stays); a no-lock tap still fires.
    if (lockedVariant != null && FishTideManager.Instance != null && FishTideManager.Instance.HoldsLockedFire)
      return;

    // The lock drops so the popup shows once instead of reopening every frame.
    if (!BetBalanceManager.Instance.CanAffordShot())
    {
      StopAndClear();
      return;
    }

    PlayMuzzleFlash();
    PlayRecoil();
    AudioController.Instance?.Play(Sfx.TorpedoLaunch);

    BaseFish fish = CurrentTarget;
    string bulletId = "torpedo_" + Guid.NewGuid().ToString("N").Substring(0, 12);
    int betIndex = BetBalanceManager.Instance.BetIndex;
    Vector2 origin = socket.SeatOrigin;
    Vector2 direction = (fish.AimServerPointAt(ServerClock.NowMs) - origin).normalized;
    float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
    var shot = new TorpedoShot(bulletId, fish.Id, origin, betIndex);

    TorpedoBulletView torpedo =
      TorpedoPool.Instance.GetFromPool();

    torpedo.transform.SetPositionAndRotation(
      torpedoSpawnPoint.position,
      Quaternion.identity
    );

    torpedo.Init(fish, shot);

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"Torpedo {bulletId} -> {fish.Id} ({fish.data?.variant}) angle {angle:F1}");
    socket.SendFire(MLFGWeaponIds.Torpedo, bulletId, origin, angle, betIndex, shot.OnFireAccepted, shot.OnFireRejected, fish.Id);

    // The server rejects a FIRE sooner than fireIntervalMs.
    nextAllowedFireTime = Time.time + socket.FireIntervalFor(MLFGWeaponIds.Torpedo, minFireCooldown);
    pressShotOwed = false;
    if (stopAfterOwedShot)
    {
      stopAfterOwedShot = false;
      isFiring = false;
    }
    AutoFishManager.Instance?.OnLocalShot();
  }

  // Opponent's torpedo (bullet_fired): visual only, never sends FIRE or SHOOT. The server already
  // accepted it, so it flies even at a fish that's dying or at the map edge here, unlike our own
  // shots; at a fish already released, it flies to where that fish was. Unknown fish: turn and flash.
  internal void PlayRemoteShot(BaseFish fish, string fishId, float serverAngle)
  {
    if (fish != null && (fish.finalized || fish.Id != fishId))
      fish = null;

    Vector3 aimPoint = default;
    bool hasTarget = fish != null
      || (FishManager.Instance != null && FishManager.Instance.TryGetFishSnapshot(fishId, null, out aimPoint, out _));
    if (fish != null)
      aimPoint = fish.GetAimPoint();

    if (hasTarget)
    {
      RotateGun(aimPoint);
    }
    else if (Playfield.IsReady)
    {
      float rad = serverAngle * Mathf.Deg2Rad;
      RotateGun(transform.position + Playfield.ServerDirToWorld(new Vector2(Mathf.Cos(rad), Mathf.Sin(rad))));
    }

    PlayMuzzleFlash();
    PlayRecoil();
    if (!hasTarget)
    {
      GameLog.Warn(LogCategory.Bullet, $"Opponent torpedo at unknown fish '{fishId}': no torpedo shown");
      return;
    }

    TorpedoBulletView torpedo = TorpedoPool.Instance.GetFromPool();
    torpedo.transform.SetPositionAndRotation(torpedoSpawnPoint.position, Quaternion.identity);
    torpedo.Init(fish, null, aimPoint); // no TorpedoShot, so no SHOOT on impact
  }

  private void PlayRecoil()
  {
    recoilTween?.Kill();

    Vector3 recoilDir = transform.localRotation * Vector3.down; // opposite of firing direction, in parent space

    recoilTween = transform
      .DOLocalMove(initialLocalPos + recoilDir * recoilDistance, recoilDuration)
      .SetEase(recoilEase)
      .OnComplete(() =>
      {
        transform
          .DOLocalMove(initialLocalPos, returnDuration)
          .SetEase(Ease.OutQuad);
      });
  }

  private void PlayMuzzleFlash()
  {
    if (muzzleImage == null)
      return;

    muzzleTween?.Kill();

    muzzleTween = DOTween.Sequence()
      .Append(muzzleImage.DOFade(1f, muzzleFadeIn))
      .AppendInterval(muzzleFadeInterval)
      .Append(muzzleImage.DOFade(0f, muzzleFadeOut));
  }
  #endregion

  #region Target resolution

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
      if (!IsFishValidForShot(fish))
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

  internal bool IsFishValidForShot(BaseFish fish)
  {
    if (fish == null || fish.data == null)
      return false;

    if (fish.isDespawning || fish.PendingVisualDeath || fish.finalized)
      return false;

    if (!fish.gameObject.activeInHierarchy)
      return false;

    if (fish is EffectFish effectFish && !effectFish.IsTorpedoTargetable)
      return false;

    return fish.IsVisibleInViewport;
  }
  #endregion

  #region Backend callback

  internal void OnFishKilled(BaseFish fish)
  {
    if (CurrentTarget == fish)
    {
      lastLockedPosition = fish.HitMidPoint;
      hasLastLockedPosition = true;
      CurrentTarget = null;
      if (Time.time < nextAllowedVariantSwitchTime)
      {
        if (lockRing?.Target == fish)
          ClearTorpedoLockVisual();
        return;
      }

      BaseFish resolved = ResolveVariantTarget();
      if (resolved != null)
      {
        CurrentTarget = resolved;
        nextAllowedVariantSwitchTime = Time.time + variantSwitchCooldown;
        UpdateTorpedoLockTarget(CurrentTarget);
        return;
      }

      if (lockRing?.Target == fish)
        ClearTorpedoLockVisual();
    }
  }

  // Server: this fish is gone. Same as a kill (moves to the next fish of the locked variant).
  internal void OnTargetLost(string fishId)
  {
    if (CurrentTarget != null && CurrentTarget.Id == fishId)
      OnFishKilled(CurrentTarget);
  }

  internal BaseFish GetLockedFish()
  {
    return CurrentTarget;
  }

  private void StopAndClear()
  {
    isFiring = false;
    ClearOwedShot();
    CurrentTarget = null;
    lockedVariant = null;
    hasLastLockedPosition = false;
    ClearTorpedoLockVisual();
  }

  private void ClearLock()
  {
    CurrentTarget = null;
    lockedVariant = null;
    hasLastLockedPosition = false;
    ClearTorpedoLockVisual();
  }


  private void MaintainLockTarget()
  {
    if (lockedVariant == null)
    {
      ClearTorpedoLockVisual();
      return;
    }

    if (IsFishValidForShot(CurrentTarget))
    {
      lastLockedPosition = CurrentTarget.HitMidPoint;
      hasLastLockedPosition = true;
      UpdateTorpedoLockTarget(CurrentTarget);
      return;
    }

    if (CurrentTarget != null)
    {
      lastLockedPosition = CurrentTarget.HitMidPoint;
      hasLastLockedPosition = true;
    }
    CurrentTarget = null;
    UpdateTorpedoLockTarget(null);

    if (Time.time < nextAllowedVariantSwitchTime)
      return;

    BaseFish resolved = ResolveVariantTarget();
    if (resolved == null)
      return;

    if (resolved != CurrentTarget)
      nextAllowedVariantSwitchTime = Time.time + variantSwitchCooldown;

    CurrentTarget = resolved;
    UpdateTorpedoLockTarget(CurrentTarget);
  }

  private void UpdateTorpedoLockTarget(BaseFish target) => lockRing?.Track(target);

  private void ClearTorpedoLockVisual() => lockRing?.Clear();
  #endregion
}
