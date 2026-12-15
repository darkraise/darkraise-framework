# Darkraise.Text.Fonts

Reads font files: what a font is called, its style, its metrics, its character maps, its glyph outlines and its tables.
It needs only .NET and `Darkraise.IO`, runs on every platform and works with NativeAOT.

```csharp
FontFile font = FontFile.Load(File.ReadAllBytes("NotoSans-Regular.ttf"));
FontFace face = font.Faces[0];
Console.WriteLine($"{face.Names.Family} {face.Names.Subfamily}, weight {face.Style.WeightClass}");

FontInstance instance = face.DefaultInstance;
float em = face.UnitsPerEm;
Console.WriteLine($"line height {(instance.Metrics.Ascender - instance.Metrics.Descender + instance.Metrics.LineGap) / em} em");
if (face.CharacterMap is { } map && map.TryGetGlyph('A', out ushort glyph))
{
    Console.WriteLine($"A is glyph {glyph} ({face.GetGlyphName(glyph)}), {instance.GetAdvanceWidth(glyph) / em} em wide");
}
```

## What it reads

- TrueType and OpenType fonts (`glyf`, `CFF ` and `CFF2` outlines) and their collections (`.ttc`, `.otc`). A font
  without one of those outline tables, such as a bitmap-only one, is refused with `UnsupportedFormatException`.
- `cmap`, `head`, `maxp`, `hhea`, `hmtx`, `loca`, `glyf`, `OS/2`, `post`, `name`, `vhea`, `vmtx` and `VORG`. Every other
  table is handed out as bytes by `FontFace.TryGetTable`.

- CFF fonts that stand alone, as PDF embeds them in a `FontFile3` stream, when asked for:
  `new FontLoadOptions { Format = FontFormat.Cff }`. Nothing in their first bytes tells them apart safely. Their names,
  style and metrics come from the CFF dictionaries, and what those do not say, such as the cap height, is null.

- Type1 fonts: PFA, PFB and the streams PDF embeds in `FontFile`, whose `Length1` and `Length2` are not needed. Their
  names, style and metrics come from the font's dictionary too. Multiple Master and CID-keyed Type1 fonts are refused with
  `UnsupportedFormatException`.

Not yet: the outlines of CFF2 fonts (`GetOutline` throws `UnsupportedFormatException` for them), variations and WOFF.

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

- `FontInstance.GetOutline` sends a glyph to an `IGlyphOutlineSink` as lines and curves, in font units with y pointing up,
  and returns the box around the points it sent. TrueType outlines stay quadratic and PostScript ones cubic. A glyph with
  nothing to draw, such as a space, sends nothing and gives null.
- The outline is not hinted, and the glyph's origin is at x = 0: in a TrueType font, a glyph whose declared side bearing
  differs from its left edge is moved to match it. The TrueType hinting programs are in the `fpgm`, `prep` and `glyf`
  tables; PostScript hints are read past.
- `GetVerticalOrigin` answers from `VORG`, and for a font without one from `vmtx` and the glyph's top edge.

## Loading

- `FontFile.Load` copies the bytes it is given; `FontFile.ReadAsync` reads a stream to its end into a buffer of its
  own. A loaded font never changes, so any number of threads may use it, and nothing needs disposing.
- `FontFile.ReadInfoAsync` is for listing many fonts: it reads each face's format, names and style and fetches only the
  table directory and the tables those come from.
- Every value is in font units; divide by `UnitsPerEm` for ems.

## Damaged and hostile fonts

- A font whose structure is damaged (its directory, `head`, `maxp`, `hhea`, `hmtx`, a TrueType font's `loca`, the
  dictionaries and lists of a CFF or Type1 font) fails with `MalformedFileException`. A damaged table the font can do without
  (`cmap`, `name`, `OS/2`, `post`, `vmtx`, `VORG`) is left out, and `FontFace.Warnings` names it. Of a `cmap` with a damaged subtable the others stay, and of a `post`
  with damaged glyph names the rest stays.
- `FontLoadOptions.Limits` caps the file size, the unpacked bytes, the tables per face and the faces per collection; a
  font past a cap fails with `ImageLimitExceededException` before memory is allocated for it. It also caps how deep
  the components and subroutines of a glyph and the procedures of a Type1 font nest, the points of a glyph and the
  steps one outline may take.
- After a load, only three members throw because of what the font holds, since glyphs are read when asked for:
  `GetOutline`, `GetVerticalOrigin` in a font without `VORG`, and `GetLeftSideBearing` in a CFF font that stands alone.
  They throw `MalformedFileException` for a damaged glyph and `ImageLimitExceededException` for one past a cap. Such a
  glyph sends nothing, and the font's other glyphs still work.
- The advances of a font that stands alone are read with the font, and so are a Type1 font's side bearings. A damaged
  glyph of a CFF font has its dictionary's default advance, and one of a Type1 font 0 for both.
