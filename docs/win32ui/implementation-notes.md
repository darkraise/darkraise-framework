# Win32UI Implementation Notes

Living log of decisions, deviations, tradeoffs, and open questions encountered while porting the `darkraise-web-template` design system to `Darkraise.Win32UI`. Newest entries first.

**Spec source:** `darkraise-web-template` workspace (Vite + React 19 + Tailwind v4 + Ark UI). The plan is in the conversation summary; the eight phases are Phase 0 (render fixes), Phase 1 (token axes), Phase 2 (renderer capability), Phase 3 (layout primitives), Phase 4 (glass preset), Phase 5 (control coverage), Phase 6 (composite layouts), Phase 7 (forms/data-table/error layouts).

**Centralized memory note:** the `mem0` and `memora` MCP servers have been unreachable for the entire implementation session. Per the `CLAUDE.md` fallback rule, session summaries are not being persisted to the homelab memory stack. This file plus the commit history is the durable record until the servers come back.

---

## 2026-05-21 — Phase 3 complete: layout primitives (uncommitted)

Seven primitives (`Box`, `Stack`, `Inline`, `Center`, `Container`, `Section`, `Grid`) plus fluent builders and `View` factory entries. 1,777/1,777 tests pass across three consecutive runs; demo app builds clean.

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
- **`SetClipPath` (path-based clipping) still falls back to bounding-box.** Only the rounded-rect-mask case is wired up through vtable dispatch. Arbitrary path geometry as a clip mask would need `ID2D1PathGeometry` → `IntPtr` extraction, which is more involved. Used only by `SegmentedControl` and `ProgressBar` today; not regressed.
- **Asymmetric per-corner outer shadows fall back to the max corner radius.** The web template's `--elevation-*` shadows assume uniform radii in practice. Per-corner shadow geometry would require building four arc paths per layer per shadow, doubling renderer code with minimal payoff at the typical control set.

### Tradeoffs considered
- **Caret blink in `FrameScheduler` vs dedicated Window timer.** `FrameScheduler` ticks at 8ms (~120fps) for animations; piggybacking caret blink there would have invalidated the window 64× more often than necessary. A dedicated 530ms timer is the right shape for an event that fires twice per second.
- **`HitTestPoint` lives on `DWriteTextMeasurer`** (the context-free measurement helper) rather than `IDrawingContext`. The former is callable outside paint and matches the existing `MeasureText` overload pair (with-ctx and without-ctx). `ThemeRenderer.HitTestPoint(...)` is the convenient front for controls.

### Open questions
- **The `Window.OnThemeChanged → ClearBrushCache` call** was already present at line 173 before this phase. I documented it as "verified already in place" rather than treating it as a bug. If you have a different intent for `TokensChanged` triggering bitmap-cache eviction (e.g. blurred shadow cache in Phase 4), let me know.
- **Inset shadow rounded-clip behavior under non-uniform corners** is now correct because `SetClipRoundedRect` only routes through `PushLayer` when `radius.IsUniform`. Asymmetric radii fall back to axis-aligned bounds — visually slightly off at non-uniform corners with deep inset shadows. Acceptable for current control set; flag if you need pixel-perfect asymmetric inset.

---

## How this file is updated

- **Append-only at the top.** Each new phase or significant change gets a new dated section.
- **Cross-link to commit hashes** when commits land. Decision text stays here; the diff stays in git.
- **Open questions stay open** until you confirm or revise — I won't silently close them.
