# Task 8.6a — demo token-gallery page

Roadmap Task 8.6, item 1 of 3: "token-gallery page mirroring the mockup's 'Theme tokens' section
(Tier-1 + Tier-2 live specimens, both themes)".

Branch `feat/win32ui-framework`. **Baseline: `f50421b`** — suite 6,359 passed / 1 skipped / 0 failed.
Verify that baseline yourself before starting.

## Controller-verified scope (already reconciled — do not re-litigate)

I checked the other two 8.6 items against the tree before writing this:
- **Keyboard-walk page: ALREADY DONE** (commit `2e94c53`, `Demos/KeyboardDemos.cs`, "Keyboard Walk"
  entry under the `Keyboard` category). NOT your scope. Do not duplicate it.
- **Per-control variant/state rows**: a separate agent is reconciling the review's 13 "Demo/test
  gaps" sections against the current demo right now. NOT your scope.
- **Token gallery: genuinely missing** — `Demos/ThemeDemos.cs` has zero token/gallery/specimen
  content. That is your task, and it is the whole of it.

## What to build

A new page in a NEW file `samples/Darkraise.Win32UIDemo/Demos/TokenGalleryDemos.cs` (new file so you
don't collide with the concurrent agent). Register it in `ComponentDemos.All`
(`samples/Darkraise.Win32UIDemo/ComponentDemos.cs:28-57`) next to `ThemeDemos.Entries()`.

Conventions to follow (read them, don't guess):
- `ComponentDemos.Entry(string Name, IconKind Icon, Func<Control> Build, string Category = "Components")`
  — ComponentDemos.cs:20.
- Shared page helper `ComponentDemos.Page(title, description, params Control[] body)` — ComponentDemos.cs:61.
  `Demos/ThemeDemos.cs` and `Demos/KeyboardDemos.cs` are your reference for structure/idiom; match them.
- The shell re-sorts entries alphabetically with the Theme page pinned first, so aggregation order
  doesn't matter.

**The content is specified by `docs/win32ui/design-system.md` §3 — read the whole section yourself
and mirror it.** Do not transcribe from this brief; it is a pointer, not the spec. At minimum it
covers:
- **Tier-1 primitives**: §3.1 the surface raise ladder (`SurfaceSunken`/`Base`/`Sidebar`/`Header`/
  `Raised`/`Overlay`, `Surface1/2/3`), plus the other §3.x primitive groups (Primary/semantic ramps,
  foreground, border).
- **Tier-2 derived state + system tokens**: §3.6 — `SelectionFill`, `SubtleHoverFill`,
  `AccentBorderFor`, `OnColorHoverOverlay`, `OnColorPressedOverlay`, `HighlightFill`, and the system
  constants `DisabledOpacity`, `FocusHaloAlpha`, `FocusHaloWidth`.

**"Live specimens" is the load-bearing requirement**: each swatch/specimen must resolve from the
LIVE `Tokens.*` / `ThemeManager.Current` at paint time — never a snapshot, never a hardcoded hex.
The page must be correct in both themes and must restyle when the theme/accent/palette switches
under it, with no reload. Show each token's NAME alongside its specimen (a gallery whose swatches
are unlabelled is a colour chart, not a token gallery). Include the resolved hex where it aids the
reader.

## Guardrails (binding — violating these fails review)

- **Commits are LOCAL-ONLY. NEVER push.**
- **csharpier is a STANDALONE CLI**: `csharpier format <paths>`. `dotnet csharpier` silently no-ops.
  printWidth 130.
- **`Darkraise.Win32UI` must stay NativeAOT-compatible** (no reflection). The demo sample is less
  strict, but prefer AOT-clean patterns — no reflection-based token enumeration; list tokens
  explicitly. (An explicit list is also what makes the page's coverage reviewable.)
- **DRUI020 is pinned at 400 and must not increase.** The analyzer scope is `Controls/**` +
  `Builder/**` in the framework — your file is in `samples/`, so it should not emit, but VERIFY
  rather than assume, and never resolve a warning by suppressing it. Note DRUI020 needs
  `-t:Rebuild` to re-emit (an incremental build reports 0 because the analyzer only runs when the
  project actually compiles).
- **MSBuild terminal logger double-emits diagnostics** — divide raw DRUI020 counts by 2.
- **The build can print a full diagnostic list while still having FAILED** — check for
  "Build succeeded" explicitly; trust the test RUN over the build summary.
- **THROTTLE LOAD — this machine's CPU is physically degraded and kernel-crashes the whole box under
  sustained all-core load.** Build with `dotnet build "Darkraise Framework.slnx" -m:4`. Run the suite
  with `--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings"`.
  Bound every run with a timeout. `dotnet build-server shutdown` when done. Zero stray processes.
- **ZERO real HWNDs in the xUnit suite — enforced.** `NativeWindow.DisallowHandleCreation` is armed
  by a test module initializer; any test reaching `CreateHandle` throws. If you add suite tests, use
  the HWND-free seams. (The demo app itself is an exe and opens real windows — that is fine and is
  not the suite.)

## Verification — a demo page is a RUNTIME deliverable

Unit tests alone are not sufficient evidence here. You MUST:
1. Run the demo (`dotnet run --project samples/Darkraise.Win32UIDemo`), navigate to your page, and
   confirm it renders in BOTH themes and restyles live on a theme switch. A real window opening is
   expected and sanctioned for the demo exe. Close it cleanly; leave no orphan process.
2. Report what you actually observed — not "it should work". If you cannot observe something, say so
   plainly rather than implying you verified it.
3. Consider the existing capture harness (`samples/Darkraise.Win32UIDemo/CaptureHarness.cs`,
   `DRUI_CAPTURE_*` env vars) if it gives you a cheaper both-theme proof — read it before deciding.

If you add any suite test (e.g. pinning that the gallery lists every §3.6 token), TDD it: RED first,
for the right reason, then green. The reviewer reverts product changes and re-runs tests; vacuous
tests are rejected.

## Comment discipline

Default to NO comment. Only write one to state a constraint the code cannot show, and **never state
a mechanism you have not verified** — six fabricated-mechanism comments have been caught on this
roadmap, each a review blocker.

## The brief is a hypothesis, not a spec

Six briefs on this roadmap have been materially wrong, and every implementer who disproved one with
evidence was upheld by the reviewer — including one who correctly refused to write any code because
the finding was already fixed. If a premise here fails contact with the code (including "the token
gallery is missing"), show the evidence in your report instead of implementing it.

## Report — `.superpowers/sdd/task-8.6a-report.md`

1. Baseline + final suite counts and DRUI020 (÷2), from builds you verified printed "Build succeeded".
2. What you built, which §3 tokens the page covers, and how you ensured live resolution (not snapshots).
3. **Your runtime observation**: what you saw in each theme, and the live-switch behavior.
4. **A NAMED list of every deferral.** Anything not named here does not exist — a deferral mentioned
   only in a commit message previously let a defect escape two full reviews.
5. Anywhere this brief proved wrong, with evidence.
