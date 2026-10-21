# Closeout remaining: acceptance (2026-10-21)

```
Darkraise.Imaging.Editor.Tests.Canvas                        total   544  failed 0  succeeded 543  skipped 1
  skipped Darkraise.Imaging.Editor.Tests.Canvas.FrameAnalysisTimingTests.BinningATwoMegapixelFrame_FitsTheTwoMillisecondBudget (0ms)
    Reference machine only (cpu /Ryzen 7 5800X|Core.* i7-12700/, at least 30 GiB, OS build 22631 or later); this machine is cpu='QEMU Virtual CPU version 2.5+' ram=15GiB osBuild=26200
Darkraise.Imaging.Editor.Tests.Controls                      total    71  failed 0  succeeded 71  skipped 0
Darkraise.Imaging.Editor.Tests.Develop                       total    22  failed 0  succeeded 22  skipped 0
Darkraise.Imaging.Editor.Tests.Dialogs                       total   187  failed 0  succeeded 187  skipped 0
Darkraise.Imaging.Editor.Tests.Input                         total   174  failed 0  succeeded 174  skipped 0
Darkraise.Imaging.Editor.Tests.Mvvm                          total     1  failed 0  succeeded 1  skipped 0
Darkraise.Imaging.Editor.Tests.Panels                        total   921  failed 0  succeeded 921  skipped 0
Darkraise.Imaging.Editor.Tests.Ports                         total    91  failed 0  succeeded 91  skipped 0
Darkraise.Imaging.Editor.Tests.Tools                         total   523  failed 0  succeeded 523  skipped 0
editor: 3642 tests in 11 shards
editor: passed
exit 0
exit 0
```

```
== warnings core
total: 0
== warnings win32ui
total: 0
== XP-9 leftovers (spec 10 item 2; expect no output)
== live-check record
33
== closeout register
register: 0 errors
== processes
no darkraise processes
```

- 14.1: met (register check: 0 errors; no row is left planned after row 11 closed)
- 14.2: met (log summary lines `core: passed` (5940 total) and `win32ui: passed` (13434 total), `editor: passed`, `exit 0`; the reference-machine timing test is listed skipped by name)
- 14.3: met (warnings.sh core total: 0, win32ui total: 0)
- 14.4: met (live-check record holds 33 lines; findings filed as closeout register rows 45 and 46)
- 14.5: met (orphans.ps1: no darkraise processes)
- XP-9 10.1: met (the full suite incl. InteropDeclarationTests passed here; docs/superpowers/notes/2026-10-19-interop-inventory.md lines 7-17 hold the guard red on master and lines 52-55 the facts 1 and 2 shown red against deliberate faults)
- XP-9 10.2: met (rg over src and fd over Imaging/Interop printed nothing)
- XP-9 10.3: met (CHANGELOG.md:448-449 lists the removed Automation.Os.TrayIcon; docs/superpowers/notes/2026-10-19-interop-inventory.md line 60 records the public-surface diff as only that removal; CLAUDE.md no longer names TrayIcon)
- XP-9 10.4: met (warnings.sh win32ui total 0 here; docs/superpowers/notes/2026-10-19-interop-inventory.md lines 57-58 record build 0 warnings, per-rule block identical to master, no analyzer rule rising)
- XP-9 10.5: met (Release run passed here; docs/superpowers/notes/2026-10-19-interop-inventory.md line 64 records the same run and that `git diff --stat master..HEAD -- tests/assets` prints nothing, so no golden was re-pinned)
- XP-9 10.6: met under spec section 9 (docs/superpowers/notes/2026-10-19-interop-inventory.md lines 66-68: darkfoto.sln builds 0 errors 0 warnings; DarkraiseModder fails on CS0117 EditorSessionOptions.ShowDevelop, unrelated to interop and also on master; neither repository edited)
- XP-9 10.7: met (docs/superpowers/notes/2026-10-19-interop-inventory.md lines 76-99: eight capture pairs with no visible difference from master; demo clipboard, drag, resize and tray seen; Automation Helper looked at; unreachable checks recorded as not run with reasons)
- XP-9 10.8: met (no darkraise process left)
- XP-9 10.9: met (closeout register row 8 done with its closing note; docs/superpowers/registers/2026-10-09-cross-platform.md row 9 done, closed by closeout row 8)
