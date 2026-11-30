# Testing framework module — requirements

**Source:** owner's request of 2026-11-30 ("Darkraise framework and its consumers are now using xUnit for testing. I want to create a testing framework module in core framework, with fully nativeAOT compatible, better performance and reliable to use.") and the owner's answers in this epic's brainstorm
**Covers:** docs/dforge/specs/2026-11-30-testing-framework-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | create a testing framework module in core framework | docs/dforge/plans/2026-11-30-testing-framework.md | A1, A2, A13-A21, A24, A27, A28, A32, A36, A40, A41 | doing | owner 2026-11-30: a separate project src/Darkraise.Testing with a generator project, own runner only; this is the gate 2 ruling for the two new lines of tools/gates/src-projects.txt |
| 2 | fully nativeAOT compatible | docs/dforge/plans/2026-11-30-testing-framework.md | A1, A10, A22, A23, A35 | doing | - |
| 3 | better performance | docs/dforge/plans/2026-11-30-testing-framework.md | A25, A26 | doing | owner 2026-11-30: fast start and low overhead, measured against xUnit on the same tests |
| 4 | reliable to use | docs/dforge/plans/2026-11-30-testing-framework.md | A3-A12, A29-A31, A33, A34, A37-A39 | doing | owner 2026-11-30: controlled parallelism; hangs and crashes contained; strict, deterministic outcomes |
| 5 | Darkraise framework and its consumers are now using xUnit for testing | docs/dforge/plans/2026-11-30-testing-framework.md | A20-A22 | doing | owner 2026-11-30: this epic proves the framework on the IO and Text namespaces and the Darkraise.AotTests host; the other suites and the consumers (packing included) migrate in later epics; move commit: xUnit listed 959 cases for IO and Text and 12984 for the core suite before the move; after it darkraise-core-tests --list prints 959 and the xUnit core suite lists 12025 (12030 listed, less the 5 guard and suppressor tests the move adds) |
| 6 | Move the data runner (tests/Darkraise.Data.Testing, tests/Darkraise.Data.AotTests) onto Darkraise.Testing | - | - | deferred | owner 2026-11-30: Defer it to a data epic; a feat/data-* epic in ../darkraise-framework-ef once the framework is on master |
| 7 | Move the rest of Darkraise.Tests, the Win32UI suite and the editor suite off xUnit | - | - | deferred | owner 2026-11-30: the remaining suites migrate in later epics |
| 8 | Move the consumer repositories off xUnit, and pack Darkraise.Testing for consumers that use packages | - | - | deferred | owner 2026-11-30: the consumers migrate in later epics |
| 9 | A11: for any N from 1 to 8, the shards 1/N to N/N are disjoint, their union is every selected case, and all cases of one class are in one shard (the --shard I/N option) | - | - | deferred | owner 2026-11-30: Remove it; sharding is added by the epic that moves the editor suite, its first consumer |
