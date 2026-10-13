# Win32UI Responsive Layout — Container Queries

**Date:** 2026-08-27
**Status:** Implemented and merged to master through plan `2026-08-27-win32ui-responsive-layout.md` (status line corrected 2026-10-13; it previously read "awaiting owner review")
**Scope:** `Darkraise.Win32UI.Controls.Control`, `ContainerControl`, `Panel`, the `Controls/LayoutPrimitives/*` containers, `ScrollViewer`, `AppShell`, `Window`, and the corresponding `Builder/*` classes. Adds a new `Darkraise.Win32UI.Layout.Responsive` namespace and a new demo page in `samples/Darkraise.Win32UIDemo`. Markup (`.drui` / `.draml`) support is explicitly out of scope and deferred to a follow-up specification.

## 1. Purpose

Win32UI layouts are authored at a single size. A `Grid` declared with four columns renders four columns whether it sits in a 1920-pixel main area or a 300-pixel sidebar, and a pane that should disappear at narrow widths must be hidden by hand. The one responsive behaviour in the framework today is written by hand: `FileBrowserView` overrides `PerformLayout`, sets its preview pane's `Visible` from `Width >= 640`, then calls `base.PerformLayout()` (`Dialogs/FileBrowserView.cs:1442-1447`).

This design generalises that pattern into a declarative layer with web semantics, so that a control's layout adapts to the width of the box that contains it.

The goal is parity with CSS container queries, not with CSS viewport media queries. A control's rules resolve against its containing box, so a four-column grid inside a narrow sidebar collapses while an identically-declared grid in a wide main area does not, both at the same time, in the same frame.

Success criteria:

- Declared rules resolve identically on the HWND-backed path and the retained visual-node path.
- Resolution converges within a bounded number of layout passes and never oscillates.
- Resolution is a no-op comparison when the resolved breakpoint bucket has not changed.
- A rule that is declared but can never resolve is reported, never silently ignored.
- No reflection anywhere in the resolution path; the framework is `IsAotCompatible`.
- The whole subsystem is testable headless, without a live HWND.

## 2. Findings and constraints

These were established by reading the layout stack and are the constraints the design is built on. Each is cited because several of them contradict the obvious implementation.

1. **`Control.Measure` is the universal measure chokepoint but cannot host resolution.** It is non-virtual and its own doc comment states that every layout path calls it rather than `MeasureOverride` (`Controls/Control.cs:1424-1431`). It is nonetheless unusable as the hook, because every layout manager skips invisible children *before* calling it — `FlowLayout.cs:43, 80, 113, 150`, and the equivalent guards in `StackLayout`, `DockLayout`, `GridLayout`, and `ContainerControl.MeasureOverride`. A control hidden at a narrow width would never be measured again and could therefore never reappear when its container widened. Since hiding is the single most important responsive behaviour, this rules the hook out.

2. **Resolution must therefore be parent-driven**, which also matches CSS: an `@container` query resolves against the nearest *ancestor* container, never against the element itself.

3. **A hook placed in `PerformLayout` reaches both layout paths; a hook in `OnResize` does not.** `OnResize` is invoked from exactly one place, the `WM_SIZE` handler (`Control.cs:1040-1046`, sole call site at 1044). The retained visual-node branch of `ArrangeOverride` calls `PerformLayout` directly with no `WM_SIZE` (`Control.cs:1472-1489`), so a visual node never receives `OnResize` at all.

4. **Most containers need no wiring; a few need it, and the ones that need it most are not containers.** `Stack`, `Inline`, `Box`, `Center`, `WrapPanel`, `DockPanel`, `GridPanel`, and `UniformGrid` are all `Panel` subclasses that do not override `PerformLayout`, so a hook in `Panel` covers them. `Grid` (`Controls/LayoutPrimitives/Grid.cs:153`), `ScrollViewer` (`Controls/ScrollViewer.cs:582`), and `AppShell` (which derives from `ContainerControl`, not `Panel`) do override it and need explicit wiring. Thirty-two files override `PerformLayout` in total.

5. **Common wrappers override `PerformLayout` without calling base.** `Card` (`Controls/Card.cs:98`), `Border`, `Drawer`, `ModalDialog`, `TabControl`, `Resizable`, `Transition`, and `Toast` all do. A design that resolves only the direct children of covered containers would therefore leave a grid inside a `Card` permanently unresolved, with no error. This is the single most dangerous failure mode in the feature and dictates the recursion rule in §5.2.

6. **Authored size bookkeeping cannot serve as the responsive baseline.** The `Width` setter records `_authoredWidth` and `_explicitWidth` unconditionally, above its early return, by design (`Control.cs:229-254`). The responsive engine writing `Width` through that setter would therefore overwrite the very baseline it needs to restore. `AuthoredWidth` is also `protected` and documented as meaningful only when `HasExplicitWidth`.

7. **`Margin` and `Padding` are bare auto-properties** with no invalidation and no relayout (`Control.cs:343-344`). They are trivially baseline-able. They also mean that a responsive `Margin` change alone will not schedule a layout pass, so the engine must apply them inside a pass rather than expecting them to trigger one.

8. **Two distinct re-entrancy mechanisms exist, and they are not the same one.** `Visible` calls `RequestHostLayout` (`Control.cs:1514`), which synchronously runs the host's `PerformLayout` — re-entering the host's layout mid-pass. `Width` and `Height` instead call `UpdateBounds`, which on the HWND path calls `MoveWindow`, which synchronously sends `WM_SIZE` to that child. `FileBrowserView` avoids looping today only because the `Visible` setter early-returns on an unchanged value, so the nested pass no-ops. A generalised engine cannot rely on that accident.

9. **A horizontal `StackLayout` always offers unbounded main-axis width** (`Layout/StackLayout.cs:49-52`), as do the hug-measure paths guarded explicitly in `FlowLayout.cs:67, 137`. Measure-time resolution against an unbounded offer would snap every rule to the widest bucket.

10. **`ScrollViewer` measures its children twice** — once at viewport width, then again at viewport width minus the scrollbar strip when it reserves the lane (`Controls/ScrollViewer.cs:582` onward). A breakpoint that falls inside that strip-width window would flip state between the two passes.

11. **Units are inconsistent on the HWND path, exactly where this feature hooks.** `ContainerControl.PerformLayout` converts `GetClientRect`'s physical pixels to logical units with an explicit comment (`Controls/ContainerControl.cs:342-345`). `Panel.PerformLayout` (`Controls/Panel.cs:237-238`) and `Grid.PerformLayout` (`Grid.cs:166-167`) do not — they use the raw physical width. `HandleResize` likewise writes the physical `WM_SIZE` client size straight into `_width`/`_height` (`Control.cs:1040-1046`). This is a pre-existing defect, largely masked because nearly everything is a visual node beneath a `Window` whose path converts; it becomes load-bearing the moment breakpoints are compared against those widths.

12. **`Grid.Responsive` already exists as a no-op** marked `[Obsolete]`, whose remarks say it awaits exactly this hook (`Grid.cs:13-19, 79-81`), with a builder passthrough at `Builder/LayoutPrimitiveBuilders.cs:189-192` and no other usages.

## 3. Chosen architecture

Resolution is **parent-driven, push-based, and computed once per layout pass**. Each container that participates as a query subject resolves the responsive rules of the subtree beneath it against its own content width, before it measures or arranges anything.

Rejected alternatives:

- **Hook `Control.Measure`.** Rejected by finding 1: invisible children are never measured, so hiding would be irreversible.
- **Introduce a `ResponsivelyHidden` state separate from `Visible`.** This would rescue the `Measure` hook, but every layout manager, the hit-test engine, and the renderer would each need to honour a second visibility concept. Strictly more invasive than the parent-driven hook, for no gain.
- **Resolve inside the layout managers rather than the containers.** `ILayoutManager` receives the child list and the bounds, so it could resolve. But layout managers are shared, stateless, and reused across containers; they have no identity to memoise a bucket against, and `Grid` and `ScrollViewer` bypass `ILayoutManager` entirely. Rejected.
- **Viewport media queries against the root window.** Rejected during design: a narrow panel in a wide window would resolve as wide, which is the defect container queries exist to fix.
- **A generic `Responsive<T>` accepted by every builder setter.** Rejected as YAGNI at roughly ninety builder classes; the curated set plus escape hatch in §6 covers the real uses.

## 4. Breakpoint model and cascade

### 4.1 Scale

```csharp
public enum Breakpoint
{
    Base = 0,
    Xs   = 480,
    Sm   = 640,
    Md   = 768,
    Lg   = 1024,
    Xl   = 1280,
    Xxl  = 1536,
}
```

Values are **logical pixels**, matching the layout tree's units (§9.1). The enum's backing values are the thresholds themselves, so an arbitrary threshold is expressible as `(Breakpoint)900` and the builder API also takes a plain `int` overload.

`Bp` is a `using` alias for `Breakpoint`, provided for call-site brevity in the builder examples below. Both names refer to the same type; the alias is a convenience, not a second concept.

`Xs` is not a Tailwind breakpoint; 480 is a common extension and is included because desktop container widths cluster below Tailwind's mobile-first floor more often than web viewports do.

### 4.2 Cascade semantics

Mobile-first, exactly as CSS and Tailwind resolve: a rule declared at breakpoint *B* applies when the query width is **greater than or equal to** *B*. The authored value is the `Base` case — the narrowest one.

The effective value for a property is computed by taking the authored baseline and then applying, in ascending threshold order, every rule whose threshold is less than or equal to the query width. The last such rule wins.

```csharp
View.Grid(cards)
    .Cols(1)              // Base: narrowest
    .ColsAt(Bp.Md, 2)     // from 768 logical px up
    .ColsAt(Bp.Xl, 4);    // from 1280 logical px up
```

Because the baseline participates in every computation, every declarative rule is inherently revertible: narrowing the container recomputes from the baseline and naturally drops the higher rules.

### 4.3 Buckets

The set of thresholds declared anywhere in a container's resolved subtree partitions the width axis into **buckets**. The engine memoises the last bucket it resolved for each query container. When a layout pass computes the same bucket, resolution short-circuits to a comparison and performs no property writes at all. Bucket identity, not raw width, is what drives work.

## 5. Resolution algorithm

### 5.1 Entry points

A container that participates as a query subject calls, at the top of both `MeasureOverride` and `PerformLayout`, before touching any child — subject in the measure case to the bounded-offer condition in §5.4:

```csharp
protected void ResolveResponsive(int contentWidth);
```

`contentWidth` is the container's own content-box width in logical pixels — its arranged width less border inset and effective padding.

Participating containers: `Panel` (which covers `Stack`, `Inline`, `Box`, `Center`, `WrapPanel`, `DockPanel`, `GridPanel`, `UniformGrid` for free), plus explicit wiring in `Grid`, `ScrollViewer`, `AppShell`, and `Window`, plus any control opted in per §5.7.

### 5.2 Recursion through non-participating subtrees

This is the rule that prevents the `Card` failure in finding 5.

`ResolveResponsive` walks the subtree beneath the query container. For each descendant it resolves that descendant's own rules against the **unchanged** `contentWidth` of the query container, and it continues downward through descendants that are *not* themselves participating containers. It stops descending at any participating container, which owns resolution for its own subtree and will run with its own width.

This is precisely CSS's semantics: the query subject is the nearest ancestor *container*, regardless of how many non-container boxes sit in between. A `Grid` inside a `Card` inside a `Panel` resolves against the `Panel`'s content width.

Invisible children are walked and resolved like any other, since restoring them is the entire point.

### 5.3 Containment rule

**A container whose queried axis is content-determined must not be a width-query subject.**

Without this, resolution oscillates. Consider a hug-width parent that measures 450 wide with child B present and 350 without, carrying the rule "hide B at ≥ 400": arrange at 450 hides B, the next measure reports 350 which shows B, which reports 450 again, alternating forever — each flip triggering the next pass through `Visible`'s own `RequestHostLayout`.

CSS solves this with size containment (`container-type: inline-size` establishes containment on the queried axis). This design adopts the same answer. A container resolves width rules only when its width is **externally imposed**: explicitly set (`HasExplicitWidth`), stretched, or filled by its parent. When the container's width is content-determined — the hug case, including any child of a horizontal `StackLayout`, which always offers unbounded main-axis width per finding 9 — resolution is skipped and a debug-build diagnostic is emitted naming the container and the unresolved rules.

Silence here is unacceptable; a rule that cannot resolve must say so.

### 5.4 Measure/arrange reconciliation

`MeasureOverride` resolves only when the offered width is bounded — the unbounded sentinel is the same `int.MaxValue / 2` test the layout managers already use (`FlowLayout.cs:67, 137`). `PerformLayout`'s arranged width is authoritative.

If the bucket resolved during arrange differs from the bucket used during measure, the parent's measure was computed from stale desired sizes. The engine then schedules **exactly one** deferred host relayout via `MessageLoop.BeginInvoke`, capped at one retry per pass, mirroring the existing futile-walk-up guard in `ContainerControl`. Worst case is two passes; oscillation is impossible because the retry is not itself allowed to schedule a retry.

### 5.5 Application: compute, diff, assign

Rules are **not** applied by resetting each property to its baseline and then replaying rules through the public setters. Doing so would fire two `MoveWindow` calls and two `RequestHostLayout` walk-ups per control per pass — on every tick of a window-resize drag — even when nothing changed.

Instead, for each property the engine computes the effective value per §4.2 into a local, compares it against the last-applied effective value it recorded, and assigns through the public setter only on difference. Unchanged properties are never written.

The engine keeps its **own baseline store**, captured when a rule is first declared for that property, because the `Width` setter clobbers `_authoredWidth` (finding 6). Restoring an "auto" width means restoring the recorded `HasExplicitWidth` state, not writing `Width = 0`.

### 5.6 Re-entrancy suppression

A suppression flag is set for the duration of resolution and must cover both mechanisms from finding 8: `RequestHostLayout` walk-ups are swallowed, and HWND `MoveWindow`/`WM_SIZE` churn is suppressed so a child's own resize handler does not re-enter the pass. `Margin` and `Padding` need no suppression (finding 7) but do need the pass to continue to arrange after they change.

### 5.7 Explicit query containers

The fixed participating set in §5.1 is not sufficient, and the gap is not hypothetical. `Resizable` partitions its panels by drag, so a panel's width has no relationship to the width of the page that contains it. Under §5.2 alone, a `Grid` inside a `Resizable` panel would resolve against the enclosing page's content width and would not react when the splitter moved — the visibly wrong answer.

The general rule is: **any container that assigns its children a width not derived from its own inherited content width must be a query subject.** `Resizable` panels, `TabControl` pages, and `Drawer` bodies are all in this class.

Rather than enumerate them and re-open the same gap for every future container, `Control` exposes an opt-in that makes any control a query subject over its own arranged content width:

```csharp
.AsQueryContainer()
```

This is the direct analogue of CSS `container-type: inline-size`, and it carries the same obligation: §5.3's containment rule applies to it, so opting in a hug-width control is a diagnostic, not a silent no-op.

`Resizable` panels opt themselves in by default, since a resizable panel is a query subject in every plausible use. The remainder stay opt-in.

Note the deliberate consequence: cells of a `Grid` are **not** query subjects. A control inside a four-column grid resolves against the grid's full content width, not the cell width — which is exactly what CSS does, since a grid item establishes no containment unless it is declared a container. Authors who want per-cell queries call `.AsQueryContainer()` on the cell content. §11's demo shows both behaviours side by side so the distinction is visible rather than surprising.

## 6. Property surface

### 6.1 Universal, on `Control`

`Visible`, `Width`, `Height`, `Margin`, `Padding`.

### 6.2 Layout, on the primitives

`Grid.Cols`, `Grid.Gap`, `Stack.Orientation` and its spacing, `WrapPanel`/`FlowLayout` spacing, `DockPanel` child docking.

### 6.3 Escape hatch

```csharp
.At(Breakpoint bp, Action<TBuilder> apply)
```

Two constraints, one from per-pass cost and one from the AOT requirement:

- Callbacks fire **only on bucket transitions**, never per pass. Running arbitrary user code on every `WM_SIZE` tick invites callbacks that rebuild children mid-layout, mutating the child list while a layout manager iterates it, with none of the `Visible` setter's idempotence to bound the recursion.
- Revert is the author's responsibility **by construction**, not by reflection. Either the author declares an exhaustive set including `Breakpoint.Base` — the engine replays the single active one on each transition — or the author supplies typed getter/setter delegate pairs for the properties to be restored. No reflection: the framework is `IsAotCompatible`.

## 7. Builder API

```csharp
// universal
sidebar.HideBelow(Bp.Md);
panel.WidthAt(Bp.Lg, 320);
panel.PaddingAt(Bp.Sm, 8);

// layout
View.Grid(cards).Cols(1).ColsAt(Bp.Md, 2).ColsAt(Bp.Xl, 4);
View.Stack(Orientation.Vertical, nav, content).HorizontalAt(Bp.Lg);

// escape hatch
View.Button("Save")
    .At(Bp.Base, b => b.Text("Save"))
    .At(Bp.Lg,   b => b.Text("Save changes"));
```

`HideBelow(bp)` is sugar for a `Visible` cascade with `Base = false` and a rule setting `true` at `bp`.

Rule storage on `Control` must be a **lazily allocated nullable field**, never a default-constructed collection: `Control` is the universal base of roughly ninety control types and every instance in the tree would otherwise pay for it.

## 8. Disposition of `Grid.Responsive`

Removed, along with its builder passthrough (`Builder/LayoutPrimitiveBuilders.cs:189-192`). It has no other usages, so removal is safe. Implicit column dropping is less predictable than an explicit declared cascade, and the explicit form is now available.

## 9. Stage 0 prerequisites

Two pre-existing defects sit directly beneath this feature's hook and must be fixed before it can define its units. They are independently committable and carry their own regression tests.

### 9.1 Physical/logical width inconsistency

`Panel.PerformLayout` (`Panel.cs:237-238`) and `Grid.PerformLayout` (`Grid.cs:166-167`) must convert `GetClientRect`'s physical pixels to logical units the way `ContainerControl.PerformLayout` already does (`ContainerControl.cs:342-345`). Without this, breakpoints on an HWND-hosted `Panel` fire at 1.5× their intended width on a 150% display, and the HWND and visual-node paths disagree.

The specification's units are **logical pixels**, everywhere, with no exceptions.

### 9.2 `ContainerControl.MeasureOverride` reports arranged size as desired size

`ContainerControl.MeasureOverride` short-circuits on `if (Width > 0 && Height > 0)` (`ContainerControl.cs:396-400`), which tests the *arranged* size rather than `HasExplicitWidth`/`HasExplicitHeight`. Once arranged, a bare `ContainerControl` therefore always re-reports its arranged size as its desired size. `Panel` masks this in its own override; `AppShell` inherits the defect and is a participating container in this design.

This matches a known recurring bug shape in this framework — a `MeasureOverride` that reads the raw `Width`/`Height` properties instead of the authored-explicit flags — and the fix should be swept for elsewhere.

## 10. Testing

The retained visual-node path is fully headless-testable: the existing suite drives `ArrangeOverride` and `PerformLayout` directly on visual trees without an HWND. That covers the great majority of this design.

Required coverage:

1. **Cascade** — base only; single rule above and below threshold; multiple rules with last-wins; exact-threshold boundary (≥, not >).
2. **Revert** — widen then narrow restores the baseline exactly, including "auto" width restoring `HasExplicitWidth == false`.
3. **Recursion** — a `Grid` inside a `Card` inside a `Panel` resolves against the `Panel`'s content width. This is the regression test for the worst failure mode.
4. **Nested containers** — an inner participating container overrides the outer subject for its own subtree.
5. **Invisible children resolve** — a hidden child's rules are evaluated every pass and it reappears when the container widens.
6. **Containment** — a hug-width container skips width resolution and emits the diagnostic; a child of a horizontal `StackLayout` likewise.
7. **No oscillation** — the "hide B at ≥ 400 where B is worth 100px" fixture converges and does not alternate.
8. **Bucket memoisation** — a resize within the same bucket performs zero property writes.
9. **`ScrollViewer`** — resolution happens once against viewport width, before both measure passes; a breakpoint falling inside the scrollbar-strip window does not flip.
10. **Re-entrancy** — resolution that changes `Visible` and `Width` does not recurse into the host's layout.
11. **DPI parity** — after Stage 0, the same tree resolves the same buckets on the HWND and visual-node paths; at minimum assert the logical conversion.
12. **Allocation** — a control with no rules allocates no rule storage.

## 11. Demo

A responsive feature that can only be seen by dragging the application window is a feature nobody will exercise. The demo therefore makes container width **directly manipulable inside the page**, which is also the only honest way to show container queries: the window never changes size, and the layout still reflows.

### 11.1 Placement

New file `samples/Darkraise.Win32UIDemo/Demos/ResponsiveDemos.cs`, following the established convention: `internal static class ResponsiveDemos` exposing `public static IEnumerable<Entry> Entries()`, with pages built through `ComponentDemos.Page(title, description, body)` and each section using the `Section(heading, code, items)` overload so every example carries its `</>` source popover.

Registered in `ComponentDemos.All` (`samples/Darkraise.Win32UIDemo/ComponentDemos.cs:28`) as `.. InCategory("Layout", ResponsiveDemos.Entries()),` alongside the existing `LayoutPrimitiveDemos`, `PanelLayoutDemos`, and `BorderDemos` entries, so it groups under the sidebar's Layout section.

One entry, `"Responsive"`, icon `IconKind.MonitorSmartphone` (verified present at `Controls/IconKind.cs`; `Scaling` and `RulerDimensionLine` are alternates).

### 11.2 The width harness

Every section renders inside a shared harness control: a host whose width is user-controlled, marked `.AsQueryContainer()` per §5.7, carrying

- a drag handle (a `Resizable` split, the right panel empty) so width can be swept continuously;
- preset buttons — Xs, Sm, Md, Lg, Xl — that snap the host to each threshold, so a reviewer can hit boundaries exactly rather than hunting for them by hand;
- a live readout badge showing the host's current logical width and the **resolved bucket name**.

The readout is not decoration. It is how a reviewer confirms the cascade resolved to the bucket they expect, and it is the fastest way to spot an off-by-one at a threshold boundary — the `>=` versus `>` case in §4.2.

### 11.3 Sections

1. **Grid columns** — `Cols(1).ColsAt(Md, 2).ColsAt(Xl, 4)`. The canonical case.
2. **Hide and show** — a side pane with `.HideBelow(Bp.Md)`, demonstrating that space genuinely reflows to its sibling rather than merely being painted blank, and that the pane returns when widened. This is the reversibility guarantee made visible.
3. **Orientation flip** — a `Stack` that is vertical at the base and `.HorizontalAt(Bp.Lg)`.
4. **Size and spacing** — `.WidthAt` and `.PaddingAt` on the same control.
5. **Escape hatch** — a button reading "Save" at the base and "Save changes" from `Lg` up, showing `.At` firing on bucket transitions only (§6.3).
6. **Container queries, not window queries** — two structurally identical grids placed side by side in a `Resizable`, one narrow and one wide, resolving to **different column counts at the same instant in the same window**. This is the single most important section in the demo: it is the entire justification for the architecture in §3, and it is not demonstrable any other way.
7. **Query containers** — the §5.7 distinction: a control inside a `Grid` cell resolving against the grid's full content width, next to the same control with `.AsQueryContainer()` resolving against its own. Shows why cells are not implicitly containers.
8. **Containment** — a hug-width container that deliberately does not resolve, displaying the §5.3 diagnostic inline in the page. A documented limitation shown on screen is a limitation; the same limitation discovered at runtime is a bug report.

### 11.4 Constraint

The demo is not a substitute for the tests in §10, and no test may depend on it. Its purpose is reviewability by eye — confirming that the reflow looks right and feels right during a continuous drag, which is precisely what a headless assertion cannot cover.

## 12. Staging

- **Stage 0** — the two prerequisites in §9, with regression tests. Independently committable.
- **Stage 1** — core engine (breakpoint types, rule storage, cascade, baseline store, bucket memoisation, suppression), `Panel` wiring, the §5.2 recursion, the §5.3 containment rule, universal properties, headless tests.
- **Stage 2** — `Grid`, `ScrollViewer`, `AppShell`, and `Window` wiring; the §5.7 `.AsQueryContainer()` opt-in and `Resizable`'s default opt-in; layout properties on the primitives; removal of `Grid.Responsive`.
- **Stage 3** — the `.At` escape hatch with bucket-transition firing and typed revert.
- **Stage 4** — the §11 demo page. Last, because §11.3's sections 5 and 7 depend on Stages 2 and 3 being complete; the harness and sections 1–4 could land earlier if an earlier visual check is wanted.

## 13. Out of scope

- `.drui` / `.draml` markup attributes, generator support, `DruiSchema.xsd` updates, and their diagnostics. Deferred to a follow-up specification; nothing in this design changes to accommodate them later.
- Height-axis queries. Width is what the request covers. Height would need the symmetric containment rule, but content-determined height is the overwhelmingly common case in this framework — most containers hug vertically — so §5.3 would disqualify nearly every container from being a height-query subject. The axis is not worth adding until there is a concrete consumer.
- Animated breakpoint transitions. A breakpoint flip is discrete; arrange is not animated anywhere in the framework, and the design canon holds that nothing slides. A responsive `Visible` flip on a `Transition`-wrapped control bypasses its enter/leave animation, which is the intended behaviour rather than a gap.
- Query subjects other than the containing box — no `Window`-relative opt-in in this revision.
