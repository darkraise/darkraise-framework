# Autotext input hold — design

**Status:** Approved by the owner on 2026-10-22 (design presented in chat; the 1-second limit confirmed).

**Origin:** Automator v0.3 register row 112, the finding "default Erase sends Backspaces from the action queue and
can interleave with further typing", reopened by the v0.3 audit of 2026-10-22.

## Problem

When an autotext trigger matches, `TriggerManager.MatchAutotext` queues an action that erases the typed text
(Backspaces), then types the replacement or runs the trigger's action. The queue is served after the hook callback
has returned, on a thread-pool thread by default (`TriggerOptions.UseThreadPool`). A key the user presses between the
match and the end of that work reaches the application first, or lands between the Backspaces and the replacement,
so the text comes out garbled. The window is the queue latency plus the time the typing takes (milliseconds, longer
for a long replacement or a paste), which a fast typist or a key rollover can hit.

## Design

While an expansion runs, the keyboard hook holds the user's keys and replays them after it.

1. `KeyboardHookData` gains `IsInjected`, read from the hook's `LLKHF_INJECTED` flag (0x10). The expansion's own
   Backspaces and text are injected; the user's keys are not. Injected events are never held.
2. `MatchAutotext` starts a hold on the hook thread, before the callback returns: a counter of running expansions
   goes up and a deadline is set one second ahead. The matching key itself is handled as it is today.
3. While the hold is on, every later non-injected keyboard event (down and up) is swallowed and appended to a queue.
   The check runs before the paused (`Disabled`) check.
4. The queued action ends the hold in a `finally` after it has erased and typed or run the trigger's action, on
   whichever thread ran it. Ending the hold drains the queue: it takes what is queued, replays it in order with
   `TriggerEnvironment.Replay` (`Keyboard.KeyDown`/`KeyUp`), and repeats until the queue is empty. The hold is
   cleared only by an empty check made under the lock the hook appends under, so no key arrives between the last
   replay and the end of the hold. A key that arrives during a replay is queued and replayed after it.
5. Replayed keys are injected, so they pass the hook and are processed as typing and hotkeys as if they had arrived
   late: the typed-character buffer sees them, and a replayed hotkey fires.
6. Limit: if the expansion has not ended one second after the match, the hook thread stops holding at the next key,
   passes that key, and queues a drain on the action queue. A blocked trigger action therefore cannot freeze the
   keyboard; keys held until then are replayed late, and keys after the limit may overtake them. This is a degraded
   case, not a design goal.
7. `TriggerManager.ReleaseHeld()` drains the queue unconditionally. The message loop calls it when it ends, after the
   hooks are uninstalled, so `Stop` and `Dispose` leave no key unsent.

Scope: autotext expansions only, `DontErase` ones included (the replacement text has the same interleave). Hotkeys,
mouse and window triggers are untouched.

## Decisions

- Pausing triggers (`Disabled = true`) does not release a hold: the expansion in flight finishes within the limit
  and replays what it held, so a pause needs no extra path.
- Every non-injected event is held, modifier key-ups included. A modifier the user releases during a hold still counts
  as down to the system until the replay, so an expansion that types in that window types with it. The window is the
  expansion's duration (milliseconds), and the same modifier was already down when the match happened; accepted.
- Two expansions overlapping (a replacement that itself matches another autotext) share one hold: the counter keeps
  it until both end.
- If the limit has passed and a new expansion starts before the old one ends, the old one's end decrements the new
  one's count. The hold then ends early, never late; accepted, because the old expansion has already run over the
  limit.

## Verification

- Unit tests with a fake environment (`TriggerManagerHoldTests`): held and replayed in order after the expansion;
  injected keys pass; the limit; `ReleaseHeld`; a stress test with the hook thread pressing keys while another
  thread runs the expansion, asserting every key is seen exactly once and in order.
- No desktop test can prove the real-keyboard path: a test's own injected keys are not held. After it lands, the
  owner types an autotext trigger followed at once by another key, by hand, in a real editor.
