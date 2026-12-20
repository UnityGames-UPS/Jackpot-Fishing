using System;

// Normal fish: hops on the spot, then fades when killed.
internal class NormalFish : BaseFish
{
  protected override void PlayDeath(Action onComplete) => HopThenFade(onComplete);
}
