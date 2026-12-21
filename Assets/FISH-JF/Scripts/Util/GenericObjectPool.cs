using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

// Pool for any spawnable MonoBehaviour. Unity can't serialize generics, so each type gets a
// one-line wrapper in WrapperPoolScripts. Return items with ReturnToPool, never Destroy.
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
  [SerializeField] private List<T> itemsInUse = new List<T>();
  private readonly HashSet<T> inUse = new HashSet<T>(); // membership checks without scanning the list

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
      TrackInUse(item);
      return item;
    }
    return CreateNewPooledItem();
  }

  internal virtual T CreateNewPooledItem()
  {
    T newItem = Instantiate(prefabToPool, this.transform);
    newItem.transform.SetParent(parentTransform, false);
    TrackInUse(newItem);
    return newItem;
  }

  internal virtual void ReturnToPool(T item)
  {
    if (!UntrackInUse(item))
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
  }

  internal virtual void ReturnAllItemsToPool()
  {
    var items = new T[inUse.Count]; // copied: disabling an item may run its own return
    inUse.CopyTo(items);
    inUse.Clear();
#if UNITY_EDITOR
    itemsInUse.Clear();
#endif
    foreach (T item in items)
    {
      if (parentTransform != null)
        item.transform.SetParent(parentTransform, false);
      item.transform.localPosition = Vector3.zero;
      item.transform.localRotation = Quaternion.identity;
      item.transform.localScale = Vector3.one;
      item.gameObject.SetActive(false);
      poolQueue.Enqueue(item);
    }
  }

  // A copy, so callers can return items while going through it.
  internal T[] InUseSnapshot()
  {
    var items = new T[inUse.Count];
    inUse.CopyTo(items);
    return items;
  }

  // The Inspector list is a debug view only, so it's kept in the Editor alone.
  protected void TrackInUse(T item)
  {
    inUse.Add(item);
#if UNITY_EDITOR
    itemsInUse.Add(item);
#endif
  }

  private bool UntrackInUse(T item)
  {
    if (!inUse.Remove(item))
      return false;
#if UNITY_EDITOR
    itemsInUse.Remove(item);
#endif
    return true;
  }
}
