# M8 asset-viewer hardening — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-08-asset-viewer-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Corpus sweep clean | Corpus sweep clean | R60 | open | - |
| 2 | Performance budgets | Performance budgets | R61 | open | - |
| 3 | Keyboard and error handling | Keyboard and error handling | R62 | doing | design approved by the owner 2026-12-11 (session 43): data folder beside the executable (<exe>/data; ASSET_VIEWER_DATA still overrides; nothing copied from the per-user folder; falls back to it, said in the status line, when the exe's folder cannot be written); data/logs/asset-viewer.log through SimpleFileSink rolled at 1 MB keeping 3; one view-model method shows and logs every failure; dispatch, unobserved-task and process exceptions logged, shown as "Something went wrong: <message>" with an "Open log" action, the app kept running except at process level; F1 and a "?" bar button open a grouped "Keyboard shortcuts" overlay built from the key table; new shortcuts Ctrl+1/Ctrl+2 grid/list, Ctrl+=/Ctrl+- thumbnail size, G/X/B/U model toggles, V/Shift+V view mode, Ctrl+Shift+S save view, Ctrl+Shift+G GLB, Ctrl+L slice; a test fails on an interactive control Tab cannot reach |
| 4 | Documentation | Documentation | R63 | open | deferred from M1 epic 2: Darkraise.Assets has no README section or tested sample yet, and CLAUDE.md does not list it |
| 5 | Deferred module duties | Deferred module duties | spec §5 (NativeAOT, gates 4 and 8) | open | deferred from M1 epic 2: src/Darkraise/Assets has no check in Darkraise.AotTests, so Darkraise.Tests.Aot.ModuleGuardTests.Every_module_folder_has_a_check fails until one is added; later epics add their modules, fuzz targets and samples here |
