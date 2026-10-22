# Task report — leaked `IFrameTickable` after navigation

**Verdict: REAL.** The mechanism holds and is now fixed at the root. One link in the brief's trace
was misidentified (link 1 — `AppShell` is not the navigation detach site), but the misattribution
does not rescue the bug: the real navigation path reaches the same defective primitive, and so does a
second path the brief did not mention (`Popover.Teardown`).

Investigating it also surfaced a **second, pre-existing defect** — a detached-then-reattached
tickable never ticks again — which is coupled to the fix and is repaired by the same change.

---

## 1. Evidence chain

Every link confirmed or refuted against the code, in order.

| # | Brief's claim | Verdict | Evidence |
|---|---|---|---|
| 1 | `AppShell.cs:~233` navigates via `Detach` | **REFUTED** | `AppShell.cs:228-238` is `RebuildLayout`, reached only from the `ShowSidebar`/`RightPanel`/`BottomPanel`/`TopBar` setters. It is not a navigation path. |
| 1' | (actual) navigation detaches a cached page | **CONFIRMED** | `NavigationHost.ShowActive` (`NavigationHost.cs:95`) calls `Detach(_current)`; `_cache` (`:14`, `:118`) retains the page root, so it is **not** disposed. `AppShell.NavigateAsync` also caches screens in `_screens` (`AppShell.cs:112-119`). |
| 2 | `Detach` clears state only on the direct child | **CONFIRMED** | `ContainerControl.cs:94-100` (pre-fix) set `IsVisualNode`/`OwnerWindow`/`Parent` on `child` only. No recursion, and no inverse of `PropagateVisualMode` existed anywhere. |
| 3 | `OwnerWindow` setter does not cascade | **CONFIRMED** | `Control.cs:78-87` (pre-fix) assigned `_ownerWindow = value` with no descendant walk. |
| 4 | `FrameScheduler.Tick` drops only on `OwnerWindow is null` | **CONFIRMED** | `FrameScheduler.cs:78-92`: orphan guard is exactly `if (control.OwnerWindow is null)`; otherwise it ticks and calls `_owner.InvalidateVisual()` once per frame while any control stays registered. `StopIfIdle` (`:113`) cannot fire while `_continuousControls.Count > 0`. |

**Conclusion:** a tickable nested *inside* a detached page keeps a non-null `_ownerWindow`, never
trips the orphan guard, and keeps the window repainting at 8ms (`timeBeginPeriod(1)`) for the
process lifetime.

### Counter-checks the brief required (all cleared)

- **Does anything else null descendants' `OwnerWindow`?** No. `DisposeTree` (`ContainerControl.cs:114-125`)
  recurses, but only on the `Remove`/dispose path — `Detach` deliberately avoids it. `PropagateVisualMode`
  (`:127`) cascades on **attach** only; it had no detach counterpart.
- **Does `CountdownTimer` unregister when hidden/detached?** No. `Unregister()` is reachable only from
  `Pause()`, elapse, and `OnDisposing` (`CountdownTimer.cs:35-39, 94-100, 133-137`). Detach hits none.
- **Does `RegisterContinuous` dedupe / self-clean?** It dedupes (`HashSet`, `FrameScheduler.cs:19`) but
  self-cleans *only* via the `OwnerWindow is null` guard.
- **Does the shell rebuild pages per navigation?** No — it caches, twice over (`_screens`, `_cache`).
- **Is `StopIfIdle()` reached?** Yes, every `Tick`, but it no-ops while a leaked control stays registered.

### Corroboration already in the tree

`AlertDialog.cs:73-77` carries a self-heal workaround whose comment states the invariant outright:

> a parented-but-invisible control isn't caught by orphan removal (that only handles `OwnerWindow == null`).

That is the same guard failing for a sibling reason, fixed there by a per-control patch. This task
fixes the class rather than a second instance of it.

### Blast radius is wider than the demo page

The brief's suspected trigger (demo `CountdownTimer` page) is real but is not the only one.
`Popover.Teardown` (`Popover.cs:688-694`) detaches `Content` on **every popover close**, and
`Popover.cs:493-501` deliberately borrows the trigger's `OwnerWindow` so that content tickables can
register. Pre-fix, every close leaked exactly the controls that comment enumerates — "ToggleSwitch
thumb, Animate, Collapsible slide". `TabControl` detaches cached outgoing tab content at five sites.
This was a framework-wide defect on any cached-subtree detach, not a demo-only one.

---

## 2. The second defect (pre-existing, and coupled)

Releasing the registration is necessary but not sufficient. All 21 registering controls guard
re-registration on their **own private** cached scheduler field:

```csharp
if (_scheduler is null && IsRunning && IsVisualNode && OwnerWindow?.FrameScheduler is { } fs)
```

Once dropped from the scheduler, that field stays stale, so the guard blocks re-registration forever.
This is **already broken today** for direct children (which do clear `OwnerWindow`) — proven RED
before any fix:

```
DetachCascadeTests.DirectChildTickable_Detached_ThenReattached_ResumesTicking [FAIL]
Expected: 1
Actual:   0          // re-added, IsRunning == true, registered nowhere — silently frozen
```

This is why the cascade could not ship alone: it would have traded a repaint storm (hang) for a
frozen animation on navigate-back. The two defects share one root — `Detach` had no inverse — and are
fixed together.

---

## 3. Failing tests and RED evidence

New file: `tests/Darkraise.Tests/Win32UI/DetachCascadeTests.cs` (5 tests, HWND-free via
`SetFrameSchedulerForTest`; asserts registration counts through
`ContinuousRegistrationCountForTest`, never timing).

RED before the fix — each for the hypothesized reason:

| Test | RED evidence |
|---|---|
| `Detach_ClearsOwnerWindow_OnNestedDescendants` | `Assert.Null` failure: `Actual: Window { … }` — **the root cause, directly observed** |
| `Detach_ReleasesNestedTickable_FromTheFrameScheduler` | `Expected: 0, Actual: 1` after `Detach` + `Tick` — **the leak** |
| `Detach_ThenReattach_ToADifferentWindow_RepointsNestedTickable` | `Expected: 0, Actual: 1` |
| `DirectChildTickable_Detached_ThenReattached_ResumesTicking` | `Expected: 1, Actual: 0` — the pre-existing freeze |
| `Reattach_RestoresNestedTickable_AndItResumesTicking` | **GREEN before the fix** — deliberate: the over-correction pin (see §5) |

All 5 GREEN after the fix.

---

## 4. Root-cause fix

Commit `5301b1c` — `fix(win32ui): release tick registration on detach` (local only, not pushed).

1. **`ContainerControl.PropagateDetach`** — the missing inverse of `PropagateVisualMode`; `Detach`
   now cascades `OwnerWindow` through the whole subtree. Deliberately narrow: descendant `Parent`
   links are preserved (the subtree must re-attach whole) and `IsVisualNode` is still cleared on the
   detached root only, so HWND-mode re-adds behave exactly as before.
2. **`Control.OwnerWindow` setter** — already documented as *the* attach seam; made symmetric by
   releasing the continuous-tick registration when it goes non-null → null.
3. **`Control.TickScheduler`** — the per-control cached scheduler moves to the base so detach can
   clear it uniformly, which is what lets the existing `ArrangeOverride` triggers re-register on
   re-attach. Applied to 21 controls plus `BusySpinner` (which caches on behalf of its *owner*, so
   its bookkeeping now lives on the owner it actually registers — a simplification, not a special
   case). **Pure storage move: no per-control register/unregister logic changed.**

No control is special-cased; `CountdownTimer` is only the test's vehicle. NativeAOT compatibility is
unaffected (a field and a method; no reflection).

---

## 5. Proof re-parenting is not broken

This was the crux, and it is pinned in both directions rather than argued.

- `Reattach_RestoresNestedTickable_AndItResumesTicking` **passed before the fix and still passes**.
  That is the over-correction guard: it fails the moment the cascade releases something the attach
  path cannot restore.
- `Detach_ThenReattach_ToADifferentWindow_RepointsNestedTickable` pins the **Popover** shape
  specifically — a subtree re-attached onto a *different* window (Popover borrows the trigger's
  owner, `Popover.cs:499-501`). Asserts the old window's count falls to 0 **and** the new window's
  rises to 1.
- **Full suite: zero regressions.** `Detach` has 15+ callers — Popover, TabControl (×5), Drawer,
  ModalDialog, AdornedInput, DockPane, InputGroup, WindowDialog, NavigationHost — all green.

The fix is restorable by construction: release happens on the `OwnerWindow` setter, and every attach
path in the framework already writes a non-null `OwnerWindow` (`Add`/`PropagateVisualMode`,
`PropagateRetainedMode`, Swap/Toggle/Animate swaps, DataGrid/TreeView hosts). Restoration rides the
path that already existed.

---

## 6. Gate numbers

All from runs verified `Build succeeded` explicitly (grepped, not inferred).

| Gate | Baseline | Final |
|---|---|---|
| Suite | 6,359 passed / 1 skipped / 0 failed | **6,364 passed / 1 skipped / 0 failed** (+5 new) |
| Build | `Build succeeded`, 0 errors | `Build succeeded`, 0 errors |
| DRUI020 | 400 (raw 800 ÷ 2) | **400 (raw 800 ÷ 2)** — unchanged, `-t:Rebuild` |

`csharpier format` run on all changed files (standalone CLI). `dotnet build-server shutdown` run;
zero stray `testhost`/`vstest` processes confirmed.

---

## 7. Named deferrals

1. **`DEFER-DEMO-COUNTDOWN-PAGE`** — `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs:584-607`
   builds auto-running `CountdownTimer`s. Now correctly released on navigate-away and resumed on
   navigate-back. No demo change is *required*; a demo-side pause/resume affordance would be a
   product decision. `samples/**` was off-limits (two concurrent agents own it).
2. **`DEFER-ALERTDIALOG-SELFHEAL`** — `AlertDialog.cs:73-77`'s `Closed += () => IsBusy = false;`
   workaround addresses the *parented-but-invisible* variant, which this fix does **not** cover
   (an invisible control legitimately keeps a non-null `OwnerWindow`). The workaround remains
   correct and load-bearing; leave it. Worth a follow-up on whether visibility should gate ticking
   framework-wide, which would retire the per-control patch.
3. **`DEFER-TICK-REGISTRATION-HELPER`** — 21 controls still hand-roll the identical
   `if (TickScheduler is null && …) { TickScheduler = fs; fs.RegisterContinuous(this); }` /
   `TickScheduler?.UnregisterContinuous(this); TickScheduler = null;` pair. The *state* is now
   centralized; the *logic* is not. A `RegisterContinuousTick()`/`UnregisterContinuousTick()` pair
   on `Control` would retire the duplication. Deliberately excluded here: it changes 21 controls'
   behaviour-bearing code, whereas this commit's migration was a pure storage move.
4. **`DEFER-TRANSITION-DETACH`** — `_transitionControls` self-cleans when `IsAnimating` goes false
   (`FrameScheduler.cs:62-75`), so a detached mid-tween `Transition` is time-bounded, not an
   infinite leak. Not fixed here; noted so the asymmetry with `_continuousControls` is a known
   choice rather than an oversight.

---

## 8. Correction to the brief

Link 1 was wrong: `AppShell.cs:233` is `RebuildLayout` (region-property changes), not navigation.
The brief's conclusion survived because the actual navigation path — `NavigationHost.ShowActive` —
calls the same defective `Detach`, and the comment the brief quoted ("Remove disposes… wrong for the
rail") belongs to `RebuildLayout`, a different caller of the same primitive. The hypothesis was right
about the primitive and the consequence, and wrong about the caller.
