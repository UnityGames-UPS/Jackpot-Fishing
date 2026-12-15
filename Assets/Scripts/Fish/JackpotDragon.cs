using System;

internal class JackpotDragon : BaseFish
{
  private float pendingWinAmount;
  private bool playLegacyRewards;


  // Old backend: the hit handler drove the death and its rewards from here.
  internal void TriggerDeathSequence(float winAmount)
  {
    if (State != FishState.Alive)
      return;

    pendingWinAmount = winAmount;
    playLegacyRewards = true;
    OnFishDespawned = null;
    Kill();
  }

  // The rig's death animation (FishData.spine.deathAnimation), then the fade. Without Spine it
  // just fades.
  protected override void PlayDeath(Action onComplete)
  {
    if (!TryPlaySpineDeath(() => FinishDeath(onComplete)))
      FinishDeath(onComplete);
  }

  private void FinishDeath(Action onComplete)
  {
    if (playLegacyRewards)
    {
      RewardEffectsManager.Instance?.PlayCoinBlast(this);
      RewardEffectsManager.Instance?.PlayRainbowWin(this, data, pendingWinAmount);
    }

    FadeOutDeath(onComplete);
  }

  internal override void ResetFish()
  {
    base.ResetFish();
    pendingWinAmount = 0f;
    playLegacyRewards = false;
  }
}
