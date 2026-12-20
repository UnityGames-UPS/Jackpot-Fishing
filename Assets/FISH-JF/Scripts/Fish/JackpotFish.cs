using System;

// Jackpot fish: its kill can open the jackpot wheel (SocketIOManager). Hops like a normal fish when it doesn't.
internal class JackpotFish : BaseFish
{
  // Set before the kill when it opens the wheel: the fish only fades, and the wheel's ring takes over.
  internal bool OpensWheel { get; set; }

  protected override void PlayDeath(Action onComplete)
  {
    if (OpensWheel)
      base.PlayDeath(onComplete);
    else if (!TryPlaySpineDeath(() => FadeOutDeath(onComplete)))
      HopThenFade(onComplete);
  }

  internal override void ResetFish()
  {
    base.ResetFish();
    OpensWheel = false;
  }
}
