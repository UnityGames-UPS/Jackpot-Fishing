using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

// Wire contract for the ML-JF (server-authoritative fish game) backend. Live payloads win over any
// doc: Scripts/JSONS holds the live config, a live game:init and a few captured samples.
// All coordinates are server pixels: Playfield.Width (mapBounds, 1920) x 1080, origin top-left, y pointing down.

internal static class MLFGEvents
{
  // Client -> server
  internal const string Request = "request";
  internal const string TimeSync = "time_sync";

  // Server -> client
  internal const string RoomJoined = "room:joined";
  internal const string Init = "game:init";
  internal const string BalanceSync = "balance:sync";
  internal const string FishSpawned = "game:fish_spawned";
  internal const string FishDespawned = "game:fish_despawned";
  internal const string ShotResult = "game:shot_result";
  internal const string BulletFired = "game:bullet_fired";
  internal const string FormationAlert = "game:formation_alert";
  internal const string PlayerJoined = "game:player_joined";
  internal const string PlayerLeft = "game:player_left";
  internal const string LaserStopped = "game:laser_stopped";
  internal const string RoomFrozen = "game:room_frozen";
  internal const string RoomUnfrozen = "game:room_unfrozen";
  // Electric cannon: any player's discharge (room broadcast). The charge comes in the GET_ENERGY_STATE
  // ack (there is no energy_state_update event).
  internal const string EnergyBoostTriggered = "game:energy_boost_triggered";
  // Jackpot. Handlers log the raw JSON of each.
  internal const string JackpotPoolsUpdate = "game:jackpot_pools_update";
  internal const string JackpotWin = "game:jackpot_win";
  internal const string JackpotWheelTriggered = "game:jackpot_wheel_triggered";
  internal const string JackpotWheelResult = "game:jackpot_wheel_result";
  // Any player's big win (critical hit or multiplier over the threshold), broadcast to every room of this game.
  internal const string BigWinNotification = "game:big_win_notification";
  // May arrive as its own event or only as the JOIN_LEVEL ack callback (unconfirmed); both are handled.
  internal const string JoinLevelAck = "JOIN_LEVEL_ACK";
  // The server's "error" event is delivered by Best.SocketIO as SocketIOEventTypes.Error.
  internal const string TimeSyncAck = "time_sync_ack";
  internal const string Pong = "pong";
}

internal static class MLFGRequestTypes
{
  internal const string Fire = "FIRE";
  internal const string Shoot = "SHOOT";
  internal const string Home = "HOME";
  internal const string LaserStop = "LASER_STOP";
  internal const string JoinLevel = "JOIN_LEVEL";
  internal const string Freeze = "FREEZE";
  internal const string EnergyBoost = "ENERGY_BOOST";
  internal const string GetEnergyState = "GET_ENERGY_STATE";
  internal const string JackpotWheelSpin = "JACKPOT_WHEEL_SPIN";
}

// Hall ids (keys of init's `halls`), sent as JOIN_LEVEL's level.
internal static class MLFGHallIds
{
  internal const string Joy = "joy";
  internal const string Regal = "regal";
  internal const string RegalSingle = "regal_single";
}

// Keys of gameData.weapons, sent as weaponType. The normal gun's id comes from init
// (SocketIOManager.NormalWeaponId).
internal static class MLFGWeaponIds
{
  internal const string Normal = "normal";
  internal const string Torpedo = "torpedo";
  internal const string Laser = "laser";
}

internal static class MLFGShotOutcome
{
  internal const string MissGeometry = "MISS_GEOMETRY";
  internal const string MissGate = "MISS_GATE";
  internal const string Kill = "KILL";
  internal const string Reward = "REWARD"; // paid, but the fish stays alive
  internal const string Refund = "REFUND"; // locked target gone before impact: the shot's cost is returned
}

// Request rejection codes (ack payload.code).
internal static class MLFGErrorCodes
{
  internal const string TargetNotFound = "TARGET_NOT_FOUND"; // FIRE at a locked fish that is already gone; nothing charged
}

internal static class MLFGDespawnReason
{
  internal const string Killed = "killed";
  internal const string Expired = "expired";
}

[Serializable]
public class MLFGVec3
{
  public float x;
  public float y;
  public float z;

  public MLFGVec3() { }

  public MLFGVec3(Vector2 v)
  {
    x = v.x;
    y = v.y;
  }

  internal Vector2 ToVector2() => new Vector2(x, y);
}

[Serializable]
public class MotionKeyframe
{
  public double t; // ms since spawn
  public double d; // distance along the path, px
}

[Serializable]
public class SplinePathParams
{
  public List<MLFGVec3> points;
  public List<float> cumulativeLengths;
}

// One hit circle of a multi-circle fish (any type with segments in Config.json). offset = server px behind the
// head, measured along the path; radius in server px. The server tests point-in-circle.
[Serializable]
public class HitSegment
{
  public float offset;
  public float radius;
}

[Serializable]
public class SpawnedFish
{
  public string id;
  public string type;
  public string variant; // no longer in the server config; fish are matched by type
  public string category;
  public string pathType;
  public SplinePathParams pathParams;
  public float speed; // reference only, never used for movement
  public MLFGVec3 startPosition;
  public MLFGVec3 endPosition;
  public double spawnTime; // server ms; can be fractional
  public double lifespan;
  public float hitboxRadius;
  public List<HitSegment> segments; // only on multi-circle fish; segments[0] is the head
  public float? multiplier; // absent on fish that roll from a multiplier pool
  public float? hitChance;
  public List<MotionKeyframe> motionKeyframes;
}

[Serializable]
public class MLFGWeapon
{
  public float cost;
  public float hitChanceMultiplier;
  // Client-side bullet simulation (the server doesn't simulate bullets). When absent,
  // gameData.maxBulletBounces / BulletView's serialized speed apply.
  public int? maxBounces;
  public float? bulletSpeed; // server px/s
  public float? fireIntervalMs;
  public List<string> ineligibleFishes; // torpedo only: fish types it can't lock onto
}

[Serializable]
public class MLFGGameData
{
  public Dictionary<string, MLFGWeapon> weapons;
  public List<MLFGVec3> seats;
  public int maxBulletBounces = 3; // fallback until each weapon carries its own
  public int spawnInterval;
  public int maxConcurrentFish;
  public MLFGMapBounds mapBounds; // server map size; 1920 x 1080 since 2026-12-09
  public List<float> bets;
  public List<string> levels; // hall ids, in display order
  public MLFGCapabilities capabilities;
  public MLFGJackpotConfig jackpotConfig; // unconfirmed whether init sends it here, at the root, or at all
  public List<MLFGFishInfo> fishes; // the paytable: every fish type with its payout
}

[Serializable]
public class MLFGMapBounds
{
  public float width;
  public float height;
}

// gameData.fishes[]: { type, name, category, multiplier } for fixed payouts, or { multipliers: [..] }
// for fish that roll from a pool.
[Serializable]
public class MLFGFishInfo
{
  public string type;
  public string name;
  public string category;
  public float? multiplier;
  public List<float> multipliers;
  public string rewardLabel;
  public string criticalLabel; // e.g. "Super Win (5x)", "Critical Hit Jackpot"
  // multipliers >= this are the critical (super win / jackpot) rolls; the rest are base rolls.
  public float? criticalThresholdMultiplier;

  public float MinMultiplier => Range(true);
  public float MaxMultiplier => Range(false);

  // Where the critical rolls start: criticalThresholdMultiplier, else the top half of multipliers
  // (the top one of three). Null for a fish with a single payout.
  internal float? CriticalFrom
  {
    get
    {
      if (criticalThresholdMultiplier.HasValue)
        return criticalThresholdMultiplier;
      if (multipliers == null || multipliers.Count < 2)
        return null;
      var sorted = new List<float>(multipliers);
      sorted.Sort();
      return sorted[sorted.Count - sorted.Count / 2];
    }
  }

  private float Range(bool min)
  {
    if (multipliers != null && multipliers.Count > 0)
    {
      float value = multipliers[0];
      foreach (float m in multipliers)
        value = min ? Mathf.Min(value, m) : Mathf.Max(value, m);
      return value;
    }
    return multiplier ?? 0f;
  }
}

// gameData.capabilities.
[Serializable]
public class MLFGCapabilities
{
  public MLFGFreezeConfig freeze;
  public MLFGEnergyBoostConfig energyBoost;
}

// Electric cannon charge: init's capabilities.energyBoost, FIRE/SHOOT acks' payload.energy,
// own shot_result.energy, the GET_ENERGY_STATE ack and the ENERGY_BOOST ack / broadcast.
// Server-authoritative: progressPercent (0..100, scaled to currentBet) and isReady are shown as
// sent, never computed. currentCharge can pass maxCharge (turnover carries over).
[Serializable]
public class MLFGEnergyState
{
  public double currentCharge;
  public double maxCharge;
  public bool isReady;
  public double? progressPercent; // missing on older servers: the UI falls back to currentCharge / maxCharge
  // NOT the bet: a torpedo shot reports its amount (bet × 4). The client tracks the bet by
  // betIndex instead (SocketIOManager.energyBetIndex) and never compares this to bets.
  public double? currentBet;
  public double accumulatedTurnover;
  public int shotsCount;
}

// init's capabilities.energyBoost: the config plus our current charge.
[Serializable]
public class MLFGEnergyBoostConfig : MLFGEnergyState
{
  public bool enabled;
  public double referenceBet;
  public double baseChargePerShot;
  public double chargeThreshold;
  public double hitChanceMultiplier;
  public int maxTargets;
}

[Serializable]
public class EnergyBoostKill
{
  public string fishId;
  public string type;
  public double? multiplier;
  public double? payout;
  public bool? isDespawned; // false: immortal/special fish, paid but stays alive
}

// game:energy_boost_triggered (room broadcast), and the ENERGY_BOOST ack payload if it carries the
// same shape (unconfirmed). balance is the activator's new balance.
[Serializable]
public class EnergyBoostResult
{
  public string activatorUserId;
  public string activatorUsername;
  public int? activatorSeat;
  public double? effectiveBet;
  public List<EnergyBoostKill> kills;
  public double? totalWinAmount;
  public double? balance;
  public MLFGEnergyState energy;
}

[Serializable]
public class MLFGFreezeConfig
{
  public float cost;
  public double durationMs;
}

// init's activeFreeze, the FREEZE ack's payload.activeFreeze, and game:room_frozen. Server ms.
[Serializable]
public class MLFGActiveFreeze
{
  public double startTime;
  public double durationMs;
  public double endTime;
  public string activatorUserId;
  public double? remainingMs; // init only

  // endTime, or startTime + durationMs when the server leaves endTime out.
  internal double EndMs => endTime > startTime ? endTime : startTime + durationMs;
}

// game:room_frozen, sent for a new freeze (actionType INITIAL) and for every extension
// (EXTENDED: same startTime, later endTime). Flat; older servers also nested it under `freeze`.
[Serializable]
public class RoomFrozenPayload : MLFGActiveFreeze
{
  public string roomId;
  public string actionType;               // MLFGFreezeAction
  public double? extendedByMs;
  public double? totalDurationMs;
  public double? userCooldownExpiresAt;   // the activator's cooldown
  public double? balance;                 // the activator's balance
  public MLFGActiveFreeze freeze;
}

// FREEZE ack payload. activeFreeze is the room's freeze after this click.
[Serializable]
public class FreezeAckPayload
{
  public double? balance;
  public string actionType;
  public double? extendedByMs;
  public double? userCooldownExpiresAt;
  public MLFGActiveFreeze activeFreeze;
  // Rejections
  public string message;
  public double? cooldownExpiresAt;
}

internal static class MLFGFreezeAction
{
  internal const string Initial = "INITIAL";
  internal const string Extended = "EXTENDED";
}

// game:room_unfrozen: sent once, when the whole (extended) freeze ends.
[Serializable]
public class RoomUnfrozenPayload
{
  public string roomId;
  public double unfrozenAt;
  public double? startTime;
  public double? totalFrozenMs;
}

[Serializable]
public class MLFGHall
{
  public string name;
  public string mode; // "multiplayer" | "single"
  public int roomLimit;
  public List<float> bets;
}

// One entry of init's `players`: everyone in the room, us included.
[Serializable]
public class MLFGRoomPlayer
{
  public string userId;
  public string username;
  public int seatIndex = -1;
  public double? balance;
  public int? betIndex;
}

[Serializable]
public class MLFGPlayer
{
  public double balance;
  public string username;
  public string userId;
  public int? betIndex; // the bet init's capabilities.energyBoost is scaled to
}

[Serializable]
public class MLFGInitData
{
  public MLFGGameData gameData;
  public List<SpawnedFish> activeFish;
  public int seatIndex = -1;
  public Dictionary<string, int> roomSeats;
  public MLFGPlayer player;
  public List<MLFGRoomPlayer> players;
  public string roomId;
  public string currentHall;
  public Dictionary<string, MLFGHall> halls;
  public MLFGActiveFreeze activeFreeze; // null when the room isn't frozen
  public MLFGJackpotPools jackpotPools; // null when the server doesn't send pools
  // Live init (InitJson.json) sends the tiers and eligible fish at the root, not as jackpotConfig.
  public Dictionary<string, MLFGJackpotTier> jackpotTiers;
  public List<string> jackpotEligibleFishes;
  public MLFGJackpotConfig jackpotConfig; // not sent by the live init; kept in case it moves here

  internal MLFGJackpotConfig JackpotConfig =>
    jackpotTiers != null
      ? new MLFGJackpotConfig { tiers = jackpotTiers, eligibleFishes = jackpotEligibleFishes }
      : jackpotConfig ?? gameData?.jackpotConfig;
}

[Serializable]
public class RoomJoinedPayload
{
  public string roomId;
}

// game:player_joined / game:player_left. Also sent for our own join. Joins carry balance and betIndex.
[Serializable]
public class PlayerSeatPayload
{
  public string userId;
  public string username;
  public int seatIndex = -1;
  public string roomId;
  public int? betIndex;
  public double? balance;
}

[Serializable]
public class FishDespawnedPayload
{
  public List<string> fishIds;
  public string reason;
}

[Serializable]
public class SplashHit
{
  public string fishId;
  public string type;
  public string outcome;
  public double? payout;
  public double? multiplier; // missing on MISS_GATE
  public bool? isDespawned;
}

[Serializable]
public class ShotResultPayload
{
  public string shooterId;
  public string shooterUsername;
  public string shotId;
  public string bulletId;
  public string weaponType;
  public double? amount; // the shot's charge
  public int? betIndex;
  public MLFGVec3 origin;
  public MLFGVec3 aimTarget;
  public string outcome;
  public string fishId;
  public string targetFishId; // same as fishId on hits; the laser's lock target
  public int? seatIndex;
  public string fishType; // logs only; may be missing
  public string type; // older name for fishType
  public string category;
  public double? payout;
  public double? multiplier;
  public bool? isDespawned;
  public string rewardLabel;
  public bool? isCriticalHit;
  public double? shooterBalance;
  public double? balance; // same as shooterBalance

  public List<SplashHit> splashHits;
  public MLFGKillEffect killEffect; // effect fish kills only
  public MLFGEnergyState energy; // the shooter's charge after this shot

  internal double? ShooterBalance => shooterBalance ?? balance;
  internal string FishTypeName => fishType ?? type;
}

// Effect fish post-kill data. Only the type is read (for logs). Positions, radius, counts and
// durations are not used: the animation and its targets are client-side (EffectFish), and the
// server only decides who dies (splashHits).
[Serializable]
public class MLFGKillEffect
{
  public string type; // chain_lightning | torpedo_blast | whirlpool
}

[Serializable]
public class BulletFiredPayload
{
  public string shooterId;
  public string weaponType;
  public MLFGVec3 origin;
  public float angle;
  public string bulletId;
  public int? betIndex;
  public double? shooterBalance;
  public double? balance;    // what the server actually sends: shooter balance after the charge
  public double? amount;     // charge for this shot
  public string targetFishId; // torpedo and laser only
  public float? bulletSpeed; // server px/s
  public double? firedAt;    // server ms, for latency compensation

  internal double? ShooterBalance => shooterBalance ?? balance;
}

[Serializable]
public class LaserStoppedPayload
{
  public string shooterId;
  public string roomId;
  public string targetFishId;
}

[Serializable]
public class FormationAlertPayload
{
  public string message;
  // Live (2026-12-14): {"message":"A School of Fishes","startInMs":3000}. Ms until the formation's
  // fish arrive; the tide overlay runs over it. Missing = FishTideManager.defaultDurationSeconds.
  public double? startInMs;
}

[Serializable]
public class BalanceSyncPayload
{
  public double balance;
}

[Serializable]
public class TimeSyncAckPayload
{
  public long clientTime;
  public long serverTime;
}

[Serializable]
public class MLFGRequest<T>
{
  public string type;
  public T payload;
}

[Serializable]
public class FirePayload
{
  public string weaponType;
  public MLFGVec3 origin;
  public float angle;
  public long clientTs;
  public string roomId;
  public string bulletId;
  public int betIndex;
  [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
  public string targetFishId; // locked shots only (torpedo): the server rejects with TARGET_NOT_FOUND if it's gone
  [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
  public string targetFishType; // server fish type (FishData.variant) of targetFishId; sent whenever the ID is
}

[Serializable]
public class ShootPayload
{
  public string weaponType;
  public MLFGVec3 origin;
  public MLFGVec3 lastBouncePoint;
  public MLFGVec3 aimTarget;
  public long clientTs;
  public string roomId;
  public string bulletId;
  public int bounceCount;
  public int betIndex;
  [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
  public string targetFishId; // hits, and the torpedo's locked target (so a lost target is refunded)
  [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
  public string targetFishType; // server fish type (FishData.variant) of targetFishId; sent whenever the ID is
}

[Serializable]
public class LaserStopPayload
{
  public string weaponType;
  public string roomId;
  public string targetFishId;
  [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
  public string targetFishType; // server fish type (FishData.variant) of targetFishId
}

[Serializable]
public class HomePayload
{
  public string roomId;
}

[Serializable]
public class FreezePayload
{
  public string roomId;
  public string requestId;
}

[Serializable]
public class EnergyBoostPayload
{
  public string roomId;
  public string requestId;
  public int betIndex;
}

[Serializable]
public class GetEnergyStatePayload
{
  public string roomId;
  public int betIndex;
}

[Serializable]
public class JoinLevelPayload
{
  public string level; // an MLFGHallIds value
}

// JOIN_LEVEL ack payload: the move's details (live: roomId, oldRoomId, mode, level, hall,
// currentHall; level, hall and currentHall carry the same hall id). The new room's snapshot comes
// in the game:init that follows; older servers also put it here, hence the MLFGInitData base.
[Serializable]
public class JoinLevelAckPayload : MLFGInitData
{
  public string oldRoomId;
  public string mode; // "multiplayer" | "single"
  public string level;
  public string hall;
}

// Jackpot

// Tier ids: keys of jackpotConfig.tiers and jackpotPools, and jackpot_win's tier.
internal static class MLFGJackpotTierIds
{
  internal const string Speed = "speed";
  internal const string Lucky = "lucky";
  internal const string Prize = "prize";
}

// init's jackpotPools and the game:jackpot_pools_update payload. Missing tiers stay null.
[Serializable]
public class MLFGJackpotPools
{
  public double? speed;
  public double? lucky;
  public double? prize;

  internal double? For(string tierId) => tierId switch
  {
    MLFGJackpotTierIds.Speed => speed,
    MLFGJackpotTierIds.Lucky => lucky,
    MLFGJackpotTierIds.Prize => prize,
    _ => null
  };
}

// One tier of jackpotConfig.tiers. A tier unlocks at bet >= minBet; multipliedBet / reMultipliedBet
// raise the payout by multipliedFactor / reMultipliedFactor.
[Serializable]
public class MLFGJackpotTier
{
  public string name;
  public double? seed;
  public double? minBet;
  public double? multipliedBet;
  public double? reMultipliedBet;
  public double? multipliedFactor;
  public double? reMultipliedFactor;
}

[Serializable]
public class MLFGJackpotConfig
{
  public bool enabled = true;
  public Dictionary<string, MLFGJackpotTier> tiers;
  public List<string> eligibleFishes;
  public List<string> wheelEligibleFishes;
}

// game:jackpot_win, sent only to the winner.
[Serializable]
public class JackpotWinPayload
{
  public string tier; // MLFGJackpotTierIds
  public string tierName;
  public double? basePoolAmount;
  public double? multiplierFactor;
  public string multiplierType; // normal | multiplied | re-multiplied
  public double? totalJackpotWin;
  public string fishId;
  public string fishType; // per the doc; live sends `type`
  public string type;
  public string winnerUserId;
  public string winnerUsername;
  public double? balance;
}

internal static class MLFGWheelSliceType
{
  internal const string Multiplier = "MULTIPLIER";
  internal const string Jackpot = "JACKPOT";
}

// One wheel slice (live, 2026-11-27): { index, label, type, value } for a multiplier,
// { index, label, type, tier } for a jackpot. tier is a progressive pool id (MLFGJackpotTierIds).
[Serializable]
public class WheelSegment
{
  public int index;
  public string label; // "66X", "Speed Jackpot": shown as sent
  public string type; // MLFGWheelSliceType
  public double? value; // the multiplier, on MULTIPLIER slices
  public string tier; // speed | lucky | prize, on JACKPOT slices

  internal bool IsJackpot => type == MLFGWheelSliceType.Jackpot;
}

// The wheel trigger: our kill's SHOOT ack payload.killEffect.jackpotWheel (live, 2026-11-27), or
// the game:jackpot_wheel_triggered event (fallback). Sent only to the winner, without a userId.
[Serializable]
public class JackpotWheelTriggeredPayload
{
  public string wheelSpinId;
  public string userId; // not sent
  public string fishId;
  public string fishType;
  public double? shotCost;
  public double? timeoutSeconds; // 180 live
  public List<WheelSegment> segments;
}

[Serializable]
public class WheelOutcome
{
  public string type; // MLFGWheelSliceType
  public double? multiplier; // MULTIPLIER only
  public string tier; // JACKPOT only (speed | lucky | prize)
  public string tierName;
  public double? winAmount;
  public string multiplierType; // normal | multiplied | re-multiplied
  public double? multiplierFactor;

  internal bool IsJackpot => type == MLFGWheelSliceType.Jackpot;
}

// JACKPOT_WHEEL_SPIN ack payload and the game:jackpot_wheel_result event: same flat shape (live).
// The event came before the ack; whichever is first applies.
[Serializable]
public class JackpotWheelResultPayload
{
  public string wheelSpinId;
  public string userId; // not sent
  public int? targetSegmentIndex; // a WheelSegment.index
  public WheelOutcome outcome;
  public double? balance;
  public string message; // e.g. "Congratulations! Won 168X"
}

[Serializable]
public class JackpotWheelSpinPayload
{
  public string roomId;
  public string wheelSpinId;
}

// game:big_win_notification. fishType (the server's fish type, e.g. king_squid) is being added by
// the backend; until it's sent, the popup shows no fish.
[Serializable]
public class BigWinNotificationPayload
{
  public string shooterId;
  public string shooterUsername;
  public string gameId;
  public double? multiplier;
  public double? payout;
  public bool? isCriticalHit;
  public string rewardLabel;
  public long? timestamp;
  public string fishType;
}

// Host page auth message (JS bridge ReceiveAuthToken). The token arrives as cookie.
[Serializable]
public class AuthTokenData
{
  public string socketURL;
  public string cookie;
  public string nameSpace;
}
