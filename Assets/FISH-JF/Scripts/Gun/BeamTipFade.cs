using UnityEngine;
using UnityEngine.UI;

// Cuts the laser strip to the beam's length and fades its end to transparent, so the tip has no hard
// edge under the impact. LazerGun adds it to the strip's Image (Simple type, one quad).
internal class BeamTipFade : BaseMeshEffect
{
  private float length;
  private float fadeLength;

  // length: from the strip's bottom edge to the aim point; fadeLength: centered on that point.
  internal void SetTip(float newLength, float newFadeLength)
  {
    if (newLength == length && newFadeLength == fadeLength)
      return;

    length = newLength;
    fadeLength = newFadeLength;
    if (graphic != null)
      graphic.SetVerticesDirty();
  }

  public override void ModifyMesh(VertexHelper vh)
  {
    if (!IsActive() || vh.currentVertCount != 4)
      return;

    // Image's quad order: bottom left, top left, top right, bottom right.
    UIVertex bottomLeft = default, topLeft = default, topRight = default, bottomRight = default;
    vh.PopulateUIVertex(ref bottomLeft, 0);
    vh.PopulateUIVertex(ref topLeft, 1);
    vh.PopulateUIVertex(ref topRight, 2);
    vh.PopulateUIVertex(ref bottomRight, 3);

    float bottom = bottomLeft.position.y;
    float top = topLeft.position.y;
    if (top <= bottom)
      return;

    float halfFade = Mathf.Max(0f, fadeLength) * 0.5f;
    float fadeStart = Mathf.InverseLerp(bottom, top, bottom + length - halfFade);
    float fadeEnd = Mathf.InverseLerp(bottom, top, bottom + length + halfFade);

    vh.Clear();
    AddRow(vh, bottomLeft, topLeft, bottomRight, topRight, 0f, 1f);
    AddRow(vh, bottomLeft, topLeft, bottomRight, topRight, fadeStart, 1f);
    AddRow(vh, bottomLeft, topLeft, bottomRight, topRight, fadeEnd, 0f);
    AddQuad(vh, 0);
    AddQuad(vh, 2);
  }

  // One left and right vertex pair, t of the way up the strip.
  private static void AddRow(VertexHelper vh, in UIVertex bottomLeft, in UIVertex topLeft,
    in UIVertex bottomRight, in UIVertex topRight, float t, float alpha)
  {
    vh.AddVert(Between(bottomLeft, topLeft, t, alpha));
    vh.AddVert(Between(bottomRight, topRight, t, alpha));
  }

  // Joins the row starting at vertex `first` to the row above it.
  private static void AddQuad(VertexHelper vh, int first)
  {
    vh.AddTriangle(first, first + 2, first + 3);
    vh.AddTriangle(first + 3, first + 1, first);
  }

  private static UIVertex Between(in UIVertex from, in UIVertex to, float t, float alpha)
  {
    UIVertex vertex = from;
    vertex.position = Vector3.Lerp(from.position, to.position, t);
    vertex.uv0 = Vector4.Lerp(from.uv0, to.uv0, t);
    vertex.color.a = (byte)Mathf.RoundToInt(from.color.a * alpha);
    return vertex;
  }
}
