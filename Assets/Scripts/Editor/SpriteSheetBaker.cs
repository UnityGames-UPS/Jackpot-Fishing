using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

// Packs a folder of same-sized frames (PNG/JPG) into equal-cell sprite sheets and slices them.
// Right-click a frame folder in the Project window → Bake Sprite Sheet.
//   Trim to content:  crops every frame to the union of their visible pixels (smaller sheets,
//                     but the sprite aspect changes, so re-check RectTransform / FishData.spriteSize).
//   Keep frame size:  keeps the original frame size (only rounded up to a multiple of 4).
// Output: <parent>/<Folder>_<Mode>_Sheet_<n>.png next to the folder (Mode = Trim or Full, so both
// bakes can sit side by side for comparison), sliced into <Folder>_<Mode>_000, _001, ...
// Cells are multiples of 4 (DXT/ASTC compressible) and frame 0 is top-left, so the Sprite Editor's
// "Grid By Cell Size" with the logged cell size gives the same slices. The pivot is the original
// frame's centre. Re-baking keeps sprite IDs by name, so existing references survive.
// The source frames are not touched; delete them once nothing references them.
internal static class SpriteSheetBaker
{
  private const string MenuRoot = "Assets/Bake Sprite Sheet/";
  private const int MaxSheetSize = 2048;   // fits WebGL / mobile limits; bigger animations split over several sheets
  private const byte AlphaThreshold = 8;   // pixels at or below this alpha count as empty when trimming
  private const int TrimPadding = 2;       // transparent border kept around trimmed content (avoids bleeding)
  private static readonly string[] FrameExtensions = { ".png", ".jpg", ".jpeg" };

  [MenuItem(MenuRoot + "Trim to content")]
  private static void BakeTrimmed() => BakeSelection(trim: true);

  [MenuItem(MenuRoot + "Keep frame size")]
  private static void BakeFullFrame() => BakeSelection(trim: false);

  [MenuItem(MenuRoot + "Trim to content", true)]
  [MenuItem(MenuRoot + "Keep frame size", true)]
  private static bool ValidateSelection() => SelectedFolders().Any();

  private static IEnumerable<string> SelectedFolders() =>
    Selection.GetFiltered<DefaultAsset>(SelectionMode.Assets)
      .Select(AssetDatabase.GetAssetPath)
      .Where(AssetDatabase.IsValidFolder);

  private static void BakeSelection(bool trim)
  {
    var folders = SelectedFolders().ToList();
    try
    {
      for (int i = 0; i < folders.Count; i++)
      {
        EditorUtility.DisplayProgressBar("Bake Sprite Sheet", folders[i], (float)i / folders.Count);
        try { BakeFolder(folders[i], trim); }
        catch (Exception e) { Debug.LogError($"[SpriteSheetBaker] {folders[i]}: {e.Message}\n{e}"); }
      }
    }
    finally
    {
      EditorUtility.ClearProgressBar();
      AssetDatabase.Refresh();
    }
  }

  private static void BakeFolder(string folder, bool trim)
  {
    string folderName = Path.GetFileName(folder);
    string baseName = $"{folderName}_{(trim ? "Trim" : "Full")}"; // separate files per mode
    var frames = Directory.GetFiles(folder)
      .Where(p => FrameExtensions.Contains(Path.GetExtension(p).ToLowerInvariant()))
      .OrderBy(p => p, NaturalComparer.Instance)
      .ToList();
    if (frames.Count == 0)
      throw new Exception("no PNG/JPG frames in this folder (sub-folders are not included)");

    // Pass 1: frame size and union bounds of visible pixels (Texture2D space: origin bottom-left).
    int frameW = -1, frameH = -1;
    int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
    foreach (var path in frames)
    {
      var tex = LoadFrame(path);
      try
      {
        if (frameW < 0) { frameW = tex.width; frameH = tex.height; }
        else if (tex.width != frameW || tex.height != frameH)
          throw new Exception($"{Path.GetFileName(path)} is {tex.width}x{tex.height}, expected {frameW}x{frameH}. All frames must be the same size.");

        if (!trim) continue;
        var px = tex.GetPixels32();
        for (int y = 0; y < frameH; y++)
        {
          int row = y * frameW;
          for (int x = 0; x < frameW; x++)
          {
            if (px[row + x].a <= AlphaThreshold) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
          }
        }
      }
      finally { UnityEngine.Object.DestroyImmediate(tex); }
    }

    // Cell rect in source-frame coordinates (may extend past the frame; that area stays transparent).
    int cellX, cellY, cellW, cellH;
    if (trim && maxX >= 0)
    {
      cellX = minX - TrimPadding;
      cellY = minY - TrimPadding;
      cellW = maxX - minX + 1 + TrimPadding * 2;
      cellH = maxY - minY + 1 + TrimPadding * 2;
    }
    else
    {
      cellX = 0; cellY = 0; cellW = frameW; cellH = frameH;
    }
    // Round up to multiples of 4, growing evenly on both sides so the content stays centred.
    int growW = RoundUp4(cellW) - cellW, growH = RoundUp4(cellH) - cellH;
    cellX -= growW / 2; cellW += growW;
    cellY -= growH / 2; cellH += growH;

    if (cellW > MaxSheetSize || cellH > MaxSheetSize)
      throw new Exception($"cell {cellW}x{cellH} is larger than the {MaxSheetSize} sheet limit; scale the source frames down first.");

    // The original frame centre, expressed in the cell (normalized), so the art doesn't shift.
    var pivot = new Vector2((frameW * 0.5f - cellX) / cellW, (frameH * 0.5f - cellY) / cellH);

    int colsMax = MaxSheetSize / cellW, rowsMax = MaxSheetSize / cellH;
    int perSheet = colsMax * rowsMax;
    int sheetCount = Mathf.CeilToInt(frames.Count / (float)perSheet);
    int perSheetEven = Mathf.CeilToInt(frames.Count / (float)sheetCount); // spread frames evenly over sheets

    string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
    var written = new List<string>();
    for (int s = 0; s < sheetCount; s++)
    {
      int first = s * perSheetEven;
      int count = Mathf.Min(perSheetEven, frames.Count - first);
      var (cols, rows) = BestGrid(count, cellW, cellH, colsMax, rowsMax);
      int sheetW = cols * cellW, sheetH = rows * cellH;

      var sheetPx = new Color32[sheetW * sheetH]; // starts fully transparent
      var rects = new List<(string name, Rect rect)>();
      for (int i = 0; i < count; i++)
      {
        int frameIndex = first + i;
        int col = i % cols, row = i / cols;
        int dstX = col * cellW;
        int dstY = sheetH - (row + 1) * cellH; // row 0 at the top
        var tex = LoadFrame(frames[frameIndex]);
        try { Blit(tex.GetPixels32(), frameW, frameH, cellX, cellY, sheetPx, sheetW, dstX, dstY, cellW, cellH); }
        finally { UnityEngine.Object.DestroyImmediate(tex); }
        rects.Add(($"{baseName}_{frameIndex:000}", new Rect(dstX, dstY, cellW, cellH)));
      }

      var sheet = new Texture2D(sheetW, sheetH, TextureFormat.RGBA32, false);
      sheet.SetPixels32(sheetPx);
      sheet.Apply();
      string sheetPath = $"{parent}/{baseName}_Sheet_{s}.png";
      File.WriteAllBytes(sheetPath, sheet.EncodeToPNG());
      UnityEngine.Object.DestroyImmediate(sheet);

      AssetDatabase.ImportAsset(sheetPath, ImportAssetOptions.ForceUpdate);
      ConfigureAndSlice(sheetPath, rects, pivot, Mathf.Max(sheetW, sheetH));
      written.Add($"{sheetPath} ({sheetW}x{sheetH}, {count} frames)");
    }

    // Remove sheets left over from an earlier bake that needed more sheets.
    for (int s = sheetCount; AssetDatabase.LoadMainAssetAtPath($"{parent}/{baseName}_Sheet_{s}.png") != null; s++)
      AssetDatabase.DeleteAsset($"{parent}/{baseName}_Sheet_{s}.png");

    Debug.Log($"[SpriteSheetBaker] {folder}: {frames.Count} frames of {frameW}x{frameH} → cell {cellW}x{cellH} " +
              $"(Sprite Editor: Grid By Cell Size {cellW}x{cellH}), pivot ({pivot.x:0.###}, {pivot.y:0.###})\n  " +
              string.Join("\n  ", written));
  }

  private static (int cols, int rows) BestGrid(int count, int cellW, int cellH, int colsMax, int rowsMax)
  {
    (int cols, int rows) best = (colsMax, Mathf.CeilToInt(count / (float)colsMax));
    long bestArea = long.MaxValue;
    int bestSide = int.MaxValue;
    for (int c = 1; c <= Mathf.Min(colsMax, count); c++)
    {
      int r = Mathf.CeilToInt(count / (float)c);
      if (r > rowsMax) continue;
      long area = (long)c * cellW * r * cellH;
      int side = Mathf.Max(c * cellW, r * cellH);
      if (area < bestArea || (area == bestArea && side < bestSide))
      {
        best = (c, r); bestArea = area; bestSide = side;
      }
    }
    return best;
  }

  // Copies the cell rect (srcX, srcY, w, h) of a frame into the sheet at (dstX, dstY); outside the frame stays clear.
  private static void Blit(Color32[] src, int srcW, int srcH, int srcX, int srcY,
                           Color32[] dst, int dstW, int dstX, int dstY, int w, int h)
  {
    for (int y = 0; y < h; y++)
    {
      int sy = srcY + y;
      if (sy < 0 || sy >= srcH) continue;
      int sRow = sy * srcW, dRow = (dstY + y) * dstW + dstX;
      for (int x = 0; x < w; x++)
      {
        int sx = srcX + x;
        if (sx < 0 || sx >= srcW) continue;
        dst[dRow + x] = src[sRow + sx];
      }
    }
  }

  private static void ConfigureAndSlice(string sheetPath, List<(string name, Rect rect)> rects, Vector2 pivot, int largestSide)
  {
    var importer = (TextureImporter)AssetImporter.GetAtPath(sheetPath);
    importer.textureType = TextureImporterType.Sprite;
    importer.spriteImportMode = SpriteImportMode.Multiple;
    importer.mipmapEnabled = false;
    importer.alphaIsTransparency = true;
    importer.isReadable = false;
    importer.textureCompression = TextureImporterCompression.Compressed;
    importer.maxTextureSize = Mathf.Max(2048, Mathf.NextPowerOfTwo(largestSide)); // never downscale on import

    var factory = new SpriteDataProviderFactories();
    factory.Init();
    var provider = factory.GetSpriteEditorDataProviderFromObject(importer);
    provider.InitSpriteEditorDataProvider();

    // Keep existing sprite IDs by name so references from an earlier bake don't break.
    var oldIds = provider.GetSpriteRects().ToDictionary(r => r.name, r => r.spriteID);
    var spriteRects = rects.Select(r => new SpriteRect
    {
      name = r.name,
      rect = r.rect,
      alignment = SpriteAlignment.Custom,
      pivot = pivot,
      border = Vector4.zero,
      spriteID = oldIds.TryGetValue(r.name, out var id) ? id : GUID.Generate(),
    }).ToArray();
    provider.SetSpriteRects(spriteRects);

    var nameIds = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
    nameIds?.SetNameFileIdPairs(spriteRects.Select(r => new SpriteNameFileIdPair(r.name, r.spriteID)));

    provider.Apply();
    importer.SaveAndReimport();
  }

  private static Texture2D LoadFrame(string path)
  {
    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    if (!tex.LoadImage(File.ReadAllBytes(path)))
    {
      UnityEngine.Object.DestroyImmediate(tex);
      throw new Exception($"could not read {path}");
    }
    return tex;
  }

  private static int RoundUp4(int v) => (v + 3) & ~3;

  // "frame_2" before "frame_10".
  private sealed class NaturalComparer : IComparer<string>
  {
    internal static readonly NaturalComparer Instance = new NaturalComparer();
    private static readonly Regex Chunks = new Regex(@"\d+|\D+");

    public int Compare(string a, string b)
    {
      var ca = Chunks.Matches(Path.GetFileNameWithoutExtension(a));
      var cb = Chunks.Matches(Path.GetFileNameWithoutExtension(b));
      for (int i = 0; i < Mathf.Min(ca.Count, cb.Count); i++)
      {
        string x = ca[i].Value, y = cb[i].Value;
        int cmp = char.IsDigit(x[0]) && char.IsDigit(y[0])
          ? long.Parse(x).CompareTo(long.Parse(y))
          : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        if (cmp != 0) return cmp;
      }
      return ca.Count.CompareTo(cb.Count);
    }
  }
}
