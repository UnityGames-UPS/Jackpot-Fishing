using UnityEngine;

// Maps between server space (Width x 1080 px, origin top-left, y down) and the scene.
// The playfield RectTransform (Parent1) is a Width x 1080 rect with a centered pivot, so one
// server pixel == one local unit. Its rotation (portrait) and canvas scaling are handled by
// TransformPoint, so nothing else needs to know about them.
// Width is the server's map width: OrientationChange sets it (its serialized playfieldWidth,
// then init's gameData.mapBounds.width when sent), 2040 by default. Both canvases fit
// Width x 1080 on screen, so the whole map is always visible.
internal static class Playfield
{
  internal const float DefaultWidth = 2040f;
  internal static float Width { get; private set; } = DefaultWidth;
  internal const float Height = 1080f;

  internal static void SetWidth(float width)
  {
    if (width > 0f)
      Width = width;
  }

  private static RectTransform space;

  internal static bool IsReady => space != null;
  internal static RectTransform Rect => space;

  // The playfield's turn on screen (−90° in portrait). Art placed by world position takes this,
  // not Quaternion.identity, or it shows sideways in portrait.
  internal static Quaternion Upright => space != null ? space.rotation : Quaternion.identity;

  internal static void Init(RectTransform playfieldRect)
  {
    space = playfieldRect;
  }

  internal static Vector2 ServerToLocal(Vector2 server) =>
    new Vector2(server.x - Width * 0.5f, Height * 0.5f - server.y);

  internal static Vector2 LocalToServer(Vector2 local) =>
    new Vector2(local.x + Width * 0.5f, Height * 0.5f - local.y);

  internal static Vector2 ServerDirToLocal(Vector2 dir) => new Vector2(dir.x, -dir.y);

  internal static Vector3 ServerToWorld(Vector2 server) =>
    space.TransformPoint(ServerToLocal(server));

  internal static Vector3 ServerDirToWorld(Vector2 dir) =>
    space.TransformDirection(ServerDirToLocal(dir));

  internal static Vector2 WorldToServer(Vector3 world) =>
    LocalToServer(space.InverseTransformPoint(world));

  internal static Vector2 WorldDirToServer(Vector3 worldDir)
  {
    Vector3 local = space.InverseTransformDirection(worldDir);
    return new Vector2(local.x, -local.y);
  }
}
