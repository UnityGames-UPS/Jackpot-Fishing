# Jackpot Fishing: Code Review and Cleanup Plan (2026-12-16)

This was the code review. After your answers it became **the plan for this cleanup pass**, and the pass is now done (status below).

## Status: done (2026-12-16)

The pass is implemented, one commit per step on `FISH-JF`. Nothing in the scene or prefabs was edited.

| Step | Commit | Notes |
|---|---|---|
| Backup point | `5f9fd4c7` | Plan, scene log settings, Physics 2D Script mode |
| 1. Bug fixes | `40912ac8` | #2, #3, #4, #5 as planned |
| 2. Legacy and dead code | `bef5129a` | −861 lines |
| 3. Docs and JSONs | `cd2b596d` | |
| 4. Convention fixes | `6f492cf4` | |
| 5. SocketIOManager split | `7dc26f1e` | Plus a `.Freeze` partial (not in the table below). Script GUID kept. |
| 6. Organize | `189901db` | FishManager's mock code moved inside `#if UNITY_EDITOR` too (it calls the wheel mock from step 1, which would otherwise break a WebGL build) |
| 7. Performance | `1e89e7b9`, `e61f309f`, `ee633500`, `a3b78b44` | 8.1, 8.2, the bullet early-out from 8.3, 8.4. BaseFish's reorder was done here, after its collider rewrite. |
| 8. CLAUDE.md | last commit | |

**Changed from the plan:**
- 8.3: per-frame circle caching and the keyframe search from the last index were **not** done. The cache could hand back one-frame-old circles right after a freeze or unfreeze in the same frame, and paths only have a few keyframes. The bullet early-out (the big one) is in, plus single-circle fish no longer sample their path a second time each frame.
- `ColliderMidPoint` is renamed `HitMidPoint` (there are no colliders any more).

**Check in the Editor** (all should be unchanged):
- Values kept by `[FormerlySerializedAs]`: `OrientationChange` (the 4 wrapper / scaler refs), every pool's Initial Count / Prefab / Parent, `SocketIOManager` (JS Manager, Test Socket URI), `ImageAnimation` (Animation Speed, Play On Awake), `EffectFish` bubble crab angular speed lerp.
- Torpedo and laser lock by tap and by click, including overlapping fish (picking now uses hit circles).
- Mock keys M K J F E R C.

---

**Ground rules for the pass**
- Nothing may change how the game looks or plays. Every step is a refactor, a deletion or a small bug fix.
- No scene or prefab edits. Where a renamed serialized field must keep its Inspector value, the script gets `[FormerlySerializedAs]`.
- One commit per step (section 9), so any step can be reverted alone.

1. [Decisions](#1-decisions)
2. [Bug fixes](#2-bug-fixes)
3. [Docs: delete and update](#3-docs-delete-and-update)
4. [Dead and legacy code](#4-dead-and-legacy-code)
5. [Convention fixes](#5-convention-fixes)
6. [Split SocketIOManager into partial files](#6-split-socketiomanager-into-partial-files)
7. [Organizing: order, comments, tooltips](#7-organizing-order-comments-tooltips)
8. [Performance](#8-performance)
9. [Order of work](#9-order-of-work)
10. [Not in this pass](#10-not-in-this-pass)
11. [Open questions](#11-open-questions)

---

## 1. Decisions

| Topic | Decision |
|---|---|
| Bugs | Fix #2 (energy only for our user id), #3 (lock by id), #4 (win text pool), #5 (wheel mock `#if`). Focus timeout stays as it is (same in every game). No auth null check, no auto-reconnect. |
| Electric cannon | Server data only. The only guard: apply energy from a result only when it is our shot. No other notes. |
| `BACKEND_PORT.md` | Stop tracking. Move the few still-useful lines (paused features, backend quirks) into `CLAUDE.md`, then delete it. |
| Old docs | Delete the whole `MD/` folder (incl. `FOCUS_TIMEOUT_TOGGLE.md`; you have a copy) and `PHP/`. |
| Sample JSONs | Layout in 3.2. |
| Legacy and dead code | Delete (~800 lines). |
| Convention slips | Fix all: component lookups, `public` → `internal`, field names, `nameof`, `Debug.Log` → `GameLog`. |
| `SocketIOManager` | Split into partial files in `Managers/SocketIO/`. Same class, so no Inspector change. |
| `FishData` | **Stays in `FishManager.cs`.** Moving it was only about file size; Unity doesn't need it (it's a plain `[Serializable]` class, not a component). No `FishTypes.cs` either: the Orion fish will be different. |
| Physics 2D | You set Simulation Mode to Script. The plan makes that safe by picking fish without colliders (8.1). |
| Performance | Do 8.1–8.4. Spine setting and profiler markers dropped. |
| ASTC | Stays ASTC only. Two builds maybe later. Removed from the review. |
| Canvas split | Not in this pass. |
| Orion template | No template work. This pass only organizes. Section 10 lists what's worth keeping in mind. |
| Prod settings | Not now. Section 10 keeps the short list for later. |

---

## 2. Bug fixes

| # | Where | Problem | Fix |
|---|---|---|---|
| 2 | `SocketIOManager.OnShotResult`, end | Refunds come back in our SHOOT ack, but an opponent's refund can also arrive as a broadcast `shot_result`, and the `else` branch applies its `energy` to our cannon. | Apply `energy` only when `ownShot`. |
| 3 | `TorpedoGun` (locked target), `LazerGun` (locked fish) | They hold a `BaseFish` reference. Fish are pooled, so a reused fish could take over the lock. | Keep the target's id with the reference; an id change counts as target lost (as `TorpedoBulletView` and `AutoFishManager` already do). |
| 4 | `WinTextPopup.OnDisable` | Kills the tween, so it never returns to the pool if its parent is disabled mid-animation. | Return to the pool on disable. Unlikely today, but cheap. |
| 5 | `JackpotWheelManager.MockTrigger` / `MockResult` | Ship in builds. | Wrap in `#if UNITY_EDITOR`. |

---

## 3. Docs: delete and update

### 3.1 Delete

| File | Why |
|---|---|
| `BACKEND_PORT.md` | Tracking stops; useful lines go to `CLAUDE.md` first. |
| `Assets/Scripts/MD/`: `JackpotFishing_IntegrationGuide.md`, `NewNewNewJFMD.md`, `moreFeat.md`, `Bchanges.md`, `Frozenfeature.md`, `Refund.md`, `School_Of_Fishes.md`, `FOCUS_AUDIO_TIMEOUT_AUDIT.md`, `FOCUS_TIMEOUT_TOGGLE.md` (the whole folder) | Old backend docs; the code and `MLFGDtos.cs` are the reference now. |
| `Assets/Scripts/PHP/FishMock.php` (and the folder) | Old reference client, far behind the protocol. |
| `JSONS/DevConfig.json`, `UpdatedConfigg.json`, `InitExample.json`, `Initt.json`, `initttttt.json`, `MLFGInit.json` | Older copies of config and init. |

Each `.meta` is deleted with its file. Git keeps everything.

### 3.2 JSONs kept, organized

```
Assets/Scripts/JSONS/
  Config.json              live server config (the editor mock reads its hitboxes)
  InitJson.json            live game:init
  Samples/
    FishSpawnedExample.json
    EffectFishKillExample.json
    JoinLevelAck.json
```

Moved with their `.meta` files, so `FishManager.mockConfig` (which points at `Config.json`) keeps working.

### 3.3 CLAUDE.md updates

| Where | Change |
|---|---|
| Project status | Drop the `BACKEND_PORT.md` paragraph and the "update it every session" rule; add a short "Paused and backend quirks" list from it. |
| Backend sources | Only `JSONS/Config.json`, `InitJson.json` and `JSONS/Samples/`. Drop the `MD/` and `PHP/` lines. |
| Editor mocks | **C** plays the formation alert overlay only; **Shift+C** also runs the old `fish_clear`. Add **Space** (re-applies the screen layout). |
| Heartbeat | Focus timeout: only when `focusTimeoutEnabled` is on (off in dev). |
| Legacy | Remove the section (code deleted). |
| Gameplay UI list | `JackpotWheelManager`: the real wheel, not a placeholder. |
| Network flow | `SocketIOManager` is split into partial files (list from section 6). |
| Fish / hitboxes | Hitboxes are hit circles only; no `CircleCollider2D`s (8.1). |
| Conventions | Add the file order (7.1) and the comment and tooltip rules (7.3, 7.4), short. |

---

## 4. Dead and legacy code

All checked with a project-wide search. About 800 lines; no behavior change.

### 4.1 Legacy (old backend): nothing calls any of it

| Where | What |
|---|---|
| `Network/Legacy/` (541 lines) | `LegacyHitResultHandler`, `LegacyDtos` (whole folder) |
| `SocketIOManager` | `initFishes` field, `SendHitEvent`. `bets` stays (it's live) and moves to a "Session" header. |
| `FishManager` | `ToFishData`, `ParseFishType`, `SpawnFishFromBackend`, `FishData.duration` |
| `BaseFish`, end of file | `DeathCause`, `OnFishDespawned`, `Initialize(FishData)`, `Die`, `WaitForLastTorpedo`, `onNextTorpedoImpact`, the `deathCause` reset. `ActiveTorpedoCount` and `OnTorpedoImpact` stay. |
| `SpecialFish`, `EffectFish`, `ImmortalFish` | Their `Initialize(FishData)` overrides |
| `JackpotDragon` | `TriggerDeathSequence`, `pendingWinAmount`, `playLegacyRewards` (keeps its Spine death) |
| `EffectFish` | `SetPendingEffectBonusWins`, `GetNextRockCrabBonusWin`, `pendingEffectBonusWins`, `pendingEffectTotalBet`, `rockCrabBonusWinIndex` |
| `BulletView`, `LazerGun` | `OnFishHit`, `OnHitResult` |
| `GameLog` / `LogSettings` | `LogCategory.Legacy`, `LogSettings.legacy` (last enum entry, nothing shifts) |

### 4.2 Dead in the live code

| Where | What |
|---|---|
| `BaseGun` | `GetMuzzleTransform()` |
| `TorpedoGun` | `IsFiring` |
| `SeatRig` | `IsOccupied` |
| `ImmortalFish` | `SetBucketAnimPlaying` |
| `EffectFish` | `IgnoreExpiredCleanup` |
| `BulletView` | `RemoteInFlight` (written, never read) |
| `TorpedoBulletView`, `CrabTorpedoBulletView` | `sideAnim` (unused) and a commented-out block in `BeginPhase2` |
| `ImageAnimation` | `useSharedMaterial` (both branches do the same thing) |
| `InputManagerView` | `AdjustScreenPos` (a no-op while the camera rect is full-screen, which it is) |
| `FishManager.OnFormationAlert` | unused `message` parameter |
| `GenericObjectPool`, `LazerGun` | commented-out `print` / `Debug.Log` |

`game:fish_clear` handling is **paused, not dead**: it stays.

Removed serialized fields (`initFishes`, `FishData.duration`, `LogSettings.legacy`, `sideAnim`, `useSharedMaterial`): Unity drops their saved values silently the next time the scene or prefab is saved. Nothing to wire.

---

## 5. Convention fixes

| What | Where | How |
|---|---|---|
| `Debug.Log*` → `GameLog` | `EffectFish.PlayCoinBlast` (4×), `GenericObjectPool.ReturnToPool`, `BubbleWhirlpoolPool`, `BubbleWhirlpoolController` | Same messages, right category |
| Runtime component lookups | `BaseGun.muzzle` (`transform.GetChild(0)` on every use, per frame for the laser); `LazerGun.EnsureLaserActive` (`GetComponent<RectTransform>()`; use `fish.Rect`); `EffectFish` fallback `GetComponent<BubbleWhirlpoolController>()` mid-effect | Serialized field filled in `OnValidate`/`Awake` behind a null check, so nothing needs wiring by hand |
| `public` → `internal` | `InputManagerView.Instance`, `OrientationChange.Instance`, `HitMarkerPool.Instance`, `ImageAnimation` members, `public class` MonoBehaviours | Public serialized fields become `[SerializeField] internal` (or `private`), so Inspector values stay. Methods called by `SendMessage` and Unity interface methods stay as they need to be. |
| Field naming | `OrientationChange` (`UIWrapperPrimary`, ...), `GenericObjectPool` (`InitialCount`, `PrefabToPool`, ...), typo `bubbleCraAngularSpeedLerpDuration` in `EffectFish` | camelCase with `[FormerlySerializedAs("OldName")]`, kept permanently (prefabs only re-save their data when edited) |
| `Invoke("AnimationProcess")` by string | `ImageAnimation`, `SpecialFish` | `nameof(AnimationProcess)` |

---

## 6. Split SocketIOManager into partial files

Same class (`internal partial class SocketIOManager`), split by the sections it already has. Unity ties the component to `SocketIOManager.cs`, which stays and keeps **every serialized field**, so the scene's references and values don't change. Pure moves: no code inside a method changes.

| File (in `Managers/SocketIO/`) | Holds | Lines today (about) |
|---|---|---|
| `SocketIOManager.cs` | Fields, `Instance`, `Awake`/`Start`/`OnDestroy`, connection and auth, `Subscribe`, exit | 400 |
| `SocketIOManager.Heartbeat.cs` | Clock sync, ping/pong, missed pongs, focus timeout | 140 |
| `SocketIOManager.Init.cs` | `ApplyInit` and seats / players / capabilities from init | 200 |
| `SocketIOManager.Fish.cs` | Fish spawned / despawned / killed / clear, formation alert, freeze events | 200 |
| `SocketIOManager.Shots.cs` | `OnShotResult`, bullet fired, laser stopped, shot dedup | 250 |
| `SocketIOManager.Energy.cs` | Electric cannon | 210 |
| `SocketIOManager.Jackpot.cs` | Jackpot pools, locks, wheel | 220 |
| `SocketIOManager.Requests.cs` | `SendRequest`, FIRE / SHOOT / LASER_STOP / freeze / boost / JOIN_LEVEL, acks, request-limit backoff | 350 |

Exact cut lines follow the code (the line counts are estimates). `AuthTokenData` moves to `MLFGDtos.cs`. `SocketIOManager.cs` itself also moves into `Managers/SocketIO/` with its `.meta`, so the scene reference holds.

---

## 7. Organizing: order, comments, tooltips

### 7.1 One order for every file

1. `using`s
2. Header comment (1–2 lines): what the class is for
3. Constants
4. `Instance`
5. Serialized fields under `[Header]`s, each with a `[Tooltip]`
6. Private state, grouped by feature, one comment line per group if needed
7. Properties
8. Unity methods in call order: `Awake`, `OnValidate`, `OnEnable`, `Start`, `Update`/`LateUpdate`, `OnDisable`, `OnDestroy`
9. Methods grouped by feature in `#region Name` (replaces today's mix of `#region` and `// ---- X ----` banners)
10. Private helpers inside the region they serve
11. Editor-only code last, inside `#if UNITY_EDITOR` (gizmos, mocks)
12. Small companion types (enums, `[Serializable]` settings) at the bottom

### 7.2 Files out of order today

| File | What moves |
|---|---|
| `SocketIOManager` | Handled by the split (6). Mid-file fields (`FireIntervalMargin`, `HandledShotMemory`/`handledShots`, `sentFishTypes`) and the `OwnWheel` class go to the top of their partial. `MockStepEnergy` to the editor block. |
| `FishManager` | Constants mid-file (`KilledDespawnGrace`, `UnfreezeToleranceMs`, `MockSource`) to the top. Editor mock block (between freeze and star coin code) to the end. `FishData` and friends stay at the bottom. |
| `BaseFish` | Editor gizmos from the top to the end. Constants (`MaxPendingDeathSeconds`, `DefaultDashLifespanMs`, `DefaultHitboxRadius`) to the top. |
| `TorpedoGun` | Fields interleaved with headers; `Awake` and `Fire()` near the end; emoji comments, double blank lines |
| `LazerGun` | `LockedFish` property mid-file |
| `EffectFish` | Variant constants inside the field list |
| `FishTideManager` | `Update` before `Start`; shot-hold constants and state mid-file |
| `RewardEffectsManager` | `DefaultFishWinTextSize` after `Awake` |
| `AutoFishManager` | `pauseReasons`, `IsPaused` mid-file |
| `ImmortalFish` | Private field above the serialized ones |
| `SpecialFish`, `JackpotFish` | Comments that only repeat the class name |

Every other file is checked against 7.1 during the pass too; this table is only where it's clearly off.

### 7.3 Comments

**Rules:** one line by default; two or three only when the why needs it (a server quirk, a race). Say why, not what the code does. No history ("was X before", dates). Use today's names (`UIManager` → the new managers, ML-FG → ML-JF).

| Where | Change |
|---|---|
| `JackpotWheelManager` header (12 lines) | 2 lines |
| `FishManager.ClearFish` (9) | 2 lines, marked paused |
| `FishTideManager` shot hold (8) | 2 lines |
| `UIManager` (5), `BetBalanceManager` (6), `RoomFreeze` (8) headers | 2–3 lines |
| `SocketIOManager.OnShotResult` inline | Keep the why ones (dedup, effect fallthrough), drop the rest |
| "ML-FG" in `SocketIOManager`, `FishManager` | ML-JF |
| "from changes.md" in `SocketIOManager` | Drop (doc deleted) |
| `GameLog` header: Balance "ledger reservations" | "Server balance updates and acks" |
| Any comment pointing to `BACKEND_PORT.md` or `MD/` | Drop the pointer, or keep the one fact it pointed to |

### 7.4 Tooltips

**Style:** what it is, then the unit (px, world units, seconds, × normal), and what empty or 0 means. Name the scene object it expects when that helps. Under ~100 characters.

| Field | Fix |
|---|---|
| `GunManager.bgRect` | "Area that turns taps into aim points. Empty = the playfield." (taps aim anywhere now) |
| `LogSettings.infoLogsInReleaseBuilds` | "Info logs in non-development builds. Off for prod." (no more host forwarding) |
| `LogSettings.balance` | "Server balance updates and acks." |
| `ImageAnimation.AnimationSpeed`, `FishData.animationSpeed` | Tooltip only, no math change: "1 = the whole loop in frameCount/24 s; higher is faster." |
| `FishManager.enableMockSpawning` + header | "Editor only: test keys (see CLAUDE.md)." |
| `FishManager.effectFishPool` | "Torpedo crab, sea anemone, thunder shark." |
| `OrientationChange` wrappers | "Playfield (Parent1): fish, bullets, effects." / "UI (Parent2): HUD and popups." |
| `AutoFishManager.fishViews` | "Fish cards in priority order (last = shot first)." |
| `JackpotWheelManager.wheelHideSeconds` | Add one |
| Units missing | `TorpedoBulletView.phase2Speed`/`hitDistance` and the crab copies, `RewardEffectsManager.floatingTextJitterX/Y`, `LazerGun.maxLength` (says screen px, is divided by canvas scale), `SimpleGun.recoilDistance` |

All other tooltips get a read for the same style while the file is being reordered.

---

## 8. Performance

No change to gameplay or hit results in any of these.

### 8.1 Pick fish by hit circles; remove the fish colliders

**Your question: are there colliders as well as hit circles?** Yes. Nothing is drawn (the circles you see are Scene-view gizmos, Editor only). Each fish has its hit circles as plain math (`GetHitCircles`), which bullets, torpedo/laser aim and the on-screen check use. On top of that, `BaseFish.PlaceColliders` copies the same circles into `CircleCollider2D` components every frame. Those colliders have one user: **tapping a fish with the torpedo or laser** (`InputManagerView.RaycastFish`).

**Why it matters with Script mode:** with Simulation Mode = Script and Auto Sync Transforms off, Unity no longer moves colliders to follow their fish. Taps would test where the fish *were*. On a phone the touch fallback (`NearestShootableFish`, which uses hit circles) mostly hides it, but a tap can pick the wrong fish, and a mouse click on desktop has no fallback. Also, `ProjectSettings/Physics2DSettings.asset` on disk still says FixedUpdate (`m_SimulationMode: 0`); **File → Save Project** writes your change.

**Fix:** pick with the hit circles directly (exact hit first, then the existing touch slack) and stop creating colliders. One source of truth for hitboxes, no per-frame collider work, and the physics setting no longer matters. The prefab's disabled `BoxCollider2D` stays untouched. Test: lock fish with the torpedo and laser, by tap and by click, including fish under other fish.

### 8.2 JSON work on every socket event

| Where | Fix |
|---|---|
| `Subscribe` re-serializes every inbound event (`RawJson`) even when nothing logs it | Keep the `JToken`; build the string only when a log prints |
| `SendShoot` serializes every SHOOT ack with a hit, only to log it | Same, lazily |
| `ApplyAckBalance` calls `ack.ToString()` on every miss | Only when Balance logs are on |
| `GameLog.Info($"...")` in kill / despawn / balance paths builds the string before the category check | `GameLog.IsOn` check first on hot paths |

### 8.3 Hit circles once per frame, bullet early-out

| Fix | Where |
|---|---|
| Cache each fish's circles per frame (`Time.frameCount`); viewport check, bullets and picking reuse them | `BaseFish.GetHitCircles` |
| Bullet skips a fish when it's farther from the head than the fish's reach (largest segment offset + radius) | `BulletView.FindHitFish`, reach set in `BaseFish.SetSegments` |
| Path keyframe search starts from the last index instead of 0 | `ServerPath.GetDistanceFromKeyframes` |

### 8.4 Small garbage every frame

| Where | Fix |
|---|---|
| `foreach` over `GetActiveFishes()` in `TorpedoGun`, `LazerGun`, `GunModeManager`, `AutoFishManager` (boxes the enumerator) | Index `for` loop |
| `FishTideManager` `RemoveAll` with a lambda every frame | Backwards `for` loop |
| `ImageAnimation.SetAnimationData` `new List<Sprite>` per spawn | Reuse the list |
| `GenericObjectPool.ReturnToPool` `List.Contains` + `Remove` | `HashSet` for in-use items |
| `Camera.main` in 9 places (`LockRing`, `TorpedoBulletView`, `InputManagerView`) | Cache once |

### 8.5 Dropped: Spine "Update When Invisible"

Checked: that setting only kicks in when a graphic is culled, and only a `RectMask2D` culls. The fish sit under a normal `Mask`, so they're never culled and the setting does nothing for them. Not worth a scene edit.

---

## 9. Order of work

One commit each. The game should run the same after every step.

| Step | What | Editor check for you |
|---|---|---|
| 1 | Bug fixes (section 2) | Torpedo / laser lock still works |
| 2 | Delete legacy and dead code (4) | Play once; Unity drops removed fields silently |
| 3 | Docs: delete (3.1), JSON folder (3.2) | Mock **M** still spawns (it reads `Config.json`) |
| 4 | Convention fixes (5) | Inspector values on `OrientationChange` and the pools are kept |
| 5 | Split `SocketIOManager` (6) | Connects and plays as before |
| 6 | Organize every file: order, comments, tooltips (7), one commit per folder | None |
| 7 | Performance: 8.2, then 8.1, then 8.3, then 8.4 | Picking test from 8.1 |
| 8 | `CLAUDE.md` updated last (3.3), so it describes the finished state | None |

---

## 10. Not in this pass

**Before a production build** (later):
- `SocketIOManager.focusTimeoutEnabled` on.
- `LogSettings.payloads` off; `infoLogsInReleaseBuilds` already off now.
- Player Settings → Stack Trace for Log and Warning: None.
- `SocketIOManager.testToken` holds a real token in `MainScene.unity` (Editor only, but in git history). Clear it or rotate it.

**Skipped on purpose:** focus timeout rework, auth null check, profiler markers, Spine invisible setting, `AnimationSpeed` math, auto-reconnect, canvas split, ASTC/DXT builds, `FishData` file move, `FishTypes` constants, template folders and asmdefs.

**For the Orion game, worth knowing (no work now):** the shared part is the server clock and paths, fish movement and hit circles, bullets and guns, pools, logging and the JS bridge. Jackpots, effect fish, immortal fish, halls, the wheel and the help pages are Jili-specific. After this pass the shared files will already be clean, so the clone can start from them as they are.

---

## 11. Open questions

Answered 2026-12-16. Still open: how to commit (one commit or one per step), decided before work starts.
