# Darkraise.Text.Fonts

Reads font files: what a font is called, its style, its metrics, its character maps, its glyph outlines and its tables.
It needs only .NET and `Darkraise.IO`, runs on every platform and works with NativeAOT.

```csharp
FontFile font = FontFile.Load(File.ReadAllBytes(path));
FontFace face = font.Faces[0];
string title = $"{face.Names.Family} {face.Names.Subfamily}, weight {face.Style.WeightClass}";

FontInstance instance = face.DefaultInstance;
float em = face.UnitsPerEm;
FontMetrics metrics = instance.Metrics;
float lineHeight = (metrics.Ascender - metrics.Descender + metrics.LineGap) / em;

float width = 0;
var outline = new SvgPath();
if (face.CharacterMap is { } map && map.TryGetGlyph('A', out ushort glyph))
{
    width = instance.GetAdvanceWidth(glyph) / em;
    instance.GetOutline(glyph, outline);
}
```

`SvgPath` is a sink of your own, such as the one under Outlines.

## What it reads

- TrueType and OpenType fonts (`glyf`, `CFF ` and `CFF2` outlines) and their collections (`.ttc`, `.otc`). A font
  without one of those outline tables, such as a bitmap-only one, loads as `FontFormat.NoOutlines`: its glyphs have
  their metrics, and `GetOutline` returns null for each. A font without `hhea` or `hmtx` loads too, with a warning
  naming the missing table: its advances and left side bearings are 0 (shaping gives such a font HarfBuzz's default
  advance of half an em).
- `cmap`, `head`, `maxp`, `hhea`, `hmtx`, `loca`, `glyf`, `OS/2`, `post`, `name`, `vhea`, `vmtx` and `VORG`, and of a
  variable font `fvar`, `avar`, `gvar`, `HVAR`, `VVAR` and `MVAR`; for hinting `cvt `,
  `cvar`, `fpgm`, `prep` and `gasp`. Every other table is handed out as bytes by `FontFace.TryGetTable`.
- Colour glyphs (`COLR`, `CPAL`) and bitmap strikes (`sbix`, `CBLC` with `CBDT`, `EBLC` with `EBDT`), which
  `Darkraise.Graphics.Text.GlyphPainter` draws; they are not in the public API. A damaged one of these tables is left out with
  a warning.
- CFF fonts that stand alone, as PDF embeds them in a `FontFile3` stream, when asked for:
  `new FontLoadOptions { Format = FontFormat.Cff }`. Nothing in their first bytes tells them apart safely. Their names,
  style and metrics come from the CFF dictionaries, and what those do not say, such as the cap height, is null.
- Type1 fonts: PFA, PFB and the streams PDF embeds in `FontFile`, whose `Length1` and `Length2` are not needed. Their
  names, style and metrics come from the font's dictionary too. Multiple Master and CID-keyed Type1 fonts are refused with
  `UnsupportedFormatException`.
- WOFF fonts, recognized by their first bytes. Loading unpacks every table, so the face is the one of the font that was
  packed and `TryGetTable` gives its bytes. The metadata and private blocks are not read.
- WOFF2 fonts and collections. The outlines and advances of a TrueType font are packed in a form of their own and are
  rebuilt, so its `glyf` and `loca` tables may differ in their bytes from those of the font that was packed, but not in what
  they say; `head` holds the checksum of the rebuilt font. The faces of a collection share the tables they both name.

## Characters and glyph names

- `FontFace.CharacterMap` is the map for Unicode text, or null when the font has none; `CharacterMaps` holds every map,
  of formats 0, 2, 4, 6, 8, 10, 12, 13 and 14, with its platform and encoding. A symbol font has only the map for
  platform 3, encoding 0, whose codes usually start at 0xF000.
- `CharacterMap.TryGetGlyph` finds one code's glyph and `EnumerateMappings` lists all of them, each code once in
  ascending order. A code that maps to glyph 0, or to a glyph the font does not have, is not mapped.
- The format 14 map answers variation sequences: `TryGetGlyph(codePoint, variationSelector, out glyph)`.
- A Type1 font has no map of its own. It gets one made from its glyph names through the Adobe Glyph List, for platform 0,
  encoding 4, with the first glyph where two names stand for the same character.
- `FontFace.GetGlyphName` reads the names CFF and Type1 fonts give their glyphs and those of `post` versions 1, 2 and
  2.5. Many fonts carry none, and a CID-keyed CFF font, the kind most Chinese, Japanese and Korean fonts are, only
  numbers its glyphs; the answer is then null.

## Outlines

A sink takes the outline as it is drawn. This one writes the path data of an SVG, whose y axis points down:

```csharp
internal sealed class SvgPath : IGlyphOutlineSink
{
    private readonly StringBuilder _path = new();

    public void MoveTo(float x, float y) => Add($"M{x} {-y}");

    public void LineTo(float x, float y) => Add($"L{x} {-y}");

    public void QuadraticTo(float controlX, float controlY, float x, float y) => Add($"Q{controlX} {-controlY} {x} {-y}");

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        Add($"C{control1X} {-control1Y} {control2X} {-control2Y} {x} {-y}");

    public void Close() => _path.Append('Z');

    public override string ToString() => _path.ToString();

    private void Add(FormattableString step) => _path.Append(step.ToString(CultureInfo.InvariantCulture));
}
```

- `FontInstance.GetOutline` sends a glyph to an `IGlyphOutlineSink` as lines and curves, in font units with y pointing up,
  and returns the box around the points it sent. TrueType outlines stay quadratic and PostScript ones cubic. A glyph with
  nothing to draw, such as a space, sends nothing and gives null.
- The outline is not hinted, and the glyph's origin is at x = 0: in a TrueType font, a glyph whose declared side bearing
  differs from its left edge is moved to match it.
- `GetVerticalOrigin` answers from `VORG`, and for a font without one from `vmtx` and the glyph's top edge.

## Hinting

```csharp
HintedFont? hinted = font.Hint(13);
FontBounds? box = hinted?.GetOutline(glyphId, sink);
```

- `FontInstance.Hint` runs a TrueType font's own programs (`fpgm`, `prep` and those of its glyphs) for one size in pixels.
  `HintedFont.GetOutline` then sends outlines in pixels, whose bars lie on whole rows. Draw them on a whole-pixel baseline.
- The points are those of FreeType 2.15.0 for smooth text (`FT_LOAD_TARGET_NORMAL`, interpreter 40): glyphs move up and down
  only, so their widths stay, but for fonts that ask to be moved across too. At a location of a variable font a point may
  differ by a 64th of a pixel. Reference: `graphics/hinting`, `tools/graphics/hinting_reference.py`.
- It gives null when there is nothing to hint by: PostScript outlines, whose hints are read past, damaged programs, or programs
  that switch themselves off at that size. A wrong program of one glyph ends there and the glyph is still drawn.
- `HintedFont.Size` is the size really used: many fonts ask for whole pixels. `GlyphPainter` keeps the text as wide as asked for.
- A component whose offset is scaled with it is placed by its matrix, as in the plain outline; FreeType takes the lengths of the
  matrix's rows, which differs for a mirrored part.
- A program's steps count as glyph work, so `FontLimits` bounds what a hostile font may take.
- A `HintedFont` serves one thread at a time. Glyphs without programs of their own are not hinted automatically.

## Variable fonts

```csharp
string[] axes =
[
    .. face.Axes.Select(axis => $"{axis.Tag} from {axis.Minimum} to {axis.Maximum}, usually {axis.Default}"),
];
FontInstance semiBold = face.CreateInstance(new FontVariation("wght", 650), new FontVariation("wdth", 85));
FontInstance named = face.CreateInstance([.. face.NamedInstances[0].Variations]);
```

- `FontFace.DefaultInstance` is the face as it is designed. `CreateInstance` gives it at another location; its metrics and
  outlines are asked for in the same way. A value outside its axis's range is brought into it, an axis that is not set stays
  at its default, and one the face does not have is passed over, so one list of settings can serve several fonts.
- Creating an instance is cheap: it works out how far the font's adjustments apply at the location, and each glyph is varied
  when it is asked for. Nothing is rounded, so advances and coordinates have fractions.
- Outlines vary through `gvar` in a TrueType font and through the variation store of the `CFF2` table in an OpenType one. A
  `CFF ` table holds outlines that do not vary.
- Advances come from `HVAR` and `VVAR`, and without them from the glyph's variations in `gvar`; a CFF2 font without those
  tables keeps its default advances. Few fonts state how their side bearings vary; the glyph is then outlined to measure
  them, control points included.
- `MVAR` changes the values of `OS/2` and `post`. Line heights taken from `hhea` stay, because OpenType gives them no tag.
- An `avar` table of version 2 is applied as far as version 1 goes, with a warning: the part in which axes move each other is
  left out.

## Subsets

`FontSubsetter.Create(font, glyphs)` (`Darkraise.Text.Fonts.Subsetting`) makes a font of the glyphs a document uses, to be
embedded in a PDF file:

```csharp
FontSubset subset = FontSubsetter.Create(instance, [36, 37, 38]);
subset.TryGetGlyph(37, out ushort id);          // 2: glyph 0 comes first, then the glyphs in the order asked
byte[] file = subset.Data.ToArray();            // subset.Format says how PDF embeds it
```

- A TrueType font stays one: its glyphs, their parts and its instructions are copied, and of its strings those of the makers
  and the licence. A variable one away from its default is written from its outlines, at whole units and without instructions.
- Every other font becomes a CFF font without a font file around it, whose CIDs are its new glyph ids. The programs of a CFF
  font are copied with their hints and with the subroutines put in. CFF2 and Type1 fonts, and a CFF font whose programs
  calculate, are written from their outlines, exactly but without hints.
- A subset has no characters, so it is not a font to install or to serve to a browser. A PDF file needs its own map from
  glyphs to text, and the widths, which `GetAdvanceWidth` gives.
- The font's licence decides whether it may be embedded; nothing here checks it.

The port follows typst's `subsetter`. That turns CFF2 into TrueType, whose curves only come close, wraps CFF fonts in a font
file, and refuses programs that calculate or build an accented letter from two others.

## Loading

- `FontFile.Load` copies the bytes it is given; `FontFile.ReadAsync` reads a stream to its end into a buffer of its
  own. A loaded font never changes, so any number of threads may use it, and nothing needs disposing.
- `FontFile.ReadInfoAsync` is for listing many fonts: it reads each face's format, names, style and variation axes and
  fetches only the table directory and the tables those come from. A WOFF2 font is one compressed stream, which is unpacked
  up to the last of those tables.
- Every value is in font units; divide by `UnitsPerEm` for ems.

## Damaged and hostile fonts

- A WOFF or WOFF2 font is refused as a whole when its tables do not unpack to the length they declare, or when its blocks
  leave gaps, overlap or disagree with its header, which the formats ask of every reader. So is a WOFF2 font with one
  transformed glyph that cannot be rebuilt.
- A font whose structure is damaged (its directory, `head`, `maxp`, a present `hhea` or `hmtx`, a TrueType font's
  `loca`, the dictionaries and lists of a CFF, CFF2 or Type1 font) fails with `MalformedFileException`. A damaged table the font can
  do without (`cmap`, `name`, `OS/2`, `post`, `vmtx`, `VORG`, the variation tables) is left out, and `FontFace.Warnings`
  names it. Of a `cmap` with a damaged subtable the others stay, and of a `post` with damaged glyph names the rest stays.
- `FontLoadOptions.Limits` caps the file size, the unpacked bytes, the tables per face and the faces per collection; a
  font past a cap fails with `ImageLimitExceededException` before memory is allocated for it. It also caps how deep
  the components and subroutines of a glyph and the procedures of a Type1 font nest, the points of a glyph and the
  steps one outline may take.
- After a load, only three members throw because of what the font holds, since glyphs are read when asked for:
  `GetOutline`, `GetVerticalOrigin` in a font without `VORG`, and `GetLeftSideBearing` in a CFF font that stands alone. Away
  from a variable font's default, every member that takes a glyph can: what `HVAR` and `VVAR` do not say is read from it.
  They throw `MalformedFileException` for a damaged glyph and `ImageLimitExceededException` for one past a cap. Such a
  glyph sends nothing, and the font's other glyphs still work.
- The advances of a font that stands alone are read with the font, and so are a Type1 font's side bearings. A damaged
  glyph of a CFF font has its dictionary's default advance, and one of a Type1 font 0 for both.

## Checked against

Every value and outline is compared with fontTools' reading of the same font, and PostScript outlines with FreeType's too
(`tests/assets/verification/conformance/README.md`, section Fonts corpus). Damaged input is fuzzed as `font-sfnt`,
`font-woff2`, `font-charstrings` and `font-subset` (`tests/assets/verification/fuzz/README.md`).
