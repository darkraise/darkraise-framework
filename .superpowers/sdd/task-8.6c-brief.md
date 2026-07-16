# Task 8.6c — demo the shipped-but-undemoed APIs

The reconciliation sweep (`.superpowers/sdd/demo-gaps-reconciliation.md` — read it first) found the
demo's dominant defect pattern: **features shipped and the demos never followed.** Your task is to
close the verified-actionable coverage gaps. Every item below was individually verified missing at
HEAD by that sweep; if one turns out to exist by the time you start, cite where and skip it.

Branch `feat/win32ui-framework`. Baseline: wherever HEAD is when you start (record it; it will be
Task 8.6b's final commit). Suite must be green at your baseline — verify it yourself.

## Scope

### Tier 1 — mandatory

1. **ImageView page** — an entire shipped, tested control (`Controls/ImageView.cs`, 4 test files)
   with zero demo entries. New page under MediaDemos (or a new Demos file if MediaDemos is
   crowded): source loading, sizing/fit modes, the pan/zoom interaction if present — read the
   control's public API and demo what it ships. Note the checkerboard + D2D bitmap cache landed
   recently (8.5a); a working page also gives the user a place to SEE that.
2. **Button busy row** — `Button.IsBusy` shipped with zero coverage on the most-used control's page.
   Add a Busy row to ButtonsDemos alongside the existing state rows (match the page's existing
   row/section idiom).
3. **TextBox + InputOTP busy/invalid rows** — `TextBox.IsBusy` (landed 2026-07-15),
   `InputOTP.HasError`/`IsBusy`: add to TextInputDemos' existing state sections.
4. **Selection invalid/busy** — S-18 shipped `HasError` + `IsBusy` on four selection controls
   (identify them from the S-18 work: ComboBox/MultiSelect/CascadeSelect/DatePicker-class — verify
   which four). Add invalid + busy rows to SelectionDemos.
5. **DataGrid + Chart busy** — shipped (`0a6f834`) undemoed; add busy (and skeleton if that is the
   shipped presentation) examples to DataDemos.

### Tier 2 — do what fits coherently; each item either lands or appears as a NAMED deferral

6. **Toggle icon-only** — the spec's primary Toggle use case; `Toggle.Icon` exists.
7. **Disabled RatingGroup tile** — renders distinctly since 894fa7d; one tile.
8. **PasswordInput revealed tile** — `Revealed` shipped 2026-06-17, still undemoed.
9. **Culture section for Calendar/DatePicker** — the APIs exist; only DateInput demos them.
10. **StatusBar pattern demo** — a catalogued pattern with zero demo hits; buildable today.
11. **CodeDisplay Compact (12px) + focus-visible ring row** — both shipped.
12. **TintedCaption example + WindowTitleBar Content slot** — both newly unblocked
    (WindowDialogDemos / the window-chrome pages).
13. **Reduced-motion (MotionSettings)** — CAVEAT from the sweep: the seam is `internal`, so the demo
    can only OBSERVE reduced-motion behavior, not toggle it from sample code. If a compliant demo
    isn't possible on the public API, record that as the deferral with the evidence rather than
    hacking access.

## Out of scope

- Everything Task 8.6b just did (ellipsis copy, MS-36, MediaDemos recipe fixes) — do not rework it.
- `TokenGalleryDemos.cs` (landed), KeyboardDemos (done), Steps/Menubar placement (won't-fix),
  the 21 BLOCKED items needing absent src APIs (8.7 triage), any src API changes.
- CountdownTimer auto-start: the underlying leak was fixed at the framework root (5301b1c); the
  demo needs no change.

## Guardrails (binding — same regime as every task this phase)

- Commits LOCAL-ONLY, NEVER push. Atomic commits grouped sensibly (one per page/area, not one per
  row), conventional format.
- csharpier standalone CLI, printWidth 130.
- **THROTTLE LOAD**: `dotnet build "Darkraise Framework.slnx" -m:4`; suite via
  `--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings"`.
  Bounded timeouts; `dotnet build-server shutdown` after; zero stray processes.
- Build can print diagnostics while FAILED — check "Build succeeded"; trust the test RUN.
- DRUI020 pinned at 400 (raw ÷ 2, `-t:Rebuild`); samples don't emit, but verify.
- Zero real HWNDs in the suite (armed guard). The demo exe may open windows.
- Demo conventions: entries via `ComponentDemos.Entry`, pages via `ComponentDemos.Page`, match each
  file's existing section idiom. Busy/invalid rows follow how existing state rows on the same page
  are presented (labels, ordering) — consistency beats invention.
- No comment states an unverified mechanism.

## Verification — runtime, like 8.6a/8.6b

Run the demo and LOOK at every page you added or extended, in BOTH themes for anything whose visual
depends on tokens (busy/invalid states do). The 8.6a implementer caught two real defects only by
looking (clipped rows, ellipsized label) — expect the same class here, especially row overflow on
the pages you extend. Report what you observed, per page. Close cleanly, no orphans.

## Report — `.superpowers/sdd/task-8.6c-report.md`

1. Baseline/final suite counts, DRUI020, from "Build succeeded" builds.
2. Per item: landed (where) or NAMED deferral (why).
3. Runtime observations per touched page, both themes where relevant.
4. Anywhere the brief or the sweep was wrong, with evidence.
