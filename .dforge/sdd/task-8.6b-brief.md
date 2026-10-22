# Task 8.6b — stop the demo teaching wrong (spec-violation cleanup)

The demo is the framework's reference: consumers copy it. A reconciliation sweep
(`.superpowers/sdd/demo-gaps-reconciliation.md` — read it) found the demo currently teaches several
spec-BANNED patterns. Removing those is worth more than any new row. That cleanup is your task.

Branch `feat/win32ui-framework`. **Baseline: `b54dc82`** — suite 6,364 passed / 1 skipped / 0 failed.
Verify the baseline yourself before starting.

## Scope — exactly these four items

### 1. Banned-ellipsis placeholders (~48 sites + one src default)

`docs/win32ui/design-system.md` §9 (~line 314) sanctions the ellipsis (…) in exactly two cases: a
control that opens a dialog requiring further input ("Rename…", "Choose folder…"), and an
in-progress status label ("Saving changes…"). **Everywhere else, no ellipsis.**

The demo has ~60 U+2026 occurrences (controller-measured): TextInputDemos 25, SelectionDemos 17,
BorderDemos 5, KeyboardDemos 4, ModalDemos 3, ContainerDemos 2, DataDemos 2, CodeEditorDemos 1,
MediaDemos 1. Roughly 48 are banned (placeholders like "Search…"); the rest are sanctioned
(dialog-opening labels, in-progress status) and MUST stay. Judge each occurrence against the §9
rule, not against this count. The rebuilt CascadeSelect demo already models compliant placeholder
copy — use it as the reference voice. §9's copy rules also say what a placeholder IS (read the
section; write placeholders that follow it, don't just strip the dots).

Also: `src/Darkraise.Win32UI/Controls/MultiSelect.cs:36` ships a banned-ellipsis DEFAULT placeholder
in the framework itself. Fix the default to spec-compliant copy. That is a src change: check for
tests pinning the old string and update them honestly (the pin should assert the NEW spec-compliant
value, not be deleted).

### 2. MS-36 — destructive-dialog confirm copy (ModalDemos)

§9's voice rules: a destructive confirm restates the verb ("Delete 3 files"), never "OK". The demo
teaches `"OK"` as the confirm on a destructive dialog — 4 known sites in ModalDemos (re-locate by
pattern). Fix the copy so the demo models the rule. If AlertDialog's own demo page has the same
defect, fix it there too.

### 3. MediaDemos spec violations advertised as recipes

Three live violations presented as copy-paste examples:
- `QrCode QuietZone = 10` — check the control's default and the catalog's recipe; the demo must not
  advertise an out-of-band value as if it were the recipe.
- Icon sizes 24 / 64 — the design system sanctions a fixed size set (find it in the docs; §5/§3.6
  region). Replace unsanctioned sizes with sanctioned ones. MediaDemos:228 literally advertises the
  out-of-band value.
- All four Animate preset durations are overridden in the demo — the presets exist so consumers do
  NOT set durations. Show the presets as shipped; if one variation is worth demoing, label it as an
  explicit override example rather than the default recipe.

### 4. InputGroup `SubmitOnEnter` showcase (judgment item — verify first)

The sweep flagged the InputGroup demo as showcasing a banned Enter-submit mapping, while noting the
src API still exists. CONTROLLER RULING: your scope is demo-side only — verify what the spec
actually says about the mapping (forms/input sections of the design docs); if the demo showcases a
spec-banned pattern, replace the showcase with the compliant one. DO NOT remove or change the
`SubmitOnEnter` src API itself — that is an 8.7 triage decision. If your reading is that the spec
does NOT ban what the demo shows, say so with the citation and leave it — the sweep has been wrong
before.

## Out of scope (do not touch)

- New variant/state rows, ImageView page, busy/invalid rows — that is Task 8.6c, dispatched after
  you finish (it edits the same files; keep your diff to the four items above).
- `TokenGalleryDemos.cs` — freshly landed, not yours.
- Steps/Menubar Entry placement — controller-closed as won't-fix (zero user-visible effect).
- The `SubmitOnEnter` src API (see item 4).

## Guardrails (binding)

- Commits LOCAL-ONLY, NEVER push. Atomic per item (4 items ≈ 3-5 commits), conventional format.
- csharpier standalone CLI (`csharpier format <paths>`), printWidth 130. Never `dotnet csharpier`.
- **THROTTLE LOAD** (degraded CPU, kernel-crashes under all-core load): build
  `dotnet build "Darkraise Framework.slnx" -m:4`; test with
  `--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings"`.
  Bounded timeouts; `dotnet build-server shutdown` after; zero stray processes.
- Build can print diagnostics while FAILED — check "Build succeeded"; trust the test RUN.
- DRUI020 pinned at 400 (raw ÷ 2, needs `-t:Rebuild`); must not move. The MultiSelect string change
  is not a DRUI020 class, but verify the count anyway.
- Suite must stay green; the MultiSelect default change may move test pins — update them honestly.
- Zero real HWNDs in the suite (armed guard throws). The demo exe itself may open windows.
- No comment states an unverified mechanism.

## Verification

The ellipsis sweep is mechanical but the copy you write is not: after the change, grep proves the
count (report the before/after U+2026 count per file and list every SANCTIONED survivor with its
justification), and you must run the demo once
(`dotnet run --project samples/Darkraise.Win32UIDemo`) and look at the pages you rewrote — placeholder
copy that overflows its control or reads absurdly is a regression the grep cannot see. Report what
you observed. Close cleanly, no orphans.

## Report — `.superpowers/sdd/task-8.6b-report.md`

1. Baseline/final suite counts, DRUI020, from "Build succeeded" builds.
2. Per item: what changed, with the spec citation you worked from.
3. The ellipsis ledger: per-file before/after counts + every surviving … with its §9 case.
4. Runtime observations from the demo run.
5. NAMED deferrals; anywhere the brief or the sweep was wrong, with evidence (the sweep has already
   been caught mis-stating one gap; 8 briefs on this roadmap have been corrected by implementers).
