using UnityEngine;

internal class TorpedoPool : GenericObjectPool<TorpedoBulletView>
{
  internal static TorpedoPool Instance;

  internal override void Start()
  { 
    base.Start();
    Instance = this;
  }
}
