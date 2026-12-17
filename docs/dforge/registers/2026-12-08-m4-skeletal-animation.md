# M4 skeletal animation — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-08-asset-viewer-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Animation runtime | Animation runtime | R40, R41, R42 | verify | framework fad8ae64a, f8c2e7b0c (reference poses: InterpolationTest, RiggedFigure, SimpleSkin, AnimatedTriangle within 1e-4), d9e930cbc, 68dbd2d3a (both renderers pose), 892b2f178; R42 measured 2026-12-10 on the dev host (Release, 1280x720, 120 frames, pose included): largest rigged corpus model, 86,048 triangles and 66 joints (synthetic clip, it has none), software 9.1 ms (1x) and 10.5 ms (2x2), Direct3D 2.6 and 2.2 ms; largest with its own clip, 20,721 triangles, software 12.8 and 18.7 ms, Direct3D 2.1 and 1.7 ms; R61 repeats it in M8 |
| 2 | Animation playback | Animation playback | R43, R44 | verify | framework 942172d84 (ModelFacts.Bones), 584f9d826 (ModelView playback and skeleton overlay, ModelInspector bones and clips), c09edf781, fec406851 (demo states animated, skeleton, direct3d-skeleton, animated-worst-case; inspector animated); app c9034eb (playback row, skeleton toggle, board model-animated); proof docs/dforge/ui-ux/proofs/2026-12-10-animation-playback.md, judge deferred to M8 |
