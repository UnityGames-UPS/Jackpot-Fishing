using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using System;
using Best.SocketIO;
using Best.SocketIO.Events;
using Best.SocketIO.Parsers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DG.Tweening;

// Connection to the ML-JF fish backend: socket setup, Subscribe, session state and exit.
// The feature handlers live in the SocketIOManager.*.cs partials next to this file; DTOs and
// event names are in Network/MLFGDtos.cs. The GameObject must stay named "SocketManager"
// (the JS bridge calls ReceiveAuthToken on it).
internal partial class SocketIOManager : MonoBehaviour
{
  private const float AuthTokenTimeout = 15f; // seconds to wait for the host's token (WebGL)
  private const float InitTimeout = 15f; // seconds from connecting to the first game:init

  internal static SocketIOManager Instance;
  [Tooltip("Full-screen cover that blocks taps while connecting.")]
  [SerializeField] private GameObject blocker;
  [Tooltip("Talks to the web page / app that hosts the game.")]
  [FormerlySerializedAs("JSManager")]
  [SerializeField] internal JSFunctCalls jsManager;
  [Tooltip("Editor only: server address to connect to.")]
  [FormerlySerializedAs("TestSocketURI")]
  [SerializeField] private string testSocketURI = "https://devrealtime.dingdinghouse.com/";
  [Tooltip("Editor only: login token for the test server.")]
  [SerializeField] private string testToken;

  [Header("Focus timeout")]
  [Tooltip("Closes the connection after 60 s in the background. PROD builds: ON. Dev builds: OFF.")]
  [SerializeField] private bool focusTimeoutEnabled = true;

  [Header("Network")]
  [Tooltip("Seconds to wait for the server to answer a request.")]
  [SerializeField] private float requestAckTimeout = 5f;
  [Tooltip("Max seconds to wait for the first clock sync before showing fish.")]
  [SerializeField] private float clockSyncWait = 2f; // max wait for the first clock sync before processing fish events

  [Header("Session")]
  [Tooltip("Bet values for this hall. Filled from the server on init.")]
  [SerializeField] internal List<float> bets = new();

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

  private SocketManager mainSocketManager;
  private Socket gameSocket;
  private string socketURI;
  private string gameNamespace = "playground-multiplayer";
  private string myAuth = null;
  internal bool isLoaded = false;
  private bool enterSent; // OnEnter goes to the host once, to drop its loader
  private bool sessionEnded; // EndSession ran: the socket is closed for good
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
  // Bumped when a hall switch starts: a shot stamped with an older epoch belongs to the room we
  // left, so it never settles (its bulletId and fish mean nothing to the new room).
  internal int RoomEpoch { get; private set; }

  // Fish events wait here (in order) until the clock is synced, so spawns and their
  // despawns/kills are never applied out of order or against an unsynced clock.
  private readonly Queue<Action> waitingForClock = new();
  private float connectedAt;
  // The event being handled, for logs. Kept as a token: it's only turned into text when a log prints.
  private JToken inboundToken;
  private string inboundJson => inboundToken != null ? RawJson(inboundToken) : null;

  internal bool IsConnected => gameSocket != null && gameSocket.IsOpen;
  internal bool CanShoot =>
    IsConnected && IsInitialized && ServerClock.IsSynced && !string.IsNullOrEmpty(RoomId) &&
    Time.unscaledTime >= shotsPausedUntil && !IsSwitchingRoom &&
    !(JackpotWheelManager.Instance != null && JackpotWheelManager.Instance.BlocksShots);

  internal bool IsSwitchingRoom => pendingJoinLevel != null;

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

    // Held during a hall switch: RoomId is the old room until the JOIN_LEVEL ack.
    if (energyStateBetIndex >= 0 && Time.unscaledTime >= energyStateSendAt && pendingJoinLevel == null)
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
    socketURI = data.socketURL;
    myAuth = data.cookie;
  }

  #region Connection

  private void OpenSocket()
  {
    SocketOptions options = new SocketOptions();
    options.AutoConnect = false;
    options.Reconnection = false;
    options.Timeout = TimeSpan.FromSeconds(3);
    options.ConnectWith = Best.SocketIO.Transports.TransportTypes.WebSocket;

#if UNITY_WEBGL && !UNITY_EDITOR
    jsManager.SendCustomMessage("authToken");
    StartCoroutine(WaitForAuthToken(options));
#else
    options.Auth = (manager, socket) => new { token = testToken };
    SetupGameSocketManager(options);
#endif
  }

  private IEnumerator WaitForAuthToken(SocketOptions options)
  {
    float deadline = Time.realtimeSinceStartup + AuthTokenTimeout;
    while (myAuth == null || socketURI == null)
    {
      if (Time.realtimeSinceStartup >= deadline)
      {
        EndSession($"No auth token from the host in {AuthTokenTimeout:F0} s");
        yield break;
      }
      yield return null;
    }

    options.Auth = (manager, socket) => new { token = myAuth };
    SetupGameSocketManager(options);
  }

  private void SetupGameSocketManager(SocketOptions options)
  {
#if UNITY_EDITOR
    Uri uri = new Uri(testSocketURI);
#else
    Uri uri = new Uri(socketURI);
#endif
    // JSON.NET parser so every handler can take a JToken: the server sends some payloads as
    // objects and some as JSON strings.
    mainSocketManager = new SocketManager(uri, new JsonDotNetParser(), options);
    gameSocket = string.IsNullOrWhiteSpace(gameNamespace)
      ? mainSocketManager.Socket
      : mainSocketManager.GetSocket("/" + gameNamespace);

    gameSocket.On<ConnectResponse>(SocketIOEventTypes.Connect, OnConnected);
    gameSocket.On(SocketIOEventTypes.Disconnect, OnDisconnected);
    gameSocket.On<Error>(SocketIOEventTypes.Error, OnError);

    Subscribe(MLFGEvents.TimeSyncAck, OnTimeSyncAck);
    Subscribe(MLFGEvents.Pong, _ => OnPongReceived());
    Subscribe(MLFGEvents.RoomJoined, OnRoomJoined);
    Subscribe(MLFGEvents.Init, OnInit);
    Subscribe(MLFGEvents.BalanceSync, OnBalanceSync);
    Subscribe(MLFGEvents.FishSpawned, p => RunWhenClockReady(() => OnFishSpawned(p)));
    Subscribe(MLFGEvents.FishDespawned, p => RunWhenClockReady(() => OnFishDespawned(p)));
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
    Subscribe(MLFGEvents.BigWinNotification, OnBigWinNotification);

    mainSocketManager.Open();
  }

  private void Subscribe(string eventName, Action<JObject> handler)
  {
    gameSocket.On<JToken>(eventName, token =>
    {
      inboundToken = token;

      JObject payload = ToPayload(token);
      if (payload == null)
      {
        GameLog.Warn(LogCategory.Socket, WithJson($"⬇ {eventName}: unreadable payload", inboundJson));
        inboundToken = null;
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
        inboundToken = null;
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
    JToken json = inboundToken;
    waitingForClock.Enqueue(() =>
    {
      inboundToken = json;
      try { action(); }
      finally { inboundToken = null; }
    });
  }

  // Appends the JSON of the socket event being handled, if any (logs from other managers).
  internal string WithInboundJson(string summary) =>
    inboundToken == null ? summary : WithJson(summary, inboundJson);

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
    if (!isLoaded)
      StartCoroutine(WaitForInit());
  }

  private IEnumerator WaitForInit()
  {
    yield return new WaitForSecondsRealtime(InitTimeout);
    if (!isLoaded)
      EndSession($"No game:init in {InitTimeout:F0} s after connecting");
  }

  // Ends the session for good (no auto-reconnect): socket closed, heartbeat stopped, guns held
  // (CanShoot needs the socket), and the disconnected popup up; its button leaves the game.
  // Fish already on screen swim out on their paths.
  internal void EndSession(string reason)
  {
    if (sessionEnded || isExiting || isBeingDestroyed)
      return;
    sessionEnded = true;

    GameLog.Error(LogCategory.Socket, "Session ended: " + reason);
    IsInitialized = false;
    ResetPingRoutine();
    blocker.SetActive(false); // the popup's leave button must take taps
    SendEnter(); // before init, the host's loader would cover the popup

    // Cleared first: closing raises our own Disconnect handler, which lands back here.
    SocketManager manager = mainSocketManager;
    mainSocketManager = null;
    if (manager != null)
    {
      try { manager.Close(); }
      catch (Exception e) { GameLog.Warn(LogCategory.Socket, $"Close error: {e.Message}"); }
    }

    UIManager.Instance?.ShowDisconnectedPopup();
  }

  private void SendEnter()
  {
    if (enterSent)
      return;
    enterSent = true;
#if UNITY_WEBGL && !UNITY_EDITOR
    jsManager.SendCustomMessage("OnEnter");
#endif
  }

  private void OnDisconnected()
  {
    EndSession("⚠️ Disconnected from server");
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
      jsManager.SendCustomMessage("session_expired");
#endif
    }
    else
    {
#if UNITY_WEBGL && !UNITY_EDITOR
      jsManager.SendCustomMessage("error");
#endif
    }
  }
  #endregion

  #region Exit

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

    mainSocketManager?.Close();
    mainSocketManager = null;

    yield return new WaitForSecondsRealtime(0.5f);

    GameLog.Info(LogCategory.Lifecycle, "Socket closed");

    // WebGL never quits itself: the host unloads the game after OnExit, and tearing down the player
    // while the host navigates away leaves a black screen or crashes the tab.
#if UNITY_WEBGL && !UNITY_EDITOR
    jsManager.SendCustomMessage("OnExit");
#else
    Application.Quit();
#endif
  }
  #endregion
}
