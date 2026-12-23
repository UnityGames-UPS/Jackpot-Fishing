using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

// Every game sound, one child AudioSource per clip, played by id (Sfx); only our own actions make sound.
// Mute: both focus sources call SetMuteAll, the sound button SetUserMute; the .mute flag only, never Pause().
internal class AudioController : MonoBehaviour
{
  internal static AudioController Instance;

  [Header("Music")]
  [Tooltip("Background music (BgAudio). Restarts on every game:init and loops.")]
  [SerializeField] private AudioSource background;

  [Header("UI")]
  [Tooltip("Every button tap (ButtonAudio).")]
  [SerializeField] private AudioSource buttonClick;
  [Tooltip("Buttons that make no click sound: full-screen tap catchers (wheel tap, backdrops).")]
  [SerializeField] private Button[] silentButtons;

  [Header("Guns")]
  [Tooltip("Each normal shot (NormalBulletShoot).")]
  [SerializeField] private AudioSource normalFire;
  [Tooltip("Torpedo launch (TorpedoBlast).")]
  [SerializeField] private AudioSource torpedoLaunch;
  [Tooltip("Torpedo and crab torpedo impact (BlastAudio2).")]
  [SerializeField] private AudioSource torpedoImpact;
  [Tooltip("Laser beam turns on (LaserStart).")]
  [SerializeField] private AudioSource laserStart;
  [Tooltip("Laser beam hum, looped; each thunder shark chain loops its own copy (LazerLoopAudio).")]
  [SerializeField] private AudioSource laserLoop;
  [Tooltip("Refund text (BoingSoundEffect).")]
  [SerializeField] private AudioSource refund;

  [Header("Wins")]
  [Tooltip("Gun win text, once the coins land (CoinAudio).")]
  [SerializeField] private AudioSource coinLand;
  [Tooltip("Smallest star coin set (SmallWin).")]
  [SerializeField] private AudioSource winSmall;
  [Tooltip("Middle star coin set (WinAudio3).")]
  [SerializeField] private AudioSource winMedium;
  [Tooltip("Big star coin set (BigWin).")]
  [SerializeField] private AudioSource winBig;
  [Tooltip("Special fish payout (WinAudio5).")]
  [SerializeField] private AudioSource winSpecial;
  [Tooltip("Immortal fish payout (WinAudio4).")]
  [SerializeField] private AudioSource winImmortal;
  [Tooltip("Jackpot fish or dragon dies, and our jackpot wheel stops on its slot (LongWinAudio).")]
  [FormerlySerializedAs("wheelWin")]
  [SerializeField] private AudioSource winJackpot;

  [Header("Effect fish")]
  [Tooltip("Torpedo crab launches a torpedo (CrabTorpedoStart).")]
  [SerializeField] private AudioSource crabTorpedoLaunch;
  [Tooltip("Torpedo crab win (WinAudio2).")]
  [SerializeField] private AudioSource crabWin;
  [Tooltip("Sea anemone whirlpool, one loop per whirlpool while it spins (UnderWaterSFX).")]
  [SerializeField] private AudioSource whirlpoolLoop;
  [Tooltip("Sea anemone win (BigWinAndWaterSoundEffect).")]
  [SerializeField] private AudioSource whirlpoolWin;
  [Tooltip("Thunder shark chain, one loop per chained fish (ElectricSFX).")]
  [SerializeField] private AudioSource electricLoop;
  [Tooltip("Thunder shark win (WinAudioElectric).")]
  [SerializeField] private AudioSource electricWin;

  [Header("Features")]
  [Tooltip("Our electric cannon discharge (ElectricCanonDischarge).")]
  [SerializeField] private AudioSource cannonDischarge;
  [Tooltip("Room freeze begins, anyone's (FrozenStart).")]
  [SerializeField] private AudioSource freezeStart;
  [Tooltip("Fish tide wave (Wave).")]
  [SerializeField] private AudioSource fishTideWave;
  [Tooltip("Big win notification, anyone's (CongratulationsNotfi).")]
  [SerializeField] private AudioSource bigWinNotification;

  // Every source under this object (runtime copies included), for mute.
  private readonly List<AudioSource> sources = new();

  // Loops on the source itself (our laser beam), playing while any owner holds them.
  private readonly Dictionary<AudioSource, HashSet<object>> loopOwners = new();
  // Copies looping on their own (one electric crackle per chained fish), and spare copies per source.
  private readonly List<(AudioSource copy, AudioSource template, object owner)> loopCopies = new();
  private readonly Dictionary<AudioSource, Stack<AudioSource>> spareCopies = new();

  private readonly HashSet<Button> boundButtons = new();

  private bool userMuted;
  private bool isForceMuted;
  private bool preFocusUserMuted;
  private bool muted;

  private bool silenced; // hall switch loading: every sound stopped, none starts

  private AudioSource unknownSlot; // Slot's answer for an id it doesn't know

  private void Awake()
  {
    Instance = this;
    FillFromChildren();
    GetComponentsInChildren(true, sources);
  }

  private void OnValidate() => FillFromChildren();

  // After every Awake, so the seat rigs GunManager prewarms are covered too.
  private void Start()
  {
    foreach (var button in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
      BindButton(button);
  }

  private void OnApplicationFocus(bool focus)
  {
    SetMuteAll(!focus);
  }

  private void OnDestroy()
  {
    if (Instance == this)
      Instance = null;
  }

  #region Mute
  // Focus-driven. Guarded so a duplicate call from the other focus source can't clobber the restore state.
  internal void SetMuteAll(bool forceMute)
  {
    if (forceMute == isForceMuted) return;
    isForceMuted = forceMute;

    if (forceMute)
    {
      preFocusUserMuted = userMuted;
      ApplyMute(true);
    }
    else
    {
      ApplyMute(preFocusUserMuted);
    }
  }

  // User-toggle-driven. An explicit tap proves the game has focus, so it clears any stale
  // forced mute and always wins immediately.
  internal void SetUserMute(bool mute)
  {
    userMuted = mute;
    isForceMuted = false;
    ApplyMute(mute);
  }

  private void ApplyMute(bool mute)
  {
    muted = mute;
    foreach (var source in sources)
    {
      if (source != null)
        source.mute = mute;
    }
  }
  #endregion

  #region Playback
  // One-shot, always played to the end: repeats overlap (gun fire every 250 ms on a 1.2 s clip) and
  // nothing stops a one-shot source, since Stop would cut every copy still playing on it.
  internal void Play(Sfx sfx)
  {
    if (silenced)
      return;
    AudioSource source = Slot(sfx);
    if (source != null && source.clip != null && source.isActiveAndEnabled)
      source.PlayOneShot(source.clip);
  }

  internal void RestartBackground()
  {
    if (silenced || background == null || background.clip == null)
      return;
    background.loop = true;
    background.Stop();
    background.Play();
  }

  // owner: who holds the loop; it plays while anyone does.
  internal void StartLoop(Sfx sfx, object owner)
  {
    AudioSource source = Slot(sfx);
    if (silenced || source == null || source.clip == null || owner == null || !source.isActiveAndEnabled)
      return;

    if (!loopOwners.TryGetValue(source, out var owners))
      loopOwners[source] = owners = new HashSet<object>();
    owners.Add(owner);
    if (!source.isPlaying)
    {
      source.loop = true;
      source.Play();
    }
  }

  internal void StopLoop(Sfx sfx, object owner)
  {
    AudioSource source = Slot(sfx);
    if (source == null || owner == null || !loopOwners.TryGetValue(source, out var owners))
      return;
    if (owners.Remove(owner) && owners.Count == 0)
      source.Stop();
  }

  // A copy of the sound looping on its own, so several can play at once and none cuts another (one
  // per whirlpool, chain or chained fish). Ends with StopLoops(owner).
  internal void StartLoopCopy(Sfx sfx, object owner)
  {
    AudioSource template = Slot(sfx);
    if (silenced || template == null || template.clip == null || owner == null || !template.isActiveAndEnabled)
      return;

    AudioSource copy = TakeCopy(template);
    copy.loop = true;
    copy.Play();
    loopCopies.Add((copy, template, owner));
  }

  // Everything owner holds: its share of shared loops and its loop copies.
  internal void StopLoops(object owner)
  {
    if (owner == null)
      return;

    foreach (var pair in loopOwners)
    {
      if (pair.Value.Remove(owner) && pair.Value.Count == 0)
        pair.Key.Stop();
    }

    for (int i = loopCopies.Count - 1; i >= 0; i--)
    {
      var entry = loopCopies[i];
      if (entry.owner != owner)
        continue;
      loopCopies.RemoveAt(i);
      if (entry.copy == null)
        continue;
      entry.copy.Stop();
      spareCopies[entry.template].Push(entry.copy);
    }
  }

  // Hall switch: everything from the old room stops (music too) and nothing plays behind the loading cover.
  internal void BeginHallSwitch()
  {
    silenced = true;
    foreach (var owners in loopOwners.Values)
      owners.Clear();
    foreach (var entry in loopCopies)
    {
      if (entry.copy != null)
        spareCopies[entry.template].Push(entry.copy);
    }
    loopCopies.Clear();
    foreach (var source in sources)
    {
      if (source != null)
        source.Stop();
    }
  }

  // The loading cover is gone (switched, failed or timed out): the music starts over, the rest plays as it comes.
  internal void EndHallSwitch()
  {
    silenced = false;
    RestartBackground();
  }

  private AudioSource TakeCopy(AudioSource template)
  {
    if (!spareCopies.TryGetValue(template, out var spare))
      spareCopies[template] = spare = new Stack<AudioSource>();
    if (spare.Count > 0)
      return spare.Pop();

    AudioSource copy = Instantiate(template, template.transform.parent);
    copy.name = template.name + " (copy)";
    copy.playOnAwake = false;
    copy.mute = muted;
    sources.Add(copy);
    return copy;
  }
  #endregion

  #region Buttons
  // For buttons cloned after Start (extra seat rigs). A button already bound is skipped.
  internal void BindButtons(GameObject root)
  {
    if (root == null)
      return;
    foreach (var button in root.GetComponentsInChildren<Button>(true))
      BindButton(button);
  }

  private void BindButton(Button button)
  {
    if (button == null || !boundButtons.Add(button))
      return;
    if (silentButtons != null && Array.IndexOf(silentButtons, button) >= 0)
      return;
    button.onClick.AddListener(() => Play(Sfx.ButtonClick));
  }
  #endregion

  #region Slots
  // The field each id plays from.
  private ref AudioSource Slot(Sfx sfx)
  {
    switch (sfx)
    {
      case Sfx.Background: return ref background;
      case Sfx.ButtonClick: return ref buttonClick;
      case Sfx.NormalFire: return ref normalFire;
      case Sfx.TorpedoLaunch: return ref torpedoLaunch;
      case Sfx.TorpedoImpact: return ref torpedoImpact;
      case Sfx.LaserStart: return ref laserStart;
      case Sfx.LaserLoop: return ref laserLoop;
      case Sfx.Refund: return ref refund;
      case Sfx.CoinLand: return ref coinLand;
      case Sfx.WinSmall: return ref winSmall;
      case Sfx.WinMedium: return ref winMedium;
      case Sfx.WinBig: return ref winBig;
      case Sfx.WinSpecial: return ref winSpecial;
      case Sfx.WinImmortal: return ref winImmortal;
      case Sfx.WinJackpot: return ref winJackpot;
      case Sfx.CrabTorpedoLaunch: return ref crabTorpedoLaunch;
      case Sfx.CrabWin: return ref crabWin;
      case Sfx.WhirlpoolLoop: return ref whirlpoolLoop;
      case Sfx.WhirlpoolWin: return ref whirlpoolWin;
      case Sfx.ElectricLoop: return ref electricLoop;
      case Sfx.ElectricWin: return ref electricWin;
      case Sfx.CannonDischarge: return ref cannonDischarge;
      case Sfx.FreezeStart: return ref freezeStart;
      case Sfx.FishTideWave: return ref fishTideWave;
      case Sfx.BigWinNotification: return ref bigWinNotification;
      default:
        unknownSlot = null;
        return ref unknownSlot;
    }
  }

  // The clip each id is meant to play, to fill empty fields from the children.
  private static string ClipName(Sfx sfx) => sfx switch
  {
    Sfx.Background => "BgAudio",
    Sfx.ButtonClick => "ButtonAudio",
    Sfx.NormalFire => "NormalBulletShoot",
    Sfx.TorpedoLaunch => "TorpedoBlast",
    Sfx.TorpedoImpact => "BlastAudio2",
    Sfx.LaserStart => "LaserStart",
    Sfx.LaserLoop => "LazerLoopAudio",
    Sfx.Refund => "BoingSoundEffect",
    Sfx.CoinLand => "CoinAudio",
    Sfx.WinSmall => "SmallWin",
    Sfx.WinMedium => "WinAudio3",
    Sfx.WinBig => "BigWin",
    Sfx.WinSpecial => "WinAudio5",
    Sfx.WinImmortal => "WinAudio4",
    Sfx.WinJackpot => "LongWinAudio",
    Sfx.CrabTorpedoLaunch => "CrabTorpedoStart",
    Sfx.CrabWin => "WinAudio2",
    Sfx.WhirlpoolLoop => "UnderWaterSFX",
    Sfx.WhirlpoolWin => "BigWinAndWaterSoundEffect",
    Sfx.ElectricLoop => "ElectricSFX",
    Sfx.ElectricWin => "WinAudioElectric",
    Sfx.CannonDischarge => "ElectricCanonDischarge",
    Sfx.FreezeStart => "FrozenStart",
    Sfx.FishTideWave => "Wave",
    Sfx.BigWinNotification => "CongratulationsNotfi",
    _ => null,
  };

  // An empty field takes the child source that holds its clip, so only the clips need setting up.
  private void FillFromChildren()
  {
    var children = GetComponentsInChildren<AudioSource>(true);
    foreach (Sfx sfx in Enum.GetValues(typeof(Sfx)))
    {
      ref AudioSource slot = ref Slot(sfx);
      if (slot != null)
        continue;
      string clip = ClipName(sfx);
      foreach (var child in children)
      {
        if (child.clip != null && child.clip.name == clip)
        {
          slot = child;
          break;
        }
      }
    }
  }
  #endregion
}

internal enum Sfx
{
  Background,
  ButtonClick,
  NormalFire,
  TorpedoLaunch,
  TorpedoImpact,
  LaserStart,
  LaserLoop,
  Refund,
  CoinLand,
  WinSmall,
  WinMedium,
  WinBig,
  WinSpecial,
  WinImmortal,
  WinJackpot,
  CrabTorpedoLaunch,
  CrabWin,
  WhirlpoolLoop,
  WhirlpoolWin,
  ElectricLoop,
  ElectricWin,
  CannonDischarge,
  FreezeStart,
  FishTideWave,
  BigWinNotification,
}
