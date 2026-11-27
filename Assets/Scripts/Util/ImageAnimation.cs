using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System;

internal class ImageAnimation : MonoBehaviour
{
  public enum ImageState
  {
    NONE,
    PLAYING,
    PAUSED
  }
  internal RectTransform rect;
  internal ImageState currentAnimationState;
  [Tooltip("The frames to play, in order.")]
  public List<Sprite> textureArray;
  [Tooltip("The image that shows the frames. Empty = this object.")]
  public Image rendererDelegate;
  [Tooltip("On = share the material with other images (faster).")]
  public bool useSharedMaterial = true;
  [Tooltip("On = play again from the start when done.")]
  public bool doLoopAnimation = true;
  private int indexOfTexture;
  private float idealFrameRate = 0.0416666679f;
  private float delayBetweenAnimation;
  [Tooltip("Frames per second.")]
  public float AnimationSpeed = 5f;
  [Tooltip("Seconds to wait before each loop starts again.")]
  public float delayBetweenLoop;
  [Tooltip("On = start playing as soon as the object turns on.")]
  public bool PlayOnAwake = false;
  public Action OnAnimationComplete;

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
    if (PlayOnAwake)
    {
      StartAnimation();
    }
  }

  private void OnDisable()
  {
    StopAnimation();
  }

  private void AnimationProcess()
  {
    SetTextureOfIndex();
    indexOfTexture++;
    if (indexOfTexture == textureArray.Count)
    {
      indexOfTexture = 0;
      if (doLoopAnimation)
      {
        Invoke("AnimationProcess", delayBetweenAnimation + delayBetweenLoop);
      }
      else
      {
        currentAnimationState = ImageState.NONE;
        OnAnimationComplete?.Invoke();
      }
    }
    else
    {
      Invoke("AnimationProcess", delayBetweenAnimation);
    }
  }

  public void StartAnimation()
  {
    if (currentAnimationState != ImageState.PLAYING)
    {
      indexOfTexture = 0;
      RevertToInitialState();
      delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / AnimationSpeed;
      currentAnimationState = ImageState.PLAYING;
      Invoke("AnimationProcess", delayBetweenAnimation);
    }
  }

  // Plays from frame 0 right away, even mid-play (StartAnimation ignores calls while playing).
  internal void RestartAnimation()
  {
    if (textureArray == null || textureArray.Count == 0)
      return;

    CancelInvoke("AnimationProcess");
    indexOfTexture = 0;
    delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / AnimationSpeed;
    currentAnimationState = ImageState.PLAYING;
    AnimationProcess(); // shows frame 0 now and schedules the next frame
  }

  public void PauseAnimation()
  {
    if (currentAnimationState == ImageState.PLAYING)
    {
      CancelInvoke("AnimationProcess");
      currentAnimationState = ImageState.PAUSED;
    }
  }

  public void ResumeAnimation()
  {
    if (currentAnimationState == ImageState.PAUSED && !IsInvoking("AnimationProcess"))
    {
      Invoke("AnimationProcess", delayBetweenAnimation);
      currentAnimationState = ImageState.PLAYING;
    }
  }

  internal void SetAnimationData(Sprite[] frames, float speed, bool loop)
  {
    textureArray = new List<Sprite>(frames);
    AnimationSpeed = speed;
    doLoopAnimation = loop;
  }

  internal void SetAnimationSpeed(float speed)
  {
    AnimationSpeed = Mathf.Max(0.01f, speed);
    delayBetweenAnimation = idealFrameRate * (float)textureArray.Count / AnimationSpeed;

    if (currentAnimationState == ImageState.PLAYING)
    {
      CancelInvoke("AnimationProcess");
      Invoke("AnimationProcess", delayBetweenAnimation);
    }
  }

  public void StopAnimation()
  {
    if (currentAnimationState != 0)
    {
      if (textureArray.Count > 0)
        rendererDelegate.sprite = textureArray[0];
      CancelInvoke("AnimationProcess");
      currentAnimationState = ImageState.NONE;
    }
  }

  public void RevertToInitialState()
  {
    indexOfTexture = 0;
    SetTextureOfIndex();
  }

  private void SetTextureOfIndex()
  {
    if (textureArray.Count == 0) return;
    if (useSharedMaterial)
    {
      rendererDelegate.sprite = textureArray[indexOfTexture];
    }
    else
    {
      rendererDelegate.sprite = textureArray[indexOfTexture];
    }
  }
}
