using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json.Linq;

// Shot results (ours from the SHOOT ack or shot_result, deduped by shotId), opponent bullets,
// laser stops and big win notifications.
internal partial class SocketIOManager
{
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
    // The rig this result pays, ours or the opponent's. Null: nobody to show a win for.
    SeatRig winner = null;
    if (ownShot)
      winner = GunManager.Instance?.LocalRig;
    else if (result.outcome == MLFGShotOutcome.Kill || result.outcome == MLFGShotOutcome.Reward)
      winner = GunManager.Instance?.ResolveOpponentRig(result.shooterId, result.origin);

    // Effect fish: one routine plays the kill and every splash hit. payout already includes the
    // splash payouts. Falls through to the plain path when the fish isn't on screen.
    bool playedEffect = false;
    if (result.outcome == MLFGShotOutcome.Kill && result.isDespawned != false &&
        FishManager.Instance.TryGetFish(result.fishId, out var killedFish) &&
        killedFish is EffectFish effectFish && killedFish.State == FishState.Alive && !killedFish.PendingVisualDeath &&
        EffectFish.IsEffectVariant(killedFish.data?.variant))
    {
      FishManager.Instance.PlayEffectKill(effectFish, result, winner, payout);
      playedEffect = true;
    }

    // Diagnostic: an effect kill that falls back to the plain fade. Warn, so it shows with Fish logs off.
    if (!playedEffect && result.outcome == MLFGShotOutcome.Kill && result.category == "effects")
    {
      bool found = FishManager.Instance.TryGetFish(result.fishId, out var f);
      GameLog.Warn(LogCategory.Fish, WithJson(
        $"Effect kill {result.fishId} ({result.FishTypeName}) skipped the effect: found={found} class={(found ? f.GetType().Name : "-")} " +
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
      if (GameLog.IsOn(LogCategory.Balance))
        GameLog.Info(LogCategory.Balance, WithJson(
          $"REFUND {result.weaponType} {result.bulletId} -> {result.targetFishId ?? result.fishId} payout {result.payout ?? 0:N2} (own={ownShot})", inboundJson));
    }
    // Immortal and special fish are paid but keep swimming.
    else if (result.outcome == MLFGShotOutcome.Reward || (result.outcome == MLFGShotOutcome.Kill && result.isDespawned == false))
    {
      FishManager.Instance.PlayRewardPayout(result.fishId, payout, (float?)result.multiplier, winner);
    }
    else if (result.outcome == MLFGShotOutcome.Kill)
    {
      if (ownShot)
        PlayOwnKillPayout(payload, result, payout);
      else
        PlayOpponentKillPayout(payload, result, payout, winner);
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
          FishManager.Instance.PlayRewardPayout(hit.fishId, (float)(hit.payout ?? 0), (float?)hit.multiplier, winner);
        }
        else if (hit.outcome == MLFGShotOutcome.Kill)
        {
          FishManager.Instance.KillFish(hit.fishId);
        }
      }
    }

    if (!ownShot && !refund) // no beam tick on a fish that is already gone
      GunManager.Instance?.HandleRemoteShot(result);
    else if (ownShot && result.energy != null) // an opponent's refund carries their charge, not ours
      ApplyEnergy(result.energy, "shot_result", result.betIndex);

    double? shooterBalance = result.ShooterBalance;
    if (ownShot && shooterBalance.HasValue)
      BetBalanceManager.Instance.ApplyServerBalance(shooterBalance.Value);
    else if (shooterBalance.HasValue && GameLog.IsOn(LogCategory.Balance)) // every opponent shot: skip the JSON when it won't print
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

  // Anyone's big win, ours included. Purely visual: the shooter's balance comes with their shot_result.
  private void OnBigWinNotification(JObject payload)
  {
    var win = payload.ToObject<BigWinNotificationPayload>();
    if (win == null)
      return;
    BigWinNotificationManager.Instance?.Enqueue(win);
  }
}
