using System.Collections;
using UnityEngine;

// A torpedo fired by the torpedo crab (torpedo_crab) at a position: launch, then fly to it.
[RequireComponent(typeof(ImageAnimation))]
internal class CrabTorpedoBulletView : MonoBehaviour
{
  private enum Phase { Phase1, Phase2, Finished }

  [Header("Phase 1")]
  [Tooltip("Seconds for the first part of the flight (the launch).")]
  [SerializeField] private float phase1Duration = 0.18f;
  [Tooltip("How far the launch goes, as a part of the full distance.")]
  [SerializeField, Range(0f, 1f)] private float phase1DistanceFactor = 0.2f;
  [Tooltip("Part of the launch used to get back to normal size.")]
  [SerializeField, Range(0f, 1f)] private float phase1HeightRestoreDistanceFactor = 0.3f;
  [Tooltip("How much the torpedo grows during the launch (0.8 = 80%).")]
  [SerializeField] private float pulseAmount = 0.8f;

  [Header("Phase 2")]
  [Tooltip("Speed of the second part, flying to the target (world units per second).")]
  [SerializeField] private float phase2Speed = 12f;
  [Tooltip("Safety limit: max seconds for the second part.")]
  [SerializeField] private float maxLifetime = 0.6f;
  [Tooltip("Counts as a hit when this close to the target (world units).")]
  [SerializeField] private float hitDistance = 0.1f;
  [Tooltip("Part of the last flight where the torpedo shrinks back.")]
  [SerializeField, Range(0f, 1f)] private float phase2ScaleDownDistanceFactor = 0.2f;

  [Header("Visuals")]
  [Tooltip("Back view frames, played while flying.")]
  [SerializeField] private Sprite[] backAnim;
  [Tooltip("Torpedo frame speed: 1 = the whole loop in frameCount/24 s; higher is faster.")]
  [SerializeField] private float animSpeed = 19f;
  [Tooltip("How fast the torpedo turns to face the target (degrees per second).")]
  [SerializeField] private float rotationSpeed = 720f;
  [Tooltip("Size of the coin blast when it lands.")]
  [SerializeField] private float coinBlastScaleMultiplier = 1f;

  private ImageAnimation anim;
  private RectTransform rectTransform;
  private float initialHeight;
  private System.Action<Vector3> onHit;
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
  private float coinBlastAlpha = 1f;

  private void Awake()
  {
    rectTransform = GetComponent<RectTransform>();
    if (rectTransform != null)
      initialHeight = rectTransform.sizeDelta.y;
  }

  internal void InitToPosition(Vector3 targetPos, System.Action<Vector3> onHitCallback)
  {
    InitInternal(onHitCallback, targetPos);
  }

  internal void SetCoinBlastScaleMultiplier(float multiplier)
  {
    coinBlastScaleMultiplier = Mathf.Max(0.01f, multiplier);
  }

  // Set on every launch (pooled): an opponent's coin blasts are faded.
  internal void SetCoinBlastAlpha(float alpha) => coinBlastAlpha = alpha;

  private void InitInternal(System.Action<Vector3> onHitCallback, Vector3 targetPos)
  {
    anim = GetComponent<ImageAnimation>();
    anim.OnAnimationComplete = null;

    onHit = onHitCallback;
    startPos = transform.position;

    lastKnownTargetPos = targetPos;
    fireDir = (lastKnownTargetPos - startPos).normalized;
    if (fireDir.sqrMagnitude <= 0.0001f)
      fireDir = Vector3.up;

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

    PlayBlast(transform.position);
    gameObject.SetActive(true);
  }

  private void Update()
  {
    if (finished)
      return;

    if (phase == Phase.Phase1)
      UpdatePhase1();
    else if (phase == Phase.Phase2)
      UpdatePhase2();
  }

  private void UpdatePhase1()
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

  private void UpdatePulse()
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

  private void UpdateHeightRestore()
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

  private void BeginPhase2()
  {
    phase2StartPos = transform.position;
    phase2TotalDistance = Vector3.Distance(phase2StartPos, lastKnownTargetPos);

    phase = Phase.Phase2;
    timer = 0f;
  }

  private void UpdatePhase2()
  {
    timer += Time.deltaTime;
    UpdatePhase2Scale();

    if (timer >= maxLifetime)
    {
      ResolveImpact(transform.position);
      return;
    }

    Vector3 toTarget = lastKnownTargetPos - transform.position;
    float dist = toTarget.magnitude;

    if (dist <= hitDistance)
    {
      ResolveImpact(lastKnownTargetPos);
      return;
    }

    Vector3 dir = toTarget.normalized;

    // Never step past the target: at low frame rates (30 fps on mobile) a full speed * dt step
    // is wider than the hit window, and the torpedo flips back and forth across its landing point
    // every frame until maxLifetime. Same as TorpedoBulletView. Landing exactly on it hits next frame.
    transform.position = Vector3.MoveTowards(transform.position, lastKnownTargetPos, phase2Speed * Time.deltaTime);

    Quaternion rot = Quaternion.LookRotation(Vector3.forward, dir);
    transform.rotation = Quaternion.RotateTowards(
      transform.rotation,
      rot,
      rotationSpeed * Time.deltaTime
    );
  }

  private void UpdatePhase2Scale()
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

  private float GetBackAnimSpeedForPhase1()
  {
    if (backAnim == null || backAnim.Length == 0)
      return animSpeed;

    if (phase1Duration <= Mathf.Epsilon)
      return animSpeed;

    const float idealFrameRate = 0.0416666679f;
    float frameCount = backAnim.Length;
    return (idealFrameRate * frameCount * frameCount) / phase1Duration;
  }

  // Same explosion as the player torpedo; plays at launch and where the torpedo lands.
  private void PlayBlast(Vector3 pos)
  {
    if (BlastAnimationPool.Instance == null)
      return;

    var blast = BlastAnimationPool.Instance.GetFromPool();
    blast.transform.SetPositionAndRotation(pos, Quaternion.identity);
    blast.PlayOnce(() =>
    {
      if (BlastAnimationPool.Instance != null)
        BlastAnimationPool.Instance.ReturnToPool(blast);
    });
  }

  private void ResolveImpact(Vector3 pos)
  {
    if (onHit != null)
      onHit(pos);

    PlayBlast(pos);
    OrientationChange.Instance?.ShakePlayfield();
    PlayCoinBlast(pos);
    Finish();
  }

  private void PlayCoinBlast(Vector3 pos)
  {
    if (CoinBlastAnimPool.Instance == null)
      return;

    var coinAnimation = CoinBlastAnimPool.Instance.GetFromPool();
    coinAnimation.transform.SetPositionAndRotation(pos, Quaternion.identity);
    coinAnimation.transform.localScale = Vector3.one * coinBlastScaleMultiplier;
    coinAnimation.SetAlpha(coinBlastAlpha);
  }

  private void Finish()
  {
    if (finished)
      return;

    finished = true;
    anim.OnAnimationComplete = null;
    anim.StopAnimation();
    onHit = null;
    SetHeight(0f);

    StartCoroutine(ReturnNextFrame());
  }

  private IEnumerator ReturnNextFrame()
  {
    yield return null;
    if (CrabTorpedoPool.Instance != null)
      CrabTorpedoPool.Instance.ReturnToPool(this);
  }

  private void SetHeight(float height)
  {
    if (rectTransform == null)
      return;

    Vector2 size = rectTransform.sizeDelta;
    size.y = height;
    rectTransform.sizeDelta = size;
  }
}
