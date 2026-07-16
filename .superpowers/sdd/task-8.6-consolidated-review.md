# Task 8.6 — Consolidated review (347296c..d967e12)

**Reviewer:** consolidated review agent
**Date:** 2026-07-16
**Range:** `347296c..d967e12` (38 commits; 30 src files, plus tests/samples/ledger). Reviewed at HEAD `d127bb9` (one docs-only commit past the range end — no src delta).
**Verdict: APPROVED**

No Critical or Major findings. Everything the controller verified was independently corroborated; four revert-and-rerun vacuity checks all confirm the fixes have teeth. The findings below are Minor / informational only.

---

## Verification run (all in an isolated worktree, throttled)

| Check | Result |
|---|---|
| `dotnet build "Darkraise Framework.slnx" -m:4` | 0 Error(s), exit 0 (build succeeds) |
| Suite (`capped.runsettings`) | **6,364 passed / 1 skipped / 0 failed** — matches expectation |
| DRUI020 (`-t:Rebuild`, raw ÷ 2) | raw 800 → **400** — matches the pin (no new src literals leaked) |
| GUI harness (`Win32UIGuiVerify`, `--no-build`) | **4/4 PASS, exit 0**, ~4.3s |
| Vacuity: DetachCascadeTests (cascade reverted) | 3 fail / 2 green — matches controller |
| Vacuity: MenuPopupThemeTests (re-push reverted) | 3/3 fail — matches controller |
| Vacuity: HwndGuardTests (guard neutered) | throw-test fails, flag smoke-test green |
| Vacuity: PopoverAncestorScrollTests (subscribe reverted) | both renamed CloseThenReopen tests fail |

Cleanup: `dotnet build-server shutdown` run; no stray `testhost`/`vstest`/harness processes; worktree restored clean.

---

## Cluster A — framework src (highest priority)

### A1. `5301b1c` — detach tickable-leak fix (25 files) — SOUND

The 21/22-control migration from a private cached `_scheduler` field to the base `Control.TickScheduler` is behavior-preserving. Verified per control (full diff read on all of them; grep confirms **zero** leftover private `FrameScheduler?` fields in `Controls/`):

- Every control registers by storing `OwnerWindow?.FrameScheduler` into `TickScheduler` and releases via `TickScheduler?.UnregisterContinuous(this)` — **register and release always target the same object** (the registration-time scheduler cached in the field), never `OwnerWindow.FrameScheduler` re-resolved at release. This is exactly why the Popover "borrows the trigger's owner window" case is safe: release uses the cached scheduler, not the current OwnerWindow.
- `BusySpinner` uses a driver/`owner` variant (`owner.TickScheduler`, `scheduler.RegisterContinuous(owner)` / `owner.TickScheduler.UnregisterContinuous(owner)`) — the scheduler holds `owner`, and detach releases `owner`; consistent.
- The `OwnerWindow` setter is now symmetric: release fires **only** on non-null→null. On non-null→non-null it does only `SyncThemeIfStale` (unchanged pre-existing behavior); on null→null neither branch runs. **No new theme side effect on detach** — `SyncThemeIfStale` still runs solely on the attach (value!=null) branch.
- Cascade correctness: `PropagateDetach` clears `OwnerWindow` bottom-up across the subtree; the attach path (`Add`/`PropagateVisualMode`) restores top-down; registration is lazy in each control's `ArrangeOverride`/state-trigger, so ordering is immaterial.
- Structural note (not a defect): the migration only touched controls that *cached* a scheduler. Many other continuous-tick consumers (Calendar, ComboBox, DataGrid, Drawer, ListBox, ModalDialog, MultiSelect, DockPane, CascadeSelect, CodeDisplay, MenuItemsView…) register directly against `OwnerWindow?.FrameScheduler` without caching. The cascade fixes their nested-leak too — via the FrameScheduler's pre-existing defensive "drop when OwnerWindow is null" pass in `Tick()` — so both groups are covered with no conflict.

DetachCascadeTests are meaningful. Cascade-only revert → the exact 3 predicted failures (`Detach_ReleasesNestedTickable`, `Detach_ClearsOwnerWindow_OnNestedDescendants`, `Detach_ThenReattach_ToADifferentWindow_Repoints`) with the 2 reattach guards staying green. **Corroborates the controller's teeth-check.**

### A2. `b74d8ee` + `3f343ff` — PopupChrome + HWND guard (controller's own, previously unreviewed) — SOUND

- `PopupChrome.cs`: COLORREF byte order correct (`R | G<<8 | B<<16` = `0x00BBGGRR`), zero-handle guards, `ref`+`sizeof`, no reflection — AOT-clean.
- `NativeWindow.DisallowHandleCreation`: throws **before** any allocation (`WindowClass.Register`/`GCHandle.Alloc`), so a blocked call leaks nothing. It's an `internal static` defaulting `false` in the framework and armed only by the **test** assembly's `[ModuleInitializer]` — **no production behavior change**, AOT-safe. Neutering the throw fails `CreateHandle_UnderTheGuard_Throws` while the armed-flag smoke test stays green.

### A3. `6efd1bf` — MenuPopup DWM frame re-push on theme change (#17) — SOUND

The inline COLORREF expression removed from MenuPopup/Popover is byte-for-byte equal to `PopupChrome.ColorRef`, so the refactor is behavior-preserving; the new `OnThemeChanged` override adds the actual fix (re-push border from live tokens). The comment about sub-popups self-receiving the callback is accurate (HWND-owning popups self-subscribe to `TokensChanged` in `CreateHandleCore`). `_pushedBorderColor` is resolved even when `Handle==0`, which is a clean HWND-free test seam. Reverting the re-push → 3/3 RED. **Corroborates the controller.**

### A4. `af8b53f` — drop dead lens-row skip in `CodeDisplay.MultiCaret` — VERIFIED DEAD

Independently confirmed the removed branch was a no-op. `EmitLineRows` emits a lens row (`_rowStart = -1`, same line number) immediately above the line's first text row (`_rowStart = 0`). Therefore `RowToLine(lensRow) == RowToLine(lensRow+1)` (both index the same `_visibleLines` entry), and `RowSegBase` resolves to 0 for both (`VisualColumn(line, -1)` returns 0 because `end = Min(-1, len) = -1` skips the loop; `VisualColumn(line, 0)` is trivially 0). The old `row = row+1` skip produced the identical `(Line, VisCol)` pair.

`fb3dcb3` — honest rename of the Popover reopen tests: accurate. They cover the settled close→reopen cycle, not the reopen-during-leave path (unreachable HWND-free). Both renamed `CloseThenReopen` tests fail when the shared `SubscribeToAncestorScroll` is removed — real teeth.

### A5. `d8a7164` (part) — `MultiSelect.Placeholder` default → `""` — SOUND

Now matches `ComboBox`/`CascadeSelect` (both `= ""`, verified). Empty default renders nothing until the consumer sets copy — no rendering concern.

---

## Cluster B — GUI verification harness (`1d5f0f6`, `7c8deb9`) — SOUND

- **Resource cleanup on every path:** `CheckRunner` wraps each check in try/catch/finally with a guarded `ctx.Unmount()`, so residue never leaks between checks. `SamplePixel` releases its DC in `finally`. `PumpOnce` correctly re-posts `WM_QUIT` rather than swallowing it (nested-pump correctness). The 120s watchdog `Environment.Exit(99)` on force-exit skips managed cleanup, which is acceptable — the process dies and the OS reclaims; the distinct exit code 99 also cleanly separates "hung" from "N checks failed".
- **Tolerances/assertions are sound and non-vacuous:** every check calls `Verify.Discriminable` (reference colours must be > 2× tolerance apart) to prevent vacuous passes, and independently proves the control actually rendered (center/mid-edge sample) before asserting corners show background — so "corner is background" can't pass for an unpainted control. `PopupFrameThemeRepushCheck` layers three claims (MinChange 24, relative Nearer, absolute ColorNear 8) with documented tolerances.
- AOT-clean: explicit check registration, no reflection scanning. `PersistTheme=false` avoids writing harness theme flips to user settings.

Ran it: 4/4 PASS, exit 0.

---

## Cluster C — demo-only (8.6a/b/c) — SPOT-CHECKED, SOUND

- **Token gallery (`861a65b`):** resolves LIVE — no hex/`Color.FromArgb`/`0x…` literals anywhere in `TokenGalleryDemos.cs`; every specimen paints from a `t => t.SomeToken` selector against `Tokens` (== `ThemeManager.Current`) inside `OnPaintContent`, and printed hex is formatted from the live colour at paint time.
- **State/busy rows use real APIs, not fakes:** `Button.IsBusy`, `DataGrid.IsBusy` (with a live `IsOnChanged` toggle), `Chart.IsBusy`, `CheckBox.IsBusy`, `InputOTP.IsBusy`/`HasError`, `RadioGroup.HasError`, `RatingGroup.Enabled=false`. All are genuine control-state properties (they compile against the shipped controls). No faked busy states found.
- **Honest-copy fixes are genuine faithfulness corrections:** `c4d3006` reworded a StatusBar snippet that falsely claimed interactive cells render identically to inert ones at rest, after a capture pass showed Ghost Sm sits a step brighter. `d8a7164`/`8d7d3c1`/`1438bf0`/`e40766d` align copy and key mappings with the spec.

---

## Minor / informational (no action required)

- **M-1 (informational):** the `OwnerWindow` setter only releases on non-null→null. A hypothetical direct window-to-window reassignment (non-null→non-null) would leave the old registration in place — but this is pre-existing behavior the fix preserves, and no code path re-parents without first routing through `Detach` (→null). Worth a one-line invariant comment if a future host ever moves a live subtree between windows without detaching.
- **M-2 (informational):** `HwndGuardTests.Guard_IsArmedForTheWholeSuite` is close to tautological (it asserts the flag the module initializer just set). Harmless smoke test; the sibling throw-test carries the real coverage.
- **M-3 (informational):** `MenuPopup._pushedBorderColor` records a resolved colour even when `Handle==0` (no actual DWM push happened). This only matters as a test seam; production re-pushes correctly at show-time, so there is no user-visible effect.
