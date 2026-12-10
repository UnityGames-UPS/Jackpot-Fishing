# Jackpot Fishing: Code Review and Cleanup Plan

Review of the whole client on 2026-12-09. Nothing in the code was changed. This file only describes and suggests.

Each section stands alone, so read them in any order. Section 10 is the step-by-step plan that ties them together.

1. [Short version](#1-short-version)
2. [Is this production-quality code?](#2-is-this-production-quality-code)
3. [Legacy code still in the project](#3-legacy-code-still-in-the-project)
4. [What is still open in BACKEND_PORT.md](#4-what-is-still-open-in-backend_portmd)
5. [Backend docs, PHP file and sample JSONs: what to keep](#5-backend-docs-php-file-and-sample-jsons-what-to-keep)
6. [Splitting UIManager](#6-splitting-uimanager)
7. [Splitting SocketIOManager](#7-splitting-socketiomanager)
8. [Performance: canvases and scripts](#8-performance-canvases-and-scripts)
9. [Code organization and template for future fish games](#9-code-organization-and-template-for-future-fish-games)
10. [Step-by-step plan](#10-step-by-step-plan)

---

## 1. Short version

- **The game logic is solid.** The hard parts of a multiplayer fish game are done well: the server clock, server fish paths, the room freeze, a balance that only ever comes from the server, and pooling.
- **The problem is size, not correctness.** `UIManager` (1,623 lines + 2 partial files) and `SocketIOManager` (1,792 lines) each do 5 or more jobs. They also call each other in both directions.
- **About 700 lines of legacy code can be deleted** with no behavior change. Nothing calls any of it (section 3).
- **7 backend docs, the "PHP" file and 6 of the 11 JSONs are outdated** and can go (section 5).
- **Performance:** the first profile shows the UI is cheap (about 0.1 ms a frame) and **scripts are the bigger cost** (2–4 ms in the Editor). Splitting the canvases is now a "nice to have". The script fixes (Spine, bullet hit checks) matter more. Profile a busy frame before changing anything (section 8).
- **For the template:** split the code into a `Core/` folder (the same in every fish game) and a `Game/` folder (this game's features). It mostly means moving files, not rewriting them (section 9).

---

## 2. Is this production-quality code?

### What is good (keep doing this)

| Area | Why it's good |
|---|---|
| Balance | Shown only from server values, never calculated locally. This is the most important rule in a real-money game, and it's followed everywhere. |
| Clock and fish paths | `ServerClock`, `ServerPath` and `RoomFreeze` are small, separate and well explained. Fish events wait until the clock is synced (`RunWhenClockReady`). |
| Network parsing | Every event goes through one `Subscribe` that tolerates strings, `{ payload }` wrappers and handler crashes, and logs the raw JSON. |
| Duplicate results | `shot_result` vs SHOOT ack deduped by `shotId`; `Kill()` is safe to call twice; pooled fish are compared by id. These are the bugs most fish games ship with. |
| Request limits | The backoff after "Too many requests" protects the server and the player. |
| Pooling | Everything that spawns is pooled. Raycast targets are already off on fish, bullets and effects. |
| Logging | Categories, raw JSON on every log, nothing logged in release, and the token is never logged. |
| Inspector | Tooltips on almost every field, grouped by headers. |

### What needs work (by priority)

| # | Issue | Why it matters | Where it's handled |
|---|---|---|---|
| 1 | **No auto-reconnect.** Any short network drop (a phone switching Wi-Fi to 4G) ends the session, and the only button quits. | Most important for players. On mobile this will happen often. | Already in BACKEND_PORT ("Todo (later)"). Worth doing before launch. |
| 2 | **Test `hitChance` values** in `Config.json` (0.3333 on 4 fish). | Must not reach production. | Restore before release (values in `CLAUDE.md`). |
| 3 | **Two god objects** (`UIManager`, `SocketIOManager`) that call each other. Game state (balance, bet index, gun mode) lives in the UI and the network code reads it back from there. | Every new feature makes them bigger. Harder to reuse as a template. | Sections 6 and 7 |
| 4 | **Fish type names are typed in many places**: `"king_squid"`, `"treasure_bowl"`, `"torpedo_crab"`, etc. appear in `EffectFish`, `ImmortalFish`, the paytable, the torpedo default list and the coin blast list. | A typo or a server rename breaks things without any warning. | Section 9 (one `FishTypes.cs` file) |
| 5 | **No automated tests.** `ServerClock`, `ServerPath`, `RoomFreeze` and `GunTier` are pure logic with no Unity scene needed. | The freeze and time math is the most fragile code here. A few Edit Mode tests (Unity Test Framework) would protect it. | Optional, phase 5 |
| 6 | Host `nameSpace` is ignored (always `/playground-multiplayer`). | Fine today; breaks if the host ever needs a different one. | BACKEND_PORT "Todo" |
| 7 | Fish code reads the UI: `BaseFish` asks `UIManager` which gun is active to dim fish ([BaseFish.cs:262](Assets/Scripts/Fish/BaseFish.cs#L262)). | Fish shouldn't depend on UI. Fixed by section 6 (gun mode moves out of UI). | Section 6 |
| 8 | Small things: `InfoBtn` gets its listener added twice in `UIManager.Start` (harmless), `HandeGameInit` typo, `#region LEftpanel`, `OnClickClosePopup` crashes if a popup isn't assigned while other methods null-check, `GenericObjectPool` uses `Debug.LogError` and an O(n) `List.Contains` on every return. | Tidiness. | Phase 3 cleanup |

**Verdict:** the logic is at production level. Before launch, do #1 and #2. The structure (#3, #4) matters for using this game as a template; it's not urgent for this game.

---

## 3. Legacy code still in the project

"Legacy" here means code written for the **old backend**, where the client sent a `HIT` request and got a `hitResult` back. The new backend works differently (FIRE + SHOOT → `shot_result`), and all of that is already handled by the new code. **Nothing in the game calls any of the code below.** It was kept only "so it compiles" and as a reference.

I checked each item against the new code. Every animation the old code played has a new version now (treasure bowl bucket, immortal speed boost, effect fish deaths, rainbow win, coins). The one exception is the jackpot dragon (see item 7).

### Safe to delete

| # | Where | What it did on the old backend | Why it's safe to delete |
|---|---|---|---|
| 1 | [Network/Legacy/LegacyHitResultHandler.cs](Assets/Scripts/Network/Legacy/LegacyHitResultHandler.cs) (382 lines) | Read the old `hitResult` and decided everything: which fish dies, coins, rainbow win, effect fish deaths, waiting for torpedoes, dragon death. Also spawned fish that didn't move. | Nothing creates or calls this class. `SocketIOManager.OnShotResult` + `FishManager` do all of it now. |
| 2 | [Network/Legacy/LegacyDtos.cs](Assets/Scripts/Network/Legacy/LegacyDtos.cs) (163 lines) | The old JSON shapes: `Root`, `Payload`, `HitEvent`, `Fish`, `InitFishGroup`, `Multipliers`, ... | Only used by #1 and #3. Its comment says the paytable uses it. That's no longer true: the paytable reads `MLFGFishInfo`. |
| 3 | [SocketIOManager.cs:36-40](Assets/Scripts/Managers/SocketIOManager.cs#L36-L40), the `initFishes` field | Old fish payout data, shown in the Inspector. | Never read. **Note:** `bets` sits under the same "Paused features (old backend)" header but is **live**. Keep `bets`, move it out of that header. |
| 4 | [SocketIOManager.cs:1693-1697](Assets/Scripts/Managers/SocketIOManager.cs#L1693-L1697), `SendHitEvent` | Sent the old `HIT` request. Now only logs a warning. | Nobody calls it. |
| 5 | [FishManager.cs:1200-1243](Assets/Scripts/Managers/FishManager.cs#L1200-L1243): `ToFishData`, `ParseFishType`, `SpawnFishFromBackend`; plus `FishData.duration` ([L1271](Assets/Scripts/Managers/FishManager.cs#L1271)) | Spawned a fish with no path (it didn't move) and stored its lifespan. | Only #1 calls them. `duration` is written but never read. |
| 6 | [BaseFish.cs:993-1044](Assets/Scripts/Fish/BaseFish.cs#L993-L1044), the "OLD BACKEND" block | `DeathCause` (how the fish died), `OnFishDespawned` (old name of the release callback), `Initialize(FishData)` (old spawn), `Die()`, `WaitForLastTorpedo` (run something after the last torpedo lands). | Only #1 and #7 use them. Also remove the `onNextTorpedoImpact` list ([L92](Assets/Scripts/Fish/BaseFish.cs#L92)), which only `WaitForLastTorpedo` fills, and the `deathCause` reset ([L785](Assets/Scripts/Fish/BaseFish.cs#L785)). **Keep** `ActiveTorpedoCount` and `OnTorpedoImpact()`: the torpedo and `EffectFish` still use them. |
| 7 | [JackpotDragon.cs:15-28 and 52-56](Assets/Scripts/Fish/JackpotDragon.cs#L15-L56): `TriggerDeathSequence`, `playLegacyRewards`, `pendingWinAmount` | Played the coins and the rainbow win **after** the dragon's death frames. | On the new backend `FishManager.PlayKillPayout` already plays the rainbow and coin blast for the dragon. **Keep** `PlayDeath` (the death frames still play). The "dragon mega win" stays a Todo waiting on art. |
| 8 | [EffectFish.cs](Assets/Scripts/Fish/EffectFish.cs): `SetPendingEffectBonusWins`, `GetNextRockCrabBonusWin`, `pendingEffectBonusWins`, `pendingEffectTotalBet`, `rockCrabBonusWinIndex` ([L184-186](Assets/Scripts/Fish/EffectFish.cs#L184-L186), [L1614-1634](Assets/Scripts/Fish/EffectFish.cs#L1614-L1634)) | Old per-torpedo bonus wins for the torpedo crab. | `GetNextRockCrabBonusWin` is never called, so this list is always empty. **Keep** `SetPendingWinAmount` (the new path uses it; it can become `private`). |
| 9 | `Initialize(FishData)` overrides in [SpecialFish.cs:8-12](Assets/Scripts/Fish/SpecialFish.cs#L8-L12), [EffectFish.cs:238-242](Assets/Scripts/Fish/EffectFish.cs#L238-L242), [ImmortalFish.cs:54-58](Assets/Scripts/Fish/ImmortalFish.cs#L54-L58) | Old-spawn versions of the same setup. | Each one has a matching `OnServerSpawned()` that the new spawn uses. |
| 10 | [BulletView.cs:311-320](Assets/Scripts/Gun/BulletView.cs#L311-L320), `OnFishHit` | Physics hit on an old-spawned fish. | Nobody calls it. Bullets hit via `ContainsServerPoint`. |
| 11 | [LazerGun.cs:498-499](Assets/Scripts/Gun/LazerGun.cs#L498-L499), `OnHitResult` | Empty. Called by #1. | Empty and unused. |
| 12 | `LogCategory.Legacy` ([GameLog.cs:13](Assets/Scripts/Util/GameLog.cs#L13)) and the `legacy` toggle ([LogSettings.cs:31-32, 55](Assets/Scripts/Managers/LogSettings.cs#L31-L55)) | Log switch for the old code. | Unused once #4 and #5 are gone. `Legacy` is the last entry in the enum, so removing it doesn't shift the other toggles. |

### Not dead, keep for now

| Where | Why it stays |
|---|---|
| [BaseFish.cs:161](Assets/Scripts/Fish/BaseFish.cs#L161), disabling the prefab `BoxCollider2D` | The fish prefabs still have that box. Remove this line only after the prefabs are cleaned up (BACKEND_PORT "optional prefab tidy"). |
| `EffectFish` internal names `RockCrab` / `BubbleCrab` / `BlueFish` | Not old-backend logic, just old names (= `torpedo_crab` / `sea_anemone` / `thunder_shark`). Rename later for clarity. **When renaming a serialized field, add `[FormerlySerializedAs("oldName")]`**, or its Inspector value is lost. |
| `ResolveTemplate` falling back to the server's `variant` | Harmless fallback; the server still sends `variant`. |

### What deleting it costs

- About **700 lines** removed, in one commit. Delete #1 and #2 first (they are the only callers), then the rest.
- **No scene or prefab wiring is lost.** Three serialized fields disappear (`initFishes`, `FishData.duration`, `LogSettings.legacy`). None of them held data the game uses, and Unity drops them silently.
- Afterwards, update the "Legacy (old backend)" paragraph in `CLAUDE.md` and the related lines in `BACKEND_PORT.md`.

---

## 4. What is still open in BACKEND_PORT.md

You said you tested the game and you're happy with it. Here is everything the port doc still lists as open, sorted so it's clear what is really left. The rest can be marked **Done**.

### A. "Done (needs testing)". You've tested it, so mark these Done

Effect fish kills from `shot_result`, splash `REWARD` items, the 4 refund items, freeze holding queued fish, and `game:fish_clear` (still "untested against the live server": mark it Done once you've seen a real fish tide).

### B. Small code tasks (no art needed)

| Task | Size |
|---|---|
| Delete the legacy code (section 3) | Small |
| `LASER_STOP`: check live whether the server acks it. If not, stop waiting for an ack (removes a 5 s timeout warning per stop). | Tiny |
| Show freeze rejection messages to the player (`UIManager.OnFreezeRejected`) | Small |
| Use the host's `nameSpace` when it isn't empty (check what the host sends first) | Tiny |
| **Auto-reconnect** (section 2, #1) | Medium, most valuable |
| Split `UIManager` / `SocketIOManager` (sections 6, 7) | Medium |
| Optional, the guide asks for them: `MISS_GATE` bubble hit effect, coins/wins on opponents' kills, floating score at `aimTarget`. Decide if you want them; otherwise drop them from the list. | Small each |

### C. Waiting on art (TODO(art) hooks already exist in code)

Jackpot win modal and bar art, wheel art (slice labels, spin, ease to the result), energy boost sound and 2340-wide blast, freeze screen effect, `rewardLabel` win banners and rainbow variants, jackpot fish and dragon mega win, formation (fish tide) banner, laser impact effect (`BaseFish.PlayLaserImpact` is empty).

### D. Inspector work and tuning (you, in the Editor)

Hitbox tuning against the art (`hitboxRadius` / `segments`), `FishData.pivot` per fish and `JackpotDragon.deathPivot`, `ImmortalFish.bucketOrigin`, gun tier sprites, unwired paytable / Special-tab texts, the auto fishing panel, and the optional fish prefab collider tidy.

### E. Waiting on the backend

- Energy scaled to the bet for every weapon (a torpedo reports bet × 4). Retest the bar after their fix.
- `userCooldownExpiresAt` in init, and the freeze cooldown enforced across rejoin.
- `segments` applied to every fish in hit tests, not only the dragon.
- Treasure bowl multipliers per hall.
- Open questions 1–4, 6, 8, 9, 13, 14 (a–d), 17 (c–d), 18 (d–e), 19b, 20 (b, e, f, g, j, k, l), 21 and 22. Many are probably answered by now. Clean the list with the backend dev in one call and delete what's resolved.
- Restore the real `hitChance` values before release.

### F. Out of date in BACKEND_PORT.md itself

- The Done table says the on-screen test uses a "1920×1080 playfield". It's 2340 now.
- Question 24 (the 2047 map) is resolved: the map is 2340.
- The 2026-12-08 entries mention `DevConfigCopy.json`, which no longer exists (there's a `DevConfig.json`).
- The session log is very long (most of the file). Suggestion: move everything before 2026-12-01 into `Docs/BACKEND_PORT_HISTORY.md` and keep only the last week here.

---

## 5. Backend docs, PHP file and sample JSONs: what to keep

All of these sit inside `Assets/`, so Unity imports each one and gives it a `.meta` file. Docs don't need to be in `Assets/`. **Git history keeps every deleted file**, so deleting is safe and reversible.

### Backend docs (`Assets/Scripts/MD/`)

Everything in them is now built, and what the client really does (including the live payload shapes, which often differ from these docs) is in `BACKEND_PORT.md` and `Network/MLFGDtos.cs`.

| File | What it is | Suggestion |
|---|---|---|
| `JackpotFishing_IntegrationGuide.md` | Core protocol (FIRE/SHOOT, spawns, clock) | Replace with one short `Docs/BACKEND_PROTOCOL.md` (see below), then delete |
| `NewNewNewJFMD.md`, `moreFeat.md` | Halls, jackpots, fish payloads (2026-11-04). Some names are already wrong (e.g. `CLAIM_ENERGY_BOOST`, `game:energy_boost_claimed`) | Delete |
| `Bchanges.md`, `Frozenfeature.md`, `Refund.md`, `School_Of_Fishes.md` | One feature each, all implemented | Delete |
| `FOCUS_AUDIO_TIMEOUT_AUDIT.md` (1,136 lines) | Not a backend doc: a generic checklist for focus / audio / timeout handling | Move to `Docs/` if you'll use it for the next games, else delete |

**The one doc worth having instead:** `Docs/BACKEND_PROTOCOL.md`, about 150 lines. It's a table of every event and request (name, direction, the fields the client actually reads, live-confirmed or not), plus the outcomes (`KILL`, `REWARD`, `MISS_GATE`, `REFUND`). It's the same for every fish game on this backend, so it's the first page of the template docs. I can generate it from `MLFGDtos.cs` + `BACKEND_PORT.md`.

### `Assets/Scripts/PHP/FishMock.php`

It's not actually PHP. It's a **React / TypeScript** web client saved with a `.php` name (last changed 2026-10-23). It knows only `MISS_GEOMETRY`, `MISS_GATE` and `KILL`: no `REWARD`, `REFUND`, `JOIN_LEVEL`, freeze or energy boost. **Delete it.** `CLAUDE.md` calls it "the backend's reference client"; remove that line too.

### Sample JSONs (`Assets/Scripts/JSONS/`)

| Keep | Why |
|---|---|
| `Config.json` | The live config. The scene uses it (`FishManager.mockConfig`). The only one with `mapBounds`. |
| `InitJson.json` | The live `game:init` the code comments point to |
| `FishSpawnedExample.json`, `EffectFishKillExample.json`, `JoinLevelAck.json` | Small, live-captured, still accurate |

| Delete | Why |
|---|---|
| `DevConfig.json`, `UpdatedConfigg.json` | Older copies of the config (no `mapBounds`) |
| `InitExample.json`, `Initt.json`, `initttttt.json`, `MLFGInit.json` | Older captures of `game:init` |

---

## 6. Splitting UIManager

### What it does today

`UIManager` is 1,623 lines, plus `UIManager.Paytable.cs` (328) and `UIManager.SeatMarker.cs` (47). It has **8 jobs**:

| Job | ≈ lines |
|---|---|
| Balance and bet (+/-, `CanAffordShot`, low-balance popup) | 150 |
| Gun mode (Target Lock / Torpedo buttons, gun cost, torpedo fish dimming) | 130 |
| Energy boost button, bar and full-screen blast | 170 |
| Freeze button, cooldown and screen overlay | 140 |
| Jackpot bar, top panel info boxes, pool amounts, jackpot wheel | 330 |
| Win / refund floating text, rainbow win, coin blast | 80 |
| Popups, left menu, sound, quit, focus | 200 |
| Help pages + paytable | 120 + 328 |

### Suggested split: 3 new managers, UIManager keeps the "shell"

| Manager | Takes over | Why this grouping |
|---|---|---|
| **`PlayerHudManager`** (new) | Balance, bet +/-, gun mode buttons, gun cost, `CanAffordShot`, torpedo dimming. The **state** (balance, bet index, gun mode) goes into a small plain C# class (no Inspector), like `ServerClock` already is. | This is game state, not UI. `SocketIOManager`, the guns and `BaseFish` read it, so they stop depending on `UIManager`. |
| **`JackpotUIManager`** (new) | Jackpot bar, top panel, pool amounts, wheel | Biggest single feature (330 lines), and the one most likely to differ in the next game |
| **`PowerUpUIManager`** (new) | Freeze button + cooldown + overlay, energy boost button + bar + blast | Two small buttons that work the same way (a button, a pending request, a cooldown or charge) |
| **`UIManager`** (kept) | Popups, left menu, sound, quit, focus, help pages, paytable, seat marker, win/refund text, rainbow and coin blast | What's left is plain "screen" UI. About 600 lines + the paytable partial. |

After the split, `SocketIOManager` calls `PlayerHudManager.Instance.ApplyServerBalance(...)`, `JackpotUIManager.Instance.ShowJackpotWheel(...)` and so on. That's about 85 call sites to update, across 11 files. All of them are simple renames.

### The catch: Inspector wiring

When serialized fields move to a new component, Unity can't carry their values over, so those references must be wired again in `MainScene`. For the jackpot tiers that's 3 tiers × 10 fields. Two ways to avoid doing it by hand:

1. **A one-time Editor script** (safe, recommended): a menu item that copies each field by name from `UIManager` to the new component with `SerializedObject`. You run it once, check the Inspector, then delete the script.
2. **Partial files first:** split `UIManager.cs` into `UIManager.Jackpot.cs`, `UIManager.Freeze.cs`, ... (like `Paytable` already is). Zero Inspector changes and smaller files, but it's still one big component. A good first step if you want zero risk now and the real split later.

---

## 7. Splitting SocketIOManager

You're right that a multiplayer game needs a lot of network code. But about a third of this file is **plumbing** that knows nothing about fish (connecting, sending a request, waiting for its ack, the heartbeat). That part is exactly what every future fish game will copy unchanged.

### Suggested split

| Piece | Takes over | ≈ lines |
|---|---|---|
| **`SocketConnection`** (new, plain C# class owned by `SocketIOManager`) | Open + auth, `Subscribe`, payload unwrapping, `SendRequest` + ack timeout, `IsRejected`, `ReadNumber`, request-limit backoff, recent-request log, heartbeat and missed-pong counting, background timeout, close. It tells `SocketIOManager` what happened through a few callbacks (connected, disconnected, heartbeat lost). | 550 |
| **`SocketIOManager`** (kept, same name and GameObject `SocketManager` for the JS bridge) | Registering events, `ApplyInit`, fish events, FIRE / SHOOT / `shot_result`, laser stop, players joining and leaving, `JOIN_LEVEL` | 700 |
| `SocketIOManager.Freeze.cs` (partial) | FREEZE request, `room_frozen` / `room_unfrozen` | 100 |
| `SocketIOManager.EnergyBoost.cs` (partial) | Energy state, `GET_ENERGY_STATE`, `ENERGY_BOOST`, boost broadcast | 200 |
| `SocketIOManager.Jackpot.cs` (partial) | Pools, jackpot win, wheel trigger / spin / result | 180 |

**Why partial files for the features:** no Inspector change and no change for any caller. Each feature lives in its own file, so a new game without a jackpot simply leaves that file out (plus its subscribe lines).

**Why `SocketConnection` is a plain class:** `SocketIOManager` passes it the 4 settings it needs (URL, token, ack timeout, namespace), so no Inspector field moves. This is also where **auto-reconnect** belongs. Build it here once and every future game gets it.

---

## 8. Performance: canvases and scripts

### 8.1 What the first profile showed (2026-12-09)

One Editor Play-mode capture (Mac, about 38,000 frames). The selected frame had the **help page open**, with its animated fish.

| What | Result | What it means |
|---|---|---|
| UI (Canvas) module: Layout + Render | Mostly **under 0.1 ms**, spikes about 0.25–0.3 ms | Canvas rebuilds are cheap today. They are about 2–5% of a frame. |
| CPU Usage: Scripts (blue) | About **2–4 ms** a frame, spikes up to about 10 ms | **This is the bigger cost.** See 8.6. |
| CPU Usage: big olive / yellow base | Most of the frame | Editor overhead and VSync waiting, not the game |
| Batches (draw calls) | Canvas2 **44**, Canvas1 25 (69 total) | Canvas2 has fewer vertices (2,210 vs 5,304) but more batches, because of the help page (below) |

**Why Canvas2 was high:** the help page shows every fish, and each fish uses its own sprite sheet, so almost every fish costs its own draw call. The fish also animate, so all of Canvas2 (the HUD, gun rig and top bar too) rebuilt every frame while the page was open. This is a menu moment, not gameplay, so it matters little. It is still a good reason to give the popups their own canvas (8.4).

**Caveats:**
- These are Editor numbers on a Mac. A phone running WebGL is easily 5–10× slower, so 0.1 ms here is about 1 ms there. Batches also hurt more on phones.
- 2–4 ms of scripts is fine on its own: a phone has 16.6 ms per frame at 60 fps. The real test is the WebGL build on a mid-range phone.

**Still to capture (before changing anything):**
1. The same UI Details view during **normal gameplay with every menu closed**, with lots of fish and firing. If Canvas2 drops to about 10–15 batches, the HUD is fine. If not, expand Canvas2 and read the **Batch Breaking Reason** column.
2. **A tall CPU spike in Hierarchy view**, sorted by Total and expanded a few levels. Look for `Spine` / `SkeletonGraphic`, `BulletView`, `BaseFish`, `DOTween`. This says which fix in 8.6 is worth the most.
3. **Close the help page and check that the UI graph drops.** If it doesn't, the help animations keep running while hidden.
4. Ideally, the WebGL build on a phone (Development Build + Autoconnect Profiler).

How to export for review: Profile Analyzer → Pull Data → filter → Export `.csv` (the `.data` file is Unity's binary format and can't be read outside the Profiler).

### 8.2 How canvases work, in short

Unity draws everything inside one canvas together. **When anything inside a canvas changes** (a fish moves, a sprite frame changes, a text changes), Unity rebuilds the drawing data for **that whole canvas**. A child canvas (a `Canvas` component on a child object) is rebuilt on its own, so changes inside it don't touch the rest.

**Child canvases cut rebuild time, not draw calls.** Unity can't merge draw calls across a canvas boundary, so a split usually adds a few draw calls (often 0–2 per new canvas, since fish, bullets and FX use different textures anyway).

**What actually cuts draw calls:**
- **Sprite Atlases.** Pack sprites that are drawn next to each other (HUD icons, help page fish thumbnails, coins) into one atlas, so they share a texture.
- **No texture "sandwiches".** If A and B use the same atlas but an object with another texture sits between them in the hierarchy (and overlaps them), they can't batch.
- **Fewer Masks and RectMask2Ds.** Each mask adds draw calls.
- **TextMeshPro:** one font asset and material where possible. Each font or material variant is its own draw call.
- **Spine:** each skeleton is at least one draw call. Multiple Canvas Renderers (`BG (1)`) means one per attachment group.
- **Find the real cause:** expand a canvas in the Profiler's UI Details and read **Batch Breaking Reason**, or step through the **Frame Debugger**.

### 8.3 What the scene has now

- **Canvas1** (one canvas for the whole playfield): the background Spine (animates every frame), every fish (moves every frame), every bullet, coins, popups, the full-screen electric Spine and about 20 effect containers.
- **Canvas2** (all UI): the gun rigs (the cannon rotates every frame while aiming), the top jackpot bar (pool numbers roll), the side buttons, the auto fishing panel (172 objects), the help panel (192 objects) and all popups.

So every frame, Canvas1 rebuilds everything, and Canvas2 rebuilds the whole UI just because a cannon turned.

### 8.4 Suggested canvas layout

Add a `Canvas` component to each group below. Each group is a new empty child, and the existing objects move under it **in the same order**. The roots, `Parent1` / `Parent2` and `OrientationChange` stay as they are.

```
Canvas1 / Parent1
  BG Canvas       ← BG (1)
  (InputManager)  ← stays here, needs Canvas1's raycaster
  Fish Canvas     ← LazerBlastBGAnim, FishContainer, FishAnimParent
  Bullet Canvas   ← BasicBulletsPoolParent, TorpedoBulletsPoolParent, CrabTorpedoParent,
                    HitMarkerContainer, TorepedoLockImage, CrosshairImage
  FX Canvas       ← all blast / electric / coin / rainbow / bucket / refund containers,
                    the 1/3/4/24 Coins pools, ElectricFullScreenSpineAnim, FreezeDummyPanel

Canvas2 / Parent2
  GunRig Canvas   ← GunRigsParent (+ the GunRig instance)        [needs GraphicRaycaster]
  HUD Canvas      ← OverlayUIPanel, Left Panel                    [needs GraphicRaycaster]
  Popup Canvas    ← AutoShootPanel, PopupPanel, HallSwitcherConfirmPopup, LoadinPanel,
                    CONGRATULATIONS panel, JackpotWheelTapBtn, Blocker  [needs GraphicRaycaster]
```

The biggest wins: **Canvas2's popups and help panel** (500 objects that almost never change) stop rebuilding with the cannon and balance, and the **background Spine** stops sharing a rebuild with fish and bullets.

**Priority after the first profile (8.1): nice to have, not urgent.** Canvas rebuilds are already cheap. If you only do one part, do the **Popup Canvas**. It is the safest piece, and it stops the help page's animations from rebuilding the HUD.

### 8.5 Rules so nothing breaks

1. **Leave "Override Sorting" off** on every child canvas. Then the draw order stays the hierarchy order, as now.
2. **A child canvas with buttons needs its own `GraphicRaycaster`.** Clicks don't pass through from the parent's raycaster, so without one the buttons stop working. Canvases with nothing clickable (BG, Fish, Bullet, FX) don't need one.
3. **Draw order changes slightly.** Today `FreezeDummyPanel` sits between the normal bullets and the torpedoes, and the coins are below the bullets. Decide the order you want (probably BG → fish → freeze overlay → bullets → effects/coins) and check it in Play mode.
4. **Check that `Parent1`'s Mask still clips** the child canvases (it should with Override Sorting off).
5. Pools keep working: they parent their objects to their container, which just now sits under a child canvas.
6. This is a scene change, so you do it in the Editor. I'll give you the exact list if you want.

### Measuring the canvas split

See 8.1 for what to capture. Open the **Profiler → UI** module (or search for `Canvas.BuildBatch` / `Canvas.SendWillRenderCanvases` in the CPU module) during a busy moment: many fish, holding fire. Note it before and after. Expect a moderate win, not a huge one. Fish and bullets still change every frame; they just stop dragging everything else with them.

### 8.6 Script performance (the bigger cost)

All per-frame code was read. **What is already good:** the hit circle lists are reused instead of created each frame, log messages are only built when their category is on, there are no per-frame `GetComponent` / LINQ calls, and most `Update`s return early when idle. So there are no easy "bad code" fixes. The cost comes from how much work is repeated.

**Likely costs, most likely first:**

1. **Spine animations.** Spine's animation work counts as **Scripts** in the Profiler, not Rendering. Every visible Spine object rebuilds its mesh every frame: `BG (1)` (heavier, because it uses Multiple Canvas Renderers), Spine fish, the gun rig and the full-screen FX. Top suspect.
2. **Bullet hit checks** (`Gun/BulletView.cs` `Update` → `FindHitFish`). Every frame, every bullet (opponents' too) tests every fish. Each test recalculates **all** that fish's hit circles along its path (`BaseFish.GetHitCircles`). Each circle is a path lookup, and `ServerPath.GetDistanceFromKeyframes` checks keyframes one by one. Example: 30 bullets × 40 fish × 4 circles ≈ 4,800 path lookups per frame. Bullets take extra 1/60 s steps when a frame is slow, so a slow frame makes the next one slower.
3. **Each fish's own `Update`** (`BaseFish.Update`). It looks up its path position 3 times (position + heading). Then the on-screen check (`UpdateViewportVisibility` → `TryGetAimServerPoint`) recalculates all its hit circles again.
4. **DOTween and `ImageAnimation`** (coins, popups, sprite animations). Probably small, but they add up in big coin blasts.

**Safe fixes (no change to gameplay or hit results):**

| Fix | Where | Effort | Gain |
|---|---|---|---|
| **Bullet early-out:** skip a fish when the bullet is clearly too far from its head to touch any circle (distance > largest segment offset + largest radius), before calculating its circles | `BulletView.FindHitFish`, plus a "reach" value on `BaseFish` set in `SetSegments` | Small | Big when many bullets are flying |
| **Circles once per frame:** each fish calculates its circles once per frame. Bullets, the on-screen check and picking reuse them. Read `ServerClock.NowMs` once per frame for this. | `BaseFish` | Medium | Medium |
| **Spine off when not needed:** don't update Spine objects that are hidden or off screen, and check that pooled / inactive Spine objects are really disabled | Spine settings or a few lines of code | Small | Possibly the biggest |
| **Simple Spine effects → sprite sheets** (`Editor/SpriteSheetBaker.cs` already exists) | Art / Editor | Medium | Big for small looping effects |
| **Faster keyframe lookup:** remember the last keyframe index or search by halves instead of checking one by one | `ServerPath.GetDistanceFromKeyframes` | Small | Small to medium |

**Order:** first get the Hierarchy capture (8.1, item 2) to see which of these really dominates. Then do the bullet early-out (small, safe, easy to measure) and the Spine checks. Do "circles once per frame" only if bullets still show up after that.

### 8.7 Other performance items (from your earlier reminder list)

- **WebGL texture format** is ASTC, which desktop browsers have to unpack to full size. Consider separate DXT and ASTC builds picked by `WebGLTemplates/custom/index.html`, or one format for all.
- PNG frame sequences that are not Spine yet: bake them with `Editor/SpriteSheetBaker.cs`.
- The background is now Spine (`BG (1)`), so the old 120-frame day/night sequence item can probably be closed. Check that it's no longer in the build.

---

## 9. Code organization and template for future fish games

### 9.1 One order for every script

Over many iterations, new fields and constants were added next to the code that first needed them, so some files have fields in the middle and classes at the bottom. One simple order, used in every file:

1. Constants
2. `Instance` (singleton)
3. Serialized fields, grouped under `[Header]`s
4. Private state
5. Properties
6. Unity methods (`Awake`, `Start`, `Update`, `OnDestroy`)
7. Public / internal methods, grouped by feature (one `// ----` heading per feature)
8. Private helpers
9. Editor-only and mock code last, inside `#if UNITY_EDITOR`

**Where it's currently out of order:**

| File | What's out of place |
|---|---|
| `SocketIOManager.cs` | Fields and constants in the middle: `FireIntervalMargin` (L636), `handledShots` (L696), `sentFishTypes` (L1458). `AuthTokenData` at the bottom belongs in `Network/MLFGDtos.cs`. |
| `FishManager.cs` | Constants spread through the file: `KilledDespawnGrace` (L373), `UnfreezeToleranceMs` (L499), the formation constants (L619), `MockSource` (L902). **`FishData`, `FishSpineSettings` and `FishType` (L1251-1320) are separate classes** and belong in their own file `Fish/FishData.cs`. The mock code sits in the middle instead of at the end. Moving a class to a new file doesn't break serialization, because they're plain `[Serializable]` classes. |
| `UIManager.cs` | `Start()` is 170 lines of button wiring. Unused code: `ShowPage`, `SlidePage`, `slideDistance`, `AutoAimBtn`, `AutoSelectBtn`, and `OnGunFired()` (a one-line wrapper of `CanAffordShot`). An "INFO PANEL" block sits outside its region. |
| `BaseFish.cs`, `EffectFish.cs` | Legacy blocks (section 3). `EffectFish` (1,675 lines, 56 Inspector fields) holds 3 different effects; see 9.3. |

**Do this per file, one file per commit, with no logic changes in the same commit**, so each change is easy to check.

### 9.2 Making it a template

You don't need a big rewrite. Most of the reusable code already exists; it's just mixed in with this game's features.

**Already generic (the same in every fish game on this backend):**
`ServerClock`, `ServerPath`, `RoomFreeze`, `Playfield`, `GenericObjectPool`, `GameLog` / `LogSettings`, `ImageAnimation`, `JSFunctCalls` + the `.jslib` + the WebGL template, `OrientationChange`, `AudioController`, `BaseFish` (movement, hit circles, Spine, death lifecycle), `BaseGun` / `SimpleGun` / `BulletView`, `TorpedoGun`, `LazerGun`, `SeatRig`, `GunManager`, `InputManagerView`, and the connection half of `SocketIOManager` (section 7).

**Specific to Jackpot Fishing:**
`EffectFish` (the 3 effect fish), `ImmortalFish` (bucket, squid bubbles), `JackpotDragon`, jackpot bar and wheel, energy boost, halls, auto fishing, paytable, and the fish list and art.

**Low-risk steps toward a template:**

1. **Folders.** `Assets/Scripts/Core/` (generic) and `Assets/Scripts/Game/` (this game). **Move files in the Unity Editor's Project window**, or always move the `.meta` file with the `.cs`. The `.meta` holds the ID the scene uses to find the script. Moved together, nothing breaks; moved without it, every reference to that script is lost.
2. **One `FishTypes.cs`** with every fish type name as a constant (`FishTypes.KingSquid = "king_squid"`). Replace the strings typed in `EffectFish`, `ImmortalFish`, the paytable, `SocketIOManager` and `FishManager`.
3. **Features turn themselves off** when init doesn't enable them. Energy boost already does (`capabilities.energyBoost.enabled`). Do the same for freeze, jackpot and wheel, so a game without one simply has nothing wired.
4. **Fish pools as a list.** Instead of 7 pool fields + two `switch` statements in `FishManager`, use a list of `{ FishType, pool }`. Same for the 7 coin blast scales and 7 laser impact scales (or move them into `FishData`). A new fish category is then an Inspector entry, not a code change.
5. **Sections 6 and 7** (state out of the UI, `SocketConnection`).
6. **Later:** a `TEMPLATE_GUIDE.md`: how to start a new fish game from this one (what to copy, what to replace, where each feature plugs in). Later still, an assembly definition for `Core/`, so Core code can't accidentally depend on game code. Do this only after steps 1–5, because today `BaseFish` still reads `UIManager`.

### 9.3 EffectFish (optional, later)

`EffectFish` runs three unrelated effects in one class with 56 Inspector fields. A cleaner shape is one small component per effect (`TorpedoCrabEffect`, `SeaAnemoneEffect`, `ThunderSharkEffect`) on the effect fish prefab, chosen by variant. It needs prefab changes and is easy to get wrong, so do it only when a new game needs a new effect fish.

---

## 10. Step-by-step plan

Each step is one commit (or a few), safe on its own, and keeps the game working. Do them in order; stop anywhere.

| Phase | What | Risk | Scene / prefab work for you |
|---|---|---|---|
| **1. Clean up** | Delete the legacy code (section 3). Delete the old docs, PHP file and JSONs (section 5). Write `Docs/BACKEND_PROTOCOL.md`. Update `CLAUDE.md` and trim `BACKEND_PORT.md` (section 4). | Very low | None |
| **2. Organize files** | Reorder each script (9.1), one file per commit, no logic changes. Move `FishData` to its own file. Remove unused UI code. Add `FishTypes.cs`. | Very low | None |
| **3. Split SocketIOManager** | Partial files for freeze / energy / jackpot, then `SocketConnection` (section 7). | Low | None |
| **4. Split UIManager** | Player state into a plain class, then `PlayerHudManager`, `JackpotUIManager`, `PowerUpUIManager` (section 6), with the one-time copy script. | Medium | Run the copy script, check the Inspector |
| **5. Before launch** | Auto-reconnect (in `SocketConnection`). Restore `hitChance`. Optional Edit Mode tests for clock / path / freeze. | Medium | Reconnect popup text, maybe |
| **6. Performance** | Capture a busy frame first (8.1). Then the script fixes (8.6: bullet early-out, Spine checks, keyframe lookup), then the Popup Canvas, then the other child canvases if still useful (8.4). Profile before and after each. | Low–medium | Profiler captures. All canvas work (I'll give you the exact list) |
| **7. Template** | `Core/` and `Game/` folders, pool list, features self-disable, `TEMPLATE_GUIDE.md` (9.2). | Low | Moves done in the Editor |

Phases 1 and 2 are pure cleanup and can start right away. Phase 6 is independent of the others and can happen any time. The script fixes in it need no Editor work.
