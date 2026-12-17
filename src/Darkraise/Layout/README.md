# Layout

`Darkraise.Layout` lays out a document that `Darkraise.Css`'s `StyleEngine` styled, for the webview renderer
(`docs/dforge/plans/2026-12-17-webview.md`, D6 and D7). It references only the BCL, `Darkraise.Css`,
`Darkraise.Text.Html` and `Darkraise.Text.Fonts`. Lengths are CSS pixels in `float`, stored as Chrome stores them
(1/64 px, truncated).

## Text

The text seam (`Darkraise.Layout.Text`) is what layout asks of a text engine, at the level a shaper exports:

- `ITextMeasurer` resolves a `FontQuery` (families, size, weight, slant) to a `FontHandle`, gives its
  `FontLineMetrics`, and measures a run of text in one font as caret offsets. Layout measures each run of text in one
  style once and breaks lines on the offsets.
- `ILineBreaker` gives the break opportunities of a paragraph (`LineBreakKind`), before the CSS properties apply:
  layout applies `white-space`, `word-break`, `overflow-wrap` and `hyphens` itself, the same way for any breaker.
- `SimpleLineBreaker` breaks after spaces, hyphens, slashes and dashes, around ideographs and atomic inlines (U+FFFC),
  and after newlines; it is not UAX #14. `FontFileTextMeasurer` measures from one font face's advances with no
  shaping, exact for the box font the tests use.

```csharp
var measurer = new FontFileTextMeasurer(FontFile.Load(fontBytes).Faces[0]);
FontHandle font = measurer.ResolveFont(new FontQuery(["sans-serif"], 16));
float[] offsets = new float[6];
measurer.MeasureRun(font, "ab cd", offsets, out FontLineMetrics metrics);
var breaks = new LineBreakKind[5];
SimpleLineBreaker.Instance.FindBreaks("ab cd", breaks);
```

## Block and inline layout

Internal: `BoxTreeBuilder` makes the box tree (anonymous blocks around inline content among blocks, `display:
contents` and `none`, `::before` and `::after` with string content, a block inside an inline kept in its line);
`BlockLayout` lays out widths, heights, `aspect-ratio` and collapsing margins; `InlineContent` processes white space,
`text-transform`, letter and word spacing and break opportunities; `InlineLayout` breaks lines, places inline boxes,
inline blocks and text, aligns them (`vertical-align`, `text-align`, `text-indent`) and marks `text-overflow` and
`-webkit-line-clamp` ellipses; `DocumentLayout` answers each element's border box and line count. Rules taken from
Chrome: ascent and descent round to whole pixels and a normal line height is their sum; every text fragment is 1/64 px
wider than its glyphs, so two fragments that fill a line exactly do not fit; a break after spaces follows the
`white-space` of the character before them. The unit pages under `tests/assets/verification/webview/units/` hold
Chrome's boxes for these features.
