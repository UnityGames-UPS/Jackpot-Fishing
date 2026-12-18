# Unity Integration: `game:big_win_notification`

## Overview
When any player in a Fish Game lands a big win, the server broadcasts the `game:big_win_notification` event to **all active rooms** of that **same game** on the **same platform** (not just the shooter's current room, and never to other games or other platforms).

---

## Trigger Conditions
The server emits `game:big_win_notification` after `game:shot_result` whenever **all** of the following are true:
1. `payout > 0`
2. Either:
   - `isCriticalHit == true` (fish hit a critical threshold defined in the parsheet), **OR**
   - `multiplier >= bigWinThresholdMultiplier` (configured in the parsheet; defaults to `100` if omitted).

---

## Event Name & Payload

- **Event Name:** `game:big_win_notification`

### Example Payload
```json
{
  "shooterId": "68943f9e78b78d29628836fd",
  "shooterUsername": "meh",
  "gameId": "f8cd80d3-76c6-4361-92f1-dd2c9f3ffe6a",
  "multiplier": 168,
  "payout": 1680,
  "isCriticalHit": true,
  "rewardLabel": "Critical Hit Jackpot",
  "timestamp": 1796793748914
}
```
