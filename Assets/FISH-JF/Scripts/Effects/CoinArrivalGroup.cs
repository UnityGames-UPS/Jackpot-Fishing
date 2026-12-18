using System;

// The star coin sets launched for one payout. The gun win text plays once the win is known
// (SetWin) and the last tracked set has landed at our gun. No coins tracked = it plays at once.
// A plain object, not fish state, so a pooled fish reused mid-flight can't touch it.
internal sealed class CoinArrivalGroup
{
  private const float MaxWaitSeconds = 5f; // a set that never lands (pool cleared) can't hold the text forever

  private int inFlight;
  private float win;
  private bool winSet;
  private bool done;

  // Call when a coin set starts; run the returned action when it lands (or can't play).
  internal Action Track()
  {
    inFlight++;
    bool landed = false;
    return () =>
    {
      if (landed)
        return;
      landed = true;
      inFlight--;
      TryFinish();
    };
  }

  internal void SetWin(float amount)
  {
    if (winSet)
      return;
    win = amount;
    winSet = true;
    if (win > 0f && inFlight > 0)
      RewardEffectsManager.Instance?.RunAfterRealtime(MaxWaitSeconds, Finish);
    TryFinish();
  }

  private void TryFinish()
  {
    if (winSet && inFlight <= 0)
      Finish();
  }

  private void Finish()
  {
    if (done || !winSet)
      return;
    done = true;
    if (win > 0f)
      RewardEffectsManager.Instance?.PlayGunWinText(win);
  }
}
