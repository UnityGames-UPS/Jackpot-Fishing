using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// One fish card in the auto fishing panel (scene objects under AutoShootPanel/FishViews; the
// fish art is a plain Image or a SkeletonGraphic). Set variant per card. Its payout comes from
// init (gameData.fishes).
internal class AutoFishView : MonoBehaviour
{
  [Header("Fish")]
  [Tooltip("Server fish type this card selects, e.g. king_squid.")]
  [SerializeField] private string variant;

  [Header("Visuals")]
  [Tooltip("Button that toggles this card.")]
  [SerializeField] private Button button;
  [Tooltip("Check mark, shown while selected.")]
  [SerializeField] private GameObject checkImg;
  [Tooltip("Yellow border, shown while selected.")]
  [SerializeField] private GameObject yellowBorderImg;
  [Tooltip("Shows the payout from init, e.g. 30 or 20 - 150.")]
  [SerializeField] private TMP_Text amountText;

  internal string Variant => variant;
  internal bool Selected { get; private set; }

  void OnValidate()
  {
    if (button == null)
      button = GetComponentInChildren<Button>(true);
  }

  internal void Bind(Action<AutoFishView> onClick)
  {
    if (button == null)
      return;
    button.onClick.RemoveAllListeners();
    button.onClick.AddListener(() => onClick?.Invoke(this));
  }

  internal void SetSelected(bool selected)
  {
    Selected = selected;
    if (checkImg) checkImg.SetActive(selected);
    if (yellowBorderImg) yellowBorderImg.SetActive(selected);
  }

  internal void SetPayout(float min, float max)
  {
    if (amountText == null)
      return;
    amountText.text = Mathf.Approximately(min, max) ? $"{min:0.##}" : $"{min:0.##} - {max:0.##}";
  }
}
