# M1 asset-viewer foundations — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-08-asset-viewer-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Architecture record | docs/dforge/records/2026-12-08-asset-viewer-architecture/architecture.md | R1, R2 | verify | owner approved the record and ruled on 3D rendering 2026-12-08; done at the end-of-development audit |
| 2 | App repository and walking skeleton | docs/dforge/records/2026-12-08-asset-viewer-walking-skeleton | R3, R4 | verify | built 2026-12-08: framework cef15b13f (Darkraise.Assets slice, 25 tests in darkraise-core-tests), app repository D:/Repositories/Personal/darkraise-asset-viewer b6f1db0 (scripts/build.ps1, run.ps1, test.ps1; 7 tests); R4 shown by the three captures in the assigned folder; shows the first 500 images until the grid control of M2; done at the end-of-development audit |
| 3 | Corpus manifest and sweep tool | tests/Darkraise.Assets.Sweep/README.md | R5, R6 | verify | built 2026-12-08: framework 9640f3c4d (tests/Darkraise.Assets.Sweep, tools/assets-sweep.sh, 99 tests in tests/Darkraise.Tests/Assets/Sweep); R5 shown by the local manifest artifacts/assets-manifest.tsv (35 roots, 389,126 files, 50 s); R6 shown by a sweep of its 705 GIF and BMP files (all ok, 8 s) and of the repository's 1,458 test images; readers today: png, jpg, gif, bmp; open for the owner: .dforge folders hold about 32,000 in-scope files (30 GB, gsb's DDS three times over) and are not in the default ignore list; done at the end-of-development audit |
| 4 | Fixtures, CI and gates | Fixtures, CI and gates | R7, R8 | open | - |
