# Darkraise.Text.Fonts

Reads font files: what a font is called, its style, its metrics and its tables. It needs only .NET and `Darkraise.IO`,
runs on every platform and works with NativeAOT.

```csharp
FontFile font = FontFile.Load(File.ReadAllBytes("NotoSans-Regular.ttf"));
FontFace face = font.Faces[0];
Console.WriteLine($"{face.Names.Family} {face.Names.Subfamily}, weight {face.Style.WeightClass}");

FontInstance instance = face.DefaultInstance;
float em = face.UnitsPerEm;
Console.WriteLine($"line height {(instance.Metrics.Ascender - instance.Metrics.Descender + instance.Metrics.LineGap) / em} em");
Console.WriteLine($"glyph 3 advances {instance.GetAdvanceWidth(3) / em} em");
```

## What it reads

- TrueType and OpenType fonts (`glyf`, `CFF ` and `CFF2` outlines) and their collections (`.ttc`, `.otc`). A font
  without one of those outline tables, such as a bitmap-only one, is refused with `UnsupportedFormatException`.
- `head`, `maxp`, `hhea`, `hmtx`, `OS/2`, `post`'s header, `name`, `vhea`, `vmtx` and `VORG`. Every other table is
  handed out as bytes by `FontFace.TryGetTable`.

Not yet: character maps, glyph names, outlines, variations, Type1 and WOFF.

## Loading

- `FontFile.Load` copies the bytes it is given; `FontFile.ReadAsync` reads a stream to its end into a buffer of its
  own. A loaded font never changes, so any number of threads may use it, and nothing needs disposing.
- `FontFile.ReadInfoAsync` is for listing many fonts: it reads each face's format, names and style and fetches only the
  table directory and the tables those come from.
- Every value is in font units; divide by `UnitsPerEm` for ems.

## Damaged and hostile fonts

- A font whose structure is damaged (its directory, `head`, `maxp`, `hhea` or `hmtx`) fails with
  `MalformedFileException`. A damaged table the font can do without (`name`, `OS/2`, `post`, `vmtx`, `VORG`) is left
  out, and `FontFace.Warnings` names it.
- `FontLoadOptions.Limits` caps the file size, the unpacked bytes, the tables per face and the faces per collection; a
  font past a cap fails with `ImageLimitExceededException` before memory is allocated for it.
- After a load, no member of a face throws because of what the font holds.
