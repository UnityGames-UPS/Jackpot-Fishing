using System.Collections.Generic;
using DG.Tweening;
using Spine.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Big win notifications (game:big_win_notification), one at a time: a spark burst, then the congrats
// panel with the masked shooter id and payout, and a rainbow with the fish and the multiplier.
internal class BigWinNotificationManager : MonoBehaviour
{
  // The shooter id shows its last 5 characters with all but the last 2 starred out ("***fd").
  private const int IdTailLength = 5;
  private const int IdVisibleLength = 2;

  internal static BigWinNotificationManager Instance;

  [Header("Spark Burst")]
  [Tooltip("The burst Spine played before the panel (SkeletonGraphic (fish_game_fx)). Hidden between wins.")]
  [SerializeField] private SkeletonGraphic burstSpine;
  [Tooltip("Animation played once on the burst Spine.")]
  [SerializeField] private string burstAnimation = "turtle";
  [Tooltip("How far into the burst the panel starts opening (0.5 = halfway).")]
  [SerializeField, Range(0f, 1f)] private float panelOpensAt = 0.5f;

  [Header("Congrats Panel")]
  [Tooltip("The congrats panel (CongratsPanel). Kept at scale 0 between wins.")]
  [SerializeField] private RectTransform panel;
  [Tooltip("Shows the payout (AmountText).")]
  [SerializeField] private TMP_Text amountText;
  [Tooltip("Shows the masked shooter id (UsersIdText).")]
  [SerializeField] private TMP_Text userIdText;
  [Tooltip("Seconds for the panel to open.")]
  [SerializeField, Min(0f)] private float panelOpenSeconds = 0.3f;
  [Tooltip("How the panel opens.")]
  [SerializeField] private Ease panelOpenEase = Ease.OutBack;
  [Tooltip("Seconds everything stays up once the rainbow has faded in.")]
  [SerializeField, Min(0f)] private float holdSeconds = 3f;
  [Tooltip("Seconds for the panel and rainbow to shrink away.")]
  [SerializeField, Min(0f)] private float panelCloseSeconds = 0.25f;
  [Tooltip("How the panel shrinks away.")]
  [SerializeField] private Ease panelCloseEase = Ease.InBack;

  [Header("Rainbow")]
  [Tooltip("CanvasGroup on RainbowAnim: faded in once the panel is open.")]
  [SerializeField] private CanvasGroup rainbowGroup;
  [Tooltip("Seconds for the rainbow to fade in.")]
  [SerializeField, Min(0f)] private float rainbowFadeSeconds = 0.3f;
  [Tooltip("The spinning rainbow (SkeletonGraphic (rgb_wheel)). Plays its Starting Animation from the start.")]
  [SerializeField] private SkeletonGraphic rainbowSpine;
  [Tooltip("Shows the win's multiplier (MultText).")]
  [SerializeField] private TMP_Text multiplierText;

  [Header("Fish")]
  [Tooltip("Where the fish's center point (its pivot, the hitbox point in game) goes (FishPos).")]
  [SerializeField] private RectTransform fishPoint;
  [Tooltip("Shows sprite fish (FishImageAnimation).")]
  [SerializeField] private ImageAnimation fishFrames;
  [Tooltip("Shows Spine fish (New SkeletonGraphic).")]
  [SerializeField] private SkeletonGraphic fishSpine;

  [Header("Queue")]
  [Tooltip("Most wins waiting to be shown; older ones are dropped past this.")]
  [SerializeField, Min(1)] private int maxQueued = 10;

  [Header("Editor Mock")]
  [Tooltip("Editor only: fish shown by the B test key (server fish type, e.g. king_squid). Empty = none.")]
  [SerializeField] private string mockFishType = "king_squid";

  private readonly Queue<BigWinNotificationPayload> queue = new Queue<BigWinNotificationPayload>();
  private Sequence sequence;
  private Vector3 panelOpenScale = Vector3.one;
  private bool playing;
  private float[] spineBoundsBuffer = new float[8];

  private void Awake()
  {
    Instance = this;
    if (panel != null && panel.localScale != Vector3.zero)
      panelOpenScale = panel.localScale;
  }

  private void Start()
  {
    // A notification must never swallow taps meant for the playfield.
    if (panel != null)
      foreach (var graphic in panel.GetComponentsInChildren<Graphic>(true))
        graphic.raycastTarget = false;
    if (burstSpine != null)
      burstSpine.raycastTarget = false;
    HideAll();
  }

  private void OnDestroy()
  {
    sequence?.Kill();
  }

  #region Queue
  internal void Enqueue(BigWinNotificationPayload win)
  {
    if (win == null)
      return;
    while (queue.Count >= maxQueued)
    {
      queue.Dequeue();
      GameLog.Warn(LogCategory.UI, $"Big win queue full ({maxQueued}); dropped the oldest");
    }
    queue.Enqueue(win);
    if (!playing)
      PlayNext();
  }

  private void PlayNext()
  {
    if (queue.Count == 0)
    {
      playing = false;
      return;
    }
    playing = true;
    Play(queue.Dequeue());
  }
  #endregion

  #region Sequence
  // Burst; at panelOpensAt of it the panel opens; then the rainbow spins up and fades in; hold; all
  // shrink away; the next win starts.
  private void Play(BigWinNotificationPayload win)
  {
    sequence?.Kill();
    HideAll();

    if (amountText != null)
      amountText.text = ((float)(win.payout ?? 0)).ToString("N2");
    if (userIdText != null)
      userIdText.text = MaskId(win.shooterId);
    if (multiplierText != null)
      multiplierText.text = ((float)(win.multiplier ?? 0)).ToString("0.##");
    ShowFish(win.fishType);

    float burstSeconds = PlayBurst();
    AudioController.Instance?.Play(Sfx.BigWinNotification);

    if (panel != null)
      panel.gameObject.SetActive(true);

    sequence = DOTween.Sequence();
    sequence.AppendInterval(burstSeconds * panelOpensAt);
    if (panel != null)
      sequence.Append(panel.DOScale(panelOpenScale, panelOpenSeconds).SetEase(panelOpenEase));
    sequence.AppendCallback(StartRainbow);
    if (rainbowGroup != null)
      sequence.Append(rainbowGroup.DOFade(1f, rainbowFadeSeconds));
    sequence.AppendInterval(holdSeconds);
    if (panel != null)
      sequence.Append(panel.DOScale(Vector3.zero, panelCloseSeconds).SetEase(panelCloseEase));
    sequence.OnComplete(() =>
    {
      sequence = null;
      HideAll();
      PlayNext();
    });
  }

  // Starts the burst and returns its length in seconds (0 when it can't play).
  private float PlayBurst()
  {
    if (burstSpine == null || string.IsNullOrEmpty(burstAnimation))
      return 0f;

    burstSpine.gameObject.SetActive(true);
    if (!burstSpine.IsValid)
      burstSpine.Initialize(false);
    if (!burstSpine.IsValid || burstSpine.AnimationState == null)
      return 0f;

    var animation = burstSpine.Skeleton.Data.FindAnimation(burstAnimation);
    if (animation == null)
    {
      GameLog.Warn(LogCategory.UI, $"Big win burst: no animation '{burstAnimation}'");
      burstSpine.gameObject.SetActive(false);
      return 0f;
    }

    burstSpine.Skeleton.SetToSetupPose();
    var entry = burstSpine.AnimationState.SetAnimation(0, animation, false);
    // The sparks have faded out by the end, so the Spine can go.
    entry.Complete += _ =>
    {
      if (burstSpine != null && burstSpine.AnimationState.GetCurrent(0) == entry)
        burstSpine.gameObject.SetActive(false);
    };
    float speed = burstSpine.timeScale > 0f ? burstSpine.timeScale : 1f;
    return animation.Duration / speed;
  }

  private void StartRainbow()
  {
    if (rainbowSpine == null)
      return;
    if (!rainbowSpine.IsValid)
      rainbowSpine.Initialize(false);
    string animationName = rainbowSpine.startingAnimation;
    if (rainbowSpine.IsValid && rainbowSpine.AnimationState != null && !string.IsNullOrEmpty(animationName))
    {
      rainbowSpine.Skeleton.SetToSetupPose();
      rainbowSpine.AnimationState.SetAnimation(0, animationName, rainbowSpine.startingLoop);
    }
  }

  // Panel at scale 0, rainbow faded out, burst hidden, fish cleared.
  private void HideAll()
  {
    if (panel != null)
      panel.localScale = Vector3.zero;
    if (rainbowGroup != null)
      rainbowGroup.alpha = 0f;
    if (burstSpine != null)
    {
      burstSpine.AnimationState?.ClearTracks();
      burstSpine.gameObject.SetActive(false);
    }
    if (rainbowSpine != null)
      rainbowSpine.AnimationState?.ClearTracks();
    HideFish();
  }

  // "68943f9e...836fd" -> "***fd": the last 5 characters with all but the last 2 starred.
  private static string MaskId(string id)
  {
    if (string.IsNullOrEmpty(id))
      return "";
    string tail = id.Length > IdTailLength ? id.Substring(id.Length - IdTailLength) : id;
    if (tail.Length <= IdVisibleLength)
      return tail;
    return new string('*', tail.Length - IdVisibleLength) + tail.Substring(tail.Length - IdVisibleLength);
  }
  #endregion

  #region Fish
  // The fish's art centered on fishPoint (its in-game pivot / Spine offset are ignored), sized by its
  // FishData.bigWin settings.
  private void ShowFish(string fishType)
  {
    FishData data = FishManager.Instance != null ? FishManager.Instance.FindTemplate(fishType) : null;
    if (data == null)
    {
      if (!string.IsNullOrEmpty(fishType))
        GameLog.Warn(LogCategory.UI, $"Big win: no FishData for '{fishType}'; no fish shown");
      return;
    }

    if (!ShowFishSpine(data))
      ShowFishFrames(data);
  }

  private void HideFish()
  {
    if (fishFrames != null)
    {
      fishFrames.StopAnimation();
      fishFrames.gameObject.SetActive(false);
    }
    if (fishSpine != null)
    {
      fishSpine.AnimationState?.ClearTracks();
      fishSpine.gameObject.SetActive(false);
    }
  }

  // The fish's popup speed (FishData.rainbow.animationSpeed, shared with the rainbow win popup). 0 or less = 1.
  private static float PopupSpeed(FishData data) =>
    data.rainbow != null && data.rainbow.animationSpeed > 0f ? data.rainbow.animationSpeed : 1f;

  // fishPoint in the local space of the fish graphic's parent. Walks local transforms instead of
  // going through world space: the fish is placed while the panel is still at scale 0.
  private Vector3 FishPointIn(Transform graphic)
  {
    if (fishPoint == null)
      return graphic.localPosition;
    Transform parent = graphic.parent;
    Vector3 point = fishPoint.localPosition;
    Transform t = fishPoint.parent;
    while (t != null && t != parent)
    {
      point = t.localPosition + t.localRotation * Vector3.Scale(t.localScale, point);
      t = t.parent;
    }
    if (t != parent)
      GameLog.Warn(LogCategory.UI, "Big win: the fish graphic's parent isn't above FishPos; fish may be misplaced");
    point.z = 0f;
    return point;
  }

  private void ShowFishFrames(FishData data)
  {
    if (fishFrames == null || data.animationFrames == null || data.animationFrames.Length == 0)
      return;

    // FishData.bigWin.size, else the in-game spriteSize, else the first frame's own size.
    Vector2 size = data.bigWin != null ? data.bigWin.size : Vector2.zero;
    if (size.x <= 0f || size.y <= 0f)
      size = data.spriteSize;
    Sprite first = data.animationFrames[0];
    if ((size.x <= 0f || size.y <= 0f) && first != null)
      size = first.rect.size;

    var rt = (RectTransform)fishFrames.transform;
    rt.pivot = new Vector2(0.5f, 0.5f);
    if (size.x > 0f && size.y > 0f)
    {
      rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
      rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
    }
    rt.localPosition = FishPointIn(rt);
    rt.localRotation = Quaternion.identity;
    rt.localScale = Vector3.one;

    fishFrames.gameObject.SetActive(true);
    fishFrames.SetAnimationData(data.animationFrames, Mathf.Max(0.01f, data.animationSpeed * PopupSpeed(data)), data.loop);
    fishFrames.StartAnimation();
  }

  // The skeleton's bounds centered on fishPoint, at FishData.bigWin.scale, with the fish's Spine turn and facing.
  // False when the fish isn't Spine or can't load.
  private bool ShowFishSpine(FishData data)
  {
    FishSpineSettings settings = data.spine;
    if (fishSpine == null || settings == null || !settings.enabled ||
        settings.skeletonData == null || string.IsNullOrEmpty(settings.swimAnimation))
      return false;

    Spine.SkeletonData skeletonData = settings.skeletonData.GetSkeletonData(true);
    Spine.Animation swim = skeletonData?.FindAnimation(settings.swimAnimation);
    if (swim == null)
      return false;

    fishSpine.gameObject.SetActive(true);
    if (fishSpine.skeletonDataAsset != settings.skeletonData || !fishSpine.IsValid)
    {
      fishSpine.skeletonDataAsset = settings.skeletonData;
      fishSpine.Initialize(true);
    }
    if (!fishSpine.IsValid)
    {
      fishSpine.gameObject.SetActive(false);
      return false;
    }

    Spine.Skeleton skeleton = fishSpine.Skeleton;
    skeleton.SetSkin(string.IsNullOrEmpty(settings.skin) ? null : skeletonData.FindSkin(settings.skin));
    skeleton.ScaleX = settings.flipX ? -1f : 1f;
    skeleton.ScaleY = 1f;
    skeleton.X = 0f;
    skeleton.Y = 0f;
    skeleton.SetToSetupPose();
    fishSpine.AnimationState.ClearTracks();
    fishSpine.AnimationState.SetAnimation(0, swim, true);
    fishSpine.timeScale = Mathf.Max(0.01f, settings.timeScale * PopupSpeed(data));
    fishSpine.freeze = false;

    fishSpine.Update(0f); // first swim frame, so the bounds match what's drawn

    // Measured once per popup, to center the skeleton on the transform (which goes on fishPoint).
    skeleton.GetBounds(out float x, out float y, out float width, out float height, ref spineBoundsBuffer);
    if (width > 0f && height > 0f)
    {
      skeleton.X = -(x + width * 0.5f);
      skeleton.Y = -(y + height * 0.5f);
    }

    float scale = data.bigWin != null && data.bigWin.scale > 0f ? data.bigWin.scale : 1f;
    Transform t = fishSpine.transform;
    t.localPosition = FishPointIn(t);
    t.localRotation = Quaternion.Euler(0f, 0f, settings.rotation);
    t.localScale = new Vector3(scale, scale, 1f);
    fishSpine.Update(0f); // re-pose at the centered position
    return true;
  }
  #endregion

  #region Editor mock
#if UNITY_EDITOR
  // B queues a mock big win (Shift+B queues three, to check the queue).
  private void Update()
  {
    if (!Input.GetKeyDown(KeyCode.B))
      return;
    int count = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 3 : 1;
    for (int i = 0; i < count; i++)
    {
      int multiplier = Random.Range(100, 500);
      Enqueue(new BigWinNotificationPayload
      {
        shooterId = "68943f9e78b78d29628836fd",
        shooterUsername = "mock",
        multiplier = multiplier,
        payout = multiplier * 10,
        isCriticalHit = true,
        fishType = mockFishType
      });
    }
  }
#endif
  #endregion
}
