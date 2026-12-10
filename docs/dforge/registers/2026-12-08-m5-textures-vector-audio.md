# M5 textures, vector and audio — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-12-08-asset-viewer-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | DDS textures | DDS textures | R45, R46 | verify | design in chat 2026-12-10 (session 30), covered by the programme spec; framework 35170eefa (DdsCodec), 0d59fda43 (conformance dds and dds-rounding, Pillow 12.1.1); 8c0a57729 hand tests (DdsCodecTests, 71), e500b357a fuzz target dds-decode (seeds, corpus, dictionary; no campaign), 75f3b9f80 AOT checks, 458dda449 docs; app 9f06763 (texture row, facts, sub-image export, boards dds-*), proof docs/dforge/ui-ux/proofs/2026-12-10-dds-textures.md (UI proof: pending, judge at M8) |
| 2 | SVG preview | SVG preview | R47, R48 | verify | design in chat 2026-12-10 (session 33), covered by the programme spec; framework 5d6224244..e19ae55f7 (Darkraise.Imaging.Svg seam, SvgPreviewProvider, ImageExport svg, Direct2DSvgRasterizer, ImageInspector detail, demo, README); app 43ce547 (SvgInspection), 33efe76 (inspector wiring, facts, samples vector/, boards svg-*), 8f526eb (capture step facts=end); proof docs/dforge/ui-ux/proofs/2026-12-10-svg-preview.md (UI proof: pending, judge at M8); open: (165) no SvgDocument fuzz target, (166) zoom past a 4,096-pixel detail scales it, (167) em/% root sizes use the viewBox, (168) at 800x600 the facts' value column breaks a long word inside it, (169) a pane resize at the same scale outside the fit raises no ViewChanged, so the detail waits for the next view change |
| 3 | Audio decoding | Audio decoding | R49 | doing | design in chat 2026-12-10 (session 35), covered by the programme spec; owner: floor 0 refused, chained Ogg decodes its first stream, RIFX and RF64 refused |
| 4 | Audio playback and waveform | Audio playback and waveform | R50, R51 | open | - |
