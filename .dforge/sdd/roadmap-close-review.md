# Roadmap-Closing Review — `3112b2a..6ad6ab1` (Task 8.7)

**Reviewer:** roadmap-closing agent · **Date:** 2026-07-17 · **Range:** 22 commits (8.7a/b/c + final fix round + controller fix)
**Verdict: APPROVED** — the roadmap (Phases 1–8) is evidenced complete. Findings are trivial nits only; none block the close.

Reviewed in an isolated git worktree checked out at `6ad6ab1` (the main tree carries unrelated uncommitted MenuPopup/Popover
edits, so a clean checkout was the correct build/test surface).

---

## Independent verification (throttled per the degraded-CPU constraint)

| Check | Command | Result |
|---|---|---|
| Build | `dotnet build "Darkraise Framework.slnx" -m:4` | **Build succeeded — 0 errors** (387 warnings, all pre-existing: XML-doc CS157x, one IL2026 AOT seam, xUnit analyzer nits) |
| DRUI020 | grep build log | **0 emissions** — analyzer holds at error severity, build enforces it |
| Suite | `dotnet test --no-build --settings capped.runsettings` | **Failed: 0, Passed: 6373, Skipped: 1** — exactly the expected 6,373 / 1 / 0; the skip is the quarantined `ContainerDisposalTests.RepeatedAttachAndRemove` |
| Hygiene | `dotnet build-server shutdown` + tasklist | build servers down, **0 stray** testhost/vstest/MSBuild/VBCS |

AOT publish (Gate 2) and the both-theme capture set (Gate 3) were **not** independently re-run — they are outside the
throttled verification list (build/suite/DRUI020/teeth) and are heavy CPU. Their evidence is assessed from the 8.7a report
below.

## Revert-and-rerun teeth checks (all three new pins)

Neutered all three mechanisms in one build, ran the three pin classes, confirmed the exact expected RED, reverted to a
byte-clean tree (`git status` empty afterward). 44 sibling tests stayed green — no collateral.

| Pin | Mechanism neutered | RED result |
|---|---|---|
| `SidebarTests.Section_Label_RendersAsAuthored_CaptionSubtle` + `Section_TitleSetter_KeepsAuthoredCasing` | re-introduced `ToUpperInvariant()` + `FontSize.Sm` + `ThemeColor.Muted` | both FAIL; message shows `Expected "Pinned files" / Actual "PINNED FILES"` |
| `AnimateDurationDefaultTests.Duration_DefaultsToThePresetCycle(Pulse)` + `TypeChange_...RetargetsTheDefault` | flattened `DefaultCycleFor` to always-1s | both FAIL; `Expected 2000 / Actual 1000` |
| `TokenGalleryCoverageTests.EveryColourToken_HasAGallerySpecimen` | removed the `ScrimOwnerDim` gallery specimen | FAIL naming **exactly** `ScrimOwnerDim` |

All three new pins have **genuine teeth**.

---

## Code-fact spot-checks (docs must assert only what the tree does)

Every code fact a doc newly states was checked against source. **All true.**

- **SegmentedControl adjudication (`9a74594` — weighted).** The rewritten selection.md matches the renderer exactly:
  `TrackRestFill => Surface1` for Filled/Elevated (SegmentedControl.cs:46-47, :114); hover =
  `HoverStepFor(HostSurface, TrackRestFill)` → `Surface2` on page-level hosts, pressed = `PressStepFor` → `Surface3`
  (:138-142); selected chip is `Primary.Base` with **no hover branch** because `isHov` excludes the selected index
  (:129, :142). The States/Selected clause won on model, `Surface2` (not the Variants clause's `Surface3`) on value —
  and the tree confirms it. selection.md:432 reads verbatim what final-round item 5 cites ("the chip stays `Primary.Base`
  under the pointer — re-clicking the selected segment is a no-op, so it offers no hover shift"), so the NO-CHANGE
  disposition is correct.
- **§3.6 token rows (`4c2b541`) vs `ThemeTokens.cs`:** `FormLabelGap => 6` (:135); `RadiusPill => RadiusTokens.Pill` =
  9999 (:195, RadiusTokens.cs:18); `ScrimOwnerDim` 0,0,0,**100** (:142); `ScrimModalBackdrop` **110** (:145);
  `ScrimMediaHover`/`Rest` **120**/**70** (:148,:151). Every printed alpha/percentage matches.
- **Badge pill (`0cdf75e`):** `Radius = new CornerRadius(Tokens.RadiusPill)` (Badge.cs:297) — status.md's "pill at `RadiusPill`" holds.
- **Modal/window scrim naming (`0f10821`, `49679bb`):** modals.md `ScrimModalBackdrop`, owner-dim + window-shell.md `ScrimOwnerDim` — values match the tokens above; controls-catalog ModalDialog row updated off the same fact.
- **AccentColor derivation (`89f335b` doc + `47d80f5` code comment):** `GetBaseColor` = `AccentPalette.Shade(Resolve, 500 dark/600 light)`; the XML doc now states the HSL→RGB ±1/255 tolerance and that teal's nominal `#14B8A6` dark resolves `#14B8A5`. Matches design-system.md §3.4.
- **Sidebar rail rhythm (`e9f5c18`) vs `SidebarSection.cs`:** `SectionPadding (4,2,4,8)`, `LabelMargin (8,2,0,6)` → the doc's composed 12px label inset; `LabelToRowsGap`/`InterRowGap` = 2. Every `[ThemeExempt]` reason names this reconciliation.
- **Sidebar section-label typography (`c0e1821` — deliberate visual change):** `SidebarSection.cs` now sets `Text = label`
  (no `ToUpperInvariant`), `FontSize.Caption`, `ThemeColor.Subtle`, `FontWeightBold`. ALL-CAPS dropped, 12→11px,
  Muted→Subtle — exactly the DataGrid-header precedent shape (spec line cited in the pin comment, verbatim-casing
  assertion + token assertions).
- **TagsInput ellipsis drop (`6ad6ab1`):** `Placeholder = "Add a tag"` (no ellipsis); the only placeholder site is the
  internal `_ghost` field, so the commit body's "no public Placeholder property" reasoning is correct. `rg` confirms
  **zero** ellipsis placeholders remain anywhere in `src/`, so every doc "no ellipsis" claim is truthful.
- **TextBox SubmitOnEnter doc (`7b0e632`):** comment now states the compliant spec mapping (false = Enter-newline /
  Ctrl+Enter-submit); property behavior untouched.
- **known-limitations "Resolved" removals (`d5b6604`):** `ContainerControl.Overflow` (ContainerControl.cs:23) and
  `Control.MinWidth/MaxWidth/MinHeight/MaxHeight` (Control.cs:220-259) exist — the two Phase-6 items were genuinely
  resolved; the residual stretch-vs-Max reflow is correctly kept as its own open bullet.

**No fabricated mechanism comments or wrong doc facts found** — the highest-risk item (the SegmentedControl spec rewritten
from the renderer) is faithful.

## Roadmap-recurring bug classes

- **Vacuous tests:** none. All three new pins proven non-vacuous by revert-and-rerun. `TokenGalleryCoverageTests` is a
  source-scan whole-word check (the ceiling of a src-only test — Direct2D never inits in the test host, so no reflection
  path exists); it carries a ≥25-member parse-shape guard and a companion stale-exclusion test, and its RED caught a real
  gap (the four §3.6 scrims). Both exclusions (`WindowBorderColor`, `Background`) are real `Color` members and honestly
  reasoned.
- **Wrong doc facts:** none (see above).
- **Latched state:** `Animate._duration` is a **nullable** backing field with live `DefaultCycleFor(Type)` derivation, so
  Type/Duration set-order can never matter and an explicit set always wins — the opposite of a latch. Verified by the
  order-independence pin.
- **Snapshot-vs-live:** `TokenGalleryDemos` resolves every colour from `Tokens` inside `OnPaintContent` (never a ctor/field),
  with a load-bearing comment explaining the AppShell page-cache stale-theme hazard. Correct.
- **NativeAOT:** the range's code (nullable Animate, SidebarSection, TagsInput, the regex/File-IO coverage test) is
  reflection-free; the coverage test is test-only. 8.7a reports the single pre-existing IL2026 seam (mitigated by
  `TrimmerRootAssembly`), 0 AOT/trim errors. No new AOT exposure.

---

## Closing judgment — Task 8.7 completeness

The roadmap's Task 8.7 checklist (plan line 555) names six gates. **All six are evidenced; none lack a trail.**

| Gate | Evidence | Status |
|---|---|---|
| Full suite green | 8.7a Gate 1 + my re-run (6,373/1/0) | **Met (re-verified)** |
| AOT publish of the demo | 8.7a Gate 2 (exit 0, native single-file exe, launch check, 1 documented IL2026 warning, 0 errors) | **Met (report evidence; not independently re-run — outside throttled list)** |
| Both-theme capture set reviewed | 8.7a Gate 3 (208 PNGs, 0 ERROR rows, 104 pages/mode, center-pixel scan) | **Met (report evidence; not independently re-run)** |
| Re-run the review's grep gates | 8.7a Gate 4 (G4.1–G4.5, with the LiteralBaselineTests→DRUI020 supersession proven) | **Met** |
| Update known-limitations.md | `d5b6604` — two resolved items removed (verified in tree), three genuine limitations added | **Met (verified)** |
| CHANGELOG entry | `3384b19` — consumer-voice 1.0-polish entry | **Met (verified)** |

The post-1.0 backlog (`b9ae666`) honestly disposition every deferred item (D-7 DataGrid keyboard residue ×6, tick-helper,
CodeDisplay palette alloc, rasterizer-test vacuity, GUI-harness checks, the two feel-pass adjudications). The CHANGELOG
claims only what shipped ("DataGrid header sort access and paging" — the D-7 rider) while the backlog lists what remains —
no overselling. Nothing the roadmap promised for 8.7 is missing an evidence trail.

## Findings (ranked — all trivial, none blocking)

1. **CHANGELOG test count is stale.** It states "the suite stands at 6,363 tests"; the tree is at 6,373 (the entry was
   written mid-range at `3384b19`, before the final round's +10). An undercount, not overselling. *Recommend* either
   dropping the exact number or bumping it to 6,373. Optional.
2. **navigation.md item row still says "20px icon"** while `SidebarItem` ships `IconSize = 16`. A real doc-vs-code
   divergence, but **explicitly dispositioned** in post-1.0-backlog.md:66 as a feel-pass item ("whichever wins, spec and
   code align then") — a tracked open gap, not a silent wrong fact. (Distinct from the section-label typography, which
   *was* fixed this range.)
3. **`6ad6ab1` prepended a UTF-8 BOM to `TagsInput.cs` line 1.** Cosmetic; compiler and csharpier tolerate it. Optional cleanup.
4. **`TokenGalleryCoverageTests` verifies a token *name* appears in the gallery source, not that a live specimen renders**
   — the inherent limit of a src-only (no-Direct2D) test. Honestly documented and teeth-proven; noted as a known ceiling,
   not a defect.

## Hygiene

Isolated worktree at `.claude/worktrees/roadmap-close`; tree left byte-clean after teeth checks; `dotnet build-server
shutdown` run; zero stray build/test hosts.
