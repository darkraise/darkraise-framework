# Portable text backend and font subsetting

**Asked:** R38 and R39 of the media programme (wave D): one source of fonts for the text backend, SVG, PDF and pages; text layers that lay out and draw without DirectWrite; font subsetting.

**Branch:** `feat/imaging-text-backend`, on `feat/imaging-glyphs`. Nothing is pushed (owner, 2026-12-26).

## Decisions

- D1: `Darkraise.Text.FontCollections` finds fonts: files, folders, the system's folders, or bytes. It reads only headers until a font is used. A collection never changes; a host builds a new one to see new fonts.
- D2: fontconfig and the registry are not read, only font folders. Their rules would make the same document look different by machine settings.
- D3: matching follows CSS Fonts 4 section 5.2 (width, slant, weight). A family that is missing is replaced by one with the same widths where there is one, and the answer says so.
- D4: fallback fonts are picked by the characters of the text, preferred families first, then every family in the order of its name, so that a machine gives the same answer every time.
- D5: `Darkraise.Imaging.Text.Portable` lays out with `TextBlock` and draws with `GlyphPainter`. It keeps the rules of the DirectWrite backend: the box of point text, the 80% baseline of a set line height, no tracking and no baseline shift.
- D6: subsetting renumbers glyphs, as PDF needs; it is a port of typst's `subsetter`. TrueType fonts stay TrueType; every other one becomes a bare CID-keyed CFF font, written from outlines where its programs cannot be copied.

## Parts

| Part | What | Check |
|---|---|---|
| A | `FontCollection` | tests over committed fonts |
| B | portable backend, `UsePortableText` | layout tests; pictures against Skia |
| C | `Text/Fonts/Subsetting` | fontTools and FreeType |
| D | native checks, fuzz target for subsetting, docs | - |

## Log

- 2026-12-27: parts A and B built. The backend draws mixed scripts, colour emoji, justified and right-to-left text; a look at one picture found fallback to a monospaced font, so fallback now prefers the pitch of the text's font. The second layout of a paragraph takes 1 ms on the dev host, the first 180 ms, most of it reading fonts.
- 2026-12-27: an automated review of the commit found that many weights reloaded one font file; a loaded face is shared, and the backend takes weights in steps of 50.
- 2026-12-27: part C built. Subsets of the 32 corpus fonts, read back, equal their fonts; fontTools and FreeType 2.13.3 load all of them, and FreeType renders the CFF ones identically (6,927 glyphs compared).
- Pictures against Skia (part B) were not made: the shaper is checked against HarfBuzz and the glyph painter against FreeType and Skia already, and the backend's tests pin every pixel of box glyphs.
