using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System;
using Best.SocketIO;
using Best.SocketIO.Events;
using Best.SocketIO.Parsers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DG.Tweening;

// Networking for the ML-FG (server-authoritative) fish backend. Wire contract and DTOs:
// Scripts/Network/MLFGDtos.cs. The GameObject must stay named "SocketManager" (the JS bridge
// calls ReceiveAuthToken on it).
public class SocketIOManager : MonoBehaviour
{
  internal static SocketIOManager Instance;
  [Tooltip("Full-screen cover that blocks taps while connecting.")]
  [SerializeField] private GameObject blocker;
  private SocketManager MainSocketManager;
  private Socket MainGameSocket;
  [Tooltip("Talks to the web page / app that hosts the game.")]
  [SerializeField] internal JSFunctCalls JSManager;
  [Tooltip("Editor only: server address to connect to.")]
  [SerializeField] protected string TestSocketURI = "https://devrealtime.dingdinghouse.com/";
  protected string SocketURI = null;
  [Tooltip("Editor only: login token for the test server.")]
  [SerializeField] private string testToken;

  [Header("Focus timeout")]
  [Tooltip("Closes the connection after 60 s in the background. PROD builds: ON. Dev builds: OFF.")]
  [SerializeField] private bool focusTimeoutEnabled = true;

  [Header("ML-FG")]
  [Tooltip("Seconds to wait for the server to answer a request.")]
  [SerializeField] private float requestAckTimeout = 5f;
  [Tooltip("Max seconds to wait for the first clock sync before showing fish.")]
  [SerializeField] private float clockSyncWait = 2f; // max wait for the first clock sync before processing fish events

  [Header("Paused features (old backend)")]
  [Tooltip("Bet values for this hall. Filled from the server on init.")]
  [SerializeField] internal List<float> bets = new();
  [Tooltip("Old backend fish payout data. Paused.")]
  [SerializeField] internal List<InitFishGroup> initFishes;

  // Bet multipliers per gun (0: normal 1: torpedo 2: laser), from init's weapons.*.cost.
  // Defaults apply until init sends a cost for that weapon.
  private static readonly float[] DefaultGunCosts = { 1f, 4f, 1f };
  internal List<float> GunCosts { get; } = new(DefaultGunCosts);
  // Fish types the torpedo can't lock onto: init's gameData.weapons.torpedo.ineligibleFishes.
  // Defaults (Config.json) apply until init sends it.
  private static readonly string[] DefaultTorpedoIneligibleFishes =
  {
    "flying_fish", "clownfish", "angelfish", "blowfish", "pufferfish",
    "sea_turtle", "jellyfish", "hermit_crab", "octopus",
  };
  internal HashSet<string> TorpedoIneligibleFishes { get; private set; } = new(DefaultTorpedoIneligibleFishes);
  // gameData.capabilities.freeze.cost (config default 30 coins).
  private const float DefaultFreezeCost = 30f;
  internal float FreezeCost { get; private set; } = DefaultFreezeCost;
  // gameData.capabilities.freeze.durationMs: one click's freeze and personal cooldown length.
  private const double DefaultFreezeDurationMs = 10000;
  internal double FreezeDurationMs { get; private set; } = DefaultFreezeDurationMs;
  private bool freezePending;
  // Electric cannon (energy boost): our charge, from init and every FIRE/SHOOT/claim ack.
  internal MLFGEnergyState Energy { get; private set; }
  internal bool EnergyBoostEnabled { get; private set; }
  internal bool EnergyClaimPending { get; private set; }
  // Our own discharge plays once: from the ENERGY_BOOST ack or our energy_boost_triggered, whichever is first.
  private bool ownBoostPlayed = true;
  private int boostBetIndex; // the betIndex of our last ENERGY_BOOST
  // The bet index Energy belongs to; -1 unknown (then treated as the current bet).
  private int energyBetIndex = -1;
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

  protected string gameNamespace = "playground-multiplayer";
  private string myAuth = null;
  internal bool isLoaded = false;

  // Heartbeat: time_sync doubles as the ping; its ack (or a pong) is the pong.
  private bool hasEverConnected = false;
  private float pingInterval = 2f;
  private const int SyncBurstCount = 5;
  private const float SyncBurstInterval = 0.2f;
  private bool waitingForPong = false;
  private int missedPongs = 0;
  private const int MaxMissedPongs = 15;
  private Coroutine PingRoutine;

  // Background timeout (JS visibility bridge only)
  private bool hasFocus = true;
  private float focusLostTime = 0f;
  private Coroutine focusCheckRoutine;
  private float maxBackgroundTime = 60f;
  private bool isExiting = false;
  private bool isBeingDestroyed = false;

  // Session state from game:init / room:joined
  internal string UserId { get; private set; }
  internal string RoomId { get; private set; }
  internal int SeatIndex { get; private set; } = -1;
  internal string NormalWeaponId { get; private set; } = "normal";
  private int defaultMaxBounces = 3;
  private Dictionary<string, MLFGWeapon> weapons;
  internal bool IsInitialized { get; private set; }
  private List<MLFGVec3> seats;
  private Action<bool> pendingJoinLevel; // in-flight JOIN_LEVEL, settled by its ack

  // Fish events wait here (in order) until the clock is synced, so spawns and their
  // despawns/kills are never applied out of order or against an unsynced clock.
  private readonly Queue<Action> waitingForClock = new();
  private float connectedAt;
  private string inboundJson; // raw JSON of the event being handled, for logs

  // After the server's "Too many requests" error, every gun holds fire so the limit can reset.
  // The server keeps refusing for a while once tripped, so the pause doubles on each repeat
  // (1.5, 3, 6, 12 s) and resets once a request is answered again.
  private const float RequestLimitBackoff = 1.5f;
  private const float MaxRequestLimitBackoff = 12f;
  private int requestLimitStrikes;
  private float shotsPausedUntil;

  // Recent `request` emits, so the request-limit error can say what we actually sent.
  private const float RequestHistorySeconds = 5f;
  private readonly Queue<(float time, string type)> recentRequests = new();

  internal bool IsConnected => MainGameSocket != null && MainGameSocket.IsOpen;
  internal bool CanShoot =>
    IsConnected && IsInitialized && ServerClock.IsSynced && !string.IsNullOrEmpty(RoomId) &&
    Time.unscaledTime >= shotsPausedUntil &&
    !(JackpotWheelManager.Instance != null && JackpotWheelManager.Instance.BlocksShots) &&
    !(FishTideManager.Instance != null && FishTideManager.Instance.BlocksShots);

  internal Vector2 SeatOrigin =>
    seats != null && SeatIndex >= 0 && SeatIndex < seats.Count
      ? seats[SeatIndex].ToVector2()
      : new Vector2(Playfield.Width * 0.5f, Playfield.Height);

  internal bool IsOwnShot(string shooterId) =>
    string.IsNullOrEmpty(UserId) || shooterId == UserId;

  private void Awake()
  {
    Instance = this;
    Application.runInBackground = true;
    DOTween.Init();
    DOTween.defaultTimeScaleIndependent = true;
    blocker.SetActive(true);
    isLoaded = false;
  }

  private void Start()
  {
    OpenSocket();
  }

  private void Update()
  {
    ServerClock.Tick(Time.unscaledDeltaTime);

    if (waitingForClock.Count > 0 &&
        (ServerClock.IsSynced || Time.unscaledTime - connectedAt > clockSyncWait))
    {
      while (waitingForClock.Count > 0)
        waitingForClock.Dequeue()?.Invoke();
    }

    // game:room_unfrozen is the real signal; ending locally at endTime keeps a late packet from
    // holding fish past it. Same shift either way, and the later of the two is a no-op.
    if (RoomFreeze.IsFrozen && ServerClock.NowMs >= RoomFreeze.EndMs)
      if (FishManager.Instance != null)
        FishManager.Instance.EndRoomFreeze(ServerClock.NowMs, "local endTime");

    if (energyStateBetIndex >= 0 && Time.unscaledTime >= energyStateSendAt)
      SendGetEnergyState();
  }

  private void OnDestroy()
  {
    isBeingDestroyed = true;
  }

  void ReceiveAuthToken(string jsonData)
  {
    var data = JsonUtility.FromJson<AuthTokenData>(jsonData);
    GameLog.Info(LogCategory.Lifecycle, "Received auth data for " + data?.socketURL); // never log the token
    SocketURI = data.socketURL;
    myAuth = data.cookie;
  }

  // --------------------------------------------------------
  // CONNECTION
  // --------------------------------------------------------

  private void OpenSocket()
  {
    SocketOptions options = new SocketOptions();
    options.AutoConnect = false;
    options.Reconnection = false;
    options.Timeout = TimeSpan.FromSeconds(3);
    options.ConnectWith = Best.SocketIO.Transports.TransportTypes.WebSocket;

#if UNITY_WEBGL && !UNITY_EDITOR
    JSManager.SendCustomMessage("authToken");
    StartCoroutine(WaitForAuthToken(options));
#else
    options.Auth = (manager, socket) => new { token = testToken };
    SetupGameSocketManager(options);
#endif
  }

  private IEnumerator WaitForAuthToken(SocketOptions options)
  {
    while (myAuth == null || SocketURI == null)
      yield return null;

    options.Auth = (manager, socket) => new { token = myAuth };
    SetupGameSocketManager(options);
  }

  private void SetupGameSocketManager(SocketOptions options)
  {
#if UNITY_EDITOR
    Uri uri = new Uri(TestSocketURI);
#else
    Uri uri = new Uri(SocketURI);
#endif
    // JSON.NET parser so every handler can take a JToken: the server sends some payloads as
    // objects and some as JSON strings.
    MainSocketManager = new SocketManager(uri, new JsonDotNetParser(), options);
    MainGameSocket = string.IsNullOrWhiteSpace(gameNamespace)
      ? MainSocketManager.Socket
      : MainSocketManager.GetSocket("/" + gameNamespace);

    MainGameSocket.On<ConnectResponse>(SocketIOEventTypes.Connect, OnConnected);
    MainGameSocket.On(SocketIOEventTypes.Disconnect, OnDisconnected);
    MainGameSocket.On<Error>(SocketIOEventTypes.Error, OnError);

    Subscribe(MLFGEvents.TimeSyncAck, OnTimeSyncAck);
    Subscribe(MLFGEvents.Pong, _ => OnPongReceived());
    Subscribe(MLFGEvents.RoomJoined, OnRoomJoined);
    Subscribe(MLFGEvents.Init, OnInit);
    Subscribe(MLFGEvents.BalanceSync, OnBalanceSync);
    Subscribe(MLFGEvents.FishSpawned, p => RunWhenClockReady(() => OnFishSpawned(p)));
    Subscribe(MLFGEvents.FishDespawned, p => RunWhenClockReady(() => OnFishDespawned(p)));
    Subscribe(MLFGEvents.FishClear, p => RunWhenClockReady(() => OnFishClear(p)));
    Subscribe(MLFGEvents.ShotResult, p => RunWhenClockReady(() => OnShotResult(p)));
    Subscribe(MLFGEvents.BulletFired, OnBulletFired);
    // Queued like the spawns that follow it, so the formation phase starts before its first fish.
    Subscribe(MLFGEvents.FormationAlert, p => RunWhenClockReady(() => OnFormationAlert(p)));
    Subscribe(MLFGEvents.PlayerJoined, OnPlayerJoined);
    Subscribe(MLFGEvents.PlayerLeft, OnPlayerLeft);
    Subscribe(MLFGEvents.LaserStopped, OnLaserStopped);
    Subscribe(MLFGEvents.RoomFrozen, p => RunWhenClockReady(() => OnRoomFrozen(p)));
    Subscribe(MLFGEvents.RoomUnfrozen, p => RunWhenClockReady(() => OnRoomUnfrozen(p)));
    Subscribe(MLFGEvents.JoinLevelAck, OnJoinLevelAck);
    Subscribe(MLFGEvents.EnergyBoostTriggered, p => RunWhenClockReady(() => OnEnergyBoostTriggered(p)));
    Subscribe(MLFGEvents.JackpotPoolsUpdate, OnJackpotPoolsUpdate);
    Subscribe(MLFGEvents.JackpotWin, OnJackpotWin);
    Subscribe(MLFGEvents.JackpotWheelTriggered, OnJackpotWheelTriggered);
    Subscribe(MLFGEvents.JackpotWheelResult, OnJackpotWheelResult);

    MainSocketManager.Open();
  }

  private void Subscribe(string eventName, Action<JObject> handler)
  {
    MainGameSocket.On<JToken>(eventName, token =>
    {
      inboundJson = RawJson(token);

      JObject payload = ToPayload(token);
      if (payload == null)
      {
        GameLog.Warn(LogCategory.Socket, WithJson($"⬇ {eventName}: unreadable payload", inboundJson));
        return;
      }

      // Heartbeat acks are logged under Clock, not Payload, or they'd drown everything else.
      if (eventName != MLFGEvents.TimeSyncAck && eventName != MLFGEvents.Pong && GameLog.IsOn(LogCategory.Payload))
        GameLog.Info(LogCategory.Payload, WithJson($"⬇ {eventName}", inboundJson));

      try
      {
        handler(payload);
      }
      catch (Exception e)
      {
        GameLog.Error(LogCategory.Socket, WithJson($"⬇ {eventName} handler failed: {e}", inboundJson));
      }
      finally
      {
        inboundJson = null;
      }
    });
  }

  // The JSON exactly as the server sent it (string payloads unquoted).
  private static string RawJson(JToken token)
  {
    if (token == null)
      return "null";
    return token.Type == JTokenType.String ? (string)token : token.ToString(Formatting.None);
  }

  // Summary first, then the raw JSON on its own line (full text in the console's detail pane).
  private static string WithJson(string summary, string json) => summary + "\n" + json;

  // Accepts an object or a JSON string, and unwraps an optional { payload: {...} } envelope.
  private static JObject ToPayload(JToken token)
  {
    if (token == null)
      return null;

    if (token.Type == JTokenType.String)
    {
      try { token = JToken.Parse((string)token); }
      catch (JsonException) { return null; }
    }

    if (token is not JObject obj)
      return null;

    return obj["payload"] is JObject inner ? inner : obj;
  }

  private void RunWhenClockReady(Action action)
  {
    if (waitingForClock.Count == 0 && ServerClock.IsSynced)
    {
      action();
      return;
    }

    // Queued events still log the JSON they arrived with.
    string json = inboundJson;
    waitingForClock.Enqueue(() =>
    {
      inboundJson = json;
      try { action(); }
      finally { inboundJson = null; }
    });
  }

  // Appends the JSON of the socket event being handled, if any (logs from other managers).
  internal string WithInboundJson(string summary) =>
    string.IsNullOrEmpty(inboundJson) ? summary : WithJson(summary, inboundJson);

  void OnConnected(ConnectResponse resp)
  {
    GameLog.Info(LogCategory.Socket, "✅ Connected to /" + gameNamespace);

    if (hasEverConnected)
      UIManager.Instance.CloseConnectionPopups();

    hasEverConnected = true;
    connectedAt = Time.unscaledTime;
    waitingForPong = false;
    missedPongs = 0;
    ServerClock.Reset();
    SendPing();
  }

  private void OnDisconnected()
  {
    GameLog.Warn(LogCategory.Socket, "⚠️ Disconnected from server.");
    IsInitialized = false;
    UIManager.Instance.ShowDisconnectedPopup();
    ResetPingRoutine();
  }

  private void OnError(Error err)
  {
    bool requestLimit = !string.IsNullOrEmpty(err?.message) && err.message.Contains("Too many request");
    string summary = "Socket error: " + err + (requestLimit ? "\n" + RecentRequestSummary() : "");
    GameLog.Error(LogCategory.Socket, WithJson(summary, JsonConvert.SerializeObject(err)));
    if (requestLimit)
    {
      float pause = Mathf.Min(RequestLimitBackoff * Mathf.Pow(2f, requestLimitStrikes), MaxRequestLimitBackoff);
      requestLimitStrikes++;
      shotsPausedUntil = Time.unscaledTime + pause;
      GameLog.Warn(LogCategory.Socket, $"Request limit hit #{requestLimitStrikes}: guns paused for {pause:F1} s");
      return;
    }

    if (!string.IsNullOrEmpty(err?.message) && err.message.Contains("Session expired"))
    {
      GameLog.Warn(LogCategory.Socket, "Session expired detected");
      OnDisconnected();
#if UNITY_WEBGL && !UNITY_EDITOR
      JSManager.SendCustomMessage("session_expired");
#endif
    }
    else
    {
#if UNITY_WEBGL && !UNITY_EDITOR
      JSManager.SendCustomMessage("error");
#endif
    }
  }

  // --------------------------------------------------------
  // CLOCK SYNC + HEARTBEAT
  // --------------------------------------------------------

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
      MainGameSocket.Emit(MLFGEvents.TimeSync, (long)ServerClock.LocalNowMs);
  }

  private void SendPing()
  {
    ResetPingRoutine();
    PingRoutine = StartCoroutine(PingCheck());
  }

  void ResetPingRoutine()
  {
    if (PingRoutine != null)
      StopCoroutine(PingRoutine);
    PingRoutine = null;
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

  // --------------------------------------------------------
  // INBOUND GAME EVENTS
  // --------------------------------------------------------

  // Broadcast to the room on every join (ours and other players'). game:init also carries roomId.
  private void OnRoomJoined(JObject payload)
  {
    string roomId = payload.Value<string>("roomId");
    string userId = payload.Value<string>("userId");
    bool own = string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(UserId) || userId == UserId;
    if (own && !string.IsNullOrEmpty(roomId))
      RoomId = roomId;
  }

  private void OnInit(JObject payload)
  {
    var init = payload.ToObject<MLFGInitData>();
    if (init != null)
      ApplyInit(init, "Init", inboundJson);
  }

  // game:init, or a JOIN_LEVEL_ACK (which carries the same full snapshot of the new room).
  private void ApplyInit(MLFGInitData init, string source, string json)
  {
    if (!string.IsNullOrEmpty(init.roomId))
      RoomId = init.roomId;
    UserId = init.player?.userId;
    SeatIndex = init.seatIndex;
    seats = init.gameData?.seats;
    // Before the seats and fish are placed: they map through the playfield width.
    var mapBounds = init.gameData?.mapBounds;
    if (mapBounds != null && mapBounds.width > 0f)
    {
      OrientationChange.Instance?.SetPlayfieldWidth(mapBounds.width);
      if (mapBounds.height > 0f && !Mathf.Approximately(mapBounds.height, Playfield.Height))
        GameLog.Warn(LogCategory.Socket, $"mapBounds height {mapBounds.height} differs from the client's {Playfield.Height}; only the width is applied");
    }
    defaultMaxBounces = init.gameData?.maxBulletBounces ?? 3;
    ApplyWeapons(init.gameData);
    var torpedoIneligible = Weapon(MLFGWeaponIds.Torpedo)?.ineligibleFishes;
    TorpedoIneligibleFishes = torpedoIneligible != null
      ? new HashSet<string>(torpedoIneligible)
      : new HashSet<string>(DefaultTorpedoIneligibleFishes);
    float freezeCost = init.gameData?.capabilities?.freeze?.cost ?? 0f;
    FreezeCost = freezeCost > 0f ? freezeCost : DefaultFreezeCost;
    double freezeDuration = init.gameData?.capabilities?.freeze?.durationMs ?? 0;
    FreezeDurationMs = freezeDuration > 0 ? freezeDuration : DefaultFreezeDurationMs;
    var energyBoost = init.gameData?.capabilities?.energyBoost;
    EnergyBoostEnabled = energyBoost?.enabled ?? false;
    Energy = energyBoost;
    energyBetIndex = init.player?.betIndex ?? -1;
    energyStateBetIndex = -1;
    energyStateAwaitingSeq = 0;

    bets = init.gameData?.bets != null && init.gameData.bets.Count > 0
      ? init.gameData.bets
      : new List<float> { 1f };

    BetBalanceManager.Instance.ResetBalance(init.player?.balance ?? 0);
    BetBalanceManager.Instance.ResetBet(); // each hall has its own bet list
    FishTideManager.Instance.Hide(); // new room: drop a tide from the old one
    FishTideManager.Instance.ResetShotHold();
    FreezeManager.Instance.RefreshCost();
    PaytableManager.Instance.ApplyPaytable(init.gameData, init.halls);
    AutoFishManager.Instance?.ApplyFishPayouts(init.gameData?.fishes);
    EnergyBoostManager.Instance.OnEnergyChanged();
    var jackpotConfig = init.JackpotConfig;
    JackpotManager.Instance.ApplyInit(jackpotConfig, init.jackpotPools);
    // A wheel open in the old room is gone: the server would reject its spin.
    ResetJackpotWheel();
    GunManager.Instance?.SetupSeats(seats, SeatIndex, init.players, init.roomSeats, UserId, init.player?.username);

    // A re-init (reconnect) starts from the server's fish list, not ours.
    var activeFish = init.activeFish;
    var activeFreeze = init.activeFreeze;
    RunWhenClockReady(() =>
    {
      FishManager.Instance.ClearAllFish();
      // Before the fish spawn, so they come in frozen. During a freeze the server keeps init's
      // spawnTimes unshifted (anchored to startTime) and shifts them only on unfreeze, like ours.
      FishManager.Instance.ResetRoomFreeze();
      // Init has no userCooldownExpiresAt, and after an extension activatorUserId is the last
      // extender, so our cooldown in this room comes from what we remembered this session.
      // Without that (page reload): if we're the activator, it runs to endTime.
      double cooldown = FreezeManager.Instance.RememberedCooldown(RoomId);
      if (activeFreeze != null)
        FishManager.Instance.BeginRoomFreeze(activeFreeze, source, cooldown > 0 || IsOwnUser(activeFreeze.activatorUserId), cooldown);
      else if (cooldown > 0)
        FreezeManager.Instance.StartOwnCooldown(cooldown);
      if (activeFish != null)
      {
        foreach (var fish in activeFish)
          FishManager.Instance.SpawnFromServer(fish, false);
      }
    });

    GameLog.Info(LogCategory.Socket, WithJson(
      $"{source}: hall {init.currentHall}, room {RoomId}, seat {SeatIndex}, map {Playfield.Width}x{Playfield.Height}{(mapBounds != null ? "" : " (no mapBounds)")}, user {UserId}, players {init.players?.Count ?? 0}, weapon '{NormalWeaponId}', " +
      $"torpedo ineligible [{string.Join(", ", TorpedoIneligibleFishes)}], freeze cost {FreezeCost} active {(activeFreeze != null ? "yes" : "no")}, jackpot config {(jackpotConfig != null ? "yes" : "no")} pools {(init.jackpotPools != null ? "yes" : "no")}, maxBounces {BouncesFor(NormalWeaponId)}, bulletSpeed {BulletSpeedFor(NormalWeaponId)?.ToString() ?? "default"}, " +
      $"fire intervals (with margin) normal {FireIntervalFor(NormalWeaponId, 0f) * 1000f:F0} / torpedo {FireIntervalFor(MLFGWeaponIds.Torpedo, 0f) * 1000f:F0} / laser {FireIntervalFor(MLFGWeaponIds.Laser, 0f) * 1000f:F0} ms, balance {init.player?.balance}, activeFish {activeFish?.Count ?? 0}",
      json));

    IsInitialized = true;
    isLoaded = true;
    HallSwitcherManager.Instance?.OnInit(init.currentHall, init.halls, init.gameData?.levels);

    blocker.SetActive(false);
#if UNITY_WEBGL && !UNITY_EDITOR
    JSManager.SendCustomMessage("OnEnter");
#endif
  }

  private void ApplyWeapons(MLFGGameData gameData)
  {
    weapons = gameData?.weapons;
    if (weapons != null && weapons.Count > 0)
      NormalWeaponId = weapons.ContainsKey("normal") ? "normal" : FirstKey(weapons);

    ApplyGunCost(0, NormalWeaponId);
    ApplyGunCost(1, MLFGWeaponIds.Torpedo);
    ApplyGunCost(2, MLFGWeaponIds.Laser);
  }

  private void ApplyGunCost(int index, string weaponId)
  {
    MLFGWeapon weapon = Weapon(weaponId);
    GunCosts[index] = weapon != null && weapon.cost > 0f ? weapon.cost : DefaultGunCosts[index];
  }

  // How many bounces this client simulates for a weapon's bullet before it counts as a miss.
  internal int BouncesFor(string weaponId) =>
    Weapon(weaponId)?.maxBounces ?? defaultMaxBounces;

  // Null = BulletView's serialized default speed.
  internal float? BulletSpeedFor(string weaponId)
  {
    float? speed = Weapon(weaponId)?.bulletSpeed;
    return speed > 0f ? speed : null;
  }

  // Seconds between shots. The server rejects a FIRE that arrives sooner than fireIntervalMs after
  // the last one, and network jitter can bunch FIREs sent exactly that far apart, so add a margin.
  private const float FireIntervalMargin = 1.1f;

  internal float FireIntervalFor(string weaponId, float fallback)
  {
    float? ms = Weapon(weaponId)?.fireIntervalMs;
    return (ms > 0f ? ms.Value / 1000f : fallback) * FireIntervalMargin;
  }

  private MLFGWeapon Weapon(string weaponId) =>
    weapons != null && !string.IsNullOrEmpty(weaponId) && weapons.TryGetValue(weaponId, out var w) ? w : null;

  private static string FirstKey(Dictionary<string, MLFGWeapon> map)
  {
    foreach (var key in map.Keys)
      return key;
    return "normal";
  }

  private void OnBalanceSync(JObject payload)
  {
    var sync = payload.ToObject<BalanceSyncPayload>();
    if (sync != null)
      BetBalanceManager.Instance.SyncBalance(sync.balance);
  }

  private void OnFishSpawned(JObject payload)
  {
    JToken fish = payload["fish"];
    if (fish is JArray list)
    {
      foreach (var entry in list)
        FishManager.Instance.SpawnFromServer(entry.ToObject<SpawnedFish>(), true);
    }
    else if (fish is JObject single)
    {
      FishManager.Instance.SpawnFromServer(single.ToObject<SpawnedFish>(), true);
    }
  }

  private void OnFishDespawned(JObject payload)
  {
    var despawn = payload.ToObject<FishDespawnedPayload>();
    if (despawn?.fishIds == null)
      return;

    foreach (var id in despawn.fishIds)
      FishManager.Instance.RemoveFish(id, despawn.reason);
  }

  // Fish tide incoming: the listed fish are already removed server-side and rush off their paths.
  private void OnFishClear(JObject payload)
  {
    var clear = payload.ToObject<FishClearPayload>();
    if (clear == null)
      return;

    FishManager.Instance.ClearFish(clear.fishIds, clear.exitMs ?? 0, clear.reason);
  }

  // A shot's result can arrive twice (SHOOT ack and shot_result); only the first is played.
  private const int HandledShotMemory = 128;
  private readonly HashSet<string> handledShots = new HashSet<string>();
  private readonly Queue<string> handledShotOrder = new Queue<string>();

  private bool MarkShotHandled(string shotId)
  {
    if (string.IsNullOrEmpty(shotId))
      return true;
    if (!handledShots.Add(shotId))
      return false;
    handledShotOrder.Enqueue(shotId);
    if (handledShotOrder.Count > HandledShotMemory)
      handledShots.Remove(handledShotOrder.Dequeue());
    return true;
  }

  private void OnShotResult(JObject payload)
  {
    var result = payload.ToObject<ShotResultPayload>();
    if (result == null || !MarkShotHandled(result.shotId ?? result.bulletId))
      return;

    bool ownShot = IsOwnShot(result.shooterId);

    // The opponent's bullet ends where the server resolved it (own bullets end when they send SHOOT).
    if (!ownShot && !string.IsNullOrEmpty(result.bulletId))
    {
      bool hit = result.outcome == MLFGShotOutcome.Kill || result.outcome == MLFGShotOutcome.Reward;
      BulletView.ResolveRemote(result.bulletId, result.aimTarget?.ToVector2(), hit);
    }

    float payout = (float)(result.payout ?? 0);

    // Effect fish: one routine plays the kill and every splash hit. payout already includes the
    // splash payouts. Falls through to the plain path when the fish isn't on screen.
    bool playedEffect = false;
    if (result.outcome == MLFGShotOutcome.Kill && result.isDespawned != false &&
        FishManager.Instance.TryGetFish(result.fishId, out var killedFish) &&
        killedFish is EffectFish effectFish && killedFish.State == FishState.Alive && !killedFish.PendingVisualDeath &&
        EffectFish.IsEffectVariant(killedFish.data?.variant))
    {
      FishManager.Instance.PlayEffectKill(effectFish, result, ownShot, payout);
      playedEffect = true;
    }

    // Diagnostic: an effect kill that falls back to the plain fade. Warn, so it shows with Fish logs off.
    if (!playedEffect && result.outcome == MLFGShotOutcome.Kill && result.category == "effects")
    {
      bool found = FishManager.Instance.TryGetFish(result.fishId, out var f);
      GameLog.Warn(LogCategory.Fish, WithJson(
        $"Effect kill {result.fishId} ({result.type}) skipped the effect: found={found} class={(found ? f.GetType().Name : "-")} " +
        $"state={(found ? f.State.ToString() : "-")} pending={found && f.PendingVisualDeath} variant={(found ? f.data?.variant : "-")} isDespawned={result.isDespawned}",
        inboundJson));
    }

    bool refund = result.outcome == MLFGShotOutcome.Refund;

    if (playedEffect)
    {
      // Kill, splash hits and payout are all played by the effect.
    }
    // Locked target was gone when the shot arrived: the cost comes back (balance is applied below).
    else if (refund)
    {
      if (ownShot)
      {
        RewardEffectsManager.Instance.PlayRefundText((float)(result.payout ?? result.amount ?? 0));
        GunManager.Instance?.OnTargetLost(result.targetFishId ?? result.fishId);
      }
      GameLog.Info(LogCategory.Balance, WithJson(
        $"REFUND {result.weaponType} {result.bulletId} -> {result.targetFishId ?? result.fishId} payout {result.payout ?? 0:N2} (own={ownShot})", inboundJson));
    }
    // Immortal and special fish are paid but keep swimming.
    else if (result.outcome == MLFGShotOutcome.Reward || (result.outcome == MLFGShotOutcome.Kill && result.isDespawned == false))
    {
      if (ownShot)
        FishManager.Instance.PlayRewardPayout(result.fishId, payout);
      // TODO: show result.rewardLabel in a win banner (UI pending).
    }
    else if (result.outcome == MLFGShotOutcome.Kill)
    {
      if (ownShot)
        PlayOwnKillPayout(payload, result, payout);
      FishManager.Instance.KillFish(result.fishId);
    }

    // Splash hits when no effect played them (the effect fish was already gone).
    if (!playedEffect && result.splashHits != null)
    {
      foreach (var hit in result.splashHits)
      {
        if (hit == null)
          continue;
        if (hit.outcome == MLFGShotOutcome.Reward || (hit.outcome == MLFGShotOutcome.Kill && hit.isDespawned == false))
        {
          // Immortal fish caught in an effect: paid, never removed.
          if (ownShot)
            FishManager.Instance.PlayRewardPayout(hit.fishId, (float)(hit.payout ?? 0));
        }
        else if (hit.outcome == MLFGShotOutcome.Kill)
        {
          FishManager.Instance.KillFish(hit.fishId);
        }
      }
    }

    if (!ownShot && !refund) // no beam tick on a fish that is already gone
      GunManager.Instance?.HandleRemoteShot(result);
    else if (result.energy != null)
      ApplyEnergy(result.energy, "shot_result", result.betIndex);

    double? shooterBalance = result.ShooterBalance;
    if (ownShot && shooterBalance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(shooterBalance.Value);
    else if (shooterBalance.HasValue)
      GameLog.Info(LogCategory.Balance, WithJson($"Ignored balance {shooterBalance.Value:N2} from shooter {result.shooterId} (we are {UserId})", inboundJson));
  }

  // Opponent bullets are visual only and never send SHOOT.
  private void OnBulletFired(JObject payload)
  {
    var fired = payload.ToObject<BulletFiredPayload>();
    if (fired == null || IsOwnShot(fired.shooterId))
      return;
    GunManager.Instance?.HandleRemoteFire(fired);
  }

  private void OnLaserStopped(JObject payload)
  {
    var stopped = payload.ToObject<LaserStoppedPayload>();
    if (stopped == null)
      return;
    // Ours: the server stopped our beam (target gone). Drop the lock on that fish.
    if (IsOwnShot(stopped.shooterId))
    {
      GunManager.Instance?.OnTargetLost(stopped.targetFishId, serverStoppedLaser: true);
      return;
    }
    GunManager.Instance?.StopRemoteLaser(stopped.shooterId);
  }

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

  // --------------------------------------------------------
  // ELECTRIC CANNON (ENERGY BOOST)
  // --------------------------------------------------------

  // FIRE/SHOOT acks carry payload.energy (live-confirmed on SHOOT). betIndex is the one we sent.
  private void ApplyAckEnergy(JObject ack, int betIndex)
  {
    var energy = (ack.SelectToken("payload.energy") ?? ack["energy"]) as JObject;
    if (energy != null)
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
        string message = (string)(ack.SelectToken("payload.message") ?? ack["message"]);
        GameLog.Warn(LogCategory.Socket, WithJson($"GET_ENERGY_STATE at bet {betIndex} rejected: {message}", json));
        EnergyBoostManager.Instance?.OnEnergyChanged();
        return;
      }
      // The ack is the only source (game:energy_state_update from changes.md isn't sent).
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
        string message = (string)(ack.SelectToken("payload.message") ?? ack["message"]);
        GameLog.Warn(LogCategory.Socket, WithJson($"ENERGY_BOOST {requestId} at bet {betIndex} rejected: {message}", json));
        onSettled?.Invoke(false);
        return;
      }

      // Live ack (2026-12-07): payload has kills, totalWinAmount, balance (= activatorBalance) and energy.
      GameLog.Info(LogCategory.Socket, WithJson($"ENERGY_BOOST {requestId} accepted", json));
      var result = (ack["payload"] as JObject ?? ack).ToObject<EnergyBoostResult>();
      if (result?.kills != null)
        PlayOwnEnergyBoost(result, "ack");
      else if (result?.energy != null)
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

  // First of the ack / our broadcast: balance, energy and the discharge. The second only applies energy.
  private void PlayOwnEnergyBoost(EnergyBoostResult result, string source)
  {
    if (result.energy != null)
      ApplyEnergy(result.energy, $"ENERGY_BOOST {source}", boostBetIndex);
    if (ownBoostPlayed)
      return;
    ownBoostPlayed = true;

    if (result.balance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(result.balance.Value);
    else
      GameLog.Warn(LogCategory.Balance, $"ENERGY_BOOST {source} has no balance (totalWinAmount {result.totalWinAmount ?? 0:N2}); keeping the last server balance until the next one arrives");
    RunWhenClockReady(() => EnergyBoostManager.Instance.PlayDischarge(result.kills, true));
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
    EnergyBoostManager.Instance.PlayDischarge(result.kills, false);
  }

  #region Jackpot
  // Our kill: with a jackpot wheel (killEffect.jackpotWheel.segments) the kill pays nothing and
  // the wheel shows the win at its end; a jackpot fish paid directly (no wheel) shows the rainbow
  // popup and the win text at once. Every other fish: the usual payout.
  private void PlayOwnKillPayout(JObject payload, ShotResultPayload result, float payout)
  {
    if (TryReadWheelTrigger(payload, result.fishId, result.type))
    {
      if (payout > 0f)
        GameLog.Warn(LogCategory.Balance, WithJson($"Kill {result.fishId} ({result.type}) has a jackpot wheel and a payout {payout:N2}; the wheel shows only its own win", inboundJson));
      FishManager.Instance.PlayKillPayout(result.fishId, payout, skipRainbow: true);
      return;
    }

    if (payout > 0f && FishManager.Instance.TryGetFish(result.fishId, out var fish) && fish.data != null && (fish.data.fishType == FishType.Jackpot_Fish || fish.data.fishType == FishType.Jackpot_Dragon))
      GameLog.Info(LogCategory.Socket, WithJson($"Jackpot fish {result.fishId} ({result.type}) paid {payout:N2} directly (no wheel)", inboundJson));
    FishManager.Instance.PlayKillPayout(result.fishId, payout); // rainbow popup and both win texts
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

  // Payload shapes are unconfirmed (Bchanges.md / NewNewNewJFMD.md examples aren't exact), so every
  // jackpot event logs its raw JSON at Info for capture.

  private void OnJackpotPoolsUpdate(JObject payload)
  {
    GameLog.Info(LogCategory.Socket, WithJson("game:jackpot_pools_update", inboundJson));
    // May arrive flat ({ speed, lucky, jili }) or wrapped in { jackpotPools: {...} }.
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

    // Sent only to the winner (backend, 2026-11-27). TODO(art): win celebration modal.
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
        string message = (string)(ack.SelectToken("payload.message") ?? ack["message"]);
        GameLog.Warn(LogCategory.Socket, WithJson($"JACKPOT_WHEEL_SPIN {wheelSpinId} rejected: {message}", json));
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
  #endregion

  private void OnFormationAlert(JObject payload)
  {
    var alert = payload.ToObject<FormationAlertPayload>();
    double ms = alert?.startInMs ?? 0;
    GameLog.Info(LogCategory.Fish, WithJson(
      $"Formation alert: {alert?.message} (overlay {(ms > 0 ? "startInMs " + ms.ToString("0") : "Inspector duration")})", inboundJson));
    FishManager.Instance?.OnFormationAlert(alert?.message, (float)(ms / 1000.0));
    FishTideManager.Instance?.OnFormationAlert(); // holds shots if the keyframes didn't already
  }

  // Our own join is also broadcast; game:init already set up our seat, so skip it.
  private void OnPlayerJoined(JObject payload)
  {
    var joined = payload.ToObject<PlayerSeatPayload>();
    if (joined == null || string.IsNullOrEmpty(joined.userId) || joined.userId == UserId)
      return;

    GameLog.Info(LogCategory.Socket, WithJson($"Player joined: {joined.username} ({joined.userId}) seat {joined.seatIndex}", inboundJson));
    GunManager.Instance?.OccupySeat(joined.userId, joined.username, joined.seatIndex, joined.balance, joined.betIndex);
  }

  private void OnPlayerLeft(JObject payload)
  {
    var left = payload.ToObject<PlayerSeatPayload>();
    if (left == null || string.IsNullOrEmpty(left.userId) || left.userId == UserId)
      return;

    GameLog.Info(LogCategory.Socket, WithJson($"Player left: {left.username} ({left.userId}) seat {left.seatIndex}", inboundJson));
    GunManager.Instance?.VacateSeat(left.userId);
  }

  // --------------------------------------------------------
  // OUTBOUND REQUESTS
  // --------------------------------------------------------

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

    bool sent = SendRequest(MLFGRequestTypes.Fire, payload, ack =>
    {
      if (ack == null)
      {
        onRejected?.Invoke();
        return;
      }

      if (IsRejected(ack))
      {
        string message = (string)(ack.SelectToken("payload.message") ?? ack["message"]);
        GameLog.Warn(LogCategory.Balance, WithJson($"FIRE {weaponType} {bulletId} rejected by server: {message}", ack.ToString(Formatting.None)));
        onRejected?.Invoke();
        if (!HandleTargetNotFound(ack, targetFishId))
          BetBalanceManager.Instance.OnFireRejected(message);
        return;
      }

      ApplyAckBalance(MLFGRequestTypes.Fire, bulletId, ack);
      ApplyAckEnergy(ack, betIndex);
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

    bool sent = SendRequest(MLFGRequestTypes.Shoot, payload, ack =>
    {
      if (ack == null)
      {
        onSettled?.Invoke(false);
        return;
      }

      if (IsRejected(ack))
      {
        string message = (string)(ack.SelectToken("payload.message") ?? ack["message"]);
        GameLog.Warn(LogCategory.Balance, WithJson($"SHOOT {weaponType} {bulletId} rejected by server: {message}", ack.ToString(Formatting.None)));
        if (!HandleTargetNotFound(ack, targetFishId) && weaponType == MLFGWeaponIds.Laser)
          BetBalanceManager.Instance.OnFireRejected(message); // the laser's SHOOT is the charge
        onSettled?.Invoke(false);
        return;
      }

      ApplyAckBalance(MLFGRequestTypes.Shoot, bulletId, ack);
      ApplyAckEnergy(ack, betIndex);

      // The shooter gets the full result here (the shot_result broadcast skips the sender), so
      // play kills, rewards and effects from the ack. OnShotResult drops a repeat by shotId.
      if (ack["payload"] is JObject result && result["outcome"] != null)
      {
        string json = result.ToString(Formatting.None);
        RunWhenClockReady(() =>
        {
          string previous = inboundJson;
          inboundJson = json;
          try { OnShotResult(result); }
          finally { inboundJson = previous; }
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

  // Hall switch. The server answers with the ack callback (live; a JOIN_LEVEL_ACK event is also
  // handled) and then pushes a fresh game:init with the new room's snapshot. onSettled runs once:
  // true on a successful ack, false if it can't be sent, times out or is refused.
  internal void SendJoinLevel(string level, Action<bool> onSettled)
  {
    pendingJoinLevel = onSettled;
    bool sent = SendRequest(MLFGRequestTypes.JoinLevel, new JoinLevelPayload { level = level }, ack =>
    {
      if (ack == null)
      {
        GameLog.Error(LogCategory.Socket, $"JOIN_LEVEL '{level}' ack timed out");
        SettleJoinLevel(false);
        return;
      }

      string json = ack.ToString(Formatting.None);
      if (IsRejected(ack))
      {
        GameLog.Warn(LogCategory.Socket, WithJson($"JOIN_LEVEL '{level}' rejected", json));
        SettleJoinLevel(false);
        return;
      }

      HandleJoinLevelAck(ack["payload"] as JObject ?? ack, json, "callback");
    });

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
  // snapshot comes in the game:init that follows. Older servers put the full snapshot in the ack;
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
      GameLog.Info(LogCategory.Balance, WithJson($"SHOOT {bulletId} ack has no balance (nothing paid)", ack.ToString(Formatting.None))); // normal on a miss
    else
      GameLog.Warn(LogCategory.Balance, WithJson($"{type} {bulletId} ack has no balance", ack.ToString(Formatting.None)));
  }

  // Every request carries an ack callback: the server always calls it.
  private bool SendRequest<T>(string type, T payload, Action<JObject> onAck)
  {
    string json = JsonConvert.SerializeObject(new MLFGRequest<T> { type = type, payload = payload });
    if (!IsConnected)
    {
      GameLog.Warn(LogCategory.Socket, WithJson($"Not connected, dropping {type}", json));
      return false;
    }

    if (GameLog.IsOn(LogCategory.Payload))
      GameLog.Info(LogCategory.Payload, WithJson($"⬆ {type}", json));

    TrackRequest(type);
    bool acked = false;
    MainGameSocket
      .ExpectAcknowledgement<JToken>(token =>
      {
        acked = true;
        requestLimitStrikes = 0; // the server is answering again
        if (GameLog.IsOn(LogCategory.Payload))
          GameLog.Info(LogCategory.Payload, WithJson($"⬇ ack {type}", RawJson(token)));
        onAck(ToAck(token));
      })
      .Timeout(TimeSpan.FromSeconds(requestAckTimeout), _ =>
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

  // Old-backend HIT request, still called by legacy fish code. Not supported by ML-FG.
  internal void SendHitEvent(string FishId, string WeaponType, string variant = "")
  {
    GameLog.Warn(LogCategory.Legacy, $"SendHitEvent ignored: '{WeaponType}' is not supported by the ML-FG backend yet");
  }

  // --------------------------------------------------------
  // FOCUS TIMEOUT
  // --------------------------------------------------------

  // Driven only by the JS visibility bridge (UIManager.OnFocusChanged), never OnApplicationFocus.
  // Does nothing while focusTimeoutEnabled is off (dev builds); prod builds must have it on.
  internal void HandleFocusChange(bool focus)
  {
    hasFocus = focus;

    if (!focus)
    {
      focusLostTime = Time.time;
      if (focusTimeoutEnabled && focusCheckRoutine == null && !isExiting && !isBeingDestroyed)
        focusCheckRoutine = StartCoroutine(FocusTimeoutCheck());
    }
    else
    {
      if (focusCheckRoutine != null)
      {
        StopCoroutine(focusCheckRoutine);
        focusCheckRoutine = null;
      }
    }
  }

  private IEnumerator FocusTimeoutCheck()
  {
    while (focusTimeoutEnabled && !hasFocus && !isExiting && !isBeingDestroyed)
    {
      if (Time.time - focusLostTime >= maxBackgroundTime)
      {
        GameLog.Warn(LogCategory.Lifecycle, "Background timeout — closing connection");
        IsInitialized = false;
        ResetPingRoutine();

        if (MainSocketManager != null)
        {
          try { MainSocketManager.Close(); }
          catch (Exception e) { GameLog.Warn(LogCategory.Lifecycle, $"Focus close error: {e.Message}"); }
        }

        UIManager.Instance?.ShowDisconnectedPopup();
        focusCheckRoutine = null;
        yield break;
      }

      yield return new WaitForSecondsRealtime(1f);
    }

    focusCheckRoutine = null;
  }

  // --------------------------------------------------------
  // EXIT
  // --------------------------------------------------------

  internal void CloseGame()
  {
    GameLog.Info(LogCategory.Lifecycle, "Closing game");
    StartCoroutine(CloseSocket());
  }

  internal IEnumerator CloseSocket()
  {
    isExiting = true;
    blocker.SetActive(true);
    ResetPingRoutine();

    if (IsConnected && !string.IsNullOrEmpty(RoomId))
      SendRequest(MLFGRequestTypes.Home, new HomePayload { roomId = RoomId }, _ => { });

    yield return new WaitForSecondsRealtime(0.2f);

    MainSocketManager?.Close();
    MainSocketManager = null;

    yield return new WaitForSecondsRealtime(0.5f);

    GameLog.Info(LogCategory.Lifecycle, "Socket closed");

#if UNITY_WEBGL && !UNITY_EDITOR
    JSManager.SendCustomMessage("OnExit");
#endif
    Application.Quit();
  }
}

[Serializable]
public class AuthTokenData
{
  public string socketURL;
  public string cookie;
  public string nameSpace;
}
