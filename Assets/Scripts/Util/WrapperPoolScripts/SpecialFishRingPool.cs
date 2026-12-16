using UnityEngine;

internal class SpecialFishRingPool : GenericObjectPool<SpecialFishRingView>
{
  internal static SpecialFishRingPool Instance;

  internal override void Start()
  {
    base.Start();
    Instance = this;
  }

  internal override SpecialFishRingView GetFromPool()
  {
    if (poolQueue.Count > 0)
    {
      var ring = poolQueue.Dequeue();
      itemsInUse.Add(ring);
      return ring;
    }
    return CreateNewPooledItem();
  }

  internal override SpecialFishRingView CreateNewPooledItem()
  {
    var ring = Instantiate(prefabToPool, transform);
    if (parentTransform != null)
      ring.transform.SetParent(parentTransform, false);
    ring.gameObject.SetActive(false);
    itemsInUse.Add(ring);
    return ring;
  }
}
