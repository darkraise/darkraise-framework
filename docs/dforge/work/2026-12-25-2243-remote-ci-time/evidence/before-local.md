# Local times before (the build queue's log, 2026-12-22 to 24)

| Command | Runs | Median | Range |
|---|---|---|---|
| build `Darkraise.Acceptance.Tests` (all test projects), Release | 13 | 244 s | 83 to 533 s |
| build `Darkraise.Core.Tests`, Release, the last one | 1 | 229 s | - |
| build the module with its tests as one small project, Release | 108 | 31 s | 3 to 66 s |
| build the module's sources alone | 3 | 10 s | 8 to 19 s |
| run the module's tests | 38 | 10 s | 1 to 46 s; the last one 14 s |
| wait in `dq` before a build | - | 13 s | 12 s of it is its own look for a quiet compiler |
