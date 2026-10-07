# Imaging step 4 — the rest of darkfoto's framework-worthy parts

**Source:** owner, 2026-10-08, in the framework session: "let start it to close all remaining framework's related parts", then chose all four candidates of the step-4 survey.
**Covers:** docs/superpowers/specs/2026-10-08-imaging-step4-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Document registry: public IEditorDocuments implementation in Darkraise.Imaging.Editor; darkfoto switches to it; modder Part B uses it instead of writing its own. | - | - | open | - |
| 2 | Engine benchmarks: move the engine-only benchmark rows and harness into a framework benchmarks project, so engine regressions are caught in the framework. | - | - | open | - |
| 3 | Single instance + forwarding: add file-argument forwarding to Win32UI's SingleInstanceGuard; darkfoto drops its own gate and channel. | - | - | open | - |
| 4 | Crash dump helper: move the out-of-process minidump writer into the framework; darkfoto uses it from there. | - | - | open | - |
