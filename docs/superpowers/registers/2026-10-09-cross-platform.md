# Cross-platform restructuring programme

**Source:** owner, 2026-10-08, framework session: the cross-platform overview agreed in chat, recorded in docs/superpowers/notes/2026-10-08-cross-platform-overview.md (items below quote its Specs, Open and Audit sections).
**Covers:** docs/superpowers/specs/2026-10-09-cross-platform-1-platform-split-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Platform split: Automation + AutomationApp + CrashDump into Win32UI | spec 1 §3 | spec 1 §11 items 1 and 6 | open | - |
| 2 | Split Darkraise.Tests: Darkraise.Tests net10.0 (core + SpaceRanger, all three OSes); Darkraise.Win32UI.Tests NEW net10.0-windows (Win32UI + Automation + Generators tests) | spec 1 §4 | spec 1 §11 items 4 and 5 | open | - |
| 3 | Guardrails: CA1416 as error + a no-native-imports check on portable-tier projects | spec 1 §5 | spec 1 §11 items 2 and 3 | open | - |
| 4 | Three-OS CI: windows/ubuntu/macos | spec 1 §6 | spec 1 §11 item 8 | open | - |
| 5 | Portable Imaging: codec/text interfaces, managed PNG/BMP (unblocks .dfp save, recovery and clipboard), portable AtomicFile, Darkraise.Imaging.Windows, public API change for darkfoto | spec 2 (not yet written) | - | open | - |
| 6 | NuGet: Darkraise losing Automation is a major version bump | spec 1 §7 | VersionPrefix 2.0.0 and the CHANGELOG Breaking entry (spec 1 §7) | open | - |
| 7 | CrashDump.TryWriteFor throws DllNotFoundException off Windows (breaks Try contract) | spec 1 §8 | CrashDump lives in net10.0-windows Darkraise.Win32UI (spec 1 §11 item 1) | open | resolved by the move, not by a code fix |
| 8 | SettingsStore default path is AppContext.BaseDirectory/settings.json (read-only for installed apps) | - | - | open | not in spec 1 (§8): unrelated to the platform split; its own bounded fix |
| 9 | Optional: dedupe Win32 declarations (48 shared entry points) and the two TrayIcon classes inside Win32UI | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
| 10 | Optional: managed JPEG/TIFF codecs | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
| 11 | Optional: non-Windows text backend (CoreText first) | - | - | deferred | optional follow-up; own spec only if pursued (overview) |
