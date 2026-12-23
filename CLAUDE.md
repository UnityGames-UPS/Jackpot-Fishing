# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project status

This is **Jackpot Fishing**, a multiplayer fish-shooting game built in Unity **6000.3.24f1**. It ships as a WebGL build that runs inside a React Native WebView or a web iframe.

The client was first written against an **old backend** and is being ported to the new **ML-JF** backend (server-authoritative: the server owns fish paths, hit resolution and balance). Most of the core game is ported. Features the backend doesn't support yet are paused (disabled or stubbed, not deleted).

Backend sources, in `Assets/FISH-JF/Scripts/`. The code and `Network/MLFGDtos.cs` are the protocol reference (the old backend docs and tracker were retired on 2026-12-16). When sources disagree, live payloads and the config win, but treat whatever the user provides as authoritative:
- `JSONS/Config.json`: the server's live config, in the backend's sectioned layout since 2026-12-15 (`fishPayouts`, `fishBehaviors` with hitboxes, `weaponEconomy` / `weaponPhysics`, `halls`, `jackpotConfig`, `arena`, `enabled` flags). The client never reads it at runtime; only the editor mock reads `fishBehaviors` hitboxes.
- `JSONS/InitJson.json`: a live `game:init`. `JSONS/Samples/`: captured `fish_spawned`, effect-fish kill and `JOIN_LEVEL` ack payloads.

**Config changes:** the user owns the backend (dev CRM) config and updates it themselves. When you change `Config.json`, just tell them which values to copy over; don't ask whether they can or warn that it's needed.

**Still open** (paused or waiting, not tracked anywhere else):
- Not built: "frozen by {username}" for opponents, `MISS_GATE` bubble hit effect.
- The host's `nameSpace` from `ReceiveAuthToken` is ignored; builds always join `/playground-multiplayer`.
- No auto-reconnect, on purpose for now.

**Decided against** (don't propose again): player-facing messages or tracked codes for other rejections (they're only logged), a null check on `ReceiveAuthToken`, changing the `AnimationSpeed` math, the Spine "invisible" update setting, moving `FishData` out of `FishManager.cs`, `FishTypes` name constants, profiler markers, template folders and asmdefs, ASTC/DXT build variants, splitting the canvas.

## Edit permissions

| Area | Rule |
|---|---|
| `Assets/FISH-JF/Scripts/**` | Free to read and edit |
| `Assets/Plugins/WebGL/CustomJsLib.jslib`, `Assets/WebGLTemplates/**` | Free to read and edit |
| Prefabs (`Assets/FISH-JF/Prefabs/**`) and `Assets/FISH-JF/Scenes/MainScene.unity` | **Read only. Ask before modifying** |
| `Assets/Plugins/**` (DOTween), `Packages/com.tivadar.best.*` (Best HTTP / WebSockets / SocketIO) | Read only |
| Everything else (folders, ProjectSettings, Packages) | Read to understand structure; ask before changing |

If a script change needs a new serialized field to be wired up in a prefab or scene, make the script change and tell the user what to hook up in the Inspector. Don't edit the YAML yourself.

The WebGL build uses the custom template `Assets/WebGLTemplates/custom/index.html` (`ProjectSettings` → `PROJECT:custom`).

## Building and testing

This is a Unity project with no CLI build scripts, linter or test suite. Builds and Play-mode runs happen in the Unity Editor (target: WebGL). The `.csproj`/`.slnx` files are Unity-generated, so don't edit them.

**Compile checks:** don't try to compile from the CLI. Compilation happens in the Unity Editor. Don't wait for the user to confirm it compiled, and don't keep asking them to check: carry on, and they will paste any errors.

Editor-only testing paths:
- In the Editor, `SocketIOManager` connects to `testSocketURI` with the `testToken` serialized field. In a WebGL build it requests the URL and token from the host page instead (see below).
- `FishManager` mocks (`#if UNITY_EDITOR`, no backend needed): **M** spawns `fishesData[mockFishIndex]` on a mock server path (hitboxes from `mockConfig`, normally `Config.json`), **K** kills a random fish (immortal fish are paid instead) for one of its `mockConfig` multipliers (**Shift+K**: as a mock opponent's win) and always shows the rainbow win popup and the win text on the fish, for checking each fish's popup and `winFontSize`, **J** kills a random fish into a mock jackpot wheel (9 segments, answered locally), **F** toggles our own 10 s freeze, **Shift+F** while frozen is an opponent's extension, **E** plays an energy-boost discharge on up to 5 fish, **Shift+E** steps the electric cannon charge by 25%, **C** plays the fish tide overlay, **R** shows the refund text. **B** (`BigWinNotificationManager`) queues a mock big win notification showing `mockFishType`, **Shift+B** three. **Space** (`OrientationChange`) re-applies the screen layout. With no backend (no `game:init`), the first mock key seats us on seat 0 (`GunManager.EnsureMockLocalSeat`), so coins and the gun / refund texts have a rig.
- `BaseFish` draws its hit circles as Scene-view gizmos (green alive, red doomed, yellow leaving).
- Logging goes through `GameLog` (`Socket`, `Payload`, `Clock`, `Fish`, `Bullet`, `Balance`, `UI`, `Lifecycle`), toggled on the `LogSettings` component. Use `GameLog`, not `Debug.Log`. Every socket-driven log appends the raw JSON it came from (`SocketIOManager.WithInboundJson`, built only when the log prints; guard hot-path logs with `GameLog.IsOn`); long payloads are cut in the Console, so read them in `Editor.log`. Info logs are off in release builds.

## Architecture

### Singletons and the scene
Everything lives in `MainScene.unity`. Managers are MonoBehaviours with `internal static X Instance` set in `Awake`, and they call each other directly through those singletons:
- `SocketIOManager`: connection, clock sync and heartbeat, every inbound event and outbound request, and the orchestration of shot results. Most backend porting work happens here.
- `FishManager`: per-type fish pools, `FishData` templates keyed by `variant`, active fish by id, kill / despawn / effect-kill / reward payouts, room freeze begin and end, coin and star-coin effects, editor mocks.
- `UIManager`: generic screen UI only: popups (low balance, reconnecting, disconnected, quit, and opening / closing the help popup), left menu (help, sound, quit), the "your seat" marker, and the JS focus bridge (`OnFocusChanged`).
- Gameplay UI, one manager each (one GameObject each under `Managers`; pools under `Pools`): `BetBalanceManager` (bet index `BetIndex` and +/- buttons, balance display, fire gate `CanAffordShot`, gun panel `BindGunPanel`), `GunModeManager` (Target lock / Torpedo toggles, `GunMode`, `ShotCost`, torpedo target dimming), `FreezeManager` (button, own cooldown, frozen screen Spine), `EnergyBoostManager` (electric cannon charge and discharge), `JackpotManager` (jackpot bar, pools, locks, top panel), `JackpotWheelManager` (the jackpot wheel: ring intro, countdown, spin, stop on the server's slice), `FishTideManager` (formation alert overlay; holds locked and auto fire while the old fish rush off, predicted from their keyframes), `RewardEffectsManager` (refund text at `SeatRig.winTextAnchor`; win text on the dead fish at `FishData.winFontSize` and at our `SeatRig.winTextAnchor` once that payout's star coins land (`CoinArrivalGroup`); coin blast; rainbow win popup), `BigWinNotificationManager` (`game:big_win_notification`, anyone's big win, queued one at a time: `fish_game_fx` spark burst, then `CongratsPanel` scales up with the payout and the shooter id masked to `***` + its last 2 characters, then the rainbow (`RainbowAnim` CanvasGroup) fades in with the multiplier and the fish, its art centered on `FishPos` (pivot and Spine offset ignored), sized per fish by `FishData.bigWin` (Spine: `scale` is the local scale; sprite: `size` in px, 0 = `spriteSize`) at the rainbow `animationSpeed`; the fish comes from the payload's `fishType`, which the backend is adding; none is shown while it's missing), `PaytableManager` (the help popup's content: close button, Special / Paytable / Controls tabs, page flipping on both paged tabs, payouts and rule numbers filled from init).
- `GunManager`: seat rigs (`SeatRig`, cloned from `seatRigTemplate`, one per server seat), the local rig's `Guns` and `currentGun`, aiming and the fire loop, opponent joins / leaves / shots.
- `HallSwitcherManager`: hall panel, confirm popup and loading cover around `JOIN_LEVEL`.
- `InputManagerView`: pointer events → aim and fire, and the tap / drag rules for picking and locking fish.
- `JSFunctCalls`: C# side of the JS bridge. `OrientationChange`: portrait / landscape layout. `AudioController`: every sound, one child `AudioSource` per clip, played by `Sfx` id (`Play` one-shots always play to the end and are never stopped; owner-held `StartLoop` / `StopLoop` for our laser beam; `StartLoopCopy` gives each whirlpool, thunder shark chain and chained fish its own loop; `StopLoops(owner)` ends an owner's loops). A hall switch stops every sound (`BeginHallSwitch`), keeps the loading cover silent, and restarts the music when the cover closes (`EndHallSwitch`); only our own actions make sound, except room freeze and big win notifications. The jackpot wheel has no spin sound; `LongWinAudio` plays when a jackpot fish dies and when our wheel stops on its slot. It adds the click to every `Button` but its `silentButtons`, and mutes everything. `LogSettings`: log toggles.

Plain static state: `ServerClock` (server time from `time_sync` samples), `RoomFreeze` (the frozen fish clock), `Playfield` (server space `Playfield.Width`×1080, origin top-left, y down; one server px = one local unit on the playfield rect).

### Map width and screen sizes
- The server map is **2040 × 1080** (17:9, config `arena.mapBounds`; matches the reference game). `Playfield.Width` comes from `OrientationChange.playfieldWidth` (2040), overridden by init `gameData.mapBounds.width`. Client and server width must match, or fish, bullets and seats are offset by half the difference. Config seat x values are absolute server px, so they move with the width (seats centered on 1020).
- The width is one fixed value for every player, never per screen: all clients simulate the same map, so bullets bounce at the same walls and hit the same fish. Screens of another shape get bars instead of more or less map.
- `OrientationChange.SetPlayfieldWidth` sizes both wrappers (Parent1 = playfield rect `playfieldWrapper`, with a Mask; Parent2 = UI `uiWrapper`, also masked) to the map width and sets both `CanvasScaler.referenceResolution` to it, so the Inspector values are overwritten at runtime. The match tween fits the whole map on screen: every player sees all of it, and every bullet bounce. Screens longer than 17:9 get bars at the ends, 16:9 screens thin bars top and bottom.
- The bars are the camera's black background, like the reference game. Overlays meant to dim the whole screen (`BlackBGButton`, `JackpotWheelTapBtn`) have Maskable off so the Parent2 mask doesn't stop them at the map edge.
- The Spine background (`SpineBGAnim`) and the full-screen freeze / electric blast / fish tide wave Spines are drawn for 1920 wide and are clipped to the map. `OrientationChange.FitArtToWidth` stretches them sideways to the map width (`artWidth` 1920, height kept); they're wired on `OC` (`background`, `fullScreenEffects`).
- History: 2047 and 2340 were tried and dropped; 1920 until 2026-12-22, then 2040 to match the reference game's width.
- Portrait turns both wrappers −90°, so nothing may set a world rotation or direction (`rotation = Quaternion.identity`, `Vector3.up` moves, world-axis offsets): use local rotation, or `Playfield.Upright` for pooled art placed by world position.
- Taps aim anywhere (`GunManager.UpdateAim` doesn't require the tap to be inside the play area). `GunManager.bgRect` falls back to the playfield rect when unassigned.

### Network flow (ML-JF)
`SocketIOManager` (a partial class in `Managers/SocketIO/`: `SocketIOManager.cs` holds every serialized field, the connection, `Subscribe` and exit; `.Heartbeat`, `.Init`, `.Fish`, `.Shots`, `.Freeze`, `.Energy`, `.Jackpot` and `.Requests` hold the rest) + `Network/MLFGDtos.cs` (event names in `MLFGEvents`, request types in `MLFGRequestTypes`, DTOs, all Newtonsoft JSON). Best.SocketIO over WebSocket on namespace `/playground-multiplayer` (hardcoded `gameNamespace`; the host's `nameSpace` is ignored), auth `{ token }`, `Reconnection = false`.
- **Inbound:** each event is registered with `Subscribe`, which accepts an object or a JSON string, unwraps an optional `{ payload }` envelope, logs the raw JSON and catches handler exceptions. Fish, shot, freeze and boost events go through `RunWhenClockReady`, which queues them in order until the clock is synced (max `clockSyncWait`).
- **Outbound:** every request is `request` with `{ type, payload }` and an ack callback (`SendRequest`, `requestAckTimeout` 5 s; a timeout calls the callback with `null`). Rejections are `{ success: false, payload: { message, code } }` (energy and wheel ones use a top-level `error`). `SendRequest` logs every rejection once as an error; the only player-facing reactions are the low balance popup, the freeze cooldown and `TARGET_NOT_FOUND` dropping the lock.
- **Join:** the server puts us in a room on connect and pushes `game:init` (`ApplyInit`: bets, weapons, seats, players, balance, capabilities, jackpot config, active fish and freeze). A `JOIN_LEVEL` ack carries the same snapshot and goes through `ApplyInit` too.
- **Hall switch:** before `JOIN_LEVEL`, `GunManager.StopForHallSwitch` ends auto fishing, firing and locks, turns Torpedo / Target off (back to the normal gun), and removes every bullet and torpedo in flight. While the switch is pending, `SendRequest` drops everything but `JOIN_LEVEL` / `HOME`. Shots stamp `RoomEpoch` (bumped on `JOIN_LEVEL`), so one fired in the old room never sends its SHOOT.
- **Shots:** FIRE charges, SHOOT settles (see Guns). The shooter's result arrives in the SHOOT ack and may also come as `game:shot_result`; `OnShotResult` plays it once, deduped by `shotId`.
- **Balance** is only ever the last value the server sent (init, acks, own `shot_result`, `balance:sync`, freeze / boost / wheel results). Never compute it locally.
- **Heartbeat:** `time_sync` every 2 s doubles as the ping (`time_sync_ack` or `pong` counts as the pong). 3 missed (~6 s) → reconnect popup, 15 (~30 s) → disconnect popup. There's no automatic reconnect. Losing focus (JS visibility bridge only, not `OnApplicationFocus`) closes the socket after 60 s, but only while `SocketIOManager.focusTimeoutEnabled` is on (off in dev builds; turn it on for prod).
- After the server's `Too many request requests` error, every gun pauses (1.5 s, doubling to 12 s) until a request is acked again.


### WebGL ↔ host bridge
`CustomJsLib.jslib` ↔ `JSFunctCalls`:
- `SendPostMessage("authToken")` reads `window.ReactNativeWebView.injectedObjectJson()` (`socketURL`, `token`, `nameSpace`) and calls back `SendMessage('SocketManager', 'ReceiveAuthToken', json)`, where the token arrives as `cookie` (`AuthTokenData`). **The GameObject must stay named `SocketManager`.**
- Other messages to the host: `OnEnter` (after init), `OnExit`, `error`, `session_expired`. They go to the RN WebView, or to `window.parent.dispatchReactUnityEvent` when the game runs in an iframe.
- `RegisterVisibilityChangeListener` suspends Web Audio and calls `UIManager.OnFocusChanged('1'|'0')` (on the GameObject that registered the listener) on visibility / blur / focus.
- The host calls `SendMessage('OC', 'SwitchDisplay', "<w>,<h>")` on resize / rotation. **The `OrientationChange` GameObject must stay named `OC`.**

### Fish
`BaseFish` handles server-path movement (`ServerPath`, sampled at `RoomFreeze.FishTime`), sprite-frame animation, hit circles, viewport checks, death and release. Subclasses map one-to-one to `FishType`: `NormalFish`, `GoldenFish`, `SpecialFish`, `EffectFish`, `ImmortalFish`, `JackpotFish` and `JackpotDragon`. `FishData` entries (sprites, `spriteSize`, `pivot`) are serialized in `FishManager.fishesData` and matched by `variant`, which must equal the server's fish `type` (e.g. `king_squid`). Code that branches on a fish uses these names too.

`EffectFish` holds all three effect fish, under their old internal names: `torpedo_crab` = RockCrab (back torpedoes, then a dash to the path end), `sea_anemone` = BubbleCrab (whirlpool), `thunder_shark` = BlueFish (chain lightning). The server picks every victim (`shot_result.splashHits`); the client only animates. Fish with `PendingVisualDeath` ignore `KillFish` / `RemoveFish`, so a late despawn can't cut an effect short. A killed `game:fish_despawned` arrives before `shot_result`, so it waits `FishManager.KilledDespawnGrace` (0.5 s) for the result to claim the fish.

Hitboxes are server-driven: the fish's transform sits on the server path point, and its hit circles come from the spawn's `hitboxRadius`, or its `segments` (circles at `offset` px behind the head along the path). They are plain server-space math, no physics: fish and bullet prefabs carry no colliders or rigidbodies, and Physics 2D runs in Script mode. `BaseFish.GetHitCircles` is the single source for bullets, tap picking (`IsPickedAt`) and on-screen checks, and `TryGetAimServerPoint` picks the torpedo / laser aim circle. To line the art up with the hitbox, change `FishData.pivot` (the fish RectTransform's pivot), which moves the graphic and leaves the circles on the path point. Never offset the hitbox to fit the art.

Spine fish: tick `FishData.spine.enabled` and set its skeleton and swim animation (and optionally a death animation, played once before the fade; the jackpot dragon uses `Death`). `BaseFish` then hides the `Image`/`ImageAnimation` and draws a `SkeletonGraphic` child instead (wired on the prefab or created once per instance, using `FishManager.spineFishMaterial` = `SkeletonGraphicDefault`). `spine.offset` / `scale` / `rotation` / `flipX` place the art relative to the path point (the Spine version of `pivot`). Fades, hit tints, alpha and speed multipliers go through `BaseFish.fishGraphic` / `SetAnimationSpeedMultiplier`, so they cover both kinds of fish. Runtime `FishData` shares the template's `spine` object, so in the Editor, Play-mode edits to it apply to live fish immediately. Keep `spriteSize` roughly right (effects read the rect). The rainbow win popup shows Spine fish too (`RainbowWinAnimationView.fishSpine`), and falls back to `animationFrames` if the Spine setup can't load. Both kinds show at their in-game size (`spriteSize`, or the skeleton at `spine.scale`), shrunk to fit the popup's `fishMaxSize`, then tuned per fish with `FishData.rainbow` (`scale`, `offset`, `rotation`, `animationSpeed`). It plays for every fish; normal fish not in `FishManager.normalFishInRainbowWin` (too small) show no art, and their win text moves from the prefab's y −109 to `textPositionWithoutFish` (center) at `textScaleWithoutFish`; its `bgPanel` is hidden for every normal fish.

### Guns
`BaseGun` (abstract `Fire()`, `UpdateAim`) → `SimpleGun` (normal bullets that bounce; the bullet flies with its FIRE, and its `NormalShot` sends SHOOT on hit or miss only once that FIRE is accepted, so a refused FIRE's bullet still flies, hits and flashes fish but settles nothing), `TorpedoGun` (lock-on; FIRE on launch, SHOOT on impact through `TorpedoShot`), `LazerGun` (the laser weapon: continuous beam; SHOOT only per tick, no FIRE, and one `LASER_STOP` when the beam stops). They use `SocketIOManager.SendFire` / `SendShoot` with their `weaponType` (`MLFGWeaponIds`) plus `targetFishId` / `targetFishType` for locked shots, and each waits `FireIntervalFor(weapon)` (config `fireIntervalMs` × 1.1; the server enforces the interval) between shots, counted from the send. `SocketIOManager.GunCosts` (index 0 normal, 1 torpedo, 2 laser) holds bet multipliers and is overwritten from `weapons.*.cost` on init. The normal gun's art follows the bet tier (`GunTier`: bets split into thirds).

Each seat is a `SeatRig` with its own guns and gun panel. The local rig's panel is bound to `BetBalanceManager` on init (`BindGunPanel`). Opponents' wins show like ours at their own rig (star coins, win texts, coin blast, rainbow): all but the rainbow faded by `GunManager.OpponentAlpha`, the one fade for everything of theirs. `CoinArrivalGroup` carries the winner's rig. The star coin set follows the win's multiplier, with limits split from init's normal fish payouts; fish with several payouts get the big set only for their critical rolls (`MLFGFishInfo.CriticalFrom`, `FishManager.ApplyFishPayouts`). Opponent shots are visual only: `game:bullet_fired` → `SeatRig.PlayRemoteFire` (normal bullets fast-forwarded by `firedAt`, torpedoes at `targetFishId`), and `shot_result` ends the opponent bullet by `bulletId`. Opponent lasers come from laser `shot_result`s and stop on `game:laser_stopped`.

### Pooling
Every spawnable thing (fish of each type, bullets, VFX, popups) goes through `GenericObjectPool<T>`. Because Unity can't serialize generic MonoBehaviours, each type has a one-line concrete wrapper in `Assets/FISH-JF/Scripts/Util/WrapperPoolScripts/`, for example `internal class NormalFishPool : GenericObjectPool<NormalFish> { }`. Add a new wrapper for each new pooled type, and return objects with `ReturnToPool` rather than `Destroy`. Fish are pooled, so a held `BaseFish` reference can become a different fish: compare by id (`fish.Id`) across frames.

### Conventions
- Two-space indentation.
- File order: `using`s; a 1–2 line header comment saying what the class is for; constants; `Instance`; serialized fields under `[Header]`s; private state grouped by feature; properties; Unity methods in call order (`Awake`, `OnValidate`, `OnEnable`, `Start`, `Update`, `OnDisable`, `OnDestroy`); methods grouped in `#region`s (no `// ---- X ----` banners); editor-only code (mocks, gizmos) last inside `#if UNITY_EDITOR`; small companion types at the bottom.
- Comments: one line by default, two or three only when the why needs it (a server quirk, a race). Say why, not what the code does. No history ("was X before", dates); that goes in git.
- Tooltips: what it is, then the unit (px, world units, seconds, × normal) and what empty or 0 means. Under ~100 characters. Renaming a serialized field needs `[FormerlySerializedAs("oldName")]`.
- References: `[SerializeField]` references wired in the Inspector are the default, but `GetChild`, `Find`, `GetComponent` and the like are fine once, in `Awake`/`Start`, e.g. to avoid extra wiring; never per frame or per spawn. Keep serialized fields organized and few: group them under `[Header]`s, give each a short plain-language `[Tooltip]`, and only expose what is actually set in the Inspector. When a reference might be unassigned, fill it behind a null check in `Awake`/`Start` (or `OnValidate`, so the Inspector shows it). Never look components up per frame or per spawn.
- Access modifiers: use the narrowest one. `private` by default, `internal` for members used by other classes, and `public` only when it's actually needed (e.g. Unity interface implementations like `IPointerDownHandler`, `[Serializable]` DTO fields). Methods called from JS via `SendMessage` don't need to be `public`, because `SendMessage` finds them by name through reflection and works on private methods (see `ReceiveAuthToken`).
- DOTween (`DOTween.defaultTimeScaleIndependent = true`) handles tweens. Sprite animations use `ImageAnimation`.
- Death and VFX sequencing is chained through callbacks (`BaseFish.BindLifecycle`, `AddReleaseCallback`, torpedo-arrival waits), not events. Keep that ordering when you refactor hit handling.
- Server payload shapes are often unconfirmed. Parse defensively (tolerate missing fields, flat or `{ payload }`-wrapped), log the raw JSON when a shape is new, and say in a comment what was assumed.
