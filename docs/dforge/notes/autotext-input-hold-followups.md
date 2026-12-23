# Autotext input hold — open findings

Left open by the whole-branch review; none blocks the merge.

- Replay rebuilds the scan code and extended flag from the virtual key, so Numpad Enter replays as Enter and some navigation keys differ (`TriggerEnvironment.Replay`). Carry the original scan code and flags if it matters.
  Fixed (9df55b22f): the replay sends the scan code and the extended-key flag the key was pressed with.
- An action that runs longer than one second (a script, a paste with clipboard waits, `SendText` with a text speed) lets later keys through at the first key after the limit; consider a per-trigger opt-out or a documented note.
  Closed (b1d8f85e1): `AutotextTrigger` documents the limit, and that first key goes out behind the held ones.
- `InputSink.SendInput` discards its result, so a replayed key blocked by UIPI or a locked desktop is lost silently; report a short insert through `AutomationFaults`.
  Fixed (aee2fb5c5), with `AutomationSettings.ThrowOnBlockedInput` set: the replay reports the lost key to `AutomationFaults`. Without it, the default, the key is still lost silently.
- No report is made when the one-second limit releases the hold.
  Fixed (b1d8f85e1): `AutomationFaults` gets a `TimeoutException` that names the expansion.
- A stalled `Replay` (`SendInput` blocked) holds keys with no deadline during a drain, and `_draining` is not cleared in a `finally`.
  Fixed (b1d8f85e1): after a further second in which no held key goes out, later keys pass and `AutomationFaults` gets a `TimeoutException`; the release of a key whose press is still held waits behind that press. `_draining` is cleared under the hold lock on purpose, not in a `finally`.
- The one-key drain assumes `SendInput` returns after the hook has seen the injected key; verify by hand (type a trigger, then a second trigger plus a key during the first expansion).
- The stale-expansion count after an overrun and the `LLKHF_INJECTED` mapping have no unit test, and no manual check has been run for them (as of 2026-10-23), nor for the one-key drain above.
  The unit tests exist now (b1d8f85e1 in `TriggerManagerHoldTests`, 9df55b22f in `LowLevelHookTests`); the manual checks are still open.
- Spec items 4 and 7 still describe the batch drain and the unconditional `ReleaseHeld`; update them to the one-key drain and the early return when another drain runs.
