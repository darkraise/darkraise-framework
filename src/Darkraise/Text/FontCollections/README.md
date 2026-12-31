# Font collections

`Darkraise.Text.FontCollections` finds the font for a family and a style, and the fonts for the characters a text holds, on
any operating system and without its font service.

```csharp
FontCollection fonts = FontCollection.System;                       // the system's font folders, read once
FontCollection own = new FontCollectionBuilder()
    .AddFolder("assets/fonts")
    .AddFile("brand.woff2")
    .AddSystemFonts()
    .Build();

FontMatch? match = own.Match("Arial", new FontRequest(Weight: 700, IsItalic: true));
FontInstance font = match!.Load();                                  // a variable font set for the style
IReadOnlyList<FontMatch> needed = own.MatchText("Hello \u4F60\u597D", "Arial", language: "zh");
```

- **A collection never changes.** Build a new one to see fonts installed since. `FontCollection.System` is built when first
  used. Building reads each font's description only; `Load` reads the font.
- **Matching** follows CSS Fonts 4, section 5.2: width, then slant, then weight. Any name of a font finds it: its family, the
  name of one style ("Arial Black"), or its name in another language. A variable font's `wght`, `wdth`, `ital` and `slnt`
  axes are set, clamped to their ranges.
- **A missing family** gets a font of the same widths where there is one (Liberation Sans for Arial), else a common sans
  serif, else any font, and `FontMatch.IsSubstitute` is true. Only an empty collection gives null.
- **A missing style** is reported by `NeedsBold` and `NeedsSlant`; the caller makes it (`GlyphStyle` in
  `Darkraise.Graphics.Text` does).
- **Characters the font lacks** come from the families known for their script, then from every family by name, those of the
  same pitch first and bitmap-like fonts of last resort at the end, so one set of fonts always gives one answer. The language
  decides between Chinese, Japanese and Korean fonts. A variation selector for emoji asks for a colour font.
- **Damaged files** are left out and listed in `SkippedFiles`.
- **No settings are read**, neither fontconfig's nor the registry's: a document looks the same on two machines with the same
  fonts.
