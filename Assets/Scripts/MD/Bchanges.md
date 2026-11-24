# Fish Game Features Integration Specification (Electric Cannon & Jackpot Wheel)

This document provides the complete integration specification for Unity client integration in `FISH-JF`.

---

## 1. Electric Cannon (Energy Boost)

### 1.1 Overview
The **Electric Cannon (Energy Boost)** is a charged special weapon ability in Fish Game.
Players accumulate energy turnover by firing paid shots. Once the energy meter reaches **100%**, the Electric Cannon becomes ready to fire.

### 1.2 Core Rules
1. **100% Server-Authoritative**:
   - The server computes the exact `progressPercent` (0 to 100) and readiness flag `isReady`.
   - The client does **NOT** perform any energy math or turnover calculations.
2. **Dynamic Bet Scaling**:
   - $\text{Required Turnover} = \text{Current Bet} \times 100$
   - $\text{Progress \%} = \min\left(100, \max\left(0, \frac{\text{Accumulated Turnover}}{\text{Required Turnover}} \times 100\right)\right)$
   - Higher bet $\rightarrow$ more turnover required $\rightarrow$ harder to fill.
   - Lower bet $\rightarrow$ less turnover required $\rightarrow$ fills faster.
   - Changing bet instantly rescales progress (e.g. 100% full at $0.10$ bet drops to 10% when changing to $1.00$ bet).
3. **Capped at 100%**:
   - Progress percentage is strictly capped at `100.0%` (never exceeds 100).
4. **Session Reset**:
   - Energy state is transient: when a player exits or disconnects from the room, energy is immediately cleared from the session store.
5. **Discharge on Fire**:
   - Firing the cannon clears active energy back to `0%` and wipes up to 15 fish on screen.

### 1.3 Server Events & Payloads

#### A. Initial Connection (`PLAYER_JOINED` / `getInitData`)
In `capabilities.energyBoost`:
```json
{
  "enabled": true,
  "chargeThreshold": 100,
  "currentCharge": 0,
  "maxCharge": 100,
  "isReady": false,
  "progressPercent": 0,
  "currentBet": 1.0
}
```

#### B. On Each Shot (`game:shot_result`)
Each shot returns updated energy progress in `payload.energy`:
```json
{
  "currentCharge": 25.5,
  "maxCharge": 100,
  "isReady": false,
  "progressPercent": 25.5,
  "currentBet": 1.0
}
```

#### C. Bet Changed Action (`GET_ENERGY_STATE`)
When player raises or lowers bet in Unity, send `betIndex` via standard request format:
- **Client Request** (`game:request` with ACK callback):
```json
{
  "type": "GET_ENERGY_STATE",
  "payload": {
    "roomId": "room-joy-1",
    "betIndex": 4
  }
}
```
- **Server Broadcast** (`game:energy_state_update`):
```json
{
  "currentCharge": 25.5,
  "maxCharge": 100,
  "isReady": false,
  "progressPercent": 5.1,
  "currentBet": 5.0
}
```

#### D. Fire Electric Cannon (`ENERGY_BOOST`)
When `progressPercent >= 100` (`isReady: true`) and player taps the Cannon button:
- **Client Request** (`game:request` with ACK callback):
```json
{
  "type": "ENERGY_BOOST",
  "payload": {
    "roomId": "room-joy-1",
    "requestId": "boost_1795431234567_abc123",
    "betIndex": 4
  }
}
```
- **Server Response / Room Broadcast** (`game:energy_boost_triggered`):
```json
{
  "activatorUserId": "usr_9981",
  "activatorSeat": 0,
  "effectiveBet": 5.0,
  "kills": [
    { "fishId": "fish_1", "payout": 50.0, "multiplier": 10 },
    { "fishId": "fish_2", "payout": 250.0, "multiplier": 50 }
  ],
  "totalWinAmount": 300.0,
  "balance": 1450.50,
  "energy": {
    "currentCharge": 0,
    "maxCharge": 100,
    "isReady": false,
    "progressPercent": 0,
    "currentBet": 5.0
  }
}
```

---

## 2. Interactive Jackpot Wheel

### 2.1 Overview
When an eligible high-tier fish (e.g., `jackpot_fish`, `jackpot_dragon`, `fortune_terrapin`, etc.) is killed, there is a **50% probability** (`wheelTriggerRate: 0.5`) to trigger the **Interactive Jackpot Wheel**.

The wheel displays **6 slices (segments)** containing a mix of multiplier slices and progressive jackpot tier slices (Mini, Minor, Major, Grand).

### 2.2 Server Events & Payloads

#### A. Wheel Trigger Notification (`game:jackpot_wheel_triggered`)
Sent to the room when the wheel mini-game is activated:
- **Server Event**: `game:jackpot_wheel_triggered`
- **Payload**:
```json
{
  "wheelSpinId": "wheel_1795431200000_xy91z",
  "userId": "usr_9981",
  "fishId": "fish_jackpot_99",
  "fishType": "jackpot_fish",
  "bet": 1.0,
  "timeoutSeconds": 10,
  "segments": [
    {
      "segmentIndex": 0,
      "multiplier": 50,
      "label": "50X",
      "isJackpot": false
    },
    {
      "segmentIndex": 1,
      "multiplier": 0,
      "jackpotTier": "MINI",
      "label": "MINI",
      "isJackpot": true
    },
    {
      "segmentIndex": 2,
      "multiplier": 100,
      "label": "100X",
      "isJackpot": false
    },
    {
      "segmentIndex": 3,
      "multiplier": 0,
      "jackpotTier": "MINOR",
      "label": "MINOR",
      "isJackpot": true
    },
    {
      "segmentIndex": 4,
      "multiplier": 150,
      "label": "150X",
      "isJackpot": false
    },
    {
      "segmentIndex": 5,
      "multiplier": 0,
      "jackpotTier": "MAJOR",
      "label": "MAJOR",
      "isJackpot": true
    }
  ]
}
```

#### B. Client Spin Action (`JACKPOT_WHEEL_SPIN`)
Triggered when player taps screen or when 10s countdown ends:
- **Client Request** (`game:request` with ACK callback):
```json
{
  "type": "JACKPOT_WHEEL_SPIN",
  "payload": {
    "roomId": "room-joy-1",
    "wheelSpinId": "wheel_1795431200000_xy91z"
  }
}
```

- **Server ACK Callback**:
```json
{
  "success": true,
  "payload": {
    "wheelSpinId": "wheel_1795431200000_xy91z",
    "targetSegmentIndex": 1,
    "outcome": {
      "isJackpot": true,
      "tier": "MINI",
      "tierName": "MINI JACKPOT",
      "multiplier": 0,
      "winAmount": 128.50
    },
    "balance": 2433.40
  }
}
```

- **Room Broadcast Event (`game:jackpot_wheel_result`)**:
Broadcasted to all players in the room to show the winning animation:
```json
{
  "wheelSpinId": "wheel_1795431200000_xy91z",
  "userId": "usr_9981",
  "targetSegmentIndex": 1,
  "outcome": {
    "isJackpot": true,
    "tier": "MINI",
    "tierName": "MINI JACKPOT",
    "multiplier": 0,
    "winAmount": 128.50
  },
  "balance": 2433.40
}
```
