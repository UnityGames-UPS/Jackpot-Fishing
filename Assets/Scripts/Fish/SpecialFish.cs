using UnityEngine;

// A fish with a ring around it (SpecialFishRingPool), attached shortly after spawn.
internal class SpecialFish : BaseFish
{
  private SpecialFishRingView ringView;

  protected override void OnServerSpawned()
  {
    Invoke(nameof(AttachRing), 0.1f);
  }

  protected override void OnReleased()
  {
    ReturnRingToPool();
  }


  private void AttachRing()
  {
    var pool = SpecialFishRingPool.Instance;
    if (pool == null)
      return;

    ringView = pool.GetFromPool();
    if (ringView == null)
      return;

    ringView.gameObject.SetActive(false);
    ringView.AttachToFish(this);
    ringView.gameObject.SetActive(true);
  }

  private void ReturnRingToPool()
  {
    if (ringView == null)
      return;

    ringView.ReturnToPool();
    ringView = null;
  }
}
