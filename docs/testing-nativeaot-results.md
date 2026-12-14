# NativeAOT testing framework verification

The [feature review](testing-feature-review.md) describes the starting commit `5572dfddb`. The [authoring guide](../src/Darkraise.Testing/README.md) covers the current APIs.

## Follow-up performance pass

This pass compares against `63f93b508`, the implementation measured in the original report below. It keeps the Windows x64 Release setup and the same workload sources. It times process launch through exit, with one warm-up per host and alternating execution order. The full suites and listings use 15 measured rounds per host. The single filtered case uses 41 rounds because these processes are so short. All times are medians. Positive changes are slower.

| Workload | JIT before → after | JIT change | NativeAOT before → after | NativeAOT change |
|---|---:|---:|---:|---:|
| Run 20,000 synthetic tests | 741.10 → 408.55 ms | −44.87% | 138.84 → 118.14 ms | −14.90% |
| Run one qualified synthetic test | 86.24 → 78.53 ms | −8.94% | 24.87 → 25.27 ms | +1.64% |
| Run 1,094 IO and Text tests | 1,250.10 → 1,182.22 ms | −5.43% | 1,010.90 → 1,007.90 ms | −0.30% |
| List 20,000 synthetic tests | 279.23 → 92.94 ms | −66.72% | 33.60 → 30.68 ms | −8.70% |
| List 1,094 IO and Text tests | 103.48 → 96.00 ms | −7.23% | 23.65 → 23.16 ms | −2.05% |

**The strict elapsed-time gate flagged the filtered NativeAOT run** at +0.41 ms. Its paired differences favored the branch in 24 of 41 rounds. A separate 101-pair run of just those two native executables, with the same filter and alternating order, favored the branch in 69 pairs. The baseline median was 17.59 ms and the branch median was 16.75 ms (−4.77%). Startup times varied between runs. Treat the native single-test and IO and Text differences as small relative to the full synthetic gains. The benchmark still uses a zero-percent default tolerance.

The generator combines runs of 4 to 64 simple synchronous facts from the same file into a shared dispatcher. Each invocation still creates a fresh instance for instance methods. Methods with lifecycle hooks, custom execution metadata or data rows keep their individual paths. Large registries also check qualified filters against blocks of 32 classes before compiling their registration code. The runner reuses callbacks within each worker, creates output buffers only when needed and builds ID listings in one string.

- The 20,000-case native executable went from 7,370,240 to 3,141,120 bytes (−57.4%). The 1,094-case IO and Text executable went from 6,914,560 to 6,637,568 bytes (−4.0%). Both sizes exclude debug symbols.
- A separate JIT allocation probe recorded the difference in `GC.GetTotalAllocatedBytes(true)` between startup and process exit. The median across three runs of 20,000 tests dropped from 21.92 MB to 19.87 MB. Listing the IO and Text cases dropped from 3.21 MB to 2.70 MB. Only this probe enabled a startup hook. These numbers measure cumulative managed allocation and do not measure peak memory.
- All four benchmark hosts listed the same ordered IDs for each workload. Separate journal runs verified a passing terminal outcome for each ID. The qualified single-test filter started only the expected test. The Release build was clean and 843 of 847 framework and acceptance tests passed. Three signal tests and the opt-in census skipped on this run. The portable JIT host also produced a byte-for-byte identical discovery listing for all 5,140 IDs. This follow-up executed the two benchmark workloads on both engines. The full portable execution results below belong to the original pass.

## Delivered scope

| Phase | Changes | Main checks |
|---|---|---|
| Correctness | Reject directly discarded asynchronous assertions and unsafe callbacks. Resolve provider overloads with C# rules, validate typed columns, compare concrete sets by membership and restore the assertion census. | Analyzer negatives, differential assertions, A13 and opt-in census |
| Assertions | Additional type, regular expression and set overloads, multiple checks, async collections and indexed failures. | xUnit comparisons and [new assertion tests](../tests/Darkraise.Tests/Testing/Assertions/AdvancedAssertionTests.cs) |
| Data | Typed rows with names, traits, skips and optional stable keys. Class sources, parameterized and asynchronous members, and early ID filtering. | [Generator regressions](../tests/Darkraise.Tests/Testing/Generators/RoadmapTests.cs) and two compiled hosts |
| Shared fixtures | Generated constructors for class, collection and assembly scope. Shared initialization and last-consumer disposal. | [Cancellation, abandonment and disposal](../tests/Darkraise.Tests/Testing/Generators/FixtureLifetimeTests.cs) |
| Execution | Explicit opt-in, conditional skips, retry, repeat, resources and fail-fast scheduling. | Runner, sharding, journal and report tests |
| Developer tools | Editor fix, local project template, exact ID and exclusion filters, diagnostics and per-ID CI comparison. | [Editor tests](../tests/Darkraise.Testing.CodeFixes.Tests), [template smoke check](../tools/testing/smoke.py) and both command-line hosts |
| Generated examples and snapshots | Bounded combinations, seeded property checks with optional shrinking and read-only text snapshots. | Failure replay, bounded diagnostics and native smoke tests |

## Original performance comparison against `5572dfddb`

Windows x64, .NET SDK 11.0.101, .NET 10.0.16, Release, `DOTNET_PROCESSOR_COUNT=8`. The [comparison harness](../tools/testing/compare.py) builds both versions of the runtime and generator with the same test sources. It verifies that listings contain the same unique IDs and that all selected cases pass. Timing starts at process launch and includes discovery, execution and output to disk. Each host gets a warm-up before alternating execution order.

| Workload, 11 rounds | Baseline median | Branch median | Change |
|---|---:|---:|---:|
| 20,000 empty tests, JIT | 808.94 ms | 626.20 ms | −22.59% |
| 20,000 empty tests, NativeAOT | 120.26 ms | 108.37 ms | −9.88% |
| One filtered test, JIT | 415.98 ms | 62.33 ms | −85.02% |
| One filtered test, NativeAOT | 27.08 ms | 17.57 ms | −35.11% |
| 1,094 IO and Text tests, JIT | 1,142.99 ms | 1,155.49 ms | +1.09% |
| 1,094 IO and Text tests, NativeAOT | 955.73 ms | 953.05 ms | −0.28% |

**The zero-tolerance check failed on IO and Text under JIT.** To investigate that result, the same binaries were compared in 31 additional pairs per engine. Each pair ran one baseline and one branch host back to back, alternating which ran first. Listing the same 1,094 IDs in order was measured separately, also in 31 pairs.

| IO and Text, 31 pairs | Baseline median | Branch median | Branch faster | Median of paired differences |
|---|---:|---:|---:|---:|
| Execute under JIT | 1,148.55 ms | 1,131.78 ms | 23/31 | −5.51 ms |
| Execute under NativeAOT | 935.81 ms | 942.49 ms | 16/31 | −0.05 ms |
| List under JIT | 89.66 ms | 80.80 ms | 29/31 | −7.79 ms |
| List under NativeAOT | 18.77 ms | 18.21 ms | 18/31 | −0.32 ms |

In the longer run, the JIT median improved by 1.46%. The NativeAOT median increased by 0.71%, which also fails the strict threshold. The paired differences measure the branch time minus the baseline within each round. The median of those differences can differ from subtracting the two independent medians. A 95% bootstrap interval for the paired median spanned −2.66 to +6.71 ms under NativeAOT and −20.94 to −3.03 ms under JIT, using 10,000 resamples with seed 411. Native IO and Text execution is inconclusive. Keep the zero-tolerance gate in place and recheck on the target machine.

The generated registry skips unrelated classes for positive ID filters and can skip individual theory providers. Plain facts share one method for source construction and insertion into the registry. The standalone host validates duplicate IDs once. The runner allocates output buffers on first write and counts terminal results in a single pass.

| Native executable, excluding PDBs | Baseline bytes | Branch bytes | Change |
|---|---:|---:|---:|
| Synthetic suite | 10,044,928 | 7,370,240 | −26.6% |
| IO and Text | 6,659,072 | 6,914,560 | +3.8% |

These figures apply to these two hosts on this machine. The smaller suite pays more in binary size for the added runtime features. The timing gate measures elapsed time, with no size threshold. Repeat on the deployment hardware with a separate baseline checkout and a fresh output folder.

```sh
python tools/testing/compare.py --baseline <checkout-at-5572dfddb> --runs 11 --keep <output-folder>
```

## Original verification

- The Release build of `Darkraise.Tests` reported zero warnings and errors. Framework and acceptance selection ran 844 cases with 840 passes, four skips and no failures. Three skips require Unix signals. The fourth is the opt-in assertion census, which passed separately with 84 signatures. The census uses the same linked sources and experimental-module diagnostic setting as the test project.
- All five code-fix tests and 42 Python checks passed. The local Windows checks used Git Bash for shell syntax. CSharpier checked 49 changed C# files.
- The template smoke test reported 12 passes, two intentional skips and zero failures in each engine. Trait, numeric ID, stable key and explicit selection each ran the intended single case. The generated standalone native publish contained no DLLs.
- The Windows x64 portable JIT and NativeAOT hosts listed the same 5,140 unique IDs in order. Both final runs selected 5,118 cases, with 5,085 passed, 33 skipped and zero failed. The TRX counts and every terminal journal outcome agreed.
- On the first JIT run during concurrent builds, `GitRunnerLimitsTests.A_failing_input_stream_fails_the_run_instead_of_handing_git_a_truncated_input` reported a truncated object. It passed on NativeAOT, three isolated JIT runs and the full JIT rerun. The cause of the first failure remains unconfirmed. No Git tests were excluded or changed.

The portable runs exclude `Category=Timing` as in CI. Compare the [ordered discovery lists](../tools/ci-list-uids.py), [TRX counts](../tools/ci-summary.py) and [journal outcomes by ID](../tools/ci-journal-outcomes.py) separately. The [smoke test](../tools/testing/templates.md) also checks the generated project's dependency list for accidental Roslyn references.

## Limits

- Asynchronous theory data is materialized during synchronous discovery. Providers must finish independently of test execution timeouts. Raw object arrays still need runtime checks.
- Resource coordination is local to the process. An abandoned worker retains its fixtures until it returns. A blocked worker can require the host to terminate.
- The analyzer covers direct discards and unsafe callback shapes. It cannot prove that every stored task is eventually awaited.
- The comparison covers Windows x64. Linux, macOS, Arm, interactive IDE behavior and a performance ranking against other libraries were outside this local run.
