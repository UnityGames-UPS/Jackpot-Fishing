using System.Collections;
using UnityEngine;

internal class ImmortalFish : BaseFish
{
  private Coroutine speedPulseRoutine;
  private Coroutine winAnimSpeedRoutine;
  [Tooltip("Bubble burst played after the win.")]
  [SerializeField] private ImageAnimation bubbleSpreadAnim;
  [Tooltip("How much faster the fish animates when it pays out.")]
  [SerializeField] private float winAnimSpeedMultiplier = 3f;
  [Tooltip("Seconds the fast animation lasts.")]
  [SerializeField] private float winAnimSpeedDuration = 1.2f;
  [Header("Treasure Bowl Bucket")]
  [Tooltip("Treasure bowl only: where the win bucket jumps out, relative to the fish's pivot. " +
    "Fish-local, so it follows the fish's turn and flip: +Y is the fish's back, +X is toward the tail.")]
  [SerializeField] private Vector2 bucketOrigin = new Vector2(0f, 40f);

  private const string TreasureBowlVariant = "treasure_bowl";

  internal bool BucketAnimPlaying { get; private set; }

  // World position of the bucket origin, on the fish's back.
  internal Vector3 BucketOriginWorld => transform.TransformPoint(bucketOrigin);

  internal void SetBucketAnimPlaying(bool isPlaying)
  {
    BucketAnimPlaying = isPlaying;
  }

  // Treasure bowl win: the bucket jumps out of the turtle's back. One at a time per fish.
  internal void PlayTreasureBucket()
  {
    if (data == null || data.variant != TreasureBowlVariant || BucketAnimPlaying)
      return;

    var pool = ImmortalBucketAnimPool.Instance;
    var bucketAnim = pool != null ? pool.GetFromPool() : null;
    if (bucketAnim == null)
    {
      GameLog.Warn(LogCategory.Fish, $"Treasure bowl {Id}: no bucket animation in the pool");
      return;
    }

    // The fish is pooled: only clear the flag if it is still the same fish when the bucket ends.
    string fishId = Id;
    BucketAnimPlaying = true;
    bucketAnim.Play(this, () =>
    {
      if (Id == fishId)
        BucketAnimPlaying = false;
    });
  }
  internal override void Initialize(FishData data)
  {
    base.Initialize(data);
    StartSquidPulse();
  }

  // ML-JF spawns go through InitializeFromServer, which never calls Initialize.
  protected override void OnServerSpawned()
  {
    StartSquidPulse();
  }

  // Spine fish with a cueTime get their bubbles from the swim loop (OnSpineCue); the sprite-frame
  // king squid keeps the old fixed timer.
  private void StartSquidPulse()
  {
    if (data.variant == "king_squid" && !HasSpineCue)
      speedPulseRoutine = StartCoroutine(OctopusSpeedPulse());
  }

  private IEnumerator OctopusSpeedPulse()
  {
    while (true)
    {
      yield return new WaitForSecondsRealtime(1.5f);
      if (!IsRoomFrozen)
        PlayBubbleSpread();
    }
  }

  protected override void OnSpineCue() => PlayBubbleSpread();

  private void PlayBubbleSpread()
  {
    if (bubbleSpreadAnim == null)
      return;

    bubbleSpreadAnim.OnAnimationComplete = null;
    bubbleSpreadAnim.OnAnimationComplete = () =>
    {
      bubbleSpreadAnim.gameObject.SetActive(false);
    };

    bubbleSpreadAnim.gameObject.SetActive(true);
    bubbleSpreadAnim.StopAnimation();
    bubbleSpreadAnim.StartAnimation();
  }

  internal void TriggerWinAnimSpeedBoost()
  {
    if (winAnimSpeedRoutine != null)
      StopCoroutine(winAnimSpeedRoutine);
    winAnimSpeedRoutine = StartCoroutine(WinAnimSpeedBoost());
  }

  private IEnumerator WinAnimSpeedBoost()
  {
    SetAnimationSpeedMultiplier(winAnimSpeedMultiplier);
    yield return new WaitForSecondsRealtime(winAnimSpeedDuration);
    SetAnimationSpeedMultiplier(1f);
    winAnimSpeedRoutine = null;
  }


  internal override void ResetFish()
  {
    base.ResetFish();
    if(speedPulseRoutine != null)
    {
      StopCoroutine(speedPulseRoutine);
      speedPulseRoutine = null;
    }
    BucketAnimPlaying = false;
    bubbleSpreadAnim.OnAnimationComplete = null;
    bubbleSpreadAnim.StopAnimation();
    bubbleSpreadAnim.gameObject.SetActive(false);
    if (winAnimSpeedRoutine != null)
    {
      StopCoroutine(winAnimSpeedRoutine);
      winAnimSpeedRoutine = null;
    }
    SetAnimationSpeedMultiplier(1f);
  }

#if UNITY_EDITOR
  // Select the fish in the Scene view to see where the treasure bowl bucket starts.
  private void OnDrawGizmosSelected()
  {
    Gizmos.color = Color.magenta;
    Gizmos.DrawWireSphere(BucketOriginWorld, 12f * transform.lossyScale.y);
  }
#endif
}
