# Win32UI Controls Backlog — Implementation Plan (2026-07-22)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.
> Every task names a **REQUIRED MODEL** — dispatch each task to that model tier (see the rubric); do not flatten
> the assignment to one tier.

**Goal:** Land the user's 2026-07-22 controls backlog — **106 numbered backlog items (~110 discrete changes once
DataGrid item 1's four sub-bullets are split)** spanning a new `Image` control, ~40 existing controls, the file
dialogs, the demo shell, and the design docs — with every functional change shipping a matching demo-app showcase,
zero silent design-contract flips, and the ~6,800-test suite green at every commit.

**Done means:** every backlog ID in Appendix A maps to at least one completed task; all decision gates in §Decisions
are resolved (recommendation applied unless the user overrides); `dotnet build` 0 errors; full test suite green;
the demo app runs and showcases every changed behaviour; design docs amended in the same commit as any behaviour
they pin; Draml registry/schema parity holds.

**Evidence base:** four verified survey reports (media, data, inputs, shell — scratchpad artefacts, superseded by
this plan) with `file:line` anchors spot-checked against the working tree on branch `feat/win32ui-framework`.
Key root causes re-verified in code before planning: `InputRouter.HandleMouseUp` clears `IsPressed` before
dispatching `OnMouseUp` (`Core/InputRouter.cs:227` vs `:235`); `VisualTreeRenderer` calls `OnPaintContent` with no
clip (`Graphics/VisualTreeRenderer.cs:72-74`); `Core/NativeMethods.Gdiplus.cs` has no stream loader (13 entry
points, file-path decode only); `CodeClipboard.SetText` opens the clipboard with a NULL owner
(`Controls/CodeHighlighting/CodeClipboard.cs:49`); `StackLayout.Align` defaults to `Stretch`
(`Layout/StackLayout.cs:28`); `Toast.DefaultPosition` is `TopRight` (`Controls/Toast.cs:40`). The backlog itself is
inlined as Appendix A so this plan is self-contained.

**Architecture:** fix by **mechanism**, not by control. The surveys found the same gap repeated across scopes
(hosted-control slots duplicated twice and requested a third time; the inline editor chrome broken identically in
DataGrid and TreeView; three controls asking for the same size ramp; three asking for the same read-only dim; four
demo pages sharing one pill-radius helper; seven copies of the row-window arithmetic). Phases 1–2 land each shared
mechanism once; Phases 3–6 are per-scope consumers; Phase 7 locks parity and verifies.

**Tech stack:** C# / .NET 10 (`net10.0-windows`), pure Win32/Direct2D, NativeAOT-compatible (`IsAotCompatible`),
xUnit + `RecordingDrawingContext`, Draml markup via `Darkraise.Win32UI.Generators` (netstandard2.0).

---

## Global Constraints

Copy these into every task; they bind all phases.

- **Build:** `dotnet build "Darkraise Framework.slnx"` — 0 errors, 0 new warnings.
- **Test:** `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj` — the suite is **~6,800 tests running in
  parallel**; it must stay green at every commit. Tests that pin superseded values move **in the same commit** as
  the value change (known breakers are named per task). New tests that mutate `ThemeManager` must join
  `[Collection("ThemeManager")]`. Time-boxed thread-pool tests are flake-prone at this parallelism — prefer
  deterministic waits over sleeps.
- **Format (standalone CLI, NOT `dotnet csharpier`):** `csharpier format <changed files>` (printWidth 130).
- **Process hygiene:** kill every test host / build process you spawn (`taskkill /F /T /PID <pid>` on Windows) and
  run `dotnet build-server shutdown` after each test/build session. Bound every run with an explicit timeout; no
  watch modes.
- **Framework rules:** zero third-party dependencies in `Darkraise.Win32UI`; NativeAOT-safe (no reflection-driven
  discovery, `[LibraryImport]` for all new P/Invokes, vtable-slot pattern for any new COM — never `ComImport`);
  file-scoped namespaces; `Nullable enable`; XML docs mandatory on anything public (`GenerateDocumentationFile`
  is on); `InternalsVisibleTo(Darkraise.Tests)` — tests may use internals.
- **TDD:** failing test first via xUnit + `tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs` (headless
  draw-op recording) wherever the change is paint/layout-assertable; note explicitly when a change is only
  verifiable live in the demo app (native HWND paths: clipboard, popups, flash, capture).
- **DEMO RULE (user's global rule, verbatim):** *"Any change for the issues below that modifies, adjusts or adds
  to a control's functionality MUST add a corresponding showcase to the demo page accordingly."* Every task below
  names its demo file; a task is not done until the showcase builds and renders.
- **Docs win:** `docs/win32ui/design/*.md` are load-bearing — cited by name and line from code comments and tests.
  Any task that overturns a documented rule amends the doc **in the same commit** (the affected doc is named per
  task). Silently flipping a documented default is a defect.
- **Draml parity:** every new public control or public property lands in `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
  `src/Darkraise.Win32UI.Generators/DruiSchema.xsd` and `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs`
  together — `tests/Darkraise.Tests/Generators/DramlEmitSchemaParityTests.cs` enforces it. Builder parity: new
  controls get a `Builder/View.cs` fluent factory.
- **Literals:** new colour/metric literals need a token or a `[ThemeExempt("reason")]` justification — the DRUI020
  analyzer runs at error severity.
- **Commits:** conventional format, atomic per task (`feat(win32ui):` / `fix(win32ui):` / `refactor(win32ui):` /
  `test(win32ui):` / `docs(win32ui):` / `feat(win32ui-demo):`).

---

## Decision gates

Recommendations below are the **working defaults** — tasks proceed on them unless the user overrides. Two gates
(D7, D9) were exceptions requiring an explicit yes; **both were answered by the user on 2026-07-22** — D7
**approved**, D9 **deferred to the end of the plan** for a later review. No gate now blocks the start of work.
Record each further resolution in the Decision column before the dependent task starts.

| # | Question | Recommendation | Blocks | Decision |
|---|---|---|---|---|
| D1 | Carousel-2 "dots must have transition": a colour cross-fade already ships; `containers.md` bans a travelling pill ("nothing slides between siblings, §2") | **In-place width tween** — the 6px circle grows to the 16x6 pill in place via the existing `DotFadeEasedProgress`; never travels. Amend `containers.md` wording; update the two named CarouselTests | T-3.8 | _pending_ |
| D2 | Carousel-3 dots-over-media: `containers.md` says "outside it — never over media" (deliberate migration, shipped test) | **Opt-in `DotPlacement.Overlay`; `Below` stays default.** Amend containers.md to document both | T-3.9 | _pending_ |
| D3 | Banner-1 rounded default: `feedback.md` specs a square docked strip; the demo blurb already says "rounded" | **Flip default to rounded (`BannerRounded.Lg`)**; `None` preserves the docked-strip shape; amend feedback.md; move the square-strip test to `None` | T-3.16 | _pending_ |
| D4 | Calendar-1 Today-selects: reverts review decision DR-35 and `date-time.md:282` ("navigates without selecting"); Calendar is embedded in DatePicker + the DataGrid date editor which **commits on select** | **Opt-in `TodaySelectsDate` (default false).** Flipping the default would auto-commit grid cell edits on a navigation click | T-4.18 | _pending_ |
| D5 | CascadeSelect-2 on-path fill: the no-fill is deliberate per the `selection.md` quote at `CascadeLevelRows.cs:230-232` | **Add the fill + a non-colour check glyph on on-path branches**; amend the selection.md wording it cites | T-4.14 | _pending_ |
| D6 | Resizable-1 accent hover: overturns `containers.md:247` ("accent means ACTIVELY dragging — never mere hover") and a named ResizableTests assertion | **Accept the request:** hover = `Color.Lerp(Border, Primary.Base, 0.6f)`; pressed stays full accent. `DockPaneResizeGrip` and Drawer's handle follow for consistency. Amend containers.md (both sites) + tests | T-5.16 | _pending_ |
| D7 | CodeDisplay-4 ninth hue: VS's signature blue/purple keyword split needs a `ControlKeyword` hue; code.md caps at 8 hues and `SyntaxTokens` is a **public record** | **Add the ninth hue** (amend code.md's cap note; public record change ripples into ThemeStateJsonContext + 3 test files) | T-5.23 | ✅ **APPROVED 2026-07-22** — add the ninth hue. The 8-hue fallback is dropped; T-5.23 is no longer gated |
| D8 | Read-only dim scope (CheckBox-1 / ComboBox-2 / DataGrid-2): whole-control renderer dim vs indicator-only | **Whole-control**: `ThemeTokens.ReadOnlyOpacity = 0.72f` applied through the same renderer opacity layer as disabled (preserves the DisabledDimTests single-mechanism invariant); label dims with the control | T-2.2 | _pending_ |
| D9 | Button-1 stretch-default flip: every vertical stack in every consumer app changes visually | **Stage it**: land the `StretchesCrossAxis` seam + opt-in `FullWidth` first (T-2.3); flip the default in a separate reviewed step with a full demo-app visual pass | T-7.3 | ⏸ **DEFERRED 2026-07-22** — user review deferred to the end. The flip task moved from Phase 2 to **T-7.3**, the last task in the plan, and runs only on a later explicit yes. T-2.3 (opt-in `FullWidth`) is **ungated** and proceeds now |
| D10 | Toast-3 bottom-right default: does `NotificationBanner.DefaultPosition` follow? | **Yes — both move to BottomRight** for consistency (both tests updated) | T-6.2 | _pending_ |
| D11 | Image-2 "and more" formats: GDI+ has no WebP/AVIF/HEIF | **GDI+ set only** (PNG/JPEG/BMP/GIF/TIFF/ICO). WebP/AVIF = a separate WIC COM workstream, out of this plan | scope | _pending_ |
| D12 | Animated GIF playback: needs new frame P/Invokes AND collides with the ambient-motion ban (design-system §1.4) | **Defer — first frame only.** Revisit as its own spec if wanted | scope | _pending_ |
| D13 | URL image source: should a UI control own network I/O? | **Yes, opt-in:** `Image.LoadUrlAsync(url, ct)` via BCL `HttpClient`, marshalled back through `MessageLoop.BeginInvoke`; the demo gates it behind an explicit button, never auto-loads | T-3.2 | _pending_ |
| D14 | MenuPopup windowing (the one genuinely un-virtualized list; touches Menu + every ContextMenu) | **Defer** (optional T-4.17). Deleting the redundant subclass + knobs + helper is the honest core of VDM-1 | T-4.17 | _pending_ |
| D15 | ThemeModeToggle states: `ThemeManager.Mode` is three-valued (Light/Dark/System) | **Two-state Light/Dark** — forces the mode; System remains reachable via ThemeSettings | T-5.20 | _pending_ |
| D16 | Colour-axis vocabulary (Swap-1, Treeview-2, ThemeModeToggle; framework has TWO enums) | **One rule, framework-wide:** `ThemeColor` for glyph/foreground tinting (Swap already drives `Icon.Color`); `SemanticVariant` for surface/status chrome (TreeView selection variants, dialog/notification chrome) | T-3.13, T-4.9, T-5.20 | _pending_ |
| D17 | VirtualizedDropdownMenu demo page: delete or retarget? | **Retarget** to a DropdownMenu "Large lists" page (keeps the nav entry, proves the behaviour) | T-4.16 | _pending_ |
| D18 | DataGrid-1a "dim the selection a little": design-system fixes SelectionFill at 14% (α36) | **Derived value, not a token mutation:** editable grids paint `SelectionFill` at α22 (~9%), documented inline; the always-on cell highlight uses the full recipe | T-4.1 | _pending_ |

---

## Model assignment rubric

Four tiers are available; assign per task, deliberately. A plan where everything is one tier is a failed plan.

- **`haiku` (Haiku 4.5)** — mechanical, fully-specified, low-blast-radius edits: deleting/adding a demo section
  following an existing pattern, a one-line hit-test flag, a default-value change with its named test update.
  The task text must contain everything; haiku follows, it does not investigate.
- **`sonnet` (Sonnet 5)** — well-scoped single-control changes with a clear approach and an existing pattern to
  copy: a new enum/variant, a padding fix with named call sites, a property + paint branch, a bounded demo build.
- **`opus` (Opus 4.8)** — multi-file changes, non-obvious or repro-first bugs, renderer/layout work with visual
  correctness risk, new public controls, native/COM interop, anything where hit-test and paint must move together
  across files.
- **`fable` (Fable 5)** — cross-cutting architecture where a wrong abstraction is expensive to unwind: the
  `ImageSource` pipeline, the shared inline-editor host, composite editor hosting in DataGrid, the ThemeSettings
  public factory surface, the Sonner toast-stack state machine.

Distribution (see §Model summary near the end): 14 haiku / 57 sonnet / 29 opus (1 optional) / 5 fable = **105 tasks**.

---

## Sequencing and dependencies

```
Phase 1 (imaging foundations)  ─┐
Phase 2 (control-seam foundations) ─┤──►  Phases 3–6 (per-scope consumers, parallel BY SCOPE) ──► Phase 7 (parity + verification)
```

- **Phases 1 and 2 run in parallel with each other** (disjoint files), and each is internally mostly parallel —
  the serialisation points are listed per phase.
- **Phases 3–6 are parallel across scopes** (media / data / inputs / shell touch disjoint control files) once their
  foundation dependencies land. Within a phase, tasks touching the **same file cluster serialize**:
  - `Controls/Control.cs` — T-2.2, T-2.3, T-2.5 (serialize in that order).
  - `Theming/ThemeTokens.cs` — T-2.2, T-2.6 (serialize).
  - `Layout/StackLayout.cs` — T-2.3 only (T-2.4 became the deferred T-7.3 at the end of the plan).
  - All `DataGrid*.cs` tasks (T-2.7, T-2.8, T-2.9, T-4.1–T-4.7) — serialize; T-2.7 → T-2.8 → T-2.9 first.
  - `Controls/Carousel.cs` — T-3.7 → T-3.8 → T-3.9.
  - `Controls/Drawer.cs` (also contains `Sheet`) — T-6.12 → T-6.13 → T-6.14 → T-6.15.
  - `Controls/WindowDialog.cs` — T-6.7 → T-6.8 → T-6.9 → T-6.10 → T-6.11.
  - `Dialogs/FileBrowserView.cs` — T-6.16 → T-6.17 → T-6.19 → T-6.20 → T-6.22 (T-6.18, T-6.21, T-6.23 touch
    neighbours and can interleave).
  - Each demo page file is a shared resource — two tasks editing the same `Demos/*.cs` serialize even when the
    control files are disjoint (worst offenders: `MediaDemos.cs`, `SelectionDemos.cs`, `ButtonsDemos.cs`,
    `DataDemos.cs`, `ModalDemos.cs`, `FeedbackDemos.cs`).
- **Critical path:** T-1.2 → T-1.3 → T-3.1 → T-3.2/T-3.3 (the Image control), and
  T-2.7 → T-2.8 → T-4.3 (composite inline editors). Everything else fans out around those two spines.
- Pure demo tasks (all haiku demo tasks) have no code dependencies and can run any time after their control's
  behaviour tasks land.

---

## Phase 1 — Imaging foundations

The `Image` control, Avatar images, ImageView size modes and the file-dialog preview all sit on these five tasks.

- [ ] **T-1.1 — RecordingDrawingContext: record image draws** · serves Image-1/3/4, Avatar-2, ImageView tests · **sonnet**
  - **Files:** `tests/Darkraise.Tests/Win32UI/RecordingDrawingContext.cs`.
  - **Approach:** override `DrawImageData` and `DrawRetainedBitmap` (both currently fall through to the
    `IDrawingContext` no-op defaults) and add an `Images` record list beside the existing
    `Rects`/`Clips`/`RoundedClips`/`Texts`/`Shadows` — capture dest rect, source rect (retained path), pixel
    W/H, interpolation, opacity. Keep record shapes consistent with the existing lists.
  - **Demo:** none (test infrastructure only — exempt from the demo rule).
  - **Tests:** a self-test asserting both ops record; existing suites must be unaffected.
  - **Depends:** none. **Model why:** single test-fake file, existing pattern to copy, but the record shape is
    consumed by ~10 later tasks so it needs care beyond mechanical.
  - **Accept:** headless tests can assert where an image was blitted; full suite green.

- [ ] **T-1.2 — GDI+ in-memory decode + DIB converter** · `Image-1` (bytes/resource/clipboard enabler), `Image-4` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Core/NativeMethods.Gdiplus.cs`, `src/Darkraise.Win32UI/Graphics/ImageDecoder.cs`,
    new `src/Darkraise.Win32UI/Graphics/DibConverter.cs`, `tests/Darkraise.Tests/Win32UI/ImageDecoderTests.cs`.
  - **Approach:** add `[LibraryImport]` partials for `SHCreateMemStream` (shlwapi.dll, returns IStream*) and
    `GdipLoadImageFromStream` (gdiplus.dll) — plain P/Invokes, no COM wrapper (the IStream is handed straight to
    GDI+; `Marshal.Release` it after). Add `ImageDecoder.Decode(ReadOnlySpan<byte> data, int maxDim)` beside the
    file overload, reusing the identical `PixelFormat32bppPARGB` + `GdipBitmapLockBits` readback. Add a packed
    CF_DIB → premultiplied-BGRA converter handling 24 vs 32 bpp, bottom-up vs top-down `biHeight`, and
    straight→premultiplied alpha (mirror the inverse at `Graphics/HIconFactory.cs:101-120`).
  - **Demo:** none yet (consumed by T-3.1/T-3.2; demo lands there).
  - **Tests:** ImageDecoderTests — decode a generated PNG byte[] round-trip; DIB converter cases for 24bpp,
    32bpp straight-alpha, bottom-up and top-down orientations (synthesised headers, no asset files).
  - **Depends:** none. **Model why:** native interop + alpha/stride math — classic off-by-one territory; NativeAOT
    `[LibraryImport]` house style must hold.
  - **Accept:** byte[] decode works for PNG/JPEG/BMP/GIF; DIB converter passes all orientation/bpp cases.

- [ ] **T-1.3 — `ImageSource` abstraction** · `Image-1` core · **fable**
  - **Files:** new `src/Darkraise.Win32UI/Graphics/ImageSource.cs`, new
    `tests/Darkraise.Tests/Win32UI/ImageSourceTests.cs`.
  - **Approach:** public sealed `ImageSource : IDisposable` — the single decode + GPU-residency owner both `Image`
    and `Avatar` (and later ImageView) hold. Factories: `FromFile(path, maxDim = 4096)`, `FromBytes`,
    `FromStream`, `FromResource(Assembly, name)` (via `Assembly.GetManifestResourceStream` — caller-supplied
    assembly, never reflective discovery), `FromClipboard()` (via `Darkraise.Automation.Input.Clipboard`
    `ContainsImage`/`GetImageBytes` + T-1.2's DIB converter), `static async Task<ImageSource?> FromUrlAsync(url, ct)`.
    Holds the CPU premultiplied-BGRA shadow + W/H; lazily creates a `RetainedBitmap` from the paint context via
    `IDrawingContext.CreateRetainedBitmap`; subscribes `ContentLost` and re-uploads from the shadow (the framework
    keeps no copy — `D2DRenderTargetManager.cs:123-125`). Never route drawing through `DrawImageData` — its
    one-entry reference-keyed cache re-uploads every frame with 2+ images (proven by
    `tests/Darkraise.Tests/Win32UI/D2DImageCacheTests.cs`). XML-doc the premultiplied-alpha contract loudly.
  - **Demo:** none directly (T-3.3 showcases every factory).
  - **Tests:** ImageSourceTests — factory decode paths headless (CPU side); ContentLost re-upload contract via a
    fake context; dispose semantics. GPU path rides `RetainedBitmapPaintContractTests` precedent.
  - **Depends:** T-1.2. **Model why:** this is THE abstraction of the plan — device-loss, VRAM budget
    (`maxDimension` cap; `RetainedBitmap.ValidateDimensions` enforces the device max), threading (URL → UI
    marshal), and three consumers. Wrong shape here is expensive everywhere.
  - **Accept:** all factories produce drawable sources; simulated device loss restores pixels; no per-frame uploads.

- [ ] **T-1.4 — `BoxStyle.ClipContent` + renderer honour + ImageView clip fix** · `ImageView-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Graphics/BoxStyle.cs`, `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs`,
    `src/Darkraise.Win32UI/Controls/Marquee.cs`, `src/Darkraise.Win32UI/Controls/Swap.cs`,
    `src/Darkraise.Win32UI/Controls/ImageView.cs`, `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs`.
  - **Approach:** add `bool ClipContent` (default **false**) to the public `BoxStyle` struct (include it in
    `Equals`/`GetHashCode`); in `VisualTreeRenderer` Step 4 (`:72-74`), bracket `node.OnPaintContent` in
    `SaveState`/`SetClip(contentArea)`/`RestoreState` when set — safe under ambient clips because the D2D clip
    stack is a true stack (`Direct2DDrawingContext.cs:50/:723/:897/:702-721`). Set it from
    `ImageView.ComputeBoxStyle` (fixes the zoom-overflow bug — the checkerboard well clips too) and replace the
    hand-rolled `SaveState/SetClip/RestoreState` brackets in `Marquee.OnPaintContent` (`:71-75`) and
    `Swap.RenderContent`'s outer clip where applicable, so one declarative mechanism replaces three copies.
  - **Demo:** MediaDemos ImageView zoom section — add an adjacent sibling control and zoom past 1: the image must
    stay inside the ImageView box.
  - **Tests:** `ImageViewTests` — copy the template `MarqueeTests.OnPaintContent_ClipsScrollingTextToTheContentArea`
    (the `Clips` list already records; no T-1.1 dependency); `MarqueeTests` must stay green after migration.
  - **Depends:** none. **Model why:** public struct + renderer hot path + three control migrations — visual
    correctness risk across every control that paints content.
  - **Accept:** zoomed ImageView never paints outside its bounds; Marquee/Swap behaviour unchanged; suite green.

- [ ] **T-1.5 — `ImageSizeMode` enum + fit geometry helper** · `Image-3` foundation, serves `FileDialogs-3`, `Avatar-2` · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/ImageSizeMode.cs`, new
    `src/Darkraise.Win32UI/Graphics/ImageFit.cs`, new `tests/Darkraise.Tests/Win32UI/ImageFitTests.cs`.
  - **Approach:** top-level enum (cross-control, matching the `Overflow.cs`/`AnimationType.cs` precedent — do NOT
    collide with `Layout.GridSizeMode` or `StackAlign.Stretch`): `Fit` (contain, default), `Fill` (cover, crop),
    `Stretch`, `FitWidth`, `FitHeight`, `None` (1:1 centred), `ScaleDown` (Fit but never upscale — the
    FileDialogs-3 semantics, CSS `object-fit: scale-down`). Pure static helper
    `ImageFit.Compute(mode, imgW, imgH, boxW, boxH) → (dest RectangleF, src RectangleF)` so every consumer shares
    one geometry. Note which modes overflow the box (Fill, FitWidth/FitHeight one axis) — consumers pair with
    `ClipContent` (T-1.4). Pair with the already-public `BitmapInterpolation` as the sampling axis.
  - **Demo:** none directly (T-3.3 renders all modes side by side).
  - **Tests:** ImageFitTests — exact rect maths per mode incl. ScaleDown's ≤1 clamp, degenerate 0-size inputs.
  - **Depends:** none. **Model why:** well-scoped pure geometry with exhaustive table-driven tests.
  - **Accept:** helper covers all 7 modes with pinned maths; no consumer computes fit locally after Phase 3.

---

## Phase 2 — Control-seam foundations

- [ ] **T-2.1 — `ControlSize` ramp + CheckBox reference implementation** · `CheckBox-2` · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/ControlSize.cs`, `src/Darkraise.Win32UI/Controls/CheckBox.cs`,
    `src/Darkraise.Win32UI/Draml/DramlRegistry.cs` (+ generator schema pair),
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`.
  - **Approach:** new `enum ControlSize { Sm, Md, Lg }` (do not reuse `ButtonSize` — actions.md-scoped — or
    `Theming.FontSize`). On CheckBox: `Size` property + one private `SizeMetrics()` lookup (indicator 14/18/22,
    gap, font size) modelled on `Button.SizeMetrics` (`Button.cs:81-87`) — measure AND paint read the same lookup
    (the rule at `Button.cs:77-80`). The existing `IndicatorSize`/`IndicatorGap` 0-sentinels stay the manual
    override that beats the ramp — swap only their fallback from the constant to the lookup (zero-break). The
    label font `Tokens.FontSizeMd` hardcoded at `:377`/`:206` moves into the lookup. `Md` must reproduce today's
    18px byte-for-byte.
  - **Demo:** SelectionDemos CheckBox page — Sm/Md/Lg row + a manual `IndicatorSize` override beating the ramp.
  - **Tests:** `CheckBoxHoverTests`/`CheckBoxThreeStateTests` stay green; new ramp Theory copied from
    `ButtonSizeRampTests.cs`.
  - **Depends:** none. **Model why:** enum + lookup with an explicit template; the only trap (measure/paint font
    agreement) is named.
  - **Accept:** Md pixel-identical to today; Sm/Lg scale indicator + glyph + font; override wins.

- [ ] **T-2.2 — Read-only visual recipe (token + renderer + Control flag)** · foundation for `CheckBox-1`, `ComboBox-2`, `DataGrid-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs`, `src/Darkraise.Win32UI/Controls/Control.cs`,
    `src/Darkraise.Win32UI/Graphics/VisualTreeRenderer.cs`, `tests/Darkraise.Tests/Win32UI/DisabledDimTests.cs`.
  - **Approach (per D8):** add `float ReadOnlyOpacity => 0.72f` beside `DisabledOpacity` (`ThemeTokens.cs:126`);
    add `protected internal virtual bool IsReadOnlyVisual => false` on `Control`, consulted in
    `VisualTreeRenderer.RenderBoxModel` immediately after the `!node.Enabled` branch (`:62-67`) so read-only dims
    through the SAME single opacity layer (`Enabled` stays true — focus/hit-testing unaffected; each control gates
    only its own mutation). Extend DisabledDimTests' invariant to cover the new layer (one mechanism, two
    constants). Existing behavioural-only `IsReadOnly` on TextBox/DataGrid/CodeDisplay must NOT silently gain the
    dim — they keep `IsReadOnlyVisual => false` until a deliberate decision.
  - **Demo:** none directly (each consumer task ships its own showcase).
  - **Tests:** renderer test: flagged node renders at 0.72 opacity; ThemeTokens addition ripples —
    `ThemeTokenTests`, `PresetTests`, `TokenGalleryCoverageTests` checked in the same commit.
  - **Depends:** D8. **Model why:** public `ThemeTokens` record change + renderer hot path + a pinned invariant
    test that must be extended, not weakened.
  - **Accept:** one dim mechanism, two opacities; no per-control recolor branch anywhere.

- [ ] **T-2.3 — Cross-axis stretch opt-out seam + `Button.FullWidth`** · `Button-2`, foundation for `Button-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Control.cs`, `src/Darkraise.Win32UI/Layout/StackLayout.cs`,
    `src/Darkraise.Win32UI/Controls/Button.cs`, `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`;
    audit `Layout/DockLayout.cs`, `Layout/GridLayout.cs`, `Layout/UniformGridLayout.cs` (read-only unless they
    stretch the same way — FlowLayout already shrink-wraps).
  - **Approach:** `protected internal virtual bool StretchesCrossAxis => true` on Control, honoured by
    `StackLayout.Arrange` (`:165-171`) — a child returning false gets `desiredCross` even under
    `StackAlign.Stretch`. `public bool FullWidth { get; set; }` on Button wired as
    `StretchesCrossAxis => FullWidth` **but in this task Button's base value stays true** (no visual change yet —
    the flip is the deferred T-7.3). Verify FullWidth composes with the explicit-size early return
    (`Button.cs:502-503`) and
    that ButtonGroup's own `PerformLayout` ignores it on segments. Do NOT touch the 64px min-text-width clamp
    (`Button.cs:515-519`) — it is a pinned actions.md rule.
  - **Demo:** ButtonsDemos — a `FullWidth = true` showcase in a fixed-width column.
  - **Tests:** `StackLayoutTests` — seam honoured; `ButtonSizeRampTests` untouched.
  - **Depends:** none. **Model why:** layout-manager seam with app-wide blast radius if mis-staged; the audit
    requires judgment.
  - **Accept:** zero visual change anywhere; FullWidth demo stretches; seam covered by tests.

> **T-2.4 was moved to [T-7.3](#t-73) (end of plan) by user decision D9 on 2026-07-22.** Phase 2 ships only the
> opt-in half (T-2.3); the default flip is deferred for a later review. Nothing in Phases 2–6 depends on it.

- [ ] **T-2.5 — `Control.AllowsChromeOverrides` seam** · foundation for `CodeDisplay-3` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Control.cs`, `tests/Darkraise.Tests/Win32UI/BoxStyleTests.cs`.
  - **Approach:** `protected virtual bool AllowsChromeOverrides => true`, consulted in the private
    `BuildBoxStyle` (`Control.cs:728`) so `ApplyBorderOverrides` (`:739-756`) is skipped when false (quiet
    ignore — matches codebase style; no throw). No control opts out in this task.
  - **Demo:** none (no behaviour change until T-5.23 consumes it).
  - **Tests:** BoxStyleTests — override honoured/ignored per flag.
  - **Depends:** none. **Model why:** small single-seam change with an existing private call site.
  - **Accept:** seam exists, default true, zero behaviour change.

- [ ] **T-2.6 — `ThemeTokens.SelectionFillFor(ColorSet)`** · foundation for `Treeview-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Theming/ThemeTokens.cs`,
    `tests/Darkraise.Tests/Win32UI/SelectionFillRecipeTests.cs`.
  - **Approach:** instance helper applying the exact `SelectionFill` recipe (base @ 14%, α36) to `set.Base`;
    `SelectionFillFor(Primary)` must equal `SelectionFill` (pin it). Extend — do not loosen —
    SelectionFillRecipeTests / `DataSurfaceSelectionFillTests`.
  - **Demo:** none directly (T-4.9 showcases).
  - **Depends:** T-2.2 first if same-file edits collide (serialize on ThemeTokens.cs). **Model why:** one helper +
    recipe-test extension.
  - **Accept:** helper pinned equal to the existing token for Primary; recipe tests extended.

- [ ] **T-2.7 — Hosted-control slot extraction** · foundation for `DataGrid-4` hit parity, `ListBox-3`, `DataGrid-1d` · **opus**
  - **Files:** new `src/Darkraise.Win32UI/Controls/HostedControlSlot.cs` (internal),
    `src/Darkraise.Win32UI/Controls/DataGrid.CellHost.cs`, `src/Darkraise.Win32UI/Controls/TreeView.Hosting.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridCellControlTests.cs`, `TreeViewHostingTests.cs`.
  - **Approach:** extract the verbatim-duplicated machinery (realized-instance map, captured size intent,
    `HostedFit`, `RenderHostedControl` via `VisualTreeRenderer.Render`, hit + local-coordinate mapping,
    prune/detach/dispose — `DataGrid.CellHost.cs:100-169` ≡ `TreeView.Hosting.cs:55-123`) into one internal
    helper; DataGrid and TreeView delegate to it. **Pure refactor — zero behaviour change**; the padding change
    is T-2.9 and the third consumer is T-4.10.
  - **Demo:** none (no behaviour change).
  - **Tests:** both existing hosting suites stay green unmodified — that IS the acceptance test.
  - **Depends:** none. **Model why:** render+hit-test coupling across two controls; a drift here desyncs clicks.
  - **Accept:** one implementation, two delegating consumers, suites green untouched.

- [ ] **T-2.8 — Shared themed inline-editor host** · `DataGrid-1c`, `Treeview-3` · **fable**
  - **Files:** new `src/Darkraise.Win32UI/Controls/InlineEditorHost.cs`,
    `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, `src/Darkraise.Win32UI/Controls/TreeView.Editing.cs`,
    `src/Darkraise.Win32UI/Controls/TextBox.cs`, `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridCellEditingTests.cs`, `TreeViewRenameTests.cs`,
    `TreeViewRenameAlignmentTests.cs`.
  - **Approach:** both editors are ALREADY framework TextBoxes (`DataGrid.Editing.cs:355`,
    `TreeView.Editing.cs:42`) — the defect is that `InlineHost` mode shows a raw native EDIT with `WS_BORDER`
    (`TextBox.cs:495`, `:880`) and no theme chrome. Build one "open a themed editor over this rect" host that
    applies the `docs/win32ui/design/data.md:35-37` recipe: `CellSm` height, `SpacingXs` inset, 1px `BorderFocus`
    outline, `SurfaceRaised` fill. Recommended shape (survey option b): keep `InlineHost` for native caret /
    clipboard / double-click behaviour, paint the chrome behind the EDIT in the owner's paint pass, shrink the
    arranged rect, and drop `WS_BORDER` for inline-hosted boxes. The host must ALSO support hosting a composite
    (non-native-EDIT) control rendered through the T-2.7 slot — that is what T-4.3 (NumberInput) and T-6.19
    (file-dialog new-folder row) consume. TreeView rename and DataGrid text editing both migrate here.
  - **Demo:** DataDemos inline-editing section — the text editor now visibly themed (screenshot-different);
    TreeView rename showcase likewise.
  - **Tests:** existing editing/rename suites stay green; new chrome assertions where headless-visible. Note the
    native EDIT is never created headless (`DataGrid.Editing.cs:373-377`) — **manual demo verification required**,
    say so in the commit.
  - **Depends:** T-2.7. **Model why:** the highest-leverage and highest-risk seam in the data scope — native HWND
    interplay, focus handoff through `InputRouter` (`_focusRedirectedDuringMouseDown`, `InputRouter.cs:193-211`),
    two existing consumers plus two future ones; a wrong shape here is expensive.
  - **Accept:** DataGrid text editor and TreeView rename render the data.md chrome; native text behaviour
    (double-click select, clipboard, context menu) preserved; both suites green.

- [ ] **T-2.9 — DataGrid cell/header padding model** · `DataGrid-4`, `DataGrid-5`, `DataGrid-7` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.cs`, `DataGrid.CellHost.cs`, `DataGrid.HeaderHost.cs`,
    `DataGrid.Editing.cs`, `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridCellControlTests.cs`, `DataGridHeaderControlTests.cs`,
    `DataGridAlignmentTests.cs`.
  - **Approach:** one private `Rectangle CellContentRect(...)` = CellRect inset by the effective horizontal
    padding, consumed by **all three** hosted-cell sites (`DataGrid.cs:636` render, `CellControlHit`,
    `CellControlLocal`) so render and hit-test cannot drift; inset `HeaderControlFit`'s Left branch
    (`DataGrid.HeaderHost.cs:119-131`) + `HeaderControlHit` together. Add `public int? CellPadding` (null →
    `Tokens.SpacingMd`, staying density-driven) and `public int? HeaderPadding` (falls back CellPadding →
    SpacingMd); `CellPaddingH` becomes instance (`CheckboxGlyphX` de-statics — all private). Do NOT double-inset
    the grid-managed selection column (`PaintSelectAllHeader` path). Note the override also changes what
    `DataGridCellPaintContext.Padding`/`DataGridHeaderPaintContext.Padding` report to custom painters.
  - **Demo:** DataDemos hosted-ToggleSwitch section (the reported case) + a `CellPadding` knob row + the
    custom-headers checkbox now inset.
  - **Tests:** hosted geometry pins updated; NEW parity assertion: hit rect == render rect for hosted cells and
    headers.
  - **Depends:** T-2.7 (same files; serialize after). **Model why:** well-scoped single control, every call site
    enumerated; the one risk (hit/render sync) is structurally removed by the shared rect.
  - **Accept:** hosted cells and headers respect density padding; overrides work; clicks land exactly on visuals.

- [ ] **T-2.10 — `RowWindow` helper + public viewport knobs** · `VirtualizedDropdownMenu-1` (steps 2–3), `ListBox-1`, `ComboBox-1`, MultiSelect · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/Scrolling/RowWindow.cs`; adopt at the seven windowing sites
    (`TreeView.cs:299`, `ListBox.cs:319`, `DataGrid.cs:587`, `MultiSelect.cs:785`, `ComboBox.cs:530`,
    `CascadeLevelRows.cs:210`, `MenuItemsView.cs:87`); `src/Darkraise.Win32UI/Controls/ComboBox.cs`,
    `MultiSelect.cs` (public `MaxVisibleItems`, default 8, naming per `DropdownMenu.MaxVisibleItems`).
  - **Approach:** `RowWindow.Compute(offset, viewportH, rowH, count) → (first, last)` — pure refactor of seven
    copies of off-by-one-prone maths, zero behaviour change; then expose the missing public knobs. ComboBox's
    `MaxVisibleRows` feeds `VisibleHeight`/`MeasureOverride` which the Popover measures — a runtime change must
    re-measure an open popover (`SyncContentSize`).
  - **Demo:** none here (T-4.11 ships the large-list showcases).
  - **Tests:** RowWindow unit Theories (edges: offset 0, partial rows, overscan +1); the seven consumers' existing
    scrollbar/wheel suites stay green.
  - **Depends:** none (DataGrid site serializes with the T-2.x DataGrid cluster). **Model why:** mechanical-plus —
    seven sites with slightly different local variable shapes need care, not invention.
  - **Accept:** one windowing implementation; knobs public on ComboBox/MultiSelect; suites green.

- [ ] **T-2.11 — Work-area (taskbar-aware) placement helper** · `NotificationBanner-1` · **sonnet**
  - **Files:** new helper beside `src/Darkraise.Win32UI/Core/` consumers (e.g. `Core/ScreenArea.cs`),
    `src/Darkraise.Win32UI/Controls/NotificationBanner.cs`, `src/Darkraise.Win32UI/Dialogs/MessageDialog.cs`,
    `src/Darkraise.Win32UI/Dialogs/DialogModalHost.cs`, `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`.
  - **Approach:** small static helper returning the monitor work area via `MonitorFromWindow` +
    `GetMonitorInfo` → `MONITORINFO.rcWork` (already declared and used at `PopoverPositioner.cs:57`,
    `Window.cs:1366`). Swap the three raw `SM_CXSCREEN`/`SM_CYSCREEN` sites. The work area is already in physical
    screen coordinates — do NOT re-apply `DpiUtil.ToPhysical` in `PositionBanners`. Keep the helper outside the
    pure `NotificationLayout.Place` function (its tests feed synthetic sizes).
  - **Demo:** FeedbackDemos banner section — bottom-right persistent banner showcase noting it clears the taskbar
    (manual visual check; headless cannot see the taskbar).
  - **Tests:** NotificationTests stay green; helper unit-tested for rect pass-through.
  - **Depends:** none. **Model why:** contained native-API swap with a named double-DPI trap.
  - **Accept:** bottom-anchored banners sit above the taskbar on the primary and secondary monitors.

- [ ] **T-2.12 — `BorderOptionsShowcase` pill opt-out** · `DataGrid-9`, `Treeview-4`, `ListBox-2`, `Calendar-2` · **haiku**
  - **Files:** `samples/Darkraise.Win32UIDemo/ComponentDemos.cs` (`:164-185`),
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs` (`:1522`, `:2403`),
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs` (`:779`),
    `samples/Darkraise.Win32UIDemo/Demos/DateTimeDemos.cs` (`:674`).
  - **Approach:** add `int? pillRadius = 999` parameter to `BorderOptionsShowcase(Func<Control> make)`; when null,
    drop BOTH the live `Variant(c => c.CornerRadius = 999)` (`:182`) and the matching snippet line (`:178`). Pass
    `null` at exactly the four named call sites. Do not touch the ~20 other callers.
  - **Demo:** is the demo change.
  - **Tests:** none (demo-only); demo app builds and the four pages render without the pill variant.
  - **Depends:** none. **Model why:** fully-specified mechanical edit, five files, zero ambiguity.
  - **Accept:** pill variant gone from DataGrid/TreeView/ListBox/Calendar pages only.

---

## Phase 3 — Media & display controls

- [ ] **T-3.1 — New `Image` control (core)** · `Image-1` (file/bytes/stream/resource), `Image-3`, `Image-4` · **opus**
  - **Files:** new `src/Darkraise.Win32UI/Controls/Image.cs`, `src/Darkraise.Win32UI/Builder/View.cs` (+ new
    `Builder/ImageBuilder.cs`), `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `src/Darkraise.Win32UI.Generators/DruiSchema.xsd`, `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs`,
    new `tests/Darkraise.Tests/Win32UI/ImageControlTests.cs`.
  - **Approach:** a passive display primitive (the `<img>`; ImageView stays the interactive inspector — do NOT
    merge or rebase ImageView). `public ImageSource? Source` (T-1.3), `public ImageSizeMode SizeMode = Fit`
    (T-1.5 geometry helper), `BitmapInterpolation Interpolation`, `MaxDecodeDimension` default 4096. Paint via
    `DrawRetainedBitmap` (source sub-rects give Fill/None cropping); `BoxStyle.ClipContent = true` for the
    overflowing modes (T-1.4). `MeasureOverride`: explicit sizes win; one explicit derives the other from aspect;
    otherwise natural size capped to available. Dispose owned source on `OnDisposing` (document ownership: the
    control disposes a source it created via convenience setters; a caller-supplied `ImageSource` is
    caller-owned). XML docs state the premultiplied contract. Also add the missing `View.ImageView(...)` factory
    while in `View.cs` (parity gap the survey flagged).
  - **Demo:** minimal placeholder section (full page is T-3.3).
  - **Tests:** ImageControlTests via T-1.1's `Images` list — blit rect per SizeMode, clip present for
    Fill/FitWidth/FitHeight, measure rules; Draml parity test green.
  - **Depends:** T-1.1, T-1.3, T-1.4, T-1.5. **Model why:** new public control + Builder + Draml + generator
    schema in one atomic change; measure/paint/clip interplay.
  - **Accept:** all sources render; all size modes geometrically correct headless; parity tests green.

- [ ] **T-3.2 — `Image` clipboard + URL sources** · `Image-1` (clipboard, URL) · **opus** · gated D13
  - **Files:** `src/Darkraise.Win32UI/Controls/Image.cs`, `src/Darkraise.Win32UI/Graphics/ImageSource.cs`,
    `tests/Darkraise.Tests/Win32UI/ImageControlTests.cs`.
  - **Approach:** `TryLoadClipboard()` via `ImageSource.FromClipboard` (Darkraise `Clipboard.ContainsImage`/
    `GetImageBytes` → T-1.2 DIB converter — CF_DIB carries straight alpha; the converter premultiplies);
    `async Task<bool> LoadUrlAsync(Uri, CancellationToken ct = default)` — BCL `HttpClient` fetch off-thread,
    decode, then marshal the source swap through `MessageLoop.BeginInvoke` (idiom at `RetainedBitmap.cs:61-64`);
    cancellation drops the result silently; failures return false, never throw into the message loop.
  - **Demo:** rides T-3.3 (paste button + explicit URL button).
  - **Tests:** URL path with an injected byte provider (no live network in tests); clipboard headless via injected
    bytes; a cancellation race test.
  - **Depends:** T-3.1, D13. **Model why:** async-to-UI-thread marshalling + native clipboard formats.
  - **Accept:** paste renders a clipboard screenshot; URL loads behind the demo button; cancel-safe.

- [ ] **T-3.3 — Image demo page (sources, formats, size modes, alpha)** · `Image-5`, `Image-2` (proof), `Image-4` (proof) · **sonnet**
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs`; optionally a small embedded PNG resource in
    `samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj` for the resource showcase.
  - **Approach:** new `Entry` slotted BEFORE ImageView (IconKind other than `Image` — e.g. `Images`), built on the
    house `stack.Add(Section(heading, verbatim-snippet, control))` pattern. Sections: each source — temp file
    written at runtime (with cleanup), embedded resource, clipboard paste button, URL behind an explicit button
    (never auto-load; the demo must not hard-require network); every `ImageSizeMode` side by side inside a
    visible bounding Border so crop/letterbox reads; format proof — PNG/JPEG/BMP/GIF via generated temp files
    (the repo ships NO image assets; `MakeDisksImage`/`MakeGradientImage` are the precedent); alpha over a
    non-neutral background reusing `MakeDisksImage`; NearestNeighbor vs Linear comparison.
  - **Tests:** `ImageDecoderTests` gains per-format decode cases (generated files); `DramlTests`/`BuilderTests`
    cover the new factory/registration.
  - **Depends:** T-3.1, T-3.2. **Model why:** substantial multi-section demo with temp-file lifecycle; the pattern
    exists but the content is broad.
  - **Accept:** page renders every source and mode; no network needed to open the page; temp files cleaned up.

- [ ] **T-3.4 — ImageView adopts `ImageSizeMode` + full-viewer showcase** · `ImageView-2` (+ enables FileDialogs-3) · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/ImageView.cs`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs`, `tests/Darkraise.Tests/Win32UI/ImageViewTests.cs`.
  - **Approach:** `public ImageSizeMode SizeMode { get; set; } = ImageSizeMode.Fit` — the default preserves
    shipped behaviour exactly; `Zoom` stays defined relative to the mode's base scale (document it). `ScaleDown`
    supplies the never-upscale semantics FileDialogs-3 needs. Then the "Full viewer" demo section: an Open
    button via the file dialog (`FileDialogs.OpenFileAsync` — coordinate with Phase 6; bind late), a
    `LoadFile` false-return guard showing an error Label, a caption `$"{view.ImageWidth} x {view.ImageHeight}"`
    BELOW the view per media-motion.md, and the existing zoom/pan/AlphaOnly/checkerboard controls wired to one
    view. Do NOT showcase `PixelPerfect` as functional — it is documented inert (`ImageView.cs:35-36`) until a
    RetainedBitmap migration (out of scope here).
  - **⚠ BLOCKER FOUND IN T-1.5 (2026-07-22) — read before starting.** `ImageSizeMode.Fill` is a **source-crop**
    mode: `ImageFit.Compute` returns `Dest == (0,0,boxW,boxH)` and narrows the *source* rectangle. But ImageView
    draws through `IDrawingContext.DrawImageData` (`IDrawingContext.cs:206-215`, called at `ImageView.cs:223`),
    whose signature is `(byte[] bgraPremultiplied, int w, int h, float dx, float dy, float dw, float dh, float
    opacity)` — **there is no source rectangle**. So `Fill` is literally unrenderable on ImageView's current
    raw-pixel path. Pick one, do not silently re-implement fit locally (the acceptance criterion forbids it):
    (a) add a source-rect overload to `DrawImageData` and implement it in `Direct2DDrawingContext` +
    `RecordingDrawingContext`; (b) migrate ImageView to `ImageSource`/`DrawRetainedBitmap` — which also
    un-blocks the `PixelPerfect` flag noted above as inert, but is a larger change than this task's model tier
    assumes; or (c) convert to the overflow-dest form at the call site, derivable from the returned pair as
    `scale = boxW / src.Width`, `dest' = (-src.X * scale, -src.Y * scale, imgW * scale, imgH * scale)` with the
    full source, paired with `ClipContent` (T-1.4). Option (c) is the smallest and keeps this task at `sonnet`;
    (b) is the architecturally right end state and should be raised with the user if chosen, since it changes
    the task's size.
  - **Tests:** ImageViewTests — SizeMode geometry via T-1.1; default-mode pins unchanged.
  - **Depends:** T-1.5, T-1.4; the demo half binds to Phase 6's file-dialog entry point late.
  - **Model why:** the mode-times-zoom interaction is subtle but fully specified.
  - **Accept:** default pixel-identical; ScaleDown never upscales; `Fill` renders correctly by one of the three
    routes above; the viewer showcase opens user images.

- [ ] **T-3.5 — Avatar image content** · `Avatar-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Avatar.cs`, `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs`,
    new `tests/Darkraise.Tests/Win32UI/AvatarTests.cs` (none exists today).
  - **Approach:** `public ImageSource? Source`. Precedence in `OnPaintContent`: Source → Initials → NEW Lucide
    `User` icon fallback via `IconPainter.Stroke` at 12/16/20px for Sm/Md/Lg (status.md anatomy). Image path:
    `ctx.SetClipRoundedRect(contentArea…, new CornerRadius(Tokens.RadiusPill))` (honoured by the D2D geometry
    layer), cover-fit via `ImageFit.Compute(Fill, …)` (a circular crop must fill, not letterbox), pop the clip.
    Respect the square self-cap in `ArrangeOverride` (`Avatar.cs:198-206`). `ResolveFill`/`ResolveForeground`
    untouched for the non-image cases.
  - **Demo:** StatusDemos Avatar page — image avatars (generated pixels) beside initials + the icon fallback.
  - **Tests:** AvatarTests — assert against `RoundedClips` (NOT `Clips`) + the T-1.1 `Images` record; fallback
    precedence.
  - **Depends:** T-1.3, T-1.5, T-1.1. **Model why:** contained once foundations exist; the rounded-clip recording
    trap is named.
  - **Accept:** circular image avatars; correct precedence; icon fallback matches spec sizes.

- [ ] **T-3.6 — `AvatarGroup` control** · `Avatar-1` · **opus**
  - **Files:** new `src/Darkraise.Win32UI/Controls/AvatarGroup.cs`, `src/Darkraise.Win32UI/Builder/View.cs`,
    `src/Darkraise.Win32UI/Draml/DramlRegistry.cs` (+ generator schema pair),
    `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs`, new `tests/Darkraise.Tests/Win32UI/AvatarGroupTests.cs`.
  - **Approach:** `AvatarGroup : ContainerControl` per status.md anatomy: horizontal overlap step
    `size - size/3` (Md 32 → ~11px), every stacked avatar gets a 2px host-surface ring (reuse the
    `GetInheritedBackground()` idea from `Badge.cs:358-359`), **leftmost paints on top** (arrange left-to-right,
    paint back-to-front via an explicit paint-order seam — hit-testing must stay consistent with visuals; Avatar
    is not focusable and interactivity belongs to a wrapping Button per spec, which bounds the risk), and a
    synthesised neutral `"+N"` overflow disc past `public int Max`. Sizes come from `Avatar.PixelSize`. Replace
    the demo's gap-based fake `BuildAvatarGroup()` (`StatusDemos.cs:1051`).
  - **Demo:** StatusDemos — stacked group Sm/Md/Lg + overflow `+N` + the ring over two host surfaces.
  - **Tests:** AvatarGroupTests — overlap arithmetic, paint order (draw-op sequence), overflow disc content.
  - **Depends:** none hard (image avatars inside the group need T-3.5). **Model why:** new public control with a
    z-order-versus-hit-test inversion — the classic subtle defect.
  - **Accept:** discs overlap by a third, leftmost on top, ring present, `+N` correct; parity tests green.

- [ ] **T-3.7 — Carousel dot-row bottom gap** · `Carousel-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Carousel.cs`, `tests/Darkraise.Tests/Win32UI/CarouselTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/ContainerDemos.cs`.
  - **Approach:** add a bottom pad (`Tokens.SpacingMd`, mirroring the gap above the dots — symmetry) threaded
    through the four sites that must agree: `DotRowReserve` (`:471`), the duplicated `y` formula in
    `GetIndicatorStripRect` (`:527`) and `ComputeDotRects` (`:543`) — extract ONE shared y helper while there —
    `GetDotHitStripRect`/`PerformLayout` follow from the reserve. Verify the deliberately forgiving hit strip
    still covers the painted dots after the shift.
  - **Demo:** ContainerDemos carousel — visible bottom gap in a framed showcase.
  - **Tests:** update `PerformLayout_ReservesDotRowHeight_SlidesFillRemainder` (`:193`) and
    `Dots_SitBelowSlideViewport_WithTokenColors_NoScrimPill` (`:217`); the single-slide test (`:205`) is
    unaffected.
  - **Depends:** none. **Model why:** four named formulas plus two named test moves.
  - **Accept:** dots sit `SpacingMd` above the bottom edge; hit strip covers them; suite green.

- [ ] **T-3.8 — Carousel dot width tween (in place)** · `Carousel-2` · **sonnet** · gated D1
  - **Files:** `src/Darkraise.Win32UI/Controls/Carousel.cs`, `docs/win32ui/design/containers.md`,
    `tests/Darkraise.Tests/Win32UI/CarouselTests.cs`, `samples/Darkraise.Win32UIDemo/Demos/ContainerDemos.cs`.
  - **Approach (D1 recommendation):** make `ComputeDotRects` (`:534-551`) interpolate each slot's width between
    the 6px circle and the 16x6 pill by the SAME `DotFadeEasedProgress` already driving the colour fade (no
    second clock; reduced motion collapses instantly via the existing `dotDur <= 0` jump at `:322-326`). The
    pill never travels between slots. Hit-testing (`HitTestDot` `:572-590`) uses the SETTLED geometry, not the
    tweening one. Amend containers.md's dot wording; rewrite
    `MidTransition_DotGeometryIsFixed_PillNeverTravelsBetweenDots` (`:284`) to assert width-tween-without-travel;
    extend `ReducedMotion_DotPillJumpsToPrimaryImmediately` (`:345`) to geometry.
  - **Demo:** ContainerDemos — a slowed showcase making the tween visible (per-showcase TransitionDuration only).
  - **Depends:** T-3.7 (same file), D1. **Model why:** single method + named tests + one doc paragraph.
  - **Accept:** width animates in place; travel still impossible; reduced motion instant; doc amended same commit.

- [ ] **T-3.9 — Carousel overlay dot placement** · `Carousel-3` · **opus** · gated D2
  - **Files:** `src/Darkraise.Win32UI/Controls/Carousel.cs`, `docs/win32ui/design/containers.md`,
    `tests/Darkraise.Tests/Win32UI/CarouselTests.cs`, `samples/Darkraise.Win32UIDemo/Demos/ContainerDemos.cs`.
  - **Approach (D2):** `public enum DotPlacement { Below, Overlay }`, default `Below` (today). Overlay:
    `DotRowReserve → 0` (slides fill the whole content box) and the dot row paints inside the viewport over a
    legibility scrim — REUSE the arrows' recipe (`Tokens.ScrimMediaRest/Hover` + the `[ThemeExempt]`
    `MediaScrimGlyph` at `:682-686`); never invent a third contrast-over-media treatment. Move the four coupled
    sites together (`PerformLayout` slot `:287`, `GetViewportArea` `:478`,
    `ComputeDotRects`/`GetIndicatorStripRect`, `GetDotHitStripRect`). Re-verify `ClaimsHitTestPoint`
    (`:595-602`) still wins the strip against the deepest slide child once the strip overlaps real media. Amend
    containers.md to document both placements.
  - **Demo:** ContainerDemos — an Overlay carousel over generated gradient media beside a Below one.
  - **Tests:** placement-parameterised geometry tests; the Below pins stay for the default.
  - **Depends:** T-3.7, T-3.8 (same file), D2. **Model why:** hit-test-over-media + scrim contrast + doc conflict.
  - **Accept:** Overlay fills all space with legible dots; Below unchanged as default; dot clicks always win.

- [ ] **T-3.10 — Marquee pause on hover** · `Marquee-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Marquee.cs`, `tests/Darkraise.Tests/Win32UI/MarqueeTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`.
  - **Approach:** `public bool PauseOnHover { get; set; }` + a private `_hoverPaused` set/cleared in
    `OnMouseEnter`/`OnMouseLeave` overrides (base first, then `Invalidate`). While paused, `OnFrameTick` skips
    the `_offset +=` advance but keeps ticking (simplest; costs one idle callback). **TRAP (named):** never
    route this through `IsScrolling` — its setter resets `_offset` to 0 (`:49-53`), which would snap the ticker
    to the start on every mouse-over. Reduced motion: the ticker already rests at 0 — hover-pause is a no-op.
  - **Demo:** FeedbackDemos marquee — a PauseOnHover showcase with instruction copy.
  - **Tests:** mirror the 8 existing registration-lifecycle tests for the new flag; `_offset` preserved across
    pause/resume.
  - **Depends:** none. **Model why:** small feature with the one trap explicitly fenced.
  - **Accept:** hover freezes in place, leave resumes from the same offset; all lifecycle tests green.

- [ ] **T-3.11 — Marquee custom control content** · `Marquee-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Marquee.cs`, `tests/Darkraise.Tests/Win32UI/MarqueeTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`.
  - **Approach:** `public Control? Content` copying the Swap non-child render recipe verbatim
    (`Swap.RenderContent`, `Swap.cs:304-347`): `IsVisualNode = true`, `OwnerWindow ??=`, Measure +
    `ArrangeOverride`, `IsHitTestVisible = false`, `ContainerControl.PropagateVisualMode` for containers,
    dispose-on-replace and in `OnDisposing` (mirror `Swap.cs:132`, `:369-376`). Per repeat copy inside the
    existing clip: translate + `VisualTreeRenderer.Render`. Wrap period = measured content width +
    `2 * Tokens.SpacingXl` (same as text). Precedence: Content wins over Text when both are set (document).
    Paint-only — input routing into a scrolling child is deliberately unsupported (document, as Swap does).
    Measure/arrange inside the paint pass must not trigger `RequestHostLayout` re-entrancy.
  - **Demo:** FeedbackDemos — a marquee of Badge + Icon + Label composites.
  - **Tests:** content measured per paint without layout re-entry; clip still bounds; dispose on replace; Text
    fallback intact.
  - **Depends:** T-3.10 (same file), T-1.4 (clip migration ordering). **Model why:** rendering one control
    instance N times per frame at different offsets is novel; lifecycle + re-entrancy risks.
  - **Accept:** an arbitrary control scrolls seamlessly; no leaks; hit-testing documented out of scope.

- [ ] **T-3.12 — Animate: widen Pulse opacity range** · `Animation-1` · **haiku**
  - **Files:** `src/Darkraise.Win32UI/Controls/Animate.cs` (`:201`),
    `samples/Darkraise.Win32UIDemo/Demos/MediaDemos.cs` (`:1283`).
  - **Approach ([0.30, 1.00] recommended):** change the Pulse arm to
    `0.65f + 0.35f * MathF.Cos(_progress * MathF.PI * 2)` behind a named private const; update the adjacent
    WPF-reference comment. Do NOT touch the reduced-motion static dim `0.7f` at `:197`
    (`AnimateMotionTests.cs:56` pins it and stays green).
  - **Demo:** MediaDemos Pulse cell — the copy states the [0.30, 1.00] range; pulse a filled Card so the swing
    reads.
  - **Tests:** existing AnimateMotionTests green; optionally a new pin on the live formula extremes.
  - **Depends:** none. **Model why:** one-line formula + demo copy, fully specified.
  - **Accept:** visibly deeper pulse; the reduced-motion pin untouched.

- [ ] **T-3.13 — Swap colour variants (`ThemeColor` axis)** · `Swap-1` · **sonnet** · gated D16
  - **Files:** `src/Darkraise.Win32UI/Controls/Swap.cs`, `tests/Darkraise.Tests/Win32UI/SwapTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`.
  - **Approach (D16):** `public ThemeColor Color { get; set; } = ThemeColor.Default` — folded into
    `ApplyFaceTint` (`:152-159`, tints both faces through the hook that already exists) and into
    `ComputeBoxStyle` for the Filled/Outlined chrome. Respect the `_onTintManaged`/`_offTintManaged` guard: an
    explicitly-coloured Icon face is never overwritten. `ThemeColor` (not `SemanticVariant`) because Swap
    already drives `Icon.Color` and D16 assigns glyph tinting to ThemeColor.
  - **Demo:** ButtonsDemos Swap — a colour row across the three style variants; a caller-tinted face proving the
    guard.
  - **Tests:** extend the 6 variant/chrome tests (`SwapTests.cs:209-273`); a guard-respect case.
  - **Depends:** D16. **Model why:** one property through two existing seams.
  - **Accept:** all ThemeColor values tint both faces + chrome; caller tints win; the hover ladder is intact.

- [ ] **T-3.14 — Badge affix-icon demo completion** · `Badge-1` · **haiku** · *(already implemented control-side)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs` (`BuildBadge`, near `:416`).
  - **Approach:** control work is ZERO — `Badge.Icon` / `IconPosition` (Leading/Trailing) / `IconSize` all ship.
    Add a Trailing section beside the Leading examples and an explicit-`IconSize` override row across Sm/Md/Lg.
    Do NOT imply overlay badges render icons — the property doc says inline pills only and `OnPaintContent`
    early-returns for overlay children.
  - **Tests:** none needed (BadgeTests already covers icon measurement).
  - **Depends:** none. **Model why:** pure showcase addition on the house Section pattern.
  - **Accept:** Trailing + IconSize demoed; page renders.

- [ ] **T-3.15 — Badge overlay space reservation** · `Badge-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Badge.cs`, `tests/Darkraise.Tests/Win32UI/BadgeTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs`.
  - **Approach:** opt-in `public bool ReserveOverlaySpace { get; set; }` — when set, inflate `MeasureOverride`
    by the overhang (`overlayW/2 + ring(2) + |OffsetX|`, likewise vertically, only on the sides the
    `BadgePosition` anchor touches — reuse `OverlaySize` (`:392-412`) so reservation and paint can never
    disagree) and shift the child arrangement by the same amount in `PerformLayout` (`AnchorPoint` derives from
    the child rect, so the anchor follows automatically — no anchor-math changes). ALSO set `PaintOnTop = true`
    on the badge wrapper so even unreserved badges win z-order against later siblings. **Default unchanged** —
    the zero-footprint contract is documented and pinned by three named tests (`:125`, `:153`, `:324`), which
    must stay green.
  - **Demo:** StatusDemos — a TIGHT row (the current spacious grid hides the bug): an unreserved badge
    overlapped by a sibling versus `ReserveOverlaySpace` fixing it.
  - **Tests:** new reservation-geometry cases; the three zero-footprint pins untouched.
  - **Depends:** none. **Model why:** measure/arrange math with an explicit no-drift reuse rule.
  - **Accept:** the opt-in stops the clobbering; the default is byte-identical; the demo shows both.

- [ ] **T-3.16 — Banner rounded variant + default flip** · `Banner-1` · **sonnet** · gated D3
  - **Files:** `src/Darkraise.Win32UI/Controls/Banner.cs`, `docs/win32ui/design/feedback.md`,
    `tests/Darkraise.Tests/Win32UI/BannerTests.cs`, `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`.
  - **Approach (D3):** `public enum BannerRounded { None, Sm, Md, Lg, Full }` + `ResolveRadius()` following the
    `Carousel.CarouselRounded` template (`Carousel.cs:29-37`, `:262-271`, incl. the `[ThemeExempt]` None-arm
    justification). Rounded: a uniform 1px ring (`BorderColor` + `BorderWidth = 1f`) +
    `Radius = new CornerRadius(ResolveRadius())`; `None`: today's bottom-hairline docked strip exactly.
    **Default = `Lg`** per D3. The setter goes through `InvalidateBoxStyle()` like `Variant`. Grep the showcase
    apps (`Win32UIShowcase`, `Win32UIDramlShowcase`) for docked-strip Banner usages and set `None` there
    explicitly. Amend feedback.md (rounded default; None documents the docked-strip case). Move
    `Strip_IsSquare_WithASingleBottomHairline_NoTopOrSideBorders` (`:60`) to the None variant.
  - **Demo:** FeedbackDemos Banner — rounded (default) versus `None` docked comparison; the page blurb already
    says "rounded" and finally becomes true.
  - **Depends:** D3. **Model why:** shipped template to copy + a named test move + a doc edit.
  - **Accept:** default rounded ring; None preserves the docked shape; doc amended in the same commit.

---

## Phase 4 — Data & selection controls

DataGrid tasks serialize after T-2.7 → T-2.8 → T-2.9 (same file cluster).

- [ ] **T-4.1 — DataGrid: edit-mode selection treatment** · `DataGrid-1a` · **sonnet** · gated D18
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs`, `DataGrid.cs`, `DataGrid.Editing.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridSelectionHighlightTests.cs`.
  - **Approach (D18):** promote `HasAnyEditableColumn()` (`DataGrid.Editing.cs:60`) to an internal
    `IsInlineEditable` state. When editable: `PaintSelectionFill` uses a derived dimmer tint
    (`Tokens.Primary.Base.WithAlpha(22)`, documented inline — never mutate `Tokens.SelectionFill`; the shared
    recipe is pinned by `SelectionFillRecipeTests`/`DataSurfaceSelectionFillTests`), and `DrawRows` additionally
    paints the focused CELL rect (`CellRect`) with the full recipe even in Row selection unit — reuse
    `DrawSelectionOutlines`' Cell shape, no second marker.
  - **Demo:** DataDemos inline-editing grid — copy calls out the dimmer row fill + always-on cell highlight.
  - **Tests:** extend the selection-highlight suite; the recipe suites stay untouched.
  - **Depends:** T-2.9 (file serialization), D18. **Model why:** contained paint-state change with named guards.
  - **Accept:** editable grids read dimmer with a crisp cell cue; non-editable grids byte-identical.

- [ ] **T-4.2 — DataGrid: combo column rest face** · `DataGrid-1b` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGridColumn.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridComboEditTests.cs`.
  - **Approach:** give `DataGridColumn.Combo<T,TOpt>` (`:366-393`) a DEFAULT `DisplayPaint` (assigned only when
    `DisplayPaint is null` — a consumer's `WithDisplay` keeps winning) reproducing the ComboBox trigger recipe:
    a 1px `Tokens.Border` rounded rect at `Tokens.RadiusMd` + `IconPainter.Stroke(IconKind.ChevronDown, …,
    Tokens.ForegroundMuted)` copied from `ComboBox.OnPaintContent` (`ComboBox.cs:143-162`). The `DisplayPaint`
    hook is already painted at rest and excluded from the Editable guard.
  - **Demo:** DataDemos — the combo column now visibly a combo at rest.
  - **Tests:** default-face draw ops; a WithDisplay-wins case.
  - **Depends:** T-2.9 (cluster). **Model why:** one default painter with a named precedence rule.
  - **Accept:** combo cells read as combos at rest; custom painters unaffected.

- [ ] **T-4.3 — DataGrid: NumberInput editor + numeric TextBox filter** · `DataGrid-1d` · **fable**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, `src/Darkraise.Win32UI/Controls/NumberInput.cs`,
    `src/Darkraise.Win32UI/Controls/TextBox.cs`, `src/Darkraise.Win32UI/Controls/DataGridColumn.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    new `tests/Darkraise.Tests/Win32UI/DataGridNumberEditTests.cs`.
  - **Approach:** the `BeginEditForKind` Number branch constructs
    `new NumberInput { ShowStepper = false, Step1 = column.NumberStep, Min = column.NumberMin, Max = column.NumberMax }`
    (those three column properties are currently DEAD — this wires them) hosted over the cell via the T-2.8
    host (NumberInput is a composite Panel — it needs the grid paint pass + mouse routing + focus handoff
    through `InputRouter`, exactly what the host provides; `NumberInput.ShowStepper`'s own doc names this use).
    Commit reads `NumberInput.Value`, not text parsing. For float columns: add a WM_CHAR-level character-filter
    capability to TextBox (digits, culture decimal separator, sign — an allowlist delegate; a new public
    capability) and expose it on the column. data.md:36 mandates "stepper hidden — arrow keys step".
  - **Demo:** DataDemos — an integer column with arrow-key stepping + a float column with the filter (typing
    letters visibly no-ops).
  - **Tests:** DataGridNumberEditTests — step/min/max wiring, committed value, filter allowlist. Headless limits
    noted (the native EDIT is never created without a window) — manual demo verification required for caret
    behaviour; say so in the commit.
  - **Depends:** T-2.7, T-2.8. **Model why:** the survey's highest-risk data item — composite hosting, focus,
    native-EDIT interplay, and a new TextBox capability in one change.
  - **Accept:** Number cells edit via NumberInput; Up/Down steps; clamped commit; float filter enforced.

- [ ] **T-4.4 — DataGrid: read-only checkbox/combo faces** · `DataGrid-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Editing.cs`, `DataGrid.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridReadOnlyTests.cs`,
    `DataGridCheckboxHoverContrastTests.cs`.
  - **Approach:** thread an `editable` flag into `DrawCheckboxGlyph` (`DataGrid.Editing.cs:113-143`) and the
    T-4.2 combo face; read-only cells use the D8 recipe (muted ink/border per D8's resolution — glyph-only
    painters use the muted ladder since the renderer layer applies per-control, not per-cell), NOT
    `DisabledOpacity`. The editable-path colours must not move (`DataGridCheckboxHoverContrastTests` pins exact
    hover fills).
  - **Demo:** DataDemos read-only grid + per-column read-only sections — checkbox/combo faces visibly calmer.
  - **Depends:** T-2.2, T-4.2, D8. **Model why:** flag-threading through named painters with a pinned guard suite.
  - **Accept:** read-only faces dimmer-but-legible; editable faces byte-identical.

- [ ] **T-4.5 — DataGrid: `ShowSelectionBorder`** · `DataGrid-3` · **haiku**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.Selection.cs`, `DataGrid.Editing.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridSelectionHighlightTests.cs`.
  - **Approach:** `public bool ShowSelectionBorder { get; set; } = true;` beside `ShowSelectionHighlight`
    (same guarded setter + `Invalidate()` shape at `DataGrid.Selection.cs:79-89`); add it to the
    `OnPaintForeground` early-return condition (`DataGrid.Editing.cs:184-208`). The fill is untouched. Purely
    additive.
  - **Demo:** DataDemos selection section — a border on/off pair.
  - **Tests:** one new toggle assertion in the highlight suite.
  - **Depends:** T-4.1 (cluster order). **Model why:** fully-specified additive property.
  - **Accept:** false hides only the outline; default identical.

- [ ] **T-4.6 — DataGrid: grid lines reach the bottom edge** · `DataGrid-6` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.cs`, `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DataGridCornerClipTests.cs`.
  - **Approach:** after the row loop, still INSIDE the data-area clip pushed at `:583-584` (and under the rounded
    inner clip at `:237` — `DataGridCornerClipTests` guards the corners), when
    `ContentHeight < DataAreaHeight` draw one continuous `Tokens.Border` line per column boundary from
    `dataAreaTop + ContentHeight` to the data-area bottom using the same accumulated `colWidths` offsets as the
    in-loop separators (`:681-682`).
  - **Demo:** DataDemos — a 3-row grid in a tall frame; columns rule to the bottom.
  - **Tests:** the corner-clip suite stays green; a new short-list line-extent assertion.
  - **Depends:** T-4.1 cluster order. **Model why:** paint addition whose one risk (squaring the rounded corners)
    is guarded by a named suite.
  - **Accept:** column separators reach the bottom edge under rounded corners.

- [ ] **T-4.7 — DataGrid: centred headers stay centred under sort chrome** · `DataGrid-8` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/DataGrid.cs` (`:434-453`),
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/DataGridSortIconTests.cs`,
    `DataGridAlignmentTests.cs`.
  - **Approach:** when `EffectiveHeaderAlignment == Center`, reserve symmetrically — draw at
    `x + CellPaddingH + sortReserve`, width `cw - 2*CellPaddingH - 2*sortReserve` — so the centre never moves
    (today the label jumps 9px left when sorted AND on the mere hover ghost chevron). Left/Right keep the
    single-sided reservation. Accept the earlier-truncation trade-off on narrow centred columns (note it in the
    demo copy).
  - **Demo:** DataDemos alignment section — hover a centred sortable header: no twitch.
  - **Tests:** update the drawn-rect pins in both suites.
  - **Depends:** cluster order. **Model why:** exact-maths fix with pins to move.
  - **Accept:** centred labels immobile across rest/hover/sorted.

- [ ] **T-4.8 — TreeView selection style variants** · `Treeview-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/TreeViewEnums.cs`, `TreeView.cs`, `docs/win32ui/design/data.md`,
    `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`, `tests/Darkraise.Tests/Win32UI/TreeViewSelectionTests.cs`.
  - **Approach:** `enum TreeSelectionStyle { Outlined, Filled, LeftIndicator }` in TreeViewEnums.cs (already
    hosts the tree enums) + `TreeView.SelectionStyle` (default `Outlined` = today, keeping data.md:143's
    mandated BorderFocus outline as the default). `Filled`: skip the `OnPaintForeground` stroke (`:402-441`).
    `LeftIndicator`: fill + a `Tokens.Primary.Base` bar (~`SpacingXs` wide) at `contentArea.X` inside the
    selection pill. Add a variant-exception note to data.md:143 in the same commit.
  - **Demo:** DataDemos TreeView — a three-style row.
  - **Tests:** per-style draw-op assertions; the recipe suites stay untouched.
  - **Depends:** none (TreeView files free after T-2.7/T-2.8). **Model why:** enum + two paint branches.
  - **Accept:** three styles selectable; default identical; doc noted.

- [ ] **T-4.9 — TreeView selection colour variants** · `Treeview-2` · **sonnet** · gated D16
  - **Files:** `src/Darkraise.Win32UI/Controls/TreeView.cs`, `samples/Darkraise.Win32UIDemo/Demos/DataDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/TreeViewSelectionTests.cs`, `SelectionFillRecipeTests.cs`.
  - **Approach (D16 — SemanticVariant for surface/status chrome):** `TreeView.SelectionVariant : SemanticVariant`
    resolving through `SemanticVariantExtensions.Colors(tokens)` → `Tokens.SelectionFillFor(set)` (T-2.6) at
    `TreeView.cs:332-333`; the focus stroke at `:437` follows the set where appropriate. Contrast note: 14%
    tints of Warning/Success must keep Foreground legible — check against the contrast-test conventions.
  - **Demo:** DataDemos — a variant row (Accent/Success/Warning/Destructive selections).
  - **Tests:** extend the recipe suites (never loosen); per-variant fill assertions.
  - **Depends:** T-2.6, D16. **Model why:** one property through an existing resolution chain.
  - **Accept:** variants recolour fill + stroke via the shared 14% recipe; default identical.

- [ ] **T-4.10 — ListBox hosted item controls** · `ListBox-3` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/ListBox.cs`, `src/Darkraise.Win32UI/Controls/HostedControlSlot.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    new `tests/Darkraise.Tests/Win32UI/ListBoxHostingTests.cs`.
  - **Approach:** `public Func<int, Control>? ItemControl` factory backed by the T-2.7 slot (the third consumer —
    NEVER a third copy): realize per visible item keyed by INDEX (Items is `List<string>` and allows duplicates —
    value keying collides), render through `VisualTreeRenderer.Render`, route mouse via the slot's local mapping,
    prune stale instances on paint (Items has no change notification), dispose on clear/dispose. Document the
    bounded-row-count suitability (same warning as `DataGridColumn.cs:170-174`). Coexists with the paint-only
    `ItemTemplate`; ItemControl wins when both are set (document).
  - **Demo:** SelectionDemos ListBox — rows hosting a Button + ProgressBar + Badge composite; a click showcase.
  - **Tests:** ListBoxHostingTests mirroring `DataGridCellControlTests`/`TreeViewHostingTests` — realize, hit
    parity, prune, dispose.
  - **Depends:** T-2.7. **Model why:** live-control lifecycle inside a windowed paint loop + input routing.
  - **Accept:** live controls in rows, clickable, pruned, disposed; scrolling stays smooth.

- [ ] **T-4.11 — ListBox/ComboBox large-list demos** · `ListBox-1`, `ComboBox-1` (demo halves) · **haiku** · *(already implemented control-side)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`.
  - **Approach:** virtualization ALREADY ships unconditionally in both controls — do not announce new work. Add a
    5,000-item ListBox section and a 2,000-item ComboBox section (the copy notes the windowed paint + the new
    `MaxVisibleItems` knob from T-2.10), following the existing Section pattern.
  - **Depends:** T-2.10. **Model why:** pure showcase on an existing pattern.
  - **Accept:** both sections open and scroll instantly.

- [ ] **T-4.12 — ComboBox ReadOnly state** · `ComboBox-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/ComboBox.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ComboBoxInvalidBusyTests.cs`.
  - **Approach:** `public bool IsReadOnly` mirroring the `IsBusy` shape — short-circuit `OnClick` (`:103-111`)
    and the open branches of `OnKeyDown` (`:260-281`); dim the border (ComputeBoxStyle) + chevron ink
    (OnPaintContent) via the D8 recipe (never `DisabledOpacity` — the backlog explicitly says "not much like
    disabled"). **Stays focusable and tab-reachable** (TextBox.IsReadOnly precedent, not RatingGroup's) —
    document the choice.
  - **Demo:** SelectionDemos ComboBox — read-only beside enabled and disabled for a three-way comparison.
  - **Tests:** mirror the busy-state suite for read-only (no open on click/key; dim assertions).
  - **Depends:** T-2.2, D8. **Model why:** precedent-copy state addition.
  - **Accept:** a read-only combo never opens, reads calmer than enabled, stronger than disabled.

- [ ] **T-4.13 — CascadeSelect settle-resize glitch (repro first)** · `CascadeSelect-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/CascadeOverlay.cs`, `src/Darkraise.Win32UI/Controls/CascadeSelect.cs`,
    possibly `src/Darkraise.Win32UI/Controls/Popover.cs`, `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/CascadeSelectTests.cs`.
  - **Approach:** REPRO BEFORE FIX. Two ranked suspects from the survey: (1) `Popover.SyncContentSize` uses
    `SWP_NOMOVE` (`Popover.cs:368-376`), so a popover that auto-flipped to a Top* placement grows downward and
    jumps at settle; (2) a 1px rounding drift between the per-frame `ComputeAnimatedHeight` report
    (`CascadeOverlay.cs:376`) and `MeasureOverride`'s own rounding, exposed by `SettleTransitionNow`'s
    unconditional resize. Instrument both + `_resolvedPlacement` in the live demo, then fix the proven cause.
    If the fix lands in `SyncContentSize`, regression-check every popover consumer (DropdownMenu, ComboBox,
    DatePicker, the DataGrid combo/date editors) — the method is shared. Headless tests cannot see the popup
    HWND (`Popover.cs:360` early-return) — manual verification required; say so in the commit.
  - **Demo:** SelectionDemos CascadeSelect — a deep-tree showcase where the transition previously glitched.
  - **Tests:** whatever unit-assertable invariant the root cause yields (e.g. animated-vs-steady height parity at
    settle).
  - **Depends:** none. **Model why:** repro-first bug with a shared-overlay blast radius.
  - **Accept:** level transitions settle with zero post-transition size jump; popover consumers unaffected.

- [ ] **T-4.14 — CascadeSelect on-path highlight** · `CascadeSelect-2` · **sonnet** · gated D5
  - **Files:** `src/Darkraise.Win32UI/Controls/CascadeLevelRows.cs`, `docs/win32ui/design/selection.md`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`, `tests/Darkraise.Tests/Win32UI/CascadeSelectTests.cs`.
  - **Approach (D5):** extend the fill condition at `:225` to `isSelectedLeaf || isOnPath`, AND add a non-colour
    cue — a check glyph on on-path branches mirroring the leaf's at `:255-260` — so selection is never
    colour-alone. Hover already works for every row (`:274-285`). Amend the selection.md wording quoted at
    `:230-232` in the same commit. Keep the Primary label colour.
  - **Demo:** SelectionDemos — a drilled cascade showing the highlighted trail at each level.
  - **Tests:** on-path fill + glyph assertions.
  - **Depends:** D5. **Model why:** one condition + one glyph + one doc edit.
  - **Accept:** on-path ancestors read selected with fill + glyph; doc amended.

- [ ] **T-4.15 — TagChip close-button click fix + false-green test rewrite** · `TagInputs-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/TagChip.cs`, `tests/Darkraise.Tests/Win32UI/TagsInputTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`.
  - **Approach:** root cause re-verified in code: `InputRouter.HandleMouseUp` clears `armed.IsPressed` (`:227`)
    BEFORE dispatching `OnMouseUp` (`:235`), so `TagChip.OnMouseUp`'s `wasPressed` is always false and
    `RemoveRequested` never fires on a real click. Fix by moving the removal into an `OnClick()` override — the
    router calls `armed.OnClick()` (`:238`) when the release lands on the armed control (the framework's
    canonical click contract); keep an armed-X-zone flag from `OnMouseDown` so only X-zone presses remove.
    REWRITE `Chip_XZone_ClickRemoves` (`TagsInputTests.cs:410`) to drive through `InputRouter` (it currently
    passes only because it bypasses the router — a false green). Then grep-audit `IsPressed` reads inside
    `OnMouseUp` across `Controls/` and REPORT any other instance in the task output as follow-up findings (do
    not fix them here).
  - **Demo:** TextInputDemos TagsInput — the removal-by-X showcase (which now actually works).
  - **Tests:** a router-driven removal test; an X-zone-miss no-op test.
  - **Depends:** none. **Model why:** root cause proven; the fix is the canonical pattern; the test rewrite needs
    a router harness but has precedents.
  - **Accept:** clicking a chip's X removes it in the running demo; router-path test green; audit reported.

- [ ] **T-4.16 — Remove `VirtualizedDropdownMenu`** · `VirtualizedDropdownMenu-1` (with T-2.10) · **sonnet** · gated D17
  - **Files:** delete `src/Darkraise.Win32UI/Controls/VirtualizedDropdownMenu.cs`;
    `src/Darkraise.Win32UI/Builder/View.cs` (`:480-481`), `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DropdownScrollbarTests.cs` (`:269`); docs:
    `docs/win32ui/design/controls-catalog.md`, `docs/win32ui/design/overlays.md`,
    `docs/win32ui/implementation-notes.md`, `docs/win32ui/known-limitations.md`.
  - **Approach:** the control is a 10-line empty subclass; `controls-catalog.md:207` already records the intended
    removal. Delete the class + `View.VirtualizedDropdownMenu` (a deliberate, sanctioned public API break —
    call it out in the commit body); per D17 retarget the demo page to a DropdownMenu "Large lists" entry
    (behaviour is byte-identical); retarget the test; update the doc files. Check the Draml registry/schema for
    any registration and remove it in the same commit.
  - **Demo:** the retargeted OverlayDemos page.
  - **Depends:** T-2.10 (knobs land first so the story is honest), D17. **Model why:** mechanical but broad, with
    a public-API deletion and a doc-sweep checklist.
  - **Accept:** type gone, page retargeted, docs updated, suite + parity green.

- [ ] **T-4.17 — (OPTIONAL, gated D14) MenuPopup row windowing** · `VirtualizedDropdownMenu-1` (step 4) · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/MenuPopup.cs`, `MenuItemsView.cs`/`MenuRendering.cs` as needed,
    `tests/Darkraise.Tests/Win32UI/MenuTests.cs`.
  - **Approach:** only if the user opts in (D14 default: DEFER). Add windowing to the one genuinely
    un-virtualized list path via `RowWindow` (T-2.10) — touches the Menu menubar and every ContextMenu
    (DataGrid's and TreeView's included); variable-height separators complicate the arithmetic.
  - **Accept:** a 2,000-item ContextMenu opens instantly; all menu suites green.

- [ ] **T-4.18 — Calendar `TodaySelectsDate` (opt-in)** · `Calendar-1` · **sonnet** · gated D4
  - **Files:** `src/Darkraise.Win32UI/Controls/Calendar.cs`, `samples/Darkraise.Win32UIDemo/Demos/DateTimeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/CalendarTests.cs`, `CalendarRangeFocusTests.cs`.
  - **Approach (D4):** `public bool TodaySelectsDate { get; set; } = false` — the default preserves DR-35 and
    `date-time.md:282` (flipping it would auto-commit DataGrid date-cell edits on a navigation click — the
    exact failure DR-35 fixed). When true, the Today branch (`Calendar.cs:1177-1189`) and `NavigateToToday()`
    also set `SelectedDate`. Range mode: Today acts as a normal date click (starts/closes the range) —
    document it.
  - **Demo:** DateTimeDemos Calendar — both behaviours side by side with explanatory copy.
  - **Tests:** keep `TodayButton_ClickOnButtonRect_NavigatesWithoutSelecting` for the default; add the opt-in
    selecting case + a range-mode case.
  - **Depends:** D4. **Model why:** an opt-in property with a spec-preserving default.
  - **Accept:** the opt-in selects today; the default is untouched; DatePicker/grid editors unaffected by default.

---

## Phase 5 — Inputs, containers, theming, code editor

- [ ] **T-5.1 — CheckBox ReadOnly state** · `CheckBox-1` · **sonnet** · gated D8
  - **Files:** `src/Darkraise.Win32UI/Controls/CheckBox.cs`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/CheckBoxInvalidBusyTests.cs`, `DisabledDimTests.cs`.
  - **Approach:** `public bool IsReadOnly` → sets the T-2.2 `IsReadOnlyVisual` flag; gate `OnClick`
    (`:297` gains `|| IsReadOnly`); `ActivatesOnSpace => !IsReadOnly` (mirroring `Button.ActivatesOnEnter`);
    freeze the hover/press ladder in `DrawIndicator` at rest values (the pointer still hovers, so the ladder
    must be explicitly frozen); Cursor drops Hand → Arrow. Stays focusable (read-only TextBox precedent).
    Register the bool in the Draml registry + schema.
  - **Demo:** SelectionDemos CheckBox — checked read-only beside checked enabled and checked disabled.
  - **Tests:** mirror the busy suite for read-only; DisabledDimTests' single-mechanism invariant intact.
  - **Depends:** T-2.1 (same file — serialize), T-2.2, D8. **Model why:** precedent-copy state with named gates.
  - **Accept:** value visible, un-toggleable, dimmed at 0.72; Space does nothing; demo shows the three-way.

- [ ] **T-5.2 — RadioButton size ramp** · `RadioButton-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/RadioButton.cs`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/RadioButtonHoverTests.cs`.
  - **Approach:** identical recipe to T-2.1 — `Size : ControlSize` + private `SizeMetrics()`; the existing
    `IndicatorSize`/`IndicatorGap` sentinels stay the manual override; `InnerDotDiameter` already defaults to
    `IndicatorSize / 3` so it scales free. Move the hardcoded `Tokens.FontSizeMd` (paint `:128`, measure `:237`)
    into the lookup. Land in the same change-set family as T-2.1 so the two ramps cannot drift. Per the
    backlog, Size is per-option; do not add group propagation (note it as a possible follow-up).
  - **Demo:** SelectionDemos RadioButton — Sm/Md/Lg row + a manual override.
  - **Tests:** ramp Theory; Md byte-identical pins.
  - **Depends:** T-2.1. **Model why:** template application.
  - **Accept:** ramp + override behave exactly like CheckBox's.

- [ ] **T-5.3 — ToggleSwitch size ramp** · `ToggleSwitch-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`, `tests/Darkraise.Tests/Win32UI/ToggleSwitchTests.cs`.
  - **Approach:** convert the four `private const int` (TrackWidth 44 / TrackHeight 24 / ThumbSize 18 /
    ThumbMargin 3, `:27-30`) into a `SizeMetrics()` lookup on `Size : ControlSize` — ramp Sm 36x20/thumb 14,
    Md 44x24/18 (byte-identical today), Lg 52x28/22. ALL FOUR consumers must route through it: `InSwitchArea`
    (`:97`), the manually painted focus ring (`:198-212` — must track the new track size or the ring desyncs at
    Sm/Lg), track/thumb paint (`:216-286`), `MeasureOverride` (`:288+`). Optionally add TrackWidth/TrackHeight
    0-sentinel overrides for the uniform "manual beats ramp" contract. Label font stays FontSizeMd (open
    question resolved: no font ramp — the switch has no size-coupled type in the spec).
  - **Demo:** ButtonsDemos ToggleSwitch — Sm/Md/Lg row, on and off.
  - **Tests:** the 389-line ToggleSwitchTests pins geometry — Md must reproduce today's numbers exactly; add
    Sm/Lg ramp Theories incl. the hit gate and focus ring.
  - **Depends:** T-2.1. **Model why:** four coupled call sites, but all named and single-file.
  - **Accept:** three sizes with consistent hit/ring/paint/measure; Md pixel-identical.

- [ ] **T-5.4 — ToggleSwitch style variants (Filled/Outlined)** · `ToggleSwitch-2` · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/ToggleSwitchVariant.cs`,
    `src/Darkraise.Win32UI/Controls/ToggleSwitch.cs`, `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ToggleSwitchTests.cs`.
  - **Approach:** `ToggleSwitchVariant { Filled, Outlined }` (naming per SwapVariant/SegmentedVariant precedent);
    Filled = today exactly. Outlined = SurfaceSunken track + accent stroke + accent thumb when ON (resolved in
    OnPaintContent's colour resolution `:233-252`; `ComputeBoxStyle` stays empty — the track is not the box).
    The ON state must clear the contrast floor — an accent stroke on a low-alpha track is weaker than a solid
    fill; verify against the ContrastFloorTests conventions and choose the SurfaceSunken base (not transparent)
    if it fails.
  - **Demo:** ButtonsDemos — variant pair, on/off/disabled.
  - **Tests:** per-variant colour assertions.
  - **Depends:** T-5.3 (same file). **Model why:** paint-branch variant with a named contrast check.
  - **Accept:** both variants ship; Filled unchanged; Outlined passes contrast.

- [ ] **T-5.5 — Toggle manual-size showcase** · `Toggle-1` · **haiku** · *(already implemented control-side)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs` (`BuildToggle`, entry `:24`).
  - **Approach:** `Toggle.MeasureOverride` already honours explicit sizes on every branch (`Toggle.cs:267-290`) —
    demo-only. Add a "Manual size" section: `new Toggle { Text = "Bold", Width = 140, Height = 48 }`, an
    icon-only 56x56 square, and a hosted-Swap toggle at a non-default size showing the centring.
  - **Tests:** optional measure pin in `ToggleTests.cs`.
  - **Depends:** none. **Model why:** pure showcase, examples given.
  - **Accept:** section renders all three at the stated sizes.

- [ ] **T-5.6 — Slider value tooltip while dragging** · `Slider-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`, `tests/Darkraise.Tests/Win32UI/SliderTests.cs`.
  - **Approach:** `public bool ShowValueTooltip` + `public Func<double, string>? ValueFormat`. Paint the bubble
    in `OnPaintForeground` (`:90-126` — runs after the child clip is released, same hook as the focus ring)
    while `IsPressed` (and on `IsFocusVisible` keyboard changes), anchored at the thumb centre from the existing
    fraction math (`:171-172` horizontal, `:209-210` vertical), styled `Tokens.SurfaceOverlay` + `RadiusSm` +
    `Renderer.DrawText`. Reserve the bubble height in `MeasureOverride` (`:455-475`) when the flag is on so the
    bubble never needs to escape the control box (ancestor `ClipChildren` would clip it otherwise) — this moves
    layout only for opted-in sliders.
  - **Demo:** RangeDemos Slider — drag showcase with a custom `ValueFormat`.
  - **Tests:** bubble draw ops while pressed; measure delta only when enabled.
  - **Depends:** none. **Model why:** single control; the clip/measure trade-off is pre-decided.
  - **Accept:** dragging shows a live value bubble above the thumb; off by default, zero layout change.

- [ ] **T-5.7 — Slider step dots (in-track) + `TickFractions` helper** · `Slider-3` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/SliderTests.cs`.
  - **Approach:** private `IEnumerable<float> TickFractions()` derived from Min/Max/Step — MUST use the identical
    `trackLeft + trackWidth * fraction` mapping as `UpdateValueFromPoint` (`:428-453`) or dots drift off the
    thumb; clamp the tick count (skip rendering above ~60 — a 0-100/0.1 slider would try 1000). Then
    `public bool ShowStepDots` painting small dots on the rail, colour-split at the current fraction
    (`Primary.Foreground` over the filled segment, `ForegroundMuted` over the rest). The rail is 4px — verify
    dot legibility against both SurfaceSunken and Primary.Base. No measure change.
  - **Demo:** RangeDemos — stepped slider with dots.
  - **Tests:** TickFractions maths (edges, clamp); dot positions equal hit-map positions.
  - **Depends:** none. **Model why:** shared-helper extraction with a named drift trap.
  - **Accept:** dots sit exactly on step values; capped count; both halves legible.

- [ ] **T-5.8 — Slider ruler (ticks below/beside the rail)** · `Slider-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Slider.cs`, `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/SliderTests.cs`, `SliderRebuildTests.cs`.
  - **Approach:** `public bool ShowTicks` + `public bool ShowTickLabels` (labels: Min/Max always, plus step
    labels while they fit — not one per tick when dense). Marks paint outside the rail — below for horizontal,
    right for vertical — consuming the SAME `TickFractions()` from T-5.7. Extend `MeasureOverride` to reserve
    the ruler strip only when enabled (changes measured height for opted-in sliders; existing pins move only if
    a demo opts in).
  - **Demo:** RangeDemos — ruler slider, horizontal and vertical.
  - **Tests:** measure reservation; tick x-positions equal the hit map; label thinning.
  - **Depends:** T-5.7 (same file + helper). **Model why:** measure-affecting paint feature, fully specced.
  - **Accept:** ruler renders on both orientations; off by default with zero layout change.

- [ ] **T-5.9 — TextBox affix showcase completion** · `Textbox-1` · **haiku** · *(already implemented control-side)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs` (affix section at `:288-332`).
  - **Approach:** affix support is real and public (`AdornedInput` + `AdornedInputBuilder`; the demo has only 2
    showcases). Add, using existing API only: text prefix/suffix (`https://`, `.com`, "kg", "$"); TrailingIcon
    alone; a text-suffix Button ("Copy"); a password-reveal Swap suffix; affixes + `HasError` /
    `Enabled = false` / `.ReadOnly()`; affix inside a `Field` wrapper; affix + `ShowClearButton`; a MaxLength
    counter Label suffix wired to `TextChanged`; the same set for `PasswordInput`/`NumberInput`. If any
    showcase exposes a real layout gap, REPORT it as a follow-up finding — do not fix here.
  - **Tests:** none required (AdornedInputTests covers the control).
  - **Depends:** none. **Model why:** enumerated showcases on an existing fluent API.
  - **Accept:** all listed arrangements render; discovered gaps reported, not patched.

- [ ] **T-5.10 — Field orientation (Horizontal/Vertical)** · `Field-1`, `Field-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Field.cs`, `samples/Darkraise.Win32UIDemo/Demos/TextInputDemos.cs`
    (`BuildField` `:1421`), new `tests/Darkraise.Tests/Win32UI/FieldTests.cs`.
  - **Approach:** `public Orientation Orientation = Vertical`, `public int LabelWidth` (0 = auto-measure),
    `LabelAlign` (Start/Center, default Start — a centre-aligned label is wrong against a tall Textarea).
    Horizontal reserves a LEFT strip instead of the top strip in `UpdateReservedStrips`
    (`Padding = (LabelWidth, 0, 0, FooterStrip)`) and paints the label into it; the hint/error footer stays
    under the input column. Parameterise the `LabelStrip`/`FooterStrip` consts (`:77`, `:80`); REWRITE the
    `[ThemeExempt]` justification at `:102-105` (its "zero sides are an absence" claim stops being true).
    **Field has ZERO tests today and the whole layout is paint-based — a new FieldTests.cs pinning BOTH
    orientations is a required deliverable of this task, not optional.** Field is used across many demo pages;
    regressions are widely visible.
  - **Demo:** TextInputDemos Field — an Orientation section: vertical default, horizontal with fixed LabelWidth,
    and a stacked horizontal form sharing one label column (the settings-page use case). This is Field-2.
  - **Tests:** FieldTests — strip reservation, label paint position, footer position, both orientations,
    required-asterisk.
  - **Depends:** none. **Model why:** paint-based layout with no safety net and wide demo usage.
  - **Accept:** horizontal fields align label beside input; vertical is pixel-identical; FieldTests exists.

- [ ] **T-5.11 — ButtonGroup variant demo completion** · `ButtonGroup-1` · **haiku** · *(demo-only)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs` (`BuildButtonGroup`, entry `:19`).
  - **Approach:** add a group per variant (all five), a mixed-variant group, icon-only segments, a group with a
    disabled segment, and a note demonstrating Left/Right arrow focus roving. EXPECTED AND CORRECT:
    Primary/Destructive/Ghost/Warning groups render without a hairline divider (documented at
    `Button.cs:421-422` — "unpinned and undivided when grouped"); the demo copy must say so, not treat it as a
    bug. If the user dislikes the borderless fusion, that is a NEW design question to raise, not to fix here.
  - **Tests:** none (no control change).
  - **Depends:** none. **Model why:** enumerated showcase additions.
  - **Accept:** all variants demoed with honest copy about the divider behaviour.

- [ ] **T-5.12 — SegmentedControl `ElevatedOutline` variant** · `SegmentedControl-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/SegmentedVariant.cs`, `src/Darkraise.Win32UI/Controls/SegmentedControl.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/SegmentedControlTests.cs`, `ThemeSettingsTests.cs`.
  - **Approach:** add the enum member; extend `TrackRestFill` (`:46`) and the `isElevated` predicate (`:113`) to
    `Variant is Elevated or ElevatedOutline`; give `DrawFloatingChip` (`:280-298`) an optional stroke colour —
    ElevatedOutline chip = `Tokens.Surface2` fill + `Primary.Base` stroke, selected label `Primary.Base`
    instead of `Primary.Foreground` (`:314-317`). `SegmentedVariant` is public and typed on
    `ThemeSettings.SegmentedVariant` — a new member is source-compatible; the only switches live in
    SegmentedControl.cs, ThemeSettings.cs, SelectionDemos.cs (verified by grep) — check all three.
  - **Demo:** SelectionDemos — ElevatedOutline beside the existing three, horizontal.
  - **Tests:** chip stroke/fill/label assertions; ThemeSettings variant round-trip.
  - **Depends:** none. **Model why:** enum extension across named branches.
  - **Accept:** fourth variant renders; existing three untouched.

- [ ] **T-5.13 — SegmentedControl vertical variant demos** · `SegmentedControl-2` · **haiku** · *(demo-only)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/SelectionDemos.cs` (vertical showcase at `:910`).
  - **Approach:** vertical is fully implemented; the demo shows only Filled. Add Outlined, Elevated and
    ElevatedOutline vertical rows plus the Sm/Md/Lg ramp and an icons-only vertical group, copying the
    horizontal sections at `:796-935`. KNOWN RISK: the vertical Outlined accent-border branch (`:195-245`) is
    the least-exercised geometry in the file — if a rendering bug surfaces, REPORT it as a follow-up finding
    with a screenshot; do not attempt the fix in a demo task.
  - **Depends:** T-5.12. **Model why:** template-copy showcases with an explicit report-don't-fix rule.
  - **Accept:** all four variants demoed vertically; any surfaced bug reported separately.

- [ ] **T-5.14 — Collapsible/Accordion header inset + radius** · `Accordion-1`, `Accordion-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Collapsible.cs`, `samples/Darkraise.Win32UIDemo/Demos/ContainerDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/CollapsibleTests.cs`.
  - **Approach:** one method (`OnPaintContent`), both bugs. (1) Inset the CONTENT, keep the fill full-bleed (the
    standard "row highlight bleeds, content is inset" recipe; the backlog phrasing points at the content):
    title X + `Tokens.SpacingSm` (`:245`), chevron right margin likewise (`:256`); update the
    `HeaderStripPadding` `[ThemeExempt]` justification (`:29`) if padding gains a horizontal component.
    (2) Swap the hover/press `FillRectangle` (`:234`) for `FillRoundedRect` at `Tokens.RadiusSm` (a header row
    band — Sm, not Md); the focus ring at `:271-277` resolves via `BoxStyle.EffectiveRadius` and must agree.
    One task because CollapsibleTests (298 L, RecordingDrawingContext op-name assertions) breaks on both the
    op swap AND the title-X shift — touch the test file once.
  - **Demo:** ContainerDemos Collapsible + Accordion — hover showing the inset + rounded band.
  - **Tests:** update the op-name/geometry pins; new inset + radius assertions.
  - **Depends:** none. **Model why:** two coupled paint fixes with a brittle recording suite.
  - **Accept:** hover band rounded; label/chevron breathe; focus ring agrees; suite green.

- [ ] **T-5.15 — Resizable grip accent hover** · `Resizable-1` · **sonnet** · gated D6
  - **Files:** `src/Darkraise.Win32UI/Controls/ResizableHandle.cs`, `src/Darkraise.Win32UI/Controls/DockPaneResizeGrip.cs`,
    `docs/win32ui/design/containers.md` (`:247-249`, `:521`), `tests/Darkraise.Tests/Win32UI/ResizableTests.cs`,
    `DockPaneTests.cs`, `samples/Darkraise.Win32UIDemo/Demos/ContainerDemos.cs`.
  - **Approach (D6):** hover hairline = `Color.Lerp(Tokens.Border, Tokens.Primary.Base, 0.6f)`, hover dots = a
    similarly dimmed Primary; pressed stays FULL `Primary.Base` (drag must remain the visibly stronger step);
    rest unchanged. Apply the same recipe to `DockPaneResizeGrip` (containers.md:521 shares it) so the two do
    not diverge. THREE artefacts change together: code, containers.md's States table (both sites), and
    `ResizableTests.cs:315-333` (which asserts `DoesNotContain(Primary.Base)` on hover — rewrite to assert the
    dimmed lerp).
  - **Demo:** ContainerDemos Resizable — hover/drag comparison copy.
  - **Depends:** D6. **Model why:** small paint change; the doc+test coupling is enumerated.
  - **Accept:** hover reads accent-tinted, drag reads stronger; docs + tests moved in the same commit.

- [ ] **T-5.16 — ColorPicker spectrum corner leak** · `ColorPicker-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs`, `tests/Darkraise.Tests/Win32UI/ColorPickerTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`.
  - **Approach:** the three stacked, separately antialiased rounded fills (`:88`, `:90`, `:103`) each leave an AA
    fringe; the black value layer only partially covers its own edge pixels so the saturated hue rims through at
    the bottom corners, scaling with radius. Fix: clip once, fill flat —
    `ctx.SetClipRoundedRect(x, y, w, h, new CornerRadius(r))` … three NON-rounded fills … `ResetClip()`
    (if no flat gradient-fill overload exists on IDrawingContext, keep `FillRoundedRectGradient` with
    `CornerRadius.Zero` inside the clip). One AA edge remains; nothing can leak. Check `HueSlider` (`:378-392`)
    for the same artefact and apply if present. ColorPickerTests records op names — the
    rounded-fill → clip+flat-fill swap breaks assertions; update them. Note the spectrum repaints per
    mouse-move during drag — the D2D layer push has a small cost; keep the clip bracket tight.
  - **Demo:** RangeDemos ColorPicker — large-radius spectrum showcase (the leak's repro case, now clean).
  - **Depends:** none. **Model why:** known-recipe rendering fix with a brittle recording suite.
  - **Accept:** no colour rim at any radius; drag latency unchanged.

- [ ] **T-5.17 — ColorPicker optional alpha channel** · `ColorPicker-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/ColorPicker.cs`, `src/Darkraise.Win32UI/Controls/ColorPickerParts.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/RangeDemos.cs`, `tests/Darkraise.Tests/Win32UI/ColorPickerTests.cs`.
  - **Approach:** `ShowAlpha` structural flag (set-before-first-layout, matching the existing flags) + `_a` byte.
    New `AlphaSlider` part modelled on `HueSlider` (`:323-460` — same capsule track/drag/arrow-key shape) with
    a checkerboard base (reuse/adapt ImageView's checkerboard recipe rather than inventing one) + a
    transparent-to-opaque gradient of the current hue. Hex becomes 8-digit **#RRGGBBAA** when ShowAlpha (CSS
    convention; document loudly). Checkerboard behind `ColorSwatchButton`. `ValueChanged` fires on alpha-only
    changes (a value change is a value change). `ColorMath.HsvToRgb` returns opaque — compose alpha after.
    Keep `ShowAlpha` default false: `Value` is documented "(opaque)" and consumers may rely on it.
  - **Demo:** RangeDemos — alpha picker with live 8-digit hex + a translucent swatch over the checkerboard.
  - **Tests:** alpha slider geometry/keyboard; 8-digit hex round-trip; default-off byte-compat.
  - **Depends:** T-5.16 (same file). **Model why:** new composite part + public semantics change behind a flag.
  - **Accept:** opt-in alpha picking end to end; default behaviour untouched.

- [ ] **T-5.18 — ThemeSettings bare/embeddable mode** · `ThemeSettings-1` · **fable**
  - **Files:** `src/Darkraise.Win32UI/Controls/ThemeSettings.cs`, `samples/Darkraise.Win32UIDemo/Demos/ThemeDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ThemeSettingsTests.cs`, `ThemeSettingsVisibilityTests.cs`.
  - **Approach:** three parts. (1) FIX THE CLOBBER BUG: `SyncFromTheme` (`:89-113`) re-applies
    CornerRadius/Padding/Layout on every `ThemeManager.TokensChanged`, silently overwriting consumer values —
    track consumer-set flags and re-apply only untouched chrome. (2) `Chromeless` mode: no card
    surface/border/radius/padding, `Width` allowed auto/stretch — `IsCompact` (`:68`) reads
    `Width is > 0 and < 380` and must handle a zero (stretch) width. (3) The layout-freedom API:
    `public Control CreateAxisEditor(ThemeAxis axis)` returning a single wired editor widget registered in the
    existing `_syncs` list so it stays live; document that handed-out widgets must not outlive the panel
    (`OnDisposing` unhooks `TokensChanged`). Promote `LabelWidth` from const 110 to a property.
    CONSTRAINT: `ThemeSwitcher` hosts `ThemeSettings { Size = Lg }` in a Popover and relies on the default
    chrome — its rendering must stay visually identical.
  - **Demo:** ThemeDemos — a "Embedded in a settings page" section: Chromeless panel inside a consumer-styled
    Field/Grid layout, plus individual `CreateAxisEditor` widgets placed in a custom form.
  - **Tests:** clobber regression (consumer padding survives a theme change); Chromeless geometry; factory
    widgets stay live across a theme switch and detach on dispose.
  - **Depends:** none. **Model why:** public API design on a 696-line live-syncing panel — the factory shape and
    the ownership/lifetime contract are exactly where a wrong abstraction gets expensive.
  - **Accept:** consumers can embed chrome-free editors in their own layout; ThemeSwitcher unchanged; no leaks.

- [ ] **T-5.19 — ThemeModeToggle control** · `ThemeSettings-2` · **sonnet** · gated D15, D16
  - **Files:** new `src/Darkraise.Win32UI/Controls/ThemeModeToggle.cs`, `src/Darkraise.Win32UI/Builder/View.cs`,
    `src/Darkraise.Win32UI/Draml/DramlRegistry.cs` (+ generator schema pair),
    `samples/Darkraise.Win32UIDemo/Demos/ThemeDemos.cs`, new `tests/Darkraise.Tests/Win32UI/ThemeModeToggleTests.cs`.
  - **Approach (D15 two-state, D16 axes):** compose `Swap { OnContent = Icon(Moon), OffContent = Icon(Sun),
    Animation = Rotate }` + `ThemeManager.SetTheme`/`Theme`; subscribe `ThemeManager.TokensChanged` so external
    mode changes resync, unhook in `OnDisposing` (ThemeSettings `:115-119` is the pattern). Style variants =
    `SwapVariant` (inherited); colour = the Swap `ThemeColor` axis from T-3.13 (inherited — do not duplicate
    resolution). Two-state forces Light/Dark; System stays a ThemeSettings concern.
  - **Demo:** ThemeDemos — the toggle in all three SwapVariants + colour row; a Swap-recipe comparison note.
  - **Tests:** toggling flips ThemeManager.Theme (in the ThemeManager collection); external change resyncs;
    dispose unhooks.
  - **Depends:** T-3.13, D15, D16. **Model why:** thin composition over existing parts.
  - **Accept:** official toggle ships with both variant axes; no event leaks.

- [ ] **T-5.20 — CodeDisplay Ctrl+C (repro-first clipboard fix)** · `CodeDisplay-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/CodeHighlighting/CodeClipboard.cs`,
    `src/Darkraise.Win32UI/Controls/CodeDisplay.cs`, `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`,
    new `tests/Darkraise.Tests/Win32UI/CodeClipboardTests.cs`, `CodeDisplayEditorTests.cs`.
  - **Approach:** REPRO FIRST — the discriminator: does the on-screen copy BUTTON work? (Same `SetText` path;
    broken button proves Suspect A, working button proves Suspect B.) Suspect A (most likely, verified in code):
    `CodeClipboard.SetText` opens with `OpenClipboard(IntPtr.Zero)` (`:49`) — a NULL owner makes
    `EmptyClipboard` set the owner to NULL, which can fail `SetClipboardData`; AND the bool return is discarded
    at `CodeDisplay.cs:201`, so failure is invisible. Fix: pass the owner window HWND, add a short retry loop
    (~5 x 10ms — the clipboard is a shared global lock), surface the failure (log/Debug). Suspect B: focus held
    by a find-bar TextBox diverting the key at `Window.cs:851-866` — instrument if A doesn't repro. Fill the
    coverage hole that let this ship: there is NO test for `HandleKey(0x43, ctrl: true)` and none for
    CodeClipboard — add both (clipboard tests against the real API are machine-global; mark them for
    serial execution or use the injected-clipboard seam plus one live smoke). Touching CodeClipboard affects
    Cut and Paste too — regression-check both. NOTE: `Darkraise.Automation.Input.Clipboard` uses the same
    `OpenClipboard(0)` pattern — report it as a follow-up finding, do not fix core here.
  - **Demo:** CodeDisplayDemos — copy instructions in the viewer showcase ("select, Ctrl+C, paste elsewhere").
  - **Depends:** none. **Model why:** repro-first native clipboard bug with cross-command blast radius.
  - **Accept:** Ctrl+C copies in the live demo (viewer and editor); HandleKey + CodeClipboard covered.

- [ ] **T-5.21 — CodeDisplay default context menu** · `CodeDisplay-2` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/CodeDisplay.Input.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`, `Demos/CodeEditorDemos.cs`,
    new `tests/Darkraise.Tests/Win32UI/CodeDisplayContextMenuTests.cs`.
  - **Approach:** copy `TextBox.ShowEditContextMenu` (`TextBox.cs:1085-1146`) as the template: handle
    `MouseButton.Right` in `OnMouseDown` (which currently bails on the first line for non-left buttons — a
    right-click inside an existing selection preserves it; outside moves the caret first, VS behaviour), build
    the `ContextMenu` LAZILY on right-click (never per paint) with `MenuItem { Text, IsEnabled, Command = new
    RelayCommand(...) }` + separators, then `Show(OwnerWindow.Handle, cursor, this)`. Items (all commands
    already public): Cut/Copy/Paste · Select All · Undo/Redo · Toggle Line Comment · Find · Go to Line ·
    Transform Case · Quick Fixes · Rename · Go to Symbol. Enablement mirrors HandleKey's ReadOnly guards (a
    viewer offers only Copy/Select All/Find/Go to Line). `public bool UseBuiltInContextMenu = true` mirroring
    `UseBuiltInFindBar`, so hosts can opt out and set their own `Control.ContextMenu` (keyboard invocation via
    Apps/Shift+F10 is already free once that property is set).
  - **Demo:** CodeDisplayDemos + CodeEditorDemos — right-click showcases (viewer vs editor item sets).
  - **Tests:** item-set + enablement per ReadOnly; selection-preservation on right-click; opt-out path.
  - **Depends:** T-5.20 (same input partial — serialize). **Model why:** template-copy feature with an
    enumerated item list.
  - **Accept:** right-click menus in both modes with correct enablement; opt-out works.

- [ ] **T-5.22 — CodeDisplay sealed chrome + demo cleanup** · `CodeDisplay-3` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/CodeDisplay.cs`, `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`
    (`:62`), `samples/Darkraise.Win32UIDemo/Demos/CodeEditorDemos.cs` (`:449`, `:216-217`, `:278-279`),
    `tests/Darkraise.Tests/Win32UI/CodeDisplayChromeRenderingTests.cs`.
  - **Approach:** `ComputeBoxStyle` already rounds at `Tokens.RadiusMd`; the missing half is sealing. Override
    the T-2.5 seam: `protected override bool AllowsChromeOverrides => false` (quiet ignore — house style;
    document the behaviour break in the commit body and XML docs: `Control.CornerRadius`/`BorderThickness`/
    `BorderColor` stop working on CodeDisplay). `ShowBorder` stays (legitimate full-bleed knob, C-14). Demo
    cleanup REQUIRED by the item: replace the two `BorderOptionsShowcase` calls with a `ShowBorder` on/off
    pair; delete the now-no-op explicit `CornerRadius` assignments.
  - **Demo:** the cleanup IS the demo change; add copy stating the border is theme-owned by design.
  - **Tests:** chrome-override-ignored assertions; ShowBorder pair still covered.
  - **Depends:** T-2.5. **Model why:** one override + enumerated demo deletions.
  - **Accept:** border is uniformly rounded, theme-radius-driven, and not customisable; demos honest.

- [ ] **T-5.23 — Visual Studio default syntax palette + ninth `ControlKeyword` hue** · `CodeDisplay-4` · **opus** · ✅ **D7 APPROVED 2026-07-22 — ungated**
  - **Files:** `src/Darkraise.Win32UI/Theming/SyntaxColors.cs`, `src/Darkraise.Win32UI/Theming/SyntaxTokens.cs`,
    `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs`,
    `src/Darkraise.Win32UI/Theming/ThemeManager.cs`, `docs/win32ui/design/code.md`,
    `tests/Darkraise.Tests/Win32UI/ContrastFloorTests.cs`, `ThemeTokenTests.cs`, `TokenGalleryCoverageTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`.
  - **Approach:** rewrite the authored hexes to VS 2022 defaults — Dark: keyword `#569CD6`, control keyword
    `#C586C0`, string `#D69D85`, comment `#57A64A`, type `#4EC9B0`, method `#DCDCAA`, number `#B5CEA8`,
    operator `#B4B4B4`; Light: keyword `#0000FF`, control keyword `#8F08C4`, string `#A31515`, comment
    `#008000`, type `#2B91AF`, method `#795E26`, number `#000000`. CONTRAST FLOOR: ContrastFloorTests
    (`:128-156`) enforces 4.5:1 against BOTH SurfaceSunken and base surface in both modes — VS Light comment
    `#008000` will very likely fail; darken minimally and document the deviation inline (the established remedy
    already in SyntaxColors). **D7 is approved, so the ninth hue is in scope unconditionally:** add
    `ControlKeyword` to the public `SyntaxTokens` record — ThemeStateJsonContext and the three token test files
    move with it in the same commit — stop collapsing it into `Keyword` (`SyntaxTheme.cs:59`), and amend
    code.md's "Eight hues, hard cap" note to nine with the VS rationale. Amend code.md's "Syntax token palette"
    to the shipped hexes. The tokenizer must actually emit `ControlKeyword` for control-flow keywords
    (if/else/for/while/return/switch/case/break/continue/goto/yield/await/throw/try/catch/finally) — verify the
    existing classifier distinguishes them; if it does not, that classification split is part of this task.
  - **Demo:** CodeDisplayDemos — before/after is inherent; the token-gallery page re-captures.
  - **Tests:** contrast floor green with documented nudges; tokenizer tests gain control-flow-keyword cases;
    existing tokenizer tests unaffected where they assert other kinds.
  - **Depends:** none (D7 resolved). **Model why:** public-token palette rewrite under an enforced contrast
    gate, plus a tokenizer classification split.
  - **Accept:** default highlighting reads as VS, control-flow keywords render purple/magenta distinctly from
    ordinary keywords; contrast floors pass; code.md matches shipped hexes and the nine-hue cap.

- [ ] **T-5.24 — Named syntax scheme registry + custom-theme demo** · `CodeDisplay-5` · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxThemes.cs`,
    `src/Darkraise.Win32UI/Controls/CodeDisplay.cs` (optional `SyntaxThemeName` convenience),
    `samples/Darkraise.Win32UIDemo/Demos/CodeDisplayDemos.cs`, `Demos/CodeEditorDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/CodeDisplayChromeRenderingTests.cs`.
  - **Approach:** the CUSTOM half already ships (`CodeDisplay.SyntaxTheme` is public settable; `SyntaxTheme` is
    public sealed with init props) — the demo just never shows it. Add a static registry: VS Dark/Light (the
    T-5.23 defaults), the previous palette preserved as "Darkraise", Monokai, Solarized Dark/Light, GitHub
    Dark/Light — each keeping the `Build()` discipline (chrome colours resolve from live tokens; only the
    syntax hues are literal, each table `[ThemeExempt]`-justified). Discovery: `Names` / `TryGet(name)`.
    Scheme = a per-control property, NOT a persisted theme axis (revisit only if the user asks). The contrast
    floor applies to the DEFAULT palette only — scope the test so named third-party schemes (Monokai etc.) are
    exempt, documented in the test.
  - **Demo:** CodeDisplayDemos — a scheme picker (SegmentedControl) above a live CodeDisplay; CodeEditorDemos —
    a hand-built `new SyntaxTheme { … }` proving the custom path.
  - **Tests:** registry lookup; schemes track accent/surface for chrome colours; floor scoping.
  - **Depends:** T-5.23. **Model why:** registry + demo over an existing public seam.
  - **Accept:** 7+ named schemes selectable live; custom path demoed; default-only floor documented.

---

## Phase 6 — Shell, overlays, dialogs, navigation

`WindowDialog.cs`, `Drawer.cs` (contains `Sheet`) and `FileBrowserView.cs` are single-file clusters — their tasks
serialize as listed in §Sequencing.

- [ ] **T-6.1 — NotificationCard header alignment (one shared task)** · `Toast-1`, `NotificationBanner-3` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/NotificationCard.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`, `tests/Darkraise.Tests/Win32UI/NotificationTests.cs`.
  - **Approach:** ONE task, not two — both hosts embed the same `NotificationCard` (`Toast._card`,
    `NotificationBanner._card`). Derive a private `HeaderMode` in one place from
    `(_content is not null, string.IsNullOrEmpty(_title))` and consume it in ALL of `MeasureOverride` (`:157`),
    `PerformLayout` (`:183`), `OnPaintContent` (`:192`) AND `CloseRect`/`CloseHit` (`:266`, `:285`) so paint
    and hit-test cannot drift (the file's stated invariant). Cases: title present → icon/title/x share one
    header row, centred on the title's line box; no title → icon and x centre on the FIRST LINE of the message
    (measure one line via `Renderer.MeasureText` at `Tokens.FontSizeSm`); rich content → icon and x top-align
    at `PadV`. RIPPLE: NotificationBanner sizes its popup HWND from the measured card and pushes DWM
    corner/border attributes — any height change must keep `PositionBanners`/`AdvanceAnim`/DPI conversions in
    sync; NotificationTests has several paint-position pins that will move.
  - **Demo:** FeedbackDemos — three-case rows for BOTH Toast and NotificationBanner (title / message-only /
    rich content).
  - **Tests:** per-case icon/x/title geometry; hit == paint for the close target; updated position pins.
  - **Depends:** none. **Model why:** geometry + hit-test + a popup-HWND sizing ripple across two hosts.
  - **Accept:** all three alignment cases correct on both hosts; close button clickable exactly where drawn.

- [ ] **T-6.2 — Toast (and banner) default position → BottomRight** · `Toast-3` · **haiku** · gated D10
  - **Files:** `src/Darkraise.Win32UI/Controls/Toast.cs` (`:40`),
    `src/Darkraise.Win32UI/Controls/NotificationBanner.cs` (`:38`),
    `tests/Darkraise.Tests/Win32UI/NotificationTests.cs` (`:13`, `:16`),
    `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`.
  - **Approach (D10):** change both static `DefaultPosition` initialisers `TopRight → BottomRight`; update the
    two named tests asserting the old defaults; note the behavioural change for consumers in the commit body.
  - **Demo:** FeedbackDemos — default-position showcase copy updated.
  - **Depends:** T-2.11 (bottom placement must clear the taskbar first), D10. **Model why:** two initialisers +
    two named tests, fully specified.
  - **Accept:** default toasts/banners appear bottom-right above the taskbar.

- [ ] **T-6.3 — Sonner-style stacked toasts (hover to expand)** · `Toast-2` · **fable**
  - **Files:** `src/Darkraise.Win32UI/Controls/Toast.cs`, new `src/Darkraise.Win32UI/Controls/ToastStack.cs`
    (the group object), `src/Darkraise.Win32UI/Controls/NotificationCard.cs` (hover bubbling),
    `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/NotificationTests.cs`, `FrameSchedulerTests.cs`.
  - **Approach:** the largest shell item — a real sub-feature. Deliverables: (1) a per-(window, corner) GROUP
    object owning collapsed/expanded state (today the stacking is recomputed ad hoc in a static
    `PositionToasts`; the static `_active` list is shared across windows — key the group on OwnerWindow);
    (2) hover detection reaching the group — the toast node is `IsHitTestVisible = false`, so hover must bubble
    from `NotificationCard` (which already tracks `_closeHover` in OnMouseMove/OnMouseLeave) or from a dedicated
    hit rect over the collapsed stack; (3) two target geometries per toast — collapsed (~14px offset,
    depth-scaled ~0.95^depth, faded past depth 3) and expanded (today's `cardH + Gap` run) — with a SECOND
    animated scalar interpolating between them, independent of the enter/leave `_animProgress`; scale + Y ride
    `IVisualEffect.ApplyEffectTransform` (the world-space pivot recipe exists in `OverlayMotion.Apply` and
    `ModalDialog.ApplyCardZoom`); (4) newest-on-top paint order + z-ordered hit-testing so only the front
    card's close X is clickable while collapsed; (5) auto-dismiss suspended while hovered (`OnFrameTick`
    currently accumulates `_elapsedMs` unconditionally); (6) clean unregistration per the existing
    `StopAnim`/`OnDisposing` discipline — an idle stack must tick nothing. Opt-in flag (e.g.
    `Toast.StackBehavior = Expand|Stack`) with today's behaviour as default until reviewed.
  - **Demo:** FeedbackDemos — fire-5-toasts button; hover expands, un-hover collapses; timers pause on hover.
  - **Tests:** group geometry (collapsed/expanded targets), dismiss suspension, unregistration; motion feel is a
    manual demo pass.
  - **Depends:** T-6.1 (card geometry settles first), T-6.2. **Model why:** a new stateful animation group with
    hover routing, z-order, and scheduler-lifetime hazards — the definition of expensive-to-unwind.
  - **Accept:** Sonner behaviour end to end; zero idle ticking; only the front X clickable when collapsed.

- [ ] **T-6.4 — Persistent-notification forced-close demo + regression test** · `NotificationBanner-2` · **haiku** · *(already implemented control-side)*
  - **Files:** `samples/Darkraise.Win32UIDemo/Demos/FeedbackDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/NotificationTests.cs`.
  - **Approach:** the guard ALREADY ships on both hosts (`NotificationBanner.ShowCore` forces
    `_card.ShowClose = true` when duration ≤ 0; `Toast.ShowCore` identical). Add a demo showcase calling
    `Show(..., showClose: false, duration: TimeSpan.Zero)` with copy pointing out the X appears anyway, and a
    regression test asserting the forced-on for BOTH hosts (none exists today).
  - **Depends:** none. **Model why:** one demo section + one two-case test, both specified.
  - **Accept:** guard demonstrated and pinned.

- [ ] **T-6.5 — AlertDialog `BadgeContent` slot** · `AlertDialog-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/AlertDialog.cs`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/AlertDialogTests.cs`, `DialogLayoutTests.cs`.
  - **Approach:** the badge is hand-painted today (`FillEllipse` + `IconPainter.Stroke`, `:337-347`);
    `AlertDialogBody` is already a ContainerControl with real children. Add `private Control? _badgeContent` +
    `public Control? BadgeContent` accepting any Control (Icon, Image, Avatar); measure/arrange it into the
    existing 40px `BadgeSize` box in `MeasureOverride` (`:349`) and `PerformLayout` (`:362`); render INSIDE the
    tinted ellipse backdrop (keep the ellipse — it is the variant's identity; the content sits in it). Null →
    today's painted path unchanged. An `Image` child uses `SizeMode = Fill` semantics for the 40px box —
    depends on the T-1.5/T-3.1 stack; small glyphs must not upscale (ScaleDown for icons via Image, or host an
    `Icon` directly).
  - **Demo:** ModalDemos `BuildAlert` — an Image badge and an Avatar badge beside the default icon badge.
  - **Tests:** hosted-slot measure/arrange; default-path pins unchanged.
  - **Depends:** T-3.1 (for the Image case; an Icon-content case can land first). **Model why:** hosted child
    inside a dialog's hand-rolled measure/layout with a widely-subclassed public API.
  - **Accept:** any control renders in the badge; default byte-identical.

- [ ] **T-6.6 — AlertDialog `ContentAlignment` (badge + title + message)** · `AlertDialog-2`, `AlertDialog-3` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/AlertDialog.cs`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/AlertDialogTests.cs`.
  - **Approach:** ONE property drives both items (a centred badge over a left title is visually wrong):
    a new nested `enum AlertContentAlignment { Left, Center }` + `public AlertContentAlignment ContentAlignment`
    (Left = today's modals.md anatomy, default; Center = the request — there is NO framework-wide
    HorizontalAlignment enum; `Label.HAlign` is an int, so a control-scoped enum matches the nested-enum
    precedent). Center: badge `bx = contentArea.X + (contentArea.Width - BadgeSize) / 2f` (`:341` — and the SAME
    x feeds the T-6.5 BadgeContent arrange), `_titleLabel.HAlign = 1`, `_messageLabel` follows. Keep Left the
    default so the documented anatomy stays; note the Center option in modals.md.
  - **Demo:** ModalDemos — centred alert beside the default left one.
  - **Tests:** centred paint positions; default pins unchanged.
  - **Depends:** T-6.5 (same file/coordinates). **Model why:** alignment arithmetic through existing primitives.
  - **Accept:** one knob centres badge + title + message coherently; default untouched.

- [ ] **T-6.7 — WindowDialog body wrap + max-height scroll** · `WindowDialog-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/WindowDialogTests.cs`, `DialogLayoutTests.cs`.
  - **Approach:** root cause: the body row is a HORIZONTAL StackLayout which offers the wrapping Label
    `int.MaxValue` width, so it measures one unwrapped line and the dialog reserves one line of height. LOCAL
    fix only (the survey's option a): rebuild `BuildBody()` on a `DockLayout` — icon docked Left, Label Fill —
    so the label gets a bounded width. **Do NOT touch StackLayout's horizontal measurement** — that is a
    framework-wide change with a deliberate `Debug.Assert` tripwire (`StackLayout.cs:56-61`) and is explicitly
    out of scope. Then add the max-height half: cap the preset body height in `MeasureDialog` (which today has
    no cap beyond `MinDialogHeight = 140`) and wrap the preset message in a `ScrollViewer` so very long text
    scrolls (the backlog's "until it reaches the max height and a scrollbar appears").
  - **Demo:** WindowDialogDemos — the previously-clipped medium dialog (`:172-180` repro) now wrapping; a
    very-long-text dialog scrolling.
  - **Tests:** measured-height ≥ wrapped-text height; scroll appears past the cap; the file's measured-width
    pins re-verified.
  - **Depends:** none (first in the WindowDialog cluster). **Model why:** measurement bug with dialog-sizing
    ripple and an explicit forbidden-fix boundary.
  - **Accept:** no clipped text at any message length; long bodies scroll.

- [ ] **T-6.8 — WindowDialog owner backdrop blur** · `WindowDialog-3` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Window.cs`, `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/WindowDisabledDimTests.cs`.
  - **Approach:** the ModalDialog blur is same-window D2D (`FillRoundedRectBackdropBlur`) and cannot cross
    HWNDs — so push the effect into the OWNER: `Window.OnPaintForeground` already paints the flat
    `ScrimOwnerDim` while disabled (`:692-693`, driven by WM_ENABLE); swap/augment it with the same
    `FillRoundedRectBackdropBlur` call, gated on a new `Window.DisabledBackdropBlur` knob (default ON per the
    backlog, opt-out available; skip while minimised — blurring the whole client every paint has real GPU
    cost). `WindowDisabledDimTests` asserts the flat A==100 fill — update it.
  - **Demo:** WindowDialogDemos — open-dialog showcase copy notes the blurred owner (manual visual check;
    headless cannot see cross-window effects).
  - **Depends:** T-6.7 (cluster order; actually Window.cs, but keep the dialog demos coherent). **Model why:**
    reuse of an existing primitive at a new site with a named test update.
  - **Accept:** blocked owner blurs + dims; opt-out restores the flat scrim; test updated.

- [ ] **T-6.9 — WindowDialog content padding default** · `WindowDialog-4` · **haiku**
  - **Files:** `src/Darkraise.Win32UI/Controls/WindowDialog.cs` (`:56`),
    `tests/Darkraise.Tests/Win32UI/WindowDialogTests.cs` (`:119`),
    `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`.
  - **Approach:** lower `ContentPad` 24 → `Tokens.SpacingLg` (16), sourcing from the token so density tracks it.
    The per-dialog `ContentPadding` escape hatch already exists (the file dialog already passes 0). Update
    `ContentPadding_DefaultsTo24_PreservingMeasuredWidth` and re-verify the file's other measured-width pins.
  - **Demo:** WindowDialogDemos — copy notes the tighter default.
  - **Depends:** T-6.7/T-6.8 (cluster order). **Model why:** one constant + one named test.
  - **Accept:** default padding 16, density-tracking; tests moved.

- [ ] **T-6.10 — WindowDialog body/footer divider** · `WindowDialog-5` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/WindowDialog.cs`, `src/Darkraise.Win32UI/Dialogs/FileDialogs.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`, `tests/Darkraise.Tests/Win32UI/WindowDialogTests.cs`.
  - **Approach:** in `BuildContent`, dock a `Divider` Bottom AFTER the footer add and BEFORE the body add
    (DockLayout add order is load-bearing — the existing comment at `:235-237` documents it), gated on
    `public bool ShowFooterDivider = true` and skipped when there is no footer. `MeasureDialog` sums children
    heights so the 1px is picked up automatically — height pins may shift by 1. The FILE DIALOG host sets
    `ContentPadding = 0` and paints its own hairlines — it must opt out (`ShowFooterDivider = false` in
    `FileDialogs.ShowWindow`).
  - **Demo:** WindowDialogDemos — footer dialog with the divider; a no-footer dialog without one.
  - **Tests:** divider present/absent per flag/footer; height pins updated.
  - **Depends:** cluster order. **Model why:** add-order-sensitive dock insertion with a named opt-out.
  - **Accept:** hairline separates body from footer; file dialog unaffected.

- [ ] **T-6.11 — WindowDialog blocked-owner attention flash** · `WindowDialog-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Window.cs`, `src/Darkraise.Win32UI/Controls/WindowDialog.cs`,
    `src/Darkraise.Win32UI/Core/NativeMethods.User32.cs`, `samples/Darkraise.Win32UIDemo/Demos/WindowDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/WindowDialogTests.cs`.
  - **Approach:** REPRO FIRST — no flash mechanism exists at all (`FlashWindowEx` never P/Invoked;
    `WM_NCACTIVATE` declared but unhandled). Likely cause: the OS flashes a modal via `WM_NCACTIVATE`, but the
    client-drawn `WindowTitleBar` only reacts to `WM_ACTIVATE`, so the flash repaints nothing. Prove which
    message arrives on an owner click, then: (a) route `WM_NCACTIVATE` into `_titleBar.WindowActive` beside the
    existing `WM_ACTIVATE` branch, and (b) add `WindowDialog.FlashAttention()` — a short caption/card pulse via
    the existing `Window.FrameScheduler` + a new `[LibraryImport] FlashWindowEx` — invoked when the disabled
    owner is clicked. Headless-unverifiable (no HWND in tests) — manual demo confirmation is the acceptance
    path; say so in the commit.
  - **Demo:** WindowDialogDemos — "click the blocked owner" showcase with the now-visible flash.
  - **Tests:** what is unit-assertable (pulse state machine); the rest manual.
  - **Depends:** cluster order. **Model why:** new native interop + a message the codebase never handled +
    repro-first.
  - **Accept:** clicking the blocked owner produces an unmistakable flash on the dialog.

- [ ] **T-6.12 — Drawer three-part anatomy (Header/Body/Footer)** · `Drawer-2`, `Sheet-2` (header half) · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Drawer.cs` (also contains `Sheet`),
    `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`, `tests/Darkraise.Tests/Win32UI/DrawerAnimationTests.cs`,
    `OverlayCloseInputTests.cs`, `FocusScopeTests.cs`.
  - **Approach:** the anchor task for the Drawer/Sheet cluster. Mirror ModalDialog's proven anatomy rather than
    inventing one: `public Control? Header`, `public Control? Footer` beside `Content` (`:250-267`);
    `HeaderH`/`FooterH` reserves; header/footer hairlines painted in `OnPaintContent` beside the sheet chrome
    (`:301-303`); arrange all three in `PerformLayout` (`ModalDialog.cs:512-557` arrange + `:460-501` hairlines
    are near line-for-line templates). PRESERVE the `_reorderingCloseButton` last-child dance (`:313-338`) —
    breaking it corrupts layout re-entrantly. The `IVisualEffect` slide and the painted chrome must move in
    lockstep for all three parts. `Sheet` inherits everything — verify both.
  - **Demo:** ModalDemos — Drawer and Sheet with header title + footer action row.
  - **Tests:** three-part arrange geometry; hairline ops; close-button ordering preserved; focus scope intact.
  - **Depends:** none (first in cluster). **Model why:** structural change to two shipped overlays with an
    animation/paint lockstep requirement.
  - **Accept:** Header/Body/Footer render and animate as one sheet on both controls; existing single-Content
    consumers unaffected (null header/footer = today).

- [ ] **T-6.13 — Drawer/Sheet close button in the header row** · `Drawer-1`, `Sheet-2` (completion) · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Drawer.cs`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/OverlayCloseInputTests.cs`.
  - **Approach:** with T-6.12's header band in place, move the X inside it — vertically centred beside the
    title, the header content's right edge pulled in by the X (mirror `ModalDialog.CloseRect(card)` `:606` and
    the title-inset at `:463`). `ShowCloseButton` (already shipped — the "optional" half of Sheet-2) keeps
    collapsing the reserve. Demo the optional-close showcase explicitly.
  - **Demo:** ModalDemos — Sheet with title + in-header X; a `ShowCloseButton = false` variant.
  - **Tests:** X geometry inside the header; hide path.
  - **Depends:** T-6.12. **Model why:** placement change against an in-file template.
  - **Accept:** X aligns with header content; optional half demoed.

- [ ] **T-6.14 — Drawer scrollable body + demo** · `Drawer-3`, `Drawer-4` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Drawer.cs`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DrawerAnimationTests.cs`, `ScrollViewerOverflowTests.cs`.
  - **Approach:** `public bool ScrollBody` — when true, `Content` is auto-wrapped in an internal `ScrollViewer`
    filling the body rect (the backlog's "Body must be scrollable" argues for the built-in, not just docs).
    CAREFUL: auto-wrap changes the visual tree the consumer handed in — `Content` getter must keep returning
    the consumer's control; Remove/dispose semantics must target the consumer control, not the wrapper; wheel
    routing must reach the inner ScrollViewer through the drawer's focus scope.
  - **Demo:** ModalDemos — a tall-content drawer scrolling (this IS Drawer-4).
  - **Tests:** wrapper transparency (getter identity, dispose path); scroll within the animated sheet.
  - **Depends:** T-6.12. **Model why:** tree-wrapping with ownership semantics, bounded scope.
  - **Accept:** tall bodies scroll; consumer-facing Content identity preserved.

- [ ] **T-6.15 — Sheet drag handle + swipe-down dismiss** · `Sheet-1` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/Drawer.cs`, `samples/Darkraise.Win32UIDemo/Demos/ModalDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/DrawerAnimationTests.cs`, `InputRouterCaptureTests.cs`.
  - **Approach:** paint a pill grabber top-centre of the sheet (after the sheet fill at `:301`); on press inside
    the grabber band, capture via `OwnerWindow?.InputRouter?.Capture(this)` (the ImageView pattern), drive the
    EXISTING `_animProgress` scalar down as the pointer moves (the whole slide already runs off it through
    `SheetSlide()`/`ApplyEffectTransform` — a drag is just an external driver, no new engine); on release snap
    back (`_animTarget = 1`) past the threshold or dismiss (`IsOpen = false`). HAZARDS (all named): the
    IFrameTickable tick must NOT advance `_animProgress` toward `_animTarget` mid-drag; capture must release on
    EVERY exit path (Esc, scrim click, dispose) or the app becomes unclickable; Esc/scrim dismissal must still
    work mid-drag. Gate on `Side == Bottom` via `ShowDragHandle` (default true for Sheet, false for Drawer).
  - **Demo:** ModalDemos Sheet — drag-to-dismiss showcase with instruction copy.
  - **Tests:** drag drives progress; release-below-threshold snaps back; capture released on all exits (the
    capture suite has precedents); reduced-motion path.
  - **Depends:** T-6.12 (grabber sits above the header band). **Model why:** input capture + animation-engine
    interplay — two systems fighting over one scalar.
  - **Accept:** swipe-down dismisses, partial drag snaps back, nothing ever wedges input.

- [ ] **T-6.16 — File dialogs: empty-folder ".." row unclickable** · `FileDialogs-1` · **haiku**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs` (`BuildEmptyOverlay`, `:262-286`),
    `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`, `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`.
  - **Approach:** `_emptyOverlay.IsHitTestVisible = false;` — the overlay Panel's CHILDREN already opt out but
    the Panel itself defaults hit-visible, is ArrangeFill'd over the whole list (no-layout branch ignores its
    Margin), and wins reverse z-order, swallowing the ".." row. One line + a regression test.
  - **Demo:** FileDialogDemos — empty-folder walkthrough copy (".." stays clickable).
  - **Depends:** none (first in the FileBrowserView cluster). **Model why:** verified one-line fix.
  - **Accept:** ".." navigates in an empty folder; overlay still renders.

- [ ] **T-6.17 — File dialogs: drive-root enumeration survives access-denied** · `FileDialogs-5` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs` (`Refresh`, `:685-723`),
    `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs`, `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`,
    `FileBrowserLogicTests.cs`.
  - **Approach:** two converging causes. (A) `EnumerateFileSystemInfos()` parameterless uses
    `EnumerationOptions.Compatible` (`IgnoreInaccessible = false`) — `C:\` reliably throws on
    `System Volume Information`, and the `AddRange` calls sit AFTER the loop so the throw discards everything
    collected → "This folder is empty". Fix: `new EnumerationOptions { IgnoreInaccessible = true }` + collect
    incrementally so partial results survive. DELIBERATE CHOICE REQUIRED: `AttributesToSkip` default
    (Hidden|System) changes which entries appear — today hidden/system files show (Compatible sets 0); keep
    showing them (`AttributesToSkip = FileAttributes.System` only for the throw-prone system dirs is NOT
    expressible — set `AttributesToSkip = 0` explicitly and rely on IgnoreInaccessible) so behaviour changes
    minimally; note it in the commit. (B) Folder mode defaults `_currentDir` to `GetCurrentDirectory()` while
    the nav highlights the nearest-ancestor drive — switch the Folder-mode default to a Quick-access folder
    (Documents) so the highlight matches the listing; `SelectedNavIndex`'s ancestor semantics are tested —
    leave them, change the default.
  - **Demo:** FileDialogDemos — Open Folder walkthrough (drive click now lists).
  - **Tests:** logic tests for the new default; enumeration behaviour where fakeable.
  - **Depends:** T-6.16 (cluster). **Model why:** BCL enumeration semantics + a behaviour decision to encode.
  - **Accept:** clicking C:\ lists its children; partial results on residual errors; nav highlight honest.

- [ ] **T-6.18 — File dialogs: preview never upscales** · `FileDialogs-3` · **haiku**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs` (`BuildPreviewPane`, `:390-433`),
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`.
  - **Approach:** set `_previewImage.SizeMode = ImageSizeMode.ScaleDown` (the T-3.4 ImageView property). Small
    images render 1:1 centred; large ones contain-fit. One property + demo copy.
  - **Demo:** FileDialogDemos — preview copy notes true-size behaviour for small images.
  - **Depends:** T-3.4. **Model why:** one property set, fully specified.
  - **Accept:** a 16px icon previews at 16px, not 170px.

- [ ] **T-6.19 — File dialogs: inline new-folder row** · `FileDialogs-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`, `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs`
    (reuse `NextNewFolderName`/`IsValidFolderName` unchanged), `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`, `FileBrowserLogicTests.cs`.
  - **Approach:** replace the docked `_newFolderBar` strip with the native-Explorer shape: insert a placeholder
    row into the listing and open a themed inline TextBox over it via the T-2.8 editor host (the ListBox row
    overlay positions from `_list.ItemHeight` + scroll offset). Commit path unchanged
    (`Directory.CreateDirectory` → refresh → select). ENTER ROUTING: `TriggerConfirm()` currently routes Enter
    to the folder editor when visible, and the sync `DialogModalHost.Run` intercepts VK_RETURN — the inline
    editor's Enter must commit the folder name, not confirm the dialog. Scrolling while the editor is open must
    move or dismiss it (pick dismiss-on-scroll — simplest and matches Explorer's rename behaviour under
    scroll). Esc cancels and removes the placeholder row.
  - **Demo:** FileDialogDemos — New Folder walkthrough showcase.
  - **Tests:** logic tests unchanged; view tests for placeholder insertion/cancel; Enter routing where headless.
  - **Depends:** T-2.8, T-6.17 (cluster). **Model why:** editor-over-row + modal Enter routing + scroll
    interplay in a 876-line composite view.
  - **Accept:** New Folder edits in-list like Explorer; Enter commits the name; Esc cancels cleanly.

- [ ] **T-6.20 — File dialogs: multi-file selection** · `FileDialogs-4` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`, `src/Darkraise.Win32UI/Dialogs/FileBrowserLogic.cs`,
    `src/Darkraise.Win32UI/Dialogs/FileDialogs.cs`, `src/Darkraise.Win32UI/Dialogs/FileBrowserDialog.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`, `tests/Darkraise.Tests/Win32UI/FileBrowserViewTests.cs`,
    `FileBrowserLogicTests.cs`.
  - **Approach:** the list capability ships (`ListBox.SelectionMode`/`SelectedIndices` with Ctrl/Shift) — this is
    plumbing: a `bool multiSelect` ctor flag setting `ListSelectionMode.Multiple`;
    `FileBrowserLogic.ResolveResults(...) : IReadOnlyList<string>` beside `ResolveResult`;
    `event Action<IReadOnlyList<string>>? ConfirmedMany` (keep `Confirmed` for source compat);
    `FileDialogs.OpenFilesAsync(...) : Task<IReadOnlyList<string>?>`; `OnSelect` renders the quoted
    multi-name string in the name box like the native dialog. ALL THREE hosts must wire the multi path
    (ShowWindow, ShowOverlay, the sync `FileBrowserDialog`) or extra selections silently drop.
  - **Demo:** FileDialogDemos — an Open Files (multi) trigger showing the returned list.
  - **Tests:** ResolveResults cases; quoted name-box; three-host wiring where testable.
  - **Depends:** cluster order. **Model why:** additive plumbing across four files with an enumerated checklist.
  - **Accept:** Ctrl/Shift multi-select returns all paths from every host.

- [ ] **T-6.21 — Breadcrumb background chrome** · `FileDialogs-6` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs`, `tests/Darkraise.Tests/Win32UI/BreadcrumbBarTests.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`.
  - **Approach:** override `ComputeBoxStyle` → `{ Background = Tokens.Surface1, BorderColor = Tokens.BorderSubtle,
    BorderWidth = 1f, Radius = new CornerRadius(Tokens.RadiusMd) }` (NotificationCard's is the shape to copy).
    TRAP (named): `UsesBoxModel = true` + a border insets the content area, but the file relies on
    `ComputeItems(Width)` / `it.X` sharing one origin for paint AND hit-test — either keep `BorderWidth = 0`
    with fill+radius only, or update BOTH ComputeItems call sites for the inset origin. Verify hover chips and
    segment clicks still align.
  - **Demo:** FileDialogDemos — the bar now reads as a field, like Explorer.
  - **Tests:** BreadcrumbBarTests — hit/paint origin agreement under the new chrome.
  - **Depends:** cluster interleave allowed. **Model why:** small chrome change with a named origin trap.
  - **Accept:** subtle field background; clicks land exactly on chips.

- [ ] **T-6.22 — Breadcrumb reserved tail + click-to-edit path** · `FileDialogs-7` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/BreadcrumbBar.cs`, `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`, `tests/Darkraise.Tests/Win32UI/BreadcrumbBarTests.cs`,
    `FileBrowserViewTests.cs`.
  - **Approach:** two halves. (1) Reserve the tail: pass `Width - EditAffordanceWidth` as `available` into
    `FileBrowserLogic.CollapseBreadcrumb` at both BreadcrumbBar call sites (`:68`, `:91`) — the collapse
    algorithm itself needs no change; BreadcrumbBarTests' collapse-output pins gain the reserved width.
    (2) Path-edit mode: `event Action? EditRequested` raised from `OnMouseDown` when the hit misses every chip;
    `FileBrowserView` swaps the breadcrumb for a TextBox pre-filled with `_currentDir`, `SubmitOnEnter = true`,
    docked Fill. TRAP (named): swap the docked child with **Detach, not Remove** — Remove disposes the subtree
    (the documented ModalDialog/Drawer trap). Submit → `NavigateTo` for a directory, `Confirmed` for a file;
    accept quoted pasted paths; Esc or focus loss restores the breadcrumb.
  - **Demo:** FileDialogDemos — click-the-empty-tail → type/paste a path → navigate.
  - **Tests:** tail reservation; EditRequested hit logic; restore paths.
  - **Depends:** T-6.21 (same file). **Model why:** runtime child-swap in a DockLayout with a dispose trap +
    Enter/Esc routing.
  - **Accept:** Explorer-style path editing including paste; breadcrumb restores cleanly.

- [ ] **T-6.23 — File overlay host parity (title, close, size)** · `FileDialogs-8`, `FileDialogs-9` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Dialogs/FileDialogs.cs` (`ShowOverlay`, `:108-149`),
    `src/Darkraise.Win32UI/Controls/ModalDialog.cs`, `samples/Darkraise.Win32UIDemo/Demos/FileDialogDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/ModalDialogTests.cs`, `FileBrowserViewTests.cs`.
  - **Approach:** the host/content split ALREADY exists and the overlay already shows the title header — the
    remaining deltas are small: (1) `ShowCloseButton = true` in ShowOverlay (`dialog.Closed` with `captured`
    null already yields a correct cancel — zero extra wiring); (2) SIZE: add the missing height seam to
    ModalDialog — `public int? CardHeight` mirroring `CardWidth`'s exact clamp-bypass semantics in `CardRect`
    (`MaxCardH = 600` is a private const with no override today; additive public API, still clamped to owner
    bounds minus Margin so the card never overflows the window); then in ShowOverlay set `CardWidth` ≈ 980
    (or owner-derived) and `view.Width` past 640 so the preview pane survives
    (`FileBrowserView.PerformLayout` hides it below 640).
  - **Demo:** FileDialogDemos — overlay-vs-window comparison showcase, now visually equivalent (3 panes + title
    + close in both).
  - **Tests:** ModalDialogTests — CardHeight seam clamp cases; overlay close = cancel.
  - **Depends:** cluster interleave allowed. **Model why:** enumerated small changes + one additive API seam on
    a widely-used control.
  - **Accept:** overlay file dialog = window file dialog in content, title, close, and pane count.

- [ ] **T-6.24 — Menubar customization knobs** · `Menubar-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Menu.cs`, `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs`,
    `tests/Darkraise.Tests/Win32UI/MenuTests.cs`, `MenuRenderingEllipsisTests.cs`.
  - **Approach:** add `BackgroundColor : Color?`, `ItemCornerRadius : int?`, `ItemPadding : int?`, and
    `ItemHoverFill`/`ItemOpenFill : Color?` overrides. `ComputeBoxStyle` folds `BackgroundColor` over
    `SurfaceHeader`; the item highlight `FillRectangle` becomes `FillRoundedRect` when a radius is set. The
    universal `Control.BorderColor`/`BorderThickness`/`CornerRadius` knobs already exist — verify Menu's
    literals do not shadow them (route through the normal box-model merge). HIT PARITY (named): `IndexFromX`/
    `GetItemX` derive from the same width math as painting — an `ItemPadding` change updates BOTH. The
    `ShowChrome=false` path exists for WindowTitleBar hosting — must not regress.
  - **Demo:** OverlayDemos menubar — a custom-styled bar (tinted background, rounded items) beside the default.
  - **Tests:** knob application; hit/paint width agreement under custom padding; title-bar-hosted bar unchanged.
  - **Depends:** none. **Model why:** several knobs with one named parity constraint.
  - **Accept:** custom background/radius/padding render; clicks track exactly; default byte-identical.

- [ ] **T-6.25 — Menubar hover transfer between open menus** · `Menubar-2` · **opus**
  - **Files:** `src/Darkraise.Win32UI/Controls/MenuPopup.cs`, `src/Darkraise.Win32UI/Controls/Menu.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/OverlayDemos.cs`, `tests/Darkraise.Tests/Win32UI/MenuTests.cs`,
    `MenuKeyboardTests.cs`.
  - **Approach:** the transfer is ALREADY CODED in `Menu.OnMouseMove` but dead — the root `MenuPopup` holds
    mouse capture, so the menubar never sees WM_MOUSEMOVE. Give MenuPopup a bar-hover escape hatch: an internal
    `Func<POINT, int>? BarItemHitTest` set by Menu beside `Trigger`; in `RouteMove()`'s miss branch,
    `GetCursorPos` and ask the bar which top-level index is under the cursor; if it differs from `_openIndex`,
    call back into `Menu.OpenDropdown(index)` — **DEFERRED via `MessageLoop.BeginInvoke`**, never inline:
    `OpenDropdown` → `CloseDropdown` → `CloseAll()` does `ReleaseCapture` + `PopOverlay` + a leave animation,
    and running that re-entrantly inside the popup's own WM_MOUSEMOVE is the named hazard. Menu already
    computes item rects (`GetItemX`/`ItemScreenRect`) — only a whole-bar variant is new. Keyboard transfer
    already works and must not regress. Headless-unverifiable (real HWND capture) — manual demo confirmation.
  - **Demo:** OverlayDemos menubar — open File, sweep to Edit/View: menus transfer like native.
  - **Tests:** keyboard suites green; the hit-test seam unit-tested; the transfer itself manual.
  - **Depends:** T-6.24 (same files). **Model why:** re-entrancy + mouse capture across HWNDs — the survey's
    named main hazard.
  - **Accept:** hover transfers open menus smoothly with no capture wedge or flicker.

- [ ] **T-6.26 — ToolBar style variants (incl. Visual Studio look)** · `Toolbar-1` · **sonnet**
  - **Files:** new `src/Darkraise.Win32UI/Controls/ToolBarVariant.cs`, `src/Darkraise.Win32UI/Controls/ToolBar.cs`,
    `samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs`, `tests/Darkraise.Tests/Win32UI/ToolBarTests.cs`.
  - **Approach:** `ToolBarVariant { Default, Flat, Elevated, Ide }` following the SegmentedVariant/TabVariant
    shape. Each variant maps to a ComputeBoxStyle recipe (surface tier, hairline edges, radius, shadow) + a
    default button variant + a thickness. `Ide` (the VS look): SurfaceHeader/Surface2 fill, hairlines on BOTH
    top and bottom, ~28px thickness, tighter item padding, Ghost items — and it drives the Sm size that
    `AddToggleGroup` currently forces per-helper, centrally. CONSTRAINT (named): thickness and ToolBarLayout
    spacing are rebuilt on `OnThemeChanged` — the variant must participate in that rebuild or a theme/density
    switch silently resets it. Toolbars embed in AppBar/shells — Default must stay byte-identical.
  - **Demo:** NavigationDemos — all variants, horizontal + vertical, with an Ide-variant mini "VS toolbar".
  - **Tests:** per-variant thickness/chrome; theme-switch retention.
  - **Depends:** none. **Model why:** enum-to-recipe mapping with one lifecycle constraint.
  - **Accept:** four variants incl. a credible VS look; theme switches keep the variant.

- [ ] **T-6.27 — StatusBar control + demo-shell integration** · `StatusBar-1` · **opus**
  - **Files:** new `src/Darkraise.Win32UI/Controls/StatusBar.cs`, `src/Darkraise.Win32UI/Controls/AppShell.cs`,
    `src/Darkraise.Win32UI/Mvvm/AppShellViewModel.cs`, `src/Darkraise.Win32UI/Controls/Window.cs` (small additive
    events), `src/Darkraise.Win32UI/Builder/View.cs` + Draml pair,
    `samples/Darkraise.Win32UIDemo/ViewModels/ShellViewModel.cs`, `samples/Darkraise.Win32UIDemo/Demos/StatusDemos.cs`,
    `src/Darkraise.Win32UI/Dialogs/FileBrowserView.cs` (adopt), `tests/Darkraise.Tests/Win32UI/AppShellTests.cs`,
    new `StatusBarTests.cs`.
  - **Approach:** (1) promote the existing composition recipe (StatusDemos' strip + `FileBrowserView.BuildStatusBar`)
    into a real `StatusBar : Panel` — Height 24, Header surface, top hairline, `Message` + `AddCell`/`Cells`
    API; retarget the StatusDemos page and FileBrowserView onto it. (2) `AppShell.StatusBar` +
    `AppShellViewModel.StatusBar` slots docked Bottom and added BEFORE `BottomPanel` in `BuildLayout` (dock add
    order decides the outermost strip — AppShellTests covers the root layout). (3) Window API: verify what is
    public; add small additive `Window.Moved`/`Resized`/`StateChanged` events (WM_MOVE/WM_SIZE hooks) as
    needed — position/state are not publicly exposed today. (4) Demo-shell wiring in ShellViewModel: total
    demos = `ComponentDemos.All.Count`; total controls = REFLECTION IN THE DEMO APP ONLY (the library is
    IsAotCompatible — never put the scan in Win32UI) counting public non-abstract `Control` subclasses; current
    page via `AppShell.CurrentPageKey` + `Navigated`; font via `ThemeManager.Current.FontFamily` on
    `TokensChanged`; window size/position/state via the new events.
  - **Demo:** the demo SHELL itself gains the live status bar (this is the item); StatusDemos retargets to the
    real control.
  - **Tests:** StatusBarTests (cells/message); AppShellTests updated for the new slot; Window event smoke.
  - **Depends:** none. **Model why:** new public control + shell layout change + additive native-event API
    across library and app.
  - **Accept:** the demo app shows live controls/demos/page/size/position/state/font; FileBrowserView adopts
    the control; AOT publish still clean.

- [ ] **T-6.28 — TabControl: menu overflow scrolls selection into view** · `TabControl-1` · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Controls/Tabs/TabControl.cs` (`:107-118`),
    `samples/Darkraise.Win32UIDemo/Demos/NavigationDemos.cs`, `tests/Darkraise.Tests/Win32UI/TabOverflowControllerTests.cs`,
    `TabControlSelectionTests.cs`, `TabStripLayoutTests.cs`.
  - **Approach:** drop the `OverflowMode == TabOverflowMode.Scroll` gate on the `ActiveTabIndex` setter's
    `ScrollIntoView` (keep the bounds checks — `_lastLayout.TabBounds` can be stale/empty right after a tab-set
    mutation and the fix must not assume fresh layout); `_layoutDirty` is already set so the strip re-lays out
    and `GetHiddenTabIndices` recomputes the menu for free. Verify `TabStripLayout` reserves the chevron zone
    consistently in Menu mode. LEAVE the deliberate Menu-mode wheel early-out (`:1099-1102`) alone. Any test
    asserting zero scroll offset in Menu mode moves.
  - **Demo:** NavigationDemos tabs overflow section — pick a hidden tab from the menu: it scrolls into view and
    the menu recomputes.
  - **Tests:** menu-mode ScrollIntoView case; stale-bounds guard case.
  - **Depends:** none. **Model why:** near-one-line gate removal with a stale-layout caveat and test moves.
  - **Accept:** selecting from the overflow menu reveals the tab; the menu lists only still-hidden tabs.

---

## Phase 7 — Parity sweep and final verification

- [ ] **T-7.1 — Draml/Builder/schema parity sweep + docs sync** · closes all registration riders · **sonnet**
  - **Files:** `src/Darkraise.Win32UI/Draml/DramlRegistry.cs`, `src/Darkraise.Win32UI.Generators/DruiSchema.xsd`,
    `src/Darkraise.Win32UI.Generators/DramlEmitSchema.cs`, `src/Darkraise.Win32UI/Builder/View.cs`,
    `docs/win32ui/design/controls-catalog.md`, `docs/win32ui/known-limitations.md`.
  - **Approach:** audit every new public control/property from Phases 1–6 (Image, AvatarGroup, StatusBar,
    ThemeModeToggle; SizeMode/Size/variant/read-only/placement properties across ~20 controls) against the
    registry, the XSD, the emit schema and the View factories; `DramlEmitSchemaParityTests` must pass; update
    the controls catalog for the new controls and the VirtualizedDropdownMenu removal; refresh
    known-limitations for anything this plan fixed or deliberately deferred (animated GIF, WebP/WIC, MenuPopup
    windowing).
  - **Depends:** all phases. **Model why:** broad checklist audit with a hard parity test as the oracle.
  - **Accept:** parity tests green; docs list the true control set.

- [ ] **T-7.2 — Final verification pass** · plan close-out · **opus**
  - **Approach:** full suite (`dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj`) green; build 0
    errors/warnings; NativeAOT publish of `samples/Darkraise.Win32UIDemo` still succeeds and launches; a
    both-themes manual pass over EVERY demo page touched by this plan (the demo rule's final check), including
    the HWND-only behaviours no test can see: Ctrl+C copy, menu hover transfer, dialog flash, owner blur,
    sheet drag, cascade settle, taskbar clearance; coverage matrix in Appendix A re-verified — every backlog ID
    maps to a completed task; `dotnet build-server shutdown` + no orphaned hosts at the end.
  - **Depends:** everything except T-7.3 (deferred). **Model why:** judgment calls on residual failures and
    visual regressions.
  - **Accept:** the Done definition at the top of this plan holds in full.

<a id="t-73"></a>

- [ ] **T-7.3 — Flip the button-family stretch default** · `Button-1` · **opus** · ⏸ **DEFERRED (D9) — runs only
  on a later explicit user yes** *(was T-2.4; moved here 2026-07-22)*
  - **Why last:** this is the only task in the plan that changes the look of code the user has already written.
    Every vertical stack in every consuming app re-flows. Running it after T-7.2 means the whole plan is
    verified green first, so any visual fallout is unambiguously attributable to this one commit — and the plan
    can close without it if the review says no.
  - **Files:** `src/Darkraise.Win32UI/Controls/Button.cs`, `Toggle.cs`, `Swap.cs`, `ButtonGroup.cs`;
    `tests/Darkraise.Tests/Win32UI/StackLayoutTests.cs`, `BasicControlsTests.cs`, `GapLadderTests.cs`;
    `samples/Darkraise.Win32UIDemo/Demos/ButtonsDemos.cs`.
  - **Approach:** `StretchesCrossAxis => FullWidth` becomes the real default on Button (and Toggle, Swap,
    ButtonGroup — confirm each against its demo pages); every vertical stack in the demo app changes — do a full
    both-themes demo pass and review deliberately, page by page. Update the ButtonsDemos annotation at `:81-83`
    that documents the old behaviour. The escape hatch already shipped in T-2.3: anything that needs the old
    look sets `FullWidth = true`.
  - **Demo:** ButtonsDemos "Default width fits content" section: unstretched button vs `FullWidth` vs explicit
    `Width`, in a visible-width column.
  - **Tests:** StackLayout/BasicControls/GapLadder pins move in the same commit.
  - **Depends:** T-2.3 (the seam), T-7.2 (clean baseline), and an explicit user yes on D9.
    **Model why:** app-wide visual change; needs judgment on which controls opt out.
  - **Accept:** buttons shrink-wrap by default; `FullWidth` restores the old look; full both-themes demo pass
    reviewed and accepted; suite green. **If this task lands, re-run T-7.2's visual pass afterwards.**

---

## Already implemented — do NOT re-plan the control work

The user explicitly wants pushback where the backlog assumes a gap that does not exist. These items are satisfied
in the shipped code; their tasks are demo/test/plumbing-only, and announcing them as new features would be
inaccurate:

| Backlog item | Reality (verified) | Remaining work |
|---|---|---|
| Badge-1 (affix icon) | `Badge.Icon`/`IconPosition`(Leading+Trailing)/`IconSize` all ship; only Leading is demoed | T-3.14 demo only |
| Toggle-1 (manual size) | `Toggle.MeasureOverride` honours explicit sizes on every branch | T-5.5 demo only |
| Textbox-1 (affixes) | `AdornedInput` + builder (`Prefix`/`Suffix`/`LeadingIcon`/`TrailingIcon`/…) fully public | T-5.9 demo only |
| ListBox-1 / ComboBox-1 (virtualization) | Both windows their rows unconditionally; MultiSelect too | T-2.10 public knob + T-4.11 demos |
| NotificationBanner-2 (fallback close) | Both hosts already force the X on when duration ≤ 0 | T-6.4 demo + regression test |
| Sheet-2 (optional close) | `Drawer.ShowCloseButton` ships and collapses the header reserve | header placement via T-6.12/T-6.13 |
| DataGrid-1c / Treeview-3 ("use built-in TextBox") | The editors ARE framework TextBoxes; the raw-EDIT look is the `InlineHost` chrome gap | T-2.8 fixes the chrome, not the control choice |
| Image-2 (common formats) | GDI+ file decode already covers PNG/JPEG/BMP/GIF/TIFF/ICO | T-3.3 proof; byte-decode via T-1.2 |
| Image-4 (alpha) | Premultiplied end to end by construction (decoder PARGB → D2D premultiplied) | T-3.3 proof + contract docs |
| CodeDisplay-5 (custom theme) | `CodeDisplay.SyntaxTheme` is public settable; `SyntaxTheme` public with init props | T-5.24 registry + demo |
| FileDialogs-8 (host/content reuse) | `FileBrowserView` is host-agnostic; the overlay already shows the title header | T-6.23 few-line parity |
| Carousel-2 (dot transition) | A 90ms colour cross-fade already ships; geometry is deliberately fixed | T-3.8 adds the width tween per D1 |

**Design-contract pushback (misconception flags):** Carousel-2/-3 (containers.md bans travelling/overlaid dots),
Banner-1 (feedback.md specs the square docked strip), Calendar-1 (reverts review decision DR-35), CascadeSelect-2
(selection.md's cited rule), Resizable-1 (containers.md's "accent = drag only"), Treeview-1 Filled variant
(data.md:143's mandated outline), CodeDisplay-3 (the universal chrome-knob contract), CodeDisplay-4 (code.md's
8-hue cap + the enforced 4.5:1 contrast floor). Each is planned as an explicit decision gate + same-commit doc
amendment — never a silent flip.

---

## Model summary and critical path

| Model | Tasks | Share | Typical work |
|---|---|---|---|
| haiku | 14 | 13% | demo showcases, named one-liners, default flips with named tests |
| sonnet | 57 | 54% | single-control variants/states/paint fixes with enumerated call sites |
| opus | 29 (1 optional T-4.17, 1 deferred T-7.3) | 28% | renderer/layout seams, new controls, native interop, repro-first bugs |
| fable | 5 | 5% | ImageSource, inline-editor host, composite grid editors, ThemeSettings API, toast stack |
| **Total** | **105** | | one focused commit per task |

**Critical path (longest dependency chains):**

1. `T-1.2 → T-1.3 (fable) → T-3.1 → T-3.2 → T-3.3` — the Image control spine; T-3.5/T-6.5/T-6.18 hang off it.
2. `T-2.7 → T-2.8 (fable) → T-4.3 (fable)` and `T-2.8 → T-6.19` — the inline-editor spine.
3. `T-6.12 → T-6.13/T-6.14/T-6.15` — the Drawer/Sheet single-file chain.
4. `T-6.1 → T-6.3 (fable)` — notification geometry before the toast stack.

Everything outside these chains parallelises by scope. Both REQUIRED gates are now resolved (D7 approved,
D9 deferred to T-7.3), so the five fable tasks are the remaining schedule risks to front-load.

---

## Risks

- **Design-doc conflicts are the top process risk.** Eight items overturn documented, test-pinned rules (list
  above). Every such task names its doc and its breaking tests; the doc amendment lands in the same commit or
  the next reader reverts the change.
- **Known test breakers, by name:** CarouselTests `:193/:217/:284/:345` (T-3.7/T-3.8/T-3.9) ·
  BannerTests `:60` (T-3.16) · NotificationTests `:13/:16` (T-6.2) · WindowDialogTests `:119` (T-6.9) ·
  WindowDisabledDimTests (T-6.8) · ResizableTests `:315-333` (T-5.15) · CollapsibleTests op-name pins (T-5.14) ·
  ColorPickerTests op-name pins (T-5.16) · DataGridAlignmentTests/SortIconTests (T-4.7) ·
  DataGridCellControlTests (T-2.9) · TagsInputTests `:410` is a FALSE GREEN and gets rewritten (T-4.15).
  Budget a full ~6,800-test run per merged wave, not per commit.
- **Headless blind spots** — the suite is HWND-free, so these ship only with manual demo verification (named in
  their tasks): CodeDisplay clipboard (T-5.20), menubar hover transfer (T-6.25), dialog flash (T-6.11), owner
  blur (T-6.8), sheet drag (T-6.15), cascade settle (T-4.13), taskbar clearance (T-2.11), inline-editor chrome
  (T-2.8/T-4.3).
- **GPU/perf cliffs:** never route the Image control through `DrawImageData` (one-entry reference-keyed cache =
  full re-upload per image per frame — tests will NOT catch it); device loss restores only via
  RetainedBitmap + CPU shadow; VRAM bounded by `MaxDecodeDimension`; T-6.3's second per-toast scalar and
  T-6.8's whole-client blur both need clean opt-outs and idle unregistration.
- **Re-entrancy:** T-6.25 must defer `OpenDropdown` via `MessageLoop.BeginInvoke` (capture-holding popup);
  T-6.15 must stop the frame tick fighting the drag; T-3.11 must not trigger layout from inside paint.
- **Public API growth** is large but additive except two sanctioned breaks: `VirtualizedDropdownMenu` deletion
  (T-4.16) and CodeDisplay ignoring the universal chrome knobs (T-5.22). Both are called out in commit bodies.
  `ThemeTokens` changes (T-2.2) and the approved D7 `SyntaxTokens` ninth-hue change (T-5.23) ripple into
  ThemeStateJsonContext + three token test suites.
- **StackLayout's `int.MaxValue` horizontal offer** is the root cause of WindowDialog-2 and is latent wherever a
  wrapping Label sits in a horizontal stack. This plan fixes the SITE (T-6.7), not the layout manager — the
  global fix trips a deliberate `Debug.Assert` tripwire and is its own future reviewed task. Recorded here so
  nobody "fixes" it as a side effect.
- **Demo-file contention:** the demo rule concentrates edits in a few big files (`MediaDemos`, `DataDemos`,
  `SelectionDemos`, `ButtonsDemos`, `ModalDemos`, `FeedbackDemos`) — parallel agents must not share a demo file
  in flight (§Sequencing).

## Open questions for the user (beyond the decision table)

1. ~~**D7 and D9 need an explicit yes/no before their tasks start.**~~ **RESOLVED 2026-07-22:** D7 approved —
   the ninth `ControlKeyword` hue is in scope and T-5.23 is ungated. D9 deferred — the button stretch-default
   flip moved to T-7.3 at the end of the plan and needs one more explicit yes before it runs; the opt-in
   `FullWidth` half (T-2.3) proceeds now. Everything else proceeds on the stated recommendation.
2. Should the read-only dim also apply visually to the existing behavioural `IsReadOnly` on TextBox/CodeDisplay
   (today: no visual change)? Plan default: no — flagged for a later sweep.
3. ButtonGroup: should Primary/Destructive/Ghost groups gain a divider? Current borderless fusion is documented
   as intentional; T-5.11 demos it honestly and awaits your verdict.
4. "Total supported controls" in the status bar: reflection count in the demo app (plan default) or a curated
   constant kept honest by a test?

---

## Appendix A — Backlog coverage matrix (all 106 items, condensed from the verbatim 2026-07-22 backlog)

> Global rule stated by the user: *"Any change for the issues below that modifies, adjusts or adds to a control's
> functionality MUST add a corresponding showcase to the demo page accordingly."* — carried as a global
> constraint on every task.

| ID | Backlog item (condensed) | Task(s) |
|---|---|---|
| Image-1 | Render from file, embedded resource, URL, clipboard | T-1.2, T-1.3, T-3.1, T-3.2 |
| Image-2 | Formats: JPEG, PNG, BMP, GIF and more | T-3.3 (proof; D11/D12 scope) |
| Image-3 | Size modes: fill, stretch, fit height, fit width, more | T-1.5, T-3.1 |
| Image-4 | Alpha channel by default | T-1.2, T-3.1, T-3.3 (already true; proof) |
| Image-5 | Showcases and use-cases in demo app | T-3.3 |
| Accordion-1 | Header hover fill lacks left spacing to content | T-5.14 |
| Accordion-2 | Header hover fill ignores theme Radius | T-5.14 |
| AlertDialog-1 | Image slot flexible: Image or Icon | T-6.5 |
| AlertDialog-2 | Image slot centred horizontally | T-6.6 |
| AlertDialog-3 | Title centred horizontally | T-6.6 |
| Animation-1 | Pulse needs more opacity range | T-3.12 |
| Avatar-1 | Stacked group does not stack | T-3.6 |
| Avatar-2 | Avatar renders an Image as content | T-3.5 |
| Badge-1 | Affix icon support | T-3.14 (demo only — shipped) |
| Badge-2 | Overlay badge overlaps neighbouring control | T-3.15 |
| Banner-1 | Default border rounded + respects Radius | T-3.16 (D3) |
| Button-1 | Default width fits content | T-2.3 + T-7.3 (D9 deferred to end of plan) |
| Button-2 | FullWidth flag | T-2.3 |
| ButtonGroup-1 | More variants on the demo page | T-5.11 |
| Calendar-1 | Today button selects today | T-4.18 (D4) |
| Calendar-2 | Remove radius-999 demo | T-2.12 |
| Carousel-1 | Dots need a gap to the bottom edge | T-3.7 |
| Carousel-2 | Dots must have a transition | T-3.8 (D1) |
| Carousel-3 | Content fills all space, dots overlay | T-3.9 (D2) |
| CascadeSelect-1 | Items shrink/enlarge after transition settles | T-4.13 |
| CascadeSelect-2 | Selected parent highlighted + hoverable | T-4.14 (D5) |
| CheckBox-1 | ReadOnly state, dimmed less than disabled | T-5.1 (D8) |
| CheckBox-2 | Manual Size overrides the size variant | T-2.1 |
| CodeDisplay-1 | Ctrl+C does not copy | T-5.20 |
| CodeDisplay-2 | Default context menu with actions | T-5.21 |
| CodeDisplay-3 | Rounded theme-radius border, not customisable | T-2.5 + T-5.22 |
| CodeDisplay-4 | Default highlighting = Visual Studio scheme | T-5.23 (D7 approved — ninth hue in scope) |
| CodeDisplay-5 | More schemes + custom syntax themes | T-5.24 |
| ColorPicker-1 | Bottom-corner colour leak at rounded radius | T-5.16 |
| ColorPicker-2 | Optional alpha channel | T-5.17 |
| ComboBox-1 | Virtualization option | T-2.10 + T-4.11 (shipped; knob+demo) |
| ComboBox-2 | ReadOnly state, dimmed border + chevron | T-4.12 (D8) |
| DataGrid-1a | Edit ON: dim selection, always show cell highlight | T-4.1 (D18) |
| DataGrid-1b | Edit ON: combo cells render ComboBox-style | T-4.2 |
| DataGrid-1c | Edit ON: text editor = built-in TextBox look | T-2.8 |
| DataGrid-1d | Edit ON: NumberInput editor; float numeric filter | T-4.3 |
| DataGrid-2 | Edit OFF: checkbox/combo read-only faces | T-4.4 |
| DataGrid-3 | Option to show/hide selection border | T-4.5 |
| DataGrid-4 | Hosted cells need density padding | T-2.9 |
| DataGrid-5 | Cell-spacing override, density fallback | T-2.9 |
| DataGrid-6 | Column lines reach the bottom edge | T-4.6 |
| DataGrid-7 | Header hosted controls need spacing + override | T-2.9 |
| DataGrid-8 | Centred header must not shift under sort button | T-4.7 |
| DataGrid-9 | Remove radius-999 demo | T-2.12 |
| Drawer-1 | Close button aligns with header content | T-6.13 |
| Drawer-2 | Header/Body/Footer three-part layout | T-6.12 |
| Drawer-3 | Scrollable body | T-6.14 |
| Drawer-4 | Demo for scrollable body | T-6.14 |
| Field-1 | Orientation option (Vertical/Horizontal) | T-5.10 |
| Field-2 | Demo for Orientation | T-5.10 |
| FileDialogs-1 | ".." row not clickable in empty folder | T-6.16 |
| FileDialogs-2 | New Folder = inline editable row | T-6.19 |
| FileDialogs-3 | Preview must not enlarge small images | T-6.18 (via T-3.4) |
| FileDialogs-4 | Multi-file selection option | T-6.20 |
| FileDialogs-5 | Drive selected but children not loading | T-6.17 |
| FileDialogs-6 | Breadcrumb background like Explorer | T-6.21 |
| FileDialogs-7 | Reserved breadcrumb tail + click-to-edit path | T-6.22 |
| FileDialogs-8 | Overlay renders same content + title + close | T-6.23 |
| FileDialogs-9 | Increase overlay min width for the new render | T-6.23 |
| ImageView-1 | Zoomed image grows beyond boundary | T-1.4 |
| ImageView-2 | Full-featured viewer showcase with file picker | T-3.4 |
| ListBox-1 | Virtualization option | T-2.10 + T-4.11 (shipped; knob+demo) |
| ListBox-2 | Remove radius-999 demo | T-2.12 |
| ListBox-3 | Custom controls in items + showcase | T-4.10 |
| Marquee-1 | Pause on hover option | T-3.10 |
| Marquee-2 | Custom control as content + showcase | T-3.11 |
| Menubar-1 | Custom background, rounded items, border/radius | T-6.24 |
| Menubar-2 | Hover transfers the open menu (native behaviour) | T-6.25 |
| NotificationBanner-1 | Bottom positions must clear the taskbar | T-2.11 |
| NotificationBanner-2 | Forced close for persistent notifications | T-6.4 (shipped; demo+test) |
| NotificationBanner-3 | Header/first-line/rich-content alignment | T-6.1 |
| RadioButton-1 | Size variants like CheckBox + Size override | T-5.2 |
| Resizable-1 | Grip hover = dimmed accent | T-5.15 (D6) |
| SegmentedControl-1 | New ElevatedOutline variant | T-5.12 |
| SegmentedControl-2 | Demo all variants vertically | T-5.13 |
| Sheet-1 | Drag indicator + swipe-down close | T-6.15 |
| Sheet-2 | Close optional + in header with title | T-6.12 + T-6.13 |
| Slider-1 | Value popup above thumb while dragging | T-5.6 |
| Slider-2 | Ruler of slider steps | T-5.8 |
| Slider-3 | Step dots inside the track | T-5.7 |
| StatusBar-1 | Live status bar in the main demo shell | T-6.27 |
| Swap-1 | Colour variants | T-3.13 (D16) |
| TabControl-1 | Menu overflow scrolls selection into view | T-6.28 |
| TagInputs-1 | Tag close button does not remove | T-4.15 |
| Textbox-1 | Add all affix showcases | T-5.9 (shipped; demo only) |
| ThemeSettings-1 | Chrome-less panel, consumer layout | T-5.18 |
| ThemeSettings-2 | Official Dark/Light toggle control | T-5.19 (D15, D16) |
| Toast-1 | Header/first-line/rich-content alignment | T-6.1 |
| Toast-2 | Sonner-style stack, expand on hover | T-6.3 |
| Toast-3 | Default position bottom-right | T-6.2 (D10) |
| Toggle-1 | Showcase manual width/height | T-5.5 (shipped; demo only) |
| ToggleSwitch-1 | Size variants | T-5.3 |
| ToggleSwitch-2 | Filled/Outlined style variants | T-5.4 |
| Toolbar-1 | Style variants incl. Visual Studio look | T-6.26 |
| Treeview-1 | Selection style variants (3) | T-4.8 |
| Treeview-2 | Selection colour variants | T-4.9 (D16) |
| Treeview-3 | Inline editor = built-in TextBox look | T-2.8 |
| Treeview-4 | Remove radius-999 demo | T-2.12 |
| VirtualizedDropdownMenu-1 | Remove control; generalise virtualization | T-2.10 + T-4.16 (+ optional T-4.17, D14) |
| WindowDialog-1 | Parent-click flicker hard to see | T-6.11 |
| WindowDialog-2 | Text-only dialog clipped; reserve + scrollbar | T-6.7 |
| WindowDialog-3 | Blur parent backdrop like modal | T-6.8 |
| WindowDialog-4 | Reduce content-to-edge gap | T-6.9 |
| WindowDialog-5 | Divider between body and footer | T-6.10 |

Every backlog ID appears in at least one task; the DataGrid item 1 sub-bullets are tracked as 1a–1d.
