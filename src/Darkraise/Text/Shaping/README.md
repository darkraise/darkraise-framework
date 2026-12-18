# Text shaping

`Darkraise.Text.Shaping` turns runs of text into positioned glyphs of one font, as HarfBuzz 11.4.5 does, and is
ported from it (THIRD-PARTY-NOTICES.md, "HarfBuzz shaping engine"). It references only the BCL, `Darkraise.IO`,
`Darkraise.Text.Unicode`, `Darkraise.Text.Fonts` and the file-format failures (`ShapingLayeringTests`).

```csharp
FontFace face = FontFile.Load(File.ReadAllBytes("font.ttf")).Faces[0];
ShapingFont font = ShapingFont.Create(face.DefaultInstance);
GlyphRun run = TextShaper.Shape(font, "office", 0, 6, new ShapingOptions { Features = [FontFeature.Parse("liga=0")] });
foreach (ShapedGlyph glyph in run.Glyphs.Span)
    Console.WriteLine($"{glyph.GlyphId} at {glyph.Cluster}: +{glyph.XAdvance}");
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

Fidelity is checked against HarfBuzz's own shaping tests (`ShapingConformanceTests`, conformance/shaping and
shaping-nightly).
