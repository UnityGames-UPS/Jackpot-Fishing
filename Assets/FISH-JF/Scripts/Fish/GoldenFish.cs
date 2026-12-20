using System;

// Golden fish: dies with the normal fish's hop, or its Spine death animation if it has one.
internal class GoldenFish : BaseFish
{
  protected override void PlayDeath(Action onComplete)
  {
    if (!TryPlaySpineDeath(() => FadeOutDeath(onComplete)))
      HopThenFade(onComplete);
  }
}
