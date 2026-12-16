using UnityEngine;
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Room freeze: FREEZE request and the room_frozen / room_unfrozen events.
internal partial class SocketIOManager
{
  // gameData.capabilities.freeze.cost (config default 30 coins).
  private const float DefaultFreezeCost = 30f;
  internal float FreezeCost { get; private set; } = DefaultFreezeCost;
  // gameData.capabilities.freeze.durationMs: one click's freeze and personal cooldown length.
  private const double DefaultFreezeDurationMs = 10000;
  internal double FreezeDurationMs { get; private set; } = DefaultFreezeDurationMs;
  private bool freezePending;

  private void OnRoomFrozen(JObject payload)
  {
    var frozen = payload.ToObject<RoomFrozenPayload>();
    MLFGActiveFreeze freeze = frozen?.startTime > 0 ? frozen : frozen?.freeze;
    if (freeze == null || freeze.startTime <= 0)
    {
      GameLog.Warn(LogCategory.Socket, WithJson("game:room_frozen without startTime", inboundJson));
      return;
    }

    string activator = frozen.activatorUserId ?? freeze.activatorUserId;
    bool own = IsOwnUser(activator);
    if (!own && frozen.balance.HasValue)
      GunManager.Instance?.SetOpponentBalance(activator, frozen.balance.Value);

    GameLog.Info(LogCategory.Socket, WithJson(
      $"room_frozen {frozen.actionType ?? "?"} by {activator}{(own ? " (us)" : "")}: +{frozen.extendedByMs?.ToString("F0") ?? "?"} ms, " +
      $"total {frozen.totalDurationMs?.ToString("F0") ?? "?"} ms", inboundJson));
    FishManager.Instance?.BeginRoomFreeze(freeze, $"room_frozen {frozen.actionType}", own, frozen.userCooldownExpiresAt ?? 0);
  }

  private void OnRoomUnfrozen(JObject payload)
  {
    var unfrozen = payload.ToObject<RoomUnfrozenPayload>();
    // The server shifts every fish by totalFrozenMs; we shift by endTime - startTime (often already,
    // at the local endTime fallback). They should match, or fish and hitboxes drift apart.
    if (unfrozen?.totalFrozenMs != null && RoomFreeze.TryGetSpanMs(out double ourSpanMs))
    {
      string summary = $"room_unfrozen: server totalFrozenMs {unfrozen.totalFrozenMs:F0}, ours {ourSpanMs:F0}";
      if (Math.Abs(unfrozen.totalFrozenMs.Value - ourSpanMs) > 1)
        GameLog.Warn(LogCategory.Fish, WithJson(summary + $"; fish are {unfrozen.totalFrozenMs.Value - ourSpanMs:F0} ms off the server", inboundJson));
      else
        GameLog.Info(LogCategory.Fish, WithJson(summary, inboundJson));
    }
    FishManager.Instance?.EndRoomFreeze(unfrozen?.unfrozenAt ?? 0, "room_unfrozen", true);
  }

  // Our own freeze (userId match). False with no userId yet.
  private bool IsOwnUser(string userId) =>
    !string.IsNullOrEmpty(userId) && userId == UserId;

  // FREEZE: room-wide fish freeze for FreezeCost. onSettled(true) once the server accepts.
  // During another player's freeze it extends the room (actionType EXTENDED). The ack carries our
  // balance, the room's activeFreeze and our cooldown; game:room_frozen repeats it for everyone.
  // FreezeManager blocks it during our own cooldown; the server rejects it too (cooldownExpiresAt).
  internal void SendFreeze(Action<bool> onSettled = null)
  {
    if (freezePending)
    {
      GameLog.Info(LogCategory.Socket, "FREEZE not sent: request pending");
      onSettled?.Invoke(false);
      return;
    }

    string requestId = "freeze_" + Guid.NewGuid().ToString("N");
    freezePending = true;
    bool sent = SendRequest(MLFGRequestTypes.Freeze, new FreezePayload { roomId = RoomId, requestId = requestId }, ack =>
    {
      freezePending = false;
      if (ack == null)
      {
        GameLog.Error(LogCategory.Socket, $"FREEZE {requestId} ack timed out");
        onSettled?.Invoke(false);
        return;
      }

      string json = ack.ToString(Formatting.None);
      var result = (ack["payload"] as JObject ?? ack).ToObject<FreezeAckPayload>();
      if (IsRejected(ack))
      {
        // { success: false, payload: { message, cooldownExpiresAt? } }
        GameLog.Warn(LogCategory.Socket, WithJson($"FREEZE {requestId} rejected: {result?.message}", json));
        FreezeManager.Instance.OnFreezeRejected(result?.message, result?.cooldownExpiresAt ?? 0);
        onSettled?.Invoke(false);
        return;
      }

      ApplyAckBalance(MLFGRequestTypes.Freeze, requestId, ack);
      var freeze = result?.activeFreeze;
      if (freeze != null)
      {
        GameLog.Info(LogCategory.Socket, $"FREEZE {requestId} {result.actionType ?? "?"}: +{result.extendedByMs?.ToString("F0") ?? "?"} ms, " +
          $"room until {freeze.endTime:F0}, our cooldown until {result.userCooldownExpiresAt?.ToString("F0") ?? "?"}");
        double cooldown = result.userCooldownExpiresAt ?? 0;
        RunWhenClockReady(() => FishManager.Instance?.BeginRoomFreeze(freeze, $"FREEZE ack {result.actionType}", true, cooldown));
      }
      else
        GameLog.Warn(LogCategory.Socket, WithJson($"FREEZE {requestId} ack has no activeFreeze, waiting for game:room_frozen", json));
      onSettled?.Invoke(true);
    });

    if (!sent)
    {
      freezePending = false;
      onSettled?.Invoke(false);
    }
  }
}
