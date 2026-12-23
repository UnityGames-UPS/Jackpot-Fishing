using System.Collections;
using UnityEngine;
using System;
using Newtonsoft.Json.Linq;

// time_sync clock and heartbeat (3 missed pongs: reconnect popup, 15: disconnect), and the
// background focus timeout.
internal partial class SocketIOManager
{
  // Heartbeat: time_sync doubles as the ping; its ack (or a pong) is the pong.
  private bool hasEverConnected = false;
  private float pingInterval = 2f;
  private const int SyncBurstCount = 5;
  private const float SyncBurstInterval = 0.2f;
  private bool waitingForPong = false;
  private int missedPongs = 0;
  private const int MaxMissedPongs = 15;
  private Coroutine pingRoutine;

  // Background timeout (JS visibility bridge only)
  private bool hasFocus = true;
  private float focusLostTime = 0f;
  private Coroutine focusCheckRoutine;
  private float maxBackgroundTime = 60f;

  #region Clock sync and heartbeat

  private void OnTimeSyncAck(JObject payload)
  {
    OnPongReceived();

    var ack = payload.ToObject<TimeSyncAckPayload>();
    if (ack == null || ack.clientTime <= 0)
      return;

    bool wasSynced = ServerClock.IsSynced;
    ServerClock.AddSample(ack.clientTime, ack.serverTime);

    if (!wasSynced && ServerClock.IsSynced)
      GameLog.Info(LogCategory.Clock, WithJson($"Clock synced: offset {ServerClock.OffsetMs:F0} ms, rtt {ServerClock.LastRttMs:F0} ms", inboundJson));
    else if (GameLog.IsOn(LogCategory.Clock))
      GameLog.Info(LogCategory.Clock, WithJson($"time_sync rtt {ServerClock.LastRttMs:F0} ms, offset {ServerClock.OffsetMs:F0} ms", inboundJson));
  }

  private void OnPongReceived()
  {
    waitingForPong = false;
    missedPongs = 0;
  }

  private void SendTimeSync()
  {
    if (IsConnected)
      gameSocket.Emit(MLFGEvents.TimeSync, (long)ServerClock.LocalNowMs);
  }

  private void SendPing()
  {
    ResetPingRoutine();
    pingRoutine = StartCoroutine(PingCheck());
  }

  void ResetPingRoutine()
  {
    if (pingRoutine != null)
      StopCoroutine(pingRoutine);
    pingRoutine = null;
  }

  private IEnumerator PingCheck()
  {
    // Quick burst for an accurate first offset, then the regular heartbeat.
    for (int i = 0; i < SyncBurstCount; i++)
    {
      SendTimeSync();
      yield return new WaitForSecondsRealtime(SyncBurstInterval);
    }

    while (true)
    {
      if (missedPongs == 0)
      {
        UIManager.Instance.CloseConnectionPopups();
      }

      if (waitingForPong)
      {
        if (missedPongs == 2)
        {
          UIManager.Instance.ShowReconnectingPopup();
        }
        missedPongs++;
        GameLog.Warn(LogCategory.Socket, $"⚠️ Pong missed #{missedPongs}/{MaxMissedPongs}");

        if (missedPongs >= MaxMissedPongs)
        {
          GameLog.Error(LogCategory.Socket, $"❌ Unable to connect to server — {MaxMissedPongs} consecutive pongs missed.");
          IsInitialized = false;
          UIManager.Instance.ShowDisconnectedPopup();
          yield break;
        }
      }

      waitingForPong = true;
      SendTimeSync();
      yield return new WaitForSecondsRealtime(pingInterval);
    }
  }
  #endregion

  #region Focus timeout

  // Driven only by the JS visibility bridge (UIManager.OnFocusChanged), never OnApplicationFocus.
  // Does nothing while focusTimeoutEnabled is off (dev builds); prod builds must have it on.
  // A hidden tab runs no frames, so the coroutine only covers a visible but blurred page; a
  // hidden one is caught when it comes back. Real time, since Time.time stops while hidden.
  internal void HandleFocusChange(bool focus)
  {
    hasFocus = focus;

    if (!focus)
    {
      focusLostTime = Time.realtimeSinceStartup;
      if (focusTimeoutEnabled && focusCheckRoutine == null && !isExiting && !isBeingDestroyed)
        focusCheckRoutine = StartCoroutine(FocusTimeoutCheck());
    }
    else
    {
      if (focusCheckRoutine != null)
      {
        StopCoroutine(focusCheckRoutine);
        focusCheckRoutine = null;
        if (Time.realtimeSinceStartup - focusLostTime >= maxBackgroundTime)
          CloseForBackgroundTimeout();
      }
    }
  }

  private IEnumerator FocusTimeoutCheck()
  {
    while (focusTimeoutEnabled && !hasFocus && !isExiting && !isBeingDestroyed)
    {
      if (Time.realtimeSinceStartup - focusLostTime >= maxBackgroundTime)
      {
        focusCheckRoutine = null;
        CloseForBackgroundTimeout();
        yield break;
      }

      yield return new WaitForSecondsRealtime(1f);
    }

    focusCheckRoutine = null;
  }

  private void CloseForBackgroundTimeout()
  {
    if (!focusTimeoutEnabled || isExiting || isBeingDestroyed)
      return;

    GameLog.Warn(LogCategory.Lifecycle, "Background timeout — closing connection");
    IsInitialized = false;
    ResetPingRoutine();

    if (mainSocketManager != null)
    {
      try { mainSocketManager.Close(); }
      catch (Exception e) { GameLog.Warn(LogCategory.Lifecycle, $"Focus close error: {e.Message}"); }
    }

    UIManager.Instance?.ShowDisconnectedPopup();
  }
  #endregion
}
