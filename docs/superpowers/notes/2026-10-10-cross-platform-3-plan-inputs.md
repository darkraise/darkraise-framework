# Spec 3 plan inputs (2026-10-10)

Measured while writing `docs/superpowers/plans/2026-10-10-cross-platform-3-xunit-v3.md`.

## Baseline, current stack

On `798833f4` (`feat/cross-platform-3`; `git diff --stat master HEAD -- src tests tools .github samples` is empty),
xUnit 2.9.3 on VSTest for core and Win32UI, `xunit.v3` 1.0.0 on Microsoft Testing Platform 1.9.1 for the imaging suites.

| Suite | Command | total | failed | succeeded | skipped |
|---|---|---|---|---|---|
| core (Debug) | `tools/test.sh --project core` | 2155 | 0 | 2138 | 17 |
| win32ui (Debug) | `tools/test.sh --project win32ui` | 11964 | 0 | 11963 | 1 |
| imaging (Release) | `tools/test-imaging.sh` | 3476 in 32 shards | 0 | 3475 | 1 |
| editor (Release) | `tools/test-imaging.sh --project editor` | 2015 in 11 shards | 0 | 2015 | 0 |

- Win32UI `FullyQualifiedName~NodeGraph`: 1380. `Category=Timing`: 5. `FullyQualifiedName~Layout`: 452, of which
  `Category=Timing`: 3. Duration of the whole suite: 53 s.
- Imaging `Category=SystemFontDependent`: 10 run, 10 listed. Imaging listed total: 3461 (theory rows run as more
  tests than list). Duration of the sharded run: 590 s; the editor's: 61 s.

Per-shard totals (imaging, then editor):

```text
Darkraise.Imaging.Tests                                      total     4  failed 0
Darkraise.Imaging.Tests.Adjustments                          total    31  failed 0
Darkraise.Imaging.Tests.Architecture                         total     9  failed 0
Darkraise.Imaging.Tests.Benchmarks                           total    39  failed 0
Darkraise.Imaging.Tests.Benchmarks.Kernels                   total     4  failed 0
Darkraise.Imaging.Tests.Color                                total   152  failed 0
Darkraise.Imaging.Tests.Compositing                          total   143  failed 0
Darkraise.Imaging.Tests.Develop                              total   799  failed 0
Darkraise.Imaging.Tests.Diagnostics                          total    33  failed 0
Darkraise.Imaging.Tests.Documents                            total   175  failed 0
Darkraise.Imaging.Tests.Effects                              total    17  failed 0
Darkraise.Imaging.Tests.Formats                              total   744  failed 0
Darkraise.Imaging.Tests.Formats.Bmp                          total    79  failed 0
Darkraise.Imaging.Tests.Formats.Png                          total   353  failed 0
Darkraise.Imaging.Tests.Goldens                              total    40  failed 0
Darkraise.Imaging.Tests.History                              total    49  failed 0
Darkraise.Imaging.Tests.Kernels                              total    11  failed 0
Darkraise.Imaging.Tests.Memory                               total    15  failed 0
Darkraise.Imaging.Tests.Paint                                total   144  failed 0
Darkraise.Imaging.Tests.Paint.Inpainting                     total    56  failed 0
Darkraise.Imaging.Tests.Primitives                           total     3  failed 0
Darkraise.Imaging.Tests.Recovery                             total    52  failed 0
Darkraise.Imaging.Tests.Runtime                              total    22  failed 0
Darkraise.Imaging.Tests.Scheduling                           total     7  failed 0
Darkraise.Imaging.Tests.Selections                           total    98  failed 0
Darkraise.Imaging.Tests.Text                                 total    47  failed 0
Darkraise.Imaging.Tests.Tiles                                total    32  failed 0
Darkraise.Imaging.Tests.Transforms                           total   201  failed 0
Darkraise.Imaging.Tests.Vector                               total    42  failed 0
Darkraise.Imaging.Tests.Verification                         total    29  failed 0
Darkraise.Imaging.Tests.Viewports                            total    34  failed 0
Darkraise.Imaging.Tests.Windows                              total    12  failed 0
Darkraise.Imaging.Editor.Tests                               total   329  failed 0
Darkraise.Imaging.Editor.Tests.Architecture                  total     5  failed 0
Darkraise.Imaging.Editor.Tests.Canvas                        total   226  failed 0
Darkraise.Imaging.Editor.Tests.Controls                      total    39  failed 0
Darkraise.Imaging.Editor.Tests.Develop                       total    21  failed 0
Darkraise.Imaging.Editor.Tests.Dialogs                       total   154  failed 0
Darkraise.Imaging.Editor.Tests.Input                         total   122  failed 0
Darkraise.Imaging.Editor.Tests.Mvvm                          total     1  failed 0
Darkraise.Imaging.Editor.Tests.Panels                        total   608  failed 0
Darkraise.Imaging.Editor.Tests.Ports                         total    82  failed 0
Darkraise.Imaging.Editor.Tests.Tools                         total   428  failed 0
```

## Trial migration (throwaway worktree of `798833f4`, deleted)

All four suites on `xunit.v3` 4.0.2 and Microsoft Testing Platform 2.5.1, with the plan's edits.

- Core: builds; 2155 / 0 failed / 17 skipped in Debug and Release. `dotnet test --project` runs it under the root
  `global.json`.
- Win32UI: builds; 11964 / 0 failed / 1 skipped twice (64 s, 62 s) with `MessageLoop.ResetForTest` and the rewritten
  lifecycle fact. `--filter-trait "Category=Timing"`: 5 passed. `--filter-not-trait "Category=Timing"`: 11959.
- Imaging: the only compile error is `ParallelismCap.cs` (`CS0619`, `CollectionBehaviorAttribute.MaxParallelThreads`
  is obsolete). The replacement is `Xunit.v3.ParallelizationAttribute` (`MaxThreads`), not a type in `Xunit`. With
  it both imaging projects build in Release with 0 errors and 0 warnings under `TreatWarningsAsErrors`.
- The new `tools/test.sh --project all`: core 2155, win32ui 11964, imaging 3476 in 32 shards (1 skipped), editor 2015
  in 11 shards, 0 failed, exit 0, 745 s.
- Filter facts on 4.0.2: a listing or run that matches nothing exits 8; `--filter "FullyQualifiedName~Html&x"` runs
  650 tests while the escaped `Html\&x` runs none; `--report-trx --report-trx-filename <name> --results-directory
  <dir>` writes `<dir>/<name>`.
- `rg` is not on Git Bash's PATH on this machine; `git grep` is used instead.
