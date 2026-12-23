using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The jackpot wheel for our own wheel kills: ring intro, countdown, spin, stop on the server's slice,
// then the win popup. Only WheelInnerParts turns; slot angles are read in the wheel's own space.
internal class JackpotWheelManager : MonoBehaviour
{
  internal static JackpotWheelManager Instance;

  [Serializable]
  internal class WheelSlot
  {
    [Tooltip("The slot root (a 'Parts' child of WheelParts). Its other fields fill themselves from its children.")]
    public RectTransform part;
    [Tooltip("Multiplier text ('Text (TMP)').")]
    public TMP_Text label;
    [Tooltip("Jackpot tier image ('Image'). Only the special slots have one.")]
    public Image tierImage;
    [Tooltip("Word image over the tier image ('PrizeImage' on the red slot). Copied to special slots left empty.")]
    public Image tierTextImage;
    [Tooltip("Tier that always sits on this special slot when the wheel has it: speed, lucky or prize.")]
    public string homeTier;
    [NonSerialized] internal TierImageLayout tierImageLayout; // its scene layout, for tiers without a home slot
    [Tooltip("Inner highlight ('InnerBluePart'). Off until this slot wins.")]
    public RectTransform inner;
    [Tooltip("Border highlight ('BorderImage'). Off until this slot wins.")]
    public RectTransform border;
  }

  [Serializable]
  internal class TierSprite
  {
    [Tooltip("speed, lucky or prize.")]
    public string tierId;
    [Tooltip("Shown on a special slot holding this tier's jackpot.")]
    public Sprite sprite;
    [Tooltip("Word shown over the sprite on the slot's tier text image (e.g. \"Prize\"). Empty: none.")]
    public Sprite textSprite;
  }

  [Header("Wheel")]
  [Tooltip("The whole wheel ('Wheel'). Off by default; placed at our seat's screen edge.")]
  [SerializeField] private RectTransform wheelRoot;
  [Tooltip("The part that spins ('WheelInnerParts').")]
  [SerializeField] private RectTransform wheelSpinner;
  [Tooltip("Parent of the 9 slots ('WheelParts').")]
  [SerializeField] private RectTransform wheelParts;
  [Tooltip("The winning slot's pieces move here to pulse on top ('WheelAnimLayer').")]
  [SerializeField] private RectTransform winLayer;
  [Tooltip("The arrow that marks the winning slot ('StopperImg').")]
  [SerializeField] private RectTransform pointer;
  [Tooltip("Slots in WheelParts order. Fills itself from WheelParts' children when empty.")]
  [SerializeField] private WheelSlot[] slots;
  [Tooltip("Image per jackpot tier for the special slots.")]
  [SerializeField] private TierSprite[] tierSprites =
  {
    new() { tierId = MLFGJackpotTierIds.Speed },
    new() { tierId = MLFGJackpotTierIds.Lucky },
    new() { tierId = MLFGJackpotTierIds.Prize },
  };
  [Tooltip("Multiplier slot text. {0} = the multiplier.")]
  [SerializeField] private string multiplierFormat = "{0}X";

  [Header("Tap And Countdown")]
  [Tooltip("Full-screen tinted button ('JackpotWheelTapBtn'): first tap spins, then it only blocks clicks.")]
  [SerializeField] private Button tapCatcher;
  [Tooltip("'Click on the screen' image. Keeps its scene offset from the wheel.")]
  [SerializeField] private RectTransform tapPrompt;
  [Tooltip("Countdown text. Keeps its scene offset from the wheel.")]
  [SerializeField] private TMP_Text timerText;
  [Tooltip("For a left or right seat, the prompt and timer move this far toward the screen center (canvas units).")]
  [SerializeField] private float promptSideShiftX = 150f;
  [Tooltip("A wheel within this distance of the screen center counts as the middle seat: no shift.")]
  [SerializeField] private float promptCenterZone = 200f;
  [Tooltip("Seconds of countdown before the wheel spins by itself.")]
  [SerializeField] private float countdownSeconds = 5f;
  [Tooltip("The spin is sent at least this many seconds before the server's timeout.")]
  [SerializeField] private float timeoutMarginSeconds = 0.5f;

  [Header("Rainbow Ring")]
  [Tooltip("Pool for the rainbow ring (JackpotRainbowRingImage).")]
  [SerializeField] private JackpotRingPool ringPool;
  [Tooltip("Longest wait for the fish's death animation before the ring shows anyway (seconds).")]
  [SerializeField] private float maxDeathWaitSeconds = 2f;
  [Tooltip("Seconds the ring takes to pop in (scale 0 to 1).")]
  [SerializeField] private float ringPopSeconds = 0.35f;
  [Tooltip("Seconds the ring holds where the fish died.")]
  [SerializeField] private float ringHoldSeconds = 2.15f;
  [Tooltip("Seconds the ring takes to fly to our seat.")]
  [SerializeField] private float ringFlySeconds = 2.5f;
  [Tooltip("Seconds the ring takes to shrink away when it arrives.")]
  [SerializeField] private float ringShrinkSeconds = 0.2f;

  [Header("Spin")]
  [Tooltip("Seconds the wheel takes to grow in.")]
  [SerializeField] private float wheelShowSeconds = 0.25f;
  [Tooltip("Seconds the wheel takes to shrink away at the end.")]
  [SerializeField] private float wheelHideSeconds = 0.3f;
  [Tooltip("Spin speed before the result (degrees per second, clockwise).")]
  [SerializeField] private float spinSpeed = 540f;
  [Tooltip("About how long the wheel takes to slow down and stop (seconds).")]
  [SerializeField] private float stopSeconds = 3f;
  [Tooltip("How far from a slot's center it may stop, as a share of half a slot (0 = dead center, 1 = on the border).")]
  [Range(0f, 0.95f)]
  [SerializeField] private float stopSpread = 0.6f;

  [Header("Win")]
  [Tooltip("Largest stretch of the winning slot, away from the wheel center.")]
  [SerializeField] private float pulseMax = 1.2f;
  [Tooltip("Smallest stretch of the winning slot.")]
  [SerializeField] private float pulseMin = 0.85f;
  [Tooltip("Seconds of one stretch (min to max).")]
  [SerializeField] private float pulseStepSeconds = 0.25f;
  [Tooltip("Seconds the winning slot pulses before the wheel shrinks.")]
  [SerializeField] private float pulseSeconds = 2f;
  [Tooltip("Seconds after the wheel is gone before shots and auto fishing resume.")]
  [SerializeField] private float resumeDelaySeconds = 1f;

  // Used when the trigger has no timeoutSeconds.
  private const float DefaultTimeoutSeconds = 10f;

  private class WheelRun
  {
    internal JackpotWheelTriggeredPayload trigger;
    internal bool mock;
    internal float deadline; // unscaled time the spin must be sent by
    internal FishData fishData;
    internal Vector3 fishPoint;
    internal bool fishReleased;
    internal bool spinSent;
    internal JackpotWheelResultPayload result;
    internal readonly Dictionary<int, int> slotBySegment = new();
    internal WheelSegment[] slotSegments; // what each slot shows
  }

  // One piece of the winning slot, lifted into the win layer; restored afterwards.
  private class LiftedPiece
  {
    internal RectTransform rect;
    internal Transform parent;
    internal int sibling;
    internal bool wasActive;
    internal Vector2 pivot;
    internal Vector2 anchoredPosition;
    internal Quaternion rotation;
    internal Vector3 scale;
    internal int axis; // the local axis pointing away from the wheel center (0 = x, 1 = y)
  }

  private readonly Queue<WheelRun> queued = new();
  private readonly List<LiftedPiece> lifted = new();
  private WheelRun active;
  private Coroutine routine;
  private JackpotRingView ring;
  private Tween wheelTween;
  private Tween stopTween;
  private Tween pulseTween;
  private bool idleSpinning;
  private float spinAngle;
  private float[] slotAngles;
  private float pointerAngle = 90f;
  private Vector3 promptOffset;
  private Vector3 timerOffset;
  private bool tapOpen;
  // Each tier's image size and position, read from its home slot: art cut to a different width
  // (Prize) keeps its layout on whichever special slot shows it.
  private readonly Dictionary<string, TierImageLayout> tierImageLayouts = new();

  // Every gun holds fire while true (SocketIOManager.CanShoot).
  internal bool BlocksShots { get; private set; }

  private void Awake()
  {
    Instance = this;
    FillSlotRefs();
    CacheLayout();
    CacheTierImages();
  }

  private void OnValidate() => FillSlotRefs();

  private void Start()
  {
    if (tapCatcher)
    {
      tapCatcher.onClick.RemoveAllListeners();
      tapCatcher.onClick.AddListener(OnTap);
      tapCatcher.gameObject.SetActive(false);
    }
    if (wheelRoot) wheelRoot.gameObject.SetActive(false);
  }

  private void Update()
  {
    if (!idleSpinning)
      return;
    spinAngle = Mathf.Repeat(spinAngle - spinSpeed * Time.unscaledDeltaTime, 360f);
    ApplySpin();
  }

  #region Setup
  // Slots from WheelParts' children, and each slot's pieces from its children's names.
  private void FillSlotRefs()
  {
    if ((slots == null || slots.Length == 0) && wheelParts != null)
    {
      var found = new List<WheelSlot>();
      foreach (Transform child in wheelParts)
        if (child is RectTransform rect)
          found.Add(new WheelSlot { part = rect });
      slots = found.ToArray();
    }
    if (slots == null)
      return;
    foreach (var slot in slots)
    {
      if (slot?.part == null)
        continue;
      if (slot.label == null) slot.label = slot.part.Find("Text (TMP)")?.GetComponent<TMP_Text>();
      if (slot.tierImage == null) slot.tierImage = slot.part.Find("Image")?.GetComponent<Image>();
      if (slot.inner == null) slot.inner = slot.part.Find("InnerBluePart") as RectTransform;
      if (slot.border == null) slot.border = slot.part.Find("BorderImage") as RectTransform;
    }
  }

  // Slot and pointer angles in the wheel's own space, and the prompt/timer offsets from the wheel.
  // Read once from the scene layout (wheel at rest).
  private void CacheLayout()
  {
    if (wheelSpinner != null && slots != null)
    {
      slotAngles = new float[slots.Length];
      for (int i = 0; i < slots.Length; i++)
      {
        if (slots[i]?.part == null)
          continue;
        Vector3 local = wheelSpinner.InverseTransformPoint(slots[i].part.position);
        slotAngles[i] = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg;
      }
      spinAngle = wheelSpinner.localEulerAngles.z;
    }
    if (wheelRoot != null && wheelSpinner != null && pointer != null)
    {
      Vector3 local = wheelRoot.InverseTransformPoint(pointer.position) - wheelSpinner.localPosition;
      pointerAngle = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg;
    }
    if (wheelRoot != null && wheelRoot.parent != null)
    {
      Transform space = wheelRoot.parent;
      if (tapPrompt) promptOffset = space.InverseTransformPoint(tapPrompt.position) - wheelRoot.localPosition;
      if (timerText) timerOffset = space.InverseTransformPoint(timerText.transform.position) - wheelRoot.localPosition;
    }
  }

  // Tier image layouts from their home slots, and the tier text image (set up on one slot) copied to the
  // special slots without one, at the same local layout, so a tier repeated off home looks the same.
  private void CacheTierImages()
  {
    if (slots == null)
      return;
    Image textTemplate = null;
    foreach (var slot in slots)
    {
      if (slot?.tierImage == null)
        continue;
      var rect = slot.tierImage.rectTransform;
      slot.tierImageLayout = new TierImageLayout { size = rect.sizeDelta, position = rect.anchoredPosition };
      if (!string.IsNullOrEmpty(slot.homeTier))
        tierImageLayouts[slot.homeTier] = slot.tierImageLayout;
      if (textTemplate == null && slot.tierTextImage != null)
        textTemplate = slot.tierTextImage;
    }
    if (textTemplate == null)
      return;
    foreach (var slot in slots)
    {
      if (slot?.tierImage == null || slot.tierTextImage != null)
        continue;
      var copy = Instantiate(textTemplate, slot.tierImage.transform, false);
      copy.name = textTemplate.name;
      copy.gameObject.SetActive(false);
      slot.tierTextImage = copy;
    }
  }
  #endregion

  #region Entry points (SocketIOManager)
  // Our kill came with a wheel. Starts now, or after the wheel already playing.
  internal void Show(JackpotWheelTriggeredPayload trigger) => Show(trigger, false);

  private void Show(JackpotWheelTriggeredPayload trigger, bool mock)
  {
    if (trigger == null)
      return;
    float timeout = trigger.timeoutSeconds > 0 ? (float)trigger.timeoutSeconds.Value : DefaultTimeoutSeconds;
    var run = new WheelRun
    {
      trigger = trigger,
      mock = mock,
      deadline = Time.unscaledTime + Mathf.Max(0f, timeout - timeoutMarginSeconds),
    };

    // Where the fish dies: the ring starts there when its coin blast plays (at release).
    var fishManager = FishManager.Instance;
    if (fishManager != null)
    {
      fishManager.TryGetFishSnapshot(trigger.fishId, trigger.fishType, out run.fishPoint, out run.fishData);
      if (fishManager.TryGetFish(trigger.fishId, out var fish) && fish.State != FishState.Pooled)
      {
        string fishId = trigger.fishId;
        fish.AddReleaseCallback(() =>
        {
          if (fish.Id == fishId)
            run.fishPoint = fish.HitMidPoint;
          run.fishReleased = true;
        });
      }
      else
      {
        run.fishReleased = true;
      }
    }
    else
    {
      run.fishReleased = true;
    }

    BeginBlock();
    if (active != null)
    {
      GameLog.Info(LogCategory.UI, $"Jackpot wheel {trigger.wheelSpinId} queued behind {active.trigger.wheelSpinId}");
      queued.Enqueue(run);
      return;
    }
    StartRun(run);
  }

  // The spin result (ack or event, applied once by SocketIOManager). Balance is already applied.
  internal void OnResult(JackpotWheelResultPayload result)
  {
    if (result == null)
      return;
    string id = result.wheelSpinId;
    WheelRun run = active != null && (string.IsNullOrEmpty(id) || active.trigger.wheelSpinId == id) ? active : FindQueued(id);
    if (run == null)
    {
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel result {id}: no open wheel; win text only");
      RewardEffectsManager.Instance?.PlayGunWinText((float)(result.outcome?.winAmount ?? 0));
      return;
    }
    run.result = result;
    run.spinSent = true; // the server may spin by itself on timeout
  }

  // The spin was refused or never answered: drop that wheel, the rest carries on.
  internal void Abort(string wheelSpinId)
  {
    if (active != null && active.trigger.wheelSpinId == wheelSpinId)
    {
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel {wheelSpinId} aborted");
      StopRoutine();
      ResetVisuals();
      active = null;
      StartNextOrUnblock(0f);
      return;
    }
    if (queued.Count == 0)
      return;
    var keep = new Queue<WheelRun>();
    while (queued.Count > 0)
    {
      var run = queued.Dequeue();
      if (run.trigger.wheelSpinId != wheelSpinId)
        keep.Enqueue(run);
    }
    while (keep.Count > 0)
      queued.Enqueue(keep.Dequeue());
  }

  // Re-init (hall switch, reconnect): every wheel is gone at once.
  internal void Close()
  {
    StopRoutine();
    queued.Clear();
    active = null;
    ResetVisuals();
    EndBlock();
  }
  #endregion

  #region Run
  private void StartRun(WheelRun run)
  {
    active = run;
    routine = StartCoroutine(RunRoutine(run));
  }

  private IEnumerator RunRoutine(WheelRun run)
  {
    var trigger = run.trigger;
    GameLog.Info(LogCategory.UI, $"Jackpot wheel {trigger.wheelSpinId}: {trigger.segments?.Count ?? 0} segments, {run.deadline - Time.unscaledTime:0.0} s to spin");

    // 1. The fish's death animation (the coin blast plays at its release).
    float waitUntil = Time.unscaledTime + maxDeathWaitSeconds;
    while (!run.fishReleased && Time.unscaledTime < waitUntil)
      yield return null;

    // 2. The ring, shortened to leave the full countdown before the server's timeout.
    PlaceWheel();
    FillSlots(run);
    float introSeconds = ringPopSeconds + ringHoldSeconds + ringFlySeconds;
    float spare = run.deadline - Time.unscaledTime - countdownSeconds - wheelShowSeconds;
    float share = introSeconds > 0f ? Mathf.Clamp01(spare / introSeconds) : 0f;
    var pool = ringPool;
    if (pool != null && share * introSeconds >= 1f && wheelRoot != null)
    {
      ring = pool.GetFromPool();
      bool arrived = false;
      ring.Play(pool, run.fishPoint, wheelRoot.position,
        ringPopSeconds * share, ringHoldSeconds * share, ringFlySeconds * share, () => arrived = true);
      while (!arrived)
        yield return null;
      ring.Shrink(ringShrinkSeconds);
      ring = null;
    }
    else if (pool == null)
    {
      GameLog.Warn(LogCategory.UI, "Jackpot wheel: ringPool not assigned, no ring");
    }

    // 3. The wheel grows in and spins; tap or countdown sends the spin.
    ShowWheel();
    float countdownEnd = Mathf.Min(Time.unscaledTime + countdownSeconds, run.deadline);
    SetTapOpen(!run.spinSent);
    while (!run.spinSent && Time.unscaledTime < countdownEnd)
    {
      if (timerText)
        timerText.text = Mathf.Max(1, Mathf.CeilToInt(countdownEnd - Time.unscaledTime)).ToString();
      yield return null;
    }
    SendSpin(run);
    SetTapOpen(false);

    // 4. The result (SocketIOManager.OnResult). Rejections and timeouts come through Abort.
    while (run.result == null)
      yield return null;

    // 5. Slow down onto the slot.
    int slot = StopSlotFor(run);
    bool stopped = false;
    StopOn(slot, () => stopped = true);
    while (!stopped)
      yield return null;
    AudioController.Instance?.Play(Sfx.WinJackpot);

    // 6. The winning slot pulses, then the wheel shrinks away.
    if (slot >= 0)
    {
      PulseSlot(slot);
      yield return new WaitForSecondsRealtime(pulseSeconds);
    }
    bool hidden = false;
    HideWheel(() => hidden = true);
    while (!hidden)
      yield return null;
    RestoreLifted();
    if (tapCatcher) tapCatcher.gameObject.SetActive(false);

    // 7. The win: rainbow popup, win text where the fish was, and at the gun right away.
    float win = (float)(run.result.outcome?.winAmount ?? 0);
    if (run.fishData != null)
    {
      RewardEffectsManager.Instance?.PlayRainbowWinAt(run.fishPoint, run.fishData, win);
      RewardEffectsManager.Instance?.PlayFishWinText(run.fishPoint, run.fishData, win);
    }
    RewardEffectsManager.Instance?.PlayGunWinText(win);

    routine = null;
    active = null;
    StartNextOrUnblock(resumeDelaySeconds);
  }

  // The next queued wheel, or unblock shots after delay.
  private void StartNextOrUnblock(float delay)
  {
    if (queued.Count > 0)
    {
      StartRun(queued.Dequeue());
      return;
    }
    routine = StartCoroutine(UnblockAfter(delay));
  }

  private IEnumerator UnblockAfter(float delay)
  {
    if (delay > 0f)
      yield return new WaitForSecondsRealtime(delay);
    routine = null;
    if (active == null && queued.Count == 0)
      EndBlock();
  }

  private void OnTap()
  {
    if (!tapOpen || active == null)
      return;
    SendSpin(active);
    SetTapOpen(false);
  }

  private void SendSpin(WheelRun run)
  {
    if (run.spinSent)
      return;
    run.spinSent = true;
#if UNITY_EDITOR
    if (run.mock)
    {
      StartCoroutine(MockResult(run));
      return;
    }
#endif
    SocketIOManager.Instance?.SendJackpotWheelSpin(run.trigger.wheelSpinId);
  }

  private WheelRun FindQueued(string wheelSpinId)
  {
    foreach (var run in queued)
      if (run.trigger.wheelSpinId == wheelSpinId)
        return run;
    return null;
  }

  private void StopRoutine()
  {
    if (routine != null)
    {
      StopCoroutine(routine);
      routine = null;
    }
  }
  #endregion

  #region Shot block
  private void BeginBlock()
  {
    if (BlocksShots)
      return;
    BlocksShots = true;
    // Locks are cleared, not held; torpedoes already in the air still settle (SHOOT isn't blocked).
    GunManager.Instance?.StopLocalFire();
    AutoFishManager.Instance?.SetPaused(AutoFishPause.JackpotWheel, true);
    JackpotManager.Instance?.CloseTopPanel();
    // These sit above the wheel's tap catcher and would take the spin tap.
    UIManager.Instance?.CloseAllPopups();
    UIManager.Instance?.CloseMenu();
    HallSwitcherManager.Instance?.ClosePanel();
    AutoFishManager.Instance?.ClosePanel();
  }

  private void EndBlock()
  {
    if (!BlocksShots)
      return;
    BlocksShots = false;
    AutoFishManager.Instance?.SetPaused(AutoFishPause.JackpotWheel, false);
  }
  #endregion

  #region Slots
  // Jackpot segments go on the special slots (with a tier image), multipliers on the rest; a
  // special slot without a jackpot (tier locked at this bet) shows a multiplier. Slots left over
  // (fewer segments than slots) repeat multiplier labels, for looks only.
  private void FillSlots(WheelRun run)
  {
    RestoreLifted();
    run.slotBySegment.Clear();
    if (slots == null || slots.Length == 0)
      return;

    var segments = run.trigger.segments ?? new List<WheelSegment>();
    var slotSegment = new WheelSegment[slots.Length];
    var jackpots = segments.FindAll(s => s != null && s.IsJackpot);
    var multipliers = segments.FindAll(s => s != null && !s.IsJackpot);

    // Each tier's first jackpot sits on its own colored slot; repeats take any free special slot.
    var awayFromHome = jackpots.FindAll(s => !AssignHome(run, slotSegment, s));
    foreach (var segment in awayFromHome)
      if (!Assign(run, slotSegment, segment, true) && !Assign(run, slotSegment, segment, false))
        GameLog.Warn(LogCategory.UI, $"Jackpot wheel: no slot left for jackpot segment {segment.index} ({segment.tier})");
    foreach (var segment in multipliers)
      if (!Assign(run, slotSegment, segment, false) && !Assign(run, slotSegment, segment, true))
        GameLog.Warn(LogCategory.UI, $"Jackpot wheel: no slot left for segment {segment.index} ({segment.label})");

    if (segments.Count != slots.Length)
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel: {segments.Count} segments for {slots.Length} slots");
    int filler = 0;
    for (int i = 0; i < slots.Length; i++)
    {
      if (slotSegment[i] == null && multipliers.Count > 0)
        slotSegment[i] = multipliers[filler++ % multipliers.Count];
      ShowSegment(slots[i], slotSegment[i]);
    }
    run.slotSegments = slotSegment;
  }

  private bool Assign(WheelRun run, WheelSegment[] slotSegment, WheelSegment segment, bool special)
  {
    for (int i = 0; i < slots.Length; i++)
    {
      if (slotSegment[i] != null || slots[i]?.part == null || (slots[i].tierImage != null) != special)
        continue;
      slotSegment[i] = segment;
      run.slotBySegment.TryAdd(segment.index, i);
      return true;
    }
    return false;
  }

  private bool AssignHome(WheelRun run, WheelSegment[] slotSegment, WheelSegment segment)
  {
    if (string.IsNullOrEmpty(segment.tier))
      return false;
    for (int i = 0; i < slots.Length; i++)
    {
      var slot = slots[i];
      if (slotSegment[i] != null || slot?.part == null || slot.tierImage == null || slot.homeTier != segment.tier)
        continue;
      slotSegment[i] = segment;
      run.slotBySegment.TryAdd(segment.index, i);
      return true;
    }
    return false;
  }

  private void ShowSegment(WheelSlot slot, WheelSegment segment)
  {
    if (slot == null)
      return;
    var tierEntry = segment != null && segment.IsJackpot ? TierEntryFor(segment.tier) : null;
    Sprite tierSprite = tierEntry?.sprite;
    Sprite textSprite = tierEntry?.textSprite;
    bool showImage = slot.tierImage != null && tierSprite != null;
    if (segment != null && segment.IsJackpot && slot.tierImage != null && tierSprite == null)
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel: no tier sprite for '{segment.tier}'; showing its label");

    if (slot.tierImage)
    {
      slot.tierImage.gameObject.SetActive(showImage);
      if (showImage)
      {
        slot.tierImage.sprite = tierSprite;
        var layout = tierImageLayouts.TryGetValue(segment.tier ?? "", out var home) ? home : slot.tierImageLayout;
        slot.tierImage.rectTransform.sizeDelta = layout.size;
        slot.tierImage.rectTransform.anchoredPosition = layout.position;
      }
    }
    if (slot.tierTextImage)
    {
      bool showText = showImage && textSprite != null;
      slot.tierTextImage.gameObject.SetActive(showText);
      if (showText)
        slot.tierTextImage.sprite = textSprite;
    }
    else if (showImage && textSprite != null)
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel: {slot.part.name} has no tier text image for '{segment.tier}'");
    if (slot.label)
    {
      slot.label.gameObject.SetActive(!showImage);
      slot.label.text = segment == null ? "" : SegmentText(segment);
    }
  }

  private string SegmentText(WheelSegment segment)
  {
    if (!segment.IsJackpot && segment.value.HasValue)
      return string.Format(multiplierFormat, segment.value.Value.ToString("0.##"));
    return segment.label ?? "";
  }

  private TierSprite TierEntryFor(string tierId)
  {
    if (tierSprites == null || string.IsNullOrEmpty(tierId))
      return null;
    foreach (var entry in tierSprites)
      if (entry != null && entry.tierId == tierId)
        return entry;
    return null;
  }

  private int SlotFor(WheelRun run, int? segmentIndex) =>
    segmentIndex.HasValue && run.slotBySegment.TryGetValue(segmentIndex.Value, out int slot) ? slot : -1;

  // The slot for targetSegmentIndex, checked against the outcome (what is paid). On a mismatch the
  // error is logged and the wheel stops on a slot showing the outcome, so it matches the win text.
  private int StopSlotFor(WheelRun run)
  {
    var result = run.result;
    string id = run.trigger.wheelSpinId;
    int slot = SlotFor(run, result.targetSegmentIndex);
    var shown = slot >= 0 && run.slotSegments != null ? run.slotSegments[slot] : null;
    var outcome = result.outcome;
    if (outcome == null)
    {
      GameLog.Warn(LogCategory.UI, $"Jackpot wheel {id}: result has no outcome; stopping on segment {result.targetSegmentIndex?.ToString() ?? "-"} unchecked");
      return slot;
    }
    if (shown != null && Matches(shown, outcome))
      return slot;

    int match = run.slotSegments == null ? -1 : Array.FindIndex(run.slotSegments, s => s != null && Matches(s, outcome));
    GameLog.Error(LogCategory.UI,
      $"Jackpot wheel {id}: stop mismatch. Segment {result.targetSegmentIndex?.ToString() ?? "-"} shows {Describe(shown)}, " +
      $"outcome is {Describe(outcome)} (win {outcome.winAmount}). " +
      (match >= 0 ? $"Stopping on slot {match}, which shows the outcome." : "No slot shows the outcome; stopping on the index.") +
      $"\n{JsonConvert.SerializeObject(result)}");
    return match >= 0 ? match : slot;
  }

  // A jackpot outcome carries tier (multiplier null), a multiplier one carries multiplier (tier null).
  private static bool OutcomeIsJackpot(WheelOutcome outcome) =>
    outcome.IsJackpot || (string.IsNullOrEmpty(outcome.type) && !string.IsNullOrEmpty(outcome.tier));

  private static bool Matches(WheelSegment segment, WheelOutcome outcome) => OutcomeIsJackpot(outcome)
    ? segment.IsJackpot && segment.tier == outcome.tier
    : !segment.IsJackpot && segment.value.HasValue && outcome.multiplier.HasValue
      && Math.Abs(segment.value.Value - outcome.multiplier.Value) < 0.001;

  private static string Describe(WheelSegment segment) => segment == null ? "nothing"
    : segment.IsJackpot ? $"jackpot '{segment.tier}'" : $"multiplier {segment.value?.ToString() ?? "-"}";

  private static string Describe(WheelOutcome outcome) => OutcomeIsJackpot(outcome)
    ? $"jackpot '{outcome.tier}'" : $"multiplier {outcome.multiplier?.ToString() ?? "-"}";
  #endregion

  #region Wheel motion
  // The wheel's center goes on our seat's screen edge (bottom, or top for a top seat, turned
  // 180° like the rig), kept fully on screen sideways. The prompt and timer follow it.
  private void PlaceWheel()
  {
    if (wheelRoot == null)
      return;
    var rig = GunManager.Instance?.LocalRig;
    bool top = false;
    if (rig != null && Playfield.IsReady)
    {
      Vector2 seat = rig.ServerSeat;
      if (seat == Vector2.zero)
        seat = Playfield.WorldToServer(rig.transform.position);
      top = seat.y < Playfield.Height * 0.5f;
      Vector3 edge = Playfield.ServerToWorld(new Vector2(seat.x, top ? 0f : Playfield.Height));
      wheelRoot.position = new Vector3(edge.x, edge.y, wheelRoot.position.z);
    }
    wheelRoot.localRotation = top ? Quaternion.Euler(0f, 0f, 180f) : Quaternion.identity;

    // Keep the whole wheel width inside its parent.
    if (wheelRoot.parent is RectTransform parent)
    {
      float half = wheelRoot.rect.width * 0.5f;
      float limit = parent.rect.width * 0.5f - half;
      Vector3 local = wheelRoot.localPosition;
      if (limit > 0f)
        local.x = Mathf.Clamp(local.x, -limit, limit);
      wheelRoot.localPosition = local;
    }

    Transform space = wheelRoot.parent;
    if (space == null)
      return;
    // Left / right seat: nudge the prompt and timer toward the screen center.
    float x = wheelRoot.localPosition.x;
    var sideShift = new Vector3(Mathf.Abs(x) > promptCenterZone ? -Mathf.Sign(x) * promptSideShiftX : 0f, 0f, 0f);
    if (tapPrompt)
    {
      tapPrompt.position = space.TransformPoint(wheelRoot.localPosition + wheelRoot.localRotation * promptOffset + sideShift);
      tapPrompt.localRotation = wheelRoot.localRotation;
    }
    if (timerText)
    {
      timerText.transform.position = space.TransformPoint(wheelRoot.localPosition + wheelRoot.localRotation * timerOffset + sideShift);
      timerText.transform.localRotation = wheelRoot.localRotation;
    }
  }

  private void ShowWheel()
  {
    if (wheelRoot == null)
      return;
    wheelTween?.Kill();
    wheelRoot.gameObject.SetActive(true);
    wheelRoot.localScale = Vector3.zero;
    wheelTween = wheelRoot.DOScale(1f, Mathf.Max(0.01f, wheelShowSeconds)).SetEase(Ease.OutBack);
    idleSpinning = true;
    if (tapCatcher)
      tapCatcher.gameObject.SetActive(true);
  }

  private void HideWheel(Action onDone)
  {
    if (wheelRoot == null)
    {
      onDone?.Invoke();
      return;
    }
    wheelTween?.Kill();
    wheelTween = wheelRoot.DOScale(0f, Mathf.Max(0.01f, wheelHideSeconds)).SetEase(Ease.InBack)
      .OnComplete(() =>
      {
        wheelTween = null;
        wheelRoot.gameObject.SetActive(false);
        onDone?.Invoke();
      });
  }

  // From the idle spin to a stop on the slot. Ease.OutCubic starts at 3x its average speed, so
  // the distance is about spinSpeed * stopSeconds / 3 (rounded up to land on the slot) and the
  // duration 3 * distance / spinSpeed: the speed doesn't jump at the hand-off.
  private void StopOn(int slot, Action onDone)
  {
    idleSpinning = false;
    stopTween?.Kill();
    float speed = Mathf.Max(1f, spinSpeed);
    float baseDistance = speed * Mathf.Max(0.1f, stopSeconds) / 3f;
    float distance = baseDistance;
    if (slot >= 0 && slotAngles != null && slot < slotAngles.Length)
    {
      float halfSlot = 180f / Mathf.Max(1, slots.Length);
      float jitter = UnityEngine.Random.Range(-1f, 1f) * stopSpread * halfSlot;
      // Slot angle on screen = slotAngle + spinAngle; the wheel turns clockwise (angle down).
      float needed = slotAngles[slot] + spinAngle - pointerAngle - jitter;
      distance = baseDistance + Mathf.Repeat(needed - baseDistance, 360f);
    }
    float from = spinAngle;
    float seconds = 3f * distance / speed;
    stopTween = DOVirtual.Float(from, from - distance, seconds, value =>
      {
        spinAngle = value;
        ApplySpin();
      })
      .SetEase(Ease.OutCubic)
      .OnComplete(() =>
      {
        stopTween = null;
        spinAngle = Mathf.Repeat(spinAngle, 360f);
        if (slot >= 0 && slotAngles != null)
          GameLog.Info(LogCategory.UI, $"Jackpot wheel stopped on slot {slot}: {Mathf.DeltaAngle(pointerAngle, slotAngles[slot] + spinAngle):0.0}° from its center");
        onDone?.Invoke();
      });
  }

  private void ApplySpin()
  {
    if (wheelSpinner)
      wheelSpinner.localRotation = Quaternion.Euler(0f, 0f, spinAngle);
  }
  #endregion

  #region Win pulse
  // The winning slot's highlight (inner, border) turns on and, with its label or tier image,
  // moves to the win layer. Each piece's pivot goes to the slot's inner tip on the axis that
  // points away from the wheel center, so all three stretch outward together.
  private void PulseSlot(int index)
  {
    RestoreLifted();
    var slot = slots[index];
    if (slot?.part == null || winLayer == null || wheelSpinner == null)
      return;

    RectTransform face = slot.tierImage != null && slot.tierImage.gameObject.activeSelf
      ? slot.tierImage.rectTransform
      : slot.label != null ? slot.label.rectTransform : null;

    // The inner tip: the slot's closest point to the center, on the line from the center through it.
    Vector3 slotLocal = wheelSpinner.InverseTransformPoint(slot.part.position);
    Vector2 outward = ((Vector2)slotLocal).normalized;
    float tipRadius = float.MaxValue;
    foreach (var rect in new[] { slot.inner, slot.border, face })
    {
      if (rect == null)
        continue;
      var corners = new Vector3[4];
      rect.GetWorldCorners(corners);
      foreach (var corner in corners)
        tipRadius = Mathf.Min(tipRadius, Vector2.Dot(wheelSpinner.InverseTransformPoint(corner), outward));
    }
    if (tipRadius == float.MaxValue)
      return;
    Vector3 tipWorld = wheelSpinner.TransformPoint(outward * Mathf.Max(0f, tipRadius));

    foreach (var rect in new[] { slot.inner, slot.border, face })
      if (rect != null)
        Lift(rect, tipWorld);

    pulseTween?.Kill();
    var sequence = DOTween.Sequence();
    float step = Mathf.Max(0.05f, pulseStepSeconds);
    sequence.Append(PulseTo(1f, pulseMax, step * 0.5f));
    float elapsed = step * 0.5f;
    bool atMax = true;
    while (elapsed + step + step * 0.5f <= pulseSeconds)
    {
      sequence.Append(PulseTo(atMax ? pulseMax : pulseMin, atMax ? pulseMin : pulseMax, step));
      atMax = !atMax;
      elapsed += step;
    }
    sequence.Append(PulseTo(atMax ? pulseMax : pulseMin, 1f, step * 0.5f));
    pulseTween = sequence.OnComplete(() => pulseTween = null);
  }

  private void Lift(RectTransform rect, Vector3 tipWorld)
  {
    var piece = new LiftedPiece
    {
      rect = rect,
      parent = rect.parent,
      sibling = rect.GetSiblingIndex(),
      wasActive = rect.gameObject.activeSelf,
      pivot = rect.pivot,
      anchoredPosition = rect.anchoredPosition,
      rotation = rect.localRotation,
      scale = rect.localScale,
    };
    rect.gameObject.SetActive(true);
    rect.SetParent(winLayer, true);

    // Axis pointing away from the center, and the tip's spot along it as the new pivot.
    Vector3 tipLocal = rect.InverseTransformPoint(tipWorld);
    Vector3 centerLocal = rect.InverseTransformPoint(wheelSpinner.position);
    piece.axis = Mathf.Abs(centerLocal.x) >= Mathf.Abs(centerLocal.y) ? 0 : 1;
    Vector2 size = rect.rect.size;
    if (size[piece.axis] > 0.001f)
    {
      Vector2 pivot = rect.pivot;
      Vector3 shift = Vector3.zero;
      pivot[piece.axis] += tipLocal[piece.axis] / size[piece.axis];
      shift[piece.axis] = tipLocal[piece.axis];
      Vector3 world = rect.TransformPoint(shift);
      rect.pivot = pivot;
      rect.position = world; // the pivot moved by `shift`; this keeps the art where it was
    }
    lifted.Add(piece);
  }

  private Tween PulseTo(float from, float to, float seconds) =>
    DOVirtual.Float(from, to, seconds, value =>
    {
      foreach (var piece in lifted)
      {
        if (piece.rect == null)
          continue;
        Vector3 scale = piece.scale;
        scale[piece.axis] *= value;
        piece.rect.localScale = scale;
      }
    }).SetEase(Ease.InOutSine);

  private void RestoreLifted()
  {
    pulseTween?.Kill();
    pulseTween = null;
    for (int i = lifted.Count - 1; i >= 0; i--)
    {
      var piece = lifted[i];
      if (piece.rect == null)
        continue;
      piece.rect.SetParent(piece.parent, false);
      piece.rect.SetSiblingIndex(piece.sibling);
      piece.rect.pivot = piece.pivot;
      piece.rect.anchoredPosition = piece.anchoredPosition;
      piece.rect.localRotation = piece.rotation;
      piece.rect.localScale = piece.scale;
      piece.rect.gameObject.SetActive(piece.wasActive);
    }
    lifted.Clear();
  }
  #endregion

  #region Visual reset
  private void SetTapOpen(bool open)
  {
    tapOpen = open;
    if (tapPrompt) tapPrompt.gameObject.SetActive(open);
    if (timerText) timerText.gameObject.SetActive(open);
  }

  private void ResetVisuals()
  {
    idleSpinning = false;
    stopTween?.Kill();
    stopTween = null;
    wheelTween?.Kill();
    wheelTween = null;
    if (ring != null)
    {
      ring.Release();
      ring = null;
    }
    RestoreLifted();
    SetTapOpen(false);
    if (tapCatcher) tapCatcher.gameObject.SetActive(false);
    if (wheelRoot)
    {
      wheelRoot.localScale = Vector3.one;
      wheelRoot.gameObject.SetActive(false);
    }
  }
  #endregion

  #region Editor mock
#if UNITY_EDITOR
  // FishManager's J key: a wheel on fishId with 9 segments (a jackpot per tier unlocked at the
  // current bet), answered locally.
  internal void MockTrigger(string fishId, string fishType)
  {
    var segments = new List<WheelSegment>();
    int index = 0;
    foreach (string tier in new[] { MLFGJackpotTierIds.Speed, MLFGJackpotTierIds.Lucky, MLFGJackpotTierIds.Prize })
      if (JackpotManager.Instance == null || JackpotManager.Instance.IsTierUnlocked(tier))
        segments.Add(new WheelSegment { index = index++, type = MLFGWheelSliceType.Jackpot, tier = tier, label = tier + " Jackpot" });
    int[] values = { 66, 88, 168, 99, 128, 188, 66, 88, 108 };
    for (int i = 0; segments.Count < 9; i++)
      segments.Add(new WheelSegment { index = index++, type = MLFGWheelSliceType.Multiplier, value = values[i], label = values[i] + "X" });

    Show(new JackpotWheelTriggeredPayload
    {
      wheelSpinId = "mock_" + Guid.NewGuid().ToString("N").Substring(0, 8),
      fishId = fishId,
      fishType = fishType,
      timeoutSeconds = 60,
      segments = segments,
    }, true);
  }

  private IEnumerator MockResult(WheelRun run)
  {
    yield return new WaitForSecondsRealtime(0.3f);
    if (run != active && !queued.Contains(run))
      yield break;
    var segments = run.trigger.segments;
    var pick = segments[UnityEngine.Random.Range(0, segments.Count)];
    float bet = BetBalanceManager.Instance != null ? BetBalanceManager.Instance.CurrentBet : 1f;
    OnResult(new JackpotWheelResultPayload
    {
      wheelSpinId = run.trigger.wheelSpinId,
      targetSegmentIndex = pick.index,
      outcome = new WheelOutcome
      {
        type = pick.type,
        multiplier = pick.value,
        tier = pick.tier,
        winAmount = pick.IsJackpot ? 500 : (pick.value ?? 1) * bet,
      },
    });
  }
#endif
  #endregion
}

// A wheel tier image's size and position in its slot.
internal struct TierImageLayout
{
  internal Vector2 size;
  internal Vector2 position;
}
