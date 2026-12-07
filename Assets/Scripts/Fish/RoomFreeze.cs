using System;

// Room-wide fish freeze (ML-JF FREEZE, rolling: see MD/Frozenfeature.md). Only fish paths stop:
// while frozen, held fish sample their path at HoldMs (ServerPath.IsHeldByFreeze). The server
// stops its whole fish simulation, so that's every fish we have, including ones queued to spawn
// later (a staggered formation wave): they stay unspawned until the unfreeze. ServerClock.NowMs
// keeps running for bullets, SHOOT clientTs and everything else. On unfreeze FishManager shifts
// the held fishes' spawnTime by the time they were held so they resume from the same spot.
// Any player can extend a running freeze: the server keeps startTime and moves endTime later.
// Not to be confused with BaseFish.movementFrozen, which holds a single fish during its death.
internal static class RoomFreeze
{
  internal static bool IsFrozen { get; private set; }
  // The server's room freeze startTime (stays the same across extensions).
  internal static double ServerStartMs { get; private set; }
  // The path time fish are held at. Equals ServerStartMs, except after a late extension.
  internal static double HoldMs { get; private set; }
  internal static double EndMs { get; private set; }
  internal static double HeldSpanMs => EndMs - HoldMs;
  internal static string ActivatorUserId { get; private set; }

  // The freeze we last ended locally (endTime fallback), so an extension that arrives just
  // after it can resume it instead of re-freezing from the original start.
  private static double endedServerStartMs;
  private static double endedEndMs;
  private static double endedHeldUntilMs;

  // Already applied (the FREEZE ack and game:room_frozen repeat the same freeze).
  internal static bool Covers(double serverStartMs, double endMs) =>
    IsFrozen && serverStartMs == ServerStartMs && endMs <= EndMs;

  internal static void Begin(double serverStartMs, double holdMs, double endMs, string activatorUserId)
  {
    IsFrozen = true;
    ServerStartMs = serverStartMs;
    HoldMs = holdMs;
    EndMs = endMs;
    ActivatorUserId = activatorUserId;
    ForgetEnded();
  }

  internal static void Extend(double endMs, string activatorUserId)
  {
    EndMs = Math.Max(EndMs, endMs);
    ActivatorUserId = activatorUserId;
  }

  // heldUntilMs = HoldMs + the shift applied to the fish.
  internal static void End(double heldUntilMs)
  {
    endedServerStartMs = ServerStartMs;
    endedEndMs = EndMs;
    endedHeldUntilMs = heldUntilMs;
    ClearActive();
  }

  // The whole frozen span (endTime - startTime, extensions included) of the current freeze, or of
  // the one we just ended locally: what the fish were shifted by in all.
  internal static bool TryGetSpanMs(out double spanMs)
  {
    spanMs = IsFrozen ? EndMs - ServerStartMs : endedEndMs - endedServerStartMs;
    return IsFrozen || endedServerStartMs > 0;
  }

  // An extension of the freeze we just ended locally. resumeHoldMs is where the fish were held,
  // in their already-shifted path time.
  internal static bool IsLateExtension(double serverStartMs, double endMs, out double resumeHoldMs)
  {
    resumeHoldMs = endedHeldUntilMs;
    return !IsFrozen && endedServerStartMs > 0 && serverStartMs == endedServerStartMs && endMs > endedEndMs;
  }

  // game:room_unfrozen: the server has really ended it, so no extension can follow.
  internal static void ForgetEnded()
  {
    endedServerStartMs = 0;
    endedEndMs = 0;
    endedHeldUntilMs = 0;
  }

  internal static void Clear()
  {
    ClearActive();
    ForgetEnded();
  }

  private static void ClearActive()
  {
    IsFrozen = false;
    ServerStartMs = 0;
    HoldMs = 0;
    EndMs = 0;
    ActivatorUserId = null;
  }
}
