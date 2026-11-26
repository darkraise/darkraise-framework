# Many-cards render cost: quiet toast dwell, off-view culling, same-size label text

**Execution strategy:** sequential — inline execution
**Depth:** standard — interface

## Decisions

- Flow: "Full dforge flow (Recommended)" — owner, 2026-11-20.
- Scope: "A + B + C (Recommended)": toast dwell without per-frame repaint (A), skip painting children that lie
  wholly outside a clipping ancestor (B), and a label text change requests a host layout only when the label's
  natural size changed (C). Deferred, coalesced layout (D) was offered and not chosen: it changes when bounds
  become valid for every consumer.
- Success: "Measured budget test (Recommended)": framework tests pin each mechanism, then a before/after
  measurement of the darkunel launch lag (time from the last fixture log line to "Server returned 50 tunnel(s)").
- Where: the fix lands in this worktree (`darkraise-framework-darkunel`, branch `darkunel/main`), which darkunel
  builds against through a project reference. Merging to framework master is a separate decision.
- Toast mechanism: "Quiet tick (Recommended)" — owner, 2026-11-26.
- Stop rule: "Return to me (Recommended)" — owner, 2026-11-26: when paint is under half the lag window, the work
  returns to the owner after the measurement and A, before B and C are built.
- Early CI: none
- Approval: "Approve and run unattended" — owner, 2026-11-26.

Finish: merge

Worktree: in-place

## Problem

darkunel shows 50 tunnel cards in a `ScrollViewer`. For about 21 s after launch (21 s between the last fixture
log line and "Server returned 50 tunnel(s)" in each of darkunel's `logs-820-dark.png`, `logs-820-light.png` and
`logs-600-dark.png`, captured 2026-11-20) the UI lags while about 50 connect toasts show. Three
framework behaviours add to it, each confirmed in code:

1. **Toast dwell repaints the window at the frame rate.** `Toast` stays registered with the window's
   `FrameScheduler` for its whole 4 s dwell, only to count elapsed time (`Controls/Toast.cs` `OnFrameTick`).
   `FrameScheduler.Step` calls `Window.InvalidateVisual()` whenever any tickable ticked
   (`Graphics/FrameScheduler.cs` `Step`), so the whole window repaints about every 8 ms while any toast shows.
2. **Every paint walks and draws every card.** `VisualTreeRenderer.RenderNode` skips a child only when it is
   hidden, zero-sized, or an off-viewport `GraphNodeHost`. Clipping trims pixels but every off-screen card still
   issues its full set of draw calls. darkunel's list is `ScrollViewer > StackPanel > TunnelCard`, and neither
   `StackPanel` nor `Card` clips (`Controls/Panel.cs` `ClipsContent` is false by default).
3. **A label text change relayouts the whole window.** `Label.InvalidateAndRelayout` calls `RequestHostLayout()`
   unless the label's width is pinned (`Controls/Label.cs`), which runs `Window.PerformLayout()` synchronously from
   the root.

A fourth cost is outside this design and is what the first task measures against: each toast add and remove, and
each card status change (`TunnelCard.Refresh` sets unpinned status text, overlay visibility and border variant),
runs a synchronous whole-window layout — roughly 400–600 layouts during the launch burst by code reading. None of
A, B or C removes them; only deferred layout (D) would.

## Design

### A. Quiet toast dwell

A new internal interface `IQuietFrameTickable : IFrameTickable` adds `bool LastTickChangedVisuals { get; }`.
`FrameScheduler.Step` still ticks every registered control; a continuous control that implements the interface
and reports `false` after its tick does not count toward the step's `InvalidateVisual()`. Transition ticks and
plain `IFrameTickable` controls count as today.

`Toast` implements it: a tick changes visuals while the enter or leave tween moves `_animProgress` (opacity and
slide); a dwell tick, which only advances `_elapsedMs`, reports `false`. The tick that calls `BeginLeave()`
reports `true` from the next tick on, as the leave tween moves. Suspend, resume, the polled `Duration` and
`TimersPaused` checks, leave and dismissal are unchanged, and so are the tests that pump `OnFrameTick` directly.

The 8 ms timer and `timeBeginPeriod(1)` stay on during a dwell, as today: they cost wake-ups, not paints.

### B. Cull subtrees outside the visible rectangle

`VisualTreeRenderer` carries an optional cull rectangle down the render recursion, in the current node's local
coordinates:
- The render root starts with the window's client rectangle.
- A node whose style clips its children intersects the rectangle with its padding box before rendering children.
- A non-clipping, non-effect node passes the rectangle on to each child, translated by the child's offset.
- Entering effect space — the node is an `IVisualEffect`, or applies a child render transform — drops the
  rectangle for that subtree: nothing under it is culled. This is a known limit: no culling under `Transition`,
  `ModalDialog`, `Drawer` or `Toast`.

A node is skipped — no chrome, content, foreground, focus ring or children — when a rectangle is present, the
node allows culling, and its box inflated by its overscan does not intersect the rectangle. The overscan is
`max(32, outer shadow reach + focus ring reach)` read from the node's current box style, where outer shadow reach
is offset plus blur plus spread on the side it extends. A node that paints further outside its own box than its
overscan must opt out.

The opt-out is `internal virtual bool AllowsPaintCulling` on `Control`, default `true`, overridden to `false` by
controls that settle state while painting (`Chart`, `DataGrid`, `ListBox`, `ImageView`). One internal static
switch turns culling off for the whole renderer, and the renderer counts culled nodes per render for tests.

Culling skips paint only: layout, hit-testing, focus and visibility are untouched. `PaintOverlayLayer` and
`ContainsVisibleTopmostOverlay` are left as they are: a skipped node never registers a pending decoration.

### C. A label asks for layout only when its natural size changes

For a label that does not wrap and has no explicit width, `Label` remembers its natural size: its own measure at
an unbounded offer, through one private helper that `MeasureOverride` also uses (the empty-text branch, the `+2`,
the `fontSize + 4` height floor and the box insets included). The value is recorded only inside
`MeasureOverride` and is null until the first measure. When `Text`, `FontSizeKind`, `FontWeight` or `Mono`
changes, `InvalidateAndRelayout` computes the natural size of the new state; when it equals the remembered one it
invalidates without `RequestHostLayout()`. Every other case keeps today's behaviour. darkunel already pins its
ticking labels, so C is a general framework fix and is not expected to move the darkunel measurement.

## Acceptance

A1. [test, high] Across a toast's dwell, after its enter tween settles, `Window.InvalidateVisualCountForTest` does
not grow from frame-scheduler steps, and the toast still begins leaving once its duration has elapsed.
A2. [test, high] A toast whose deck is hovered mid-dwell does not begin leaving while hovered, and leaves after the
remaining dwell once the hover ends; changing `Duration` mid-dwell takes effect.
A3. [test, high] A scheduler step whose ticks all report no visual change does not invalidate the window; a step
with a transition tick, a plain `IFrameTickable` tick, or a quiet tickable that changed visuals does.
A4. [test, high] Rendering `ScrollViewer > StackPanel > 50 Card` (non-clipping, shadowed cards holding a few
labels and a button), scrolled so that three cards show, records no more Rects + Texts + Shadows + Images +
Gradients through `RecordingDrawingContext` than the same tree holding only those three cards.
A5. [test, neg, high] Still painted: a card partly in view; a card outside the view but within its overscan; a
card under an `IVisualEffect` or a child render transform; a control whose `AllowsPaintCulling` is false; and
every card when the global switch is off.
A6. [test, high] Changing a non-wrapping, unpinned label's text to a string of the same natural size requests no
host layout; changing it to a string of a different size still does.
A7. [test, neg, high] A wrapping label, a pinned label's existing path, empty text versus non-empty text, and a
font size or weight change that alters the natural size still behave as today (layout requested where it was).
A8. [test, high] The framework test suite passes with no new warnings.
A9. [demo, high] In darkunel with the 50-tunnel fixture, the time from the last fixture log line to "Server
returned 50 tunnel(s)" is measured before and after the change: at least five launches per theme per build,
medians compared, with the darkunel commit recorded for both runs; darkunel's width pins stay in both.

## Riskiest assumption

That paint is a large enough share of the launch lag for A and B to move it, rather than the synchronous layouts
described under Problem. Evidence so far is code reading only. unverified — the plan's first task verifies it: it
times `Window.PerformLayout` and render passes between the two log lines on the unchanged framework, and if paint
is under half of that window the work returns to the owner before B and C are built.

## Review rulings

- Fable, spec: A, mechanism — quiet tick recommended; deadline list rulings kept only if the owner picks the deadline list.
- Fable, spec: A1 and A3 observables — A1 asserts `Window.InvalidateVisualCountForTest`; A3 asserts the step's invalidation, not `_running`.
- Fable, spec: B, scope — carry a cull rectangle down the recursion so culling reaches children of non-clipping containers.
- Fable, spec: B, leaf — a control with no visual-node children.
- Fable, spec: B, overscan — `max(32, outer shadow reach + focus ring reach)` from the node's box style.
- Fable, spec: B, effect space — an effect or child render transform drops the rectangle for the subtree; stated as a limit.
- Fable, spec: B, overlay layer — leave `PaintOverlayLayer` and `ContainsVisibleTopmostOverlay` as they are.
- Fable, spec: B, opt-out — `internal virtual bool AllowsPaintCulling` and one internal global switch.
- Fable, spec: C, definition — natural size through the label's own measure helper, not raw `MeasureText`.
- Fable, spec: C, remembered value — recorded only in `MeasureOverride`, null until the first measure.
- Fable, spec: C, condition — `!Wrap && !HasExplicitWidth`, for Text, FontSizeKind, FontWeight and Mono.
- Fable, spec: C, demo — darkunel keeps its pins in both A9 runs; C is judged by A6 and A7.
- Fable, spec: A4 — fixture is darkunel's real shape; draw calls are Rects + Texts + Shadows + Images + Gradients.
- Fable, spec: A9 — five launches per theme per build, medians, tree state recorded.
- Fable, spec: stop rule — time layout against paint first; under half paint returns to the owner (owner chose this, 2026-11-26).

## Critic findings

Folded into Fable's review: 1 Blocker, 1 High, 9 Medium, 4 Nit.
- [Blocker] Parent-only culling never fires for darkunel's list — fixed: B carries a cull rectangle (B, A4, A5).
- [High] The riskiest assumption had no decision rule — fixed: the first task times layout against paint, with a stop rule (Riskiest assumption).
- [Medium] A quiet tick is simpler than a deadline list — adopted (A).
- [Medium] A scheduled dwell would drop the polled Duration and pause checks — moot under the quiet tick; A2 covers Duration.
- [Medium] Hand-rolled test pumps bypass `Step` — moot under the quiet tick.
- [Medium] A fixed 32 px overscan is too small — fixed: overscan from the box style (B).
- [Medium] Controls settle state in paint — fixed: opt-out, global switch, culled-node count (B, A5).
- [Medium] Effect space is permanent; toasts are never culled — stated as a limit (B).
- [Medium] Natural size as raw `MeasureText` differs from the measure — fixed (C).
- [Medium] C has no effect on the darkunel measurement — stated (C, A9).
- [Medium] A9 could pass on noise — fixed (A9).
- [Nit] No single draw-call counter — A4 defines the count.
- [Nit] Timer stop not observable headless — A3 asserts the invalidation instead.
- [Nit] 8 ms wake-ups during dwell — accepted, stated (A).
- [Nit] Adjacent existing bug: a toast moved by `Position` out of a hovered deck never auto-dismisses — out of scope; register row.
