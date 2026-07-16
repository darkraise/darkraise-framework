# Task 8.7a — Final verification gates (2026-07-17)

Branch feat/win32ui-framework. Evidence gathered at baseline a55f2cd; the only commits that
landed mid-run (89f335b..0cdf75e, concurrent docs agent) touch docs/win32ui/*.md exclusively
(verified via `git diff --stat`), so no gate evidence is invalidated. CHANGELOG committed on
top as 3384b19.

## Gate 1 — Full suite green: PASS

- Ran: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --settings <scratchpad>/capped.runsettings -m:4`
  (capped.runsettings = xUnit MaxParallelThreads 8, MaxCpuCount 1 — the standing throttle).
- Result: **Failed: 0, Passed: 6,363, Skipped: 1, Total: 6,364, Duration: 3 s** — exactly the
  stated baseline. The 1 skip is the quarantined `ContainerDisposalTests.RepeatedAttachAndRemove`.

## Gate 2 — NativeAOT publish + launch: PASS

- Ran: `dotnet publish samples/Darkraise.Win32UIDemo/Darkraise.Win32UIDemo.csproj -c Release -r win-x64 -m:4`
  (the repo's documented AOT command — getting-started.md:346; `PublishAot=true` in the csproj).
- Result: exit code **0**, zero error lines, output = single native
  `Darkraise.Win32UIDemo.exe` (13,943,296 bytes; no managed DLLs in publish/ — true AOT binary).
- Warnings: exactly **one** IL2026 (Program.cs:8 `DarkraiseApplication.Run()`
  RequiresUnreferencedCode — the documented ViewModel reflection-scanning seam, mitigated by the
  csproj's `TrimmerRootAssembly`; reported twice, once by analyzer, once by ILC trim analysis).
  Zero AOT/trim **errors** — gate wording satisfied; warning disclosed for the record.
- Launch check (PowerShell, foreground): process alive after 6 s, `MainWindowHandle` non-zero,
  `MainWindowTitle` = "Darkraise Win32UI Demo" (shell shown). `CloseMainWindow()` returned true,
  process exited within the 10 s wait (no forced kill), **0 stray processes** after.

## Gate 3 — Both-theme capture set: PASS

- Ran: `DRUI_CAPTURE_DIR=<scratchpad>/capture-8.7a DRUI_CAPTURE_MODES=light,dark dotnet run
  --no-build --project samples/Darkraise.Win32UIDemo` (Debug build first via
  `dotnet build -m:4`, "Build succeeded"; no stale settings.json existed anywhere in samples/).
- Result: clean natural exit (exit 0), **208 PNGs + manifest.tsv = 209 files**.
- Manifest: **208 rows, 0 ERROR rows**, 104 dark + 104 light, page indices 000–103 contiguous.
- Page-count consistency: demo source registers **104** `new Entry(` pages (ComponentDemos +
  Demos/*) — matches 104 pages/mode exactly.
- Smoke pass: zero PNGs under 20 KB (all 2.8 MB — uniform because the harness writes
  uncompressed PNGs, size is dimension-driven). Center-pixel scan: every light page has a light
  center (dominant #F7F8FA), every dark page a dark center (dominant #141518); zero
  theme-corruption rows. Sole outlier: dark `065_QrCode` center #FFFFFF = the QR code's own
  white modules — expected. Visually inspected default_dark_000_Theme,
  default_light_012_Button, default_dark_029_DataGrid: all render correctly (variants, size
  ramp, disabled dim, busy spinners, sentence-case grid headers, rounded grid corners).
- Known pre-existing observation (NOT a regression; Phase-4 ledger): the demo-shell
  Inspector/Output dock panels bleed onto capture pages.
- Capture dir: `C:\Users\quang\AppData\Local\Temp\claude\D--Repositories-Personal-darkraise-framework\9e05b346-0d27-496f-9b50-aed50d1ef669\scratchpad\capture-8.7a`
  (session scratchpad — transient; re-runnable with the same env vars).

## Gate 4 — 2026-07-10 review grep gates re-run: PASS (with documented supersessions)

Reconstructed from the roadmap's gate lines + the Phase 1–3 ledger entries:

- **G4.1 Consolas literals** (Task 2.1: `rg '"Consolas"' src/Darkraise.Win32UI` → 0 outside the
  sanctioned fallback): **PASS** — exactly 1 hit, `Graphics/Direct2D/FontRegistry.cs:108`
  (the token's own Cascadia→Consolas fallback, the sanctioned survivor on record).
- **G4.2 Disabled-recolor census** (Task 2.8: `rg -n "!Enabled|Enabled \?"
  src/Darkraise.Win32UI/Controls` reviewed to zero recolor-branch hits): **PASS** — 31 hits,
  fully classified: 17 input/hit guards (sanctioned class, incl. CheckBox busy gate with §6
  citation), 6 regex false-positives (`AnimationsEnabled` ×3, `HorizontalScrollEnabled` ×2,
  item-`IsEnabled` cursor ×1), 8 color sites all sanctioned — Slider/AngleSlider disabled
  `BorderSubtle` (DR-9 spec recipe, 7.10-reviewed), Button group-divider disabled border
  (actions.md §ButtonGroup cited in-source, 7.1-reviewed), NumberInput chevron
  renderer-dim-interaction glyph (7.3-reviewed D6), PickerTriggerStrip disabled arm ==
  rest color (pure hover suppression), MenuRendering ×2 (item-level — MenuItem is data, the
  renderer dim cannot reach it; the Phase-2 sanction class), PasswordInput FocusRing
  enable-gate. **Zero banned recolor branches.** (Count grew 19→31 since the Phase-2 close
  because Phases 4–8 added sanctioned input guards — busy gates, segment fields, chips.)
- **G4.3 Duration-position 120 ban** (Task 5.2a):
  `rg "FromMilliseconds\(120\)|Ms = 120|Ms => 120|Duration = 120"` → **0 hits. PASS.**
- **G4.4 Superseded gates → DRUI020 at error**: the Task 8.1 LiteralBaselineTests ratchet
  (inline colors / font-family / duration ints / weight ints / 10f-class), the Phase-5 motion
  inventory, and the Phase-2 per-token straggler greps are **provably superseded**: the 8.2b
  review (P8) verified the analyzer is a true superset of all 5 retired ratchet patterns at the
  same scope, at error severity, with no override; the ratchet retired at 3c9c75e per its own
  succession note. Today's proof: `dotnet build src/Darkraise.Win32UI -t:Rebuild -m:4` → exit 0,
  **"Build succeeded", 0 DRUI020 emissions, 0 errors**; severity pin verified live at
  `.editorconfig:11` (`dotnet_diagnostic.DRUI020.severity = error`); 59 audited `[ThemeExempt]`
  survivors in src.
- **G4.5 Shared popup chrome** (3.8 C-5 spot check): `PaintPopupChrome` remains the single
  shared chrome path (consumed by the CodeDisplay intelligence popups + the Chart tooltip). PASS.

## Gate 5 — CHANGELOG: DONE

- No changelog existed anywhere in the repo; created `CHANGELOG.md` at the root (Keep a
  Changelog format, `[Unreleased]` — VersionPrefix is 1.0.0 in Directory.Build.props).
- Content: consumer-voice Win32UI 1.0-polish entry — token model + DRUI020 build enforcement,
  full state matrix (host-relative hover/press, HasError/IsBusy), keyboard operability, motion
  scale + reduced motion, structural rebuilds (all 11 named as features), layout/D2D
  correctness, the detach leak fix, zero-HWND test policy + GUI harness + capture harness,
  104-page demo. No internal task numbers.
- Commit: **3384b19** `docs(win32ui): add 1.0-polish changelog` (local only, not pushed).

## Failing / ambiguous items (named)

None failing. Disclosed for the record:
1. **IL2026 ×1** on AOT publish — known, documented, mitigated seam; a warning, not an error.
2. **Demo-shell panel bleed** in captures — pre-existing Phase-4 ledger item, unchanged.
3. **Census count drift** (19 → 31 survivors) — all growth is sanctioned guard classes; zero
   recolor branches (classification above).
4. The old "Badge.cs:382 dot 10f" sanctioned survivor is now governed by DRUI020/ThemeExempt
   rather than the retired ratchet — no standalone grep re-run applicable.

## Hygiene

`dotnet build-server shutdown` run (VBCS + MSBuild servers down); 12 lingering MSBuild
node-reuse workers (all started inside this session's build window, verified by StartTime)
killed by PID; final process check: **0** MSBuild/testhost/demo/vstest/VBCSCompiler processes.
