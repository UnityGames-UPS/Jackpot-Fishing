using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Pool for HitMarker.
internal class HitMarkerPool : GenericObjectPool<HitMarker>
{
  internal static HitMarkerPool Instance;
  internal override void Start()
  {
    base.Start();
    Instance = this;
  }
}
