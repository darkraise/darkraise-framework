# Asset viewer — roadmap

**Start from:** `docs/dforge/plans/2026-12-27-framework-roadmap.md`, the one roadmap since 2026-12-27; this file is the detail behind it.

**Product:** a desktop viewer for the owner's 2D, 3D and audio game assets, with its catalogue, format readers, renderer and controls in darkraise-framework
**Spec:** docs/dforge/specs/2026-12-08-asset-viewer-design.md
**Non-goals:** editing assets, SWF files, reading .blend files, cross-project audit, a Linux or macOS app, packaging or a public release, Godot project files, Unity prefab and scene composition

| M | Name | Exit criteria | Register | State | Note |
|---|---|---|---|---|---|
| M0 | Discovery | brief, users, non-goals and requirement list approved | docs/dforge/registers/2026-12-08-m0-asset-viewer-discovery.md | open | - |
| M1 | Foundations | architecture and the 3D rendering decision recorded; the app lists a folder's PNG files end to end; manifest and sweep tool run; fixtures licensed; gates declared | docs/dforge/registers/2026-12-08-m1-asset-viewer-foundations.md | open | - |
| M2 | 2D browse and inspect | a 150,000-asset project browses, filters and reopens within R12, R18 and R23; images inspect and export | docs/dforge/registers/2026-12-08-m2-2d-browse-inspect.md | open | - |
| M3 | 3D models | glTF, GLB and OBJ models load, render within R35, inspect, get thumbnails and export a view; the Direct3D 11 renderer agrees with the software one | docs/dforge/registers/2026-12-08-m3-3d-models.md | open | - |
| M4 | Skeletal animation | rigged glTF models play their clips within R42 with a skeleton overlay | docs/dforge/registers/2026-12-08-m4-skeletal-animation.md | open | - |
| M5 | Textures, vector and audio | DDS, SVG, WAV, OGG and MP3 files of the corpus preview or play, or are listed with a reason | docs/dforge/registers/2026-12-08-m5-textures-vector-audio.md | open | - |
| M6 | FBX | every FBX of the corpus loads or has a ruled reason; any model exports as GLB | docs/dforge/registers/2026-12-08-m6-fbx.md | open | - |
| M7 | Unity awareness | Unity projects show sprite slices and textured FBX models | docs/dforge/registers/2026-12-08-m7-unity-awareness.md | open | - |
| M8 | Hardening | sweep clean over every listed project; budgets met or ruled; keyboard and error handling reviewed; documentation complete | docs/dforge/registers/2026-12-08-m8-asset-viewer-hardening.md | open | - |
| M9 | Release | merged into master through the gates; app tagged 1.0.0; owner's checklist signed | docs/dforge/registers/2026-12-08-m9-asset-viewer-release.md | open | - |
