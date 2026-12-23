using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Spine.Unity;
using UnityEngine;
using UnityEngine.UI;

// The electric cannon (ENERGY_BOOST). The charge comes from the server (SocketIOManager.Energy) for
// the current bet; this script shows it and fires the cannon:
//   - the cannon button: a charge fill with a glow on its top edge that flashes when the charge
//     rises, a charge ball Spine (idle / ready loops), a pulsing glow and a tap hint once at 100%;
//   - the discharge: a full-screen blast Spine, killing the server's chosen fish left to right
//     across it (ours or an opponent's).
internal class EnergyBoostManager : MonoBehaviour
{
  internal static EnergyBoostManager Instance;

  [Header("Cannon Button")]
  [Tooltip("Sends ENERGY_BOOST at the current bet. Interactable only while the server says isReady (100%).")]
  [SerializeField] private Button cannonButton;
  [Tooltip("Charge bar on the cannon button: an Image with Type Filled (Vertical, origin Bottom). fillAmount = progressPercent / 100.")]
  [SerializeField] private Image chargeFill;
  [Tooltip("Seconds the charge bar takes to slide to a new charge. 0 = snap.")]
  [SerializeField] private float chargeFillSlideSeconds = 0.35f;

  [Header("Charge Edge Glow")]
  [Tooltip("Glow kept on the charge bar's top edge. Flashes (fade in, hold, fade out) each time the charge goes up.")]
  [SerializeField] private Image chargeEdgeGlow;
  [Tooltip("Edge glow flash in seconds: x = fade in, y = hold, z = fade out.")]
  [SerializeField] private Vector3 chargeEdgeGlowTiming = new(0.08f, 0.2f, 0.3f);
  [Tooltip("Edge glow's vertical offset from the charge bar's top edge, in the bar's units. Negative = lower.")]
  [SerializeField] private float chargeEdgeGlowOffsetY = -1f;

  [Header("Ready State")]
  [Tooltip("Glowing copy of the charge bar, stretched over it. Pulses (alpha 0 -> 1 -> 0) while the cannon is ready, hidden otherwise.")]
  [SerializeField] private Image readyPulseGlow;
  [Tooltip("Seconds for one fade (0 -> 1 or 1 -> 0) of the ready pulse.")]
  [SerializeField] private float readyPulseFadeSeconds = 0.6f;
  [Tooltip("Tap hint (hand) on the cannon: an ImageAnimation looping its 2 frames (Loop on, set the frame rate there). Shown while the cannon is ready until the player fires it once this session.")]
  [SerializeField] private ImageAnimation tapHint;

  [Header("Charge Ball")]
  [Tooltip("Charge ball on the cannon button (electric_ball Spine). Loops the idle animation while charging and the ready one at 100%.")]
  [SerializeField] private SkeletonGraphic chargeBallSpine;
  [Tooltip("Looping ball animation while the cannon is charging.")]
  [SerializeField] private string chargeBallIdleAnimation = "idle";
  [Tooltip("Looping ball animation while the cannon is ready (100%).")]
  [SerializeField] private string chargeBallReadyAnimation = "action";

  [Header("Discharge Blast")]
  [Tooltip("Full-screen electric blast Spine (electric blast/electric_ball_SkeletonData), above the fish. Off by default.")]
  [SerializeField] private SkeletonGraphic blastSpine;
  [Tooltip("Animation played once per discharge. Empty = the graphic's Starting Animation.")]
  [SerializeField] private string blastAnimation = "animation";
  [Tooltip("Blast playback speed (1 = normal). The blast lasts animation length / speed.")]
  [SerializeField] private float blastTimeScale = 1f;
  [Tooltip("Seconds the blast stays on screen if its Spine animation can't be read.")]
  [SerializeField] private float blastFallbackSeconds = 1f;

  // Auto fishing's 'Auto Use Electric Cannon' waits this long before re-sending a claim, so a
  // rejected one (e.g. turnover short) isn't sent again on every energy update.
  private const float AutoFireRetrySeconds = 3f;

  // Charge fill
  private Tween chargeFillTween;
  private float chargeFillShown = -1f;  // fill on screen (0-1), -1 = nothing shown yet
  private float chargeFillTarget = -1f; // fill the tween is heading to

  // Edge glow
  private Tween chargeEdgeGlowTween;
  private float lastChargePercent = -1f; // -1 = nothing shown yet (no flash on the first value)

  // Ready state
  private Tween readyPulseTween;
  private bool readyPulsing;
  private bool tapHintDone; // the player has fired once: never show the hint again this session
  private string chargeBallAnimation; // the animation playing on the ball, null = not applied yet

  // Discharge
  private Coroutine dischargeRoutine;
  private readonly List<(EnergyBoostKill kill, string opponentId, float at)> pendingKills = new();
  private float nextAutoFireTime;

  private void Awake()
  {
    Instance = this;
    if (readyPulseGlow)
      SetImageAlpha(readyPulseGlow, 0f);
    if (tapHint)
      tapHint.gameObject.SetActive(false);
  }

  private void Start()
  {
    if (cannonButton)
    {
      cannonButton.onClick.RemoveAllListeners();
      cannonButton.onClick.AddListener(OnClickCannon);
    }
    if (blastSpine)
    {
      blastSpine.raycastTarget = false;
      blastSpine.gameObject.SetActive(false);
    }
    if (chargeEdgeGlow)
    {
      chargeEdgeGlow.raycastTarget = false;
      SetImageAlpha(chargeEdgeGlow, 0f);
    }
    OnEnergyChanged();
  }

  // Init, every energy update (acks, shot_result, boost) and request settles.
  internal void OnEnergyChanged()
  {
    var socket = SocketIOManager.Instance;
    var energy = socket?.Energy;
    float percent = ChargePercent(energy);
    UpdateChargeFill(percent);
    UpdateChargeEdgeGlow(percent);
    bool full = energy != null && (energy.isReady || percent >= 100f);
    UpdateChargeBall(full);
    UpdateReadyPulse(full);
    UpdateTapHint(full);
    // Off while the charge for a new bet is on its way: 100% at a low bet drops on a raise.
    bool canFire = socket != null && socket.EnergyBoostEnabled && energy != null &&
      energy.isReady && socket.EnergyIsForCurrentBet && !socket.EnergyClaimPending && !socket.EnergyStatePending &&
      dischargeRoutine == null;
    if (cannonButton)
      cannonButton.interactable = canFire;

    // Auto fishing with 'Auto Use Electric Cannon': fire it as soon as it's ready.
    if (canFire && AutoFishManager.Instance != null && AutoFishManager.Instance.ShouldAutoBoost &&
        Time.unscaledTime >= nextAutoFireTime)
    {
      nextAutoFireTime = Time.unscaledTime + AutoFireRetrySeconds;
      OnClickCannon();
    }
  }

  // The server's progressPercent; older payloads without it fall back to currentCharge / maxCharge.
  private static float ChargePercent(MLFGEnergyState energy)
  {
    if (energy == null)
      return 0f;
    double percent = energy.progressPercent ??
      (energy.maxCharge > 0 ? energy.currentCharge / energy.maxCharge * 100.0 : 0.0);
    return Mathf.Clamp((float)percent, 0f, 100f);
  }

  // Free: no balance check. The server rejects if the turnover doesn't cover the current bet.
  private void OnClickCannon()
  {
    var socket = SocketIOManager.Instance;
    if (socket == null || socket.EnergyClaimPending || socket.EnergyStatePending || !socket.EnergyIsForCurrentBet ||
        dischargeRoutine != null)
      return;

    if (cannonButton) cannonButton.interactable = false;
    tapHintDone = true;
    UpdateTapHint(false);
    int betIndex = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.BetIndex : 0;
    socket.SendEnergyBoost(betIndex, _ => OnEnergyChanged());
  }

  #region Charge display
  // Slides the fill to the new charge. Each update retargets from where the fill is on screen,
  // so quick bet changes (charge per bet, up and down) never jump: the running slide is
  // replaced, not finished first. The same target keeps the running slide. The first value snaps.
  private void UpdateChargeFill(float percent)
  {
    float target = Mathf.Clamp01(percent / 100f);
    if (chargeFillShown < 0f || chargeFillSlideSeconds <= 0f || !isActiveAndEnabled)
    {
      chargeFillTween?.Kill();
      chargeFillTarget = target;
      SetChargeFillShown(target);
      return;
    }
    if (Mathf.Approximately(target, chargeFillTarget) && chargeFillTween != null && chargeFillTween.IsActive())
      return;
    chargeFillTarget = target;
    chargeFillTween?.Kill();
    if (Mathf.Approximately(target, chargeFillShown))
    {
      SetChargeFillShown(target);
      return;
    }
    chargeFillTween = DOTween.To(() => chargeFillShown, SetChargeFillShown, target, chargeFillSlideSeconds)
      .SetEase(Ease.OutCubic)
      .SetLink(gameObject)
      .OnKill(() => chargeFillTween = null);
  }

  // Fill and edge glow move together, so the glow stays on the fill's top edge during a slide.
  private void SetChargeFillShown(float fill)
  {
    chargeFillShown = fill;
    if (chargeFill == null)
      return;
    chargeFill.fillAmount = fill;
    if (chargeEdgeGlow == null)
      return;
    // Through the glow's parent space, so the glow can sit inside the fill (clipped by its Mask)
    // or outside it. Not world Y: in portrait OrientationChange turns the UI by -90°, so world Y
    // runs across the bar and the glow would slide sideways instead of up.
    var fillRect = chargeFill.rectTransform;
    var rect = fillRect.rect;
    var edgeWorld = fillRect.TransformPoint(new Vector3(rect.center.x, rect.yMin + rect.height * fill + chargeEdgeGlowOffsetY, 0f));
    var glow = chargeEdgeGlow.rectTransform;
    var parent = glow.parent;
    var edge = parent != null ? parent.InverseTransformPoint(edgeWorld) : edgeWorld;
    glow.localPosition = new Vector3(glow.localPosition.x, edge.y, glow.localPosition.z);
  }

  // Flashes the edge glow when the charge rises; a drop (discharge, bet change) doesn't. Its
  // position follows the sliding fill (SetChargeFillShown).
  private void UpdateChargeEdgeGlow(float percent)
  {
    if (chargeEdgeGlow == null)
      return;
    bool rose = lastChargePercent >= 0f && percent > lastChargePercent + 0.001f;
    lastChargePercent = percent;

    if (!rose || percent <= 0f)
    {
      if (percent <= 0f)
      {
        chargeEdgeGlowTween?.Kill();
        SetImageAlpha(chargeEdgeGlow, 0f);
      }
      return;
    }
    chargeEdgeGlowTween?.Kill();
    // From the current alpha, so a rise during a flash doesn't blink.
    chargeEdgeGlowTween = DOTween.Sequence()
      .Append(chargeEdgeGlow.DOFade(1f, Mathf.Max(0f, chargeEdgeGlowTiming.x)).SetEase(Ease.OutQuad))
      .AppendInterval(Mathf.Max(0f, chargeEdgeGlowTiming.y))
      .Append(chargeEdgeGlow.DOFade(0f, Mathf.Max(0f, chargeEdgeGlowTiming.z)).SetEase(Ease.InQuad))
      .SetLink(chargeEdgeGlow.gameObject);
  }

  // Pulses the fill's glow copy while the cannon is ready. It starts once the fill has slid
  // up to full, and only a change of state touches it, so the pulse isn't restarted on every
  // energy update. Leaving ready fades it out from wherever the pulse is.
  private void UpdateReadyPulse(bool ready)
  {
    if (readyPulseGlow == null || ready == readyPulsing)
      return;
    readyPulsing = ready;
    readyPulseTween?.Kill();
    float fade = Mathf.Max(0.05f, readyPulseFadeSeconds);
    if (!ready)
    {
      readyPulseTween = readyPulseGlow.DOFade(0f, Mathf.Min(fade, 0.2f))
        .SetLink(readyPulseGlow.gameObject);
      return;
    }
    float delay = chargeFillTween != null && chargeFillTween.IsActive()
      ? Mathf.Max(0f, chargeFillTween.Duration(false) - chargeFillTween.Elapsed(false))
      : 0f;
    SetImageAlpha(readyPulseGlow, 0f);
    readyPulseTween = readyPulseGlow.DOFade(1f, fade)
      .SetEase(Ease.InOutSine)
      .SetLoops(-1, LoopType.Yoyo)
      .SetDelay(delay)
      .SetLink(readyPulseGlow.gameObject);
  }

  // The hand that tells a new player to tap the ready cannon. Shown while ready, hidden when the
  // charge drops (bet change), and gone for the session after the first discharge.
  private void UpdateTapHint(bool ready)
  {
    if (tapHint == null)
      return;
    bool show = ready && !tapHintDone;
    var hint = tapHint.gameObject;
    if (show == hint.activeSelf)
      return;
    if (show)
    {
      hint.SetActive(true);
      tapHint.StartAnimation();
    }
    else
    {
      tapHint.StopAnimation();
      hint.SetActive(false);
    }
  }

  // Idle loop while charging, ready loop at 100%. Only a change of animation touches the Spine,
  // so the loop isn't restarted on every energy update.
  private void UpdateChargeBall(bool ready)
  {
    if (chargeBallSpine == null)
      return;
    string animationName = ready ? chargeBallReadyAnimation : chargeBallIdleAnimation;
    if (animationName == chargeBallAnimation)
      return;

    if (!chargeBallSpine.IsValid)
      chargeBallSpine.Initialize(false);
    if (!chargeBallSpine.IsValid || chargeBallSpine.AnimationState == null)
    {
      GameLog.Warn(LogCategory.UI, "Charge ball Spine isn't valid (SkeletonDataAsset missing?)");
      return;
    }
    var animation = string.IsNullOrEmpty(animationName)
      ? null
      : chargeBallSpine.Skeleton.Data.FindAnimation(animationName);
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Charge ball Spine has no animation '{animationName}'");
      return;
    }
    chargeBallAnimation = animationName;
    chargeBallSpine.gameObject.SetActive(true);
    // The two animations key different slots and bones: reset to the setup pose so nothing
    // from the previous one lingers.
    chargeBallSpine.AnimationState.ClearTracks();
    chargeBallSpine.Skeleton.SetToSetupPose();
    chargeBallSpine.AnimationState.SetAnimation(0, animation, true);
    GameLog.Info(LogCategory.UI, $"Charge ball: '{animationName}' (ready {ready})");
  }

  private static void SetImageAlpha(Image image, float alpha)
  {
    var color = image.color;
    color.a = alpha;
    image.color = color;
  }
  #endregion

  #region Discharge
  // Our ENERGY_BOOST result or an opponent's game:energy_boost_triggered. Plays the full-screen
  // blast once and kills the caught fish left to right across it. A discharge arriving while one
  // is playing restarts the blast and joins the queue.
  // opponentId: who fired it, null = us.
  internal void PlayDischarge(List<EnergyBoostKill> kills, string opponentId = null)
  {
    float duration = StartBlast();
    if (opponentId == null)
      AudioController.Instance?.Play(Sfx.CannonDischarge);
    float now = Time.unscaledTime;
    if (kills != null)
    {
      double nowMs = ServerClock.NowMs;
      foreach (var kill in kills)
      {
        if (kill == null)
          continue;
        // A fish's kill time follows its x on the map, so the blast sweeps left to right.
        float x = 0f;
        if (FishManager.Instance != null && FishManager.Instance.TryGetFish(kill.fishId, out var fish))
          x = Mathf.Clamp01(fish.AimServerPointAt(nowMs).x / Playfield.Width);
        pendingKills.Add((kill, opponentId, now + x * duration * 0.9f));
      }
    }

    GameLog.Info(LogCategory.UI, $"Energy boost ({(opponentId == null ? "own" : "opponent " + opponentId)}): {kills?.Count ?? 0} fish");
    if (dischargeRoutine != null)
      StopCoroutine(dischargeRoutine);
    dischargeRoutine = StartCoroutine(DischargeRoutine(now + duration));
    OnEnergyChanged();
  }

  // Shows the blast and plays it from the start. Returns how long it lasts on screen.
  private float StartBlast()
  {
    float fallback = Mathf.Max(0.01f, blastFallbackSeconds);
    if (blastSpine == null)
      return fallback;

    blastSpine.gameObject.SetActive(true);
    if (!blastSpine.IsValid)
      blastSpine.Initialize(false);
    if (!blastSpine.IsValid || blastSpine.AnimationState == null)
    {
      GameLog.Warn(LogCategory.UI, "Energy boost blast Spine isn't valid (SkeletonDataAsset missing?)");
      return fallback;
    }

    string animationName = string.IsNullOrEmpty(blastAnimation) ? blastSpine.startingAnimation : blastAnimation;
    var animation = string.IsNullOrEmpty(animationName)
      ? null
      : blastSpine.Skeleton.Data.FindAnimation(animationName);
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Energy boost blast Spine has no animation '{animationName}'");
      return fallback;
    }

    float speed = Mathf.Max(0.01f, blastTimeScale);
    blastSpine.freeze = false;
    blastSpine.timeScale = speed;
    blastSpine.AnimationState.ClearTracks();
    blastSpine.Skeleton.SetToSetupPose();
    blastSpine.AnimationState.SetAnimation(0, animation, false);
    // Draw the first frame now so the setup pose doesn't flash for one frame.
    blastSpine.Update(0f);
    return Mathf.Max(0.01f, animation.Duration / speed);
  }

  // Init (new room): drops the blast and its queued kills. Their win is already in the server balance.
  internal void CancelDischarge()
  {
    if (dischargeRoutine != null)
      StopCoroutine(dischargeRoutine);
    dischargeRoutine = null;
    pendingKills.Clear();
    StopBlast();
  }

  private void StopBlast()
  {
    if (blastSpine == null)
      return;
    if (blastSpine.AnimationState != null)
      blastSpine.AnimationState.ClearTracks();
    blastSpine.gameObject.SetActive(false);
  }

  // Kills each queued fish at its time, then hides the blast once it and the queue are done.
  private IEnumerator DischargeRoutine(float endTime)
  {
    while (Time.unscaledTime < endTime || pendingKills.Count > 0)
    {
      float now = Time.unscaledTime;
      for (int i = pendingKills.Count - 1; i >= 0; i--)
      {
        var entry = pendingKills[i];
        if (entry.at > now)
          continue;
        pendingKills.RemoveAt(i);
        FishManager.Instance?.ApplyEnergyBoostKill(entry.kill, entry.opponentId);
      }
      yield return null;
    }
    StopBlast();
    dischargeRoutine = null;
    OnEnergyChanged();
  }
  #endregion
}
