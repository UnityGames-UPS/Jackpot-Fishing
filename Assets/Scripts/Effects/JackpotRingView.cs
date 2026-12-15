using System;
using DG.Tweening;
using UnityEngine;

// The jackpot rainbow ring (JackpotRainbowRingImage prefab): pops in where the jackpot fish died,
// with its coin flip looping, holds, then flies to our seat, where the wheel takes over.
// JackpotWheelManager drives it; it returns itself to the pool.
internal class JackpotRingView : MonoBehaviour
{
  [Header("Parts")]
  [Tooltip("The coin flip inside the ring. Loops while the ring shows.")]
  [SerializeField] private ImageAnimation coinFlip;

  private Sequence sequence;
  private JackpotRingPool pool;

  // Pops in at start (popSeconds), holds until holdSeconds, flies to target (flySeconds), then
  // calls onArrived. The ring stays (full size) until Shrink.
  internal void Play(JackpotRingPool owner, Vector3 start, Vector3 target,
    float popSeconds, float holdSeconds, float flySeconds, Action onArrived)
  {
    pool = owner;
    Kill();
    transform.position = start;
    target.z = start.z; // the target may be on the other canvas
    transform.localScale = Vector3.zero;
    if (coinFlip)
    {
      coinFlip.doLoopAnimation = true;
      coinFlip.StartAnimation();
    }

    sequence = DOTween.Sequence()
      .Append(transform.DOScale(1f, Mathf.Max(0.01f, popSeconds)).SetEase(Ease.OutBack))
      .AppendInterval(Mathf.Max(0f, holdSeconds))
      .Append(transform.DOMove(target, Mathf.Max(0.01f, flySeconds)).SetEase(Ease.InOutSine))
      .OnComplete(() => { sequence = null; onArrived?.Invoke(); });
  }

  // Scales to 0, then goes back to the pool.
  internal void Shrink(float seconds)
  {
    Kill();
    sequence = DOTween.Sequence()
      .Append(transform.DOScale(0f, Mathf.Max(0.01f, seconds)).SetEase(Ease.InBack))
      .OnComplete(() => { sequence = null; Release(); });
  }

  // Back to the pool at once (wheel closed early).
  internal void Release()
  {
    Kill();
    if (coinFlip)
      coinFlip.StopAnimation();
    if (pool != null && gameObject.activeSelf)
      pool.ReturnToPool(this);
    pool = null;
  }

  private void Kill()
  {
    sequence?.Kill();
    sequence = null;
    transform.DOKill();
  }

  private void OnDisable() => Kill();
}
