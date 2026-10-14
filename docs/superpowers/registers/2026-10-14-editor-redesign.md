# Embedded image editor — visual redesign

**Source:** owner's requests, 2026-10-14, framework session: "Continue polish the embeded Image editor, refer to some popular image editor application UI, propose an applicable UI via visual preview for me, also mak ethe UI more graphical and lean to a elegant, professional imaging software."; feedback "The icon-only buttons should be in square shape." and "Can reduce the UI component size a little bit since the UI using win32UI can zoom in/zoom out"; "any idea to polish it more? according to professional software" then "let propose them on mockup"; "Compare mockup with photoshop, affinity and 5 more"; sequencing answer "One combined spec". Mockups: https://claude.ai/artifact/9uAudgBTMqT2XcHtVawGzr (local copy `.superpowers/handoff/editor-canvas/project/`).
**Covers:** docs/superpowers/specs/2026-10-14-editor-redesign-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | mak ethe UI more graphical and lean to a elegant, professional imaging software (base direction: boards Main, Develop, Adjust, Kit) | docs/superpowers/plans/2026-10-15-editor-redesign.md | spec 12 row 1: final capture review finds each board's intent on screen | planned | - |
| 2 | The icon-only buttons should be in square shape. | docs/superpowers/plans/2026-10-15-editor-redesign.md | square-button surface test | planned | - |
| 3 | reduce the UI component size a little bit since the UI using win32UI can zoom in/zoom out | docs/superpowers/plans/2026-10-15-editor-redesign.md | EditorMetrics values (spec 4.2) and EditorMetricsUsageTests | planned | - |
| 4 | Board Main: grouped tool rail with flyout corner marks, foreground and background chips at its foot | docs/superpowers/plans/2026-10-15-editor-redesign.md | rail tests (spec 10) | planned | - |
| 5 | Board Main and Kit: scrub fields (value shown as a fill) in option strips and panels | docs/superpowers/plans/2026-10-15-editor-redesign.md | ScrubField tests; the strip uses scrub fields | planned | - |
| 6 | Board Main: histogram panel at the top of the panel column with an info row | docs/superpowers/plans/2026-10-15-editor-redesign.md | frame analysis and histogram panel tests | planned | - |
| 7 | Board Main: layer rows with larger thumbnails, mask thumbnails, clip arrows and a blend and opacity line | docs/superpowers/plans/2026-10-15-editor-redesign.md | layer row tests | planned | - |
| 8 | Board Main and Kit: panel headers in small capitals, tabbed groups, collapsed panels that show a summary | docs/superpowers/plans/2026-10-15-editor-redesign.md | collapsible summary tests; panel group tests | planned | - |
| 9 | Board Main: zoom capsule floating on the canvas | docs/superpowers/plans/2026-10-15-editor-redesign.md | capsule in the overlay layer, square buttons | planned | - |
| 10 | Board Adjust: adjustments as an icon tile grid; Curves drawn over the layer histogram with channel buttons | docs/superpowers/plans/2026-10-15-editor-redesign.md | tile and Curves channel tests | planned | - |
| 11 | Board Develop: gradient slider tracks, presets as thumbnails, a power switch per section, before and after split, reduced rail | docs/superpowers/plans/2026-10-15-editor-redesign.md | section disable, thumbnail render, Develop visuals and compare tests | planned | - |
| 12 | Idea 1, board Neutral: neutral grey chrome option and canvas surround colour menu | docs/superpowers/plans/2026-10-15-editor-redesign.md | surround menu and checker tests; capture under a non-Neutral palette reads correctly | planned | - |
| 13 | Idea 2, board Hud: on-canvas readouts for brush size, selection size and transform | docs/superpowers/plans/2026-10-15-editor-redesign.md | readout tests | planned | - |
| 14 | Idea 3, board Hud: status hints that follow the held modifier keys | docs/superpowers/plans/2026-10-15-editor-redesign.md | hint tests | planned | - |
| 15 | Idea 4, board Clipping: Alt clipping map, J overlay, clipped percentages on the histogram | docs/superpowers/plans/2026-10-15-editor-redesign.md | clipping core and display tests | planned | - |
| 16 | Idea 5, board Compact: rich tooltips with shortcut chip and a small drawing | docs/superpowers/plans/2026-10-15-editor-redesign.md | RichTooltip tests; rich tooltips on rail and footers | planned | - |
| 17 | Idea 6, board Compact: panel column collapsed to icons; Tab hides panels; F cycles screen modes | docs/superpowers/plans/2026-10-15-editor-redesign.md | icon strip and screen mode tests | planned | - |
| 18 | Idea 7, board Compact: long operations in the background with a canvas progress line and Cancel in the status bar | docs/superpowers/plans/2026-10-15-editor-redesign.md | progress drawing tests | planned | - |
| 19 | Idea 8, board Details: quiet motion with reduced-motion support | docs/superpowers/plans/2026-10-15-editor-redesign.md | motion tokens used; zero under reduced motion | planned | - |
| 20 | Idea 9, board Details: pixel grid above 800% and a checkerboard that follows the theme | docs/superpowers/plans/2026-10-15-editor-redesign.md | checker and pixel grid tests | planned | - |
| 21 | Idea 10, board Details: drag feedback in Layers and small, medium and large thumbnail sizes | docs/superpowers/plans/2026-10-15-editor-redesign.md | thumbnail size and drag feedback tests | planned | - |
| 22 | Idea 11, board Details: brush picker at the cursor on right-click | docs/superpowers/plans/2026-10-15-editor-redesign.md | right-button and picker tests | planned | - |
| 23 | Idea 12, board Details: imaging glyphs on the 1.5 px grid and keyboard-only focus rings | docs/superpowers/plans/2026-10-15-editor-redesign.md | glyphs present; focus ring on new controls | planned | - |
| 24 | Board Context: context bar beside the selection | docs/superpowers/plans/2026-10-15-editor-redesign.md | context bar tests | planned | - |
| 25 | Board Context: saved panel layouts | docs/superpowers/plans/2026-10-15-editor-redesign.md | layout tests | planned | - |
| 26 | Board Search: adjustment presets with previews | docs/superpowers/plans/2026-10-15-editor-redesign.md | preset tests | planned | - |
| 27 | Board Search: command search | docs/superpowers/plans/2026-10-15-editor-redesign.md | command search tests | planned | - |
