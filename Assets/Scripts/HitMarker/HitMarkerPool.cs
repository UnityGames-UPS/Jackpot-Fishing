using System.Collections;
using System.Collections.Generic;
using UnityEngine;

internal class HitMarkerPool : GenericObjectPool<HitMarker>
{
  internal static HitMarkerPool Instance;
  internal override void Start()
  {
    base.Start();
    Instance = this;
  }
}
