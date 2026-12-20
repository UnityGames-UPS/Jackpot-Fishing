using UnityEngine;
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Electric cannon (energy boost): charge per bet, GET_ENERGY_STATE, ENERGY_BOOST and its broadcast.
internal partial class SocketIOManager
{
  // Electric cannon (energy boost): our charge, from init and every FIRE/SHOOT/claim ack.
  internal MLFGEnergyState Energy { get; private set; }
  internal bool EnergyBoostEnabled { get; private set; }
  internal bool EnergyClaimPending { get; private set; }
  // Our own discharge plays once: from the ENERGY_BOOST ack or our energy_boost_triggered, whichever is first.
  private bool ownBoostPlayed = true;
  private int boostBetIndex; // the betIndex of our last ENERGY_BOOST
  private string boostRoomId; // the room it was sent in, null = none sent yet
  // The bet index Energy belongs to; -1 unknown (then treated as the current bet).
  private int energyBetIndex = -1;
  private string energyHall; // the last init's hall, null = no init yet
  // GET_ENERGY_STATE on bet change, debounced so fast +/- presses send one request.
  private const float EnergyStateDebounce = 0.2f;
  private int energyStateBetIndex = -1; // -1: nothing waiting to be sent
  private float energyStateSendAt;
  // Each GET_ENERGY_STATE gets a number; only the ack of the latest one is applied or clears pending.
  private int energyStateSeq;
  private int energyStateAwaitingSeq; // 0: no ack awaited
  private bool energyStateAwaitingAck => energyStateAwaitingSeq != 0;
  // The button stays off until the charge for the new bet arrives.
  internal bool EnergyStatePending => energyStateBetIndex >= 0 || energyStateAwaitingAck;

  // FIRE/SHOOT acks carry payload.energy (live-confirmed on SHOOT). betIndex and
  // roomId are the ones we sent: an ack landing after a hall switch carries the old room's charge.
  private void ApplyAckEnergy(JObject ack, int betIndex, string roomId)
  {
    var energy = (ack.SelectToken("payload.energy") ?? ack["energy"]) as JObject;
    if (energy == null)
      return;
    if (roomId != RoomId)
    {
      GameLog.Info(LogCategory.Socket, $"Energy from ack ignored: for room {roomId}, current is {RoomId}");
      return;
    }
    ApplyEnergy(energy.ToObject<MLFGEnergyState>(), "ack", betIndex);
  }

  // Server-authoritative: shown as sent. betIndex is the bet the state belongs to (the request's,
  // or the payload's). A state for a bet we've left (a shot ack in flight across a bet change)
  // is dropped so the bar doesn't flicker. Matched by index, not currentBet: a torpedo reports
  // currentBet = bet × 4 (live: 0.8 at bet 0.2). null betIndex: applied, bet unknown.
  private void ApplyEnergy(MLFGEnergyState energy, string source, int? betIndex)
  {
    if (energy == null)
      return;
    int current = CurrentBetIndex;
    if (betIndex.HasValue && betIndex.Value != current)
    {
      GameLog.Info(LogCategory.Socket, $"Energy from {source} ignored: for bet index {betIndex.Value}, current is {current}");
      return;
    }
    Energy = energy;
    energyBetIndex = betIndex ?? -1;
    EnergyBoostManager.Instance?.OnEnergyChanged();
  }

  // init's charge. After a hall switch it's still the old room's (live: 100% and ready in a room where
  // ENERGY_BOOST is refused), so it's dropped and ResetBet, later in ApplyInit, asks for the real one.
  private void ApplyInitEnergy(MLFGInitData init)
  {
    // Init usually beats the JOIN_LEVEL ack; the hall check covers the other order.
    bool switched = pendingJoinLevel != null || (energyHall != null && energyHall != init.currentHall);
    energyHall = init.currentHall;
    var energyBoost = init.gameData?.capabilities?.energyBoost;
    EnergyBoostEnabled = energyBoost?.enabled ?? false;
    Energy = switched ? null : energyBoost;
    energyBetIndex = switched ? -1 : init.player?.betIndex ?? -1;
    energyStateBetIndex = -1;
    energyStateAwaitingSeq = 0;
    if (switched)
      GameLog.Info(LogCategory.Socket, $"Hall switch: init energy ({energyBoost?.progressPercent}%) ignored, asking for the real charge");
  }

  private int CurrentBetIndex => BetBalanceManager.Instance != null ? BetBalanceManager.Instance.BetIndex : 0;

#if UNITY_EDITOR
  // Editor mock (FishManager, Shift+E): adds step % to the charge, wrapping to 0 after 100.
  internal void MockStepEnergy(double step)
  {
    double current = Energy?.progressPercent ?? 0.0;
    double next = current >= 100.0 ? 0.0 : Math.Min(100.0, current + step);
    GameLog.Info(LogCategory.UI, $"Mock energy {current:0.#}% -> {next:0.#}%");
    ApplyEnergy(new MLFGEnergyState { progressPercent = next, isReady = next >= 100.0 }, "mock", null);
  }
#endif

  // Energy's isReady counts only for the bet it belongs to. After a GET_ENERGY_STATE that timed
  // out, was rejected or carried no energy, Energy still holds the old bet's state.
  internal bool EnergyIsForCurrentBet => energyBetIndex < 0 || energyBetIndex == CurrentBetIndex;

  // Bet changed (also the reset on every init): ask for our charge rescaled to the new bet.
  internal void RequestEnergyState(int betIndex)
  {
    if (!EnergyBoostEnabled)
      return;
    if (Energy != null && energyBetIndex == betIndex)
    {
      energyStateBetIndex = -1; // already scaled to this bet (e.g. back to the bet we just left)
      EnergyBoostManager.Instance?.OnEnergyChanged();
      return;
    }
    energyStateBetIndex = betIndex;
    energyStateSendAt = Time.unscaledTime + EnergyStateDebounce;
    EnergyBoostManager.Instance?.OnEnergyChanged();
  }

  private void SendGetEnergyState()
  {
    int betIndex = energyStateBetIndex;
    energyStateBetIndex = -1;
    if (!IsConnected || string.IsNullOrEmpty(RoomId))
    {
      EnergyBoostManager.Instance?.OnEnergyChanged();
      return;
    }

    int seq = ++energyStateSeq;
    energyStateAwaitingSeq = seq;
    bool sent = SendRequest(MLFGRequestTypes.GetEnergyState, new GetEnergyStatePayload { roomId = RoomId, betIndex = betIndex }, ack =>
    {
      // A newer request (or a re-init) has replaced this one: its charge is for a bet we left.
      if (seq != energyStateAwaitingSeq)
      {
        GameLog.Info(LogCategory.Socket, $"GET_ENERGY_STATE #{seq} at bet {betIndex} superseded, ack ignored");
        return;
      }
      energyStateAwaitingSeq = 0;
      if (ack == null)
      {
        EnergyBoostManager.Instance?.OnEnergyChanged();
        return;
      }
      string json = ack.ToString(Formatting.None);
      if (IsRejected(ack))
      {
        EnergyBoostManager.Instance?.OnEnergyChanged();
        return;
      }
      // The ack is the only source of the charge (no energy_state_update event).
      // Accepts payload.energy or a flat payload.
      var payload = ack["payload"] as JObject;
      var energy = (payload?["energy"] ?? ack["energy"]) as JObject;
      if (energy == null && payload != null && (payload["progressPercent"] != null || payload["currentCharge"] != null))
        energy = payload;
      if (energy != null)
        ApplyEnergy(energy.ToObject<MLFGEnergyState>(), "GET_ENERGY_STATE ack", betIndex);
      else
      {
        GameLog.Warn(LogCategory.Socket, WithJson($"GET_ENERGY_STATE at bet {betIndex} ack has no energy", json));
        EnergyBoostManager.Instance?.OnEnergyChanged();
      }
    });
    if (!sent)
    {
      energyStateAwaitingSeq = 0;
      EnergyBoostManager.Instance?.OnEnergyChanged();
    }
  }

  // ENERGY_BOOST: free discharge at betIndex; only turnover is consumed. The server picks the
  // fish. onSettled(true) once accepted. The discharge plays from the ack if it carries the
  // result, otherwise from our own game:energy_boost_triggered.
  internal void SendEnergyBoost(int betIndex, Action<bool> onSettled = null)
  {
    if (EnergyClaimPending)
    {
      GameLog.Info(LogCategory.Socket, "ENERGY_BOOST not sent: request pending");
      onSettled?.Invoke(false);
      return;
    }

    string requestId = $"boost_{(long)ServerClock.NowMs}_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
    EnergyClaimPending = true;
    ownBoostPlayed = false;
    boostBetIndex = betIndex;
    boostRoomId = RoomId;
    var request = new EnergyBoostPayload { roomId = RoomId, requestId = requestId, betIndex = betIndex };
    bool sent = SendRequest(MLFGRequestTypes.EnergyBoost, request, ack =>
    {
      EnergyClaimPending = false;
      if (ack == null)
      {
        GameLog.Error(LogCategory.Socket, $"ENERGY_BOOST {requestId} ack timed out");
        onSettled?.Invoke(false);
        return;
      }

      string json = ack.ToString(Formatting.None);
      if (IsRejected(ack))
      {
        ownBoostPlayed = true; // a late broadcast for a rejected request is not ours to play
        onSettled?.Invoke(false);
        return;
      }

      // Live ack (2026-12-07): payload has kills, totalWinAmount, balance (= activatorBalance) and energy.
      GameLog.Info(LogCategory.Socket, WithJson($"ENERGY_BOOST {requestId} accepted", json));
      var result = (ack["payload"] as JObject ?? ack).ToObject<EnergyBoostResult>();
      if (result?.kills != null)
        PlayOwnEnergyBoost(result, "ack");
      else if (result?.energy != null && !BoostIsFromOldRoom)
        ApplyEnergy(result.energy, "ENERGY_BOOST ack", betIndex);
      onSettled?.Invoke(true);
    });

    if (!sent)
    {
      EnergyClaimPending = false;
      ownBoostPlayed = true;
      onSettled?.Invoke(false);
    }
  }

  // We switched halls since our last ENERGY_BOOST: its charge and fish belong to the room we left.
  private bool BoostIsFromOldRoom => boostRoomId != null && boostRoomId != RoomId;

  // First of the ack / our broadcast: balance, energy and the discharge. The second only applies energy.
  // After a hall switch only the balance still counts.
  private void PlayOwnEnergyBoost(EnergyBoostResult result, string source)
  {
    bool oldRoom = BoostIsFromOldRoom;
    if (result.energy != null && !oldRoom)
      ApplyEnergy(result.energy, $"ENERGY_BOOST {source}", boostBetIndex);
    if (ownBoostPlayed)
      return;
    ownBoostPlayed = true;

    if (result.balance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(result.balance.Value);
    else
      GameLog.Warn(LogCategory.Balance, $"ENERGY_BOOST {source} has no balance (totalWinAmount {result.totalWinAmount ?? 0:N2}); keeping the last server balance until the next one arrives");
    if (oldRoom)
    {
      GameLog.Info(LogCategory.Socket, $"ENERGY_BOOST {source} discharge ignored: for room {boostRoomId}, current is {RoomId}");
      return;
    }
    RunWhenClockReady(() => EnergyBoostManager.Instance.PlayDischarge(result.kills));
  }

  // Room broadcast of any player's discharge.
  private void OnEnergyBoostTriggered(JObject payload)
  {
    GameLog.Info(LogCategory.Socket, WithJson("game:energy_boost_triggered", inboundJson));
    var result = payload.ToObject<EnergyBoostResult>();
    if (result == null)
      return;

    if (IsOwnShot(result.activatorUserId))
    {
      PlayOwnEnergyBoost(result, "broadcast");
      return;
    }

    if (result.balance.HasValue && !string.IsNullOrEmpty(result.activatorUserId))
      GunManager.Instance?.SetOpponentBalance(result.activatorUserId, result.balance.Value);
    EnergyBoostManager.Instance.PlayDischarge(result.kills, result.activatorUserId ?? "");
  }
}
