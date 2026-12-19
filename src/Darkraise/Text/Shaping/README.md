# Text shaping

`Darkraise.Text.Shaping` turns runs of text into positioned glyphs of one font, as HarfBuzz 11.4.5 does, and is
ported from it (THIRD-PARTY-NOTICES.md, "HarfBuzz shaping engine"). It references only the BCL, `Darkraise.IO`,
`Darkraise.Text.Unicode`, `Darkraise.Text.Fonts` and the file-format failures (`ShapingLayeringTests`).

```csharp
FontFace face = FontFile.Load(File.ReadAllBytes(path)).Faces[0];
ShapingFont font = ShapingFont.Create(face.DefaultInstance);
GlyphRun run = TextShaper.Shape(font, "office", 0, 6, new ShapingOptions { Features = [FontFeature.Parse("liga=0")] });
var glyphs = new List<string>();
foreach (ShapedGlyph glyph in run.Glyphs.Span)
    glyphs.Add($"{glyph.GlyphId} at {glyph.Cluster}: +{glyph.XAdvance}");
```

- `ShapingFont.Create` reads and checks `GDEF`, `GSUB` and `GPOS` once; a damaged table is left out with a
  `ShapingWarning`. The font is then immutable and thread-safe; it caches up to 32 plans (script, language,
  direction and features).
- `TextShaper.Shape` shapes `text[start..start+length]` with the rest of the text as context. Clusters are UTF-16
  indices into the text; positions are font units, y up. Script, direction and language default to what the text
  gives (`ShapingOptions`).
- `ShapingLimits` holds HarfBuzz's caps; a call past one fails with `ImageLimitExceededException` and returns no
  partial run.

What the module does so far: the buffer, Unicode properties and clusters, the cmap HarfBuzz picks (symbol, Mac and
Arabic private-use maps included), variation selectors, normalization, mirroring, default ignorables, the plan (tags,
feature selection, the shaper choice), advances, every `GSUB` and `GPOS` lookup type with `GDEF`'s classes and mark
filtering sets, zero-width marks, `FeatureVariations` and `GDEF`'s VariationIndex deltas at the instance's location,
the legacy `kern` table (formats 0, 2 and 3; state machines and cross-stream subtables are skipped with a warning),
HarfBuzz's fallback mark positioning and space widths, and vertical advances and origins. Metric reads are budgeted
per call by `ShapingLimits.MaxMetricWork`. Every shaper of HarfBuzz's OpenType shaping is ported: the default one; the
Arabic family (Arabic, Syriac, Mongolian, N'Ko and the other joining scripts: joining forms, `stch` stretching, the
reordering of modifier combining marks, and for an Arabic font without its own forms the presentation-form fallback,
whose lookups are synthesized as `GSUB` tables from the font's cmap; HarfBuzz's Windows-only Windows-1256 lookups are
not); Hebrew (the presentation forms with points for fonts without `GPOS` marks, the meteg reordering); Indic (nine
scripts), Khmer and Myanmar (with Zawgyi), through their syllable machines, reordering and dotted circles; the
Universal Shaping Engine for the other complex scripts, with Arabic joining for its joining scripts; Thai and Lao
(SARA AM decomposition, and for a Thai font without Thai `GSUB` the PUA fallback); and Hangul (jamo composition and
decomposition by what the font holds, tone marks). HarfBuzz's Uniscribe-bug-compatible Indic mode (`HB_OPTIONS`, off
by default) is not ported.

## Lines

Lines are written for this module, not ported. `FontFallback` gives each extended grapheme cluster the first font that
maps all of it, else the first that maps its base, else the first font (default ignorables need no glyph; U+FE0F
prefers a colour font, U+FE0E a plain one). `TextBlock.Create` itemizes a text by bidi paragraph, level, script,
`TextStyleRun` and fallback font and shapes each item with its paragraph as context, all items under one budget of
`ShapingLimits` counted over the whole text; `BreakLines` breaks at UAX #14's opportunities into `TextLine`s of
`LineRun`s in visual order, slicing an item's glyphs where the cut is safe and reshaping only a piece cut at an
`UnsafeToBreak` glyph; `LineOverflow` says what a segment wider than the line does.

```csharp
var fonts = new FontFallback([font]);
string text = "Shaping turns text into glyphs, and a block breaks them into lines.";
TextBlock block = TextBlock.Create(text, [new TextStyleRun(0, text.Length, fonts, 16, [], null)], BidiDirection.Auto);
var lines = new List<string>();
foreach (TextLine line in block.BreakLines(width: 160))
    lines.Add($"{text.Substring(line.Start, line.Length)} ({line.Width:F1} wide)");
```

The size is that of an em, in the units the width is given in, so the lines above are at most 160 units, ten ems,
wide.

Fidelity is checked against HarfBuzz's own shaping tests (`ShapingConformanceTests`, conformance/shaping and
shaping-nightly).
