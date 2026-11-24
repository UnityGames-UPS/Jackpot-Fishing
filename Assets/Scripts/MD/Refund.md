# Target-Locked Shot Refund Integration Specification (For Unity Client)

## 1. Overview
In Fish Game (`FISH-JF`), players can fire target-locked weapons (e.g. **Laser**, **Torpedo**) or lock onto a specific fish (`targetFishId`).

---

## 2. Dual-Stage Architecture

```
[User Fires Locked Shot]
         │
         ▼
[Stage 1: Pre-Fire Check]
   Does targetFishId exist in room right now?
   ├── NO  ──► Shot REJECTED (0 balance deducted, code: "TARGET_NOT_FOUND")
   └── YES ──► Balance deducted, bullet spawned into room
                     │
                     ▼
         [Stage 2: In-Flight Hit Resolution]
            Does target fish still exist when bullet arrives?
            ├── YES ──► Evaluated for normal HIT / MISS_GATE / KILL
            └── NO  ──► Automatically marked outcome = "REFUND"
                         - 100% of shot cost credited back atomically
                         - Updated balance sent in payload
                         - Laser beam visual auto-stopped
```

---

## 3. Server Events & Payloads

### A. Stage 1: Pre-Fire Failure (Fish Already Dead at Fire Time)
If a player taps to fire at a fish that has already expired or been killed, the `FIRE` request fails immediately before any coins/money are deducted from the player's wallet:

- **Client Action**: `FIRE`
- **Server Response**:
```json
{
  "success": false,
  "payload": {
    "code": "TARGET_NOT_FOUND",
    "message": "Target fish already killed or despawned",
    "targetFishId": "0193b2b4-64a6-4134-9bda-966d2e1dd834"
  }
}
```
**Unity Action:** Do not play shooting sound/bullet spawn; optionally deselect the locked fish crosshair.

---

### B. Stage 2: In-Flight Shot Refund (`game:shot_result`)
If the fish was alive when fired (balance was deducted), but was killed by another player or despawned before the bullet arrived:

- **Server Broadcast**: `game:shot_result`
- **Payload**:
```json
{
  "shooterId": "usr_9981",
  "shooterUsername": "manish",
  "shotId": "48b6d214-e5a9-46f0-91ee-b6e828d1544a",
  "bulletId": "bullet_1795431234567_abc123",
  "weaponType": "torpedo",
  "amount": 2.0,
  "betIndex": 0,
  "targetFishId": "0193b2b4-64a6-4134-9bda-966d2e1dd834",
  "origin": { "x": 370, "y": 1080, "z": 0 },
  "aimTarget": { "x": 1130, "y": 561, "z": 0 },
  "outcome": "REFUND",
  "payout": 2.0,
  "multiplier": 1.0,
  "isDespawned": false,
  "balance": 2306.90,
  "shooterBalance": 2306.90
}
```

#### Key Fields for Unity:
| Field | Value | Meaning for Unity |
| :--- | :--- | :--- |
| `outcome` | `"REFUND"` | Target was lost in-flight. Bet amount has been refunded. |
| `payout` | `2.0` (matching `amount`) | Refunded amount credited to player. |
| `balance` | `2306.90` | Exact updated player wallet balance after refund. Update UI balance directly. |
| `targetFishId`| string | The fish ID that was lost. Clear target lock/crosshair for this fish. |

---

### C. Automatic Laser Cancellation on Refund (`game:laser_stopped`)
If a continuous Laser weapon was targeting a fish that despawned or died, the server broadcasts `game:laser_stopped` in addition to the `REFUND` shot result:

- **Server Broadcast**: `game:laser_stopped`
- **Payload**:
```json
{
  "shooterId": "usr_9981",
  "roomId": "room-joy-1",
  "targetFishId": "0193b2b4-64a6-4134-9bda-966d2e1dd834"
}
```
**Unity Action:** Immediately stop rendering the laser beam VFX and unlock crosshair.

---

## 4. Important Client Rule: FIRE ➔ SHOOT Dependency

> [!WARNING]
> **Do NOT emit `SHOOT` if `FIRE` fails!**
> 
> The server requires an authorized `FIRE` record before resolving a `SHOOT` request.
> - If `FIRE` returns `{ "success": false, "payload": { "code": "TARGET_NOT_FOUND" } }` (or any other failure like insufficient balance / cooldown), **destroy the bullet locally and do NOT send `SHOOT`**.
> - Sending a `SHOOT` for a bullet whose `FIRE` failed will cause the server to reject it with:
>   `{"success": false, "payload": {"message": "Unpaid or invalid bullet"}}`

---

## 5. Unity Handling Checklist
1. **Never Send SHOOT on Failed FIRE:** Only emit `SHOOT` if `FIRE` returned `success: true`.
2. **Balance Sync:** When `outcome === "REFUND"`, update the HUD balance using `payload.balance` (or `payload.shooterBalance`).
3. **Visual Feedback:** Show a floating text (e.g. `Refund +$2.00` or `Target Lost - Refunded`) instead of a "Miss" or "Kill" popup.
4. **Target Unlock:** If your local player is currently target-locked to `payload.targetFishId`, reset the lock-on indicator so future bullets aren't aimed at an invalid target.
5. **Laser Beam Cleanup:** Listen to `game:laser_stopped` to ensure beams don't stay frozen on the screen.
