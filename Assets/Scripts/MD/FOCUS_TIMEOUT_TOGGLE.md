# Focus Timeout Toggle (Socket.IO Manager)

A small change to the Socket.IO manager. It adds an Inspector checkbox that turns the
**60-second background timeout** on or off.

The game uses this timeout when the player leaves it: they switch tabs, minimize the app or lock
the phone. After 60 seconds away, the game closes the socket connection and shows the
disconnect popup.

During development this gets in the way: you switch to another window to check logs or
code, and the game disconnects. The new checkbox lets you turn it off **in dev builds only**.

---

## ⚠️ The rule

| Build | `Focus Timeout Enabled` checkbox |
|---|---|
| **PROD build** (anything that goes to players) | ✅ **CHECKED (ON)** |
| **DEV build** (local testing, internal dev builds) | ⬜ Unchecked (OFF) |

- The checkbox is **ON by default**, so a fresh setup is safe for prod.
- Turning it off is a **manual, dev-only** step.
- **Before you make a prod build, open the Socket.IO manager in the scene and make sure the box
  is CHECKED.** If it's unchecked, make it checked, save the scene and *then* build. Do not
  ship a build that was made with it unchecked. If you're unsure, make a new build with the box checked.

---

## Where to find it

Scene → `SocketManager` GameObject (the Socket.IO manager) → Inspector →
**Focus timeout** section → **Focus Timeout Enabled**.

---

## The code change (copy this into your game)

Almost every game has the same Socket.IO manager and the same focus timeout code, so the change
is the same everywhere. It touches **3 small spots**. Names below are from Jackpot Fishing's
`SocketIOManager.cs`. Your game may call the class `SocketController` or something similar,
but the methods are the same.

### 1. Add the Inspector field (near the other `[SerializeField]`s)

```csharp
[Header("Focus timeout")]
[Tooltip("Closes the connection after 60 s in the background. PROD builds: ON. Dev builds: OFF.")]
[SerializeField] private bool focusTimeoutEnabled = true;
```

### 2. `HandleFocusChange`: only start the timer when it's enabled

Add `focusTimeoutEnabled &&` to the `if` that starts the coroutine:

```csharp
internal void HandleFocusChange(bool focus)
{
    hasFocus = focus;

    if (!focus)
    {
        focusLostTime = Time.time;
        if (focusTimeoutEnabled && focusCheckRoutine == null && !isExiting && !isBeingDestroyed)   // ← changed
            focusCheckRoutine = StartCoroutine(FocusTimeoutCheck());
    }
    else
    {
        if (focusCheckRoutine != null)
        {
            StopCoroutine(focusCheckRoutine);
            focusCheckRoutine = null;
        }
    }
}
```

### 3. `FocusTimeoutCheck`: stop if it's switched off mid-countdown

Add `focusTimeoutEnabled &&` to the `while` condition:

```csharp
private IEnumerator FocusTimeoutCheck()
{
    while (focusTimeoutEnabled && !hasFocus && !isExiting && !isBeingDestroyed)   // ← changed
    {
        // ... unchanged ...
    }

    focusCheckRoutine = null;
}
```

That's it. Nothing else changes: the 60 s value, the socket close, the disconnect popup and the
JS focus bridge all stay as they were.

---

## Checklist

**After adding the change**
- [ ] Field added; the **Focus timeout** section shows in the Inspector.
- [ ] `focusTimeoutEnabled &&` added in `HandleFocusChange` and in `FocusTimeoutCheck`.

**Before every PROD build**
- [ ] **Focus Timeout Enabled is CHECKED.**
- [ ] Scene saved after checking it.
- [ ] Quick test: switch away from the game for more than 60 s, come back, and the disconnect popup shows.

**DEV builds only**
- [ ] Uncheck **Focus Timeout Enabled** if the timeout gets in the way while testing.
- [ ] Remember to re-check it before the next prod build.
