using System;

// The jackpot dragon (FishType.Jackpot_Dragon).
internal class JackpotDragon : BaseFish
{
  // The rig's death animation (FishData.spine.deathAnimation), then the fade. Without Spine it
  // just fades.
  protected override void PlayDeath(Action onComplete)
  {
    if (!TryPlaySpineDeath(() => FadeOutDeath(onComplete)))
      FadeOutDeath(onComplete);
  }
}
