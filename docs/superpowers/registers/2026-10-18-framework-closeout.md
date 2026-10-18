# Framework closeout

**Source:** owner, 2026-10-18, framework session: "Resolve all remaining items to finish the framework part"; scope ruled the same day: every deferred framework row, all eight large items built, triage before the spec.
**Covers:** docs/superpowers/specs/2026-10-18-framework-closeout-design.md; per-item record docs/superpowers/notes/2026-10-18-framework-closeout-triage.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Part D: editor-redesign row 69 measurement and the analysis worker (spec section 8) | docs/superpowers/plans/2026-10-18-closeout-analysis-worker.md | spec section 8 steps 1 to 3; editor suite green in Release | done | plan docs/superpowers/plans/2026-10-18-closeout-analysis-worker.md: step 1 measured 4.47 ms alone (contention, no regression); analysis on a worker for shown frames only (bff6b749); 2 ms test gated to the reference machine (74e81658, 135f9021); drain copy 0.16 ms, budget 1 ms ; OPEN for the owner: the reference RAM floor is exactly 32 GiB (ReferenceMachine.cs, imaging-benchmarks.json, darkfoto benchmarks.json) but Windows reports usable memory, a 32 GB machine typically about 31.9 GiB, so the 2 ms gate may skip on the reference machine too; read HardwareFingerprint.Current().RamBytes (raw bytes; Describe() rounds down) there and, if under 32 GiB, lower the floor to 32_212_254_720 in all three places in one step (BenchmarkTargets.Load throws if the two JSON reference blocks differ). |
| 2 | Part A: Win32UI defects, Padding in every public control, right-release check, test gaps, tidy, owner call OC-1 (spec section 5) | plan 2 (not yet written) | each defect red then green; spec section 5.2 per-control Padding test; captures | open | |
| 3 | Part B: editor defects, test gaps, tidy, live-check pass, owner calls OC-2 to OC-12 (spec section 6) | plan 4 (not yet written) | each defect red then green; live-check record with screenshots | open | |
| 4 | Part C: engine, core, tooling and CI (spec section 7) | plan 5 (not yet written) | each defect red then green; core suite green | open | |
| 5 | Part E: capture determinism, canvas pixels in captures, palette restore (spec section 9) | plan 3 (not yet written) | two identical consecutive captures; editor pages show the picture | open | runs before plan 4 |
| 6 | Part F: MenuPopup taller than the work area (spec section 10.1) | plan 6 (not yet written) | 2,000-item ContextMenu opens without delay; every row reachable by wheel and keys; demo entry | open | |
| 7 | Part G: banded interlaced PNG decode (spec section 10.2) | plan 7 (not yet written) | largest decoder buffer under 60 percent of the image; parity tests green | open | |
| 8 | Follow-on spec: Win32 interop dedupe and the two TrayIcon classes (cross-platform row 9) | spec not yet written | owner-approved spec | open | after rows 1 to 7 |
| 9 | Follow-on spec: managed JPEG and TIFF codecs (cross-platform row 10) | spec not yet written | owner-approved spec | open | after rows 1 to 7 |
| 10 | Follow-on spec: CoreText text backend (cross-platform row 11) | spec not yet written | owner-approved spec | open | after rows 1 to 7; macOS CI only |
| 11 | Close-without-code rulings (282 triage items) written into the old registers | each plan's last task, for its area | every old deferred row carries a ruling, an assignment or out-of-scope | open | |
