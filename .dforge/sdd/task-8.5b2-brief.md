# Task 8.5b2 — 8.5b remainder: MenuPopup DWM re-push + swatch hover (§M #17, #35)

You are the implementer finishing Task 8.5b of a design-polish roadmap on the Darkraise Win32UI
framework. The previous implementer landed five of seven findings (#33, #34, #20, #18, #16 —
commits `120a2cb..347296c`, under separate review right now), then the machine crashed mid-way
through #17 and its in-flight edits were lost. You are completing #17 and #35.

Work on branch `feat/win32ui-framework`. **Baseline: commit `3f343ff`**
(suite 6,356 passed / 1 skipped / 0 failed). Establish the green baseline yourself first.

## Repo guardrails (binding — violating these fails review)

- **Commits are LOCAL-ONLY. NEVER push.**
- **csharpier is a STANDALONE CLI**: `csharpier format <paths>` / `csharpier check`.
  `dotnet csharpier` silently no-ops. printWidth 130.
- **`Darkraise.Win32UI` MUST stay NativeAOT-compatible.** No reflection.
- **NEW, ENFORCED THIS WEEK — zero real HWNDs in the suite.** `NativeWindow.DisallowHandleCreation`
  is armed by a test module initializer (`HwndGuardTests.cs`): any test path reaching
  `NativeWindow.CreateHandle` now THROWS. Your tests must stay HWND-free via the seams
  (`MarkOpenForTest`, `HwndFreeOpenForTest`, `*ForTest` accessors). On-screen appearance is
  verified separately in a GUI harness — not your problem beyond noting what needs a live look.
- **THROTTLE LOAD — the machine has a degraded CPU and kernel-crashes under sustained all-core
  load.** Build with `dotnet build -m:4`, and run tests with
  `--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings"`
  (caps xUnit at 8 threads). The suite still finishes in ~3 s. Bound every run with a timeout;
  `dotnet build-server shutdown` when done; zero stray testhost/vstest processes.
- **The build can print a full diagnostic list while still having FAILED** — check for
  "Build succeeded" explicitly; trust the test RUN.
- **MSBuild terminal logger double-emits diagnostics** — divide raw DRUI020 counts by 2.
  **DRUI020 baseline is 400 and must not increase**; the `LiteralBaselineTests` ratchet is
  two-directional (removing a pinned literal requires lowering the pin in the same commit).
- Theme tests need `[Collection("ThemeManager")]`.

## Finding #17 — MenuPopup DWM border set once, never re-pushed on theme change

`Controls/MenuPopup.cs` sets `DWMWA_BORDER_COLOR` at handle creation only; after a live theme
switch an open menu keeps the old theme's frame colour.

**You inherit finished groundwork — use it, don't re-derive it:**
- `src/Darkraise.Win32UI/Core/PopupChrome.cs` (committed, `b74d8ee`): `ColorRef(Color)`,
  `RoundCorners(handle)`, `SetBorderColor(handle, Color)` over the existing `DwmSafe`. This is the
  previous implementer's surviving work, already reviewed by the controller — wire through it.
- Parked test file (restore it VERBATIM to `tests/Darkraise.Tests/Win32UI/MenuPopupThemeTests.cs`,
  then make it compile and pass):
  `C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\MenuPopupThemeTests.cs.parked`
  It specifies the design: MenuPopup re-pushes on `OnThemeChanged()`, exposes
  `PushedDwmBorderColorForTest` (the last pushed COLORREF), resolves from live
  `ThemeManager.Current.Border`, re-pushes on ANY axis that moves Border (surface palette too, not
  just light/dark), and stays HWND-free (`Handle == IntPtr.Zero` pinned).

What you build: MenuPopup (and check Popover — it has the same creation-time DWM pushes around its
`CreateHandleCore`; the audit row was filed against MenuPopup, but adjudicate whether Popover has
the identical defect and say so either way in your report) records the pushed border COLORREF
through a seam so the parked tests compile; creation-time pushes route through `PopupChrome`; theme
changes re-push through the same seam. **Known framework constraint**: theme changes reach only
HWND controls — host/overlay windows need explicit propagation (the find bar and DataGrid host
pattern); MenuPopup's existing theme plumbing may or may not already call `OnThemeChanged` on the
popup — verify how the theme actually reaches an OPEN popup before assuming, and state what you
found in the report. If nothing reaches it today, that is part of the defect — fix the propagation
too, the way existing hosts do it.

The DWM call itself needs a real HWND, so the seam records the value the popup RESOLVES and WOULD
push; guard the real `DwmSafe` call behind `Handle != IntPtr.Zero` (both PopupChrome methods
already do). The on-screen frame check goes to the GUI harness — name it as a deferral.

## Finding #35 — ThemeSettings accent swatch hover wash fully overdrawn

`Controls/ThemeSettings.cs` (~:615-619 in the 2026-07-10 audit; re-locate by pattern): the hover
ellipse paints first, then an opaque base ellipse at identical bounds (inset 0 when not active)
paints straight over it. Hover is invisible.

**Framework rule**: a hover fill must sit at least one visible step above its host surface —
resolve via `Control.HostSurface` + `SurfaceStepping.HoverStepFor`; never hardcode a surface. Note
the swatch is an accent-coloured disc, not a neutral fill — the right fix may be paint ORDER (base
first, wash over) rather than a different colour; read what the hover wash was intended to be
(likely a translucent overlay on the disc) and make that intent actually visible. If the intended
recipe is ambiguous, pick the minimal fix that makes hover visibly distinct in both themes and
document the choice in the report — do not invent a new visual language.

Also check the adjacent ledger note (Phase 1, Task 1.6 minor): swatch dots paint shade-500 in
light mode while applying 600 — that is OUT OF SCOPE (preview-only mismatch, accepted); do not fix
it, but don't break it either.

## Method

TDD per finding: failing test first, **confirm RED for the right reason**, fix, GREEN. The reviewer
reverts product changes and re-runs tests — vacuous tests are rejected. For #35, hover state is
paint-order/colour logic: pin it through the swatch's paint-recording seam if one exists, or the
computed styles — not by screenshot.

Comment discipline: default to none; never state an unverified mechanism (five fabricated-mechanism
comments have been caught on this roadmap). Atomic commits, `fix(win32ui): <subject>` ≤50 chars.

The brief is a hypothesis: five briefs on this roadmap were materially wrong and the implementers
who disproved them with evidence were upheld every time. If a premise fails contact with the code,
show the evidence in your report instead of implementing it.

## Report — `.superpowers/sdd/task-8.5b2-report.md`

1. Baseline + final suite counts and DRUI020 (÷2), from builds verified "Build succeeded".
2. Per-finding: change, proving test, RED evidence.
3. The Popover adjudication (#17) and the theme-propagation finding, with evidence.
4. **A NAMED list of every deferral** (expect at least: on-screen DWM frame + hover appearance →
   GUI harness). Unnamed deferrals do not exist and have previously escaped two reviews.
5. Anywhere this brief is wrong, with evidence.
