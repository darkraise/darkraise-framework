# Task GUI-1 — real-window GUI verification harness

User-directed (2026-07-16): the xUnit suite is now enforced HWND-free (armed guard in
`NativeWindow.CreateHandle`); anything that needs a REAL window to verify moves to a dedicated
harness that "opens a real window to test instead of testhost — a test window that renders real
controls and a test suite to verify."

Work on branch `feat/win32ui-framework`. Baseline: wherever HEAD is when you start (record it);
suite must be green before and after.

## Repo guardrails (binding)

- **Commits LOCAL-ONLY, never push.** csharpier standalone CLI (`csharpier format`), printWidth 130.
- **THROTTLE LOAD** (degraded CPU, kernel-crashes under all-core load): `dotnet build -m:4`; suite
  runs with `--settings "C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capped.runsettings"`.
  Bounded timeouts, `dotnet build-server shutdown` after, zero stray processes — including YOUR
  harness process: it must exit cleanly every run, and you must verify no orphan remains.
- The xUnit suite must never grow a real-HWND test — the guard throws. The harness is a separate
  EXE and is the sanctioned home for real windows.
- NativeAOT compatibility is required for `Darkraise.Win32UI` itself; the harness (a sample) may
  use whatever the demo uses, but prefer AOT-clean patterns — no reflection-based check discovery;
  register checks in an explicit list.

## What to build

New project `samples/Darkraise.Win32UIGuiVerify` (naming parity with `Darkraise.Win32UIDemo`),
console exe, `net10.0-windows`, referencing `Darkraise.Win32UI`. Register it in
`Darkraise Framework.slnx` alongside the other samples. Mirror the demo's csproj conventions
(check `samples/Darkraise.Win32UIDemo/*.csproj` and its Program.cs bootstrap — reuse the
established `MessageLoop`/window startup pattern; do not invent a new bootstrap).

Core model — deliberately minimal (YAGNI):
- `IGuiCheck { string Name { get; } void Run(GuiCheckContext ctx); }` — throw to fail (use plain
  exceptions or a tiny Verify helper; do NOT reference xUnit — this is not a test project).
- `GuiCheckContext` — gives checks: the host `Window`; `Mount(Control)` to swap the window's
  content; `PumpUntil(Func<bool>, timeoutMs)` and `PumpFor(ms)` that pump the REAL message loop;
  pixel sampling of actual screen output (`Color SamplePixel(int screenX, int screenY)` — GDI
  `GetPixel` on the screen DC is fine; sample AFTER a paint has provably happened, pump first);
  window-rect helpers.
- Runner: opens ONE real host window on a pumped UI thread, executes the registered checks
  SEQUENTIALLY, prints `PASS <name>` / `FAIL <name>: <message>` lines plus a final summary, exits
  with the failure count as exit code. A watchdog must force-exit (non-zero, with a message) if the
  total run exceeds a hard cap (2 minutes) so the harness can never hang unattended.
- Theme changes mid-check are expected (check 1 below switches themes): remember the framework
  constraint that theme changes reach only HWND controls and overlay windows need explicit
  propagation — pump after switching and assert on what is actually on screen.

## First checks (prove the model — exactly these four)

1. `popup-frame-theme-repush` — open a real `MenuPopup` (real HWND, real DWM frame). Sample the
   1px frame border pixels on screen. Switch theme (`ThemeManager.SetTheme`), pump, re-sample:
   the border must move to the new theme's `Tokens.Border`. Depends on the SM #17 fix (MenuPopup
   re-push through `PopupChrome`, landing as task 8.5b2 right before/alongside you — if it has not
   landed when you start, build the other three first and add this one last). DWM composites, so
   compare with tolerance: assert the border changed AND ended nearer the new Border than the old
   one; document your tolerance.
2. `popup-rounded-corners` — the popup's DWM corner rounding + 8.5a's geometry clip: the extreme
   corner pixel of the popup's window rect must NOT be the popup's fill colour (it is clipped),
   while the popup's centre edge pixels are.
3. `progressbar-rounded-ends` — mount a `ProgressBar` in the host window; the extreme end pixels
   outside the rounded cap must show the host background, not the bar fill (8.5a live check).
4. `datagrid-bottom-corners` — mount a `DataGrid` with a few rows; bottom corner pixels outside
   the rounded clip show background (8.5a's bottom-only rounded outline clip, live).

Do NOT build more checks than these four. The two residual Phase-7 visual items (7.7 cascade
deep-open, 7.10 AngleSlider focus-halo) and the swatch-hover check (#35) are FOLLOW-UPS — list
them in a short `README.md` in the project as the planned check backlog, with one line each on
what they must assert.

## Verification — this is a runtime deliverable, run it

You MUST run the harness for real (`dotnet run --project samples/Darkraise.Win32UIGuiVerify`) and
paste its full console output in your report. A real window will open on this machine — that is
sanctioned here (one window, proper message pump, clean exit). Verify: all checks pass (or a
check honestly fails and you fix the harness/expectation with evidence), the process exits 0, and
no orphan process remains afterward (check and state it). Also prove a check CAN fail: break one
expectation deliberately, show the FAIL output and non-zero exit code, then restore it — a
verifier that cannot fail is vacuous.

Also run the normal suite once at the end (throttled settings) — the harness project must not
perturb it (expect the same green count you started with, +0 unless you added suite-side tests,
which you should not).

## Report — `.superpowers/sdd/task-guiharness-report.md`

1. Commit range, suite count before/after, harness console output (real run), the deliberate-FAIL
   demonstration output.
2. Per-check: what it samples, tolerances, and why that proves the on-screen behavior.
3. NAMED deferrals (the README backlog items count — name them here too).
4. Anything about the brief that proved wrong, with evidence.
