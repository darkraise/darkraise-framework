# M2 2D browse and inspect — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-08-asset-viewer-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Asset catalogue | Asset catalogue | R9, R10, R11, R12, R13 | verify | built 2026-12-08: framework c8d25c06c (R9, R10: scan, ignore list, classification by extension and signature, OpenAsync and RefreshAsync, progress, cancellation), 82bcae76f (R11: the index; a test counts no asset file opened on rescanning an unchanged project), 6ba80c38b (R12: Query; slowest query 29 ms over 150,000 entries in Release, filtered ones 4 to 15 ms, the Timing test skips in Debug), 88a37a5ca (R13: StartWatching, Changed, Dispose; a changed path is settled by listing the disk again, so a rename in case only drops the old name) and 57df7d7fc (framework host minimum 4177 to 4277); 100 tests in tests/Darkraise.Core.Tests/Assets beside the 25 of M1, and the app's 7 tests pass against it; Entries is in file-name order, not path order; open for the owner: name order is plain text order (frame_10 before frame_2), each entry keeps its full and its relative path (R61 measures it), and the app's ShellViewModel does not dispose the catalogue, which is disposable now; done at the end-of-development audit |
| 2 | Thumbnail service | Thumbnail service | R14, R15, R16 | open | - |
| 3 | Asset grid control | Asset grid control | R17, R18 | open | - |
| 4 | App shell and browsing | App shell and browsing | R19, R20, R21, R22, R23 | open | - |
| 5 | Image inspector | Image inspector | R24, R25, R26 | open | - |
| 6 | Image export and sprite slicing | Image export and sprite slicing | R27, R28, R29 | open | - |
