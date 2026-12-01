# Testing framework platform tooling — requirements

**Source:** owner's request of 2026-12-01 ("continue the testing framework build") and the owner's answers in this epic's brainstorm (scope "Tooling first, no migration")
**Covers:** docs/dforge/specs/2026-12-01-testing-platform-tooling-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | dotnet test + Test Explorer: A Microsoft Testing Platform 2.5.1 adapter: dotnet test runs a Darkraise.Testing project, and VS / VS Code / Rider Test Explorer discover, run, filter and jump to tests (file and line). | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A1, A2, A3, A4, A8, A13 | verify | owner check: A13 demo — on Linux, VS Code (C# Dev Kit) Test Explorer lists Darkraise.Core.Tests by namespace and class, runs one test, and Go to test opens its source line |
| 2 | Sharding (--shard I/N): split a run into N disjoint shards by class, for CI fan-out and the future editor-suite move. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A9 | done | - |
| 3 | TRX and reports via platform: When run under the platform, TRX/JUnit/journal and --minimum-expected-tests keep working (platform options or extensions), so CI can switch to dotnet test. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A5, A6, A12, A15, A16 | done | - |
| 4 | Code coverage: Microsoft CodeCoverage (Microsoft.Testing.Extensions.CodeCoverage), on the JIT build. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A10 | done | - |
| 5 | Separate adapter project: New src/Darkraise.Testing.Platform referencing Microsoft.Testing.Platform 2.5.1; Darkraise.Testing keeps zero dependencies. A test project opts in by referencing the adapter; the generator then writes the platform's Main instead of its own. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A11 | done | - |
| 6 | Core.Tests switches, CI follows: Darkraise.Core.Tests references the adapter; CI runs it with dotnet test (JIT) and as the NativeAOT binary under the platform's command line, keeping journal, TRX, JUnit and the minimum; darkraise-aot stays on its own host. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A7, A14 | done | - |
| 7 | ObserverTests asserts the message 'timed out after 0.05 s', which the plan's Contracts do not give | - | - | done | 9d4a4e7 asserts TestResult.TimedOut |
| 8 | ObserverTests writes the journal-to-event projection out twice | - | - | done | 9d4a4e7 JournalEvents helper |
| 9 | ITestRunObserver docs do not say that a case left NotRun by a journal-open failure gets neither call | - | - | done | 7508e73 |
| 10 | NodePublisherTests: a blocking Enqueue regression hangs the suite instead of failing the test | - | - | done | 2d36c611d runs the enqueue loop off the test thread with a 5 s bound and opens the gate before asserting |
| 11 | NodePublisher.Enqueue drops TryWrite's false result after CompleteAsync with no trace | - | - | done | 1c86ad1 throws InvalidOperationException |
| 12 | RunSession copies TestRunOptions member by member, so a later public member is silently dropped (GracePeriod already is) | - | - | done | 8407673 guard test over every public option |
| 13 | SessionFailureTests: StandardOutput.ReadToEnd blocks until exit, so WaitForExit(Limit) never limits anything | - | - | done | 291433b PlatformFixture.RunProcess bounds and kills the tree |
| 14 | SessionFailureTests: the killed run asserts only NotEqual(0), although probe (c) records exit 7 for a dead test host | - | - | done | 291433b asserts exit 7 |
| 15 | CoreTestsAdoptionTests: the README opt-in sample check is one-way (sample within csproj); an item deleted from the README still passes | - | - | done | 5d6211a |
| 16 | tools/tests/test_workflows.py runs the behavioural rebuild-guard test on the linux step only; the macOS and ci.yml aot copies are pinned by text only | - | - | done | c5ab12a macOS and ci.yml aot copies run behaviourally |
| 17 | README exit-code row 7 (controller saw its test host exit) has no test | - | - | done | 291433b: the killed run asserts exit 7 under --report-trx |
| 18 | tests/Darkraise.Testing.Platform.AcceptanceHost is in neither the .slnx nor CLAUDE.md's project list | - | - | done | 4c16d25 |
| 19 | Acceptance a12 kills the whole process tree, so it cannot see the host-only empty-TRX crash | - | - | deferred | final review ruling: out of scope; covered by tools/tests test_the_rebuild_treats_a_report_with_no_result_as_missing |
| 20 | TestingPlatformToolingAcceptance.a10 crashes in corpus=true dispatches (2 of 2: runs 46653585952, 46658723461; passes in push runs): the coverage child passes 959/959, then the coverage profiler throws COMException 0x80131130 'Unable to get nested type properties' on a thread-pool continuation and aborts (exit 134); likely load-dependent, as the corpus Test step also runs the nightly and milestone conformance rows; the standalone Framework coverage step stays green | - | - | open | - |
| 21 | TestingPlatformToolingAcceptance shares one host-wide scratch folder (~/.cache/darkraise-platform-probe/qa/run) across runner instances: two pool jobs on the same host at once collide, e.g. a14 failed with FileNotFoundException for qa/run/aot/core-tests-aot.trx in run 46708314995 while push run 46708289011 ran beside it on host secondary | - | - | open | - |
