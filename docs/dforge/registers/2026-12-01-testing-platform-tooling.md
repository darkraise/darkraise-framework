# Testing framework platform tooling — requirements

**Source:** owner's request of 2026-12-01 ("continue the testing framework build") and the owner's answers in this epic's brainstorm (scope "Tooling first, no migration")
**Covers:** docs/dforge/specs/2026-12-01-testing-platform-tooling-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | dotnet test + Test Explorer: A Microsoft Testing Platform 2.5.1 adapter: dotnet test runs a Darkraise.Testing project, and VS / VS Code / Rider Test Explorer discover, run, filter and jump to tests (file and line). | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A1, A2, A3, A4, A8, A13 | planned | - |
| 2 | Sharding (--shard I/N): split a run into N disjoint shards by class, for CI fan-out and the future editor-suite move. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A9 | planned | - |
| 3 | TRX and reports via platform: When run under the platform, TRX/JUnit/journal and --minimum-expected-tests keep working (platform options or extensions), so CI can switch to dotnet test. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A5, A6, A12, A15, A16 | planned | - |
| 4 | Code coverage: Microsoft CodeCoverage (Microsoft.Testing.Extensions.CodeCoverage), on the JIT build. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A10 | planned | - |
| 5 | Separate adapter project: New src/Darkraise.Testing.Platform referencing Microsoft.Testing.Platform 2.5.1; Darkraise.Testing keeps zero dependencies. A test project opts in by referencing the adapter; the generator then writes the platform's Main instead of its own. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A11 | planned | - |
| 6 | Core.Tests switches, CI follows: Darkraise.Core.Tests references the adapter; CI runs it with dotnet test (JIT) and as the NativeAOT binary under the platform's command line, keeping journal, TRX, JUnit and the minimum; darkraise-aot stays on its own host. | docs/dforge/plans/2026-12-01-testing-platform-tooling.md | A7, A14 | planned | - |
