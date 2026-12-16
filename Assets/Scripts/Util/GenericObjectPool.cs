using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

internal class GenericObjectPool<T> : MonoBehaviour where T : MonoBehaviour
{
  [Header("Object Pool Settings")]
  [Tooltip("How many to make at the start. More are made when needed.")]
  [FormerlySerializedAs("InitialCount")]
  [SerializeField] private int initialCount;
  [Tooltip("The object that gets copied.")]
  [FormerlySerializedAs("PrefabToPool")]
  [SerializeField] protected T prefabToPool;
  [Tooltip("Where the copies are placed in the scene.")]
  [FormerlySerializedAs("ParentTransform")]
  [SerializeField] protected Transform parentTransform;
  protected Queue<T> poolQueue = new Queue<T>();
  [Tooltip("Debug view: the copies in use right now. Do not edit.")]
  [FormerlySerializedAs("ItemsInUse")]
  [SerializeField] protected List<T> itemsInUse = new List<T>();

  internal virtual void Start() => InitializePool(initialCount);

  protected virtual void InitializePool(int count)
  {
    for (int i = 0; i < count; i++)
    {
      T item = Instantiate(prefabToPool);
      item.transform.SetParent(parentTransform, false);
      item.gameObject.SetActive(false);
      poolQueue.Enqueue(item);
    }
  }

  internal virtual T GetFromPool()
  {
    if (poolQueue.Count > 0)
    {
      T item = poolQueue.Dequeue();
      item.gameObject.SetActive(true);
      itemsInUse.Add(item);
      return item;
    }
    return CreateNewPooledItem();
  }

  internal virtual T CreateNewPooledItem()
  {
    T newItem = Instantiate(prefabToPool, this.transform);
    newItem.transform.SetParent(parentTransform, false);
    itemsInUse.Add(newItem);
    return newItem;
  }

  internal virtual void ReturnToPool(T item)
  {
    if (!itemsInUse.Contains(item))
    {
      GameLog.Error(LogCategory.Lifecycle, $"Pool {name}: returned {item.name}, which is not in use");
      return;
    }

    item.gameObject.SetActive(false);
    if (parentTransform != null)
      item.transform.SetParent(parentTransform, false);
    item.transform.localPosition = Vector3.zero;
    item.transform.localRotation = Quaternion.identity;
    item.transform.localScale = Vector3.one;
    poolQueue.Enqueue(item);
    itemsInUse.Remove(item);
  }

  internal virtual void ReturnAllItemsToPool()
  {
    foreach (T item in itemsInUse)
    {
      if (parentTransform != null)
        item.transform.SetParent(parentTransform, false);
      item.transform.localPosition = Vector3.zero;
      item.transform.localRotation = Quaternion.identity;
      item.transform.localScale = Vector3.one;
      item.gameObject.SetActive(false);
      poolQueue.Enqueue(item);
    }
    itemsInUse.Clear();
  }
}
