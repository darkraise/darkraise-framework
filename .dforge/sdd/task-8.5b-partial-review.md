# Task 8.5b — partial review (§M #33, #34, #20, #18, #16)

**Reviewer:** review agent · **Date:** 2026-07-16 · **Range:** `b2dd921..347296c` (fixed)
**Out of scope:** #17 (landed separately as `6efd1bf`), #35 (concurrent agent).

> Context: the implementer's machine kernel-crashed (hardware fault) after its fifth commit. These
> five commits landed with **no report and no review**. Every claim below is re-derived from the
> diff and from runs performed by this review — nothing is taken from an implementer assertion,
> because there are none.

## Verdict: **APPROVED WITH FIXES**

All five product fixes are correct and independently verified. Four of the five commits carry
genuinely RED-first tests. The fixes ship as-is; the two findings below are follow-ups, not blockers
— neither describes wrong product behaviour, both describe **test coverage that claims more than it
proves**, which on this roadmap is worth a ticket rather than a revert.

## Verification performed (this reviewer, not reported)

Isolated `git worktree` at the pinned commits, so the live working tree (concurrent #35 agent) was
never touched. Build `-m:4`, tests via `capped.runsettings`. Build servers shut down; no stray
`testhost`/`vstest.console`; worktree removed.

| Check | Result |
| --- | --- |
| Build at `347296c` | `Build succeeded` explicitly confirmed, 0 errors |
| Suite at `347296c` | **6,354 passed / 0 failed / 1 skipped** = baseline 6,334 **+20** ✔ |
| DRUI020 at `347296c` | 800 raw ÷ 2 = **400** — exactly on pin, no drift ✔ |
| Suite at HEAD `6efd1bf` (guard armed) | **6,359 passed / 0 failed / 1 skipped** ✔ |
| The 20 new tests at HEAD w/ `NativeWindow.DisallowHandleCreation` | **20/20 pass** → no real HWNDs ✔ |
| NativeAOT | No reflection introduced anywhere in the diff ✔ |
| Scope creep | None. Every touched file maps to an in-scope finding ✔ |

## Vacuity audit (the core of this review)

Method: revert each commit's **product** change while keeping its tests *and* its test seams (a
blanket revert would break compilation, not produce RED), rebuild, re-run.

| # | Commit | Tests | RED without fix | Green without fix | Verdict |
| --- | --- | --- | --- | --- | --- |
| #33 | `120a2cb` | 3 | **2** | 1 (negative control) | **Genuine** |
| #34 | `3600718` | 5 | **3** | 2 (1 control + **1 vacuous**) | **Genuine**, one vacuous test |
| #20 | `13972e4` | 4 | **3** | 1 (negative control) | **Genuine** |
| #18 | `f906558` | 3 | **2** | 1 (negative control) | **Genuine** |
| #16 | `347296c` | 5 | **3** | 2 | **RED, but mis-targeted** (Finding 1) |

Every "green without fix" row except one is a deliberate **negative control** asserting the fix does
*not* over-correct (e.g. `FindMatch_WithAnInlayChipOutsideTheSpan_KeepsItsWidth`,
`ComboBox_ReopeningWithAnUnchangedSelection_StaysPut`, `RenameRect_..._WithoutCheckBoxes`). Those
are correct by design and are a point in the implementer's favour — this is the "classic
over-correction" guard the roadmap asks for.

Failure reasons were checked individually and are all correct-cause, e.g. #20 fails
`Expected: 43 / Actual: 21` (the 22px checkbox column: `CheckBoxSize 16 + CheckBoxGap 6`), matching
its commit message exactly.

---

## Finding 1 — **Major** — #16's tests cannot reach the branch #16 is about

**Evidence (decisive).** I re-broke *only* the actual defect site — the reopen-during-leave branch —
restoring its pre-fix inline body and leaving every other path fixed:

```csharp
if (_leaving && Handle != IntPtr.Zero)
{
    _leaving = false;
    _isOpen = true;                 // was: LogicalOpen();
    if (!_openPopovers.Contains(this))
        _openPopovers.Add(this);
    PushOverlayRegistration();      // no SubscribeToAncestorScroll — the original bug, restored
```

**The full suite stayed green: 6,354 passed / 0 failed.** The exact defect #16 names is unprotected.

**Why.** `Open()` short-circuits at the HWND-free seam *before* the reopen branch:

```csharp
if (HwndFreeOpenForTest) { MarkOpenForTest(); Opened?.Invoke(); return; }   // line 413
if (_leaving && Handle != IntPtr.Zero) { ... }                             // line 424 — never reached
```

`PopoverAncestorScrollTests` therefore only ever exercises `MarkOpenForTest → LogicalOpen`. Its three
RED tests went red because the *old seam* was a hand-written subset that never subscribed — not
because production's reopen path was broken. `Open_SubscribesToTheAncestorScrollViewer` fails
pre-fix even though the pre-fix **full-open path was never broken** (it subscribed at the end of the
show sequence). That is the tell.

**This is structural, not negligence.** The branch is unreachable HWND-free by construction: it
needs `Handle != IntPtr.Zero`, and `_leaving` is *only* ever set under
`AnimateTransitions && Handle != IntPtr.Zero && _d2dManager is not null` (`Close()`). Both
conditions require a real HWND, which the suite's armed guard forbids. **The implementer's response
was the right one**: routing every open path through a single `LogicalOpen()` means the bug cannot
recur without someone deliberately re-inlining it. The fix is correct — I verified the reopen branch
now calls `LogicalOpen()`, and that `Opened?.Invoke()` still fires on it (which is also what makes
#18's fix work on this path).

**What to fix:** the *claim*, not the code. `Reopen_ResubscribesToTheAncestorScrollViewer` reads like
it pins the reopen-during-leave path; it pins the seam's fidelity to `LogicalOpen`. A future
maintainer will trust it and be wrong.
- Rename to say what they pin (e.g. `LogicalOpen_SubscribesToTheAncestorScrollViewer`), or add a
  class-level note that the leave-animation reopen branch is HWND-only and verified structurally.
- Ledger the reopen-during-leave path as **inspection-verified, not test-verified**, and add it to
  the user's manual feel-pass list (below).
- Optional, larger: a `_leaving` test seam would make the branch drivable HWND-free. Not required.

## Finding 2 — **Minor** — #34's `IsLensRow` branch is dead code with a vacuous test

```csharp
if (IsLensRow(row))
    row = Math.Min(row + 1, Math.Max(0, VisibleRowCount() - 1)); // a lens row maps to the line it annotates
```

**Removing this branch leaves all 523 CodeDisplay tests green.** It is provably behaviour-free:

- `RowToLine(lensRow)` already returns the annotated line — the row table adds the lens row as
  `_visibleLines.Add(line)` (`CodeDisplay.Folding.cs:235`), i.e. the comment's stated mechanism is
  already true **without** the branch.
- `RowSegBase(lensRow) = VisualColumn(line, _rowStart[lensRow] = -1)`, and `VisualColumn` computes
  `end = Math.Min(rawIndex, line.Length)` then loops `i < end` — with `-1` the loop never runs and
  it returns `0`, identical to the `row+1` segment's base of `0`. Same for wrapped lines (`row+1` is
  always segment 0).

So both components of the returned tuple are identical either way, in every case. The accompanying
test `LensRow_ItselfMapsToTheLineItAnnotates` passes **before** the #34 fix too (raw `row 1 → line 1`
coincides) — it is vacuous by the brief's own definition and discriminates nothing.

The branch is *harmless* and arguably defensible as a guard against the `-1` sentinel reaching
`VisualColumn` — but that is **not what its comment says**, and this roadmap has caught five
comments asserting an unverified WHY. Either delete the branch, or keep it and rewrite the comment
to state the real constraint (the `-1` lens sentinel), and pin it with a test that actually fails
without it. The other four #34 tests are genuinely RED and cover folds, wrap segment base, and the
one-for-one control case.

## Finding 3 — **Minor** — `LogicalOpen`'s doc comment narrates the fix

Its doc block explains that "the reopen-during-leave branch re-registered the overlay but skipped
`SubscribeToAncestorScroll`…". That is accurate (I verified it against the pre-fix code) but it
documents *this task's bug* in a comment, which the repo's comment discipline puts in the PR
description precisely because it rots. The load-bearing half — "every open path routes through here
so none can drift" — is worth keeping; the historical narrative is not.

**Comment audit — everything else passes.** I checked each new mechanism claim against the code and
all are verifiable and true:
- `DebugBoxPositionAtRow`: "the Shift+Alt drag … needs real key state" → **verified**,
  `CodeDisplay.Input.cs:282` reads `NativeMethods.GetKeyState(0x12)` directly.
- `RenameRectForTest`: "only arranged under a real window" → **verified**,
  `TreeView.Editing.cs:56-62` returns early when `OwnerWindow ?? FindOwnerWindow()` is null.
- "the list outlives each open, so re-arm it every time" → **verified**, `_list` is built once in
  `EnsurePopover` and reused.
- `SpanWidth` and `NodeContentX` doc blocks → **verified** against `InlayShift` / `DrawNodeCheckBox`.

---

## §M #15 — adjudication (decided in the implementer's stead)

**#15 is CLOSED. It was already fixed before this range began. No ticket needed.**

The brief's premise is **stale** — it is 2026-07-10 audit vintage, and the tree moved. `LogicalClose`
already clears `_hoveredChild` at `b2dd921` (the range baseline), i.e. *before* the implementer
started:

```csharp
// Same for the hovered child: without this a reopened popover paints a stale hover on whatever
// child the pointer last sat over. Mirrors the leave block in the WM_MOUSEMOVE handler above.
if (_hoveredChild is not null) { _hoveredChild.IsHovered = false; _hoveredChild.OnMouseLeave(); _hoveredChild = null; }
```

- **Fixed by** `51761ce` — *"fix(win32ui): refresh hover after wheel scroll; clear stale menu/popover
  hover (**§M #7/#29/#39/#14/#15**)"*, which names #15 in its own subject.
- **Ancestry:** `git merge-base --is-ancestor 51761ce b2dd921` → **true**. It predates the range.
- **Covered by** `tests/Darkraise.Tests/Win32UI/PopoverHoverClearTests.cs` →
  `LogicalClose_ClearsHoveredChild_AndFiresLeave` asserts no stale hover survives to a reopen.
- **Not silently fixed in this range** — the `b2dd921..347296c` diff does not touch that block.

**Is it the same defect surface as #16?** Yes — same *class* and same *surface*: both are latched
state across close→reopen in `Popover`, and both are resolved by the same principle, making
`LogicalClose` and `LogicalOpen` exact counterparts. That is worth recording: #15 fixed the close
side, and #16 completes the symmetry on the open side. The `LogicalOpen` extraction is the correct
structural end-state for this pair, and there is now one place per direction where a future
open/close state item must be registered.

## Per-finding notes

- **#33 `120a2cb`** — correct. Extends beyond the brief (which named only `PaintOccurrences`) to
  `PaintMatches`, which has the identical defect. That is completeness, not scope creep, and the
  commit message says so. Three call sites now share one `SpanWidth` helper matching the selection
  path's reference implementation.
- **#34 `3600718`** — correct, and legitimately broader than the brief: it also fixes the *visual
  column* for wrapped rows (`RowSegBase(row) + offset`), which the brief did not mention. Behaviour
  is unchanged for unwrapped rows (`RowSegBase` = 0). See Finding 2.
- **#20 `13972e4`** — correct, and **no arrange-clobber**: `RenameRect` and `ContentRectForIndex`
  compute `contentX` fresh from `node.Level`/`ShowCheckBoxes` on every call; nothing is cached, so a
  relayout cannot strand a stale rect. The `TreeView.cs` paint refactor is **provably
  behaviour-identical**: `indent = node.Level * IndentSize` (line 239), and the removed literal `4`
  *is* `CheckBoxLeadGap = 4`, so the no-checkbox path is byte-for-byte the old arithmetic. DRUI020
  stayed at 400, so no literal-baseline drift either direction.
- **#18 `f906558`** — correct, and the strongest test of the five: it drives the **real** pipeline
  (`OnClick → Toggle → Open → Opened`) through `HwndFreeOpenForTest`, pins
  `Assert.Equal(IntPtr.Zero, popover.Handle)`, and covers both ComboBox and MultiSelect plus a
  no-over-correction control. Re-arming from `Opened` (rather than from `Open`) also means it works
  on the reopen-during-leave branch, which fires `Opened` too.
- **#16 `347296c`** — product fix correct; **subscribe/resubscribe balance verified**, no double
  subscription: `UnsubscribeFromAncestorScroll` clears the list, `Open()` guards on `if (_isOpen)
  return;`, and `Reopen_DoesNotDoubleSubscribe` passes across three open/close cycles. One residual
  sharp edge: `MarkOpenForTest()` has no `_isOpen` guard, so calling it *directly* twice would now
  double-subscribe (pre-fix it would have double-pushed the overlay registration instead — an
  equivalent pre-existing hazard). Reached through `Open()` it is safe. Not worth a change; noted for
  the ledger. See Finding 1.

## Needs live on-screen verification (test host cannot see these)

The suite proves none of the following visually. For the user's manual feel-pass:

1. **#16 — the one thing the suite cannot reach.** Open a popover inside a scrolling container,
   close it, and **reopen it while the leave animation is still playing**, then scroll the ancestor.
   The popover must follow/dismiss with its trigger. This is Finding 1's uncovered branch.
2. **#33** — a find match or occurrence that wraps an inlay hint chip must fully cover the text it
   marks, with no short highlight before the chip.
3. **#34** — Shift+Alt box-drag across folded regions, wrapped lines, and code-lens rows: carets must
   land on the dragged lines (needs real key state, hence untestable headless).
4. **#20** — F2 rename on a TreeView **with checkboxes enabled**: the edit box must sit exactly over
   the label, not 22px left.
5. **#18** — reopen a ComboBox/MultiSelect after moving the selection far down the list: it must
   scroll the selection into view every time.

## Deferrals

The implementer wrote no report, so the brief's mandatory **named deferral list does not exist**.
This review substitutes the following, derived from the diff:

1. Finding 1 — #16 reopen-during-leave branch: fixed structurally, **not test-covered**.
2. Finding 2 — #34 `IsLensRow` dead branch + its vacuous test.
3. Finding 3 — `LogicalOpen` historical-narrative comment.
4. `MarkOpenForTest` double-call hazard (test-seam only; noted, not actioned).

A pre-existing worktree `scratchpad/wt-review` @ `347296c` (not this reviewer's) was observed and
left untouched.
