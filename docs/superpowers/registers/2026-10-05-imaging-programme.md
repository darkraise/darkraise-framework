# Imaging programme — darkfoto's features in the framework

**Source:** owner's request, 2026-10-05, in the darkfoto session: "could we bring as much as possible features to framework, only features that do not depends on external library and we can implement it ourself, fully nativeAOT support?", for darkraise-modder's image editor ("it need to edit image, a real image editor").
**Covers:** docs/superpowers/specs/2026-10-05-imaging-engine-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Step 1: move darkfoto's engine into the framework as Darkraise.Imaging, darkfoto consumes it | docs/superpowers/plans/2026-10-05-imaging-1a-seams.md | spec §7 | planned | phase 1a (seams) complete at darkfoto 95389de3; plans for 1b-1d follow |
| 2 | Step 2: an embeddable editor (canvas, tools, panels, dialogs) as Darkraise.Imaging.Editor, darkfoto's shell its first host | - | - | open | must make the engine's darkfoto-named recovery, scratch and preset paths and env vars host-supplied (imaging spec D-IM14) |
| 3 | Step 3: darkraise-modder replaces its E6 editor with the embedded editor, its formats as codec plug-ins | - | - | open | - |
