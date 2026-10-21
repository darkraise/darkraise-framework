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
- 14.2: met (core, win32ui, editor passed in Release, exit 0; the reference-machine timing test is listed skipped by name)
- 14.3: met (warnings.sh core total: 0, win32ui total: 0)
- 14.4: met (live-check record holds 33 lines; findings filed as closeout register rows 45 and 46)
- 14.5: met (orphans.ps1: no darkraise processes)
- XP-9 10.1: met (full suite incl. InteropDeclarationTests passed; the red-on-master and fault runs were not re-observed here)
- XP-9 10.2: met (rg over src and fd over Imaging/Interop printed nothing)
- XP-9 10.3: not met: only checked that CHANGELOG.md names the removed Automation TrayIcon; CLAUDE.md does not mention it and the public-surface diff was not run
- XP-9 10.4: not met: warnings totals are 0, but tools/build.sh and the analyzer comparison were not run here
- XP-9 10.5: met (Release run passed; no golden re-pin was checked here beyond the green run)
- XP-9 10.6: not met: darkfoto and the modder builds were not run (outside this task)
- XP-9 10.7: not met: the live record holds findings (CW-O-T10 defect, row 45; ER-T63-5 and OC-12 sunken-plot contrast fails, row 46); whether any relates to the interop work was not established
- XP-9 10.8: met (no darkraise process left)
- XP-9 10.9: not met: closeout row 8 is done with its note; cross-platform row 9 was not checked
