using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Steps once on press, then repeats while held, with bigger steps after a longer hold.
// OnStep gets how many base steps to apply (1, or fastMultiplier once accelerated).
internal class HoldRepeatButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
  [Tooltip("Seconds held before repeating starts.")]
  [SerializeField] private float holdDelay = 0.4f;
  [Tooltip("Seconds between repeats while held.")]
  [SerializeField] private float repeatInterval = 0.06f;
  [Tooltip("Seconds held before each repeat uses the big step.")]
  [SerializeField] private float accelerateAfter = 1.5f;
  [Tooltip("Base steps per repeat once accelerated.")]
  [SerializeField] private int fastMultiplier = 10;

  internal Action<int> OnStep;

  private Button button;
  private bool held;
  private float pressTime;
  private float nextRepeatTime;

  void Awake()
  {
    button = GetComponent<Button>();
  }

  private bool Interactable => button == null || button.IsInteractable();

  public void OnPointerDown(PointerEventData eventData)
  {
    if (!Interactable)
      return;
    held = true;
    pressTime = Time.unscaledTime;
    nextRepeatTime = pressTime + holdDelay;
    OnStep?.Invoke(1);
  }

  public void OnPointerUp(PointerEventData eventData) => held = false;

  public void OnPointerExit(PointerEventData eventData) => held = false;

  void OnDisable() => held = false;

  void Update()
  {
    if (!held || !Interactable)
      return;

    float now = Time.unscaledTime;
    if (now < nextRepeatTime)
      return;

    nextRepeatTime = now + repeatInterval;
    OnStep?.Invoke(now - pressTime >= accelerateAfter ? fastMultiplier : 1);
  }
}
