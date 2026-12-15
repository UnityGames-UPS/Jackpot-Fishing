using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

// Draws a TMP text with a custom digit sprite asset (Fonts/Custom/text_1, text_4, text_5 ...).
// Add it next to a TMP_Text and pick the sprite asset. Code keeps setting label.text as plain text
// ("1,234.56", "x10"): this hooks TMP's text preprocessor and swaps every character the sprite
// asset has (matched by its unicode) for a <sprite index=N> tag. Characters the asset lacks stay
// font text, and rich-text tags pass through untouched. label.text still returns the plain text.
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
internal class SpriteFontText : MonoBehaviour, ITextPreprocessor
{
  [Header("Sprite font")]
  [Tooltip("The text this draws. Filled from this object when empty.")]
  [SerializeField] private TMP_Text label;
  [Tooltip("Digit sprite asset whose characters replace the text's characters (e.g. text_1).")]
  [SerializeField] private TMP_SpriteAsset spriteAsset;
  [Tooltip("Tint the sprites with the text's vertex color. Off keeps the art's own colors.")]
  [SerializeField] private bool tint;

  private readonly Dictionary<char, int> indexByChar = new Dictionary<char, int>();
  private readonly StringBuilder builder = new StringBuilder(128);
  private readonly HashSet<char> warnedMissing = new HashSet<char>();
  private string lastSource;
  private string lastResult;

  private void OnEnable()
  {
    if (!label) label = GetComponent<TMP_Text>();
    Apply();
  }

  private void OnDisable()
  {
    if (label && ReferenceEquals(label.textPreprocessor, this))
    {
      label.textPreprocessor = null;
      label.havePropertiesChanged = true;
    }
  }

  private void OnValidate()
  {
    if (!label) label = GetComponent<TMP_Text>();
    if (isActiveAndEnabled) Apply();
  }

  // Swap the sprite asset at runtime (e.g. a different digit style per state).
  internal void SetSpriteAsset(TMP_SpriteAsset asset)
  {
    if (spriteAsset == asset) return;
    spriteAsset = asset;
    Apply();
  }

  private void Apply()
  {
    BuildLookup();
    if (!label) return;

    label.spriteAsset = spriteAsset;
    label.textPreprocessor = spriteAsset ? this : null;
    // TMP only re-parses the text (and so re-runs the preprocessor) when its properties change.
    label.havePropertiesChanged = true;
  }

  private void BuildLookup()
  {
    indexByChar.Clear();
    warnedMissing.Clear();
    lastSource = null;
    lastResult = null;
    if (!spriteAsset) return;

    List<TMP_SpriteCharacter> table = spriteAsset.spriteCharacterTable;
    for (int i = 0; i < table.Count; i++)
    {
      uint unicode = table[i].unicode;
      // Only BMP characters map to one C# char; 0 / 0xFFFE mean "no unicode set" in TMP.
      if (unicode == 0 || unicode >= 0xFFFE) continue;
      char c = (char)unicode;
      if (!indexByChar.ContainsKey(c)) indexByChar.Add(c, i);
    }
  }

  public string PreprocessText(string text)
  {
    if (string.IsNullOrEmpty(text) || indexByChar.Count == 0) return text;
    // Balance and bet texts are set often with the same value: reuse the last result.
    if (text == lastSource) return lastResult;

    builder.Clear();
    for (int i = 0; i < text.Length; i++)
    {
      char c = text[i];

      // Pass rich-text tags through as they are.
      if (c == '<')
      {
        int close = text.IndexOf('>', i + 1);
        if (close > i)
        {
          builder.Append(text, i, close - i + 1);
          i = close;
          continue;
        }
      }

      if (TryGetIndex(c, out int index))
      {
        builder.Append("<sprite index=").Append(index);
        if (tint) builder.Append(" tint=1");
        builder.Append('>');
      }
      else
      {
        builder.Append(c);
        if (!char.IsWhiteSpace(c) && warnedMissing.Add(c))
          GameLog.Warn(LogCategory.UI, $"SpriteFontText '{name}': '{c}' is not in {spriteAsset.name}, drawn with the font.");
      }
    }

    lastSource = text;
    lastResult = builder.ToString();
    return lastResult;
  }

  private bool TryGetIndex(char c, out int index)
  {
    if (indexByChar.TryGetValue(c, out index)) return true;
    // Some assets only have one case of a letter (text_4 / text_5 have 'x' but no 'X').
    char other = char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
    return other != c && indexByChar.TryGetValue(other, out index);
  }
}
