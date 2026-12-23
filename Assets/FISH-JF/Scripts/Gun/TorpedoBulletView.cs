using System.Collections;
using UnityEngine;

// One torpedo's FIRE/SHOOT state. Lives apart from the pooled view, because the FIRE ack can
// arrive after the view has finished and been reused. SHOOT goes out once both the FIRE ack
// and the impact have happened, stamped with the impact time.
internal class TorpedoShot
{
  internal readonly string BulletId;
  internal readonly string FishId;
  internal readonly Vector2 Origin;
  internal readonly int BetIndex;
  private readonly int roomEpoch; // the room it was fired in (SocketIOManager.RoomEpoch)

  internal bool Rejected { get; private set; }
  private bool accepted;
  private bool impacted;
  private bool settled;
  private double impactTs;
  private Vector2 aimTarget;
  private string hitFishId;

  internal TorpedoShot(string bulletId, string fishId, Vector2 origin, int betIndex)
  {
    BulletId = bulletId;
    FishId = fishId;
    Origin = origin;
    BetIndex = betIndex;
    roomEpoch = SocketIOManager.Instance != null ? SocketIOManager.Instance.RoomEpoch : 0;
  }

  internal void OnFireAccepted()
  {
    accepted = true;
    TrySettle();
  }

  internal void OnFireRejected()
  {
    Rejected = true;
  }

  // hitFishId is null when the target died or left before the torpedo got there. SHOOT still
  // names the locked target, so the server can refund it (REFUND) if the fish is gone.
  internal void OnImpact(double ts, Vector2 serverAimTarget, string fishId)
  {
    if (impacted)
      return;
    impacted = true;
    impactTs = ts;
    aimTarget = serverAimTarget;
    hitFishId = fishId;
    TrySettle();
  }

  private void TrySettle()
  {
    if (settled || Rejected || !accepted || !impacted)
      return;
    settled = true;

    // Fired in the room we left: the new room doesn't know this bullet, so it's never settled.
    var socket = SocketIOManager.Instance;
    if (socket == null || !socket.IsCurrentRoom(roomEpoch))
    {
      GameLog.Info(LogCategory.Bullet, $"{BulletId} was fired before the hall switch: no SHOOT");
      return;
    }

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"Torpedo {BulletId} impact -> {hitFishId ?? "miss"} at ({aimTarget.x:F0},{aimTarget.y:F0})");
    socket.SendShoot(MLFGWeaponIds.Torpedo, BulletId, Origin, Origin, aimTarget, 0, BetIndex, hitFishId ?? FishId, impactTs);
  }
}

[RequireComponent(typeof(ImageAnimation))]
internal class TorpedoBulletView : MonoBehaviour
{
  private enum Phase { Phase1, Phase2, Finished }

  [Header("Phase 1")]
  [Tooltip("Seconds for the first part of the flight (the launch).")]
  [SerializeField] float phase1Duration = 0.18f;
  [Tooltip("How far the launch goes, as a part of the full distance.")]
  [SerializeField, Range(0f, 1f)] float phase1DistanceFactor = 0.2f;
  [Tooltip("Part of the launch used to get back to normal size.")]
  [SerializeField, Range(0f, 1f)] float phase1HeightRestoreDistanceFactor = 0.3f;
  [Tooltip("How much the torpedo grows during the launch (0.8 = 80%).")]
  [SerializeField] float pulseAmount = 0.8f;

  [Header("Phase 2")]
  [Tooltip("Speed of the second part, flying to the target (world units per second).")]
  [SerializeField] float phase2Speed = 12f;
  [Tooltip("Safety limit: max seconds for the second part.")]
  [SerializeField] float maxLifetime = 0.6f;
  [Tooltip("Counts as a hit when this close to the target (world units).")]
  [SerializeField] float hitDistance = 0.1f;
  [Tooltip("Part of the last flight where the torpedo shrinks back.")]
  [SerializeField, Range(0f, 1f)] float phase2ScaleDownDistanceFactor = 0.2f;

  [Header("Visuals")]
  [Tooltip("Back view frames, played while flying.")]
  [SerializeField] Sprite[] backAnim;
  [Tooltip("Torpedo frame speed: 1 = the whole loop in frameCount/24 s; higher is faster.")]
  [SerializeField] float animSpeed = 19f;
  [Tooltip("How fast the torpedo turns to face the target (degrees per second).")]
  [SerializeField] float rotationSpeed = 720f;

  [Header("On Fish Hit")]
  [Tooltip("Flash color on a fish when the torpedo hits it.")]
  [SerializeField] private Color fishDamageColor = new Color(1f, 0.35f, 0.35f, 1f);

  private ImageAnimation anim;
  private Camera worldCamera; // Camera.main, looked up once
  private RectTransform rectTransform;
  private float initialHeight;
  private BaseFish target;
  private string targetFishId; // fish are pooled: target may be reused for another fish mid-flight
  private Vector3 lastKnownTargetPos;
  private Vector3 startPos;
  private Vector3 phase1End;
  private Vector3 phase2StartPos;
  private Vector3 fireDir;

  private float phase1Speed;
  private float phase1Distance;
  private float phase2TotalDistance;
  private float timer;
  private Phase phase;
  private bool finished;
  private TorpedoShot shot;
  private bool opponent;

  #region Init

  private void Awake()
  {
    rectTransform = GetComponent<RectTransform>();
    if (rectTransform != null)
      initialHeight = rectTransform.sizeDelta.y;
  }

  // aimPoint: where to fly when there's no fish (an opponent's target already released here).
  internal void Init(BaseFish fish, TorpedoShot torpedoShot, Vector3? aimPoint = null)
  {
    anim = GetComponent<ImageAnimation>();
    anim.OnAnimationComplete = null;

    shot = torpedoShot;
    opponent = torpedoShot == null; // only opponents' torpedoes fly without a shot to settle
    SetAlpha(anim.rendererDelegate, GunManager.OpponentAlpha(opponent));
    target = fish;
    targetFishId = fish != null ? fish.Id : null;
    target?.RegisterIncomingTorpedo();
    startPos = transform.position;

    lastKnownTargetPos = fish != null ? fish.GetAimPoint() : aimPoint ?? startPos;
    fireDir = (lastKnownTargetPos - startPos).normalized;
    if (fireDir.sqrMagnitude <= 0.0001f)
      fireDir = Vector3.up; // target right on the muzzle: a zero direction would break transform.up

    float dist = Vector3.Distance(startPos, lastKnownTargetPos);
    phase1Distance = dist * phase1DistanceFactor;
    phase1Speed = phase1Distance / Mathf.Max(phase1Duration, 0.0001f);
    phase1End = startPos + fireDir * phase1Distance;

    float backAnimSpeed = GetBackAnimSpeedForPhase1();
    anim.SetAnimationData(backAnim, backAnimSpeed, false);
    anim.StartAnimation();

    SetHeight(0f);

    timer = 0f;
    phase = Phase.Phase1;
    finished = false;

    gameObject.SetActive(true);
  }
  #endregion

  #region Update

  void Update()
  {
    if (finished) return;

    // FIRE refused: nothing was charged, so the torpedo just disappears.
    if (shot != null && shot.Rejected)
    {
      Finish();
      return;
    }

    if (phase == Phase.Phase1)
      UpdatePhase1();
    else if (phase == Phase.Phase2)
      UpdatePhase2();
  }
  #endregion

  #region Phase 1

  void UpdatePhase1()
  {
    transform.position = Vector3.MoveTowards(
      transform.position,
      phase1End,
      phase1Speed * Time.deltaTime
    );

    transform.up = fireDir;
    UpdateHeightRestore();
    UpdatePulse();

    if (Vector3.Distance(transform.position, phase1End) <= 0.01f)
      BeginPhase2();
  }

  void UpdatePulse()
  {
    if (phase1Distance <= Mathf.Epsilon)
    {
      transform.localScale = Vector3.one;
      return;
    }

    float traveled = Vector3.Distance(startPos, transform.position);
    float progress = Mathf.Clamp01(traveled / phase1Distance);
    float scale = Mathf.Lerp(1f, 1f + pulseAmount, progress);
    transform.localScale = Vector3.one * scale;
  }

  void UpdateHeightRestore()
  {
    if (rectTransform == null)
      return;

    if (phase1Distance <= Mathf.Epsilon)
    {
      SetHeight(initialHeight);
      return;
    }

    float traveled = Vector3.Distance(startPos, transform.position);
    float progress = Mathf.Clamp01(traveled / phase1Distance);
    float restoreProgress = phase1HeightRestoreDistanceFactor <= Mathf.Epsilon
      ? 1f
      : Mathf.Clamp01(progress / phase1HeightRestoreDistanceFactor);
    float height = Mathf.Lerp(0f, initialHeight, restoreProgress);
    SetHeight(height);
  }
  #endregion

  #region Phase 2

  void BeginPhase2()
  {
    phase2StartPos = transform.position;
    phase2TotalDistance = Vector3.Distance(phase2StartPos, lastKnownTargetPos);

    phase = Phase.Phase2;
    timer = 0f;
  }

  void UpdatePhase2()
  {
    timer += Time.deltaTime;
    UpdatePhase2Scale();

    if (timer >= maxLifetime)
    {
      ReportImpact();
      Explode(transform.position);
      Finish();
      return;
    }

    // Follow the fish while it lives. Once it dies, the last position is where it died, and the
    // torpedo flies there and explodes.
    if (IsSameLiveTarget())
      lastKnownTargetPos = GetEdgeClampedTargetPos(target);

    Vector3 toTarget = lastKnownTargetPos - transform.position;
    float dist = toTarget.magnitude;

    if (dist <= hitDistance)
    {
      ReportImpact();
      bool sameFish = IsSameFish();
      if (sameFish)
      {
        target.OnTorpedoImpact();
        StartCoroutine(target.DamageAnimation(fishDamageColor));
      }

      Explode(lastKnownTargetPos);
      Finish();
      return;
    }

    Vector3 dir = toTarget.normalized;

    // Never step past the target: a full speed * dt step can be wider than the hit window (at
    // 30 fps it is), and then the torpedo flips back and forth across the fish every frame,
    // spinning in place until maxLifetime. Landing exactly on the target counts as a hit next frame.
    transform.position = Vector3.MoveTowards(transform.position, lastKnownTargetPos, phase2Speed * Time.deltaTime);

    Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
    transform.rotation = Quaternion.RotateTowards(
      transform.rotation,
      rot,
      rotationSpeed * Time.deltaTime
    );
  }

  void UpdatePhase2Scale()
  {
    if (phase2ScaleDownDistanceFactor <= Mathf.Epsilon)
    {
      transform.localScale = Vector3.one;
      return;
    }

    float traveled = Vector3.Distance(phase2StartPos, transform.position);
    float scaleDownDistance = Mathf.Max(
      phase2TotalDistance * phase2ScaleDownDistanceFactor,
      0.001f
    );
    float progress = Mathf.Clamp01(traveled / scaleDownDistance);
    float scale = Mathf.Lerp(1f + pulseAmount, 1f, progress);
    transform.localScale = Vector3.one * scale;
  }

  float GetBackAnimSpeedForPhase1()
  {
    if (backAnim == null || backAnim.Length == 0)
      return animSpeed;

    if (phase1Duration <= Mathf.Epsilon)
      return animSpeed;

    const float idealFrameRate = 0.0416666679f;
    float frameCount = backAnim.Length;
    return (idealFrameRate * frameCount * frameCount) / phase1Duration;
  }
  #endregion

  #region Helpers

  // Still the fish this torpedo was fired at (not a pooled object reused for a new spawn).
  bool IsSameFish() => target != null && target.Id == targetFishId;

  bool IsSameLiveTarget() => IsSameFish() && target.State == FishState.Alive;

  // Settles the shot: a hit if the target fish is still alive (and still the same fish, since
  // fish are pooled), otherwise a miss at the torpedo's aim point.
  void ReportImpact()
  {
    if (shot == null)
      return;

    double now = ServerClock.NowMs;
    bool hit = target != null && target.Id == shot.FishId && target.IsHittable(now);
    Vector2 aim = hit ? target.AimServerPointAt(now) : Playfield.WorldToServer(lastKnownTargetPos);
    shot.OnImpact(now, aim, hit ? shot.FishId : null);
    shot = null;
  }

  Vector3 GetEdgeClampedTargetPos(BaseFish fish)
  {
    if (worldCamera == null)
      worldCamera = Camera.main;
    Camera cam = worldCamera;
    Vector3 vp = cam.WorldToViewportPoint(fish.GetAimPoint());

    vp.x = Mathf.Clamp(vp.x, 0.01f, 0.99f);
    vp.y = Mathf.Clamp(vp.y, 0.01f, 0.99f);

    return cam.ViewportToWorldPoint(vp);
  }

  void Explode(Vector3 pos)
  {
    OrientationChange.Instance?.ShakePlayfield();
    if (!opponent)
      AudioController.Instance?.Play(Sfx.TorpedoImpact);
    var blast = BlastAnimationPool.Instance.GetFromPool();
    blast.transform.SetPositionAndRotation(pos, Playfield.Upright);
    SetAlpha(blast.rendererDelegate, GunManager.OpponentAlpha(opponent));
    blast.PlayOnce(() =>
    {
      // The pool is shared with the crab's torpedoes, which never set the opacity.
      SetAlpha(blast.rendererDelegate, 1f);
      if (BlastAnimationPool.Instance != null)
        BlastAnimationPool.Instance.ReturnToPool(blast);
    });
  }

  // Hall switch: every torpedo in flight, ours and opponents', vanishes without settling.
  internal static void StopAll()
  {
    if (TorpedoPool.Instance == null)
      return;
    foreach (var torpedo in TorpedoPool.Instance.InUseSnapshot())
      torpedo.Finish();
  }

  void Finish()
  {
    if (finished) return;
    finished = true;

    anim.OnAnimationComplete = null;
    anim.StopAnimation();
    if (IsSameFish())
      target.UnregisterIncomingTorpedo();
    target = null;
    targetFishId = null;
    shot = null;
    SetHeight(0f);

    StartCoroutine(ReturnNextFrame());
  }

  IEnumerator ReturnNextFrame()
  {
    yield return null;
    TorpedoPool.Instance.ReturnToPool(this);
  }

  private void SetHeight(float height)
  {
    if (rectTransform == null)
      return;

    Vector2 size = rectTransform.sizeDelta;
    size.y = height;
    rectTransform.sizeDelta = size;
  }

  private static void SetAlpha(UnityEngine.UI.Graphic graphic, float alpha)
  {
    if (graphic == null)
      return;
    Color color = graphic.color;
    color.a = alpha;
    graphic.color = color;
  }
  #endregion
}
