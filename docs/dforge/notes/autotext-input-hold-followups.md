# Autotext input hold — open findings

Left open by the whole-branch review; none blocks the merge.

- Replay rebuilds the scan code and extended flag from the virtual key, so Numpad Enter replays as Enter and some navigation keys differ (`TriggerEnvironment.Replay`). Carry the original scan code and flags if it matters.
- An action that runs longer than one second (a script, a paste with clipboard waits, `SendText` with a text speed) lets later keys through at the first key after the limit; consider a per-trigger opt-out or a documented note.
- `InputSink.SendInput` discards its result, so a replayed key blocked by UIPI or a locked desktop is lost silently; report a short insert through `AutomationFaults`.
- No report is made when the one-second limit releases the hold.
- A stalled `Replay` (`SendInput` blocked) holds keys with no deadline during a drain, and `_draining` is not cleared in a `finally`.
- The one-key drain assumes `SendInput` returns after the hook has seen the injected key; verify by hand (type a trigger, then a second trigger plus a key during the first expansion).
- The stale-expansion count after an overrun and the `LLKHF_INJECTED` mapping have no unit test, and no manual check has been run for them (as of 2026-10-23), nor for the one-key drain above.
- Spec items 4 and 7 still describe the batch drain and the unconditional `ReleaseHeld`; update them to the one-key drain and the early return when another drain runs.
