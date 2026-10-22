# Task 8.2b review — DRUI020 hardcoded-theme-literal burn-down

**Range:** `e413ec4..e8947ed` (19 commits; wave 1 = 5, wave 2 = 14). One further docs-only close-out
commit (`0bd087c`) follows the range and was ignored.
**Reviewer verification:** isolated detached worktree at `e8947ed`.

## Verdict: APPROVED

Every ruling was honoured, every value-identical claim holds byte-for-byte, the one visual rewrite
(Kbd) is a genuine spec correction with a pin that has teeth, the new Popover API is clean and
consistently migrated, the ~215 exemptions are honest and spec-grounded, and the analyzer at error
is a true superset of the retired ratchet. No Critical or Major findings. Two trivial Minor nits,
neither blocking.

## Verification I ran

| Check | Result |
|---|---|
| `dotnet build "Darkraise Framework.slnx" -t:Rebuild -m:4` | **Build succeeded**, 0 errors, **0 DRUI020**, 387 pre-existing doc/xUnit warnings |
| Full suite (`Darkraise.Tests`, capped runsettings) | **6363 passed / 1 skipped / 0 failed** — matches the wave-2 report exactly |
| Targeted pin/seam classes (ThemeToken, Kbd, SliderRebuild, ChartLayout, ContextMenuPosition, DrawerAnimation, WindowDisabledDim) | 98 passed / 0 failed |
| Kbd-pin teeth (revert-and-rerun) | Removing the hairline **fails** `PaintsInsideBottomHairline_InBorderSubtle` (KbdTests.cs:38) — pin is not vacuous |

Build servers shut down and the worktree removed after; no stray processes.

## Priority-by-priority findings

**1 — Value-identical routing (highest priority): VERIFIED, byte-identical.**
The minted constants carry the exact values (`FormLabelGap => 6`; `ScrimOwnerDim` 100,
`ScrimModalBackdrop` 110, `ScrimMediaHover` 120, `ScrimMediaRest` 70; `RadiusPill => RadiusTokens.Pill = 9999`).
Diffing every routed site against its pre-change literal confirms no value moved:
- Scrims — `Window.DisabledDimScrim(0,0,0,100)`→`ScrimOwnerDim`; `ModalDialog new Color(0,0,0,110)`→`ScrimModalBackdrop`; `Carousel 120/70`→`ScrimMediaHover/Rest`; `Drawer (byte)(110*Eased)`→`backdrop.WithAlpha((byte)(backdrop.A*Eased))` with `backdrop.A==110` (byte-identical).
- Pill — every family site (`Box`, `Badge`, `Avatar`, `NotificationBell`, `Steps`×4, `Carousel.Full`) was literally `9999`.
- Label gap — every family site (`Field`, `RadioGroup`, `ColorPicker`, `ThemeSettings`×2) was literally `6`.
The pins assert **values**, not existence: `ThemeTokenTests.SystemConstants_AreFixedAcrossThemes`
(`Assert.Equal(6,…)`, `Assert.Equal(9999,…)`), `ScrimConstants_KeepPerRoleValues`
(`Assert.Equal(new Color(0,0,0,100),…)` for all four), `RadiusPill_MatchesTheRadiusTokensSentinel`.
The general ThemeSettings routes (`12`→`StackGap`, `16`→`ContainerPadding`) are also value-identical
at default density (`DensityMetrics` base = 12/16) and now correctly track the density axis.

**2 — Kbd shadow→hairline rewrite: VERIFIED as a spec correction.**
`status.md:90-91` is explicit: "a second 1px hairline in `BorderSubtle` runs along the inside bottom
edge — the key's 'depth' comes from this hairline, never a shadow." The old code used a `BoxShadow`
inset (exactly what the spec forbids); the new `OnPaintForeground` draws the `BorderSubtle` hairline
at `Height-1.5`. This is the spec's treatment, not an invented one. The `+1` pin filters for a
`DrawLine` in `BorderSubtle` and asserts Y-position and horizontality; a revert (hairline removed)
makes the `.Single(...)` predicate throw and the test fails — confirmed teeth.

**3 — New Popover API: VERIFIED, well-shaped.**
`DefaultContentPadding(-1)`/`NoContentPadding(0)` name the two pre-existing magic values the
property already used (`§3.6` "named so no control writes the literal"). `ContentInsets` (`Padding?`,
default null → symmetric behaviour preserved) is a clean additive asymmetric option with a concrete
consumer — Tooltip's `Padding(SpacingSm, SpacingXs)`, which `Padding(int horizontal, int vertical)`
maps to exactly the `overlays.md` recipe. All arrange/measure sites migrated from `pad*2` to
`Left+Right`/`Top+Bottom`. Consumers migrated consistently (ComboBox, DropdownMenu, MultiSelect,
CascadeSelect, both DataGrid editors, DatePicker, ThemeSwitcher all use `NoContentPadding`; no raw
`ContentPadding = 0/-1` remain). All consts/nullable-struct — AOT-safe, no reflection.

**4 — Exemption honesty: VERIFIED across a broad sample (>30 sites, ~35 files).**
Every reason is a specific, verifiable statement; spot-checked spec citations are all accurate
(`overlays.md` Dwell 500ms / 300ms grace / 700ms open dwell; `status.md:449` CircularProgressBar
32/48/64; `containers.md:529` DockPane 200ms + `:232` 3px-dots-4px; `media-motion.md` SignaturePad
near-black/always-light). Every sampled exemption maps to a triage **EXEMPT** verdict for its role —
no drive-by exemptions on FIX sites. The ruling-overruled pill/scrim EXEMPTs are correctly **routed**,
not left exempt. `GridRow` is a legitimate analyzer false-positive exemption (a layout "weight" param,
not a font weight). The `Badge`/`TreeView`/`TabGlyphLayout`/`ThemeSettings` 6px sites are correctly
kept EXEMPT as **different roles** from FormLabelGap, exactly per ruling 1's distinguishing principle.

**5 — SyntaxTheme liveness: VERIFIED, no snapshot, no new perf cliff.**
`Dark`/`Light` are expression-bodied properties calling `Build()` fresh per access; `Build()` reads
`ThemeManager.Current` and resolves every semantic entry live. The only statics are the two
`[ThemeExempt]` bracket-rainbow arrays (fixed reference palettes). The per-access `Build()` allocation
is **pre-existing** (the pre-change `Dark`/`Light` were already `=> Build(...)`; this task only
dissolved the static `ChromeLiterals` tables into `Build()`), and `CodeDisplay` reads `Palette` into a
per-paint local — so no regression.

**6 — Flake-fix seams: VERIFIED as real seams, not suppression.**
Textarea `CursorScreenY()` returns `CursorScreenYForTests` only when set, else the live
`GetCursorPos()` — production path unchanged. Slider uses the pre-existing explicit-shift
`OnKeyDown(int, bool)` overload (no production change). ChartLayoutTests/ContextMenuPositionTests
gained `[Collection("ThemeManager")]` because the new token routes made them read `ThemeManager.Current`
live and race the theme-mutating collections — correct isolation, tests still assert real behaviour.

**7 — ThemeSettings TokensChanged re-resolution: VERIFIED, no double-subscription.**
`SyncFromTheme` now re-resolves `CornerRadius`, `Padding`, and the row-stack `StackGap` (the triage's
"already rebuilds" claim was indeed false). Subscription is once in the ctor; `-= SyncFromTheme` in
`OnDisposing`; `_syncs` is `Clear()`ed at the top of every `RebuildRows`; the `_syncing` flag guards
the echo. No latch, no duplicate subscription.

**8 — The retirement: VERIFIED as a true superset; nothing lost.**
The deleted `LiteralBaselineTests` scanned exactly `src/Darkraise.Win32UI/Controls` + `Builder`
(its own comment notes `Theming/` was always out of scope) — the **same** scope as the analyzer
(`Darkraise.Win32UI` assembly gate + `Controls/**`/`Builder/**` path gate). `ThemeLiteralAnalyzer`
maps every one of the 5 retired regex families (color via `new Color`/`FromArgb`; the same
font-family prefix list; duration via `FromMilliseconds`/`…Ms`; weight via name; the `=> 10f`
font-size shape via switch-arm + arrow-body walking to the enclosing member — citing the exact
Badge.cs:382 site that the innermost-name approach missed). `.editorconfig` sets
`DRUI020.severity = error` at `[*.cs]` under `root = true`, with no NoWarn/override, authoritative
independent of TreatWarningsAsErrors.

## Minor findings (non-blocking)

- **M1 (API nit).** `Popover.DefaultContentPadding` is `public`, but it is only ever consumed as the
  field initializer default; `NoContentPadding` genuinely needs to be public (many consumers set it),
  whereas the `-1` sentinel being public adds a member a consumer would rarely pass explicitly.
  Harmless and symmetric — not worth churning, but `internal` would be the tighter surface.
- **M2 (pre-existing, out of scope).** `CodeDisplay` accesses `Palette` more than once per paint
  (`Rendering.cs:59` re-reads `Palette.BracketColors`; `Completion.cs:741` `Palette.Keyword`), each a
  fresh `SyntaxTheme` allocation. Predates this task and is not a regression, but a future paint-scoped
  cache of `Palette` would remove the per-paint allocations the liveness model now makes live.

## Corroboration of already-verified items
Clean `-t:Rebuild` → "Build succeeded" with 0 DRUI020; suite 6363/1/0; `LiteralBaselineTests` deleted
(`git show e8947ed:…` 404s). All independently reproduced.
