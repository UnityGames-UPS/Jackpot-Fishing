using UnityEngine;
using Newtonsoft.Json.Linq;

// Fish spawns, despawns, fish clear and the formation alert.
internal partial class SocketIOManager
{
  private void OnFishSpawned(JObject payload)
  {
    JToken fish = payload["fish"];
    if (fish is JArray list)
    {
      foreach (var entry in list)
        FishManager.Instance.SpawnFromServer(entry.ToObject<SpawnedFish>(), true);
    }
    else if (fish is JObject single)
    {
      FishManager.Instance.SpawnFromServer(single.ToObject<SpawnedFish>(), true);
    }
  }

  private void OnFishDespawned(JObject payload)
  {
    var despawn = payload.ToObject<FishDespawnedPayload>();
    if (despawn?.fishIds == null)
      return;

    foreach (var id in despawn.fishIds)
      FishManager.Instance.RemoveFish(id, despawn.reason);
  }

  // Fish tide incoming: the listed fish are already removed server-side and rush off their paths.
  private void OnFishClear(JObject payload)
  {
    var clear = payload.ToObject<FishClearPayload>();
    if (clear == null)
      return;

    FishManager.Instance.ClearFish(clear.fishIds, clear.exitMs ?? 0, clear.reason);
  }

  private void OnFormationAlert(JObject payload)
  {
    var alert = payload.ToObject<FormationAlertPayload>();
    double ms = alert?.startInMs ?? 0;
    GameLog.Info(LogCategory.Fish, WithJson(
      $"Formation alert: {alert?.message} (overlay {(ms > 0 ? "startInMs " + ms.ToString("0") : "Inspector duration")})", inboundJson));
    // The tide overlay (dim, banner, wave) over startInMs (0 = its Inspector duration); the formation's fish arrive after it.
    FishTideManager.Instance?.Play((float)(ms / 1000.0));
    FishTideManager.Instance?.OnFormationAlert(); // holds shots if the keyframes didn't already
  }
}
