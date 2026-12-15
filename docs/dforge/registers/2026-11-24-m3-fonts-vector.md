# M3 fonts-vector — epics

**Source:** roadmap
**Covers:** docs/dforge/specs/2026-11-24-portable-media-stack-design.md

| # | Item | Assigned | Acceptance | State | Note |
|---|---|---|---|---|---|
| 1 | Font parsing | docs/dforge/specs/2026-12-15-font-parsing-design.md | R35 | open | spec approved by the owner 2026-12-15 (avar 2 deferred, plain Type1 only, no benchmark rows); built on feat/font-parsing |
| 2 | Glyph rasterization | Glyph rasterization | R36 | open | its spec rules on `EBDT`/`EBLC` monochrome bitmaps, which R36's text does not name (font parsing spec, out of scope); font parsing hands out `cvar`, `fpgm`, `prep`, `cvt `, `gasp` and colour tables as bytes |
| 3 | Shaping and layout | Shaping and layout | R37 | open | its spec rules on `kern` and the AAT tables (`morx`, `kerx`, `trak`), which R37's text does not name (font parsing spec, out of scope) |
| 4 | Portable text backend and subsetting | Portable text backend and subsetting | R38, R39 | open | - |
| 5 | Vector canvas | Vector canvas | R40 | open | - |
| 6 | SVG renderer | SVG renderer | R41 | open | - |
| 7 | darkcloud sketches and SVG thumbnails | darkcloud sketches and SVG thumbnails | R52 | open | - |
