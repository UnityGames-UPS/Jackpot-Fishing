using UnityEngine;

internal class BubbleWhirlpoolPool : GenericObjectPool<BubbleWhirlpoolBubble>
{
  private bool initialized;

  internal void Configure(BubbleWhirlpoolBubble prefab, Transform parent, int initialCount)
  {
    if (initialized)
      return;

    if (prefab == null)
    {
      GameLog.Error(LogCategory.Fish, "BubbleWhirlpoolPool: missing bubble prefab");
      return;
    }

    prefabToPool = prefab;
    parentTransform = parent;
    InitializePool(Mathf.Max(0, initialCount));
    initialized = true;
  }

  internal override BubbleWhirlpoolBubble GetFromPool()
  {
    if (!initialized)
    {
      GameLog.Error(LogCategory.Fish, "BubbleWhirlpoolPool: pool not configured");
      return null;
    }

    return base.GetFromPool();
  }
}
