# Win32UI Controls Backlog Round 2 — Implementation Plan (2026-07-27)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
> Every task names a **REQUIRED MODEL** — dispatch each task to that model tier (see the rubric); do not flatten
> the assignment to one tier. Progress ledger: `.superpowers/sdd/progress-2026-07-27-controls-backlog-2.md`.

**Goal:** Land the user's 2026-07-27 Win32UI controls backlog — **28 numbered items across 18 controls, ~31
discrete changes** once DataGrid item 1's four sub-bullets are split — with every functional change shipping a
matching demo showcase, every doc contradiction amended in the same commit, the ~9,115-test suite green at every
commit, and warnings pinned at exactly **394**.

**Done means:** every backlog ID in Appendix A maps to at least one completed task; `dotnet build` 0 errors and no
drift from 394 warnings; full suite green; each design doc contradicted by the backlog amended in the same commit
as the behaviour change, with the commit body naming the reversed rule; the consolidated MANUAL-VERIFY checklist
(Appendix B) is delivered to the user at close as an explicit, still-open obligation — the predecessor plan closed
with its manual half deliberately unrun, and this plan declares that half up front instead of discovering it at
closure.

**Baseline (verified at plan time):** branch `feat/win32ui-framework`, HEAD `d3682bca`, all LOCAL/unpushed — the
user pushes. Full-solution rebuild **394 warnings / 0 errors**; suite **9,115 passed / 0 failed / 1 skipped**;
tree clean.

**Evidence base:** the approved design (`docs/superpowers/specs/2026-07-27-win32ui-controls-backlog-2-design.md`)
pre-verified exactly three premises (§2: the `MeasureText` crash chain, the shared `InlineEditorHost` mechanism,
and that the popover trio was UNVERIFIED). During planning, four read-only investigations traced every remaining
item against the working tree at `d3682bca` with `file:line` anchors, which appear per task below. Each root cause
carries an epistemic tag:

- **VERIFIED** — confirmed in the design doc or by running code.
- **TRACED** — statically traced through the code this planning session, end-to-end and unambiguous, but not
  executed. Tasks built on a TRACED cause start with a falsification step; Phase 0 owns the ones whose fix is
  expensive.
- **UNKNOWN** — could not be determined statically. Phase 0 owns these outright.

The predecessor plan closed with **four stated root causes empirically disproven during execution** (its ledger,
`.superpowers/sdd/progress-2026-07-22-controls-backlog.md`, header: T-6.17, T-6.19, T-6.20, T-7.3 premises). Its
standing rule — *"Verify every behavioural premise against real code before building on it, and prefer reusing an
existing geometry function over re-deriving one"* — is why the TRACED/UNKNOWN discipline above exists and why
Phase 0 produces findings before any production edit.

**Architecture:** fix by **mechanism**, not by control. The planning investigation found the three popover
complaints (ColorPicker drag, CodeDisplay clipboard/menu, CascadeSelect zoom) share ONE architectural seam — a
`Popover` renders and mouse-routes through its own popup HWND while its content subtree's `OwnerWindow` remains
the main `Window`, so mouse capture, frame scheduling, keyboard focus, and Direct2D render-target resize all
resolve against the wrong window (`Popover.cs:556-560` + `ContainerControl.cs:38-47`). Likewise the three "not
the built-in TextBox" complaints are one `InlineEditorHost` path selection (design §2.2). Phase 0 confirms the
traced mechanisms at runtime; Phase 1 lands each shared mechanism once; Phases 2–4 are per-control consumers;
Phase 5 locks parity and hands over the manual checklist.

**Tech stack:** C# / .NET 10 (`net10.0-windows`), pure Win32/Direct2D, NativeAOT-compatible (`IsAotCompatible`),
xUnit + `tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs`, Draml markup via `Darkraise.Win32UI.Generators`
(netstandard2.0). Demo app: `samples/Darkraise.Win32UIDemo` (NOT `src/`).

---

## Global Constraints

Copy these into every task brief; they bind all phases.

- **Build:** `dotnet build "Darkraise Framework.slnx"` — 0 errors, **no drift from 394 warnings**. Use `-m:1`,
  touched projects only; full-solution `-t:Rebuild` at phase boundaries. Builds serialize on one working tree —
  worktree isolation is UNAVAILABLE (it checks out the stale remote default ref, not this unpushed branch).
- **Test:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — ~9,115 tests in parallel, green at every
  commit. Tests pinning superseded values move — never delete — **in the same commit** as the value change (known
  breakers are named per task). New tests that mutate `ThemeManager` join `[Collection("ThemeManager")]` (an
  implicit, definition-less xUnit collection — copy `InlineEditorHostTests.cs:16-19`). The suite saturates the
  thread pool: prefer deterministic waits/hand-driven ticks over sleeps; time-boxed thread-pool tests flake at
  this parallelism. After any perturb-and-revert, `dotnet build -m:1` BEFORE the final `--no-build` run
  (stale-assembly trap).
- **Format (standalone CLI, NOT `dotnet csharpier`):** `csharpier format <changed files>` (printWidth 130) on
  every touched file. Preserve CRLF and byte-for-byte encoding (no BOM introduction — a BOM slipped in once).
- **Process hygiene:** kill every test host / build process you spawn (`taskkill /F /T /PID <pid>`); run
  `dotnet build-server shutdown` after each session. Bound every run with an explicit timeout; no watch modes.
- **Framework rules:** zero third-party dependencies in `Darkraise.Win32UI`; NativeAOT-safe (no reflection-driven
  discovery, `[LibraryImport]` for new P/Invokes, vtable-slot pattern for new COM — never `ComImport`);
  file-scoped namespaces; `Nullable enable`; XML docs on all public members; `InternalsVisibleTo(Darkraise.Tests)`.
- **Draml parity:** every new public control or public property lands in `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`
  (+ `DramlRegistry.TierC.cs` et al.), `src/Darkraise.Win32UI.Generators/DruiSchema.xsd` and
  `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs` together — `tests/Darkraise.Tests/Generators/DramlEmitSchemaParityTests.cs`
  and `DruiSchemaParityTests.cs` enforce it. Runtime-DRAML-only controls must NOT be promoted into the emit
  schema/XSD (the AvatarGroup-class trap). New controls get a `Builder/View.cs` fluent factory.
- **Literals:** new colour/metric literals need a token or a `[ThemeExempt("reason")]` justification — the DRUI020
  analyzer runs at error severity.
- **Commits:** conventional, atomic per task (`feat(win32ui):` / `fix(win32ui):` / `refactor(win32ui):` /
  `test(win32ui):` / `docs(win32ui):` / `feat(win32ui-demo):`).
- **DEMO RULE (user's global rule, verbatim):** *"Any change for the issues below that modifies, adjusts or adds
  to a control's functionality MUST add a corresponding showcase to the demo page accordingly."* Every task names
  its demo file; a task is not done until the showcase builds and renders. Section helper:
  `ComponentDemos.Section(heading, code, items)` at `samples/Darkraise.Win32UIDemo/ComponentDemos.cs:138`
  (snippet overload is house style; worked example `Demos/RangeDemos.cs:57-61`).

---

## Design-doc conflicts — the user's report is authoritative (NO decision-gate table)

**User ruling, 2026-07-27: the backlog wins.** No task blocks on a doc conflict. Binding rule for every task that
contradicts a doc in `docs/win32ui/design/`:

1. Amend the doc **in the same commit** as the behaviour change.
2. State in the commit body which documented rule is being reversed and that the 2026-07-27 backlog supersedes it.
3. Move — never delete — any test that pinned the superseded value, in the same commit.

Conflicts identified by auditing the docs (task ↔ doc ↔ pinned tests, all verified this session):

| Task | Doc rule reversed / amended | Pinned tests that move |
|---|---|---|
| T-1.2/T-2.1 | `data.md:35-37` inline-editor chrome recipe (CellSm/SpacingXs/BorderFocus/SurfaceRaised) | `InlineEditorHostTests.cs:38/:73/:85`, `DataGridCellEditingTests.cs:385/:411` |
| T-2.4 | `data.md:124-125` TreeView rename recipe | `TreeViewRenameTests.cs:140/:175` |
| T-3.1 | `actions.md:116-117/:125-127/:156/:163-166` shared-divider-is-the-border model; "Destructive segments never appear inside groups" | none exist per variant (none found) — new pins added |
| T-3.5 | `modals.md:101-108/:120-123` badge-above-title stacking; "no mode that centres only the badge or only the text" | `AlertDialogTests.cs:257/:283` |
| T-3.12 | `modals.md:281-283` hover cursor `vertical-resize` → hand; `modals.md:270` "not implemented yet" note | none (no cursor/hover test exists) |
| T-4.5 | `feedback.md:288-290` "the dwell countdown alone must not keep a per-frame tick alive" — amended if the fix keeps a hover watchdog tick | `NotificationTests.cs:660`, `FrameSchedulerTests.cs:127` |
| T-4.8 | `data.md` editing-activation wording (verify `:69/:94/:178`) if it pins double-click for combo cells | `DataGridCellEditingTests` activation pins if any |
| T-4.9 | `text-input.md:666-668` "stacked is the only layout" (already false since `Field.Orientation` shipped) | none |
| T-3.7 | no doc rule exists (range-pickers.md has no "dot") — amend `Slider.cs:236-243` XML doc only | `SliderTests.cs:543/:561/:589/:634/:688/:726` |
| T-3.8 | `range-pickers.md:33-35` "Showing ticks grows the row to `CellLg` (40px)" — amend if the reserve changes | `SliderTests.cs:807/:819/:831/:843` |

**Stated concern, for the record (from the design, §4):** some reversed rules were deliberate decisions (Badge
and Slider in particular). Proceeding as instructed; the per-commit record above is the recovery path.

---

## Model assignment rubric

Four tiers; assign per task, deliberately. A plan where everything is one tier is a failed plan.

- **`haiku` (Haiku 4.5)** — mechanical, fully-specified, low-blast-radius edits: a demo section following an
  existing pattern, a one-line flag, a regression pin for already-shipped behaviour. The task text must contain
  everything; haiku follows, it does not investigate.
- **`sonnet` (Sonnet 5)** — well-scoped single-control changes with a clear approach and an existing pattern to
  copy: a new enum/variant, a padding fix with named call sites, a property plus paint branch, a bounded demo build.
- **`opus` (Opus 4.8)** — multi-file changes, non-obvious or repro-first bugs, renderer/layout work with visual
  correctness risk, native/COM interop, anything where hit-test and paint must move together across files.
- **`fable` (Fable 5)** — cross-cutting architecture where a wrong abstraction is expensive to unwind: the
  inline-editor painted-path migration, and the popover-hosting seam halves (capture arbitration, keyboard routing).

Distribution (see §Model summary near the end): **3 haiku / 18 sonnet / 15 opus / 3 fable = 39 tasks.**

---

## Sequencing and dependencies

```
Phase 0 (premise verification, findings only)
  ──► Phase 1 (shared mechanisms) ──► Phase 2 (inline-editor consumers)
                                  ──► Phase 3 (paint & layout, mostly parallel)
                                  ──► Phase 4 (interaction & behaviour)
  ──────────────────────────────────► Phase 5 (parity + verification + manual checklist)
```

- **★ BINDING START ORDER (fable ruling, 2026-07-27) — supersedes the "start T-1.1/T-1.2 immediately" line
  below.** Worktree parallelism is fiction on one serialized tree, so the opening batch is an ORDER, chosen to
  front-load risk discovery and unblock the longest chains:
  **T-0.1** (critical-path head; needs a clean tree for instrument-and-revert) → **T-1.2** (highest-risk fable,
  files disjoint from the popover spine, unblocks all of Phase 2) → **T-1.1** (quick, pre-verified win) →
  **T-1.3 → T-1.4 → T-1.5** per T-0.1's verdicts.
  **Do NOT run T-1.1/T-1.2 concurrently with T-0.1:** interleaving production edits with Phase-0
  instrument-and-revert cycles on one tree risks contaminated findings or reverted work.
  T-0.2 (revised), T-0.3 and T-0.4 slot between production tasks any time before their consumers
  (T-4.5, T-4.6, T-3.3), each starting on a clean tree.
- **Phase 0 tasks make no production edits.** ALL FOUR serialize, not just T-0.1/T-0.3 — T-0.2 and T-0.4 also
  build and run the demo app (one working tree, builds serialize).
- **Phase 1:** T-1.1 and T-1.2 are independent of Phase 0 and of each other, but run in the binding order above.
  T-1.3 → T-1.4 → T-1.5 serialize (all touch `Controls/Popover.cs`; T-1.4 also `Controls/MenuPopup.cs`) and are
  gated on T-0.1's confirmation.
- **Epistemic-tag caution (fable ruling):** several tasks stamp "VERIFIED" on evidence that is in fact a static
  trace, which the plan's own tag definition reserves for design-doc-confirmed or executed claims. Treat every
  such claim as TRACED and let the RED-first test do the falsifying; do not skip verification because a task
  says VERIFIED. The only claims verified by execution are T-1.1's and T-1.2's (see the design doc §2).
- **Phase 2** gates on T-1.2. DataGrid cluster serializes: T-2.1 → T-2.2 → T-2.3. T-2.4 and T-2.5 touch disjoint
  control files but share `Demos/DataDemos.cs` (T-2.4) — demo edits serialize with the DataGrid cluster.
- **Phase 3:** Slider chain T-3.7 → T-3.8 → T-3.9 (same file). T-3.1 → T-3.2 serialize on
  `Demos/ButtonsDemos.cs`/`Button.cs`. T-3.5 and T-3.12 share `Demos/ModalDemos.cs` — serialize. T-3.3 gates on
  T-0.4. Everything else parallel by scope.
- **Phase 4:** T-4.1 gates on T-0.1 AND re-tests after T-1.3/T-1.4 land (they may already fix it — see the task).
  T-4.2 gates on T-1.4 + T-1.5. T-4.5 gates on T-0.2; T-4.6 gates on T-0.3. T-4.7 → T-4.8 serialize
  (DataGrid.* + `DataDemos.cs`, after the Phase-2 DataGrid cluster). T-4.10 → T-4.11 serialize
  (`FileBrowserView.cs`, after T-2.5). T-3.7/3.8/3.9 and T-4.1 share `Demos/RangeDemos.cs` — serialize demo edits.
- **Critical path:** T-0.1 → T-1.3 → T-1.4 → T-1.5 → T-4.2 (popover spine), and T-1.2 → T-2.1 → T-2.2 → T-2.3
  plus T-1.2 → T-2.4 / T-2.5 (inline-editor spine). The three fable tasks are the schedule risk — front-load them.

---
## Phase 0 — Premise verification (findings only, NO production edits)

Each Phase 0 task appends its findings to the scratch artefact
`.superpowers/sdd/premise-verification-2026-07-27.md` (git-ignored, like the ledger) AND summarizes them in the
progress ledger. Instrumentation added for a repro is reverted before the task closes (tree returns clean).
A Phase 0 task's deliverable is a WRITTEN finding with evidence — repro output, logged numbers, or a RED test —
plus an explicit branch ruling for its downstream tasks.

- [ ] **T-0.1 — Popover-seam runtime confirmation (ColorPicker / CodeDisplay / CascadeSelect)** ·
  serves CascadeSelect-1, CodeDisplay-1, ColorPicker-1 · **opus**
  - **What it tests:** three TRACED mechanisms and one UNKNOWN, all hanging off the seam at
    `src/Darkraise.Win32UI/Controls/Popover.cs:556-560` (content keeps the main window's `OwnerWindow`):
    1. **CascadeSelect zoom (TRACED):** the popup's D2D render target is created once at open size
       (`Popover.cs:544-546`) and `D2DRenderTargetManager.Resize` (`Graphics/Direct2D/D2DRenderTargetManager.cs:84-99`)
       has exactly ONE caller in the framework — `Window.cs:1101`. `Popover.SyncContentSize`
       (`Popover.cs:358-406`) resizes the HWND but never the render target, so the surface presents scaled.
       **Falsifiable prediction:** logging `GetClientRect` vs the render target's pixel size during a
       CascadeSelect drill (demo `Demos/SelectionDemos.cs:1431`, drill between the 2-row and 7-row levels) shows
       them diverging exactly when the stretch appears; a temporary one-line `Resize` call eliminates the zoom.
    2. **CodeDisplay context menu inert/undismissable/topmost (TRACED):** the capture fight —
       `MenuPopup.Show` takes capture (`Controls/MenuPopup.cs:200`), the Popover's `WM_CAPTURECHANGED` reclaim
       (`Popover.cs:1240-1257`) exempts only stacked Popovers (`_openPopovers`, `:1246-1254`), NOT `MenuPopup`,
       so it steals capture back → `MenuPopup.cs:427-431` → `Dismiss()` latches `_dismissing = true`
       (`:726-736`) → `ContextMenu.Close` nulls `_popup` (`ContextMenu.cs:118-122`) → control returns into
       `Show`, which resets the leave animation (`MenuPopup.cs:207-209`) leaving an orphaned, topmost
       (`MenuPopup.cs:137-138`), permanently undismissable menu. **Repro:** demo `ComponentDemos.cs:190-239`
       (`CodeButton` popover) → right-click the CodeDisplay. Confirm each latch state with debug logging.
    3. **CodeDisplay Ctrl+C dead (TRACED):** the popup is `WS_EX_NOACTIVATE` (`Popover.cs:214-215`) so
       `WM_KEYDOWN` goes to the main window; `InputRouter.BubbleKeyDown` targets `InputRouter.FocusedControl`
       (`Core/InputRouter.cs:310/:498-504`), but `Popover.FocusChild` (`Popover.cs:1272-1300`) sets only its
       private focus field, never the router's. **Repro:** click into the popover CodeDisplay, press Ctrl+C, log
       `InputRouter.FocusedControl` — prediction: it still points at a main-window control.
    4. **ColorPicker drag jank (UNKNOWN — the only unproven mechanism):** candidates, in order:
       (a) cross-window repaint storm — every drag tick `ColorPicker.PushToChildren` (`ColorPicker.cs:423-455`)
       starts a swatch transition registered against the MAIN window's `FrameScheduler`
       (`Control.cs:825-837`), whose every tick full-repaints the main window (`Graphics/FrameScheduler.cs:90-92`)
       while the popup's own lowest-priority `WM_PAINT` waits; (b) the capture hand-off fight — all three parts
       call `InputRouter.Capture(this)` → `SetCapture(mainHwnd)` (`ColorPickerParts.cs:172/:461/:667`,
       `InputRouter.cs:56-60`) against the popup's aggressive re-capture; (c) vsync contention between two
       `PresentOptions.None` HWND targets. **Measure, don't guess:** instrument frame timestamps in
       `Popover.HandlePaint` (`Popover.cs:250-308`) and `FrameScheduler.Tick`, drag the alpha slider fast in the
       popover (demo `Demos/RangeDemos.cs:839` "Brand color (popover)") vs embedded (`:861`), compare cadence;
       then suppress candidate (a) alone (temporarily skip the swatch transition) and re-measure.
  - **Artefact:** per-mechanism CONFIRMED/DISPROVEN verdict + the ColorPicker measurement table + a branch ruling
    for T-1.3/T-1.4/T-1.5/T-4.1 (Branch A = confirmed, proceed as written; Branch B = the task's own fallback).
  - **Consumed by:** T-1.3, T-1.4, T-1.5, T-4.1, T-4.2.
  - **Depends:** none. **Model why:** live instrumentation + judgment across four interacting mechanisms.

- [ ] **T-0.2 — Toast stacked auto-close repro (failing test)** · serves Toast-1 · **opus**
  - **What it tests (TRACED, one candidate):** the Sonner deck's hover flag can latch permanently ON.
    `ToastStack.TimersPaused => _hovered` (`Controls/ToastStack.cs:88-89`) freezes every member's dwell clock
    (`Toast.cs:327-329`); a paused settled toast unregisters from the scheduler (`Toast.cs:334-339`). The ONLY
    unhover path is `ToastStack.OnFrameTick:229-234`: when the 300ms grace lapses while `PointerStillInside()`
    (`:255-263`) is still true, `SetHovered(false)` is skipped AND the grace is never re-armed (re-arming needs a
    fresh `NotificationCard.HoverChanged(false)`, which fires only from the card's own enter/leave,
    `NotificationCard.cs:407-421`, no bubbling). The deck then `StopTick`s (`:248-249`) → permanently hovered,
    all clocks frozen, no tick to recover.
  - **★ MODE RULED (fable, 2026-07-27) — the user means `ToastStackBehavior.Stack`. Do not re-litigate.**
    "Stacked" maps to exactly one surface: the demo's "Sonner stack (opt-in)" section
    (`Demos/FeedbackDemos.cs:588-633`), which sets `StackBehavior = Stack` and fires 5 toasts at 12–20s.
    `Expand` has no deck, no pause machinery (`Toast.cs:327` — `Stack` is null so dwell always runs) and no
    freeze mechanism. Fix Stack only; keep Branch B below purely as a live-run escape.
  - **★ THE PLAN'S ORIGINAL POINTER PATH ("card → close button (a child) → out") IS DISPROVEN — DO NOT USE IT.**
    The close button is NOT a child control: `NotificationCard` paints the X itself and tracks `_closeHover` in
    its own `OnMouseMove` (`NotificationCard.cs:284-294`, `:395-405`). Moving card → close X therefore never
    changes `Window.HoveredControl`, and the eventual exit fires the card's `OnMouseLeave` →
    `HoverChanged(false)` (`:413-422`) → grace arms → recovery works. A test scripting that sequence would
    simulate an event order that cannot occur live — the predecessor plan's exact phantom-premise failure.
  - **The latch itself IS real** (`ToastStack.cs:227-250`: grace expiry with `PointerStillInside()` still true
    skips `SetHovered(false)`, never re-arms, then `StopTick`). Its REAL entry paths, both of which T-0.2 must
    reproduce: **(a)** an exit whose final hover target is an embedded rich-content child — the Undo-button case
    the comment at `ToastStack.cs:252-254` already admits; **(b)** a close-X click that disposes the hovered card
    with no leave event (`InputRouter` has no removal-notification path — leave fires only on hover-target change
    at `InputRouter.cs:82-101` or window-leave at `:263-271`), followed by a pointer exit that never enters
    another member card. **Path (b) is the likely user repro**, since the Sonner demo section carries plain-text
    toasts only.
  - **Also run the plain no-hover 12–20s dwell** in Stack mode, untouched, to rule out a simpler defect before
    accepting the latch as the cause.
  - **Then: write the RED test** (findings artefact; committed only in T-4.5) driving `ToastStack.OnFrameTick`
    by hand as `NotificationTests.cs:659-693` does, via path (a) or (b) above — never the disproven path.
    **Test-design trap:** `EnsureTick` with no scheduler calls `SettleNow`, which self-recovers, so a hand-driven
    test must call `IFrameTickable.OnFrameTick` directly or the RED test goes falsely GREEN.
  - **Branch B (live run contradicts the latch):** record the disproof, then root-cause live (instrument
    `Toast.OnFrameTick` gating at `:327`) before T-4.5 is dispatched.
  - **Artefact:** mode verdict + RED repro (test source in the scratch artefact) + confirmed/disproven cause.
  - **Consumed by:** T-4.5. **Depends:** none. **Model why:** repro design around a subtle event-order latch.

- [ ] **T-0.3 — WindowDialog non-client height-delta probe** · serves WindowDialog-1 · **sonnet**
  - **What it tests (TRACED):** `WindowDialog.MeasureDialog` (`Controls/WindowDialog.cs:503-539`) budgets
    `titleH + padV + contentH` (`:537`) and `ShowCore` (`:596-611`) assigns it to `Height` (`:600-601`), which
    `Window.Show` passes as the OUTER window height (`Controls/Window.cs:435-443`). But the custom-frame
    `WM_NCCALCSIZE` path (`Window.cs:1164-1184`) shaves `frameX/frameY + padding` off left/right/BOTTOM
    (`:1177-1179`), so the realized CLIENT height is ~8+ logical px short (more at high DPI). The body
    `ScrollViewer` (`WindowDialog.cs:348-353`, fields `:90-94`) receives less than it measured → overflows →
    scrollbar + clipped line, even for one line of text.
  - **Probe:** add temporary logging in `ShowCore` after `Show()`: measured size vs `GetClientRect` vs
    `GetWindowRect`; open the single-line dialogs in the demo (`Demos/WindowDialogDemos.cs:74-88`) at 100% and
    at 150% DPI if available. Record the exact deltas and whether `_bodyScroll.MaxScrollY > 0`. Revert the
    logging.
  - **Artefact:** the measured delta table + CONFIRMED/DISPROVEN verdict. If DISPROVEN (client height matches
    measure), root-cause with the same instrumentation (candidate: `_root.Padding`/`MinDialogHeight = 140`
    interplay, `WindowDialog.cs:101/:104`) before T-4.6 dispatches.
  - **Consumed by:** T-4.6. **Depends:** serialize with T-0.1 (both build/run the demo).
    **Model why:** fully-scripted probe with named log points; no judgment beyond reading numbers.

- [ ] **T-0.4 — Badge overlay overlap scenario repro** · serves Badge-1 · **sonnet**
  - **What it tests (UNKNOWN scenario, known machinery):** `Badge` overlay ALREADY sets `PaintOnTop = true`
    (`Controls/Badge.cs:93-100`, predecessor T-3.15), which wins z-order against later SIBLINGS in the same
    parent (`Controls/Control.cs:560-576`, renderer two-pass at `Graphics/VisualTreeRenderer.cs:168-180`).
    It CANNOT win against: (a) a later `PaintOnTop` sibling, (b) a control in a DIFFERENT parent subtree painted
    later in the tree walk, (c) an ancestor's `ClipChildren`. The user's report ("overlay near another control
    got overlapped") does not name the arrangement, and the demo has no cross-container overlay case
    (`Demos/StatusDemos.cs:497-520` is same-parent).
  - **Probe:** build all three candidate arrangements headlessly with `VisualTreeRenderer` + `RecordingDrawingContext`
    sequence assertions (copy `DockPaneTests.cs:586` `PaintOnTop_Child_RendersAfterNormalSiblings`): badge in
    column A of a two-column stack with column B's control painted later; two `PaintOnTop` siblings; a clipping
    ancestor. Record which reproduces "badge painted under the neighbour". Also build the cross-container case
    in the demo StatusDemos page temporarily and observe live. Revert probes.
  - **Artefact:** the failing arrangement, named, + a fix-branch ruling for T-3.3:
    **Branch A** (cross-parent paint order) → window-level overlay pass or `ZIndex` sort;
    **Branch B** (same-parent `PaintOnTop` tie / clip) → narrower fix. The user asked for "z-index, not
    ReservedOverlaySpace" — the ruling picks the smallest mechanism that satisfies that.
  - **Consumed by:** T-3.3. **Depends:** none. **Model why:** scripted scenario matrix with an existing
    test pattern to copy; the judgment is deferred to T-3.3.

---

## Phase 1 — Shared mechanisms

- [ ] **T-1.1 — `MeasureText` negative-width clamp (both DirectWrite entry points)** · `Textbox-1` · **sonnet**
  - **Confidence:** VERIFIED (design §2.1) + planning sweep of every implementation.
  - **Files:** `src/Darkraise.Win32UI/Graphics/Direct2D/Direct2DDrawingContext.cs`,
    `src/Darkraise.Win32UI/Graphics/Direct2D/DWriteTextMeasurer.cs`, `src/Darkraise.Win32UI/Controls/TextBox.cs`,
    `tests/Darkraise.Tests/Win32UI/TextMeasureClampTests.cs` (new).
  - **Verified anchors:** the crash is `Direct2DDrawingContext.cs:551` (`Marshal.ThrowExceptionForHR`) from
    `CreateTextLayout` at `:543-549` with `maxWidth` passed unvalidated at `:547` (default `10000f` at `:532`).
    `TextBox.OnPaintContent` computes `float textW = contentArea.Width - padding * 2 - ClearReserve` at
    `TextBox.cs:706` and passes it at `:756/:764/:776/:797/:798`; shrinking the DockPane drives it negative →
    DirectWrite `E_INVALIDARG`. **The same latent crash exists in `DWriteTextMeasurer.cs:49-57`** (identical
    `CreateTextLayout` + throw) — the ctx-free singleton used at measure time (Field auto-width etc.). Other
    negative-capable production callers found: `Button.cs:324`, `NotificationCard.cs:202/:205/:242/:332/:349`,
    `Alert.cs:151`, `Label.cs:172`, `CartesianChartRenderer.cs:212/:253`, `MessageDialog.cs:40` — the boundary
    clamp protects all of them, which is why the design mandates fixing it there, not in TextBox.
  - **Approach:** clamp at BOTH boundaries: `maxWidth = float.IsNaN(maxWidth) || maxWidth < 1f ? 1f : maxWidth`
    at the top of `Direct2DDrawingContext.MeasureText` (BEFORE the cache key is built at `:536-538`, so
    degenerate widths share one cache entry) and identically in `DWriteTextMeasurer.MeasureText`. Secondary
    hardening in `TextBox.OnPaintContent`: `textW = MathF.Max(0f, ...)` at `:706` and guard the `SetClip` at
    `:785` against a negative int cast (a clamped measure returns a degenerate but valid layout — correct for a
    control squeezed below its minimum; design §2.1).
  - **Demo:** `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs` — the existing TextBox page IS the
    showcase (a crash fix adds no new behaviour); no new section.
  - **Tests (failing first):** `DWriteTextMeasurer.Instance.MeasureText("Hello", <theme font>, 13f, maxWidth: -42f)`
    — currently throws `ArgumentException`, RED; after the clamp returns a degenerate measurement, GREEN. Cases:
    negative, zero, NaN, tiny-positive, and the 10000f default unchanged. NOTE: `RecordingDrawingContext.MeasureText`
    (`RecordingDrawingContext.cs:286-293`) never throws, so the recorder CANNOT reproduce this — the test must
    target `DWriteTextMeasurer` directly (it is process-singleton DirectWrite, no GPU, already exercised headless
    by Field auto-measure tests). The `Direct2DDrawingContext` copy of the clamp is the same expression at the
    same boundary; reviewer verifies by inspection.
  - **MANUAL-VERIFY:** open the TextBox demo page → collapse the DockPane → resize the window narrow: no
    exception (this is the user's exact repro; headless cannot host the demo).
  - **Depends:** none. **Model why:** enumerated two-file guard with a named RED test; no investigation left.
  - **Accept:** the repro no longer crashes; both entry points clamp; suite green; 394 warnings.

- [ ] **T-1.2 — Inline editors move to the painted path (host a real framework TextBox, EDIT hidden)** ·
  foundation for DataGrid-1a/1b/1c, Treeview-1, FileDialog-1 · **fable**
  - **Confidence:** VERIFIED mechanism (design §2.2) + full host API mapped this session.
  - **Files:** `src/Darkraise.Win32UI/Controls/InlineEditorHost.cs`, `src/Darkraise.Win32UI/Controls/TextBox.cs`,
    `docs/win32ui/design/data.md`, `tests/Darkraise.Tests/Win32UI/InlineEditorHostTests.cs`.
  - **Verified anchors:** `InlineEditorHost.Open` (`InlineEditorHost.cs:96-126`) type-tests at `:120-123`:
    a `TextBox` goes to `OpenNative` (`:128-152`) which stamps `editor.InlineHost = true` (`:131`) — the flag
    that makes `TextBox` show its native EDIT visible at the absolute window position
    (`TextBox.cs:374-381`, reposition at `:896-920`), bypassing D2D painting. A native EDIT is a rectangular
    child HWND: rounded corners and true vertical centring are unreachable on that path — the exact user
    complaint for all three consumers. Everything else goes to `OpenComposite` (`:154-168`) → painted through
    `HostedControlSlot` — and `NumberInput` already rides it correctly (`NumberInput.cs:40` builds its inner
    field as `new TextBox { Flat = true }`, EDIT parked hidden at `TextBox.cs:927-931`). **The composite path is
    the template; only the plain-TextBox routing is wrong.** The host's own chrome (`Paint`, `:176-187`: square
    `SurfaceRaised` fill `:182` + square 1px `BorderFocus` outline `:183`) and the geometry clamp
    (`Open`, `:102-115`: `chromeHeight = Min(tokens.CellSm, cellRect.Height)`, `SpacingXs` side insets) are the
    "non-rounded border" and "not enough height" complaints — they would double-draw around a self-painting
    TextBox.
  - **Approach:** (1) route ALL editors — including `TextBox` — through the composite/slot path; `OpenNative`
    and the `InlineHost` stamp become unused by the host (leave `TextBox.InlineHost` itself in place — removing
    public API is out of scope; note it as a cleanup candidate). (2) Kill the host chrome: the hosted editor
    paints its own box (`TextBox.ComputeBoxStyle`, `TextBox.cs:685-695` — `RadiusMd`, themed fill, focus ring);
    `Paint` renders only the slot. (3) Full-height geometry: `EditorRect` = the cell rect verbatim — drop the
    `CellSm` clamp and `SpacingXs` insets (the backlog: *"can ignore cell padding in this case to make sure the
    control has enough height"*). Keep `ChromeRect` as a deprecated alias of `EditorRect` or remove it if no
    consumer reads it (grep first). (4) `HitTest` (`:196-203`): drop the native short-circuit (`:200-201`) —
    everything routes through `_slot.HitTest`. (5) Focus: the composite focus bracket (`IsOpening`, `:143-151`)
    must hold for the TextBox path too — the hidden EDIT still takes real focus for caret/clipboard/IME.
  - **Doc amendment (same commit, doc-conflict rule):** rewrite `data.md:35-37` (DataGrid inline editors) and
    `data.md:124-125` (TreeView rename) to the new recipe: "the editor is a full framework `TextBox`/`NumberInput`
    hosted on the painted path, filling the cell rect, drawing its own themed rounded box; the host paints no
    chrome of its own." Commit body names the reversed CellSm/SpacingXs/BorderFocus/SurfaceRaised recipe.
  - **Demo:** none directly — consumers (T-2.1/T-2.4/T-2.5) each update their showcase. (Foundational-mechanism
    precedent: predecessor T-2.8.)
  - **Tests (move, never delete — same commit):** `InlineEditorHostTests.cs:73`
    `Open_TextBox_Headless_StampsInlineHostMode` inverts (asserts `InlineHost` is NOT stamped and the editor
    renders through the slot); `:85` `Paint_RecordsSurfaceRaisedFill_ThenBorderFocusOutline` becomes "host paints
    NO chrome ops; the slot renders the editor's own box style"; `:38`/`:51` geometry pins move to full-cell
    `EditorRect`; `:63` (1px inset) retires with the outline; `:106`/`:120` composite render/hit stay green
    unchanged. RED-first: write the new painted-path expectations against the current code (they fail), then
    migrate.
  - **MANUAL-VERIFY (carried to Appendix B):** caret blink and placement inside a hosted editor, IME
    composition, double-click word-select, click-away blur-commit — the hidden-EDIT input path only exists live.
  - **Depends:** none (Phase 2 consumers depend on THIS). **Model why:** the design names this task fable —
    a wrong shape here unwinds across three consumers plus the TextBox focus/IME contract.
  - **Accept:** host never shows a native EDIT; hosted TextBox paints its own rounded themed box filling the
    cell; composite suites green; data.md amended; suite green at 394.

- [ ] **T-1.3 — Popup render-target resize (kills the CascadeSelect height zoom)** · `CascadeSelect-1` · **opus**
  - **Confidence:** TRACED (T-0.1 confirms at runtime first).
  - **Files:** `src/Darkraise.Win32UI/Controls/Popover.cs`, `src/Darkraise.Win32UI/Controls/MenuPopup.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`, `tests/Darkraise.Tests/Win32UI/PopoverTests.cs`
    (or the existing popover test file — locate by grep).
  - **Verified anchors:** `Popover` creates its render target once at open size (`Popover.cs:544-546`);
    `D2DRenderTargetManager.Resize` (`D2DRenderTargetManager.cs:84-99`, documented "call on WM_SIZE") has ONE
    caller framework-wide: `Window.cs:1101`. `Popover.HandleMessage` (`:1062-1259`) has no `WM_SIZE` case — it
    falls to `Control.HandleMessage` → `HandleResize` (`Control.cs:936/:969-975`) which never touches D2D.
    `SyncContentSize` (`Popover.cs:358-406`) resizes the HWND per animation frame during a CascadeSelect drill
    (`CascadeOverlay.OnFrameTick`, `CascadeOverlay.cs:369-386`; wiring `CascadeSelect.cs:405`). An
    `ID2D1HwndRenderTarget` smaller/larger than its HWND presents scaled → rows stretch on drill-in, squash on
    back — the reported symptom exactly. Row height itself is token-fixed (`CascadeLevelRows.cs:40/:72-73`),
    ruling out a layout cause. `HandlePaint` already reads the NEW client size (`Popover.cs:252-255`) into the
    OLD-sized target.
  - **Branch A (T-0.1 confirms — default):** resize the target when the popup HWND resizes: in the popover's
    message handling, on `WM_SIZE` (or directly inside `SyncContentSize` after `SetWindowPos`, which sends
    `WM_SIZE` synchronously — pick ONE site, prefer `WM_SIZE` so external resizes are covered too) call the
    manager's `Resize` with the new physical pixel size. Mirror the same guard in `MenuPopup` (same duplicated
    HWND/D2D code, `MenuPopup.cs:293-339` — latent, submenus don't resize today but the guard is one line).
    Add an internal counter/hook (e.g. `internal int RenderTargetResizesForTest`) so a headless test can assert
    the seam fires on the resize path without creating a real D2D device.
  - **Branch B (T-0.1 disproves):** do NOT land the resize blind. Re-diagnose live with T-0.1's instrumentation
    (next candidates: DPI captured once at creation — `D2DRenderTargetManager.cs:52-73`, `SetDpi` wired only for
    `Window` at `Window.cs:1124`; or `CascadeOverlay.ComputeAnimatedHeight` rounding at `:430-436`), then re-scope
    this task with the proven cause. Same model tier.
  - **Demo:** `Demos/SelectionDemos.cs` CascadeSelect section — extend the "Auto-flip above the trigger" section
    (`:1515`) copy with a drill-stability walkthrough (2-row ⇄ 7-row levels; rows must keep constant height
    while the panel animates).
  - **Tests:** headless cannot create the D2D target — assert via the internal seam that the resize hook fires
    on the popover resize path; the visual outcome is MANUAL-VERIFY (Appendix B): drill in the demo near the
    bottom of the screen (Top-flipped, the T-4.13 case) and mid-screen; row heights stay constant.
  - **Depends:** T-0.1. Serialize before T-1.4/T-1.5 (same file). **Model why:** renderer lifecycle change on a
    hot path across two popup families; needs care not to resize mid-`BeginDraw`.
  - **Accept:** no zoom during drill/back in either placement; menu popups unaffected; suite green at 394.

- [ ] **T-1.4 — Cross-popup capture arbitration + MenuPopup dismissal latch hardening** ·
  `CodeDisplay-1` (menu half) · **fable**
  - **Confidence:** TRACED (T-0.1 confirms at runtime first).
  - **Files:** `src/Darkraise.Win32UI/Controls/Popover.cs`, `src/Darkraise.Win32UI/Controls/MenuPopup.cs`,
    `src/Darkraise.Win32UI/Controls/ContextMenu.cs`, new pure-policy type (e.g.
    `src/Darkraise.Win32UI/Core/PopupCaptureArbiter.cs`), `tests/Darkraise.Tests/Win32UI/PopupCaptureArbiterTests.cs`
    (new), `tests/Darkraise.Tests/Win32UI/MenuPopupDismissLatchTests.cs` (new).
  - **Verified anchors:** the full failure sequence is in T-0.1 item 2 (anchors: `MenuPopup.cs:200`,
    `Popover.cs:1240-1257`, `MenuPopup.cs:427-431/:726-736/:207-209/:217-234`, `ContextMenu.cs:118-122`).
    Two independent defects compose: (A) the Popover's capture reclaim treats a framework `MenuPopup` as a
    foreign capture thief; (B) `MenuPopup._dismissing` latches forever once set, and `Show` resets the leave
    animation of an already-dismissed popup.
  - **Branch A (T-0.1 confirms — default):**
    (A) Introduce a framework-wide popup registry/arbiter: a small internal static (e.g. `PopupCaptureArbiter`)
    that both `Popover` and `MenuPopup` register their live HWNDs with. The Popover's `WM_CAPTURECHANGED`
    handler asks the arbiter "did capture go to a framework popup above me?" — if yes, stand down; when that
    popup unregisters (close), the topmost surviving popover re-takes capture so light-dismiss keeps working.
    Extract the decision as a PURE function (`ShouldReclaim(lostTo, liveFrameworkPopups, myHandle) → bool` —
    the `DialogModalHost.ClassifyKeyDown` precedent from predecessor T-6.19) so it unit-tests headlessly.
    (B) Harden the latch: `MenuPopup.Show` must not resurrect a dismissed popup — reset `_dismissing` at the
    START of `Show` (before capture), and make `Dismiss()` during `Show` impossible to orphan: if dismissal is
    triggered mid-`Show`, complete the teardown (destroy the HWND) instead of latching. `ContextMenu.Close`
    ordering (`_popup = null` before the popup finished leaving) re-checked under the new sequence.
  - **Branch B (T-0.1 disproves):** re-diagnose with the T-0.1 logging (candidate: `WM_CAPTURECHANGED` delivery
    order differs from the documented synchronous model), then re-scope. The latch hardening (B) stands on its
    own regardless — an orphaned topmost undismissable HWND is a defect under ANY trigger.
  - **Demo:** `samples/Darkraise.Win32UIDemo/ComponentDemos.cs:190-239` — the `CodeButton` popover IS the repro
    surface; T-4.2 updates its copy after both halves land.
  - **Tests (failing first):** arbiter policy table-driven (RED against the current always-reclaim behaviour,
    expressed by extracting the current policy first); latch transitions — `Dismiss → Show` must not leave
    `_dismissing == true` with a live HWND (drive the state machine headlessly; the HWND half is MANUAL-VERIFY).
  - **MANUAL-VERIFY (Appendix B):** in the demo CodeButton popover — right-click: menu items highlight and
    execute; click-away dismisses the menu (popover stays); Esc dismisses; no topmost orphan window over other
    apps; opening the menu twice in a row works.
  - **Depends:** T-0.1, T-1.3 (file serialization). **Model why:** cross-window input architecture spanning two
    popup families — the design reserves fable for exactly this seam.
  - **Accept:** context menu in a popover is fully interactive and dismissable; no orphaned HWND; plain-window
    context menus byte-identical in behaviour; suite green at 394.

- [ ] **T-1.5 — Popover keyboard routing: hosted focus becomes visible to key dispatch** ·
  `CodeDisplay-1` (Ctrl+C half) · **fable**
  - **Confidence:** TRACED (T-0.1 confirms at runtime first).
  - **Files:** `src/Darkraise.Win32UI/Controls/Popover.cs`, `src/Darkraise.Win32UI/Core/InputRouter.cs`,
    `tests/Darkraise.Tests/Win32UI/InputRouterTests.cs` (extend), demo copy via T-4.2.
  - **Verified anchors:** keys reach `CodeDisplay.HandleKey` (`CodeDisplay.Input.cs:836-838` for Ctrl+C) only
    via `InputRouter.BubbleKeyDown(FocusedControl, …)` (`InputRouter.cs:310/:498-504`) from the MAIN window's
    `WM_KEYDOWN` (`Window.cs:905`). The popup never gets keys (`WS_EX_NOACTIVATE`, `Popover.cs:215`; no
    `WM_KEYDOWN` case, `:1062-1259`). `Popover.FocusChild` (`:1272-1300`) sets only its private `_focusedChild`
    — `InputRouter.FocusedControl` still points into the main window, so the bubble goes to the wrong tree.
    The only existing forwarding is menu-nav keys for `IMenuKeyboardTarget` content (`Popover.cs:702-708`,
    `InputRouter.cs:287-308/:313-322`). A popover TextBox works only because its native EDIT (a real HWND child
    of the main window, `TextBox.cs:488-497`) handles keys itself — CodeDisplay has no HWND.
  - **Branch A (T-0.1 confirms — default):** make popover focus authoritative: while a popover is open and has a
    focused child, the main window's key dispatch targets that child. Two candidate shapes — the implementer
    picks after reading both call graphs, and records why:
    (i) `Popover.FocusChild` ALSO sets `InputRouter.FocusedControl` to the child (content's `OwnerWindow` is
    already the main window, so bubbling works; blur/refocus of the previously focused main-window control must
    fire correctly, and close must restore it — the router's existing focus-restore path decides);
    (ii) `InputRouter.BubbleKeyDown` consults the overlay stack first: topmost open popover with a `_focusedChild`
    wins (no focus mutation; restore-on-close is free; Esc-dismiss precedence at `InputRouter.HandleEscape`,
    `:359-366`, must stay ahead of content handling).
    Either way the pre-dispatch order with the existing `IMenuKeyboardTarget` path and the Esc overlay stack is
    load-bearing — pin it with tests.
  - **Branch B (T-0.1 disproves the focus claim):** log the actual `FocusedControl` at keypress and re-scope.
  - **Demo:** covered by T-4.2 (CodeButton popover copy).
  - **Tests (failing first):** headless router test — build a window + router, open a popover-shaped focus
    state (use the chosen seam's test hooks), assert `BubbleKeyDown` reaches the popover child (RED today);
    Esc still dismisses the popover BEFORE the child sees it; closing the popover restores the prior
    `FocusedControl`. Popover HWND behaviours stay MANUAL-VERIFY.
  - **MANUAL-VERIFY (Appendix B):** popover CodeDisplay — click inside, Ctrl+C copies the selection (paste into
    Notepad to confirm); Ctrl+A/Ctrl+F reach the editor; Esc still closes the popover when the editor doesn't
    consume it; a TextBox in a popover still types (EDIT path unbroken).
  - **Depends:** T-0.1, T-1.4 (file serialization). **Model why:** focus-model change with framework-wide blast
    radius — every popover consumer (ComboBox, DatePicker, MultiSelect, DataGrid editors) rides this router.
  - **Accept:** Ctrl+C works in popover-hosted CodeDisplay; no focus regression in plain windows (existing
    router suites green); suite green at 394.

---
## Phase 2 — Inline-editor consumers (all gate on T-1.2)

- [ ] **T-2.1 — DataGrid text editor on the painted path: full-height cell editor, rounded chrome** ·
  `DataGrid-1a`, `DataGrid-1c` · **opus**
  - **Confidence:** VERIFIED mechanism (T-1.2); consumer wiring mapped this session.
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, `src/Darkraise.Win32UI/Controls/DataGrid.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridCellEditingTests.cs`.
  - **Verified anchors:** `ShowInlineEditor` opens the host at `DataGrid.Editing.cs:475-490`; the host is
    `_editorHost` (`:38-39`), painted at `:253`. `BeginInlineEdit` (`:400-422`) creates
    `_editTextBox = new TextBox { Text = seed, HostSurfaceOverride = SurfaceLevel.Base }` (`:415`). Mouse
    forwarding to composite editors exists ONLY for `_editNumber` (`DataGrid.cs:1244-1257`) — after T-1.2 the
    text editor is composite too and needs the same forwarding, or clicks in the editor fall through to cell
    selection. `WM_CTLCOLOREDIT`'s inline branch (`TextBox.cs:619`) goes dead for grid editors — leave it.
  - **Approach:** pass the FULL `CellRect(row, col, …)` (`DataGrid.Editing.cs:201-214`) to `EditorHost.Open`
    instead of any padded content rect — the backlog explicitly allows ignoring cell padding so the editor gets
    the whole cell height. Widen the mouse-forwarding branch at `DataGrid.cs:1244-1257` from `_editNumber`-only
    to "any open composite editor" (one condition — the host knows). Confirm the editor's own box (RadiusMd,
    themed fill, focus ring) renders inside the cell with no host chrome (that landed in T-1.2). Verify the
    editable-grid dimmed-selection + focused-cell cue (predecessor T-4.1) still composes above the editor.
  - **Demo:** `Demos/DataDemos.cs` — "Inline cell editing" section (`:1350`, grid built by `EditableGrid()`
    `:908-919`): update the copy to state the editor is the real framework TextBox filling the cell (rounded,
    vertically centred), and add a tall-row variant to the section so the full-height claim is visible.
  - **Tests (failing first; move pins in the same commit):** `DataGridCellEditingTests.cs:385`
    `InlineEdit_PaintsThemedChrome_InForeground` and `:411` `InlineEdit_Closed_PaintsNoChrome` move to the new
    recipe (no host chrome ops; slot renders the TextBox's own rounded box); NEW pins: editor rect == full
    `CellRect`; a click inside the open editor's rect routes to the editor, not cell selection (drive
    `InputRouter`, the TagChip lesson — never call `OnMouseDown` directly).
  - **MANUAL-VERIFY (Appendix B):** double-click a text cell in the demo — caret lands, typing works, the box
    is rounded and fills the cell; click-away commits.
  - **Depends:** T-1.2. **Model why:** paint + hit + focus must move together across DataGrid.* files.
  - **Accept:** text cell editor visually identical to a standalone framework TextBox, filling the cell; suite
    green at 394.

- [ ] **T-2.2 — DataGrid NumberInput editor parity verification + demo** · `DataGrid-1b` · **sonnet**
  - **Confidence:** VERIFIED that NumberInput already rides the composite path (`DataGrid.Editing.cs:433-458`
    `BeginNumberEdit`; `NumberInput.cs:40` inner `TextBox { Flat = true }`); its remaining visual defects were
    the HOST's square chrome + `CellSm` clamp, which T-1.2 removed.
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs` (only if a residual delta is found),
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridCellEditingTests.cs`.
  - **Approach:** after T-1.2 + T-2.1, verify the Number cell editor renders as a full framework `NumberInput`
    (stepper hidden per `ShowStepper = false`, arrow keys step) filling the cell with its own rounded box. Fix
    any residual sizing delta (e.g. explicit `Width`/`Height` the seed code sets) — enumerated small edits only.
    If NOTHING residual is found, this task is the regression pin + demo update, and says so honestly.
  - **Demo:** `Demos/DataDemos.cs` "Number editing" section (`:1398`) — copy updated to the built-in-control
    claim; keep the existing clamp/step showcases.
  - **Tests:** pin: number editor rect == full `CellRect`; editor renders NumberInput's own box style ops (no
    host chrome). Existing number-edit suites (`DataGridCellEditingTests`) stay green.
  - **MANUAL-VERIFY (Appendix B):** number cell edit in the demo — stepper hidden, arrow keys step, commit
    clamps to Min/Max (predecessor T-4.3 behaviour intact).
  - **Depends:** T-2.1 (same files). **Model why:** bounded verification with enumerated deltas.
  - **Accept:** Number editor indistinguishable from standalone NumberInput; suite green at 394.

- [ ] **T-2.3 — Caret-to-end on entering text-cell edit (+ public TextBox caret API)** · `DataGrid-1d` · **sonnet**
      _(retiered opus → sonnet by the fable ruling 2026-07-27: the approach is fully enumerated — clamped public
      method, pending-selection field applied after EDIT creation, named test seam beside `SelectionOverrideForTest`
      — making it a well-scoped single-control change with a mechanical DataGrid call site.)_
  - **Confidence:** TRACED — no caret positioning exists anywhere on the path.
  - **Files:** `src/Darkraise.Win32UI/Controls/TextBox.cs`, `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/TextBoxTests.cs` (locate
    the existing TextBox suite by grep), `DataGridCellEditingTests.cs`.
  - **Verified anchors:** `BeginInlineEdit` seeds `Text` at `DataGrid.Editing.cs:415` while
    `_editHandle == IntPtr.Zero` — the setter (`TextBox.cs:278-302`) only stores `_text`; the EDIT is created
    later with that text as initial window text (`TextBox.cs:541-554`) and **no `EM_SETSEL` follows** → caret at
    index 0. There is NO public caret API today — all `EM_SETSEL` sites are private (`TextBox.cs:1024/:1038/
    :1045/:1078/:1162`; constant `NativeConstants.cs:271`); internal read-only `GetSelectionRange()` at
    `:235-251`.
  - **Approach:** add `public void Select(int start, int length)` (clamped to text length; XML-doc'd). If the
    EDIT exists → `EM_SETSEL(start, start + length)` immediately; if not → store a pending selection applied
    right after EDIT creation at `TextBox.cs:541-554` (a nullable `(int, int)` field, cleared after apply).
    Caret-to-end is `Select(Text.Length, 0)`. `DataGrid.BeginInlineEdit` calls it after `:415`. Do NOT change
    TreeView here (its "text preselected" behaviour is T-2.4's concern). Draml: a method, not a property — no
    registry/schema change (parity vacuous); no builder method (YAGNI, note it).
  - **Demo:** `Demos/DataDemos.cs` inline-editing section copy: "the caret starts at the end of the existing
    text".
  - **Tests (failing first):** headless TextBox has no EDIT — test the pending intent: new internal
    `PendingSelectionForTest` (beside the existing `SelectionOverrideForTest`, `TextBox.cs:230-232`) asserts
    `Select(5,0)` before handle creation stores `(5,5)`; clamping cases (start past length, negative). RED
    against the missing API. Grid side: `BeginInlineEdit` leaves the editor with pending selection ==
    `(seed.Length, seed.Length)`.
  - **MANUAL-VERIFY (Appendix B):** double-click a text cell in the demo — the caret is visibly AT THE END of
    the text (live EDIT only).
  - **Depends:** T-2.1 (same DataGrid files). **Model why:** new public API + native EDIT creation-order
    subtlety (the pending-apply is easy to get wrong under re-entry).
  - **Accept:** entering text-cell edit places the caret at the end; `Select` clamps safely; suite green at 394.

- [ ] **T-2.4 — TreeView rename editor on the painted path** · `Treeview-1` · **opus**
  - **Confidence:** VERIFIED mechanism (T-1.2); TreeView-specific geometry mapped this session.
  - **Files:** `src/Darkraise.Win32UI/Controls/TreeView.Editing.cs`, `src/Darkraise.Win32UI/Controls/TreeView.cs`,
    `docs/win32ui/design/data.md` (the `:124-125` recipe — if T-1.2's amendment left TreeView specifics, finish
    them here in the same commit as this behaviour change),
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/TreeViewRenameTests.cs`,
    `TreeViewRenameAlignmentTests.cs`.
  - **Verified anchors:** `BeginRename` (`TreeView.Editing.cs:27-52`) builds the box at `:47` and hands off via
    `ShowRenameEditor` → `RenameHost.Open(_renameBox, rect)` (`:54-63`). Geometry `RenameRect(index)`
    (`:66-83`) MUST be preserved: indent `contentX = border + NodeContentX(node)` (`:75`;
    `NodeContentX` = per-level indent + optional checkbox column, `TreeView.Checkbox.cs:188-189`), icon offset
    (`:76-78`, `IconSize = 16` `TreeView.cs:91`), scroll-relative `y` (`:80`), 48px min width (`:82`).
    KNOWN pre-existing 1-scrollbar-width discrepancy: the paint path subtracts a scrollbar `reserve`
    (`TreeView.cs:381-385`) that `RenameRect` does not — do NOT silently "fix" it; align them deliberately and
    say so in the commit, or leave it and record it (implementer's call, recorded either way).
    **TreeView has NO composite mouse-forwarding branch** (nothing like `DataGrid.cs:1244-1257`) — the painted
    path requires one, or clicks inside the rename box fall through to node selection.
  - **Approach:** the host migration (T-1.2) already routes the TextBox through the slot; this task: (1) add the
    mouse-forwarding branch in TreeView's mouse-down path routing hits inside `RenameHost.HitTest` to the
    editor; (2) keep commit/cancel/blur wiring (`:86-157`) byte-identical; (3) decide and pin the "text
    preselected" question — `data.md:124` claims preselected, the code never did it; with T-2.3's `Select` API
    available, make the rename editor select-all on open (`Select(0, Text.Length)`) to match the doc, and note
    it in the commit body.
  - **Demo:** `Demos/DataDemos.cs` — "Events + context menu + BeginRename" section (`:2340-2367`): copy updated
    (built-in TextBox, rounded, text preselected); F2 walkthrough intact.
  - **Tests (move in same commit):** `TreeViewRenameTests.cs:140` `Rename_PaintsThemedChrome` / `:175`
    `RenameCancelled_PaintsNoChrome` move to the new no-host-chrome recipe; `TreeViewRenameAlignmentTests.cs:48-71`
    rename-rect pins stay green (geometry unchanged); NEW: click inside the open editor routes to the editor
    (via `InputRouter`); select-all-on-open pin via the T-2.3 pending-selection seam.
  - **MANUAL-VERIFY (Appendix B):** F2 in the demo tree — rounded editor over the label zone, text preselected,
    Enter commits, Esc cancels, click-away commits.
  - **Depends:** T-1.2, T-2.3 (uses `Select`). **Model why:** hit + paint + geometry lock-step in a file with a
    known discrepancy trap.
  - **Accept:** rename editor is the built-in TextBox look at the exact label position; suite green at 394.

- [ ] **T-2.5 — FileDialog new-folder editor on the painted path** · `FileDialog-1` · **opus**
  - **Confidence:** VERIFIED mechanism (T-1.2); consumer wiring + hazards fully recorded in the predecessor
    ledger (T-6.19 entry — READ IT before implementing).
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`, `src/Darkraise.Win32UI/Controls/ListBox.cs`
    (only if the row-editor hit path needs the composite branch),
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`, `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`.
  - **Verified anchors:** host wiring at `FileBrowserView.cs:214-216` (`_newFolderHost = new InlineEditorHost(_list);
    _list.RowEditor = _newFolderHost;` + `RowGeometryChanged += CancelNewFolder`); open at `:232-266`
    (`BeginNewFolder`, host `Open` at `:265` with `_list.RowContentRect(row)` — the SOLE geometry source, the
    T-6.19 standing rule); commit/cancel/blur `:268-343`; modal-pump key claim `:118-141`
    (`TryClaimNewFolderKey` under the SYNC pump; the ASYNC hosts end edits via `Submitted`/`Cancelled`).
    The list paints the editor at `ListBox.cs:514`.
  - **Approach:** after T-1.2 the editor paints through the slot — verify the ListBox row-editor HIT path routes
    clicks to the composite editor (the native EDIT used to take clicks as a real HWND; painted mode needs the
    forwarding — check `ListBox` mouse-down against `RowEditor.HitTest` and add the branch if missing).
    Preserve EVERY T-6.19 invariant, each already pinned: placeholder row lock-step (`IsPlaceholder` exclusion),
    resize/scroll dismissal via `RowGeometryChanged`, `OnDisposing` teardown (`CancelNewFolder` first), Enter
    commits / Esc cancels under BOTH pumps, focus-return narrowness. Run the full FileBrowserView suite before
    AND after; any pin that moves is chrome-only.
  - **Demo:** `Demos/FileDialogDemos.cs` — "New folder walkthrough" (`:144-165`): copy updated (built-in
    rounded TextBox, vertically centred in the row).
  - **Tests (failing first):** new pin — open the new-folder editor headlessly, assert the slot renders the
    TextBox's own box (no host chrome ops) at `RowContentRect(row)`; a synthetic click inside the editor rect
    routes to the editor. All 17 existing T-6.19 tests stay green unmodified EXCEPT chrome-op pins, which move.
  - **MANUAL-VERIFY (Appendix B):** New folder in the demo dialog — rounded editor in-row, caret works, Enter
    commits the name (dialog does NOT confirm), Esc cancels (dialog does NOT close), maximize mid-edit dismisses
    cleanly, close-via-X mid-edit leaks nothing (watch debug output).
  - **Depends:** T-1.2 (and T-2.4's ListBox learnings if any). **Model why:** an 1100+-line composite view with
    a documented history of pump, disposal, and geometry hazards.
  - **Accept:** new-folder editor is the built-in TextBox look in-row; every T-6.19 behaviour intact; suite
    green at 394.

---
## Phase 3 — Paint and layout

- [ ] **T-3.1 — ButtonGroup separators in filled variants (Primary/Destructive/Warning)** · `ButtonGroup-1` · **opus**
  - **Confidence:** VERIFIED cause — there is nothing to "fix", the divider never existed for borderless
    variants: the group's only divider mechanism is the −1px border overlap (`ButtonGroup.cs:70-71/:111-112`);
    `Button.RestBorder` (`Button.cs:436-442`) returns non-null for Outline/Secondary ONLY, and Primary/
    Destructive/Warning set `border = null` (`Button.cs:373/:380/:387`) → `BorderWidth = 0` (`Button.cs:253`) →
    no shared hairline. The demo copy documents this as intentional (`ButtonsDemos.cs:604-606/:622-623/:656-657`)
    — the backlog reverses that decision.
  - **Files:** `src/Darkraise.Win32UI/Controls/ButtonGroup.cs`, `docs/win32ui/design/actions.md`,
    `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ButtonGroupFusedSegmentTests.cs`.
  - **Approach:** ButtonGroup currently paints NOTHING (no `OnPaintContent` — the whole file is layout).
    Add an `OnPaintForeground` override that, when the group's segments are borderless variants
    (`RestBorder(variant) == null`; read the segment's `Variant`), draws a 1px vertical divider at each interior
    boundary (x = each non-first child's `X`, spanning the segment content height). Divider colour must read on
    the fill: derive from the segment's variant FOREGROUND at reduced alpha (e.g.
    `<variant>.Foreground.WithAlpha(64)`), documented inline with `[ThemeExempt("derived divider alpha on
    variant fill — no token exists for on-fill hairlines")]` (DRUI020). Ghost groups stay fused (transparent
    fill — the backlog names only Primary/Destructive/Warning). Disabled segments: divider follows the
    disabled dim (paint after children so hover/press fills stop at the divider — the `actions.md:131-134` rule
    that survives). Mixed-variant groups: per-pair decision (divider only between two borderless segments).
  - **Doc amendment (same commit):** `actions.md:116-117` (dividers are no longer only collapsed borders — filled
    variants get painted hairlines), `:125-127` (drop "Destructive segments never appear inside groups" — the
    backlog ships Destructive groups), `:156`, `:163-166` (D2D note gains the painted-hairline case). Commit
    body names each reversed sentence. Update the four demo copy blocks that call the fusion intentional.
  - **Demo:** `Demos/ButtonsDemos.cs` — Primary (`:597-613`), Destructive (`:615-630`), Warning (`:649-664`)
    sections: copy rewritten (separators now shipped); add a disabled-middle-segment Primary group showing the
    dimmed divider.
  - **Tests (failing first):** new `ButtonGroupFusedSegmentTests` cases — a 3-segment Primary group paints
    exactly 2 divider `DrawLine`/1px ops at the boundary x positions (RED today: zero); Outline group paints NO
    painted divider (its border IS the divider — count unchanged); hover fill still stops at the divider
    (sequence assertion, copy `:71`). No existing per-variant separator pin exists (verified none found) — the
    moves are demo copy only.
  - **Depends:** none (serialize with T-3.2 on ButtonsDemos.cs/Button.cs). **Model why:** new paint pass whose
    geometry must agree with the −1px layout overlap; variant/disabled/mixed matrix.
  - **Accept:** filled groups show crisp 1px separators; Outline/Secondary unchanged; actions.md amended; suite
    green at 394.

- [ ] **T-3.2 — Crisp non-uniform rounded-rect strokes (Outlined group border 2px/blurry)** · `ButtonGroup-2` · **opus**
  - **Confidence:** TRACED — falsify in-task before fixing (step 1).
  - **Files:** `src/Darkraise.Win32UI/Graphics/IDrawingContext.cs`,
    `tests/Darkraise.Tests/Win32UI/DrawingContextStrokeInsetTests.cs` (new),
    `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`.
  - **Verified anchors:** grouped Outline segments rest with transparent background (`Button.cs:406`) →
    `ComputeBoxStyle` nulls it (`Button.cs:251`) → border-only branch `VisualTreeRenderer.cs:321-328` →
    `ctx.DrawRoundedRect(0, 0, w, h, CornerRadius, color, bw)`. Group end segments have NON-uniform radii
    (`Button.GroupRadius()`, `Button.cs:277-289`), so the `CornerRadius` overload's default-interface method
    (`IDrawingContext.cs:119-129`) takes the path branch at `:126-128`: `path.AddRoundedRect(x, y, w, h, radius)`
    + `StrokePath` — built on the EXACT bounds with **no half-thickness inset**. D2D centres strokes on the
    geometry (`Direct2DDrawingContext.StrokePath` → `DrawGeometry`, `Direct2DDrawingContext.cs:601-613`), so a
    1px stroke straddles ±0.5px, anti-aliased on both sides. The UNIFORM branch insets by `thickness/2`
    (`Direct2DDrawingContext.cs:374-382`; `DrawRectangle` likewise `:361-368`) and is crisp. At a group seam
    (segments overlap −1px) two straddling strokes make the reported "2px and blurry" band. The stroke colour is
    α153 (`Button.cs:408/:439`), amplifying the blur read.
  - **Step 1 — falsify:** the trace predicts a `Middle` segment (uniform `CornerRadius.Zero`) takes the crisp
    inset path while `First`/`Last` blur — confirm in the demo Outline section (`ButtonsDemos.cs:632-647`) that
    seams read mixed-quality before touching code. If the prediction fails, STOP and re-diagnose (record in the
    ledger) — do not land a fix on a disproven trace.
  - **Approach:** in the default-interface path branch (`IDrawingContext.cs:126-128`), inset the geometry by
    half the stroke: `AddRoundedRect(x + t/2, y + t/2, w - t, h - t, radius)` — mirroring the uniform branch's
    inset semantics exactly (radius handling matches the uniform branch: keep the radii as-is). Blast radius:
    enumerate ALL non-uniform `DrawRoundedRect` stroke callers by grep before landing; run the full suite —
    any op-coordinate pin that moves is named in the commit.
  - **Demo:** `Demos/ButtonsDemos.cs` Outline section (`:632-647`) copy: crisp 1px shared border; add a
    3-segment group so seams are visible.
  - **Tests (failing first):** the recorder overrides the overload, so pin the DEFAULT method directly: a
    minimal test fake implementing `IDrawingContext` WITHOUT overriding the `CornerRadius` overload, capturing
    `AddRoundedRect` args via its path builder — RED: args == `(0, 0, w, h)`; GREEN: inset by 0.5 for t=1.
    `ButtonGroupFusedSegmentTests.cs:129` (Outline border COLOUR pin) stays green — verify.
  - **MANUAL-VERIFY (Appendix B):** Outline group in the demo at 100% scaling — border reads as a single crisp
    1px, including at segment seams (AA quality is invisible headless).
  - **Depends:** T-3.1 (demo file serialization). **Model why:** renderer-path change with framework-wide
    stroke blast radius; falsification gate.
  - **Accept:** non-uniform strokes inset like uniform ones; falsification recorded; suite green at 394.

- [ ] **T-3.3 — Badge overlay z-order fix (per T-0.4's ruling)** · `Badge-1` · **opus**
  - **Confidence:** UNKNOWN scenario (T-0.4 names it); machinery VERIFIED (`PaintOnTop` already ships,
    `Badge.cs:93-100`, sibling-scoped only — `VisualTreeRenderer.cs:168-180`).
  - **Files:** `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs`, `src/Darkraise.Win32UI/Controls/Control.cs`
    (Branch A only), `src/Darkraise.Win32UI/Controls/Badge.cs`, Draml trio (Branch A only),
    `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs`, `tests/Darkraise.Tests/Win32UI/BadgeTests.cs`.
  - **User constraint (verbatim):** fix "by changing the z-index, **not** implement ReservedOverlaySpace" — the
    existing `ReserveOverlaySpace` property (`Badge.cs:228-245`, tests `BadgeTests.cs:174-249`) stays as-is and
    is NOT the fix path.
  - **Branch A (T-0.4 finds cross-parent paint order):** sibling sorting cannot fix a different-subtree
    neighbour. Add a window-level overlay pass: controls flagged (reuse/extend `PaintOnTop` semantics or a new
    `int ZIndex` default 0 with a stable sort in BOTH renderer sub-passes) get deferred to a final root-level
    pass. Keep it minimal: if only Badge needs it, an internal renderer hook the Badge opts into beats new
    public API; if `ZIndex` goes public, it lands in the Draml trio + `View` builder in the same commit.
  - **Branch B (T-0.4 finds a same-parent tie or ancestor clip):** the narrow fix — deterministic ordering among
    `PaintOnTop` siblings (document: later child wins) or an overlay-aware clip exemption. No new public API.
  - **Demo:** `Demos/StatusDemos.cs` — extend "Reserved overlay space (tight row)" (`:497-520`) with the exact
    T-0.4 failing arrangement, showing the badge now painting above the neighbour WITHOUT reservation.
  - **Tests (failing first):** encode T-0.4's repro as the RED test (renderer sequence assertions, pattern
    `DockPaneTests.cs:586`); `BadgeTests.cs:250` `Constructor_SetsPaintOnTop` and the zero-footprint pins
    (`:125/:135/:153`) stay green; `ReserveOverlaySpace` pins (`:174-249`) untouched.
  - **Depends:** T-0.4. **Model why:** renderer z-model change — the cheapest wrong abstraction here haunts
    every overlay control.
  - **Accept:** the reported arrangement paints the badge on top; no reservation involved; suite green at 394.

- [ ] **T-3.4 — Animate Pulse demo shows the icon again** · `Animation-1` · **haiku**
  - **Confidence:** VERIFIED — the control is fine; the demo hosts a solid Card. `MediaDemos.cs:2003` builds
    `AnimateCell("Pulse (30–100%)", AnimationType.Pulse, PulseCardContent())` where `PulseCardContent()`
    (`MediaDemos.cs:2114-2123`) is `new Card { Width = 48, Height = 48, BackgroundColor = … }` — a deliberate
    predecessor T-3.12 choice the user now overrules ("shows a square instead of icon"). The adjacent code
    sample STILL claims an icon (`MediaDemos.cs:2043-2052`). `Animate` itself only pushes layer opacity
    (`Animate.cs:202-209`, applied via `VisualTreeRenderer.cs:118-123`) — it paints no box.
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs` ONLY.
  - **Approach:** replace the Pulse cell content with an `Icon` matching the printed snippet (`IconKind.Heart`,
    size per the Spin/Bounce/Ping cells at `:1991-2027` — copy their construction exactly); delete
    `PulseCardContent()` if it has no other caller (grep first — a second Pulse instance exists at `:2045`;
    change ONLY the `:2003` cell unless `:2045` is the same broken case, in which case fix both and say so).
    Verify the snippet at `:2043-2052` now matches the live control.
  - **Demo:** this IS the demo change. **Tests:** none (demo-only; build the demo project, 0 errors, no new
    warnings). **Depends:** none. **Model why:** fully-specified single-file demo edit.
  - **Accept:** Pulse cell pulses an icon; snippet matches; demo builds clean.

- [ ] **T-3.5 — AlertDialog: left badge shares the row with text content** · `AlertDialog-1` · **opus**
  - **Confidence:** VERIFIED — the body layout is strictly vertical: `AlertDialogBody.MeasureOverride`
    (`AlertDialog.cs:432-443`) sums `BadgeSize + SpacingMd + titleH + SpacingXs + msgH` (`:439`);
    `PerformLayout` (`:445-479`) puts `titleY = BadgeSize + SpacingMd` (`:457`) — badge ALWAYS above. The badge
    X is the only thing `ContentAlignment` moves (`BadgeX`, `:409-410`; ellipse paint `:416-430`; hosted content
    arrange `:471-478`). `modals.md:120-123` explicitly forbids a side-by-side mode — the backlog reverses it.
  - **Files:** `src/Darkraise.Win32UI/Controls/AlertDialog.cs`, `docs/win32ui/design/modals.md`,
    `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`, `tests/Darkraise.Tests/Win32UI/AlertDialogTests.cs`.
  - **Approach:** when `ContentAlignment == Left` AND a badge renders (glyph or `BadgeContent`), lay out as a
    row: badge column (BadgeSize wide) at the left, title + message in the right column starting at
    `BadgeSize + SpacingMd`, title top-aligned with the badge box; height =
    `max(BadgeSize, titleH + SpacingXs + msgH)` (+ confirm-input row below, full width — verify against
    `:465-469`). `Center` alignment keeps today's stacked column byte-identical (branch on alignment; the old
    code is the else-arm — the predecessor's verbatim-identical-branch discipline, cf. its T-5.10). Measure and
    layout change TOGETHER; `BadgeX` remains the single source both paint and arrange read.
  - **Doc amendment (same commit):** `modals.md:101-108` (badge "at the top of the body" → position depends on
    alignment) and `:120-123` (drop "there is no mode…"; document Left = badge-beside-text row, Center =
    stacked). Commit body names the reversed sentences.
  - **Demo:** `Demos/ModalDemos.cs` — "Custom badge content" (`:400-457`) and "Content alignment" (`:459+`)
    sections: show Left (badge + text on one row) vs Center (stacked) side by side.
  - **Tests (move in same commit):** `AlertDialogTests.cs:257` `ContentAlignment_DefaultsToLeft_LabelsHAlignZero`
    and `:283` `ContentAlignment_Center_CentresBadgeX_AndFlipsLabelHAlignToCenter` — the Left pin gains the row
    layout (title X == BadgeSize + SpacingMd, title Y == badge Y), Center stays as-is; `:190/:211/:238`
    BadgeContent pins re-anchored to the new badge box position; RED-first for the row assertions.
  - **Depends:** none (serialize with T-3.12 on ModalDemos.cs). **Model why:** measure + layout + paint move
    together; a wrong height formula clips the message.
  - **Accept:** Left alignment renders badge and text on one row; Center unchanged; modals.md amended; suite
    green at 394.

- [ ] **T-3.6 — Affix vertical centring in text inputs** · `Textbox-2` · **sonnet**
  - **Confidence:** VERIFIED — affixes live on `AdornedInput`, not TextBox: `Prefix`/`Suffix`
    (`AdornedInput.cs:80-92`), docked Left/Right (`SetAffix`, `:94-117`); `DockLayout` stretches a docked child
    to the FULL remaining height (`DockLayout.cs:126-141`); a `Label` affix then draws its text with the default
    `vAlign = 0` (top) — `Label.OnPaintContent` passes `hAlign` but never `vAlign` (`Label.cs:138-151`) — while
    the inner TextBox centres (`vAlign: 1` at `TextBox.cs:726/:818`; caret band centred at `:757`). Top-aligned
    affix vs centred text = the report.
  - **Files:** `src/Darkraise.Win32UI/Controls/Label.cs`, `src/Darkraise.Win32UI/Controls/AdornedInput.cs`,
    Draml trio (`DramlRegistry.cs` + `DruiSchema.xsd` + `DramlEmitSchema.cs` — Label is IN the emit schema),
    `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`, `tests/Darkraise.Tests/Win32UI/LabelTests.cs` +
    `AdornedInputTests.cs` (locate exact files by grep).
  - **Approach:** add a vertical-alignment property to `Label` mirroring the existing `HAlign` property's exact
    type and naming pattern (read `Label.cs` first; if `HAlign` is an int convention, add `VAlign` int; if an
    enum, mirror it), passed through to `DrawText`'s `vAlign`. Default preserves today's top alignment
    (zero-break). Then in `AdornedInput`: wherever a string affix is materialized into a `Label` (find the
    construction site — builder `Prefix("https://")` path), set centre alignment; consumer-supplied affix
    CONTROLS are untouched (they own their painting — document this in the property XML doc). Draml trio for
    the new Label property in the same commit; `LabelBuilder`/`View` factory parity if Label has one.
  - **Demo:** `Demos/TextInputDemos.cs` — "Text affixes" (`:336`) copy notes vertical centring; the
    "Affixes + states" section (`:411`) already exercises tall boxes — verify visually.
  - **Tests (failing first):** recorded `Texts` entry for an affix label has `VAlign == 1` (RED today: 0);
    Label default stays 0 (regression pin); theme-font-size change keeps centring (theory).
  - **MANUAL-VERIFY:** none beyond the demo render (headless-assertable).
  - **Depends:** none. **Model why:** small public API + one paint pass-through with an existing pattern.
  - **Accept:** affix text sits on the same visual centre line as the input text; suite green at 394.

- [ ] **T-3.7 — Slider: suppress the first and last step dots** · `Slider-1` · **sonnet**
  - **Confidence:** VERIFIED geometry — dots paint in two loops over `TickFractions()`: horizontal
    `Slider.cs:748-770` (loop `:759-769`), vertical `:772-794` (loop `:783-793`). `TickFractions()`
    (`:726-738`) yields fractions 0..1 INCLUSIVE and is SHARED with the ruler tick marks — suppress endpoints in
    the two DOT loops (`if (tickFraction <= 0f || tickFraction >= 1f) continue;` with float-roundoff care: the
    last yielded fraction may be 0.999…-snapped — reuse the exact comparison the tests at `SliderTests.cs:458`
    pin), NOT inside `TickFractions()` (that would delete the end tick MARKS and labels too).
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/SliderTests.cs`.
  - **Doc note:** NO design-doc rule exists (range-pickers.md has no "dot" — verified none found); amend the
    XML doc at `Slider.cs:236-243` ("dots are painted at every reachable Step value" → "at every INTERIOR step
    value; the track endpoints never carry dots"). This also retires the deliberately-left "endpoint dots
    overhang the rounded rail caps ~2px" cosmetic from the predecessor's deferred-minors list.
  - **Demo:** `Demos/RangeDemos.cs` — "Step dots (in-track)" (`:143-170`): copy updated (endpoints carry no
    dots); keep the colour-split example.
  - **Tests (move in same commit — the six position pins index dots by `value/step`, so every index shifts):**
    `SliderTests.cs:543` (7 FillEllipses → 5: 3 dots + 2 thumb), `:561` (5 dots → 3, per-index colours
    re-anchored), `:589`/`:634` (expected positions `[0,25,50,75,100]` → `[25,50,75]`), `:688`/`:726`
    (stepValues iteration excludes endpoints). `TickFractions` pins (`:423/:441/:458/:476/:488/:500/:512`) stay
    GREEN — the helper is unchanged. RED-first: write the 3-dot expectation, watch it fail with 5.
  - **Depends:** none (Slider chain head; serialize T-3.7 → T-3.8 → T-3.9). **Model why:** mechanical paint
    gate but six index-sensitive pins move — above haiku, below opus.
  - **Accept:** interior dots only, both orientations; ruler ticks/labels untouched; suite green at 394.

- [ ] **T-3.8 — Slider: horizontal tick labels no longer clip at the bottom** · `Slider-2` · **sonnet**
  - **Confidence:** TRACED with a precise mechanism — the label draw rect and the measure reserve both use
    `Tokens.FontSizeSm` (the FONT SIZE) as the line height: paint `Slider.cs:820-838` (rect height =
    `Tokens.FontSizeSm` at `:828-837`), reserve `HorizontalRulerReserve` `:325-336` (label height `:333`,
    doubled `:334` because the rail stays centred). The backend clips text to the given rect
    (`D2D1_DRAW_TEXT_OPTIONS_CLIP`, `Direct2DDrawingContext.cs:524-525`) and DirectWrite's real line height
    exceeds the font size → descenders clip. The vertical label draw has the same rect bug (`:868-877`).
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `docs/win32ui/design/range-pickers.md` (the
    `:33-35` "grows the row to CellLg (40px)" sentence — amend if the reserve now exceeds it),
    `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`, `tests/Darkraise.Tests/Win32UI/SliderTests.cs`.
  - **Approach:** introduce ONE private line-height source — `TickLabelLineHeight()` using
    `DWriteTextMeasurer.Instance.MeasureText(...).Height` for the ruler font (process-singleton, measure-safe;
    the Field auto-width precedent) — consumed by BOTH the paint rects (`:828-837`, `:868-877`) and the reserves
    (`HorizontalRulerReserve:325-336`; `VerticalRulerReserve` label-height inputs) so measure and paint cannot
    drift (the T-6.19 one-geometry-function standing rule). Note: `RecordingDrawingContext.MeasureText` returns
    height == fontSize (`RecordingDrawingContext.cs:286-293`), so the CLIP cannot reproduce on the recorder —
    tests pin the RELATIONSHIP, not the pixel.
  - **Demo:** `Demos/RangeDemos.cs` — "Ruler" section (`:172-231`) copy: descenders (try labels like "5g" via
    `ValueFormat` if supported, else note) render fully.
  - **Tests (failing first + moves):** new — a custom `IDrawingContext` fake (pattern: `Plan6Tests.cs:134-141`)
    whose `MeasureText` returns height = fontSize × 1.3; assert the recorded label draw-rect height equals the
    measured height, not `FontSizeSm` (RED today). Reserve pins `SliderTests.cs:807/:819/:831/:843` move to the
    line-height-derived values (compute at runtime from the same helper — never hardcode a pixel, the T-5.10
    lesson).
  - **Depends:** T-3.7 (same file). **Model why:** measure/paint lockstep change with named pins; bounded.
  - **Accept:** no bottom clipping at any theme font size; reserve and paint share one source; suite green at 394.

- [ ] **T-3.9 — Slider: vertical tick labels — full ticks, milestone-only labels when tight** · `Slider-3` · **sonnet**
  - **Confidence:** PARTIAL — thinning ALREADY EXISTS (`RulerLabelEntries`, `Slider.cs:921-962`: Min/Max always,
    interior stride from crowding `:942-949`, endpoint-collision drop `:955-958`; vertical crowding uses
    font-height `AlongTrackLabelExtent` `:896-899`). The user still sees clipping — the likely residual is the
    `FontSizeSm`-as-line-height underestimate that T-3.8 fixes feeding `:896-899`, plus stride picking awkward
    non-milestone subsets. This task VERIFIES after T-3.8 and closes the remaining gap; it does not rebuild
    thinning.
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/SliderTests.cs`.
  - **Approach:** (1) With T-3.8's real line height feeding `AlongTrackLabelExtent`, drive a tight vertical
    slider (e.g. Height 120, Min 0 Max 100 Step 5) through `RulerLabelEntries` and check: no two rendered labels
    overlap and none clips. (2) Milestone preference: when the stride filter drops labels, prefer keeping
    labels at "round" values — snap the stride to a divisor pattern of the step ladder (multiples of 2×/5×/10×
    Step) instead of an arbitrary stride, so a 0–100/step-5 slider shows 0/25/50/75/100 or 0/50/100, never
    0/35/70/100. Ticks themselves are NEVER thinned (`:850-858` untouched — the backlog: "show full ticks").
    Keep `VerticalRulerReserve` (`:352-366`) reserving for the widest ACTUALLY-rendered label — it re-derives
    from the same entries function (the `:338-351` lockstep comment).
  - **Demo:** `Demos/RangeDemos.cs` — "Vertical orientation" (`:318`) gains a short-height vertical slider with
    dense steps showing full ticks + milestone labels.
  - **Tests (failing first):** existing thinning pins stay green (`SliderTests.cs:975/:995/:1021/:1047/:1074/:1098`);
    new theory — tight heights render only milestone labels (assert the rendered label VALUES are multiples of
    the snapped stride), no overlap (reuse the `:1021` overlap assertion pattern), all tick MARKS still paint
    (count pin vs `TickFractions`).
  - **Depends:** T-3.8 (same file; its line-height fix is the precondition). **Model why:** refinement of an
    existing algorithm with a full pin suite to keep green.
  - **Accept:** tight vertical sliders show full ticks + non-overlapping milestone labels; suite green at 394.

- [ ] **T-3.10 — ListBox hosted-item content padding (density-aware)** · `ListBox-1` · **sonnet**
  - **Confidence:** VERIFIED — the TEXT path pads by `Tokens.SpacingSm + 2` (`ListBox.cs:394`, consumed
    `:495-507`), but the HOSTED paths pass only the 2px `fillInset`: `ItemControl` render at `:463-473`,
    `ItemTemplate` at `:474-492` (locals `topPad = 2f`/`fillInset = 2f` at `:405-406`). Hit-test rides
    `RowContentRect(index)` (`:917-927`) — the documented single source (`:909-916`) also used by `RowEditor`
    (the FileDialog new-folder editor) and `ItemIndexAt`.
  - **Files:** `src/Darkraise.Win32UI/Controls/ListBox.cs`, `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ListBoxHostingTests.cs`.
  - **Approach:** do NOT change `RowContentRect` — the RowEditor (T-2.5) must keep the full row. Add ONE new
    internal geometry function `HostedContentRect(index)` = `RowContentRect(index)` inset horizontally by
    `Tokens.SpacingSm` and vertically by `Tokens.SpacingXs` (both density-tracked tokens — "respect the density
    settings"), consumed by BOTH hosted render sites (`:463-473`, `:474-492`) AND the hosted hit path
    (`TryItemControlMouseDown`, `:963-989`, plus the drag/up mappings `:561-563`/`:620-630` if they touch hosted
    rects) so paint == hit cannot drift (the standing one-geometry-function rule).
  - **Demo:** `Demos/SelectionDemos.cs` — `BuildHostedItemControls()` (`:1017-1102`): copy notes the inset;
    add a density-switch note (the ThemeSettings density axis moves the padding live).
  - **Tests (failing first + moves):** `ListBoxHostingTests.cs:83/:95/:112` render-position assertions move by
    the inset; `:125` `ItemControl_Click_AtDrawnPosition_RoutesToControl_NotListBox` keeps passing at the NEW
    drawn position (paint==hit teeth); new: padding equals the tokens under two density settings (theory,
    `[Collection("ThemeManager")]`); `RowContentRect` byte-identical pin (protects T-2.5 and `ItemIndexAt`).
  - **Depends:** none (coordinate with T-2.5 if concurrent — same file; schedule after it).
  - **Model why:** geometry with a paint/hit lock-step and a neighbour (RowEditor) to protect — fully enumerated.
  - **Accept:** hosted content is inset by density-tracked padding; text rows and the row editor byte-identical;
    suite green at 394.

- [ ] **T-3.11 — Popup corners honour the theme Radius axis** · `ThemeSettings-1` · **sonnet**
  - **Confidence:** VERIFIED — the popover corner is an OS constant, not a token: `Popover` calls
    `PopupChrome.RoundCorners(Handle)` at `Popover.cs:540`, which hardcodes `DWMWCP_ROUND`
    (`Core/PopupChrome.cs:16-22`; the 4-value enum at `NativeConstants.cs:337-341`). The hosted `ThemeSettings`
    panel's own `RadiusMd` box style paints nothing (`ThemeSettings.cs:153-157` — `Panel` with no fill/border,
    `Panel.cs:148-157`), and the popup surface is a flat clear (`Popover.cs:262-266`). So the Radius axis
    (`Theming/Radius.cs`, values `Theming/RadiusTokens.cs:23-31`) never reaches the popup HWND.
  - **Files:** `src/Darkraise.Win32UI/Core/PopupChrome.cs`, `src/Darkraise.Win32UI/Controls/Popover.cs`,
    `src/Darkraise.Win32UI/Controls/MenuPopup.cs` (its `RoundCorners` call site — locate by grep),
    `samples/Darkraise.Win32UIDemo/Demos/ThemeDemos.cs`, `tests/Darkraise.Tests/Win32UI/PopupChromeTests.cs` (new).
  - **Approach:** DWM only offers 4 coarse values — map the axis: `Sharp → DWMWCP_DONOTROUND`,
    `Subtle → DWMWCP_ROUNDSMALL`, `Rounded → DWMWCP_ROUND`, `Pill → DWMWCP_ROUND`. Extract the mapping as a
    pure static (`PopupChrome.CornerPreferenceFor(Radius) → int`) called by `RoundCorners(handle, radius)`;
    apply at popup open (`Popover.cs:540` reads the CURRENT `ThemeManager` radius) and RE-apply on a live Radius
    change while open — `Popover` already reacts to token changes for sizing (`Popover.cs:345-347`); call
    `RoundCorners` there too. `MenuPopup` gets the same treatment via its existing `PopupChrome` call. A
    self-drawn rounded surface (layered window/region) would be exact but is a materially larger change — out of
    scope, recorded as the known limitation (the mapping is coarse by OS design; document in the XML doc).
  - **Demo:** `Demos/ThemeDemos.cs` — "Trigger" section (`:267`): copy walkthrough — set Radius to Sharp in the
    popover itself, popover corners square (live), Subtle → small rounding.
  - **Tests (failing first):** the pure mapping table (4 cases, RED against the missing function); the DWM
    call itself is invisible headless.
  - **MANUAL-VERIFY (Appendix B):** open the ThemeSettings popover on Windows 11 — corners follow the Radius
    axis live; context menus follow too.
  - **Depends:** schedule after T-1.5 (Popover.cs serialization). **Model why:** small mapped feature with an
    existing structure; the subtlety (re-apply on change) is named.
  - **Accept:** popup corners track the Radius axis within DWM's 4 values; suite green at 394.

- [ ] **T-3.12 — Sheet drag handle: hover fill + hand cursor** · `Sheet-1` · **sonnet**
  - **Confidence:** VERIFIED — no hover state exists: handle paint is a binary
    `_dragging ? Foreground : ForegroundSubtle` (`Drawer.cs:567-578`, colour at `:576`); `OnMouseMove`
    early-returns unless dragging (`Drawer.cs:752-756`); geometry `GrabberRect`/`GrabberBand`
    (`Drawer.cs:610-624`); drag start `:742-746`. `modals.md:270` itself admits the hover fill + cursor are
    "not implemented yet"; `modals.md:281-283` specs hover `ForegroundMuted` + cursor `vertical-resize` — the
    backlog overrides the CURSOR to a hand/pointer. `CursorType` has NO Grab value (`CursorType.cs:3-17`) —
    `Hand` is the stock choice (precedent: `DrawerAnimationTests.cs:119` pins `CursorType.Hand` on the close
    button; region-based cursor pattern: `DataGrid.cs:1043` et al.); `CustomCursor` (`Control.cs:630-631`) is
    the escape hatch if the user later wants a true grab hand.
  - **Files:** `src/Darkraise.Win32UI/Controls/Drawer.cs` (Sheet lives here — `Drawer.cs:820-833`),
    `docs/win32ui/design/modals.md`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DrawerAnimationTests.cs`.
  - **Approach:** track hover-over-band in `OnMouseMove` BEFORE the dragging early-return
    (`Contains(GrabberBand(sheet), x, y)`), store `_handleHovered`, invalidate on change, clear on leave; paint
    becomes rest `ForegroundSubtle` → hover `ForegroundMuted` → dragging `Foreground` (the modals.md ramp);
    set `Cursor = _handleHovered ? CursorType.Hand : CursorType.Arrow` (the `DataGrid.cs:1043` pattern — the
    window's WM_SETCURSOR path reads `HoveredControl.Cursor`, `Window.cs:1015-1039`). Gate everything on
    `DragHandleActive` (`Drawer.cs:102`).
  - **Doc amendment (same commit):** `modals.md:281-283` cursor `vertical-resize` → `Hand` (backlog supersedes);
    `modals.md:270` "not implemented yet" note removed. Commit body names the reversed cursor rule.
  - **Demo:** `Demos/ModalDemos.cs` — "Drag to dismiss" (`:794-808`): copy notes hover + hand cursor.
  - **Tests (failing first):** hover fill — synthetic mouse-move into the band, recorded pill colour ==
    `ForegroundMuted` (RED today: `ForegroundSubtle`); rest pin `DrawerAnimationTests.cs:834` stays green
    (un-hovered); dragging pin unchanged; `Cursor` property value pinned after hover-move (headless-readable —
    the pattern of `:119`).
  - **MANUAL-VERIFY (Appendix B):** live cursor actually changes over the handle (WM_SETCURSOR is HWND-only).
  - **Depends:** T-3.5 (ModalDemos serialization). **Model why:** bounded hover-state addition with named
    pattern and pins.
  - **Accept:** handle shows the hover ramp and hand cursor; drag behaviour unchanged; modals.md amended; suite
    green at 394.

- [ ] **T-3.13 — Application window frame honours the theme Radius axis** · *(user-added 2026-07-28)* · **sonnet**
  - **Origin:** NOT in the original 39-task plan. T-3.11 made popovers and context menus follow the Radius
    axis; its reviewer then found `Window.ApplyWindowTheme()` sets `int cornerPref = DWMWCP_ROUND` unconditionally
    (~`Window.cs:515`) while subscribed to `ThemeManager.TokensChanged` (~`:463`), so the app frame re-pushes a
    hardcoded rounded value on every Radius change. Leaving it was ruled CORRECT for T-3.11's scope, but the
    consequence is new and user-visible: **with Radius = Sharp, popups square off while the app window stays
    rounded** — an inconsistency that did not exist before, since everything was uniformly rounded. **The user
    was asked and chose to add it as a task rather than defer it.**
  - **Approach:** reuse T-3.11's existing `PopupChrome.CornerPreferenceFor(Radius)` — do NOT write a second
    mapping. Derive the real call expression from the code rather than pasting a sketch; line numbers on this
    branch have drifted in every task of this phase.
  - **Files:** `src/Darkraise.Win32UI/Core/Window.cs`, `samples/Darkraise.Win32UIDemo/` (extend T-3.11's Radius
    corner copy), `tests/Darkraise.Tests/Win32UI/` (consumption pin).
  - **Tests:** the mapping itself is already pinned by T-3.11 across all four axis values — do NOT re-pin it.
    Pin that `Window` CONSUMES it rather than a constant, at whatever seam is genuinely readable headless.
    **★ Ghost-window hazard is acute here** — `Window` is the type most likely to realize a real HWND, and this
    repo has a recorded history of orphaned `testhost.exe` processes each leaving a stray on-screen window.
    No test may realize a window handle; verify and state it explicitly.
  - **MANUAL-VERIFY:** **supersedes** T-3.11's line telling the checker the app window's corners stay rounded —
    they should now square off with the popups. Reconcile the two items, do not append a contradiction.
  - **Depends:** T-3.11 (consumes its mapping). **Model why:** small, fully-enumerated consumption change; the
    subtlety is the test seam and the HWND hazard, both named.
  - **Accept:** app frame corners track the Radius axis; `Window` is no longer the sole holdout
    (`NotificationBanner` already follows it); suite green at 394.

---
## Phase 4 — Interaction and behaviour

- [ ] **T-4.1 — ColorPicker: smooth slider drags inside a popover** · `ColorPicker-1` · **opus**
  - **Confidence:** UNKNOWN mechanism (the ONLY popover item whose cause is unproven — T-0.1 measures it).
  - **Files:** `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs`, `src/Darkraise.Win32UI/Controls/ColorPicker.cs`,
    possibly `src/Darkraise.Win32UI/Controls/Popover.cs` / `src/Darkraise.Win32UI/Core/InputRouter.cs` (per the
    T-0.1 verdict), `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ColorPickerTests.cs`.
  - **Verified anchors (facts, whatever the verdict):** all three drag parts capture against the MAIN window —
    `(OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this)` at `ColorPickerParts.cs:172/:461/:667` →
    `SetCapture(mainHwnd)` (`InputRouter.cs:56-60`) — while the popup holds capture (`Popover.cs:582-586`) and
    reclaims it (`:1240-1257`): a per-press capture fight. Scheduler-driven transitions registered by popover
    content tick the MAIN window's `FrameScheduler`, whose `Tick` repaints ONLY the main window
    (`FrameScheduler.cs:90-92`) — a drag can force a competing full main-window present storm
    (`ColorPicker.PushToChildren`, `ColorPicker.cs:423-455` → swatch `InvalidateBoxStyle`,
    `ColorPickerParts.cs:271-293`). Drag-heavy controls elsewhere use the synchronous flush
    `UpdateRenderHostNow` (`Control.cs:1494-1516`; users `DockPane.cs:125-127`, `Textarea.cs:621`) — no
    ColorPicker part does.
  - **Step 1 — re-test after Phase 1:** T-1.3/T-1.4 already changed popup capture/present behaviour. Re-run the
    T-0.1 drag measurement BEFORE writing any fix — the jank may already be gone; if so, this task reduces to
    the regression pin + demo copy + a ledger note, reported honestly.
  - **Branch A (T-0.1 confirmed repaint-storm and/or capture fight):** apply the measured winner, smallest
    first: (a) capture to the HOSTING popup HWND when the part lives in one (resolve the popup ancestor — after
    T-1.4 the arbiter knows; do not fight it); (b) synchronous popup flush after a drag value-change
    (`UpdateRenderHostNow` on the popup surface, the DockPane pattern); (c) suppress the cross-window swatch
    transition during drags (snap, no tween — transitions resume on release). Land ONLY what the measurement
    justifies; re-measure after each.
  - **Branch B (T-0.1 found something else, e.g. vsync contention):** scope to the measured cause; if it is the
    dual-`PresentOptions.None` contention, the candidate is presenting the popup with
    `D2D1_PRESENT_OPTIONS_IMMEDIATELY` during active drags only — needs its own measurement round.
  - **Demo:** `Demos/RangeDemos.cs` — "Brand color (popover)" (`:839`) copy: fast drags stay smooth; keep the
    embedded section (`:861`) as the comparison baseline.
  - **Tests:** drag smoothness is HWND-only — MANUAL-VERIFY (Appendix B): fast alpha + hue drags in popover vs
    embedded look equally smooth. Headless pins: whatever seam Branch A lands (e.g. capture target selection,
    transition suppression flag) gets a unit pin; `ColorPickerTests` op-name pins stay green.
  - **Depends:** T-0.1, T-1.3, T-1.4. **Model why:** measurement-driven perf fix across input + render seams.
  - **Accept:** popover drags subjectively match embedded (user-checked); no headless regression; suite green
    at 394.

- [ ] **T-4.2 — CodeDisplay-in-popover close-out: demo copy + regression pins** · `CodeDisplay-1` (close-out) · **haiku**
  - **Confidence:** consumer of T-1.4 + T-1.5 (mechanisms land there; this task closes the backlog item).
  - **Files:** `samples/Darkraise.Win32UIDemo/ComponentDemos.cs` (the `CodeButton` popover, `:190-239`),
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs` (`:44` right-click menu section).
  - **Approach (fully specified):** update the CodeButton popover copy: Ctrl+C copies, the context menu is
    interactive and dismisses correctly. Update the CodeDisplayDemos right-click section copy to mention the
    popover case. NO production edits. Confirm both demo projects build (0 errors, no new warnings).
  - **Tests:** none new here — T-1.4/T-1.5 own the pins. **MANUAL-VERIFY (Appendix B):** the four CodeDisplay
    popover checks listed under T-1.4/T-1.5 are exercised via THIS demo surface — this task transcribes them
    into the Appendix B checklist verbatim with the exact demo path (Components page → view-code button →
    popover).
  - **Depends:** T-1.4, T-1.5. **Model why:** mechanical demo-copy edit with everything named.
  - **Accept:** demo copy honest; checklist entries written; demo builds clean.

- [ ] **T-4.3 — CodeDisplay context menu: Copy/Cut disabled with no selection** · `CodeDisplay-2` · **sonnet**
  - **Confidence:** VERIFIED — `BuildContextMenu()` (`CodeDisplay.Input.cs:470-515`) hardcodes Copy enabled
    `true` in BOTH branches (`:479` editor, `:484` read-only) and Cut `true` (`:478`) — while Paste already
    guards on clipboard content (`:477` + `:480`). `MenuItem.IsEnabled` exists (`MenuItem.cs:14`); the factory
    already takes an enabled flag (`ContextMenuCommand`, `:517-523`); selection state is
    `HasSelection` (`CodeDisplay.Input.cs:1107`). The correct pattern already ships in TextBox:
    `ShowEditContextMenu` computes `hasSelection` from `EM_GETSEL` and gates Cut/Copy
    (`TextBox.cs:1116-1142`).
  - **SEMANTIC CHANGE, named:** `Copy` currently falls back to copy-the-WHOLE-document when nothing is selected
    (`CodeDisplay.Search.cs:675` → `CopySelectionOrAll`, `CodeDisplay.Selection.cs:178`), and Cut has a
    cut-whole-line fallback (`CodeDisplay.Search.cs:678-693`). Disabling the MENU items on no-selection removes
    menu access to those fallbacks; the KEYBOARD shortcuts keep them (backlog addresses the menu only — state
    this in the commit body and the demo copy; Select All remains in the menu as the route to copy-all).
  - **Files:** `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/CodeEditorDemos.cs` (`:447-459`),
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs` (`:44`),
    `tests/Darkraise.Tests/Win32UI/CodeDisplayContextMenuTests.cs` (locate the T-5.21 enablement suite by grep).
  - **Approach:** `:478` Cut → `HasSelection && !ReadOnly-guard-as-today`; `:479`/`:484` Copy → `HasSelection`.
    The menu is built lazily at right-click (`:470`), so build-time `HasSelection` is current.
  - **Demo:** update the copy in both sections — "Copy/Cut disable with no selection; Paste disables with an
    empty clipboard" (the existing sentence at CodeEditorDemos `:447-459` about mirrored guards becomes true).
  - **Tests (failing first):** build the menu with no selection → Copy.IsEnabled false, Cut.IsEnabled false
    (RED today: true); with a selection → both true; read-only branch: Copy tracks selection, Cut absent/false
    per the existing viewer set.
  - **Depends:** none. **Model why:** two-line gate + a semantic-change disclosure + existing test suite to
    extend.
  - **Accept:** menu items track selection; keyboard fallbacks unchanged; suite green at 394.

- [ ] **T-4.4 — CodeDisplay context menu: Paste guard regression pin (ALREADY IMPLEMENTED)** · `CodeDisplay-3` · **haiku**
  - **Confidence:** VERIFIED already shipped — `bool hasClipboardText = !string.IsNullOrEmpty(ClipboardGet());`
    at `CodeDisplay.Input.cs:477` gates the Paste item at `:480`. The clipboard read is test-indirected
    (`ClipboardGet`/`ClipboardSet`, `CodeDisplay.cs:210-214`, bound to `CodeClipboard` at `:336`). **Report to
    the user as already implemented** — the task adds the missing regression pin so it stays true, and verifies
    the live behaviour in T-5.2's manual pass (a stale clipboard-state edge could still exist live).
  - **Files:** `tests/Darkraise.Tests/Win32UI/CodeDisplayContextMenuTests.cs` (same suite as T-4.3).
  - **Approach (fully specified):** stub `ClipboardGet` to `""` → build menu → Paste.IsEnabled false; stub to
    `"x"` → true. Two tests, `[Collection("ThemeManager")]` if the fixture initializes themes.
  - **Demo:** none (no behaviour change; T-4.3 already updates the section copy).
  - **Depends:** T-4.3 (same suite file). **Model why:** fully-specified pin, zero investigation.
  - **Accept:** both pins green; no production diff.

- [ ] **T-4.5 — Toast: stacked toasts auto-close again** · `Toast-1` · **opus**
  - **★ FABLE RULING 2026-07-27 — read T-0.2's revised entry first.** Mode is `ToastStackBehavior.Stack`
    (settled, do not re-litigate). The Branch-A fix shape below (watchdog / re-arm while `_hovered`) is CORRECT
    and robustly covers every stuck-hover entry path — keep it.
    **Unflagged premise this fix must NOT assume:** `InputRouter` never clears or notifies on control removal,
    so `_hoveredControl` goes stale after a hovered card is disposed and stays stale until the next real mouse
    move. The fix must therefore never depend on a leave event arriving at all.
    **Demo work:** the current Sonner section carries plain-text toasts only, so the latch is not exercisable
    live — add a rich-content (e.g. Undo button) or close-X walkthrough so a human can actually reach it.
  - **Confidence:** TRACED candidate (the ToastStack hover latch — full chain in T-0.2), gated on T-0.2's verdict.
  - **Files:** `src/Darkraise.Win32UI/Controls/ToastStack.cs`, `src/Darkraise.Win32UI/Controls/Toast.cs`,
    `docs/win32ui/design/feedback.md` (`:288-290` — amend ONLY if the fix keeps a watchdog tick alive while
    hovered; name the reversed sentence), `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/NotificationTests.cs`, `tests/Darkraise.Tests/Win32UI/FrameSchedulerTests.cs`.
  - **Branch A (T-0.2 confirms the latch):** make the grace self-recovering: in `ToastStack.OnFrameTick`
    (`:229-234`), when the grace lapses while `PointerStillInside()` is true, RE-ARM the grace (or equivalently
    keep the deck ticking while `_hovered`, a low-rate watchdog) so the eventual pointer exit is OBSERVED and
    `SetHovered(false)` fires; `StopTick` (`:248-249`) must not run while `_hovered` with no re-arm path.
    On unhover, members' dwell clocks resume via the existing `ResumeDwell` (`Toast.cs:449-454`) — verify
    re-registration actually happens for settled toasts that `StopAnim`'d (`Toast.cs:334-339`). Keep the
    front-only-close, deck-collapse, and idle-tick contracts intact (their pins:
    `NotificationTests.cs:547-697`, `FrameSchedulerTests.cs:127/:152`).
  - **Branch B (T-0.2 found Expand mode failing / latch disproven):** implement against T-0.2's recorded live
    cause instead; the latch hardening may still land if independently confirmed, as its own commit.
  - **Demo:** `Demos/FeedbackDemos.cs` — "Sonner stack (opt-in)" (`:588-632`): copy states stacked toasts
    auto-close; add a fire-5-then-wait walkthrough note.
  - **Tests (failing first):** commit T-0.2's RED repro (hand-driven ticks, hover → child → out without a
    second card-leave → dwell elapses → toast must leave); `NotificationTests.cs:660`
    (hover suspends, unhover resumes) stays green; `FrameSchedulerTests.cs:127/:152` idle-tick pins move ONLY
    if the watchdog design requires it — moved in the same commit with the feedback.md amendment.
  - **Depends:** T-0.2. **Model why:** event-order state machine with three interacting contracts (hover pause,
    idle ticks, deck collapse) and doc-pinned idle behaviour.
  - **Accept:** stacked toasts auto-close after the pointer leaves; hover still pauses; idle-tick contract
    honest (code and doc agree); suite green at 394.

- [ ] **T-4.6 — WindowDialog: grow-to-fit, no spurious scrollbar on short content** · `WindowDialog-1` · **opus**
  - **Confidence:** TRACED (client-vs-outer height mismatch — full chain in T-0.3), gated on T-0.3's numbers.
  - **Files:** `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, `src/Darkraise.Win32UI/Controls/Window.cs`
    (only if the delta helper belongs there), `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/WindowDialogTests.cs`.
  - **Branch A (T-0.3 confirms the delta):** compensate exactly once: compute the non-client delta for the
    dialog's style + DPI (a pure helper, e.g. `NonClientHeightDelta(dpi)` mirroring the `WM_NCCALCSIZE`
    arithmetic at `Window.cs:1177-1179` — `frameY + padding` bottom + `frameX + padding` sides for width), and
    add it in `ShowCore` (`WindowDialog.cs:596-611`) when converting the measured CLIENT size to the outer
    `Width`/`Height`. Alternative shape if the metrics prove unreliable across DPI: after handle creation,
    measure `GetWindowRect − GetClientRect` and grow once before `Show` — pick the shape T-0.3's numbers
    support and record why. The grow-to-fit-then-scroll policy itself is ALREADY correct
    (`MeasureBodyChild` caps at `MaxBodyHeight = 480`, `WindowDialog.cs:493-501/:67`; `modals.md:334-335`
    documents it) — do NOT redesign it; the missing piece is the compensation.
  - **Branch B (T-0.3 disproved the delta):** fix the cause T-0.3 recorded instead (its fallback candidates:
    `_root.Padding` double-count, `MinDialogHeight` interplay — `WindowDialog.cs:101/:104/:60`).
  - **Demo:** `Demos/WindowDialogDemos.cs` — "Body sizing" (`:165`) copy: a one-line dialog shows no scrollbar;
    the single-line triggers (`:74-88`) are the live proof.
  - **Tests (failing first + moves):** pure-helper delta cases per DPI (RED against the missing helper);
    `WindowDialogTests.cs:354` `ShortMessage_BodyDoesNotScroll` (`MaxScrollY == 0`) STAYS the contract — verify
    it currently passes headlessly ONLY because no real NC path runs, then strengthen: new pin that
    `ShowCore`'s outer height == measured client height + delta (via a test seam on the computed size);
    `:330` `VeryLongMessage_CapsBodyHeight_AndScrolls` and `:293`/`:374`/`:229`/`:155-157` stay green.
  - **MANUAL-VERIFY (Appendix B):** every single-line demo dialog opens with no scrollbar and no clipped
    descenders, at 100% and at a second DPI if available.
  - **Depends:** T-0.3. **Model why:** native windowing metrics + DPI, where a wrong constant ships an
    off-by-one at every scale.
  - **Accept:** short dialogs fit exactly; long bodies still cap at 480 + scroll; suite green at 394.

- [ ] **T-4.7 — DataGrid dropdown cell face: vertical breathing room** · `DataGrid-2` · **sonnet**
  - **Confidence:** VERIFIED — `PaintComboTriggerFace` (`DataGridColumn.cs:411-437`) draws the trigger box at
    the FULL row height: `y = c.Bounds.Y` (`:415`), `h = c.Bounds.Height` (`:417`) — horizontal padding exists
    (`:414/:416`) but no vertical inset; the rounded border at `:430` spans edge to edge. Wired as the default
    `DisplayPaint` at `:403`; painted under the row clip at `DataGrid.cs:699-702`.
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGridColumn.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridCellEditingTests.cs`
    (or the T-4.2-era combo-face suite — locate by grep for `PaintComboTriggerFace`).
  - **Approach:** inset vertically by `Tokens.SpacingXs` top and bottom (`y = Bounds.Y + SpacingXs`,
    `h = Bounds.Height − 2·SpacingXs`, floored at a sane minimum for dense rows); keep the label/chevron
    vertically centred within the new box. The open-editor POPOVER anchor stays the full `CellRect`
    (`DataGrid.Editing.cs:798`; date editor `:856`) — the backlog asks for face spacing, not anchor movement;
    state that in the commit.
  - **Demo:** `Demos/DataDemos.cs` — inline editing / combo column showcase (`EditableGrid()` `:908-919`, combo
    column `:916`): copy notes the inset face.
  - **Tests (failing first + moves):** the predecessor T-4.2 combo-face op pins (border rect y/h) move to the
    inset values in the same commit; RED-first with the new expected rect; label-renders-too pin stays.
  - **Depends:** Phase-2 DataGrid cluster (file serialization). **Model why:** single-painter inset with named
    pins.
  - **Accept:** dropdown face floats with SpacingXs top/bottom inside the cell; suite green at 394.

- [ ] **T-4.8 — DataGrid dropdown cell: single click opens the editor** · `DataGrid-3` · **sonnet**
  - **Confidence:** VERIFIED — editing requires a double-click: `HandleCellMouseDown`
    (`DataGrid.Editing.cs:373-393`) gates `BeginEdit` on `isDouble` (`:377`, 400ms window `:22`, state
    `:19-22`); Combo routes via `BeginEditForKind` → `OpenComboEditor` (`:352-371` → `:362-363`). A
    single-press editor precedent EXISTS: the checkbox glyph (`DataGrid.cs:1382-1396`, gated on
    `CanEditColumn` + glyph hit). Ordering trap, named: EVERY left press first calls `CancelOverlayEditors()`
    (`DataGrid.cs:1241-1242`) — a naive single-click open on the already-open cell would cancel-then-reopen
    (flicker) or instantly re-open on the dismiss click.
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, `src/Darkraise.Win32UI/Controls/DataGrid.cs`,
    `docs/win32ui/design/data.md` (verify `:69/:94/:178` — if any sentence pins double-click activation for
    combo cells, amend it in this commit; the `:178` rename rule is TreeView-scoped and stays),
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridCellEditingTests.cs`.
  - **Approach:** in `HandleCellMouseDown`, before the double-click gate: if the column's editor kind is Combo
    and `CanEditColumn(col)`, `BeginEdit` on the SINGLE press (mirror the checkbox pattern). Guard the reopen
    loop: if the press lands on the cell whose combo editor is ALREADY open, let `CancelOverlayEditors` close it
    and do NOT reopen (dismiss semantics — popover `DismissOnTriggerClick = false` is set at
    `DataGrid.Editing.cs:788-795`, so the grid must own this). Selection still updates on the same press. Date
    cells: leave double-click (backlog names dropdown cells only; note the asymmetry in the commit).
  - **Demo:** `Demos/DataDemos.cs` — combo column copy: "single click opens the list".
  - **Tests (failing first):** single synthetic press on an editable combo cell → editor open (RED today);
    press on a non-editable combo cell → no editor; press on the open cell → closes, does not reopen;
    text cells still need double-click (regression pin).
  - **Depends:** T-4.7 (same files). **Model why:** activation-path change with a named re-entry trap and an
    in-repo pattern to mirror.
  - **Accept:** combo cells open on single click, dismiss cleanly; text cells unchanged; suite green at 394.

- [ ] **T-4.9 — Field: horizontal label text alignment (left/center/right)** · `Field-1` · **sonnet**
  - **Confidence:** VERIFIED — the horizontal-mode label paints with `hAlign: 0` HARDCODED
    (`Field.cs:230-248`, the literal at `:245`); the existing `LabelAlign` enum is the VERTICAL axis
    (`LabelAlign.cs:3-15` — Start/Center vertical placement; consumed as `vAlign` at `:234`) — extending it
    would overload its meaning. No framework-wide horizontal-alignment enum exists (verified);
    `IDrawingContext.DrawText` takes raw ints, 0/1/2 = left/center/right (`IDrawingContext.cs:160-181`).
  - **Files:** new `src/Darkraise.Win32UI/Controls/LabelTextAlign.cs`, `src/Darkraise.Win32UI/Controls/Field.cs`,
    Draml trio (+ a `LabelTextAlignType` xsd simpleType — the `FieldType`/`LabelAlignType` precedent from
    predecessor T-5.10), `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/FieldTests.cs`.
  - **Approach:** `public enum LabelTextAlign { Left, Center, Right }` (top-level file, house style);
    `Field.LabelTextAlign` property, default `Left` (zero-break), mapped to `hAlign` 0/1/2 at the `:245` call —
    the label rect is already the full left strip `[0, contentArea.X)` so Center/Right come free from the
    backend. Applies to Horizontal orientation; Vertical ignores it (document — or apply to the vertical label
    line too if trivially consistent; implementer decides and records). Setter invalidates. Draml trio + demo
    in the same commit. Amend `text-input.md:666-668` (the "stacked is the only layout" sentence — already
    false since `Field.Orientation` shipped; make the doc describe Orientation + LabelAlign + LabelTextAlign
    truthfully) — commit body notes the doc was stale, not newly reversed.
  - **Demo:** `Demos/TextInputDemos.cs` — "Orientation" section (`:1826`): add a three-field row showing
    Left/Center/Right label alignment with a fixed `LabelWidth` so the difference is visible.
  - **Tests (failing first):** recorded label `HAlign` per enum value (RED against the missing property);
    default-Left byte-identical pins (`FieldTests.cs:175` start-aligned stays green); vertical-axis pins
    (`:43/:200`) untouched; Draml parity suites green.
  - **Depends:** none. **Model why:** enum + property + one paint arg with full Draml/riders enumerated.
  - **Accept:** three alignments render correctly with LabelWidth set; default unchanged; suite green at 394.

- [ ] **T-4.10 — FileDialog: wildcard search** · `FileDialog-2` · **sonnet**
  - **Confidence:** VERIFIED — the search filter is a plain substring: `FileBrowserLogic.MatchesSearch`
    (`FileBrowserLogic.cs:101-103`, `Contains OrdinalIgnoreCase`); call sites in `Refresh()` at
    `FileBrowserView.cs:889/:918/:928`; the box at `:516-528` (`TextChanged` → `_search` → `Refresh`,
    test seam `SetSearchForTest` `:1164-1168`). Core's `WildcardMatcher` IS reachable
    (`Darkraise.Win32UI.csproj:15` references `Darkraise`), BUT its signature couples to the automation enum
    `FindWindowFlags` (`WildcardMatcher.cs:15`) — a UI-layer call would import automation semantics.
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/FileBrowserLogicTests.cs`.
  - **Approach:** extend `MatchesSearch`: if the query contains `*` or `?`, match the WHOLE name against the
    pattern (case-insensitive, iterative two-pointer wildcard match — a private static in `FileBrowserLogic`,
    ~20 lines, no allocation); otherwise keep the substring behaviour byte-identical. Do NOT call
    `WildcardMatcher` (records the reason: automation-enum coupling + this matcher's whole-name semantics);
    do not touch `MatchesFilter` (`:79-99` — the extension-combo filter, different semantics).
  - **Demo:** `Demos/FileDialogDemos.cs` — no search showcase exists (verified): add a short search
    walkthrough note to the Dialogs section (`:115`) copy — "search supports `*` and `?` wildcards
    (`*.png`, `report?.txt`)".
  - **Tests (failing first):** theories on `MatchesSearch` — `("readme.md", "*.md") == true`,
    `("readme.md", "*.txt") == false`, `("report1.txt", "report?.txt") == true`, `("a2026b", "*2026*") == true`,
    `("Readme", "read") == true` (substring unchanged), `("x", "") == true` (empty matches all),
    case-insensitivity. RED against the current substring-only code for the star cases (e.g. `"*.md"` currently
    fails as a literal substring).
  - **Depends:** T-2.5 (FileBrowser file serialization). **Model why:** pure logic + tests with an explicit
    reuse decision.
  - **Accept:** wildcard queries filter correctly in the live dialog; plain queries unchanged; suite green at 394.

- [ ] **T-4.11 — FileDialog: multi-select shows stacked icon + count, not a single-file preview** · `FileDialog-3` · **sonnet**
  - **Confidence:** VERIFIED — the preview pane is single-entry by construction: `BuildPreviewPane`
    (`FileBrowserView.cs:598-641`; fields `:40-47`), `UpdatePreview(FileEntry?)` (`:643-702`); `OnSelect`
    (`:1030-1051`) calls `UpdatePreview(entry)` with the single ANCHOR entry at `:1033` BEFORE the multi-select
    branch (`:1040-1047`, which only rewrites the name box) — so multi-select today previews the last-clicked
    file. Selection source of truth: `_list.SelectedIndices` / `SelectedEntriesForResolve()` (`:1060-1061`).
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`.
  - **Approach:** in `OnSelect`, when the resolved multi-selection count > 1, switch the preview to a
    multi-state: hide `_previewImage`, show a STACKED file glyph — a small private control painting 2–3
    offset copies of the file icon (back copies dimmed/offset by ~4px, front full — pure `IDrawingContext`
    ellipse/rect/icon ops, no new public API), `_pvName = "N files selected"`, `_pvType`/`_pvDate` cleared,
    `_pvSize` = the summed size of the selected files (cheap — sizes are already on `FileEntry`).
    Single selection and the placeholder row (`IsPlaceholder` exclusion — the T-6.19 rule: placeholder never
    counted) keep today's path byte-identical. Expose the preview state via a test seam
    (`PreviewStateForTest`) beside the existing seams.
  - **Demo:** `Demos/FileDialogDemos.cs` — the multi-open trigger (`:127-130`): copy notes the stacked-icon
    count preview.
  - **Tests (failing first):** select 3 entries via the existing selection seams → preview state == multi,
    name text == "3 files selected", summed size (RED today: single-entry state); placeholder excluded from the
    count; back to 1 → single state restored.
  - **MANUAL-VERIFY (Appendix B):** live dialog — Ctrl-click several files: stacked icon + count render;
    preview image never flashes.
  - **Depends:** T-4.10 (same file). **Model why:** bounded view-state addition with named seams and the
    placeholder rule to honour.
  - **Accept:** multi-select preview shows stacked glyph + count + total size; single-select unchanged; suite
    green at 394.

---
## Phase 5 — Verification and hand-over

- [ ] **T-5.1 — Draml/Builder/schema parity sweep + docs sync** · closes all registration riders · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Draml/DramlRegistry.cs` (+ TierC), `src/Darkraise.Win32UI.Generators/DruiSchema.xsd`,
    `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs`, `src/Darkraise.Win32UI/Builder/View.cs`,
    `docs/win32ui/design/controls-catalog.md`, `docs/win32ui/known-limitations.md`,
    `docs/win32ui/implementation-notes.md`.
  - **Approach:** audit every new public surface from Phases 1–4 against the trio + View factories. Expected
    additions to check: `TextBox.Select` (method — parity vacuous, verify), `Label` vertical alignment (T-3.6 —
    trio), `Field.LabelTextAlign` + `LabelTextAlign` enum + xsd simpleType (T-4.9), any Badge `ZIndex`
    (T-3.3 Branch A only). Run the predecessor T-7.1 workflow: read-only audit → serialized fixer →
    `falsePositivesRuledOut` list REQUIRED (runtime-DRAML-only controls must not be promoted — the
    AvatarGroup-class trap; `DramlEmitSchemaParityTests` + `DruiSchemaParityTests` are the oracle). Docs sync:
    known-limitations gains the DWM coarse-radius mapping (T-3.11) and the menu-only Copy/Cut fallback removal
    (T-4.3); implementation-notes records any sanctioned break (none expected — flag loudly if one appears).
  - **Depends:** all of Phases 1–4. **Model why:** checklist audit with hard parity tests as the oracle.
  - **Accept:** both parity suites green; docs list the true surface; no undisclosed API changes.

- [ ] **T-5.2 — Final verification pass + consolidated MANUAL-VERIFY hand-over** · plan close-out · **opus**
  - **Approach:** full-solution `dotnet build "Darkraise Framework.slnx" -m:1 -t:Rebuild` — 0 errors, EXACTLY
    394 warnings; `dotnet test … --no-build` — full suite green (expect > 9,115; record the new count);
    NativeAOT publish of `samples/Darkraise.Win32UIDemo` still produces a single self-contained native exe that
    launches (PATH note from the predecessor: `vswhere.exe` needs
    `/c/Program Files (x86)/Microsoft Visual Studio/Installer` prepended under Git Bash); Appendix A coverage
    matrix re-verified — every backlog ID maps to a completed task; `dotnet build-server shutdown` + zero
    orphaned hosts. **Then produce the consolidated MANUAL-VERIFY checklist:** collect every Appendix-B entry
    (updated with anything execution added), verify each names its demo page, exact repro steps, and expected
    result, and hand the checklist to the user EXPLICITLY as the still-open manual half — the plan does NOT
    claim those behaviours verified. The predecessor closed with this half silently deferred by user ruling;
    this plan closes by DELIVERING the list.
  - **Depends:** everything. **Model why:** judgment on residual failures and an honest close-out report.
  - **Accept:** automated Done criteria hold; Appendix B delivered as an explicit user-facing checklist; the
    ledger records any deliberately-unrun item.

---

## Model summary and critical path

| Model | Tasks | Share | Typical work |
|---|---|---|---|
| haiku | 3 | 8% | Pulse demo swap, popover demo copy, Paste regression pin |
| sonnet | 18 | 46% | single-control paint/logic fixes with enumerated call sites, probes with scripted steps |
| opus | 15 | 38% | repro-gated fixes, renderer/layout lock-step work, native metrics, inline-editor consumers |
| fable | 3 | 8% | inline-editor painted-path migration; popover capture arbitration; popover keyboard routing |
| **Total** | **39** | | one focused commit per task (Phase 0 commits findings only) |

**Critical path:** T-0.1 → T-1.3 → T-1.4 → T-1.5 → T-4.1/T-4.2 (popover spine) and
T-1.2 → T-2.1 → T-2.2 → T-2.3, with T-2.4/T-2.5 fanning off T-1.2 (inline-editor spine). T-1.1 and the Phase-3
paint tasks are the parallel filler around those spines (subject to the demo-file serialization rules).

---

## Already implemented / misconception flags — do NOT re-implement

The user explicitly wants pushback where the backlog assumes a gap that does not exist:

| Backlog item | Reality (verified this session) | Remaining work |
|---|---|---|
| CodeDisplay-3 (Paste disabled on empty clipboard) | Already shipped — `CodeDisplay.Input.cs:477/:480` gates Paste on clipboard text | T-4.4 regression pin only; report as already implemented |
| Badge-1 (z-order) | `PaintOnTop = true` already ships in the Badge ctor (`Badge.cs:93-100`, predecessor T-3.15) — sibling-scoped only | T-0.4 finds the arrangement it cannot handle; T-3.3 fixes that gap, not the shipped part |
| Slider-3 (vertical label thinning) | Interior-label thinning already exists (`Slider.cs:921-962`) with Min/Max always shown | T-3.9 strengthens (milestone snap + real line height), does not build from scratch |
| Field-1 (label alignment) | `Field.LabelAlign` exists but is the VERTICAL axis (`LabelAlign.cs:3-15`) | T-4.9 adds the missing HORIZONTAL axis as a new enum — do not overload `LabelAlign` |
| DataGrid-1b (NumberInput editor) | The composite host path already hosts a real `NumberInput` (`DataGrid.Editing.cs:433-458`); only the HOST chrome/height was wrong | T-1.2 fixes the host; T-2.2 verifies + demos |
| WindowDialog-1 (grow to fit) | The grow-then-scroll policy already exists and is doc-correct (`WindowDialog.cs:493-501`, `modals.md:334-335`) | T-4.6 fixes the client-vs-outer height loss, not the policy |
| ButtonGroup-1 (separators) | The absence is a documented, demo-annotated decision (`actions.md:125-127`, `ButtonsDemos.cs:604-606`) | T-3.1 reverses it per the user's ruling, with the doc amendment |
| Animation-1 (Pulse broken) | The CONTROL is fine — the demo deliberately hosts a solid Card (`MediaDemos.cs:2003/:2114-2123`, predecessor T-3.12 brief) | T-3.4 demo-only fix |

---

## Risks

- **The popover seam is the top technical risk.** T-1.4/T-1.5 change capture and key routing under EVERY
  popover consumer (ComboBox, MultiSelect, DatePicker, DataGrid editors, ThemeSwitcher, tooltips). Their
  Branch-A designs extract pure policy functions precisely so regressions are pinnable; the live behaviours
  remain MANUAL-VERIFY. Do not batch them — one commit each, full suite between.
- **Painted-path caret/IME is unverifiable headless.** T-1.2's known risk (design §2.2): the hidden-EDIT
  caret/IME positioning under a slot-hosted TextBox. It is FIRST verified live at T-2.1 (grid), and every
  consumer task carries its own Appendix-B entries. If live caret placement is wrong, the fallback is
  repositioning the hidden EDIT to track the slot rect — budget for one fix round.
- **Four disproven-premise classes from the predecessor.** Every TRACED cause here carries an in-task
  falsification step or a Phase 0 gate; if ANY Phase 0 verdict is DISPROVEN, the dependent task's Branch B is
  the contract — do not improvise a third path without writing it to the ledger first.
- **Known test breakers, by name:** SliderTests dot pins `:543/:561/:589/:634/:688/:726` (T-3.7) and reserve
  pins `:807/:819/:831/:843` (T-3.8); AlertDialogTests `:257/:283` + BadgeContent pins (T-3.5);
  InlineEditorHostTests `:38/:51/:63/:73/:85` (T-1.2); DataGridCellEditingTests `:385/:411` (T-2.1);
  TreeViewRenameTests `:140/:175` (T-2.4); combo-face op pins (T-4.7); FrameSchedulerTests `:127/:152` only if
  T-4.5's watchdog moves them. Budget a full suite run per task, not per phase.
- **Demo-file contention:** `DataDemos.cs` (T-2.1/2.2/2.3/2.4, T-4.7/4.8), `RangeDemos.cs` (T-3.7/3.8/3.9,
  T-4.1), `ModalDemos.cs` (T-3.5, T-3.12), `ButtonsDemos.cs` (T-3.1, T-3.2), `SelectionDemos.cs` (T-1.3,
  T-3.10) — serialize per file; the sequencing section is the schedule.
- **`RecordingDrawingContext` blind spots, named:** its `MeasureText` never throws and returns
  height == fontSize (`RecordingDrawingContext.cs:286-293`) — the T-1.1 crash and the T-3.8 clip cannot
  reproduce on it (tests target `DWriteTextMeasurer` / custom fakes instead); it overrides the rounded-rect
  overload, so T-3.2 pins the interface DEFAULT method through a minimal non-overriding fake.
- **Warning discipline:** the 394 baseline is exact; XML-doc every new public member (missing docs are the
  most common drift source — `GenerateDocumentationFile` is on).

---
## Appendix A — Backlog coverage matrix (all 28 numbered items / 31 discrete changes)

> Global rule stated by the user, carried on every task: *"Any change for the issues below that modifies,
> adjusts or adds to a control's functionality MUST add a corresponding showcase to the demo page accordingly."*

DataGrid item 1's sub-bullets split into four IDs (1a TextBox render, 1b NumberInput render, 1c rounded border,
1d caret-to-end) — 28 numbered items become 31 rows. Split/merge judgments are recorded under the table.

| ID | Backlog item (condensed) | Task(s) |
|---|---|---|
| AlertDialog-1 | Left badge on the same row as text content | T-3.5 |
| Animation-1 | Pulse demo shows a square instead of an icon | T-3.4 (demo-only — control verified fine) |
| Badge-1 | Overlay badge overlapped by neighbour; fix via z-order, NOT ReservedOverlaySpace | T-0.4 + T-3.3 |
| ButtonGroup-1 | No separator in Primary/Destructive/Warning variants | T-3.1 |
| ButtonGroup-2 | Outlined variant border looks 2px and blurry | T-3.2 |
| CascadeSelect-1 | Dropdown items shrink/stretch (height zoom) navigating parent⇄child | T-0.1 + T-1.3 |
| CodeDisplay-1 | In-popover: Ctrl+C dead; context menu inert, undismissable, over other windows | T-0.1 + T-1.4 + T-1.5 + T-4.2 |
| CodeDisplay-2 | Copy menu item disabled when no selection | T-4.3 (+ Cut, same defect class) |
| CodeDisplay-3 | Paste menu item disabled when clipboard empty | T-4.4 (ALREADY IMPLEMENTED — pin only) |
| ColorPicker-1 | Popover slider drags not smooth | T-0.1 + T-4.1 |
| DataGrid-1a | Textbox editor renders as the full built-in control in the cell | T-1.2 + T-2.1 |
| DataGrid-1b | NumberInput editor renders as the full built-in control in the cell | T-1.2 + T-2.1 + T-2.2 |
| DataGrid-1c | Non-rounded border around the inline editor | T-1.2 + T-2.1 |
| DataGrid-1d | Caret moves to end of text on entering edit mode | T-2.3 |
| DataGrid-2 | Dropdown cell face needs top/bottom spacing | T-4.7 |
| DataGrid-3 | Single click opens an editable dropdown cell | T-4.8 |
| Field-1 | Horizontal orientation: label align left/center/right | T-4.9 |
| FileDialog-1 | New-folder editor must be the built-in TextBox | T-1.2 + T-2.5 |
| FileDialog-2 | Search by wildcard | T-4.10 |
| FileDialog-3 | Multi-file selection: stacked icon + count instead of preview | T-4.11 |
| ListBox-1 | Hosted custom item content needs density-aware padding | T-3.10 |
| ThemeSettings-1 | Popover does not respect the Radius setting | T-3.11 |
| Sheet-1 | Drag handle hover effect + pointer/hand cursor | T-3.12 |
| Slider-1 | Suppress the first and last step dots | T-3.7 |
| Slider-2 | Horizontal tick labels clipped at the bottom | T-3.8 |
| Slider-3 | Vertical: full ticks, milestone-only labels when tight | T-3.9 |
| Textbox-1 | Resize crash at Direct2DDrawingContext.cs:551 | T-1.1 |
| Textbox-2 | Affix not vertically centred | T-3.6 |
| Toast-1 | Stacked toasts do not auto-close | T-0.2 + T-4.5 |
| Treeview-1 | Rename editor still not the built-in TextBox | T-1.2 + T-2.4 |
| WindowDialog-1 | Text-only dialog clips and scrolls; must grow to fit up to max height | T-0.3 + T-4.6 |

**Split/merge judgments:**
- **DataGrid-1a/1b/1c merge into T-2.1's host consumption** because all three are consequences of ONE host
  defect (square chrome + `CellSm` clamp on `InlineEditorHost`) fixed once in T-1.2; T-2.2 exists so the
  NumberInput half gets its own reviewer gate and demo instead of riding T-2.1's report.
- **CodeDisplay-1 splits across four tasks** because it is two independent mechanisms (capture arbitration
  T-1.4; keyboard routing T-1.5) plus a Phase-0 confirmation and a demo close-out — one task could not be
  reviewed meaningfully.
- **T-4.3 also fixes Cut enablement** (not in the backlog, same hardcoded-`true` defect class at
  `CodeDisplay.Input.cs:478`) — disclosed there, zero extra scope.
- Foundational tasks appearing in no row beyond their consumers: none — every task serves a matrixed ID except
  T-5.1/T-5.2 (verification) and the Phase-0 findings tasks, which are matrixed with their consumers.

---

## Appendix B — Consolidated MANUAL-VERIFY checklist (delivered to the user at T-5.2)

Every behaviour below is HWND-only (clipboard, native menus, popup z-order, drag smoothness, caret, IME, DWM
compositing, live cursors) — the headless suite cannot observe it. Each entry: demo location → steps → expected.
Execution adds entries as tasks discover them; T-5.2 delivers the final list. Run everything in BOTH themes.

> **★★ WARNING — every item below was written at PLANNING time, before any task ran, and is UNVERIFIED
> until re-walked.** `git blame` traces this whole appendix to `eaad2c186`, the single commit that authored
> the plan document. These are the plan's GUESSES at what the checks would be, not transcriptions of what
> tasks actually confirmed. **Item 9 was provably wrong** and stood uncorrected through T-1.4, T-1.5 and
> T-4.2 (fixed 2026-07-28). Three further steps elsewhere in this plan were caught pointing at demo sections
> that had since changed — accurate when authored, stale when read. The recorded root cause, in the words of
> the task that hit it: *"I verified the CLAIM against source and never verified the STEP."*
>
> **So T-5.2 must NOT assemble the final list by concatenation.** Every item must be re-walked END TO END
> against the CURRENT demo source: the page exists, the section heading still reads as quoted, the control is
> configured the way the step assumes, and the observable the step names is what the shipped build actually
> produces. Anything that cannot be followed must be rewritten or dropped, not passed to the user.

> **★ SUPERSEDED 2026-07-29 by T-5.2.** The list below is kept only as the historical record of what the plan
> GUESSED the checks would be. **The list actually delivered to the user is in
> `.superpowers/sdd/2026-07-27-win32ui-controls-backlog-2-plan/task-T-5.2-report.md`.** T-5.2 re-walked all 23
> items against current demo source and found: every two-level navigation path below is WRONG (the sidebar has
> exactly three groups — Components, Layout, Keyboard — and names like "Range" or "Modals" are source-file
> names, never sidebar groups); item 2's IME clause names framework behaviour that does not exist; item 7's row
> counts are 2-vs-9 mid-screen, not 2-vs-7; item 10's named ColorPicker has NO alpha slider; and item 22's
> tall-height affix variants do not exist. Item 10 was removed entirely — T-4.1 was deferred, so it describes a
> fix that was never made. Six checks were ADDED for backlog IDs this appendix never covered. **Do not hand any
> line below to a user.**

1. **TextBox resize crash (T-1.1):** TextBox demo page → collapse the DockPane, then resize the window very
   narrow → no exception; squeezed boxes render degenerate but alive.
2. **Inline editor caret + IME (T-1.2/T-2.1):** DataGrid demo → double-click a text cell → caret blinks at the
   click position; type with an IME (if available) — composition window sits at the caret; double-click selects
   a word; click-away commits.
3. **DataGrid caret-to-end (T-2.3):** double-click a text cell → the caret is at the END of the existing text.
4. **NumberInput cell editor (T-2.2):** Number cell → stepper hidden, Up/Down arrows step, out-of-range entry
   commits clamped.
5. **TreeView rename (T-2.4):** Data → TreeView demo → F2 on a node → rounded editor over the label, text
   preselected, Enter commits, Esc cancels, click-away commits.
6. **FileDialog new folder (T-2.5):** File dialogs demo → open dialog → New folder → rounded in-row editor;
   Enter commits the NAME (dialog stays open); Esc cancels (dialog stays open); maximize mid-edit dismisses the
   edit cleanly; close the dialog mid-edit via the title-bar X — no crash, no leak warnings.
7. **CascadeSelect drill stability (T-1.3):** Selection → CascadeSelect → drill between the 2-row and 7-row
   levels, mid-screen AND near the bottom edge (Top-flipped) → row heights constant, no vertical zoom, settle
   clean.
8. **CodeDisplay popover clipboard (T-1.5):** Components page → a "view code" button → in the popover, select
   text → Ctrl+C → paste into Notepad: the selection arrived. Ctrl+A/Ctrl+F also reach the editor. Esc still
   closes the popover when the editor does not consume it.
9. **CodeDisplay popover context menu (T-1.4):** same popover → right-click → items highlight and execute;
   Esc dismisses; open it twice in a row; check no topmost orphan window floats over other applications
   afterwards. **Then, with the menu open, click somewhere outside BOTH the menu and the popover. This takes
   TWO clicks and that is correct:** the first is swallowed by the menu and only closes the menu (the
   swallow-the-dismiss-click rule in `overlays.md`), and the second closes the popover. **The second click is
   the capture-handback path — before the fix this is where the popover would have gone deaf.**
   *(Corrected 2026-07-28 in T-4.2. The original wording said click-away "dismisses the MENU only (popover
   survives)", which T-1.4's review disproved. Every Appendix B item predates execution — see the note at the
   head of this appendix.)*
10. **ColorPicker popover drag (T-4.1):** Range → ColorPicker → "Brand color (popover)" → drag the hue and
    alpha sliders FAST → indicator tracks as smoothly as the "Embedded" section below it.
11. **Badge overlay z-order (T-3.3):** Status → Badge → the new tight-row arrangement → the overlay badge
    paints ABOVE the neighbouring control.
12. **ButtonGroup outlined crispness (T-3.2):** Buttons → ButtonGroup → Outline variant at 100% scaling → the
    border reads as a single crisp 1px everywhere, including segment seams.
13. **ButtonGroup filled separators (T-3.1):** Primary/Destructive/Warning groups show 1px separators; hover
    and pressed fills stop at them; the disabled middle segment's dividers dim.
14. **Slider label descenders (T-3.8):** Range → Slider → Ruler section → labels render full glyphs, nothing
    shaved at the bottom; vertical tight slider (T-3.9) shows all ticks, milestone labels only, no overlap.
15. **Sheet drag-handle cursor (T-3.12):** Modals → Sheet → "Drag to dismiss" → hovering the pill brightens it
    AND the cursor becomes the hand; dragging keeps the strongest fill.
16. **Popup and window corner radius (T-3.11 popups + T-3.13 app window frame, Windows 11):** open the
    ThemeSettings popover → set Radius = Sharp → reopened popovers and context menus have square corners;
    Subtle → small rounding; Rounded/Pill → round. **Also glance at the main application window itself while
    Sharp is set: its own DWM frame now squares off too** (T-3.13) — it no longer stays rounded while the
    popups go square, closing the inconsistency T-3.11 introduced. Change Radius back to Rounded and confirm
    the app window's frame re-rounds live, without needing to reopen or resize it.
17. **Toast stacked auto-close (T-4.5):** Feedback → Toast → "Sonner stack (opt-in)" → fire 5 stacked toasts.
    Run all three: (i) leave the deck alone for the full 12–20s → every toast auto-closes; (ii) hover a card with
    rich content, exit with the pointer's last hover target being an embedded child (e.g. an Undo button), then
    leave entirely → the remaining toasts still auto-close; (iii) hover a card, click its close X so the hovered
    card is disposed under the pointer, then move out without crossing another card → the remaining toasts still
    auto-close. **Do NOT test "slide across a card onto its close button"** — the close X is painted by the card,
    not a child control, so that path cannot latch and proves nothing.
18. **WindowDialog short content (T-4.6):** WindowDialog demo → every single-line trigger → no scrollbar, no
    clipped descenders; repeat at a second DPI scale if available; very long body still caps and scrolls.
19. **AlertDialog left badge row (T-3.5):** Modals → AlertDialog → badge-content showcases → Left alignment
    renders badge and text side by side on one row; Center stacks as before.
20. **FileDialog multi-select preview (T-4.11):** open-files (multi) trigger → Ctrl-click several files →
    stacked icon + "N files selected" + total size; no image flash.
21. **FileDialog wildcard search (T-4.10):** type `*.md` in the search box → only matching entries; `?`
    single-char patterns work; plain text still substring-matches.
22. **Affix centring (T-3.6):** TextInput → affix sections → prefix/suffix text sits on the input text's
    centre line, including the tall-height variants.
23. **Both-themes sweep (T-5.2):** every demo page touched by this plan, Light and Dark — no unreadable text,
    no unpainted chrome.

---

## Execution ledger

`.superpowers/sdd/progress-2026-07-27-controls-backlog-2.md` — created at execution start with the SDD loop
(fresh implementer → controller verify: touched-project `-t:Rebuild` vs 394 + `--no-build` suite + Draml parity →
fresh independent reviewer on a DIFFERENT model → fix loop). Phase 0 verdicts land in
`.superpowers/sdd/premise-verification-2026-07-27.md` and are summarized in the ledger before any dependent task
dispatches.






