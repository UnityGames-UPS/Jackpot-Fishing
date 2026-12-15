using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// The jackpot wheel (art pending), for our own jackpot fish kills (game:jackpot_wheel_triggered).
// It shows once the killed fish's death animation is done (or after maxDeathWaitSeconds). A tap
// spins it (JACKPOT_WHEEL_SPIN); if the player doesn't tap, it spins by itself shortly before the
// server's timeout. The result (SocketIOManager) closes it and shows the win.
internal class JackpotWheelManager : MonoBehaviour
{
  internal static JackpotWheelManager Instance;

  [Header("Wheel")]
  [Tooltip("Wheel root: the 'tap to stop' text now, the wheel art later. Off by default.")]
  [SerializeField] private GameObject wheelRoot;
  [Tooltip("Full-screen invisible button: a tap stops the wheel. Off by default.")]
  [SerializeField] private Button tapCatcher;
  [Tooltip("Longest wait for the fish's death animation before the wheel shows anyway (seconds).")]
  [SerializeField] private float maxDeathWaitSeconds = 4f;
  [Tooltip("The wheel spins by itself this many seconds before the server's timeout.")]
  [SerializeField] private float timeoutMarginSeconds = 0.5f;

  // Used when the trigger has no timeoutSeconds.
  private const float DefaultTimeoutSeconds = 10f;

  private JackpotWheelTriggeredPayload activeWheel;
  private float autoSpinAt; // unscaled time when the wheel spins by itself
  private bool wheelShown;
  private bool spinSent;
  private Coroutine wheelRoutine;

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    if (tapCatcher)
    {
      tapCatcher.onClick.RemoveAllListeners();
      tapCatcher.onClick.AddListener(Spin);
      tapCatcher.gameObject.SetActive(false);
    }
    if (wheelRoot) wheelRoot.SetActive(false);
  }

  internal void Show(JackpotWheelTriggeredPayload trigger)
  {
    Close();
    activeWheel = trigger;
    float timeout = trigger.timeoutSeconds > 0 ? (float)trigger.timeoutSeconds.Value : DefaultTimeoutSeconds;
    autoSpinAt = Time.unscaledTime + Mathf.Max(0f, timeout - timeoutMarginSeconds);

    string wheelSpinId = trigger.wheelSpinId;
    float maxWait = 0f;
    if (FishManager.Instance != null && FishManager.Instance.TryGetFish(trigger.fishId, out var fish) && fish.State != FishState.Pooled)
    {
      fish.AddReleaseCallback(() => Reveal(wheelSpinId));
      maxWait = maxDeathWaitSeconds;
    }
    wheelRoutine = StartCoroutine(WheelRoutine(wheelSpinId, maxWait));
  }

  // Reveals the wheel after maxWait at the latest, then spins it at autoSpinAt.
  private IEnumerator WheelRoutine(string wheelSpinId, float maxWait)
  {
    float revealAt = Time.unscaledTime + maxWait;
    while (!wheelShown && Time.unscaledTime < revealAt && Time.unscaledTime < autoSpinAt)
      yield return null;
    Reveal(wheelSpinId);

    while (Time.unscaledTime < autoSpinAt)
      yield return null;
    wheelRoutine = null;
    Spin();
  }

  private void Reveal(string wheelSpinId)
  {
    if (activeWheel == null || activeWheel.wheelSpinId != wheelSpinId || wheelShown)
      return;
    wheelShown = true;
    JackpotManager.Instance?.CloseTopPanel();
    if (wheelRoot) wheelRoot.SetActive(true);
    if (tapCatcher)
    {
      tapCatcher.gameObject.SetActive(true);
      tapCatcher.interactable = true;
    }
    // TODO(art): fill each slice's TMP label from activeWheel.segments[i].label (6 live: MULTIPLIER
    // slices "66X"/"88X"/"168X", JACKPOT slices "Speed Jackpot") and start the idle spin.
  }

  // The player's tap, or the countdown running out. Sends JACKPOT_WHEEL_SPIN once.
  private void Spin()
  {
    if (activeWheel == null || spinSent)
      return;
    spinSent = true;
    if (tapCatcher) tapCatcher.interactable = false;
    // TODO(art): keep spinning until the result's targetSegmentIndex arrives.
    SocketIOManager.Instance?.SendJackpotWheelSpin(activeWheel.wheelSpinId);
  }

  // Our wheel's result (ack or broadcast, applied once by SocketIOManager). Balance is already applied.
  internal void OnResult(JackpotWheelResultPayload result)
  {
    // TODO(art): ease the wheel to the slice whose index == result.targetSegmentIndex, then show the
    // outcome (result.outcome.IsJackpot ? tierName : multiplier, result.message) before closing.
    Close();
    RewardEffectsManager.Instance?.PlayWinText((float)(result.outcome?.winAmount ?? 0));
  }

  internal void Close()
  {
    if (wheelRoutine != null)
    {
      StopCoroutine(wheelRoutine);
      wheelRoutine = null;
    }
    activeWheel = null;
    wheelShown = false;
    spinSent = false;
    if (wheelRoot) wheelRoot.SetActive(false);
    if (tapCatcher) tapCatcher.gameObject.SetActive(false);
  }
}
