# Host-surface seam design (Task 8.3 Wave 0)

Date: 2026-07-14 · Branch: `feat/win32ui-framework` · Base: `89fdb90`

Wave 0 builds the four seams the three Wave 1 agents consume. This spec records the mechanism
decisions and their evidence so the sweeps apply one pattern instead of inventing three.

Contract source: `docs/win32ui/design-system.md` — §3.1:73-75 (overlay-hover rule), §3.6:169-172
(hover = one visible step up from the host, press = one further step, top-of-ladder press =
`BorderHover` as a fill), §6:263-264 (state matrix).

---

## S1 — Host-surface resolution

### Problem

Hover/press fills are host-relative, but controls hardcode one host's recipe (S-23: "the control
has no host-surface knowledge"). Proof of drift: `Button.cs` (Ghost/Outline/Secondary) hardcodes
the **overlay** recipe (`Surface3` hover / `BorderHover` press) everywhere; `ToggleSwitch.cs`
hardcodes the **base** recipe (`Surface1` hover / `Surface2` press) everywhere. Both are wrong on
every host except the one they guessed.

### Decision: resolve by parent-chain walk, with an explicit override for detached subtrees

**Walk, not opt-in annotation.** The host information already exists in the tree:
`Panel.Surface` (`SurfaceLevel`, Panel.cs:62) is the declaration site and `Card`
(`Surface = Raised`), `FileBrowserView` (`Header`/`Sidebar`), and every surface panel already use
it. An opt-in flag per control is the `Divider.OnOverlay` pattern scaled to 30–40 controls — and
Button-vs-Toggle proves annotation drifts. A resolved walk reads the real host and cannot drift.

**Evidence on the "manually-hosted subtree" risk** (the reason a naive walk was suspect):

- `Popover` attaches its content with a real `Add(Content)` (Popover.cs:486) and detaches on
  teardown (:659). While open — the only time hover/press can happen — the content subtree has an
  intact `Parent` chain ending at the `Popover` control itself. The same holds for `Tooltip`
  (subclass of Popover), `ModalDialog`, and `Drawer`/`Sheet`, which are in-tree
  `ContainerControl`s. **The framework's overlay hosts do not need stamping — they need to
  *provide* their surface**, which they now do (see below).
- The genuinely detached hosts set `OwnerWindow` but never `Parent`: `DataGrid.CellHost.cs:59`,
  `DataGrid.HeaderHost.cs:43`, `TreeView.Hosting.cs:37`, `CodeDisplay.FindBar.cs:121`,
  `DataGrid.Editing.cs:365`, `TreeView.Editing.cs:58`. For these, the seam has an explicit
  stamp — `Control.HostSurfaceOverride` — that the host sets on the hosted control root. Wave 1
  stamps these six sites (they are enumerated here so nothing is missed).
- A dead-end walk (no provider, no override) resolves to `SurfaceLevel.Base`. That is the correct
  default for the detached hosts above too until stamped: DataGrid rows and the code editor
  gutter are base-family surfaces; the pre-seam behavior there was the *overlay* recipe, which
  was the bug.

### API (as landed)

**MenuPopup (Wave 0 review round, I1).** An earlier draft of this spec and `Control.cs` both listed
"Popover/Tooltip/**MenuPopup** (Overlay)" as `ProvidedSurface` overrides while no MenuPopup override
existed — a fabricated mechanism. It is now real, and MenuPopup declares **both** seams:
`ProvidedSurface => Overlay` (what it paints) and `HostSurfaceOverride = Overlay` in its constructor
(what its own rows rest on). Both are needed because MenuPopup is a *self-painting leaf overlay*: it
is a `Control` (not a `ContainerControl`), hosts no child controls — its "children" are `MenuItem`
DATA — and its `Parent` is never set, since the popup is a top-level window. Without the override,
`HostSurface` dead-ends at `Base`, so a Wave 1 sweep of `MenuRendering` to `HoverStepFor(HostSurface)`
would step to `Surface1` on `SurfaceOverlay` (1.035:1, invisible) while `DropdownMenu` (a real
`Popover`) resolved `Overlay` — one shared renderer, two silently different answers. No live bug
today: `MenuRendering.cs:36` still hardcodes `Surface3`, which equals `HoverStepFor(Overlay)`, so the
seam and the hardcode agree.

On `Control` (Controls/Control.cs):

```csharp
// What a control paints for its children to rest on. Only genuine surface painters override:
// Panel (maps its Surface), Window (Base), Popover/Tooltip/MenuPopup (Overlay),
// ModalDialog/Drawer (Raised). NOT keyed on GetPaintedBackground(), which is a back-buffer
// pre-fill fallback that reports SurfaceBase for every ContainerControl.
protected internal virtual SurfaceLevel? ProvidedSurface => null;

// Explicit stamp for subtrees attached outside the tree (Parent unset) or hosts whose painted
// color is outside the token ladder (Panel.BackgroundColor). Declares what this control and its
// descendants rest on. Wins over the walk.
public SurfaceLevel? HostSurfaceOverride { get; set; }

// The resolved host surface — cached, see invalidation below.
public SurfaceLevel HostSurface { get; }
```

Resolution: self `HostSurfaceOverride` first (an explicit consumer statement wins), then walk
`Parent` upward — per ancestor, `ProvidedSurface` (what it paints is directly behind us) before
its `HostSurfaceOverride` (what shows through it when it paints nothing) — else `Base`.

Step helpers (Controls/SurfaceStepping.cs, extension methods on `ThemeTokens`):

```csharp
Color HoverStepFor(this ThemeTokens t, SurfaceLevel host, SurfaceLevel? restFill = null);
Color PressStepFor(this ThemeTokens t, SurfaceLevel host, SurfaceLevel? restFill = null);
```

They are extensions in the `Controls` namespace rather than instance methods on `ThemeTokens`
because `SurfaceLevel` lives in `Controls` — instance methods would invert the Theming←Controls
layering for zero call-site benefit (`Tokens.HoverStepFor(HostSurface)` reads identically).

`restFill` handles controls whose rest state is already a ladder fill (Button Secondary rests at
`Surface1`): the effective rung is `max(host, restFill)` so hover always clears both the host
and the control's own rest fill.

### The ladder mapping (encodes §3.1 + §6 + the :171 top-of-ladder rule)

| Host rung | Levels | Hover | Press |
|---|---|---|---|
| 0 (page) | `None`, `Background`, `Base`, `Header` | `Surface1` | `Surface2` |
| 1 (raised + recessed) | `Raised`, `Surface1`, `Sunken`, `Sidebar` | `Surface2` | `Surface3` |
| 2 (overlay family) | `Overlay`, `Surface2` | `Surface3` | `BorderHover` |
| 3 (top) | `Surface3` | `BorderHover` | `BorderHover` (capped — the ladder has nothing higher) |

Notes:
- `Surface2` as a host rides rung 2 because the DataGrid header paints `Surface2` — a hover wash
  there must clear the header. Under the seam that falls out of the mapping instead of a hardcode.
  **`CheckBoxHoverTests` must be re-hosted, not trusted** (Wave 0 review round, I2): the file
  asserted the Surface2-host recipe (`hover == Surface3`, `hover != Surface2`) against a checkbox
  hosted on *nothing* — the host-blind bug S-23 names — so every conversion path broke at least one
  of its four cases. It has been rewritten to state each case's host explicitly; the base-host hover
  case is deliberately absent (it would pin today's hardcode) and Wave 1 adds it, expecting
  `Surface2`, alongside the CheckBox conversion.
- **`Sunken` / `Sidebar` sit at rung 1, not rung 0 (fixed in the Wave 0 review round — C1).**
  In LIGHT mode these roles are *defined toward* `Surface1`: `SurfaceStyles.DeriveSunken` lerps
  `Background`→`Surface1` at **0.75** and `DeriveSidebar` at **0.40** (SurfaceStyles.cs:41-45), and
  12 of the 14 built-in token sets take that derived path (only Neutral dark/light author the two
  explicitly — and Neutral's authored values simply match what the formula produces: `#EEF0F3` vs
  `Surface1` `#ECEEF2`, a 2/255 delta). So a `Surface1` hover on them is near-invisible **by
  construction, across the whole preset family** — measured 1.008–1.019:1 on `Sunken` and
  1.027–1.051:1 on `Sidebar`, against a 1.047–1.093:1 reference step. This is why the fix is a rung
  change and **not** a palette-hex edit: hex edits cannot hold for derived presets and would be
  re-broken by the next preset added. Dark is unaffected (those hosts step 1.28–1.36:1 from rung 1).
  Live regression this closed: a Ghost/Outline `Button` inside `Box { Variant = Muted }` —
  `LayoutPrimitives/Box.cs:128` maps Muted → `SurfaceLevel.Sunken`, a public API — had no visible
  hover in light mode. `Sidebar` at rung 0 hit `Sidebar.cs:52`, `DockPane.cs:32`,
  `FileBrowserView.cs:342`.
- `Header` stays at rung 0. It measures 1.065–1.121:1 there in **both** modes — above the weakest
  step §3.1 itself sanctions anywhere in the family (light Slate's base hover, 1.047:1) — and rung 1
  would overshoot a chrome strip. Note this is *not* contradicted by Header being only ~76% of its
  own palette's reference step in dark: a per-palette relative bar is the wrong shape, since dark
  Header's absolute step (1.101:1) is larger than sanctioned steps elsewhere (see
  `SurfaceStepVisibilityTests`, which is why its floor is absolute).
- Light mode: `Raised == Overlay` (`SurfaceLadderInvariantTests`), but the mapping stays structural
  (per level, mode-independent) — an overlay host uses `Surface3` in both modes by §3.1. The C1 bug
  was never the mode-independence; it was placing two levels on the wrong rung.

### Caching and invalidation

`HostSurface` caches its resolution against a static topology generation
(`Control.HostSurfaceGeneration`), mirroring the existing `ThemeManager.Generation` /
`_themeGeneration` stamp pattern (Control.cs:69-81). The generation bumps on every event that can
change any control's resolved host:

- **`Control.Parent`'s setter itself** — every reparent, from any call site, bumps at this one
  seam. (The spec originally claimed `ContainerControl.Add`/`Detach`/`DisposeTree` were "the only
  three sites that write `Parent`". That was **false** — `ScrollViewer.cs:838`'s `ScrollbarOverlay`
  constructor is a fourth, found in the Wave 0 review round (I3). Rather than chase call sites and
  leave the invariant one new assignment away from silently breaking, the bump moved into the
  setter, which is what Wave 1 relies on when stamping the detached hosts.)
- `Panel.Surface` and `Panel.BackgroundColor` setters (change what the panel provides),
- `Control.HostSurfaceOverride` setter.

A stale-stamp check is one static int compare per read; re-resolution is a short ancestor walk.
Theme changes do NOT invalidate: the cache stores the *level*, and colors are read live from
`Tokens` at `ComputeBoxStyle`/paint time, so accent/mode/palette switches restyle for free.

### `OnOverlay` reconciliation

`Divider.OnOverlay` (Divider.cs:24), `ThemeSettings.OnOverlay` (:178), and
`ThemeSettingsBuilder.OnOverlay` exist because — per Divider's own doc comment — "Divider has no
ambient signal for its host surface". The seam ends that premise.

**Disposition: the bool-hint becomes a consumer of the seam, in Wave 1, not Wave 0.**
Divider's flag gates a *stroke escalation* (`ForegroundSubtle` vs the §10-failing `Border`), not
a hover step — it is part of the host-blind *sweep*, and Wave 0 converts nothing beyond the two
reference controls. Wave 1 item (assign to the sweep agent): make `Divider` default the
escalation to `HostSurface` rung ≥ 2 (nullable backing field; explicit set still wins), do the
same for `ThemeSettings`, then delete `ThemeSwitcher.cs:37`'s manual `OnOverlay = true` — its
popover-hosted `ThemeSettings` resolves `Overlay` through the `Popover.ProvidedSurface` chain.
The two mechanisms do not contradict in the interim: every overlay-hosted Divider today is
manually annotated, and the seam agrees with every annotation.

### Reference conversions (the Wave 1 copyable pattern)

- `Button` Ghost/Outline: `IsPressed ? Tokens.PressStepFor(HostSurface) : IsHovered ?
  Tokens.HoverStepFor(HostSurface) : Transparent`. Secondary adds `restFill: SurfaceLevel.Surface1`.
  Primary/Destructive/Warning (solid accent) are untouched — §6 keeps them on the `ColorSet` ramp.
  The now-false "Hover washes use Surface3 … so they stay visible on Surface2/SurfaceOverlay
  hosts" workaround comment is replaced.
- `ToggleSwitch` off-track: `IsSwitchPressed ? Tokens.PressStepFor(HostSurface) : _overSwitch ?
  Tokens.HoverStepFor(HostSurface) : Tokens.SurfaceSunken`. On-track (solid accent) untouched.

On a base host both controls paint exactly what ToggleSwitch painted before (S1/S2) — existing
ToggleSwitchTests stay green. On overlay hosts both paint what Button painted before
(S3/BorderHover). The drift is gone; the recipes converge on the host, not on a guess.

---

## S2 — Sticky `IsFocusVisible`

### Root cause (two layers, not one)

1. `InputRouter.HandleMouseDown:168` guards focus with `target != FocusedControl` — clicking the
   already-focused control never reaches `SetFocus` at all.
2. `InputRouter.SetFocus:537` early-returns on `FocusedControl == control` without reconciling
   `IsFocusVisible`.

Either alone keeps a keyboard ring visible after a mouse click on the already-focused control
(§6: "Mouse/pointer focus shows no ring").

### Fix

- `SetFocus` early-return now reconciles: `control.IsFocusVisible = focusVisible` before
  returning. Safe for every caller: the mouse path passes `false` (ring clears — the bug fix);
  keyboard paths (`HandleTabKey`, Esc-dismissal, menubar entry, `ButtonGroup` roving) pass `true`
  (a Tab that lands on the already-focused control re-shows the ring — correct per §6).
- `HandleMouseDown` drops the `target != FocusedControl` condition so the reconcile is reachable;
  the `FocusedControl == focusBefore` guard (OnMouseDown redirected focus, e.g. DataGrid cell
  editors) stays.
- `RadioGroup.SelectByMouse` hand-roll (`IsFocusVisible = false`, :75) deleted; the method now
  calls `SetFocus` *before* `SyncFocusRing` so the reconciled flag propagates to the option's
  indicator ring (the setter alone cannot re-run `SyncFocusRing`).
- `Popover.FocusChild` — **pushback on "delete the hand-roll"**: FocusChild:1191 is not a
  workaround; it is the popover-local *mirror* of `SetFocus:566`'s set path (`FocusChild` never
  calls `SetFocus` — Popover tracks focus outside the router by design). Deleting it would create
  the stale-ring bug for re-attached content. It stays, and FocusChild's early return
  (:1176) gains the same reconcile the router got, so the mirror stays faithful.

### The `InputRouter.cs:402` default-`focusVisible` finding

`PopFocusScope`'s focus-restore calls `SetFocus(restore)` with the default `focusVisible: false`.
Consequence: a keyboard user who opened an overlay (ring on the trigger) and closes it by a
keyboard *commit* (Enter on a menu item) gets focus back on the trigger without the ring.
Esc-dismissal is NOT affected — `HandleEscape:301` restores with `focusVisible: true`.
design-system.md:332 only requires "closing an overlay returns focus to its trigger"; it does not
specify ring restoration, and the correct answer depends on input modality at *close* time, which
the router does not track (restoring the push-time ring state would be wrong for
keyboard-open→mouse-close). **Not clearly in-contract → flagged for Wave 1 Agent 2, not fixed.**
Note `PushFocusScope:377`'s default is unreachable-same-control in practice (a scope with no
focusable never reaches `SetFocus`; see PopFocusScope:399's `IsWithinScope` guard).

---

## S3 — Busy helper hoist

`Button`'s 7.8-prep busy pattern (spinner in-footprint, no resize, input ignored, no disabled
dim) is extracted to `internal sealed class BusySpinner` (Controls/BusySpinner.cs): scheduler
registration (`Start`/`Stop`, idempotent, re-callable from `ArrangeOverride` for the late-attach
case), phase accumulation (`OnFrameTick`, 1 rev/sec), and the centered 16px/2.5px `SpinnerArc`
paint (`Paint`). The owning control keeps its own `IsBusy` property, input suppression, and
`IFrameTickable` forwarding — those are per-control policy; the driver is the shared piece.
Button delegates to it; behavior is unchanged. Wave 1 Agent 3 composes the same driver per
control instead of re-deriving the FrameScheduler dance.

---

## Reported, NOT fixed: light-mode top-of-ladder press collision

Found by the new `SurfaceStepVisibilityTests` press-distinguishability assertion, outside Wave 0's
scope and left for a decision:

**11 of the 12 built-in palettes author light-mode `BorderHover` to the same value as `Surface3`**
(e.g. Slate sets both to `(203,213,225)` — ThemeManager.cs:559/563; only Neutral authors them
apart). §171-172's top-of-ladder press step is "`BorderHover` used as a fill" when hover is already
`Surface3`, so **an overlay-hosted control shows no press feedback in light mode** on those palettes.

- **Pre-existing, not a seam regression:** `Button` hardcoded exactly this `Surface3`/`BorderHover`
  pair before Task 8.3, so the seam preserves the behavior rather than causing it.
- **Same class as a bug the suite already records as fixed:** `SurfaceLadderInvariantTests` notes a
  previously-corrected "Border == Surface3 dark" collision.
- **Not fixed here** because the correction moves a palette token — a design decision with its own
  blast radius — and Wave 0 was told explicitly not to fix visibility problems by editing palette
  values.
- **Pinned, not hidden:** `Light_TopOfLadderPress_CollidesWithHover_KnownPaletteDefect`
  characterizes the collision (asserting exactly 11 palettes, Neutral excluded). Fix the palette and
  that test fails, pointing at the matching exception in `AssertSteps` to remove.

## S4 — `HasError` ratified

S-18's "shared Invalid flag" naming is stale. **`HasError` is THE name** — it exists on 9
controls (TextBox, NumberInput, TagsInput, DateInput, TimePicker, PasswordInput, InputGroup,
AdornedInput, SegmentedDateTimeField); `public bool Invalid` matches zero sites. Nothing is
renamed and no second flag is added.

**No shared base or interface in Wave 0.** Evidence: the 9 implementations are the same 10-line
guarded property, but the owners derive from different bases (Control, ContainerControl,
composite wrappers) so a base class cannot host it, and an interface deduplicates nothing while
having zero in-tree polymorphic consumers — `FormModel` is a pure data model whose control-binding
layer ("FormFieldBinder") is explicitly deferred (FormModel.cs:11-15). When that binder lands, add
the interface with it (the concrete consumer names its shape).

Canonical recipe for new sites (what Wave 1 copies):

```csharp
private bool _hasError;
public bool HasError
{
    get => _hasError;
    set
    {
        if (_hasError == value)
            return;
        _hasError = value;
        InvalidateBoxStyle(animate: false); // error border/halo snaps, §6 Invalid row
    }
}
```

Composite wrappers own the flag themselves when the inner control is `Flat` (NumberInput.cs:90's
gotcha: setting `HasError` on a Flat inner TextBox is a silent no-op).
