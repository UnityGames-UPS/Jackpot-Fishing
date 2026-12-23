using System.Collections.Generic;
using UnityEngine;
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Outbound requests: FIRE, SHOOT, LASER_STOP, JOIN_LEVEL, the shared SendRequest with its ack
// timeout, and the request-limit backoff.
internal partial class SocketIOManager
{
  // After the server's "Too many requests" error, every gun holds fire so the limit can reset.
  // The server keeps refusing for a while once tripped, so the pause doubles on each repeat
  // (1.5, 3, 6, 12 s) and resets once a request is answered again.
  private const float RequestLimitBackoff = 1.5f;
  private const float MaxRequestLimitBackoff = 12f;
  // A room move can take the server longer than an ordinary request.
  internal const float JoinLevelAckTimeout = 10f;
  private int requestLimitStrikes;
  private float shotsPausedUntil;

  // Recent `request` emits, so the request-limit error can say what we actually sent.
  private const float RequestHistorySeconds = 5f;
  private readonly Queue<(float time, string type)> recentRequests = new();

  // FIRE charges the shot. onAccepted runs on a successful ack; onRejected runs if the shot
  // can't be sent, times out or the server refuses it.
  // targetFishId (locked shots only) lets the server refuse a shot at a fish that is already gone
  // (TARGET_NOT_FOUND, nothing charged).
  internal void SendFire(string weaponType, string bulletId, Vector2 origin, float angle, int betIndex, Action onAccepted, Action onRejected, string targetFishId = null)
  {
    var payload = new FirePayload
    {
      weaponType = weaponType,
      origin = new MLFGVec3(origin),
      angle = angle,
      clientTs = (long)ServerClock.NowMs,
      roomId = RoomId,
      bulletId = bulletId,
      betIndex = betIndex,
      targetFishId = targetFishId,
      targetFishType = FishTypeOf(targetFishId)
    };
    float sentAt = Time.unscaledTime;

    bool sent = SendRequest(MLFGRequestTypes.Fire, payload, ack =>
    {
      if (ack == null)
      {
        onRejected?.Invoke();
        return;
      }

      if (IsRejected(ack))
      {
        onRejected?.Invoke();
        if (!HandleTargetNotFound(ack, targetFishId))
          BetBalanceManager.Instance.OnFireRejected(RejectionMessage(ack), sentAt);
        return;
      }

      ApplyAckBalance(MLFGRequestTypes.Fire, bulletId, ack);
      ApplyAckEnergy(ack, betIndex, payload.roomId);
      onAccepted?.Invoke();
    });

    if (!sent)
      onRejected?.Invoke();
  }

  // Every fired bullet sends exactly one SHOOT (hit or miss). It settles the shot and pays any
  // win; the bet was already charged by FIRE. The laser sends no FIRE: its SHOOT is charged
  // directly. onSettled(accepted) runs once: on the ack, a rejection, a timeout or if not sent.
  internal void SendShoot(string weaponType, string bulletId, Vector2 origin, Vector2 lastBouncePoint, Vector2 aimTarget, int bounceCount, int betIndex, string targetFishId, double clientTs, Action<bool> onSettled = null)
  {
    var payload = new ShootPayload
    {
      weaponType = weaponType,
      origin = new MLFGVec3(origin),
      lastBouncePoint = new MLFGVec3(lastBouncePoint),
      aimTarget = new MLFGVec3(new Vector2(Mathf.Round(aimTarget.x), Mathf.Round(aimTarget.y))),
      clientTs = (long)clientTs,
      roomId = RoomId,
      bulletId = bulletId,
      bounceCount = bounceCount,
      betIndex = betIndex,
      targetFishId = targetFishId,
      targetFishType = FishTypeOf(targetFishId)
    };
    float sentAt = Time.unscaledTime;
    int epoch = RoomEpoch;

    bool sent = SendRequest(MLFGRequestTypes.Shoot, payload, ack =>
    {
      if (ack == null)
      {
        onSettled?.Invoke(false);
        return;
      }

      if (IsRejected(ack))
      {
        if (!HandleTargetNotFound(ack, targetFishId) && weaponType == MLFGWeaponIds.Laser)
          BetBalanceManager.Instance.OnFireRejected(RejectionMessage(ack), sentAt); // the laser's SHOOT is the charge
        onSettled?.Invoke(false);
        return;
      }

      ApplyAckBalance(MLFGRequestTypes.Shoot, bulletId, ack);
      ApplyAckEnergy(ack, betIndex, payload.roomId);

      // The shooter gets the full result here (the shot_result broadcast skips the sender), so
      // play kills, rewards and effects from the ack. OnShotResult drops a repeat by shotId.
      // A result from a room we've since left has nothing to play on here (its balance is applied).
      if (ack["payload"] is JObject result && result["outcome"] != null && epoch == RoomEpoch)
      {
        if (payload.roomId != RoomId)
          result.Remove("energy"); // the old room's charge: OnShotResult would apply it here
        RunWhenClockReady(() =>
        {
          JToken previous = inboundToken;
          inboundToken = result;
          try { OnShotResult(result); }
          finally { inboundToken = previous; }
        });
      }
      onSettled?.Invoke(true);
    });

    if (!sent)
      onSettled?.Invoke(false);
  }

  // Server fish type of a fish ID, for the targetFishType field next to every targetFishId we send.
  // Types are remembered after the first lookup, so a fish that has already despawned (a laser
  // stop after its target died, a torpedo landing late) still sends its type. Null if never seen.
  private readonly Dictionary<string, string> sentFishTypes = new Dictionary<string, string>();
  private const int MaxSentFishTypes = 512;

  private string FishTypeOf(string fishId)
  {
    if (string.IsNullOrEmpty(fishId))
      return null;

    if (FishManager.Instance != null && FishManager.Instance.TryGetFish(fishId, out var fish))
    {
      string variant = fish.data?.variant;
      if (!string.IsNullOrEmpty(variant))
      {
        if (sentFishTypes.Count >= MaxSentFishTypes && !sentFishTypes.ContainsKey(fishId))
          sentFishTypes.Clear();
        sentFishTypes[fishId] = variant;
        return variant;
      }
    }

    return sentFishTypes.TryGetValue(fishId, out var known) ? known : null;
  }

  // The local laser beam stopped (target gone, pointer up, tap on water, gun switch).
  // Not sent when the beam just moves to a new target: SHOOT carries the new targetFishId.
  internal void SendLaserStop(string targetFishId)
  {
    if (!IsConnected || string.IsNullOrEmpty(RoomId))
      return;

    var payload = new LaserStopPayload
    {
      weaponType = MLFGWeaponIds.Laser,
      roomId = RoomId,
      targetFishId = targetFishId,
      targetFishType = FishTypeOf(targetFishId)
    };
    SendRequest(MLFGRequestTypes.LaserStop, payload, _ => { });
  }

  // Shots stamp RoomEpoch when fired; false once a hall switch has started since then.
  internal bool IsCurrentRoom(int roomEpoch) => roomEpoch == RoomEpoch;

  // Hall switch. The server answers with the ack callback (live; a JOIN_LEVEL_ACK event is also
  // handled) and then pushes a fresh game:init with the new room's snapshot. onSettled runs once:
  // true on a successful ack, false if it can't be sent, times out or is refused.
  internal void SendJoinLevel(string level, Action<bool> onSettled)
  {
    RoomEpoch++;
    pendingJoinLevel = onSettled;
    bool sent = SendRequest(MLFGRequestTypes.JoinLevel, new JoinLevelPayload { level = level }, ack =>
    {
      if (ack == null)
      {
        GameLog.Error(LogCategory.Socket, $"JOIN_LEVEL '{level}' ack timed out");
        SettleJoinLevel(false);
        return;
      }

      if (IsRejected(ack))
      {
        SettleJoinLevel(false);
        return;
      }

      HandleJoinLevelAck(ack["payload"] as JObject ?? ack, ack.ToString(Formatting.None), "callback");
    }, JoinLevelAckTimeout);

    if (!sent)
      SettleJoinLevel(false);
  }

  // In case the server also (or only) sends it as its own event.
  private void OnJoinLevelAck(JObject payload)
  {
    // Subscribe unwraps { payload }, so read success from the raw envelope.
    JObject envelope = ToAck(new JValue(inboundJson));
    if (envelope != null && IsRejected(envelope))
    {
      GameLog.Warn(LogCategory.Socket, WithJson("JOIN_LEVEL_ACK event: rejected", inboundJson));
      SettleJoinLevel(false);
      return;
    }
    HandleJoinLevelAck(payload, inboundJson, "event");
  }

  // Live, the ack only carries the move (roomId, oldRoomId, mode, level, hall, currentHall) and the
  // snapshot comes in its own game:init, usually just before the ack. Older servers put the full snapshot in the ack;
  // if gameData is there it's still applied like game:init (the init after it re-applies it).
  private void HandleJoinLevelAck(JObject payload, string json, string source)
  {
    if (pendingJoinLevel == null)
    {
      GameLog.Info(LogCategory.Socket, WithJson($"JOIN_LEVEL ack ({source}) with no switch pending, ignored", json));
      return;
    }

    var ack = payload?.ToObject<JoinLevelAckPayload>();
    if (ack == null)
    {
      GameLog.Warn(LogCategory.Socket, WithJson($"JOIN_LEVEL ack ({source}) unreadable", json));
      SettleJoinLevel(false);
      return;
    }

    GameLog.Info(LogCategory.Socket, $"JOIN_LEVEL ack ({source}): {ack.oldRoomId} -> {ack.roomId}, level {ack.level}, mode {ack.mode}");
    // The only place a switch gives the new room id: no room:joined follows and init has none.
    if (!string.IsNullOrEmpty(ack.roomId))
    {
      RoomId = ack.roomId;
      RestoreFreezeCooldown();
    }
    if (ack.gameData != null)
      ApplyInit(ack, $"JOIN_LEVEL ack ({source})", json);
    else
      GameLog.Info(LogCategory.Socket, WithJson($"JOIN_LEVEL ack ({source}) has no snapshot, waiting for game:init", json));

    SettleJoinLevel(true);
  }

  private void SettleJoinLevel(bool ok)
  {
    var callback = pendingJoinLevel;
    pendingJoinLevel = null;
    callback?.Invoke(ok);
  }

  private static bool IsRejected(JObject ack) =>
    ack["success"] is JValue success && success.Type == JTokenType.Boolean && !(bool)success;

  // Most rejections carry payload.message; energy and wheel ones put a top-level error instead.
  private static string RejectionMessage(JObject ack) =>
    (string)(ack.SelectToken("payload.message") ?? ack["message"] ?? ack.SelectToken("payload.error") ?? ack["error"]);

  // A locked shot refused because its fish is already gone (nothing charged): drop the lock.
  private bool HandleTargetNotFound(JObject ack, string targetFishId)
  {
    string code = (string)(ack.SelectToken("payload.code") ?? ack["code"]);
    if (code != MLFGErrorCodes.TargetNotFound)
      return false;
    string fishId = (string)(ack.SelectToken("payload.targetFishId") ?? ack["targetFishId"]) ?? targetFishId;
    GunManager.Instance?.OnTargetLost(fishId);
    return true;
  }

  private void ApplyAckBalance(string type, string bulletId, JObject ack)
  {
    double? balance = ReadNumber(ack.SelectToken("payload.balance") ?? ack["balance"]);
    if (balance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(balance.Value);
    else if (type == MLFGRequestTypes.Shoot)
    {
      if (GameLog.IsOn(LogCategory.Balance)) // normal on a miss, so skip building the text when it won't print
        GameLog.Info(LogCategory.Balance, WithJson($"SHOOT {bulletId} ack has no balance (nothing paid)", ack.ToString(Formatting.None)));
    }
    else
      GameLog.Warn(LogCategory.Balance, WithJson($"{type} {bulletId} ack has no balance", ack.ToString(Formatting.None)));
  }

  // Every request carries an ack callback: the server always calls it.
  // ackTimeout: seconds to wait for the ack; 0 = requestAckTimeout.
  private bool SendRequest<T>(string type, T payload, Action<JObject> onAck, float ackTimeout = 0f)
  {
    float timeout = ackTimeout > 0f ? ackTimeout : requestAckTimeout;
    string json = JsonConvert.SerializeObject(new MLFGRequest<T> { type = type, payload = payload });
    if (!IsConnected)
    {
      GameLog.Warn(LogCategory.Socket, WithJson($"Not connected, dropping {type}", json));
      return false;
    }
    // Nothing more goes to the room we're leaving; the switch itself and exiting still go out.
    if (IsSwitchingRoom && type != MLFGRequestTypes.JoinLevel && type != MLFGRequestTypes.Home)
    {
      GameLog.Info(LogCategory.Socket, WithJson($"Hall switch in progress, dropping {type}", json));
      return false;
    }

    if (GameLog.IsOn(LogCategory.Payload))
      GameLog.Info(LogCategory.Payload, WithJson($"⬆ {type}", json));

    TrackRequest(type);
    bool acked = false;
    gameSocket
      .ExpectAcknowledgement<JToken>(token =>
      {
        acked = true;
        requestLimitStrikes = 0; // the server is answering again
        if (GameLog.IsOn(LogCategory.Payload))
          GameLog.Info(LogCategory.Payload, WithJson($"⬇ ack {type}", RawJson(token)));
        JObject ack = ToAck(token);
        // Every refusal reaches the Console (errors print in release builds too); callers only react.
        if (ack != null && IsRejected(ack))
          GameLog.Error(LogCategory.Socket, $"{type} rejected: {RejectionMessage(ack)}\nAck: {RawJson(token)}\nSent: {json}");
        onAck(ack);
      })
      .Timeout(TimeSpan.FromSeconds(timeout), _ =>
      {
        if (acked) return;
        GameLog.Warn(LogCategory.Socket, WithJson($"{type} ack timed out", json));
        onAck(null);
      })
      .Emit(MLFGEvents.Request, json);
    return true;
  }

  private void TrackRequest(string type)
  {
    float now = Time.unscaledTime;
    recentRequests.Enqueue((now, type));
    while (recentRequests.Count > 0 && now - recentRequests.Peek().time > RequestHistorySeconds)
      recentRequests.Dequeue();
  }

  // e.g. "Sent 7 requests in the last 1 s, 21 in 5 s. Last: FIRE -0.62s, SHOOT -0.55s (+70ms), ..."
  private string RecentRequestSummary()
  {
    float now = Time.unscaledTime;
    int lastSecond = 0;
    foreach (var r in recentRequests)
    {
      if (now - r.time <= 1f)
        lastSecond++;
    }

    var parts = new List<string>();
    float? previous = null;
    int skip = Mathf.Max(0, recentRequests.Count - 8);
    foreach (var r in recentRequests)
    {
      if (skip-- > 0) { previous = r.time; continue; }
      string gap = previous.HasValue ? $" (+{(r.time - previous.Value) * 1000f:F0}ms)" : "";
      parts.Add($"{r.type} -{now - r.time:F2}s{gap}");
      previous = r.time;
    }

    return $"Sent {lastSecond} requests in the last 1 s, {recentRequests.Count} in {RequestHistorySeconds:F0} s. Last: {string.Join(", ", parts)}";
  }

  // Money may arrive as a number or a numeric string.
  private static double? ReadNumber(JToken token)
  {
    if (token == null)
      return null;
    if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer)
      return token.ToObject<double>();
    if (token.Type == JTokenType.String &&
        double.TryParse((string)token, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value))
      return value;
    return null;
  }

  // Acks keep their envelope (balance may live under payload), so only parse strings here.
  private static JObject ToAck(JToken token)
  {
    if (token != null && token.Type == JTokenType.String)
    {
      try { token = JToken.Parse((string)token); }
      catch (JsonException) { return null; }
    }
    return token as JObject;
  }
}
