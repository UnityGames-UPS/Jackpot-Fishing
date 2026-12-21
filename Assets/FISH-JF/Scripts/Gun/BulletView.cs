using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Normal bullet, simulated in server space exactly like the backend's reference client:
// constant speed, bounces off the playfield edges (Playfield.Width x 1080) (each axis hit counts as one bounce),
// point-in-circle hit test against each fish's server hit circles (hitboxRadius, or segments).
//
// Every bullet resolves exactly once (a hit, more than maxBulletBounces bounces, or the end of its
// lifetime) and hands that to its NormalShot, which sends the one SHOOT once FIRE is accepted.
// Remote (opponent) bullets run the same simulation for show and never send anything.
internal class BulletView : MonoBehaviour
{
  private const float MaxStep = 1f / 60f; // substep long frames so bullets can't tunnel through fish
  private const float FastForwardStep = 0.01f; // latency compensation steps (s)
  private const float MaxFastForward = 0.5f;   // never fast-forward more than this (s)

  [Tooltip("Bullet speed in server pixels per second. Should match the server.")]
  [SerializeField] private float serverSpeed = 1200f; // server px per second (matches the reference client)
  [Tooltip("Safety limit: remove the bullet after this many seconds.")]
  [SerializeField] private float maxLifetime = 10f; // safety net; bounces normally end a miss first

  [Header("Bet Tier Art")]
  [Tooltip("The bullet image.")]
  [SerializeField] private Image bulletImage;
  [Tooltip("Bullet art for each bet level.")]
  [SerializeField] private TierSprites bulletSprites;

  [Header("On Fish Hit")]
  [Tooltip("Flash color on a fish when this bullet hits it.")]
  [SerializeField] private Color fishDamageColor;

  internal static int InFlight { get; private set; } // own bullets only

  // Opponent bullets in flight, so the server's shot_result can end them by bulletId.
  private static readonly Dictionary<string, BulletView> remoteById = new();

  private string bulletId;
  private NormalShot shot;  // own bullets only
  private Vector2 lastBouncePoint; // where the server raycasts from; the seat until the first bounce
  private Vector2 position; // server px
  private Vector2 velocity; // server px/s
  private int bounceCount;
  private int maxBounces;
  private float age;
  private bool active;
  private bool remote;
  private GunTier tier; // bet tier this bullet was fired at; picks the bullet and hit-marker art

  void OnValidate()
  {
    if (bulletImage == null)
      bulletImage = GetComponent<Image>();
  }

  void Awake()
  {
    if (bulletImage == null)
      bulletImage = GetComponent<Image>();
  }

  internal void Fire(NormalShot firedShot, Vector2 serverStart, Vector2 serverDirection, int maxBulletBounces, float? speed)
  {
    remote = false;
    shot = firedShot;
    lastBouncePoint = firedShot.Origin;
    SetTier(GunTiers.ForBet(firedShot.BetIndex));
    Launch(firedShot.BulletId, serverStart, serverDirection, maxBulletBounces, speed);
    InFlight++;
  }

  // elapsedSec: time since the server's firedAt. The bullet starts where it is by now on the
  // shooter's screen, bouncing off the walls on the way (no hit tests: shot_result ends it).
  internal void FireRemote(string id, Vector2 serverStart, Vector2 serverDirection, int maxBulletBounces, float? speed, float elapsedSec, GunTier firedTier)
  {
    remote = true;
    shot = null;
    SetTier(firedTier);
    Launch(id, serverStart, serverDirection, maxBulletBounces, speed);
    if (!string.IsNullOrEmpty(id))
      remoteById[id] = this;

    float fastForward = Mathf.Clamp(elapsedSec, 0f, MaxFastForward);
    float remaining = fastForward;
    while (remaining > 0f)
    {
      float step = Mathf.Min(remaining, FastForwardStep);
      remaining -= step;
      position += velocity * step;
      Bounce();
      if (bounceCount > maxBounces)
      {
        Finish();
        return;
      }
    }
    age = fastForward;
    Render();
  }

  // shot_result for an opponent's bullet: it ends now, with a hit marker at aimTarget on a hit.
  // MISS_GATE just removes it. Unknown ids (already ended locally) are ignored.
  internal static void ResolveRemote(string id, Vector2? serverAimTarget, bool hit)
  {
    if (string.IsNullOrEmpty(id) || !remoteById.TryGetValue(id, out var bullet))
      return;

    if (hit && serverAimTarget.HasValue)
      HitMarkerPool.Instance.GetFromPool().Play(Playfield.ServerToWorld(serverAimTarget.Value), bullet.tier, true);
    bullet.Finish();
  }

  // Hall switch: every bullet in flight, ours and opponents', ends now without settling.
  internal static void StopAll()
  {
    if (BulletPool.Instance == null)
      return;
    foreach (var bullet in BulletPool.Instance.InUseSnapshot())
      bullet.Finish();
  }

  // Pooled bullets are shared by every rig, so the art and opacity are set on each fire.
  private void SetTier(GunTier firedTier)
  {
    tier = firedTier;
    bulletSprites.ApplyTo(bulletImage, firedTier);
    if (bulletImage)
    {
      Color color = bulletImage.color;
      color.a = GunManager.OpponentAlpha(remote);
      bulletImage.color = color;
    }
  }

  // speed: the weapon's server px/s, or null for the serialized default.
  private void Launch(string id, Vector2 serverStart, Vector2 serverDirection, int maxBulletBounces, float? speed)
  {
    bulletId = id;
    position = serverStart;
    velocity = serverDirection.normalized * (speed ?? serverSpeed);
    bounceCount = 0;
    maxBounces = maxBulletBounces;
    age = 0f;
    active = true;

    Render();
  }

  void Update()
  {
    if (!active)
      return;

    float remaining = Time.deltaTime;
    while (active && remaining > 0f)
    {
      float step = Mathf.Min(remaining, MaxStep);
      remaining -= step;
      Step(step);
    }

    if (active)
      Render();
  }

  private void Step(float dt)
  {
    position += velocity * dt;
    Bounce();

    if (bounceCount > maxBounces)
    {
      ResolveMiss();
      return;
    }

    double now = ServerClock.NowMs;
    BaseFish hit = FindHitFish(now);
    if (hit != null)
    {
      ResolveHit(hit, now);
      return;
    }

    age += dt;
    if (age >= maxLifetime)
      ResolveMiss();
  }

  private void Bounce()
  {
    int bouncesBefore = bounceCount;

    if (position.x <= 0f)
    {
      position.x = 0f;
      velocity.x = -velocity.x;
      bounceCount++;
    }
    else if (position.x >= Playfield.Width)
    {
      position.x = Playfield.Width;
      velocity.x = -velocity.x;
      bounceCount++;
    }

    if (position.y <= 0f)
    {
      position.y = 0f;
      velocity.y = -velocity.y;
      bounceCount++;
    }
    else if (position.y >= Playfield.Height)
    {
      position.y = Playfield.Height;
      velocity.y = -velocity.y;
      bounceCount++;
    }

    if (bounceCount != bouncesBefore)
      lastBouncePoint = position;
  }

  // First fish (in spawn order) whose server hitbox contains the bullet, like the server.
  private BaseFish FindHitFish(double now)
  {
    var fishes = FishManager.Instance.GetActiveFishes();
    for (int i = 0; i < fishes.Count; i++)
    {
      BaseFish fish = fishes[i];
      if (!fish.IsHittable(now))
        continue;

      if (fish.ContainsServerPoint(position, now)) // every hit circle, incl. trailing segments
        return fish;
    }
    return null;
  }

  private void ResolveHit(BaseFish fish, double now)
  {
    if (!remote)
    {
      if (GameLog.IsOn(LogCategory.Bullet))
        GameLog.Info(LogCategory.Bullet, $"Hit {bulletId} -> {fish.Id} ({fish.data?.variant}) at ({position.x:F0},{position.y:F0}) bounces={bounceCount}");
      shot.OnResolved(now, lastBouncePoint, position, bounceCount, fish.Id);
    }

    Vector3 world = Playfield.ServerToWorld(position);
    HitMarkerPool.Instance.GetFromPool().Play(world, tier, remote);
    fish.StartCoroutine(fish.DamageAnimation(fishDamageColor));
    Finish();
  }

  private void ResolveMiss()
  {
    if (remote)
    {
      Finish();
      return;
    }

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"Miss {bulletId} at ({position.x:F0},{position.y:F0}) bounces={bounceCount} age={age:F1}s");
    shot.OnResolved(ServerClock.NowMs, lastBouncePoint, position, bounceCount, null);
    Finish();
  }

  private void Finish()
  {
    if (!active)
      return;

    active = false;
    shot = null;
    ReleaseCount();
    BulletPool.Instance.ReturnToPool(this);
  }

  private void ReleaseCount()
  {
    if (remote && bulletId != null && remoteById.TryGetValue(bulletId, out var tracked) && tracked == this)
      remoteById.Remove(bulletId);

    if (!remote)
      InFlight = Mathf.Max(0, InFlight - 1);
  }

  private void Render()
  {
    Vector3 world = Playfield.ServerToWorld(position);
    Vector3 ahead = Playfield.ServerToWorld(position + velocity.normalized);
    transform.position = world;
    transform.up = ahead - world;
  }

  void OnDisable()
  {
    if (!active)
      return;

    // Should never happen.
    if (!remote)
      GameLog.Warn(LogCategory.Bullet, $"{bulletId} disabled before resolving; no SHOOT was sent");
    shot = null;
    active = false;
    ReleaseCount();
  }
}

// One normal bullet's FIRE/SHOOT state. Lives apart from the pooled view, because the FIRE ack can
// arrive after the bullet has resolved and been reused. SHOOT goes out once both the FIRE ack and
// the hit or miss have happened; a refused or timed-out FIRE never sends one.
internal class NormalShot
{
  internal readonly string BulletId;
  internal readonly string WeaponId;
  internal readonly Vector2 Origin;
  internal readonly int BetIndex;
  private readonly int roomEpoch; // the room it was fired in (SocketIOManager.RoomEpoch)

  private bool accepted;
  private bool rejected;
  private bool resolved;
  private bool settled;
  private double resolveTs;
  private Vector2 lastBouncePoint;
  private Vector2 aimTarget;
  private int bounceCount;
  private string hitFishId;

  internal NormalShot(string bulletId, string weaponId, Vector2 origin, int betIndex)
  {
    BulletId = bulletId;
    WeaponId = weaponId;
    Origin = origin;
    BetIndex = betIndex;
    roomEpoch = SocketIOManager.Instance != null ? SocketIOManager.Instance.RoomEpoch : 0;
  }

  internal void OnFireAccepted()
  {
    accepted = true;
    TrySettle();
  }

  internal void OnFireRejected()
  {
    rejected = true;
    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"{BulletId} FIRE refused; it flies on for show, no SHOOT");
  }

  // hitFishId is null on a miss.
  internal void OnResolved(double ts, Vector2 bouncePoint, Vector2 serverAimTarget, int bounces, string fishId)
  {
    if (resolved)
      return;
    resolved = true;
    resolveTs = ts;
    lastBouncePoint = bouncePoint;
    aimTarget = serverAimTarget;
    bounceCount = bounces;
    hitFishId = fishId;
    TrySettle();
  }

  private void TrySettle()
  {
    if (settled || rejected || !accepted || !resolved)
      return;
    settled = true;

    // Fired in the room we left: the new room doesn't know this bullet, so it's never settled.
    var socket = SocketIOManager.Instance;
    if (socket == null || !socket.IsCurrentRoom(roomEpoch))
    {
      GameLog.Info(LogCategory.Bullet, $"{BulletId} was fired before the hall switch: no SHOOT");
      return;
    }

    if (GameLog.IsOn(LogCategory.Bullet))
      GameLog.Info(LogCategory.Bullet, $"{BulletId} {(hitFishId != null ? "hit -> " + hitFishId : "miss")} at ({aimTarget.x:F0},{aimTarget.y:F0}) bounces={bounceCount}");
    socket.SendShoot(WeaponId, BulletId, Origin, lastBouncePoint, aimTarget, bounceCount, BetIndex, hitFishId, resolveTs);
  }
}
