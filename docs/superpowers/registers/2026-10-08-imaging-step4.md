# Imaging step 4 — the rest of darkfoto's framework-worthy parts

**Source:** owner, 2026-10-08, in the framework session: "let start it to close all remaining framework's related parts", then chose all four candidates of the step-4 survey.
**Covers:** docs/superpowers/specs/2026-10-08-imaging-step4-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Document registry: public IEditorDocuments implementation in Darkraise.Imaging.Editor; darkfoto switches to it; modder Part B uses it instead of writing its own. | docs/superpowers/plans/2026-10-08-imaging-4-1-moves.md | spec §3.1: DocumentRegistryTests and DocumentAdoptionGuardTests pass in the editor suite; darkfoto builds and its App suite holds | done | 4-1: DocumentRegistry and DocumentAdoptionGuard in Darkraise.Imaging.Editor; darkfoto uses them; see notes/2026-10-08-imaging-4-1-checkpoint.md |
| 2 | Engine benchmarks: move the engine-only benchmark rows and harness into a framework benchmarks project, so engine regressions are caught in the framework. | docs/superpowers/plans/2026-10-08-imaging-4-3-benchmarks.md | spec §3.4: the benchmark tests pass in the imaging suite; tools/bench-imaging.sh runs the nineteen engine rows; dfverify bench measures the same thirty rows before and after | planned | - |
| 3 | Single instance + forwarding: add file-argument forwarding to Win32UI's SingleInstanceGuard; darkfoto drops its own gate and channel. | docs/superpowers/plans/2026-10-08-imaging-4-2-single-instance.md | spec §3.3: ArgumentChannelTests and ForwardedArgumentsTests pass; darkfoto's LaunchFileOpenerTests pass; the live second-launch check opens the file in the running window | planned | - |
| 4 | Crash dump helper: move the out-of-process minidump writer into the framework; darkfoto uses it from there. | docs/superpowers/plans/2026-10-08-imaging-4-1-moves.md | spec §3.2: Darkraise.Tests.Diagnostics passes; darkfoto builds and its App suite holds | done | 4-1: Darkraise.Diagnostics.CrashDump with TryRunHelper; darkfoto uses it; see notes/2026-10-08-imaging-4-1-checkpoint.md |
