using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using System;
using DG.Tweening;

// Sprite-frame animation on a UI Image (fish, torpedoes, effects).
internal class ImageAnimation : MonoBehaviour
{
  internal enum ImageState
  {
    NONE,
    PLAYING,
    PAUSED
  }
  internal RectTransform rect;
  internal ImageState currentAnimationState;
  [Tooltip("The frames to play, in order.")]
  [SerializeField] internal List<Sprite> textureArray;
  [Tooltip("The image that shows the frames. Empty = this object.")]
  [SerializeField] internal Image rendererDelegate;
  [Tooltip("On = play again from the start when done.")]
  [SerializeField] internal bool doLoopAnimation = true;
  private int indexOfTexture;
  private float idealFrameRate = 0.0416666679f;
  private float delayBetweenAnimation;
  [Tooltip("1 = the whole loop in frameCount/24 s; higher is faster.")]
  [FormerlySerializedAs("AnimationSpeed")]
  [SerializeField] internal float animationSpeed = 5f;
  [Tooltip("Seconds to wait before each loop starts again.")]
  [SerializeField] internal float delayBetweenLoop;
  [Tooltip("On = start playing as soon as the object turns on.")]
  [FormerlySerializedAs("PlayOnAwake")]
  [SerializeField] internal bool playOnAwake = false;
  internal Action OnAnimationComplete;

  // Set by PlayOnce: called exactly once when that play ends, whether it finished, was stopped or was switched off.
  private Action onceDone;
  private bool playingOnce;

  void OnValidate()
  {
    if (rendererDelegate == null)
    {
      rendererDelegate = GetComponent<Image>();
    }
  }

  private void Awake()
  {
    rect = GetComponent<RectTransform>();
  }

  private void OnEnable()
  {
    if (playOnAwake)
    {
      StartAnimation();
    }
  }

  private void OnDisable()
  {
    // Unity refuses SetActive / SetParent on an object that is switching off, and onDone usually
    // returns this object to its pool, so run it on the next DOTween update instead.
    StopAnimation(deferOnceDone: true);
  }

  private void AnimationProcess()
  {
    SetTextureOfIndex();
    indexOfTexture++;
    if (indexOfTexture == textureArray.Count)
    {
      indexOfTexture = 0;
      if (doLoopAnimation && !playingOnce)
      {
        Invoke(nameof(AnimationProcess), delayBetweenAnimation + delayBetweenLoop);
      }
      else
      {
        currentAnimationState = ImageState.NONE;
        OnAnimationComplete?.Invoke();
        FinishOnce(false);
      }
    }
    else
    {
      Invoke(nameof(AnimationProcess), delayBetweenAnimation);
    }
  }

  internal void StartAnimation()
  {
    if (currentAnimationState != ImageState.PLAYING)
    {
      indexOfTexture = 0;
      RevertToInitialState();
      delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / animationSpeed;
      currentAnimationState = ImageState.PLAYING;
      Invoke(nameof(AnimationProcess), delayBetweenAnimation);
    }
  }

  // Plays the frames once from the start (ignores doLoopAnimation) and calls onDone exactly once when
  // the play ends: finished, stopped, restarted or switched off. Use it for fire-and-forget pooled
  // effects so they always go back to their pool. Clears OnAnimationComplete, which pooled objects
  // can still hold from an earlier use.
  internal void PlayOnce(Action onDone)
  {
    FinishOnce(false); // an earlier PlayOnce that is cut short still gets its callback
    OnAnimationComplete = null;

    if (textureArray == null || textureArray.Count == 0)
    {
      onDone?.Invoke();
      return;
    }

    CancelInvoke(nameof(AnimationProcess));
    currentAnimationState = ImageState.NONE;
    onceDone = onDone;
    playingOnce = true;
    StartAnimation();
  }

  private void FinishOnce(bool defer)
  {
    if (!playingOnce)
      return;

    playingOnce = false;
    Action done = onceDone;
    onceDone = null;
    if (done == null)
      return;

    if (defer)
      DOVirtual.DelayedCall(0f, () => done(), ignoreTimeScale: true);
    else
      done();
  }

  // Plays from frame 0 right away, even mid-play (StartAnimation ignores calls while playing).
  internal void RestartAnimation()
  {
    if (textureArray == null || textureArray.Count == 0)
      return;

    CancelInvoke(nameof(AnimationProcess));
    indexOfTexture = 0;
    delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / animationSpeed;
    currentAnimationState = ImageState.PLAYING;
    AnimationProcess(); // shows frame 0 now and schedules the next frame
  }

  internal void PauseAnimation()
  {
    if (currentAnimationState == ImageState.PLAYING)
    {
      CancelInvoke(nameof(AnimationProcess));
      currentAnimationState = ImageState.PAUSED;
    }
  }

  internal void ResumeAnimation()
  {
    if (currentAnimationState == ImageState.PAUSED && !IsInvoking(nameof(AnimationProcess)))
    {
      Invoke(nameof(AnimationProcess), delayBetweenAnimation);
      currentAnimationState = ImageState.PLAYING;
    }
  }

  internal void SetAnimationData(Sprite[] frames, float speed, bool loop)
  {
    // Reuses the list: called on every fish spawn and torpedo launch.
    if (textureArray == null)
      textureArray = new List<Sprite>(frames);
    else
    {
      textureArray.Clear();
      textureArray.AddRange(frames);
    }
    animationSpeed = speed;
    doLoopAnimation = loop;
  }

  internal void SetAnimationSpeed(float speed)
  {
    animationSpeed = Mathf.Max(0.01f, speed);
    delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / animationSpeed;

    if (currentAnimationState == ImageState.PLAYING)
    {
      CancelInvoke(nameof(AnimationProcess));
      Invoke(nameof(AnimationProcess), delayBetweenAnimation);
    }
  }

  internal void StopAnimation() => StopAnimation(deferOnceDone: false);

  private void StopAnimation(bool deferOnceDone)
  {
    if (currentAnimationState != 0)
    {
      if (textureArray.Count > 0)
        rendererDelegate.sprite = textureArray[0];
      CancelInvoke(nameof(AnimationProcess));
      currentAnimationState = ImageState.NONE;
    }
    FinishOnce(deferOnceDone);
  }

  internal void RevertToInitialState()
  {
    indexOfTexture = 0;
    SetTextureOfIndex();
  }

  private void SetTextureOfIndex()
  {
    if (textureArray.Count == 0) return;
    rendererDelegate.sprite = textureArray[indexOfTexture];
  }
}
