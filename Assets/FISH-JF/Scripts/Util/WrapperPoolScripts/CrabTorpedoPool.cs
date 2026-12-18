using UnityEngine;

internal class CrabTorpedoPool : GenericObjectPool<CrabTorpedoBulletView>
{
  internal static CrabTorpedoPool Instance;

  internal override void Start()
  {
    base.Start();
    Instance = this;
  }
}
