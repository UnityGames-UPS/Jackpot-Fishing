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
  internal bool BucketAnimPlaying { get; private set; }

  internal void SetBucketAnimPlaying(bool isPlaying)
  {
    BucketAnimPlaying = isPlaying;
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
}
