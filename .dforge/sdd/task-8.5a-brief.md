# Task 8.5a — perf/graphics leftovers, render core (§M #45, #3, #1/#2, #6, #19)

You are the implementer for one task in a long-running design-polish roadmap on the
Darkraise Win32UI framework. Work on branch `feat/win32ui-framework`.

**Baseline: commit `78e2853`.** Establish the green suite count yourself before you start
(expected ~6,321) and report it. Do not start until the baseline run is green.

## Repo guardrails (binding — violating these fails review)

- **Commits are LOCAL-ONLY. NEVER push.** Pushing is the user's alone.
- **csharpier is a STANDALONE CLI**: `csharpier format <paths>` / `csharpier check`.
  `dotnet csharpier` silently no-ops — never use it. printWidth 130.
- **`Darkraise` core + `Darkraise.Win32UI` MUST stay NativeAOT-compatible.** No reflection.
- **TEST-HOST HWND GOTCHA**: creating a real popup/window HWND crashes the parallel xUnit
  suite. Use the HWND-free seams (`MarkOpenForTest` / `*ForTest` accessors). If a test drives
  a full open *pipeline*, set `Popover.HwndFreeOpenForTest = true` and pin
  `Assert.Equal(IntPtr.Zero, x.Handle)` so a seam regression fails loudly.
- **The build's printed error list can silently omit CS1061-class errors — trust the test RUN,
  not the build summary.**
- **MSBuild terminal logger double-emits diagnostics** — divide raw DRUI020 counts by 2.
- **Process hygiene**: bound every run with a timeout; `dotnet build-server shutdown` when
  done; leave zero stray `testhost`/`vstest.console` processes.
- Theme tests need `[Collection("ThemeManager")]`.
- **DRUI020 baseline is 400 and must not increase.** `LiteralBaselineTests` is a two-direction
  ratchet: if you remove a pinned literal you MUST lower the pin in the same commit.

## Your scope — five findings, verified against the tree on 2026-07-10

Line numbers are 2026-07-10 vintage. **Re-locate every site by pattern, not by line number.**

### #45 — ImageView re-uploads the full bitmap every paint
`Controls/ImageView.cs:221` → `Graphics/Direct2D/Direct2DDrawingContext.cs:1158-1183`.
`DrawImageData` creates and releases a new D2D bitmap *per call*; `ImageView.OnPaintContent`
calls it per frame while panning/zooming. Cache the D2D bitmap keyed on the `ImageData`
identity, and make sure the cache is invalidated + released correctly when the image changes
and when the render target is recreated (device loss). A leak here is worse than the re-upload.

### #3 — Menu.GetItemWidth constructs a DWriteTextMeasurer per call
`Controls/Menu.cs:232-237`: `var measurer = new Graphics.Direct2D.DWriteTextMeasurer();` per
invocation. Hoist to a shared/cached measurer. **Heed the known text-measurement trap**: the
two text APIs disagree on bold (`ThemeRenderer` treats weight>=600 as bold; `IDrawingContext`
uses a style flag). Mixing them clips the tail of bold text. Do not change which API measures.

### #1 / #2 — clip degradations in Direct2DDrawingContext
- #1 `:651`: `SetClipPath` degrades to the geometry's bounding box (`geom.GetBounds` →
  `PushAxisAlignedClip`).
- #2 `:616-622`: non-uniform `CornerRadius` degrades to a square `SetClip`, and gradient fills
  use `radius.TopLeft` only (`:206`/`:254`/`:1012+`).

The roadmap permits either outcome: **fix it, or document it** as a known limitation in
`docs/win32ui/known-limitations.md` with the real mechanism. If you document rather than fix,
the rationale must be a *verified* technical constraint you actually established — not a
plausible-sounding guess. Note D2D clamps RadiusX/Y per-axis, so a uniform radius must be
clamped to `min(w,h)/2` before it reaches D2D.

**#19 depends on this**: a rounded clip cannot work if `SetClipPath` degrades to a box.
Resolve #1/#2 first, then decide #19 on that basis.

### #6 — Inset shadow clipped to the raw Radius
`Graphics/VisualTreeRenderer.cs:348-352`: the clip is keyed on `style.Radius.HasRounding`
rather than the *effective* radius after per-edge collapsing. Corners that were collapsed to
square still clip as rounded.

### #19 — DataGrid selection outlines clipped square against a rounded content clip
`Controls/DataGrid.Editing.cs:203`: `ctx.SetClip(...)` (square) immediately before
`DrawSelectionOutlines`. Gated on #1/#2 above.

## Method

Follow TDD. For each finding: write the failing test first, **run it and confirm it is RED for
the right reason**, then fix, then confirm GREEN. A test that passes before your fix is
vacuous and will be rejected — this roadmap has caught vacuous tests repeatedly.

Perf findings (#45, #3) are the hard case: a "this is now cached" test must assert an
*observable* consequence (call counts through a seam, instance identity), not a timing.
If you cannot test one honestly, say so explicitly in your report rather than writing a test
that asserts nothing.

Commit atomically — one logical change per commit, conventional format
`fix(win32ui): <subject>` / `perf(win32ui): <subject>`, subject ≤50 chars, imperative.

## Comment discipline (this roadmap's most-caught defect)

Default to **no comment**. Only write one to state a constraint the code cannot show.
**Never state a mechanism you have not verified.** Five fabricated mechanism comments have
been caught on this roadmap — a comment asserting why something works, written from
plausibility rather than evidence, is a review blocker. If you did not prove it, do not write it.

## Report — `.superpowers/sdd/task-8.5a-report.md`

Must include:
1. Baseline + final suite counts, and the DRUI020 count (raw ÷ 2).
2. Per-finding: what you changed, the test that proves it, and **the evidence it was RED first**.
3. **A NAMED list of every deferral.** If you consciously leave anything undone — including
   something you discover mid-task that is out of scope — it must appear as an explicit,
   individually-named list item. Deferring something only in a commit message has previously
   let a defect escape two reviews. Anything not named here does not exist.
4. Any place where the brief above is wrong. **The brief has been wrong before and implementers
   who disproved it with evidence were right.** If a premise here does not survive contact with
   the code, say so and show the evidence — do not implement something you can prove is wrong.
