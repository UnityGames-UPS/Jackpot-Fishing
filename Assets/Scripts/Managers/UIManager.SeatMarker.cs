using UnityEngine;
using UnityEngine.UI;

// "Your seat" marker: on every join the local rig shows a looping halo, a bobbing arrow and a
// "Your Location" label (SeatRig.ShowSeatMarker). The first playfield press (InputManagerView) or a
// click on one of the dismiss buttons (the right panel, plus the local rig's bet +/- added in
// BindGunPanel) hides it. The left panel, jackpot and hall switcher buttons leave it up.
public partial class UIManager
{
  [Header("Your Seat Marker")]
  [Tooltip("Right-panel buttons that hide the seat marker when clicked (target lock, torpedo, freeze, auto fish, ...).")]
  [SerializeField] private Button[] seatMarkerDismissButtons;

  private SeatRig markedRig;
  private bool seatMarkerButtonsBound;

  internal void ShowSeatMarker(SeatRig rig)
  {
    BindSeatMarkerDismissButtons();
    if (markedRig != null && markedRig != rig)
      markedRig.HideSeatMarker();
    markedRig = rig;
    rig?.ShowSeatMarker();
  }

  internal void HideSeatMarker()
  {
    if (markedRig == null)
      return;
    markedRig.HideSeatMarker();
    markedRig = null;
  }

  // Adds to the buttons' own listeners. Bound on the first show (game:init), after every Start has
  // run, because some owners (e.g. AutoFishManager) RemoveAllListeners on their buttons in Start.
  private void BindSeatMarkerDismissButtons()
  {
    if (seatMarkerButtonsBound || seatMarkerDismissButtons == null)
      return;
    seatMarkerButtonsBound = true;
    foreach (var button in seatMarkerDismissButtons)
    {
      if (button)
        button.onClick.AddListener(HideSeatMarker);
    }
  }
}
