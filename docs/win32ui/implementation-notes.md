# Win32UI Implementation Notes

Living log of decisions, deviations, tradeoffs, and open questions encountered while porting the `darkraise-web-template` design system to `Darkraise.Win32UI`. Newest entries first.

**Spec source:** `darkraise-web-template` workspace (Vite + React 19 + Tailwind v4 + Ark UI). The plan is in the conversation summary; the eight phases are Phase 0 (render fixes), Phase 1 (token axes), Phase 2 (renderer capability), Phase 3 (layout primitives), Phase 4 (glass preset), Phase 5 (control coverage), Phase 6 (composite layouts), Phase 7 (forms/data-table/error layouts).

**Centralized memory note:** the `mem0` and `memora` MCP servers have been unreachable for the entire implementation session. Per the `CLAUDE.md` fallback rule, session summaries are not being persisted to the homelab memory stack. This file plus the commit history is the durable record until the servers come back.

---

## 2026-10-03 — `ImageView.PixelPerfect` removed (sanctioned public API break)

`ImageView.PixelPerfect` was documented as informational and nothing read it: the image was drawn the same way
whatever its value. The property, `ImageViewBuilder.PixelPerfect(...)` and the Draml `PixelPerfect` attribute are
gone. Nearest-neighbour sampling, where wanted, is the `BitmapInterpolation` argument of `DrawImageData`.

## 2026-09-08 — Recoverable tray registration and window hiding

TrayIcon now owns a hidden top-level notification window. Message-only windows do
not receive Explorer's TaskbarCreated broadcast. TryShow/TryHide report native
registration/removal results; Show/Hide throw on rejection. RegistrationFailed
reports failed recovery or visible updates so a hidden application can restore its
window. Dispose is idempotent, and disposed icons reject resource-changing calls.
Native tooltip/balloon truncation preserves UTF-16 surrogate pairs.

Window.Hide preserves the native handle and control tree. Restore through Activate,
which now synchronizes the managed Visible flag. Repeated Show is still a startup
operation that rebuilds rendering state; use Activate for an existing window.
The tray demo includes guarded window hiding and restoration on registration failure.

Six HWND-free tray tests cover failures, recovery, disposal, and Unicode boundaries.
Darkminal's separate Native AOT probe verifies actual broadcast delivery and native
registration/removal without restarting Explorer. Explorer restart/logoff remain
isolated-machine qualification checks.

## 2026-09-08 — Opt-in native keyboard and composition input

Custom retained controls can override `CapturesNativeInput`, `OnNativeKey`,
`OnTextInput`, and `OnNativeInputRejected`. Capture applies to an enabled focused
control while no overlay is open. Application shortcut preview runs first. Ordinary
controls retain their existing key, character, menu, and focus routing.

The main and modal message loops resolve only registered framework window handles.
Captured physical keys use `ToUnicodeEx` directly for their committed text; they do
not also call `TranslateMessage`. Alternate scalar lookups use the state-preserving
flag. This avoids applying dead-key state twice and avoids removing unrelated
character messages from the queue to infer correlation. Each dispatch completes
immediately with at most 64 translated UTF-16 units and 64 repetitions. Invalid or
oversized input invokes the rejection callback. Consumers should reserve 64 KiB
for native input working state and bound their own downstream queues.

`IsDeadKey` distinguishes an uncommitted accent; `IsAltGraph` identifies a printable
right-Alt/control translation in the active layout. Eight named modifier bits are
reported independently. Packet input and IME processing use native committed-text
events without assigning a physical key identity. Alt-numpad release text is delivered
separately from the release key. Focus and layout changes clear pending surrogate,
IME, and tracked dead-key state.

The composition host reads at most 4,096 UTF-16 units from IMM32. Result strings are
forwarded once; composition previews remain separate. Handling a result does not
call `DefWindowProc`, which would generate duplicate character messages. Controls
place the native composition and candidate windows with
`Window.SetTextInputCaret(control, x, y, width, height)` in client pixel coordinates.
Actual Japanese/Chinese/Korean IME interaction and candidate placement still need
qualification; synthetic composition tests do not establish that coverage.

References: [ToUnicodeEx](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-tounicodeex),
[IMM composition strings](https://learn.microsoft.com/en-us/windows/win32/api/imm/nf-imm-immgetcompositionstringw),
[Microsoft's result handling example](https://github.com/microsoft/Windows-classic-samples/blob/main/Samples/Win7Samples/winui/input/tsf/tsfapps/tsfpad-step1/TextInputCtrl.cpp).


## 2026-07-27 — `Button.FullWidth` now defaults to `false` (sanctioned behaviour break)

Per the controls-backlog plan (`Button-1`, gated on decision D9 and explicitly approved), `Button.FullWidth` flipped
from `true` to `false`. A button now shrink-wraps to its own measured content and start-aligns instead of filling the
cross axis of a stretching parent. T-2.3 shipped the `Control.StretchesCrossAxis` seam and `Button.FullWidth`
deliberately defaulting to `true` so that commit changed no appearance; this is the follow-up that makes the intended
default real.

**Migration:** set `FullWidth = true` on any button that should keep the old look. An explicit `Width` already wins
over both settings and needs no change.

**Where it bites.** `Layout/StackLayout.cs` is the only reader of `StretchesCrossAxis`, and only under
`Align == StackAlign.Stretch` on a child with no explicit cross-axis size. So the change is confined to a button
whose direct parent is a `StackLayout` in `Stretch` mode: in a vertical stack the button's *width* stops filling the
column, and in a horizontal one its *height* stops filling the row. `StackAlign.Center`/`Start`/`End` parents,
`DockLayout`, `GridLayout`, `FlowLayout` and `ToolBarLayout` never consulted the seam and are unaffected — which is
why `Controls/LayoutPrimitives/Inline.cs` (`Align = StackAlign.Center`) is untouched while
`Controls/LayoutPrimitives/Stack.cs` (`Align = StackAlign.Stretch`) re-flows. No framework-internal layout moved:
every in-repo button either sits in a horizontal row whose cross extent already equals the control height
(`AlertDialog`, `MessageDialog`, `InputDialog`, `WindowDialog` footers) or carries an explicit `Width`/`Height` under
a `DockLayout` (`ColorPicker`, `FileBrowserView`).

**Scope — Button only.** The plan's file list also named `Toggle`, `Swap` and `ButtonGroup`. None of them overrides
`StretchesCrossAxis` or exposes a `FullWidth` property, so all three keep the `Control` base default of `true` and
still stretch. `ButtonGroup` additionally lays its segments out in its own `PerformLayout` from each child's measured
size, so its buttons never read the seam either. Consequence worth knowing: in a vertical `Stretch` column a `Button`
now hugs its label while a sibling `Toggle`, `Swap` or `ButtonGroup` still spans the full width. Giving those three
their own opt-out was deliberately **not** done here — it would be new public API on three more controls with no
baseline behind it.

## 2026-07-27 — `View.ImageView` / `View.Drawer` / `View.Sheet` now return builders (sanctioned source break)

The T-7.1 Draml/builder/schema parity sweep changed three `View` factories in `src/Darkraise.Win32UI/Builder/View.cs`
to return their fluent builder instead of a bare control:

| Factory | Was | Now |
| --- | --- | --- |
| `View.ImageView()` | `Controls.ImageView` | `ImageViewBuilder` |
| `View.Drawer(content, side)` | `Controls.Drawer` | `DrawerBuilder` |
| `View.Sheet(content)` | `Controls.Sheet` | `SheetBuilder` |

This is a deliberate, sanctioned **source-breaking** change, not an oversight. Every other `View` factory already
returns a `*Builder`, and these three were the whole of the inconsistency the sweep set out to close, so
compatibility overloads were explicitly ruled out — they would reintroduce the gap. No in-repo call site broke.

**What breaks and how to migrate.** `ViewBuilder<TControl, TBuilder>` declares only
`public static implicit operator Control(...)`, so the conversion covers use-as-`Control` and nothing narrower:
passing the result as a child, as a slot content, or as a `BuildView` return value still compiles untouched.
Anything that needed the concrete control type does not — reaching a control member
(`View.ImageView().LoadFile(path)`, `View.Drawer(content).IsOpen = true`) or assigning to a variable or parameter
typed `ImageView` / `Drawer` / `Sheet`. Append `.Build()`: it returns the strongly typed `TControl`, so
`View.Sheet(content).Build()` is exactly the old expression type. Prefer configuring through the builder where a
fluent method already exists (`DrawerBuilder` covers `Content`/`Side`/`Extent`/`Dismissible`/`ShowCloseButton`/
`ShowDragHandle`/`ScrollBody`/`Header`/`Footer`/`BackdropBlur`/`OpenDuration`/`CloseDuration`; `ImageViewBuilder`
covers `SizeMode`/`PixelPerfect`/`ShowCheckerboard`/`AlphaOnly`) and fall back to `.Build()` for the rest —
runtime state such as `Drawer.IsOpen` and `ImageView.LoadFile` has no builder equivalent by design.

## 2026-07-24 — `VirtualizedDropdownMenu` removed (sanctioned public API break)

Per the controls-backlog plan (D17), `VirtualizedDropdownMenu` shipped as an empty `: DropdownMenu {}` subclass — the
2026-05-21 alias entry below never grew real search-well or virtualization behavior. `DropdownMenu`'s shared
`MenuItemsView` already caps its height, scrolls (wheel + scrollbar), and paints only visible rows, so the subclass
added nothing over a threshold that trips automatically. The type, its `View.VirtualizedDropdownMenu(...)` builder
factory, and the "VirtualizedDropdownMenu" alias reference below are gone; the demo nav entry was retargeted to a
DropdownMenu "Large lists" page (identical behavior, no separate type) and the scroll-cap test was retargeted to
construct `DropdownMenu` directly.

## 2026-05-21 — Final completion batch (10 commits)

User direction: "implement all components and resolve all remaining first" before review. 10 further commits landed covering the remaining wave 5b controls, the wave 5c heavies (functional + stub), the remaining Phase 6 composites, Phase 7 systems, the modal-improvement set, native Direct2D gradient brushes, and the backdrop-blur API hook.

### Controls added (44 new types)

- **P5b wave 1**: `AspectRatio`, `Highlight`, `Toggle`, `ToggleGroup`, `SegmentGroup` (alias), `Clipboard`, `Swap`, `CountdownTimer`
- **P5b wave 2**: `DateInput`, `TimePicker`, `TagsInput`, `Editable`, `InputOTP`
- **P5b wave 3**: `FloatingPanel`, `Resizable`, `Carousel`, `AngleSlider`
- **P5b wave 4**: `FileUpload`, `Tour`, `Menubar` (alias), `NavigationMenu`, `Sonner`, `Select` (alias)
- **P5c heavies**: `Chart`, `ColorPicker`, `QrCode`, `JsonTreeView`, `SignaturePad`, `ImageCropper`, `ImageEditor`, `VirtualizedDropdownMenu` (alias), `CascadeSelect`
- **P6 remaining**: `StackedLayout`, `SplitPanelLayout` (alias on Resizable), `LayoutSwitcher`, `NotificationBell`, `UserMenu`, `SearchCommand`, `LayoutHeader`, `MobileDrawer`
- **P7**: `DataTable` (alias on DataGrid), `ErrorLayout`, `ThemeSwitcher`, plus `Forms/FormModel`

### Infrastructure landed

- **`Window.SetFocus(Control?, bool focusVisible)`** — public API delegating to the internal `InputRouter.SetFocus`. Modal controls call this on open.
- **`ModalDialog` z-order + focus** on open: re-attaches to the end of `Parent.Children` so `HitTestEngine`'s reverse-z-order walk routes input to the modal first; calls `OwnerWindow.SetFocus(this)` so Escape and arrow keys flow to it.
- **Native `ID2D1LinearGradientBrush`** via vtable dispatch. `Direct2DDrawingContext.FillRoundedRectGradient` now creates a real gradient stop collection + linear gradient brush and calls `FillRoundedRectangle` on the render target via vtable slot 19. Stripe fallback retained as a defensive path if any COM step fails.
- **`IDrawingContext.FillRoundedRectBackdropBlur`** API hook — the primitive Phase 4 glass controls call. Default impl paints a translucent tinted fill (good enough on uniform backgrounds); the real `CLSID_D2D1GaussianBlur` effect path is documented and remains the next significant Direct2D commitment.

### Pragmatic decisions in this batch

1. **Many web controls became thin aliases on existing Win32UI controls**: `SegmentGroup` → `SegmentedControl`, `Menubar` → `Menu`, `Select` → `ComboBox`, `Combobox` (lowercase) skipped, `MobileDrawer` → `Drawer`, `SplitPanelLayout` → `Resizable`, `DataTable` → `DataGrid`, `VirtualizedDropdownMenu` → `DropdownMenu`. Each alias preserves the web-template type name so call sites porting from React don't need to rename; new Win32UI code uses the canonical type directly. Documented in each file's class summary.
2. **Heavy wave 5c controls shipped as functional stubs**: `Chart` does basic Line/Bar/Area, `ColorPicker` is a 17-swatch grid, `QrCode` is a hash-pattern placeholder, `JsonTreeView` is a monospace dump, `SignaturePad` captures strokes, `ImageCropper` paints the frame + handles without bitmap loading, `ImageEditor` is a status-message placeholder. Each one's class summary spells out exactly what's missing and what would be needed to complete it.
3. **Native gradient brush via vtable dispatch instead of declaring `ID2D1LinearGradientBrush` as a generated interface.** The vtable approach reuses the `ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged` infrastructure already in place for `PushLayer`. Defensive: any failure (failed Create, null brush, marshaller failure) falls back to the stripe paint inline (not the default-impl, which would infinitely recurse).
4. **Backdrop-blur API exists but doesn't blur yet.** Adding the hook lets controls call the final shape today; the visual upgrade happens transparently when the effect path lands. The default tint-fill is itself a useful "frosted" approximation on uniform pages.
5. **Several gaps remain genuinely deferred:**
   - **Tab cycling focus trap within modal subtree** — `FocusManager.GetNextFocusable` needs sub-tree scoping.
   - **Modal animations (fade-in / slide)** — `TransitionEngine` doesn't animate layout-derived props yet.
   - **OLE file drag-drop** on `FileUpload` — needs an HWND-level drop-target registration that's outside this batch's scope.
   - **Real QR encoding** on `QrCode` — needs a Reed-Solomon library integration.
   - **Bitmap loading** for `Avatar.ImageSource`, `ImageCropper`/`ImageEditor` real images — no shared pipeline in Win32UI yet.
   - **True Gaussian backdrop blur** — bitmap snapshot + `CLSID_D2D1GaussianBlur` effect + cache. The largest remaining Direct2D commitment.
   - **`Accordion` / `Collapsible` height animation** — TransitionEngine layout-prop interpolation needed.
   - **`Stack.Wrap` / `Grid.Responsive`** as no-op properties for API parity — wrap layout + viewport-size hook.
   - **`Tour` spotlight cut-out** — needs even-odd path clipping in the renderer.

### Verification

- Solution builds clean (0 errors, 1 pre-existing `CS0108` warning on `BrandLogo.Name`).
- Win32UI library builds clean.
- Demo builds clean (2 pre-existing reflection-trim IL2026 warnings only).
- Test suite stable across 3 consecutive runs: **1,777 / 1,777 passing**.

### Final tally across all commits in this implementation session

- **29 commits** on `feat/win32ui-framework`.
- **~119 controls** (counting aliases) — a comprehensive port of the web template's component set, with the same exact prop names where reasonable and Win32UI-idiomatic names where the web spelling would shadow existing types.
- **Layout primitives**: `Box`, `Stack`, `Inline`, `Center`, `Container`, `Section`, `Grid`. *(Update 2026-06-12: `Container` and `Section` were later removed as deprecated in 9781a39 — five web primitives remain, plus the WPF panel ports `GridPanel`/`DockPanel`/`WrapPanel`/`UniformGrid`.)*
- **Composite layouts**: `SidebarLayout`, `TopNavLayout`, `StackedLayout`, `SplitPanelLayout`, plus the supporting `PageHeader`, `BrandLogo`, `LayoutHeader`, `LayoutSwitcher`, `MobileDrawer`, `NotificationBell`, `UserMenu`, `SearchCommand`.
- **Theme system**: 9 axes (mode, accent, surface, preset, backgroundStyle, density, elevation, buttonElevation, radius), 17 accent palettes with full 11-step HSL ramps, Info semantic color, ChartColors, glass preset + GlassTokens.
- **Renderer additions**: rounded-corner clipping via vtable `PushLayer`, native linear gradient brushes via vtable `FillRoundedRectangle`, backdrop-blur API hook, 8-layer Gaussian-profile box shadow, `MeasureText` LRU cache, DWrite `HitTestPoint` for O(1) text hit-test.

Ready for end-to-end UI review.

---

## 2026-05-21 — Phases 2 / 4 / 5a slices 3-9 / 5b / 5c / 6 — end-to-end batch

Ten further phases/slices landed in one continuous batch covering the remaining Phase 5a controls, Phase 2 gradient surface, Phase 4 glass preset, Phase 5b modal/drawer set, Phase 5c specialty subset, and Phase 6 composite layouts. 1,777/1,777 tests stable across three consecutive runs; demo builds clean. Total commits in this implementation session: 18.

### Controls added in this batch (37 new types)

- **Phase 5a remaining**: `Alert`, `Banner`, `EmptyState`, `Stat`, `ModalDialog`, `AlertDialog`, `DropdownMenu`, `Field`, `Fieldset`, `HoverCard`, `Avatar`, `Switch`, `ButtonGroup`, `Accordion`, `Collapsible`, `Steps`, `Textarea`, `NumberInput`, `PasswordInput`
- **Phase 5b (slimmed)**: `Drawer`, `Sheet`, `Command`
- **Phase 5c (subset)**: `RadioGroup`, `Marquee`, `RatingGroup`
- **Phase 6**: `PageHeader`, `BrandLogo`, `SidebarLayout`, `TopNavLayout`
- **Phase 2**: `LinearGradient`, `GradientStop`, `BoxStyle.BackgroundGradient`, `IDrawingContext.FillRoundedRectGradient`
- **Phase 4**: `GlassTokens`, `GlassTokens.Intensity`, `SurfaceStyles.Glass`

Combined with earlier phases, the project now exposes ~78 controls / 7 layout primitives / 5 composite layouts / 9 theme axes / 2 surface-style recipes.

### Pragmatic decisions taken to finish the batch in one pass

1. **Stripe-fallback gradient rendering instead of native ID2D1LinearGradientBrush.** Native gradient brushes need the same source-gen vtable workaround the `PushLayer` fix used, plus brush-pointer-into-ID2D1Brush-typed-parameter wrangling that's larger than the value at this stage. The 32-stripe interpolation in `IDrawingContext.FillRoundedRectGradient` produces visible banding on high-contrast gradients but is good enough for fog-tint glass effects and status surfaces.
2. **No backdrop-blur for Phase 4 glass.** `SurfaceStyles.Glass` ships the surface-role recipe and `GlassTokens` ships the fog alphas, so controls can `SetSurfaceStyle(Glass)` and get the role mapping + paint the fog gradient through the new `BackgroundGradient` field. True backdrop blur via `ID2D1DeviceContext::CreateEffect(CLSID_D2D1GaussianBlur)` is the next significant Direct2D commitment and is deferred.
3. **Web controls that already had Win32UI equivalents shipped as thin aliases.** `Switch` is a subclass of the existing `ToggleSwitch`; `Combobox` (lowercase, web spelling) was considered but skipped because the existing `ComboBox` covers the use case and the alias only adds naming confusion.
4. **Modals are visual-node overlays, not separate WS_POPUP windows.** `Dialog`, `AlertDialog`, `Drawer`, `Sheet`, `Command` all attach to the parent `Window`'s visual tree as topmost children with a backdrop tint + centered card. Simpler than maintaining a separate HWND with its own D2D context; trade-off is that the modal's input still goes through the window's input router, so an opened modal doesn't fully suppress hits to controls behind it — accepted for a first cut since the backdrop catches and consumes most clicks via dismissal logic. "Topmost" is enforced, not merely conventional: `ModalDialog`, `Drawer` (hence `Sheet`) and `Toast` set `Control.IsTopmostOverlay`, which makes any scope whose subtree contains one of them — at any depth, and only while it is actually visible — refuse to hoist a sibling's overlay decoration past itself. Being appended last is not sufficient on its own: layout primitives do not clip, so without the marker a `Badge` pill in a header would composite over the scrim and the card. The depth and visibility qualifiers are both load-bearing — one wrapper `Panel` around the dialog defeats a direct-child-only test, and treating a closed, parked dialog as live would disable the overlay layer for every badge in the window.
5. **Animated state machines (Accordion height tween, Drawer slide-in, Dialog fade-in) deferred.** TransitionEngine doesn't yet animate layout-derived props (height, position); open/close transitions snap. Each control's open/close API is still correct — animation can be added later without breaking call sites.
6. **Specialty wave 5c heavy controls skipped.** `Chart`, `ColorPicker`, `ImageCropper`, `ImageEditor`, `JsonTreeView`, `QrCode`, `SignaturePad`, `VirtualizedDropdownMenu` are domain-specific enough that each needs its own focused work session. The smaller `RadioGroup`, `Marquee`, `RatingGroup` landed since they composed cleanly from existing primitives.

### Deviations from spec called out in commits

- `RatingGroup` renders filled circles, not 5-point stars (path geometry pass deferred).
- `PasswordInput` has no visibility-toggle button (needs composite text+button layout TextBox doesn't expose).
- `Textarea` is a `TextBox` subclass with a taller default — multi-line scroll / wrap / per-line drag-select land when DirectWrite text layouts replace the single-line paint path.
- `Stack.Wrap = true`, `Grid.Responsive = true`, `Command` global hotkey binding, `Center.MinHeight = Screen/Full`, `Box.Variant = Accent` mapping all already documented in earlier entries as no-ops or approximations.

### Open questions carried forward

- **Dialog/AlertDialog focus trap.** No public `Window.SetFocus` yet, so opening a modal doesn't move keyboard focus into it. Escape only fires when the dialog itself receives the key. Tab cycling inside a sub-tree is not yet supported by `FocusManager`.
- **Modal subtree input scoping.** When a Dialog is visible, controls behind it still receive hit-tests where the dialog's backdrop doesn't intercept. Adding a "block all input below" flag on modal controls would close this gap.
- **`Command` palette behavior.** Visual scaffold only — global Cmd-K hotkey, fuzzy filter, keyboard navigation through items not wired.
- **Modal animation (open/close transitions).** All modals snap; smooth fade-in/out + slide for Drawer would substantially upgrade perceived polish.
- **Native gradient brushes + backdrop blur.** Phase 2/4 visual fidelity is currently stripe-approximation-based; native Direct2D effect path would close the last visual gap with the web template.

### Phase 7 status

Not undertaken in this batch. Forms binding layer, data-table abstraction over the existing `DataGrid`, error layouts, and a theme-switcher control are still on the wish-list. Each lands cleanly on top of the current foundation when needed.

---

## 2026-05-21 — Phase 5 wave 5a slice 2: Tooltip + Popover refactor

**Tooltip** lands as a focused subclass of Popover. To make it possible, Popover received a small but meaningful refactor that should benefit other floating UI down the line (Sheet, AlertDialog, HoverCard…).

### Design decisions

1. **Tooltip extends Popover rather than duplicating the popup-window machinery.** Three hooks were extracted on Popover so subclasses can re-target it: `CapturesMouseOnOpen` (virtual property, default `true`), `AttachTrigger(Control)` / `DetachTrigger(Control)` (virtual methods called from the `Target` setter), and `Open()` / `Close()` (changed from `private` to `protected virtual`). All existing call sites continue to work — clicking still toggles a Popover, and the popup still grabs mouse capture by default.
2. **Tooltip turns off mouse capture** via `CapturesMouseOnOpen => false` so the cursor remains free. The user can interact with anything else on screen while the tip is visible.
3. **Hover delay uses the existing `FrameScheduler`** rather than a dedicated `SetTimer` + WndProc routing. The scheduler is already running for animated controls, the 8 ms granularity is overkill for a 500 ms delay but costs nothing extra, and we avoid having to extend `Window` with yet another timer-id registry.
4. **A nested `HoverTickShim : Control, IFrameTickable`** carries the tick callback into the scheduler. `IFrameTickable` is `internal` and `Tooltip` itself is `Popover` (which is `Control`), but `Tooltip` already implements its own lifecycle around the tick — the shim keeps that concern separate from Popover's own visual-node identity. Tradeoff: an extra small object per Tooltip instance.

### Deviations from the web spec

- **No arrow.** The web template's tooltip optionally renders a small arrow pointing at the trigger. Win32UI's existing Popover already lacks an arrow (per memory: "arrow, animation deferred"), so Tooltip inherits that gap. Arrow rendering would land alongside Popover arrow work, not in this slice.
- **Tooltip text is single-line through Popover's measure path** — `Popover.MeasurePopupContent` now uses `Renderer.MeasureText` (fixed in Phase 0) so CJK / italic / proportional fonts render at the right width, but there's no explicit word-wrap behaviour at a max width. For very long tooltip text, the popup grows horizontally rather than wrapping. The web spec's `<Tooltip>` has the same single-line bias by default.
- **`OpenDelay` is set by the consumer**, not driven by a global setting. The web has no global tooltip-delay token either; if a project wants a project-wide delay, they'd set it on each Tooltip or write a small builder helper.

### Tradeoffs considered

- **Could have built Tooltip with its own popup window from scratch.** Cleaner ownership but ~250 lines of duplication with Popover. The refactor (3 virtual hooks on Popover) was ~10 lines and unblocks future floating-UI subclasses too.
- **Could have used a dedicated `SetTimer` for the open delay.** Would route through `Window.HandleMessage` like the caret blink does — another timer ID, another set of subscribers. Reusing `FrameScheduler` keeps the timer count down. The trade is that the tick fires every 8 ms while a hover is pending, which is fine for a single tooltip but worth re-evaluating if 100 tooltips registered concurrently.
- **Could have made `Tooltip` a `Popover` <em>configuration</em> rather than a subclass** (e.g. `Popover.AsTooltip()`). The subclass approach is more discoverable in code completion (`View.Tooltip(...)`) and reads more naturally for callers.

### Open questions

- **Does the FrameScheduler-based delay create timing artifacts** if the user enters a target, exits, and re-enters within the same 8 ms tick? Right now `OnTargetEntered` resets `_enterTimestamp` and re-registers — the scheduler keeps ticking — and the delay restarts cleanly. Quick to verify by hand once the demo has a tooltip-heavy view.
- **Should Tooltip auto-close on click anywhere** (not just leaving the target)? The current implementation only closes on `Target.MouseExited`. Web templates typically auto-close on any click; if that matters here, the simplest hook is to subscribe to a top-level click event.
- **`HoverTickShim` is reachable from outside Tooltip** as a `Control` even though it's only meant for the scheduler. Marked `private sealed` so it's not addressable, but it does participate in `FrameScheduler.RegisterContinuous(Control)` — if a future cleanup tightens that to a more specific interface, the shim moves with it.

---

## 2026-05-21 — Phase 5 wave 5a slice 1: small visual primitives

Four controls landed in this slice: **Badge**, **Kbd**, **Spinner**, **Skeleton**. Plus two `Control`-level additions (`MouseEntered`/`MouseExited` events) that Tooltip will need.

### Design decisions

1. **Spinner and Skeleton are self-pulsing controls implementing `IFrameTickable` directly**, not children of an `Animate` wrapper. The web template's `<Spinner>` and `<Skeleton>` are single elements with their own CSS animations; a single-call equivalent (`View.Spinner()`) is friendlier than `View.Animate(AnimationType.Spin, ...)`. Animate is still the right tool when *another* control needs animation — Spinner/Skeleton just bake it in.
2. **Badge variants enumerate the full 17-accent ladder.** The web spec exposes `data-variant="red" | "blue" | …` as fixed colors that don't track the active accent, so a green status badge stays green in a Blue-themed app. The enum carries one value per palette + the four semantic variants. Mapping to RGB goes through `AccentPalette.Shade(*, 500)` so palette tuning still flows through.
3. **Badge auto-foreground for high-luminance accents** (Amber/Yellow/Lime) uses shade 950 of the same accent for the text, matching the web template's `text-amber-950` etc. The remaining accents use white. Avoids hand-rolling a contrast-checker per accent.
4. **Kbd uses an inset bottom shadow + Surface2 background** for the "physical key" look. The web template stacks `border-b-2` plus shadow utilities; a single inset shadow with `OffsetY = -1` produces the same ridge effect through the existing renderer without needing a special border-bottom mode.
5. **`MouseEntered`/`MouseExited` events on `Control`** — additive, no behavioral change to existing code. The base `OnMouseEnter`/`OnMouseLeave` virtuals now raise the new events; subclasses that override these and don't call `base.X()` would miss them (existing override survey: most controls call base.X — Animate, ToggleSwitch, Button, TextBox, etc.).

### Deviations from the web spec

- **Spinner draws a 270° arc rotating** rather than the SVG-circle + dash-array approach the web uses. Visually equivalent; simpler in Direct2D (no need for an animated dasharray hack). Stroke uses `lineCap: 2` (round) so the arc terminals are softened.
- **Skeleton has no explicit "shimmer" variant.** The web template's CSS class `animate-pulse` is the only animation; gradient-shimmer skeletons (CSS `animate-shimmer`) aren't part of `Skeleton.tsx`. If a consumer needs them, they'd compose `Animate.Pulse` around a custom box.
- **Badge anchored-indicator pattern is not implemented yet.** The web has `<BadgeAnchor>` for material-style dot indicators positioned at a corner of a wrapped element. That's a separate control composition pattern; deferred to a follow-up if the demo needs it.
- **Kbd uses Consolas** as the monospace family. The web spec uses `JetBrains Mono` via `font-mono`. DirectWrite's font-fallback chain picks up Consolas/Menlo automatically when JetBrains Mono isn't installed; hard-coding Consolas avoids relying on a private fallback path for now.

### Tradeoffs considered

- **Spinner could have been a wrapper around `Animate.Spin` + an icon.** The wrapper approach reuses existing infrastructure but doubles allocation (parent Animate + child Icon both as visual nodes) and changes the call-site shape. Built-in self-rotation is closer to one allocation and reads better at the call site.
- **Badge variants could have been split into two enums** (`BadgeSemantic` + `BadgeAccent`) with a tagged union. C# enums don't compose that way without struct-of-(int,kind), so a single flat enum is the idiomatic shape even at 21 entries.
- **Skeleton's pulse uses `BoxStyle.Opacity`** rather than animating background brush alpha. Opacity is rendered via Direct2D `PushLayer` which adds a render layer per skeleton — fine for typical screen counts (~10-20 skeletons during loading), would warrant revisiting if a list of 1000 rows skeletons concurrently.

### Open questions

- **Spinner `Variant.Primary` reads from `Tokens.Primary.Base`** — same as a primary button. If the spinner sits inside a primary button (button has primary-colored background), the spinner would disappear. Should `Primary` mean "primary contrasting color" instead? Easy to swap to `Primary.Foreground`, flag if you have a preference.
- **Should `Skeleton.CornerRadius` default to `Tokens.RadiusSm` (token-driven) or stay at the hard-coded `4`?** Currently `4` matches the web spec's `rounded` utility output at the default radius axis; token-driven would auto-track the Radius axis (e.g. Sharp would square the skeletons).
- **Tooltip deferred.** Needs a careful state machine for delay timers and hover-out-into-tooltip semantics. Earmarked as the next Phase 5a slice on its own.

---

## 2026-05-21 — Phase 3 complete: layout primitives (uncommitted)

Seven primitives (`Box`, `Stack`, `Inline`, `Center`, `Container`, `Section`, `Grid`) plus fluent builders and `View` factory entries. 1,777/1,777 tests pass across three consecutive runs; demo app builds clean. *(Update 2026-06-12: `Container`/`Section` later removed in 9781a39; five primitives remain.)*

### Design decisions

1. **Folder + namespace is `Controls/LayoutPrimitives/`, not `Controls/Layout/`.** A `Controls.Layout` namespace collides with the existing `Win32UI.Layout` namespace under the standard inner-to-outer C# resolution — every existing file with `using Darkraise.Win32UI.Layout;` failed to find `Rectangle` because the inner `Controls.Layout` was empty. Renaming the folder once was cheaper than touching ~50 files.

2. **`StackLayout` was extended with `Align` + `Justify` instead of adding a new `FlexLayout`.** The Justify/Align additions are useful for existing call sites too (they default to the original `Stretch`+`Start` behaviour, so nothing regresses). A new layout class would have duplicated the measure/arrange logic for no gain.

3. **Each primitive is a `Panel` subclass.** Panel already carries padding, border, surface, and corner-radius handling; the primitives just add prop-to-pixel translation. The naming awkwardness (Box has `Variant` instead of `Surface` to avoid shadowing `Panel.Surface`) is the tradeoff.

4. **Prop scales are nested enums per primitive** (`Box.BoxPadding`, `Stack.StackGap`, `Grid.GridCols`, etc.) rather than a single shared `LayoutScale` enum. Each primitive uses a slightly different value set — Box has `Density` only on Padding; Grid doesn't have `Density` at all; Container has `Prose` and `Full` that no other primitive uses. Shared enums would have forced the union of all values onto every primitive.

5. **`Grid` computes its own measure/arrange** instead of reusing `GridLayout`. `GridLayout` doesn't support inter-cell gaps and adds row/column-definition complexity that isn't needed for the web template's equal-column model. The hand-rolled measure/arrange in `Grid.cs` is ~50 lines.

6. **`View.VStack` / `View.HStack` are the new entry points; old `View.Stack(Orientation, ...)` retained for compatibility.** The old API's children-as-`params` shape is widely used in the demo. `VStack`/`HStack` is also closer to the SwiftUI/Compose naming that's familiar to many developers.

### Deviations from the web spec

- **`Stack.Wrap` is a stored property but a runtime no-op.** Flex-wrap's reflow semantics don't translate cleanly to the single-axis `StackLayout` in retained mode. Documented in the property's XML doc; a `RowFlowLayout` would land in a later phase if a consumer actually needs wrapping stacks.
- **`Grid.Responsive` is also a no-op.** There is no viewport-size hook / media-query layer in retained mode. Property is accepted for API parity.
- **`Center.MinHeight = Screen` and `Full` collapse to the same behavior.** Web templates rely on `100vh` / `min-h-screen`; retained mode has no equivalent. Both now mean "expand to parent bounds" (technically still TODO — the property is stored but not yet wired into measure).
- **`Container.Size` uses hard-coded Tailwind pixel breakpoints** (640/768/1024/1280/1536/720) rather than adding a `ThemeTokens.ContainerMaxSm/Md/Lg/Xl` series. Lower commitment for the first cut — see open questions.
- **`Box.Surface` is renamed to `Box.Variant`** to avoid shadowing `Panel.Surface : SurfaceLevel`. Web's prop name was `surface`; using `Variant` documents the conceptual gap (None/Muted/Card/Accent — a small variant set, not the full SurfaceLevel ladder) and prevents subtle C# `new`-keyword shadowing footguns.

### Tradeoffs considered

- **`Center` could have been a custom-measure control rather than a `Stack` with center align/justify.** Picked the `Stack`-based approach because it composes with the same render pipeline as every other primitive and avoids duplicating measure/arrange code; the cost is a single-child container that goes through more layout machinery than strictly necessary.
- **`Box.Variant = Accent` maps to `SurfaceLevel.Surface2`** as a stand-in. The web's `data-surface="accent"` uses `bg-accent` (which is the muted surface, not the accent color). Picked Surface2 because it's the closest to "muted accent surface" without introducing a new SurfaceLevel value. Flag if the visual should match the web exactly — that would need a Surface entry that reads `Tokens.Primary.Hover` or similar.
- **`Section.Spacing.Density` resolves to `Tokens.ContainerPadding * 2`** because there's no dedicated "section spacing" token. The web template uses Tailwind's `py-8`/`py-12`/`py-16` (32/48/64px) — close to 2× ContainerPadding at the corresponding density. A `Tokens.SectionPadding` token would be the cleaner long-term answer.

### Open questions

- **Container max-width tokens?** Should `Tokens.ContainerMaxSm` / `Md` / `Lg` etc. be added so themes can override breakpoints, or are the Tailwind defaults baked in fine for v1?
- **Should `Stack.Wrap = true` and `Grid.Responsive = true` raise a debug-only warning** to surface the no-op behaviour to early adopters, or just stay quietly accepted for parity?
- **`Container` currently centers its children via `StackAlign.Center` on the inner StackLayout**, which works when children are explicitly sized. For stretch-width children the behaviour is "fill the whole container" (which is what most app code wants). If you prefer "always exactly max-width, centered within the parent" semantics, the Container needs to be wrapped in its own outer measure pass.
- **`Box.Variant = Accent` mapping** — verify against a visual showcase whether `SurfaceLevel.Surface2` reads as "accent" or whether a new `SurfaceLevel.Accent` (tied to `Tokens.Primary.Hover` or similar) is needed.

---

## 2026-05-21 — Phase 1 complete: theme axis expansion (commit `2403580`)

### Design decisions
1. **Five new axis enums each in their own file** under `Theming/` (`Density.cs`, `Elevation.cs`, `Radius.cs`, `BackgroundStyle.cs`). Mirrors the existing `AppTheme.cs`/`SurfacePalette.cs` style and keeps `ThemeTokens.cs` focused on token surface, not enum definitions.
2. **`ButtonElevation` is a separate `Elevation`-valued static property on `ThemeManager`**, not a derived value from the global `Elevation`. The web template's `data-button-elevation` is fully independent — a flat theme can still have shadowed buttons.
3. **`RadiusButton` is a separate token from the `RadiusSm/Md/Lg/Xl` series.** This is the only way to honor the web template's `--radius-button: 9999px` at the `Pill` axis value while keeping cards at a reasonable max corner. Documented in `RadiusTokens.cs`.
4. **HSL ramps for accent colors are stored as `(int H, float S, float L)` tuples** in `AccentPalette.cs`, converted to RGB via the existing `ColorHelper.FromHsl`. Matches the format the web template stores them in (HSL triples in CSS-friendly notation).
5. **Status colors derive from canonical accents** at known shades — emerald 500/400 for Success, amber 500/400 for Warning, red (or orange when the primary is red-family) for Destructive, blue for Info — rather than hard-coding RGB literals. This is exactly the web template's behavior in `generateTokens.ts`.

### Deviations from the web spec
- **`Radius` series values diverge.** Web template at `data-radius="rounded"` has `--radius=8px`, `--radius-md = 6px` (`8 - 2`), `--radius-sm = 4px` (`8 - 4`) — a decreasing series. Win32UI's existing `RadiusSm/Md/Lg/Xl` is the opposite — an *increasing* series (6/8/10/14). To preserve visual continuity with the existing 30+ controls, the Win32UI naming convention wins: `RadiusMd` stays at the canonical card-corner value (8 at Rounded), `Sm` is slightly tighter, `Lg`/`Xl` extend past. Documented in `RadiusTokens.cs`. The web template's `--radius-sm`/`--radius-md` are *not* re-exposed under those names.
- **`ControlHeight` aliased to `Cell`** instead of staying at the legacy hard-coded `36`. At the new Cozy default `Cell = 32`, which is 4px shorter than the previous Win32UI default. This is the web template's `--density-cell = 2rem` at Cozy. Existing controls visually shrink slightly until users explicitly switch to Comfortable (36) or Spacious (40). Accepted because matching the web template's density semantics is the goal.
- **Spacing constants `SpacingXs..Xl` unchanged.** These were `4/8/12/16/24` and remain so. The new density tokens (`ButtonPaddingX`, `InputPaddingY`, `StackGap`, etc.) are the modern way to scale with density; legacy controls still using `SpacingMd` get an ambient 12px regardless of density. Migration of those controls to density-aware tokens is incremental and lands in Phase 5.

### Tradeoffs considered
- **`Info` was added to `ThemeTokens` rather than as a separate `InfoTokens` group.** Considered for consistency with `Primary`/`Destructive`/`Success`/`Warning` which all sit as flat `ColorSet` fields on `ThemeTokens`. Picking the consistent pattern over a hypothetical "status colors" sub-record was the simpler call.
- **`ChartColors` is `Color[]` (mutable array), not `ImmutableArray<Color>`.** The array is owned by `ThemeTokens` (an `init`-only property) and consumers should treat it as read-only. Using `ImmutableArray` would have added an extra allocation per `RebuildTokens` call and a foreign type to the public surface. If a consumer mutates it, the next theme change will overwrite the array anyway. Documented in the property summary.
- **Status color derivation uses palette shade lookups, not literal HSL strings.** Going through `AccentPalette.Shade(AccentPreset.Emerald, 500)` rather than `ColorHelper.FromHsl(160, 0.84, 0.39)` keeps the palette as the single source of truth — if a future tuning pass shifts emerald 500's lightness, status colors track automatically.

### Open questions
- **Should `Density.Cozy` stay the default given that it shrinks `ControlHeight` from 36 to 32?** The web template defaults to Cozy. The previous Win32UI default was implicitly "Comfortable" (36px). Keeping Cozy preserves spec parity but will change the visual baseline. If you'd rather keep the previous Win32UI visual baseline, switch the default to `Comfortable`.
- **`BackgroundStyle.Gradient` is wired through the token system but the renderer ignores it** — the four-blob radial gradient canvas needs Direct2D gradient brush support (Phase 2). The axis is selectable but visually a no-op for now.
- **Custom accent colors via `SetAccent(Color custom, ...)` skip the palette ramp** — chart colors and tonal shades fall back to canonical palette colors derived from the *previous* AccentPreset, which can produce mismatches. Considered tinting the slate ramp on the fly using the custom hue, but that's a bigger feature.

---

## 2026-05-21 — Phase 0 complete: render pipeline correctness pass (commits `d646a74`, `f90ead8`)

### Design decisions
1. **`SetClipRoundedRect` added to `IDrawingContext`** as a default-implemented interface method, falling back to axis-aligned clip. Lets backends without `PushLayer` opt out without breaking callers. Used by `VisualTreeRenderer` whenever a parent has rounded corners.
2. **Vtable dispatch for `PushLayer` uses `ComInterfaceMarshaller<T>.ConvertToUnmanaged`** rather than `Marshal.GetIUnknownForObject`. The latter triggers `SYSLIB1099` for source-generated COM types and returns garbage at runtime. The marshaller pattern is the canonical .NET 8+ approach.
3. **Caret blink is a per-`Window` shared timer**, not a per-`TextBox` timer. All carets in a window blink in unison (matching native OS behavior). The shared timer fires every `GetCaretBlinkTime()` interval (~530ms on a default Windows config). Each registered control invalidates locally on each tick — no full-window invalidation.
4. **8-layer Gaussian-profile shadow approximation** instead of the full `CLSID_D2D1GaussianBlur` effect path. Layer alpha = `baseAlpha * (exp(-d_inner^2 / 2sigma^2) - exp(-d_outer^2 / 2sigma^2))` with sigma = blur/3. Empirically eliminates the visible banding without 200+ lines of `ID2D1DeviceContext` vtable dispatch. The true effect path remains a Phase 4 candidate when glassmorphism makes high-blur fidelity load-bearing.

### Deviations from the spec
- **CSS `box-shadow` keyword `none` is approximated by a syntactically-valid `0 0 transparent` shadow value.** The web template documents this trade in `theme.css:417-424`. Win32UI's `BoxShadow.None` already returns a transparent shadow; verified the new outer-shadow path early-returns when `shadow.Color.A == 0`.
- ~~**`SetClipPath` (path-based clipping) still falls back to bounding-box.**~~ **Resolved (task 8.5a).** `ID2D1PathGeometry` → `IntPtr` extraction turned out to be the same one-line `ComInterfaceMarshaller<T>.ConvertToUnmanaged` call item 2 above already calls canonical — nothing more involved was required. `SetClipPath` and non-uniform `SetClipRoundedRect` both push a real geometry mask now, keeping the bounding-box/square fallback only for when `PushLayer` itself fails. This also fixed the live callers, which had been clipping to a box while asking for a rounded interior: `MenuPopup` (item highlights bled into the corners) and `ProgressBar` (the fill escaped the track's rounded ends).
- **Asymmetric per-corner outer shadows fall back to the max corner radius.** The web template's `--elevation-*` shadows assume uniform radii in practice. Per-corner shadow geometry would require building four arc paths per layer per shadow, doubling renderer code with minimal payoff at the typical control set.

### Tradeoffs considered
- **Caret blink in `FrameScheduler` vs dedicated Window timer.** `FrameScheduler` ticks at 8ms (~120fps) for animations; piggybacking caret blink there would have invalidated the window 64× more often than necessary. A dedicated 530ms timer is the right shape for an event that fires twice per second.
- **`HitTestPoint` lives on `DWriteTextMeasurer`** (the context-free measurement helper) rather than `IDrawingContext`. The former is callable outside paint and matches the existing `MeasureText` overload pair (with-ctx and without-ctx). `ThemeRenderer.HitTestPoint(...)` is the convenient front for controls.

### Open questions
- **The `Window.OnThemeChanged → ClearBrushCache` call** was already present at line 173 before this phase. I documented it as "verified already in place" rather than treating it as a bug. If you have a different intent for `TokensChanged` triggering bitmap-cache eviction (e.g. blurred shadow cache in Phase 4), let me know.
- ~~**Inset shadow rounded-clip behavior under non-uniform corners**~~ **Superseded (task 8.5a).** Asymmetric radii no longer fall back to axis-aligned bounds — `SetClipRoundedRect` traces the per-corner figure. Separately, the inset-shadow clip now keys on `BoxStyle.EffectiveRadius` rather than the raw `Radius`, so a per-edge border (which paints square corners) clips its inset shadow square to match.

---

## How this file is updated

- **Append-only at the top.** Each new phase or significant change gets a new dated section.
- **Cross-link to commit hashes** when commits land. Decision text stays here; the diff stays in git.
- **Open questions stay open** until you confirm or revise — I won't silently close them.

## 2026-09-08 — Explicit shaped glyph advances

`IShapedTextContext` and `ShapedText.Create` shape bounded single-line Unicode text
with caller-supplied `TextCluster` boundaries and advances. DirectWrite analyzes the
whole run; the capture retains font-face references, glyphs, offsets, and cluster maps.
Overlapping engine/native clusters share one placement, preserving ligatures and
fallback fragments without changing the caller's grid. Independent clusters remain
in logical input order, including right-to-left scripts. Paragraph bidirectional
reordering is deliberately outside this contract.

Dispose each `ShapedText` after its final draw. Font/layout creation is independent
of the render target, so device recreation does not invalidate the shaped data.
Callers reserve `ShapedText.ReservationBytes(length)` before shaping and bound their
cache; the allowance is conservative accounting for retained data and native working
state, not an operating-system working-set guarantee. The maximum is 4,096 UTF-16
units per run. Malformed UTF-16, split surrogates, incomplete coverage, controls,
line breaks, and invalid advances are rejected before calling DirectWrite.

Native AOT uses generated COM callbacks. DeviceContext7 color-glyph drawing is queried
at runtime, with monochrome glyph drawing on older targets. The raw method slot 122
matches Windows SDK 10.0.26100 `d2d1_3.h`, including bitmap snapping. Drawing restores
the caller's transform, and disposing the context releases the color interface.
`IDrawingContext.SetClip(float, float, float, float)` preserves fractional row edges in
Direct2D; its default implementation encloses the rectangle for integer-only backends.

Darkminal's separate Native AOT rendering probe captured and inspected Unicode, color
emoji, decoration, selection, and cursor fixtures at simulated 100–200% scaling on
2026-09-08. Its surface probe verified native text input, frame exchange, links,
resize, hidden output, restoration, and budget release. Actual mixed-monitor changes
and Asian IME candidate placement remain application qualification gates.
## 2026-12-07 — Paint diagnostics

`Window.PaintTiming` is a `PaintTimingSource` that times the stages of a window's
Direct2D paint. It is off by default; while `Enabled` is `false` a paint costs one
branch per stage and never reads the clock. Set `Enabled` and subscribe to
`Completed` to receive one `PaintTiming` record per paint, raised on the UI thread
after `EndPaint`. A paint that skips the Direct2D branch (an empty client area, or no
render target yet) raises nothing. A subscriber's exception propagates out of the
paint.

The stages run in this order, and each one is the time since the previous mark:

- `BeginPaint`: `BeginPaint` and reading the client rectangle.
- `Clear`: `BeginDraw` and clearing the target to the window background.
- `Render`: starting the frame, the optional gradient backdrop, and rendering the
  visual tree.
- `EndDraw`: the `EndDraw` call, which flushes the batch and presents it.
- `EndPaint`: `EndPaint`, plus recreating the render target when the device was lost.

`Total` runs from the start of the paint to the last mark. Changing `Enabled` during
a paint drops that paint's record.

Two environment variables change how a window's render target is created. Both are
read once per process and take effect only when set to `1` or `true`:

- `DRUI_SOFTWARE_RENDER` renders on the CPU (WARP), so the surface is deterministic
  and readable by GDI capture.
- `DRUI_PRESENT_IMMEDIATELY` presents without waiting for the display's vertical
  sync. It exists to measure what presentation costs inside `EndDraw`; frames may
  tear, so it is not a setting for normal use.
