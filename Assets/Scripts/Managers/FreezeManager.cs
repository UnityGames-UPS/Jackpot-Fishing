using System;
using System.Collections;
using System.Collections.Generic;
using Spine.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Room freeze UI. The freeze itself (fish clock, begin / end) is RoomFreeze + FishManager; this
// script owns what the player sees:
//   - the freeze button: sends FREEZE, then stays off during our own cooldown while its radial
//     overlay counts the cooldown down (other players' freezes don't touch it);
//   - the full-screen frozen_bg Spine: 'in', 'loop' while the room is frozen (by anyone), 'in'
//     again on each extension, then 'out' timed to finish exactly as the freeze ends.
internal class FreezeManager : MonoBehaviour
{
  internal static FreezeManager Instance;

  [Header("Freeze Button")]
  [Tooltip("Freezes all fish. Costs coins.")]
  [SerializeField] private Button freezeButton;
  [Tooltip("Shows the freeze cost.")]
  [SerializeField] private TMP_Text freezeCostText;
  [Tooltip("Black Filled (Radial 360) image over the button: our cooldown timer. Off by default; fillAmount 1 -> 0 over the cooldown.")]
  [SerializeField] private Image cooldownOverlay;

  [Header("Frozen Screen")]
  [Tooltip("Full-screen freeze Spine (frozen_bg) above the fish: 'in', 'loop' while frozen, 'out' ending with the freeze. Raycast Target off.")]
  [SerializeField] private SkeletonGraphic frozenScreenSpine;

  // Animation names in frozen_bg.
  private const string FrozenAnimationIn = "in";
  private const string FrozenAnimationLoop = "loop";
  private const string FrozenAnimationOut = "out";
  private const float FrozenReplayMix = 0.2f;      // s, crossfade into a replayed 'in'
  private const double FrozenLoopMaxStretch = 1.5; // × normal speed, at most, to end a loop on time
  private const double FrozenLoopEndSlack = 0.05;  // s of loop left at which a queued 'out' is let run

  private bool frozenScreenVisible;
  private Coroutine frozenScreenRoutine;
  // Our own entries on track 0. Spine pools entries, so both are reset whenever the track is
  // rebuilt, and only compared against the track's current entry.
  private Spine.TrackEntry frozenLoopEntry;
  private Spine.TrackEntry frozenOutEntry;

  private Coroutine cooldownRoutine;
  private double ownCooldownEndMs; // server ms when our cooldown ends (userCooldownExpiresAt)
  // Our cooldown per roomId, so leaving and rejoining a room (hall switch) keeps it. Session only.
  private readonly Dictionary<string, double> cooldownEndByRoom = new();
  private bool freezeRequestPending;
  private bool OwnCooldownActive => ServerClock.NowMs < ownCooldownEndMs;

  private void Awake()
  {
    Instance = this;
  }

  private void Start()
  {
    if (freezeButton)
    {
      freezeButton.onClick.RemoveAllListeners();
      freezeButton.onClick.AddListener(OnClickFreeze);
    }
    if (cooldownOverlay) cooldownOverlay.gameObject.SetActive(false);
    HideFrozenScreen();
  }

  // Every init: the cost can differ per hall.
  internal void RefreshCost()
  {
    if (freezeCostText && SocketIOManager.Instance != null)
      freezeCostText.text = SocketIOManager.Instance.FreezeCost.ToString("0.##");
  }

  private void OnClickFreeze()
  {
    var socket = SocketIOManager.Instance;
    if (freezeRequestPending || OwnCooldownActive || socket == null)
      return;
    if (BetBalanceManager.Instance != null && !BetBalanceManager.Instance.CanAfford(socket.FreezeCost, "freeze"))
      return;

    freezeRequestPending = true;
    if (freezeButton) freezeButton.interactable = false;
    socket.SendFreeze(ok =>
    {
      freezeRequestPending = false;
      // On success StartOwnCooldown keeps it off until our cooldown ends.
      if (freezeButton) freezeButton.interactable = !OwnCooldownActive;
    });
  }

  // cooldownExpiresAt comes with the "Freeze cooldown active" rejection.
  internal void OnFreezeRejected(string message, double cooldownExpiresAt)
  {
    if (!string.IsNullOrEmpty(message) && message.Contains("Insufficient balance"))
      UIManager.Instance?.ShowLowBalancePopup();
    if (cooldownExpiresAt > ServerClock.NowMs)
      StartOwnCooldown(cooldownExpiresAt);
  }

  // Room frozen or extended, by anyone (ack, game:room_frozen, init / JOIN_LEVEL ack).
  internal void OnRoomFrozen()
  {
    // TODO: show "frozen by {username}" for opponents.
    ShowFrozenScreen();
  }

  // reinit = a new room (init), which also drops our cooldown display.
  internal void OnRoomFreezeEnded(bool reinit)
  {
    GameLog.Info(LogCategory.UI, "Freeze ended" + (reinit ? " (re-init)" : ""));
    // A normal end needs nothing here: 'out' already started its length before EndMs, and an
    // early end (mock) starts it next frame, since FrozenScreenRoutine sees IsFrozen go false.
    if (!reinit)
      return;

    HideFrozenScreen();
    StopCooldownTimer();
    ownCooldownEndMs = 0;
    if (freezeButton) freezeButton.interactable = !freezeRequestPending;
  }

  #region Own cooldown
  // Our personal cooldown after we freeze or extend (userCooldownExpiresAt). The button is off and
  // its radial overlay counts it down.
  internal void StartOwnCooldown(double endMs)
  {
    if (endMs <= ServerClock.NowMs || (endMs == ownCooldownEndMs && cooldownRoutine != null))
      return;

    GameLog.Info(LogCategory.UI, $"Freeze cooldown until {endMs:F0}");
    StopCooldownTimer();
    ownCooldownEndMs = endMs;
    string roomId = SocketIOManager.Instance?.RoomId;
    if (!string.IsNullOrEmpty(roomId))
      cooldownEndByRoom[roomId] = endMs;
    if (freezeButton) freezeButton.interactable = false;
    double durationMs = SocketIOManager.Instance != null ? SocketIOManager.Instance.FreezeDurationMs : endMs - ServerClock.NowMs;
    cooldownRoutine = StartCoroutine(CooldownTimer(endMs, durationMs));
  }

  // Our cooldown in roomId if it's still running, else 0.
  internal double RememberedCooldown(string roomId)
  {
    if (string.IsNullOrEmpty(roomId) || !cooldownEndByRoom.TryGetValue(roomId, out double endMs))
      return 0;
    if (endMs > ServerClock.NowMs)
      return endMs;
    cooldownEndByRoom.Remove(roomId);
    return 0;
  }

  private void StopCooldownTimer()
  {
    if (cooldownRoutine != null)
    {
      StopCoroutine(cooldownRoutine);
      cooldownRoutine = null;
    }
    if (cooldownOverlay) cooldownOverlay.gameObject.SetActive(false);
  }

  // The black radial overlay goes 1 -> 0. Driven by the server clock, not a tween, so a rejoin
  // starts part-revealed and a hidden tab catches up. Fill direction is set on the Image.
  private IEnumerator CooldownTimer(double endMs, double durationMs)
  {
    if (cooldownOverlay)
    {
      cooldownOverlay.fillAmount = 1f;
      cooldownOverlay.gameObject.SetActive(true);
    }

    while (ServerClock.NowMs < endMs)
    {
      double leftMs = endMs - ServerClock.NowMs;
      if (cooldownOverlay)
        cooldownOverlay.fillAmount = durationMs > 0 ? (float)Math.Min(1.0, leftMs / durationMs) : 0f;
      yield return null;
    }

    if (cooldownOverlay) cooldownOverlay.gameObject.SetActive(false);
    if (freezeButton) freezeButton.interactable = !freezeRequestPending;
    cooldownRoutine = null;
  }
  #endregion

  #region Frozen screen
  // Freeze begun, extended, or found running on init: 'in' then 'loop'. An extension replays
  // 'in' over whatever is showing (loop or a late 'out') and carries on looping.
  private void ShowFrozenScreen()
  {
    if (frozenScreenSpine == null)
      return;

    bool fromHidden = !frozenScreenVisible;
    if (fromHidden)
    {
      frozenScreenSpine.gameObject.SetActive(true);
      if (!frozenScreenSpine.IsValid)
        frozenScreenSpine.Initialize(false);
    }
    var loopAnimation = FindFrozenAnimation(FrozenAnimationLoop);
    if (!frozenScreenSpine.IsValid || frozenScreenSpine.AnimationState == null || loopAnimation == null)
    {
      GameLog.Warn(LogCategory.UI, "Freeze Spine isn't valid (SkeletonDataAsset or 'loop' missing?)");
      HideFrozenScreen();
      return;
    }

    var state = frozenScreenSpine.AnimationState;
    frozenScreenSpine.freeze = false;
    if (fromHidden)
    {
      state.ClearTracks();
      frozenScreenSpine.Skeleton.SetToSetupPose();
    }

    frozenOutEntry = null;
    var inAnimation = FindFrozenAnimation(FrozenAnimationIn);
    if (inAnimation != null)
    {
      var inEntry = state.SetAnimation(0, inAnimation, false);
      inEntry.MixDuration = fromHidden ? 0f : FrozenReplayMix;
      // 'in' ends on the loop's first pose, so cut exactly there. The data's default mix would
      // start 'loop' early and blend the two, which reads as a stutter.
      frozenLoopEntry = state.AddAnimation(0, loopAnimation, true, 0f);
      frozenLoopEntry.SetMixDuration(0f, inAnimation.Duration);
    }
    else
    {
      frozenLoopEntry = state.SetAnimation(0, loopAnimation, true);
      frozenLoopEntry.MixDuration = fromHidden ? 0f : FrozenReplayMix;
    }
    // Draw the first frame now so the setup pose doesn't flash for one frame.
    if (fromHidden)
      frozenScreenSpine.Update(0f);
    frozenScreenVisible = true;

    if (frozenScreenRoutine != null)
      StopCoroutine(frozenScreenRoutine);
    frozenScreenRoutine = StartCoroutine(FrozenScreenRoutine());
  }

  // Ends 'out' right at RoomFreeze.EndMs (read every frame, so extensions count), then hides.
  // 'out' starts on the loop's end pose, so the loop is fitted to end exactly when 'out' must
  // start. Joined near the end, or the freeze ended early: 'out' cuts in with a short mix.
  private IEnumerator FrozenScreenRoutine()
  {
    var state = frozenScreenSpine.AnimationState;
    var outAnimation = FindFrozenAnimation(FrozenAnimationOut);
    float speed = Mathf.Max(0.01f, frozenScreenSpine.timeScale);
    double outMs = outAnimation != null ? outAnimation.Duration / speed * 1000.0 : 0;

    while (frozenOutEntry == null || state.GetCurrent(0) != frozenOutEntry)
    {
      double untilOutSec = (RoomFreeze.EndMs - outMs - ServerClock.NowMs) / 1000.0;
      if (outAnimation == null)
      {
        if (!RoomFreeze.IsFrozen || untilOutSec <= 0)
          break;
      }
      else if (!RoomFreeze.IsFrozen
        || (state.GetCurrent(0) == frozenLoopEntry ? !FitLoopToOut(untilOutSec * speed, outAnimation) : untilOutSec <= 0))
      {
        frozenOutEntry = state.SetAnimation(0, outAnimation, false);
        break;
      }
      yield return null;
    }

    while (frozenOutEntry != null && !frozenOutEntry.IsComplete)
      yield return null;
    frozenScreenRoutine = null;
    HideFrozenScreen();
  }

  // Sets the loop's speed so a loop ends in untilOut (animation seconds), and queues 'out' on
  // that end once it's the last one. False if it would need more than FrozenLoopMaxStretch.
  private bool FitLoopToOut(double untilOut, Spine.Animation outAnimation)
  {
    var loop = frozenLoopEntry;
    float loopDuration = loop.Animation.Duration;
    double thisLoopLeft = loop.TrackComplete - loop.TrackTime;
    // 'out' already queued and about to start: let it, rather than divide by ~0.
    if (frozenOutEntry != null && thisLoopLeft < FrozenLoopEndSlack)
      return true;
    if (untilOut <= 0 || loopDuration <= 0)
      return false;

    int moreLoops = Math.Max(0, (int)Math.Round((untilOut - thisLoopLeft) / loopDuration));
    double stretch = (thisLoopLeft + moreLoops * loopDuration) / untilOut;
    if (stretch > FrozenLoopMaxStretch)
      return false;
    loop.TimeScale = (float)stretch;

    if (moreLoops == 0 && frozenOutEntry == null)
    {
      frozenOutEntry = frozenScreenSpine.AnimationState.AddAnimation(0, outAnimation, false, 0f);
      frozenOutEntry.SetMixDuration(0f, loop.TrackComplete);
    }
    else if (moreLoops > 0 && frozenOutEntry != null)
    {
      frozenScreenSpine.AnimationState.ClearNext(loop);
      frozenOutEntry = null;
    }
    return true;
  }

  private Spine.Animation FindFrozenAnimation(string animationName)
  {
    if (frozenScreenSpine == null || !frozenScreenSpine.IsValid)
      return null;
    var animation = frozenScreenSpine.Skeleton.Data.FindAnimation(animationName);
    if (animation == null)
      GameLog.Warn(LogCategory.UI, $"Freeze Spine has no animation '{animationName}'");
    return animation;
  }

  private void HideFrozenScreen()
  {
    if (frozenScreenRoutine != null)
    {
      StopCoroutine(frozenScreenRoutine);
      frozenScreenRoutine = null;
    }
    frozenScreenVisible = false;
    frozenLoopEntry = null;
    frozenOutEntry = null;
    if (frozenScreenSpine == null)
      return;
    if (frozenScreenSpine.AnimationState != null)
      frozenScreenSpine.AnimationState.ClearTracks();
    frozenScreenSpine.gameObject.SetActive(false);
  }
  #endregion
}
