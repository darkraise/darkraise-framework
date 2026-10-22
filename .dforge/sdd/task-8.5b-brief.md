# Task 8.5b — leftovers: overlays, controls, editor (§M #17, #16, #18, #20, #35, #33, #34)

You are the implementer for one task in a long-running design-polish roadmap on the
Darkraise Win32UI framework. Work on branch `feat/win32ui-framework`.

**Baseline: commit `b2dd921`** (suite 6,334 passed / 1 skipped / 0 failed). Establish the green
baseline yourself before you start and report the number. Do not start until it is green.

## Repo guardrails (binding — violating these fails review)

- **Commits are LOCAL-ONLY. NEVER push.** Pushing is the user's alone.
- **csharpier is a STANDALONE CLI**: `csharpier format <paths>` / `csharpier check`.
  `dotnet csharpier` silently no-ops — never use it. printWidth 130.
- **`Darkraise` core + `Darkraise.Win32UI` MUST stay NativeAOT-compatible.** No reflection.
- **TEST-HOST HWND GOTCHA — directly relevant to #17 and #16.** Creating a real popup/window
  HWND crashes the parallel xUnit suite: it is thread-affine, created on an xUnit worker with
  no message pump, and lingers as a ghost "not responding" window. Use the HWND-free seams
  (`MarkOpenForTest` / `*ForTest` accessors). If a test drives a full open *pipeline*, set
  `Popover.HwndFreeOpenForTest = true` and pin `Assert.Equal(IntPtr.Zero, x.Handle)` so a seam
  regression fails loudly instead of leaking ghost windows onto the desktop.
- **The build's printed error list can silently omit CS1061-class errors, and the build can
  print a full diagnostic list while still having FAILED.** Check for "Build succeeded"
  explicitly; trust the test RUN over the build summary. (This trap fired again on 8.5a.)
- **MSBuild terminal logger double-emits diagnostics** — divide raw DRUI020 counts by 2.
- **DRUI020 baseline is 400 and must not increase.** `LiteralBaselineTests` is a two-direction
  ratchet: if you remove a pinned literal you MUST lower the pin in the same commit. (On 8.5a a
  fix pushed it to 402 and the right answer was a named factory, not moving the pin.)
- Theme tests need `[Collection("ThemeManager")]`.
- **Process hygiene**: bound every run with a timeout; `dotnet build-server shutdown` when done;
  leave zero stray `testhost`/`vstest.console` processes.

## Your scope — seven findings, verified against the tree on 2026-07-10

Line numbers are 2026-07-10 vintage. **Re-locate every site by pattern, not by line number.**

### #17 — MenuPopup DWM border set once, never re-pushed on theme change
`Controls/MenuPopup.cs:88-90`. `DWMWA_BORDER_COLOR` is set at handle creation; there is no
`TokensChanged`/`OnThemeChanged` anywhere in the file, so the border keeps the old theme's colour
after a live theme switch.

**Known framework constraint you must respect**: theme changes reach only HWND controls. Host and
overlay windows must `RefreshThemeTree` and own their D2D render target + `WM_PAINT`; manually-hosted
persistent subtrees need the host's `OnThemeChanged` → `RefreshThemeTree`. The find bar and DataGrid
both already do this — follow that established pattern rather than inventing one.

### #16 — Popover reopen during the leave animation skips SubscribeToAncestorScroll
`Controls/Popover.cs:368-379`: the reopen branch returns early, while `SubscribeToAncestorScroll`
lives only in the full-open path (`:489`). So a popover reopened mid-leave-animation no longer
tracks ancestor scrolling.

**This is the roadmap's named recurring bug class** (latched/stale state across close→reopen), and
reviews have caught HWND-free-invisible instances of exactly this that the suite missed. While you
are in here, check the sibling: §M #15 says `LogicalClose` clears `_pressedChild` and calls
`FocusChild(null)` but leaves `_hoveredChild` untouched. **#15 is NOT in your scope** — but if it is
genuinely the same defect surface, say so in your report as a named item rather than silently
fixing or silently ignoring it.

### #18 — Combo/MultiSelect scroll-to-selection only on the first paint ever
`Controls/ComboBox.cs:369-372`: a `_scrolledToSelection` one-shot flag. Reopening the list after
changing the selection leaves the list scrolled where it was. MultiSelect has the same shape.

### #20 — TreeView F2 RenameRect ignores the checkbox column
`Controls/TreeView.Editing.cs:83`:
`contentX = border + level*IndentSize + ArrowAreaSize + 4` — no checkbox term, so with checkboxes
enabled the F2 rename box is offset from the label it is editing.

### #35 — Accent swatch hover wash fully overdrawn by the base fill
`Controls/ThemeSettings.cs:615-619`: the hover ellipse is painted, then an opaque base ellipse at
identical bounds (inset 0 when not active) paints straight over it. The hover state is invisible.

**Relevant framework rule**: a hover fill must be at least one *visible* step above **its host
surface** — mechanized via `Control.HostSurface` + `SurfaceStepping.HoverStepFor`. Never hardcode
`Surface3`. Note light-mode `SurfaceSunken` and `Surface1` differ by 2/255 (invisible), which is why
the rung table exists; do not reintroduce a hardcoded step.

### #33 — Search/occurrence highlight width ignores the inlay shift
`Controls/CodeDisplay.Rendering.cs:610`: `PaintOccurrences` computes
`mw = (vEnd-vStart)*_charWidth` with no `InlayShift` delta. The selection path at `:363` already
does it correctly — use that as the reference.

### #34 — Box-selection point mapping ignores folds/wrap/code-lens
`Controls/CodeDisplay.MultiCaret.cs:449-455`: `VisualPositionFromPoint` is raw
`(y - _textTop + _scrollY) / _lineHeight`, so box selection lands on the wrong lines once folds,
wrapping, or code-lens rows shift the visual layout.

## Method

Follow TDD. For each finding: write the failing test first, **run it and confirm it is RED for the
right reason**, then fix, then confirm GREEN. A test that passes before your fix is vacuous and will
be rejected — the reviewer *will* revert your product changes and re-run your tests to check. This
roadmap has caught vacuous tests repeatedly.

Commit atomically — one logical change per commit, conventional format `fix(win32ui): <subject>`,
subject ≤50 chars, imperative mood, no period.

## Comment discipline (this roadmap's most-caught defect)

Default to **no comment**. Only write one to state a constraint the code cannot show.
**Never state a mechanism you have not verified.** Five fabricated mechanism comments have been
caught on this roadmap — a comment asserting *why* something works, written from plausibility rather
than evidence, is a review blocker. If you did not prove it, do not write it.

## The brief is a hypothesis, not a spec

Five briefs on this roadmap have been materially wrong, and in every case the implementer who
disproved them with evidence was right and the reviewer upheld them. The §M rows above are audit
findings from 2026-07-10 — the tree has moved since. If a premise here does not survive contact with
the code, **say so and show the evidence**. Do not implement something you can prove is wrong, and
do not quietly work around it either.

## Report — `.superpowers/sdd/task-8.5b-report.md`

Must include:
1. Baseline + final suite counts, and the DRUI020 count (raw ÷ 2), each from a build you verified
   printed "Build succeeded".
2. Per-finding: what you changed, the test that proves it, and **the evidence it was RED first**.
3. **A NAMED list of every deferral.** If you consciously leave anything undone — including anything
   you discover mid-task that is out of scope — it must appear as an explicit, individually-named
   list item. Deferring something only in a commit message previously let a defect escape two full
   reviews. Anything not named here does not exist.
4. Any place this brief is wrong, with the evidence.
5. Anything that needs live on-screen verification (several of these are visual and the test host
   cannot see them) — the user does a manual feel-pass and needs to know what to look at.
