using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Jackpot pools, wins and the jackpot wheel (trigger, spin, result).
internal partial class SocketIOManager
{
  // Jackpot wheels of this room, by wheelSpinId (a second can arrive while one plays: the wheel
  // manager queues it). Each result applies once, from the JACKPOT_WHEEL_SPIN ack or our
  // game:jackpot_wheel_result, whichever comes first.
  private class OwnWheel
  {
    internal string fishId; // its jackpot_win is shown by the wheel
    internal bool spinPending;
    internal bool resultHandled;
  }
  private readonly Dictionary<string, OwnWheel> ownWheels = new();

  // Our kill: with a jackpot wheel (killEffect.jackpotWheel.segments) the kill pays nothing and
  // the wheel shows the win at its end; a jackpot fish paid directly (no wheel) shows the rainbow
  // popup and the win text at once. Every other fish: the usual payout.
  private void PlayOwnKillPayout(JObject payload, ShotResultPayload result, float payout)
  {
    if (TryReadWheelTrigger(payload, result.fishId, result.FishTypeName))
    {
      if (payout > 0f)
        GameLog.Warn(LogCategory.Balance, WithJson($"Kill {result.fishId} ({result.FishTypeName}) has a jackpot wheel and a payout {payout:N2}; the wheel shows only its own win", inboundJson));
      FishManager.Instance.MarkOpensWheel(result.fishId);
      FishManager.Instance.PlayKillPayout(result.fishId, payout, (float?)result.multiplier, GunManager.Instance?.LocalRig, skipRainbow: true);
      return;
    }

    if (payout > 0f && FishManager.Instance.TryGetFish(result.fishId, out var fish) && fish.data != null && (fish.data.fishType == FishType.Jackpot_Fish || fish.data.fishType == FishType.Jackpot_Dragon))
      GameLog.Info(LogCategory.Socket, WithJson($"Jackpot fish {result.fishId} ({result.FishTypeName}) paid {payout:N2} directly (no wheel)", inboundJson));
    FishManager.Instance.PlayKillPayout(result.fishId, payout, (float?)result.multiplier, GunManager.Instance?.LocalRig); // rainbow popup and both win texts
  }

  // An opponent's kill, shown like ours at their rig. Only they get their wheel's result, so a
  // wheel kill shows just its coins here.
  private void PlayOpponentKillPayout(JObject payload, ShotResultPayload result, float payout, SeatRig winner)
  {
    bool opensWheel = payload.SelectToken("killEffect.jackpotWheel") is JObject;
    if (opensWheel)
      FishManager.Instance.MarkOpensWheel(result.fishId);
    FishManager.Instance.PlayKillPayout(result.fishId, payout, (float?)result.multiplier, winner, skipRainbow: opensWheel);
  }

  private bool IsOwnWheelFish(string fishId)
  {
    if (string.IsNullOrEmpty(fishId))
      return false;
    foreach (var wheel in ownWheels.Values)
      if (wheel.fishId == fishId)
        return true;
    return false;
  }

  // Every jackpot event logs its raw JSON at Info, so new payload shapes can be captured.

  private void OnJackpotPoolsUpdate(JObject payload)
  {
    if (GameLog.IsOn(LogCategory.Socket))
      GameLog.Info(LogCategory.Socket, WithJson("game:jackpot_pools_update", inboundJson));
    // May arrive flat ({ speed, lucky, prize }) or wrapped in { jackpotPools: {...} }.
    var pools = (payload["jackpotPools"] as JObject ?? payload).ToObject<MLFGJackpotPools>();
    if (pools != null)
      JackpotManager.Instance.SetPools(pools, true);
  }

  private void OnJackpotWin(JObject payload)
  {
    GameLog.Info(LogCategory.Socket, WithJson("game:jackpot_win", inboundJson));
    var win = payload.ToObject<JackpotWinPayload>();
    if (win == null)
      return;

    // Sent only to the winner.
    // A wheel's JACKPOT slice also sends this (live): the wheel result already shows that win, so
    // only a jackpot won outside the wheel plays the text here.
    if (IsOwnWheelFish(win.fishId))
      GameLog.Info(LogCategory.Socket, $"jackpot_win {win.tier} {win.totalJackpotWin:N2} is our wheel's ({win.fishId}); text shown by the wheel");
    else
      RewardEffectsManager.Instance.PlayGunWinText((float)(win.totalJackpotWin ?? 0));
    if (win.balance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(win.balance.Value);
  }

  // Fallback: the backend now sends the trigger in the kill's SHOOT ack (2026-11-27), but if the
  // separate event still arrives it goes through the same path and repeats are ignored.
  private void OnJackpotWheelTriggered(JObject payload)
  {
    GameLog.Info(LogCategory.Socket, WithJson("game:jackpot_wheel_triggered", inboundJson));
    var trigger = payload.ToObject<JackpotWheelTriggeredPayload>();
    if (trigger != null)
      HandleWheelTrigger(trigger, "event");
  }

  // Live: killEffect.jackpotWheel. Falls back to any object holding a wheelSpinId in case it moves.
  private bool TryReadWheelTrigger(JObject result, string fishId, string fishType)
  {
    var holder = result.SelectToken("killEffect.jackpotWheel") as JObject;
    if (holder == null && result.SelectToken("$..wheelSpinId")?.Parent?.Parent is JObject found)
    {
      holder = found;
      GameLog.Warn(LogCategory.Socket, WithJson($"Jackpot wheel for {fishId} found outside killEffect.jackpotWheel", result.ToString(Formatting.None)));
    }
    if (holder == null)
      return false;

    var trigger = holder.ToObject<JackpotWheelTriggeredPayload>();
    if (trigger == null || string.IsNullOrEmpty(trigger.wheelSpinId))
      return false;
    if (trigger.segments == null || trigger.segments.Count == 0)
    {
      GameLog.Warn(LogCategory.Socket, WithJson($"Jackpot wheel {trigger.wheelSpinId} for {fishId} has no segments; ignored", holder.ToString(Formatting.None)));
      return false;
    }
    if (string.IsNullOrEmpty(trigger.fishId)) trigger.fishId = fishId;
    if (string.IsNullOrEmpty(trigger.fishType)) trigger.fishType = fishType;
    HandleWheelTrigger(trigger, "kill result");
    return true;
  }

  // Jackpot data is sent only to the winner, so a trigger without a userId is ours.
  private void HandleWheelTrigger(JackpotWheelTriggeredPayload trigger, string source)
  {
    if (string.IsNullOrEmpty(trigger.wheelSpinId))
      return;
    if (!string.IsNullOrEmpty(trigger.userId) && !IsOwnUser(trigger.userId))
    {
      GameLog.Warn(LogCategory.Socket, $"Jackpot wheel {trigger.wheelSpinId} ({source}) is for {trigger.userId}, not us; ignored");
      return;
    }
    if (ownWheels.ContainsKey(trigger.wheelSpinId))
    {
      GameLog.Info(LogCategory.Socket, $"Jackpot wheel {trigger.wheelSpinId} ({source}) already open; repeat ignored");
      return;
    }

    GameLog.Info(LogCategory.Socket,
      $"Jackpot wheel {trigger.wheelSpinId} ({source}): fish {trigger.fishId} ({trigger.fishType}), {trigger.segments?.Count ?? 0} slices, timeout {trigger.timeoutSeconds?.ToString() ?? "default"} s");
    ownWheels[trigger.wheelSpinId] = new OwnWheel { fishId = trigger.fishId };
    RunWhenClockReady(() => JackpotWheelManager.Instance.Show(trigger));
  }

  // Sent on the player's tap or when the countdown runs out. One request per spin.
  internal void SendJackpotWheelSpin(string wheelSpinId)
  {
    if (wheelSpinId == null || !ownWheels.TryGetValue(wheelSpinId, out var wheel) || wheel.resultHandled)
    {
      GameLog.Info(LogCategory.Socket, $"JACKPOT_WHEEL_SPIN {wheelSpinId} not sent: no open spin");
      return;
    }
    if (wheel.spinPending)
    {
      GameLog.Info(LogCategory.Socket, $"JACKPOT_WHEEL_SPIN {wheelSpinId} not sent: request pending");
      return;
    }

    wheel.spinPending = true;
    var request = new JackpotWheelSpinPayload { roomId = RoomId, wheelSpinId = wheelSpinId };
    bool sent = SendRequest(MLFGRequestTypes.JackpotWheelSpin, request, ack =>
    {
      wheel.spinPending = false;
      if (ack == null)
      {
        // The broadcast may still bring the result; if not, the wheel must not hang.
        GameLog.Error(LogCategory.Socket, $"JACKPOT_WHEEL_SPIN {wheelSpinId} ack timed out");
        if (!wheel.resultHandled)
        {
          wheel.resultHandled = true;
          JackpotWheelManager.Instance.Abort(wheelSpinId);
        }
        return;
      }

      string json = ack.ToString(Formatting.None);
      if (IsRejected(ack))
      {
        if (!wheel.resultHandled)
        {
          wheel.resultHandled = true;
          JackpotWheelManager.Instance.Abort(wheelSpinId);
        }
        return;
      }

      GameLog.Info(LogCategory.Socket, WithJson($"JACKPOT_WHEEL_SPIN {wheelSpinId} accepted", json));
      var result = (ack["payload"] as JObject ?? ack).ToObject<JackpotWheelResultPayload>();
      if (result != null)
        HandleOwnWheelResult(result, wheelSpinId, "ack");
    });

    if (!sent)
    {
      wheel.spinPending = false;
      wheel.resultHandled = true;
      JackpotWheelManager.Instance.Abort(wheelSpinId);
    }
  }

  // Our wheel's result as an event. May come before or after the ack, or alone if the server spins
  // by itself on timeout.
  private void OnJackpotWheelResult(JObject payload)
  {
    GameLog.Info(LogCategory.Socket, WithJson("game:jackpot_wheel_result", inboundJson));
    var result = payload.ToObject<JackpotWheelResultPayload>();
    if (result == null)
      return;

    // Sent only to the winner (backend, 2026-11-27). Without an id: the wheel waiting on its spin.
    string wheelSpinId = result.wheelSpinId;
    if (string.IsNullOrEmpty(wheelSpinId))
    {
      foreach (var pair in ownWheels)
        if (!pair.Value.resultHandled && (wheelSpinId == null || pair.Value.spinPending))
          wheelSpinId = pair.Key;
    }
    HandleOwnWheelResult(result, wheelSpinId, "event");
  }

  private void HandleOwnWheelResult(JackpotWheelResultPayload result, string wheelSpinId, string source)
  {
    if (wheelSpinId == null || !ownWheels.TryGetValue(wheelSpinId, out var wheel) || wheel.resultHandled)
      return;
    wheel.resultHandled = true;
    if (string.IsNullOrEmpty(result.wheelSpinId))
      result.wheelSpinId = wheelSpinId;

    if (result.balance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(result.balance.Value);
    else
      GameLog.Warn(LogCategory.Balance, $"Jackpot wheel {source} has no balance");

    GameLog.Info(LogCategory.Socket,
      $"Jackpot wheel {wheelSpinId} ({source}): slice {result.targetSegmentIndex?.ToString() ?? "-"}, " +
      $"{(result.outcome?.IsJackpot == true ? result.outcome.tierName ?? result.outcome.tier : $"{result.outcome?.multiplier ?? 0}x")}, win {result.outcome?.winAmount ?? 0:N2}");
    JackpotWheelManager.Instance.OnResult(result);
  }

  private void ResetJackpotWheel()
  {
    ownWheels.Clear();
    JackpotWheelManager.Instance.Close();
  }
}
