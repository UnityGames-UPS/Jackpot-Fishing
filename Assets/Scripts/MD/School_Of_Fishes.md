
## Overview
When a Fish Tide / Formation is triggered, the server **immediately** clears all active fish from the room state, emits `game:fish_clear`, waits **2 seconds** (`2000ms`), and then emits `game:formation_alert` (`"Fish Tide is Coming!"`) before starting the formation.

This gives the Unity client a clean 2-second window to animate/remove all existing fish from the screen before the formation spawns.

---

## Event Specification

* **Event Name:** `game:fish_clear`
* **Direction:** Server → Client

### Payload
```json
{
  "fishIds": [
    "c1c65cbb-8f1f-472a-a88d-2c19511dd177",
    "cf52caaa-5fbc-4b02-a8ee-597296c9c8bd"
  ],
  "reason": "formation_clear",
  "exitMs": 2000
}
```

| Field | Type | Description |
|---|---|---|
| `fishIds` | `string[]` | List of active fish IDs to clear from the screen. |
| `reason` | `string` | Always `"formation_clear"` for tide transitions. |
| `exitMs` | `number` | Duration (in ms, default `2000`) for the client exit/scatter animation. |

---

## Sequence Flow

```mermaid
sequenceDiagram
  participant S as Server
  participant U as Unity Client
  S->>S: Clear all active fish from Redis
  S-->>U: game:fish_clear { fishIds, reason: "formation_clear", exitMs: 2000 }
  U->>U: Disable hit-testing & play fast exit/clear anim (~2000ms)
  Note over S,U: 2-second wait window
  S-->>U: game:formation_alert { message: "Fish Tide is Coming!" }
  S-->>U: game:fish_spawned (Formation wave)
```

---

## Required Unity Client Behavior

On receiving `game:fish_clear`:
1. **Disable interaction immediately:** Disable hit-testing, aim-locking, and shooting on all fish in `fishIds` (they are already removed server-side; any shot against them will not hit).
2. **Clear active locks / beams:**
   - If the player's target lock is on any ID in `fishIds`, release the lock.
   - Cancel/clear any active laser beams or homing bullets targeting those `fishIds`.
3. **Animate & remove fish:**
   - Play a fast exit / scatter animation (e.g., accelerate off-screen toward the nearest edge) over `exitMs` (2000ms), or remove them immediately.
   - Destroy/pool the fish GameObjects once the animation completes.
4. **Do NOT wait for `game:fish_despawned`:** The server will **not** send follow-up `game:fish_despawned` events for these `fishIds`.
5. **Empty screen:** If no fish were on screen when the formation triggered, `game:fish_clear` is not emitted; `game:formation_alert` will still arrive after the 2-second wait.
