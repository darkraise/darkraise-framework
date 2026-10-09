# Cross-platform restructuring programme

**Source:** owner, 2026-10-08, framework session: the cross-platform overview agreed in chat, recorded in docs/superpowers/notes/2026-10-08-cross-platform-overview.md (items below quote its Specs, Open and Audit sections).
**Covers:** docs/superpowers/specs/2026-10-09-cross-platform-1-platform-split-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Platform split: Automation + AutomationApp + CrashDump into Win32UI | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | spec 1 §11 items 1 and 6 | done | 2026-10-09 merged to local master at d95e4671, not pushed; suites green (core 2146, Win32UI 11964, darkfoto App suite matches baseline) |
| 2 | Split Darkraise.Tests: Darkraise.Tests net10.0 (core + SpaceRanger, all three OSes); Darkraise.Win32UI.Tests NEW net10.0-windows (Win32UI + Automation + Generators tests) | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | spec 1 §11 items 4 and 5 | done | 2026-10-09 merged to local master at d95e4671, not pushed; tests/Darkraise.Tests net10.0 (113 files), tests/Darkraise.Win32UI.Tests net10.0-windows (800 files) |
| 3 | Guardrails: CA1416 as error + a no-native-imports check on portable-tier projects | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | spec 1 §11 items 2 and 3 | done | 2026-10-09 merged to local master at d95e4671, not pushed; CA1416 as error in Darkraise.csproj and CorePortabilityTests (red on the pre-move core, green now) |
| 4 | Three-OS CI: windows/ubuntu/macos | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | spec 1 §11 item 8 | verify | 2026-10-09 merged to local master at d95e4671, not pushed; portable-tests.yml (ubuntu, macos) is called from ci.yml and publish.yml and parses as YAML, but has never run on GitHub: spec 1 section 11.8 stays open until a feat/** push shows all three OSes green |
| 5 | Portable Imaging: codec/text interfaces, managed PNG/BMP (unblocks .dfp save, recovery and clipboard), portable AtomicFile, Darkraise.Imaging.Windows, public API change for darkfoto | spec 2 (not yet written) | - | open | - |
| 6 | NuGet: Darkraise losing Automation is a major version bump | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | VersionPrefix 2.0.0 and the CHANGELOG Breaking entry (spec 1 §7) | done | 2026-10-09 merged to local master at d95e4671, not pushed; VersionPrefix 2.0.0 and the CHANGELOG Breaking entry |
| 7 | CrashDump.TryWriteFor throws DllNotFoundException off Windows (breaks Try contract) | docs/superpowers/plans/2026-10-09-cross-platform-1-platform-split.md | CrashDump lives in net10.0-windows Darkraise.Win32UI (spec 1 §11 item 1) | done | 2026-10-09 merged to local master at d95e4671, not pushed; CrashDump now lives in net10.0-windows Darkraise.Win32UI |
| 8 | SettingsStore default path is AppContext.BaseDirectory/settings.json (read-only for installed apps) | - | - | open | not in spec 1 (§8): unrelated to the platform split; its own bounded fix |
| 9 | Optional: dedupe Win32 declarations (48 shared entry points) and the two TrayIcon classes inside Win32UI | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
| 10 | Optional: managed JPEG/TIFF codecs | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
| 11 | Optional: non-Windows text backend (CoreText first) | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
| 12 | Modder: switch its six Darkraise.Automation.Input usings to Darkraise.Win32UI.Automation.Input (spec 1 §10.2), merged together with the framework branch | modder-repo session | modder builds against the merged framework | open | needed now: the modder does not build against local framework master until its six usings change; modder-repo session |
| 13 | tests/Darkraise.Tests/bin holds recursively nested bin/Debug/net10.0-windows/... folders (found 2026-10-09 while planning spec 1); cause not yet located | - | - | open | adjacent finding; not in spec 1; the new Darkraise.Win32UI.Tests inherits the same sample references |
| 14 | TimerTests.After_FiresOnlyOnce failed once in a full parallel run, passed alone 24/24 (timing flake, spec 1 Task 2) | - | - | open | - |
| 15 | TokenGalleryCoverageTests.cs:9 doc comment says Darkraise.Win32UI.Tests references only src/ (false; spec 1 Task 3) | - | - | open | - |
| 16 | tools/test.sh:58 'no tests ran' message says the filter matched nothing even when no filter was given (spec 1 Task 5) | - | - | open | - |
| 17 | publish.yml portable caller job inherits contents/packages/id-token write; give it permissions: contents: read (spec 1 Task 6) | - | - | open | - |
| 18 | CLAUDE.md Build Commands line omits tools/test.sh --timeout and --raw flags (spec 1 Task 7) | - | - | open | - |
| 19 | CLAUDE.md AllowUnsafeBlocks list still names Darkraise as doing native interop, which core no longer does (spec 1 final review) | - | - | open | owner decision: spec 1 said keep that list as is |
| 20 | About 50 moved files and Darkraise.Tests.csproj lost their UTF-8 BOM; csharpier reformatted 78 lines in 16 moved files (spec 1 Task 3) | - | - | deferred | cosmetic, no behaviour change; listed in the task 3 report |
| 21 | portable-tests.yml has no timeout-minutes; workflows validated by js-yaml only, no actionlint on this machine (spec 1 Task 6) | - | - | deferred | matches the existing workflows; revisit only if a CI run hangs |
| 22 | CHANGELOG CrashDump bullet line wider than its neighbours (spec 1 Task 7) | - | - | deferred | cosmetic |
| 23 | Task reports quoted summaries instead of raw build/test output (spec 1 Tasks 1, 4, 8); brief sweep 6 did not parse in Git Bash | - | - | deferred | process notes; every claim was re-verified by the controller |
