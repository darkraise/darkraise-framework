# Layout

`Darkraise.Layout` lays out a document that `Darkraise.Css`'s `StyleEngine` styled, for the webview renderer
(`docs/dforge/plans/2026-12-17-webview.md`, D6 and D7). It references only the BCL, `Darkraise.Css`,
`Darkraise.Text.Html` and `Darkraise.Text.Fonts`. Lengths are CSS pixels in `float`, stored as Chrome stores them
(1/64 px, truncated); those that follow from fonts and borders of whole device pixels, and the shares of flex items, table
columns and rows, are in units of 1/64 device pixel.

## Text

Each box knows its flow, and that of the container it is in (`LayoutBox.Flow`, `OuterFlow`): the root has that of the body,
unless the body has no box or one of them is a container. They are worked out (`BoxFlows`) only once a style runs from right to
left. X counts from the left all the same: each layout works from the start of its lines and turns a place round where it sets
X. The container's flow says which margin gives way, where floats of `inline-start`, static positions, columns, tracks and items
begin, and which of two insets wins; a box's own flow says so for what it holds and for `self-start` and `self-end`. `left` and
`right` stay what they are.

`InlineLevels.AreNeeded` decides whether a paragraph gets embedding levels (UAX #9). Without them a line is placed as it is read.
With them each run of one level is measured apart, lines are still broken in the order of the text, and `InlineBidi.cs` puts the
pieces of each line in order as it is placed: an inline box whose pieces end up apart has a fragment for each group of them.

A vertical box lays its content out in a frame of its own by the same code: the lines run along x and follow each other down,
with the sides of the styles exchanged to match (`ComputedStyle.In`, `FrameTop`). `LayoutBox.Style` and a box's own numbers are in
the frame of the container, and what it holds is in its own; where the two differ, `FlowCrossing` lays the box out. Then
`VerticalFlow` turns the finished tree to where it is on the page and gives every box the style of its element again, before the
positioned boxes, whose insets are of the page, are laid out. So everything after layout sees places on the page, and a line says
`IsVertical`. Flex boxes, grids, tables and form fields stay horizontal in vertical text and are reported, as is all of it
where `ITextMeasurer.ShapesVertically` is false; a cell, a caption or an item can be vertical. Its lines are as long as the
height it gets, which a cell has from its row: it is laid out again at that height, and `vertical-align` moves its content
across. Of two insets that cannot both hold the one wins at whose side the lines or the blocks of the containing block begin,
and percentages of an out-of-flow box's margins and paddings are of the length of those lines. More than eight changes of the writing mode inside each
other are laid out as if there were eight.

`InlineOrientations` says which letters of a vertical container stand upright: by `text-orientation`, and with `mixed` by UAX #50,
where quotation marks are upright as in Chrome, and so are brackets whose font has no form for vertical text. Such text always has
levels, all 0 where nothing runs from right to left, so that `InlineBidi.cs` cuts a line into fragments of one level and one
orientation. Upright runs are measured with `TextRunContext.Upright`, which gives vertical forms and the distances from letter to
letter down the page; an upright run that would go up the page is a fragment for each letter. The baseline of a line goes through
the middle of its letters (`FontInfo.Central`), with `text-orientation: sideways` at their foot, and pictures and boxes of another
writing mode stand on it with their middle. With a normal `line-height`, a text of another orientation than the line's counts by its own
baseline too, as in Chrome, and makes the line wider.

Vertical text is painted in groups that turn by 90 degrees (`TurnedText`, a `PushTransformItem` for each text box), in which a run,
its shadows, decorations and highlights are those of a horizontal line. A letter that stands upright is turned back by who draws
the run, whose `TextRunItem.Context` says so; boxes, borders and bullets are painted where they are on the page. `mixed` and
`upright` text has its underline at the left of the letters, in Japanese and Korean at their right, where the nearest `lang`
decides, and an overline then on the other side. How thick such a line is goes by the size of the letters beside it, and not by
that of the element that draws it, as on a horizontal one.

The text seam (`Darkraise.Layout.Text`) is what layout asks of a text engine, at the level a shaper exports:

- `ITextMeasurer` resolves a `FontQuery` (families, size, weight, slant) to a `FontHandle`, gives its
  `FontLineMetrics`, and measures a run of text in one font as caret offsets. Layout measures each run of text in one
  style once and breaks lines on the offsets. Its overloads with a `TextRunContext` set a run as in its paragraph: from right
  to left, and with the letters beside it that Arabic and the like join. By default they are the ones without, so a measurer
  that knows nothing of it keeps working. `RunPlaces` turns the places in such a run into x and back.
- `ILineBreaker` gives the break opportunities of a paragraph (`LineBreakKind`), before the CSS properties apply:
  layout applies `white-space`, `word-break`, `overflow-wrap` and `hyphens` itself, the same way for any breaker, and
  ends no line inside a character of several units (a letter with its marks, a surrogate pair, an emoji sequence).
- `SimpleLineBreaker` breaks after spaces, hyphens, dashes and newlines, around ideographs, emoji and atomic inlines
  (U+FFFC), and between two ASCII characters where Chrome does: after a question mark, after a hyphen but before a digit
  only behind a letter or digit (`2024-01-15`, not `a -5`), never after a slash. No break comes inside a flag or an emoji
  sequence. It is not UAX #14 and has no dictionary: Thai and Lao break at their spaces alone. `FontFileTextMeasurer`
  measures from one font face's advances with no shaping, exact for the box font the tests use.
- `IPageTextMeasurer` is a measurer that also knows the fonts of a page. Its handles for them are negative, and only layout
  sees them. It says which parts of a run are in which font (`PartsOf`), and after a font came which queries moved
  (`IsMoved`): `DocumentLayout` then lays out the boxes of those alone again. `ITextMeasurer.HasCharacter` and
  `ResolveInstalled` are what it asks of the host's measurer to go through a family list and for `local()`.

```csharp
var measurer = new FontFileTextMeasurer(FontFile.Read(fontBytes).Faces[0]);
FontHandle font = measurer.ResolveFont(new FontQuery(["sans-serif"], 16));
float[] offsets = new float[6];
measurer.MeasureRun(font, "ab cd", offsets, out FontLineMetrics metrics);
var breaks = new LineBreakKind[5];
SimpleLineBreaker.Instance.FindBreaks("ab cd", breaks);
```

## Block and inline layout

Internal: `BoxTreeBuilder` makes the box tree of `FlatTree`, with shadow trees and what their slots show (anonymous blocks around inline content among blocks, `display:
contents` and `none`, `::before` and `::after` with string content, a block inside an inline kept on a line of its
own, its margins collapsing as a block-level child's do); `BlockLayout` lays out widths, heights, `aspect-ratio` and
collapsing margins, and its `ContentWidth` resolves `min-content`, `max-content`, `fit-content` and `stretch` widths for flex
items, grid items and positioned boxes too (as a height they are the content height, on `min-height` and `max-height`
too; a replaced element or field takes its own width for each). An `aspect-ratio` gives an auto width from a
definite height, down to the min-content width, and turns min and max heights into limits of the width; `InlineContent` processes white space, `text-transform`, letter and word spacing and
break opportunities; `InlineLayout` breaks lines, places inline boxes, inline blocks and text, aligns them
(`vertical-align`, `text-align`, `text-indent`) and marks `text-overflow` and `-webkit-line-clamp` ellipses;
a box that `vertical-align` moves by its edges is as high as it is with all that is in it, as in Chrome;
`DocumentLayout` answers each element's border box and line count. Rules taken from Chrome: ascent, descent and line gap
round to whole device pixels and a normal line height is their sum; the width of a text fragment goes up to the next
1/64 px, a whole one too, and a line takes 1/64 px more than its room, so two fragments of whole pixels that fill it do not fit; an ideographic space at
the end of a line hangs; a break after a space follows the space's own `white-space`, and one behind
the last word of an inline box that does not wrap that of the box around it; a break fits when the closing edges of the
boxes that end behind it do, and a line keeps the boxes without content behind its break; a break that does not fit is
taken only where there is no other, and `overflow-wrap` breaks a word before that; the collapsible space at the end of the
content or in front of a forced break takes part in nothing; a text that starts a line counts in a `min-content` width as
wide as its widest word, with the closing edges behind it. Known differences: a soft hyphen in a word that `overflow-wrap`
breaks, a `<wbr>` in text that does not wrap, and a line of its own for the edges around a block inside an inline.
`text-transform: uppercase` and `lowercase` follow the nearest `lang` for Turkish, Azerbaijani, Lithuanian and Greek,
whose polytonic letters keep their accents; `capitalize` changes the first letter of each word, and a word is what
`WordScan` says, for a double click too (`in_progress`, `don't` and `3.14` are one, `foo-bar` two).
`font-variant-caps: small-caps` and `all-small-caps` measure and paint capitals of 0.7 of the size, rounded to whole device
pixels, as Chrome does where a font has none of its own (`SmallCaps`; the font's own are not used); the text keeps its
letters for selection, copying and search. The text of a field or select stays as it is, and a line under or over small
capitals is not broken around their ink.
The unit pages under `tests/assets/verification/webview/units/` hold Chrome's boxes for these features.

`text-wrap: balance` lays the lines up to the first forced break, at most six, in the narrowest width that takes no more
of them, found by halving as Chrome finds it; a line clamp, a line that overflows and one that ends within a word that is
too long for it leave the lines as they are. `text-wrap: pretty` looks at a last line that is one word under a third of the
width: the last four lines, of three at least, are broken again so that the squares of what they leave empty, the last one's
aside, add up to the least in no more lines. Chrome's own rule lets a few of such words stand, and it
holds beside floats too, where the lines stay here. `stable` wraps normally.

`::first-letter` is cut out of the first text of a block container (`FirstLetter`): the white space and punctuation before a
letter, the letter with its marks, and the punctuation right behind it, looked for through inline boxes, in-flow blocks,
`display: contents` and the text of `::before`, past floats and what is absolutely positioned, and never in a marker, a flex
or grid container or a table. The innermost block with a rule has it. It is an inline box, or a float, that no element owns, its
text box knows where in the node it starts (`LayoutBox.NodeStart`), and a change of the text before or behind it builds the
boxes of the block again. Unlike Chrome it is not looked for in a legend that stands behind other text, and `initial-letter` is
not known.

## Justified ideographs and ruby

`text-align: justify` spreads a line at its spaces and on both sides of its ideographs and kana, as Chrome does; Hangul keeps its
places. `Ideographs` finds the rooms, which full-width punctuation shares.

`display: ruby` and `ruby-text` put an annotation over its base, or under it by `ruby-position`, and on the right or the left of a
vertical line. `RubyPair` is a base with its annotation: where the annotation is wider, the base is spread (`ruby-align`), and the
annotation lies over the text beside it by up to half its own font size, but not over larger letters, another ruby, or the edges
of the line. `InlineRuby` places them: a base may break, and each line then takes of what is left of the annotation
as much as it has of what is left of the base, but at least up to the first place to break. A line grows
for its annotations only by what the line before it leaves free.

## Floats

`float` (`left`, `right`, `inline-start`, `inline-end`) and `clear` lay out as Chrome 150 does. A block formatting context
that has a float in it is laid out by `FloatLayout` and `InlineFloats` instead of the plain loops of `BlockLayout` and
`InlineLayout`, which all others keep (`LayoutBox.HoldsFloats`). It is walked once: `FloatSpace` holds the floats in the
context's coordinates and where the flow is, with the margins that still collapse there; floats and boxes whose place
depends on those margins wait for the first thing that ends them. Lines and the boxes that are formatting contexts of
their own (`overflow` other than `visible`, `flow-root`, flex, grid, tables, replaced elements) take the first place
with the width and the height they need; a float met within a line stands beside it where it fits and below it where not.
A context holds the floats in it. Floats paint between the backgrounds of blocks and the inline content, each at once
with what is in it, and lie under the pointer in the same order. `align` on images and tables and `clear` on `br` map to
the properties. `shape-outside` is reported.

Known differences: a width that fits the content is 1/64 px less than Chrome's per text, so a line that fills the room
beside such a float exactly stays there where Chrome's goes below; the box of an inline element that holds nothing but
floats, and what is positioned at the start of a line that goes below floats, lie at that line, where Chrome's stay at the
first place tried; a percentage height of a float in a table cell is `auto`; a block that is a formatting context within
an inline takes its margins and the way below floats into the inline's box differently, and a cleared block in an inline
moves the inline's box down with it; a box without wrapping lines wider than the room beside floats stays there where Chrome
in some cases moves it below; an atomic inline of no width goes below floats that leave no room; and a width that fits the
content can be wider where the box holds a float, an absolutely positioned box and then text.

## Replaced elements, lists and positioning

Internal: `ReplacedLayout` sizes replaced elements and form fields by CSS 2.1 §10.3.2, §10.6.2 and §10.4's min and max
table: an image's natural size comes from the host (`DocumentLayout.Run`'s image sizes, already turned for EXIF
orientations 5-8; none known is an empty box), an outer `svg` has the sizes of its `width` and
`height` attributes, percentages apart, and their ratio, or the `viewBox`'s when one is missing; without a size it fills its
line (300x150 without a ratio either), `video`, `iframe` (without a ratio), `embed` and an `object` of something else than a picture are 300x150 (an `object` with a picture is an image, one whose file cannot
be shown is the content in it, and `content: url()` in `::before` and `::after` puts a picture there), and a `canvas` is as
large as its attributes say (300x150 without them) and empty, or shows its fallback content where scripts do not run. Fields take Chrome 150's sizes from their font: a text field is as wide as
`size` average characters (`FontLineMetrics.AverageAdvance`) and what the font's glyph box (`MaxAdvance`) has more than
one of them, rounded up, and one line high; a text area is `cols` average characters and a 15 px scrollbar (unless
`overflow-y` hides it) wide and `rows` lines high. Zeros alone take the place of both where the average is over 1.7
zeros, as in a font of full-width characters, or the first family is one of the old ones whose average Chrome does not
take (`Helvetica`, `Courier`, `Times`); a font that gives no average has its `x` for one, or the height of an x where it has no
such letter. A select is as wide as its widest option and 20 px (the scrollbar and the
select's paddings in whole device pixels, as in Chrome), a list box as its widest row, with a row of at least 1.2em per
line, both with the case and the spacing the select shows its options in; checkboxes and radios are 13x13 and ranges
129x16; the user agent sheet sizes colour inputs, progress bars and meters. `TypedFields` sizes the inputs Chrome builds
from parts: a number field with `min` and `max` by the longest of them and its `step`, a date or time field by its fields
and indicator (`DateFieldValue` parses their values), a file input by its button and the words beside it. The button has the
style of `::file-selector-button` (`ComputedStyle.FileButton`): `TypedFields.FileLineOf` lays it out for the size, the baseline
and `DisplayListBuilder`, which paints both. It is always an inline block on the words' baseline, whatever its `display`,
`float`, `position` or `vertical-align`, but for `display: none`; words without room are clipped, where Chrome shortens them with
an ellipsis. A checkbox or radio button with `appearance: none` is an ordinary box, and such a select has no arrow. A percentage
width leaves a replaced element or field no min-content width, and a percentage `max-width` a replaced element, so a fluid
image never widens its track or item; checkboxes, radios and ranges sit on their bottom border edge and text fields and
selects on their text's baseline, which a flex or grid line aligns too (a text area's and a list box's first line there,
their bottom edge in a line of text).
Button inputs are inline blocks around their label; a button centres its content in its height, and as a block is as
wide as its content. `ListMarkers` numbers list items (`ol` `start` and `reversed`, `li` `value`), formats `disc
circle square decimal decimal-leading-zero lower-alpha upper-alpha lower-roman upper-roman none`, strings and
`::marker` `content` (any other counter style counts in decimal and is reported), puts an inside marker first in the
item's line and an outside one before its first line, where an item with no line gets one. A marker that stands higher than
that line moves it down with all behind it (`MakeRoom`). A `list-style-image` takes the place of the type once the size of its
picture is known; a gradient there is read and shows the type. `GeneratedContent` writes the
`content` of `::before`, `::after` and `::marker`: strings, `attr()`, `counter()`, `counters()` and quotes. Counters
(`counter-reset`, `counter-increment`, `counter-set`, and `list-item`, which lists reset and an `li` shown as a list item increments) count in the
scopes Chrome gives them: one made beside another of its name ends with its element where a third is around both, and else
reaches the siblings after it. As in Chrome, `counter(list-item)` does not follow `li`'s `value` nor the numbers of a
`reversed` list without `start`. `quotes: auto` takes the language's marks for the languages of `QuotesOf` and English ones
for any other. `attr()` gives text alone (no `type()`), and `getComputedStyle()` shows it unresolved. An image in `content`
is not shown. `Positioning` runs after
the flow: relative offsets, then absolutely positioned and fixed boxes in their containing blocks (the padding box of
the nearest ancestor that is positioned, transformed, filtered or has a perspective; for fixed boxes one of the last three
or the viewport) from the
static position the flow noted; a box that was inline-level keeps its place on its line and a block-level one starts
its line when nothing is before it there, else the next one, as in Chrome. A field stretches between its insets as an
ordinary box does; other replaced elements keep their size. Content nested deeper than `LayoutLimits.MaxTreeDepth` (256 elements, the root included,
the parser's own cap; the anonymous parts around stray table parts count as levels too) gets no box and is reported in `DocumentLayout.Issues`; each level of layout's recursion keeps a
small frame, so a tree at the limit lays out on a 512 KiB stack in Debug.

## Limits

A pass has a `LayoutBudget`. Its steps (boxes built, laid out and measured, characters measured, lines, tracks, cells and
display items) go to the style engine's meter, which a page uses to end the pass by an exception once its time is up; the
boxes of the layout before are untouched, since every pass builds its own. Loops that a page can make long call
`LayoutContext.Step`. A long value (a function of many arguments, a list of transforms, shadows, layers or font families)
counts its parts each time it is worked out, and keeps the last result for the next box of its style. What the pass keeps is estimated and held to three sizes, each reported once in
`DocumentLayout.Issues`:

| Size | Most | Past it |
|---|---|---|
| boxes and their text (`MaxContentBytes`) | 256 MiB, about 8 million characters | the rest of the document gets no boxes |
| lines, fragments and grid tracks (`MaxLineBytes`) | 128 MiB, about 350,000 lines | the rest of each paragraph stays on one line |
| the items of a frame (`MaxDisplayBytes`) | 128 MiB, about 700,000 items | the rest is not painted; open groups are closed |

A web page whose memory is short gives a pass less than these: half of the room that there is, a quarter and a quarter
(`LayoutBudget`; `src/Darkraise/Web/README.md`, "Memory"). `DocumentLayout.HeldBytes` and `DisplayList.HeldBytes` say what was counted.

A display list that ends early, for its size or its time, says so in `DisplayList.Cut`.

A page's frame leaves out the text, backgrounds and borders of boxes that lie further than a window away from the window on any
side. Images, form fields, frames and what has a shadow, a background image, a transform or a filter stay in it wherever they are.

## Scroll containers and sticky positioning

A box whose `overflow` is neither `visible` nor `clip` on either axis is a scroll container
(`LayoutBox.IsScrollContainer`), except the root, whose overflow belongs to the viewport, the body when the root's is
visible on both axes (CSS Overflow 3 §3.3), and replaced elements. Once boxes are positioned, `ScrollableOverflow`
measures each scroll container's scrollable area as Chrome 150 does: its padding box, its in-flow children's margin
boxes (an over-constrained child's end margin as specified) or its lines extended by its end padding, and the border
boxes and overflow of its descendants, where an absolutely positioned box counts for its containing block and not for
a scroll container between them, and a fixed box held by the viewport and the content of a closed `details` for
nothing; `overflow: clip` keeps its content's overflow on its axis. The document's area is the viewport, the root's
margin box and overflow, and the absolute boxes whose containing block is the initial one.

`DocumentLayout.ScrollTo(element, x, y)` scrolls a scroll container, or the page for null or the root element, to an
offset clamped to its area and rounded to whole device pixels, as `scrollTo` does, and moves the boxes without laying them
out again. Boxes in a scroll
container move with its offset; an absolute box moves with its containing block's content and a fixed box with
nothing. A sticky box (CSS Position 3 §3.4) is offset when it is collected, in Chrome's order (right, left, bottom,
top): each inset keeps its border box inside the view rectangle, which is the nearest scroll container's padding box
less its padding (the viewport for the page), with percentages of that rectangle, while its margin box stays inside
its containing block's content box, or, when that block is the scroll container itself, its whole scrollable area less
its padding. `LayoutBox.StickyX` and `StickyY` keep the offsets for painting.

## Flex layout

`display: flex` and `inline-flex` (CSS Flexbox 1). The box tree makes each child element a flex item and each run of
inline content an anonymous one (a run of collapsible white space alone makes none), in order-modified document order,
which painting follows too. `FlexLayout` takes the flex base size from `flex-basis` (the main size for `auto`, the
content for `content` or a percentage of an indefinite size), clamps it by the min and max sizes with the automatic
minimum size (§4.5: the min-content width on a row, the content height on a column, the specified size when smaller; a
replaced item's natural size; none for scroll containers, text areas, list boxes, bars and fields with a percentage
width; an `aspect-ratio` makes the content size of the cross size the item has or is stretched to), gathers lines (`flex-wrap`, `wrap-reverse`), grows and shrinks the items with §9.7's freezing loop, and lays
each item out as a formatting context root at its used size. Lines take their items' largest cross size or, with
`align-items: baseline` on a row, their largest ascent and descent; a single-line container's line takes the
container's definite cross size. `align-content`, `justify-content` (`safe` and `unsafe`, `left` and `right`, `start`
and `end` against the writing mode, `flex-start` and `flex-end` against the main axis), `align-self`, auto margins and
`row-gap` and `column-gap` follow Box Alignment 3; a stretched item is laid out again at its stretched size when it
changes or it holds a percentage height (its children's, and those inside its inline content), which then resolves
against it. A column whose height is auto sizes itself from its items' hypothetical sizes and its min and max heights,
and its items grow into that height; a percentage inside an item resolves against the item's height only when the
column's height, or the item's own height or basis, is definite. A container's baseline is its first line's first
baseline-aligned item's, else its first item's, synthesized from the item's bottom border edge when it has none; an
inline flex container sits on it. Its intrinsic widths sum its items' contributions on a row (the largest min-content
one when it wraps) and take the largest on a column. An absolutely positioned child is placed as the only item would be.
An item whose basis is its content's size is measured without its own height, and percentages in it are then `auto`. A
container whose height comes from an `aspect-ratio`, or from a keyword's `min-height`, grows with its content before its
items shrink, stretch and are aligned.

Sizes and free space are shared in whole layout units, 1/64 of a device pixel (`LayoutUnits`), as Chrome does. A box whose
width follows from its height (an `aspect-ratio`, or an image at a percentage height) takes it from the height that is
known where the width is asked for (`StyledHeights`). `MeasuredBoxesTests` holds these rules against Chrome's boxes of some
500 small containers at three device scales.

Flex and grid items are measured, then laid out at their used sizes, and the containers inside them do the same each
time. `ItemLayout` keeps that from doubling the work with each level: an item remembers its last measure and the sizes
its content is laid out at, and repeats neither. A pass also counts its box layouts: past `LayoutLimits.MaxBoxLayouts`
(500,000) column items are not measured, stretched ones not laid out again and boxes beside floats not at a second width, and `DocumentLayout.Issues` reports it.

## Containers

A box with a `container-type` is as wide, and with `size` as high, as it would be empty (`Containment`): its intrinsic width
is nothing, or its own tracks and gaps for a grid, and it is a formatting context of its own, which `contain: size` alone does not
make a box, as in Chrome. Inline boxes, tables and their
parts but for a caption, and boxes without one are not contained and have no size to ask for. What the elements in a container
do to counters and to the depth of quotes ends with it (style containment), whatever its box is, but not with `display:
contents`. After a layout `DocumentLayout.Run` gives the containers' content boxes to the style engine; where one answers
`@container` rules or container units otherwise, the styles below it are made again and the page is laid out again (or only
restyled, when nothing moved): one pass for each level of containers in one another that changes. After
`LayoutLimits.MaxContainerPasses` (32) the last layout stands and `DocumentLayout.Issues` reports it; the next layout goes on
from there. Not done: images, videos and other replaced elements with a `container-type` keep their size, where Chrome gives
them none.

`content-visibility: auto` contains layout, style and paint; what is in the box is always laid out and painted, where Chrome
leaves out what is far from the window and takes the box as empty (`contain-intrinsic-size`, which is not read). With `hidden`
the content goes into the box that a closed `details` has, where it is laid out as in a block, not as the items of a flex box
or grid. `hidden=until-found` is that.

## Grid layout

`display: grid` and `inline-grid` (CSS Grid 2, without masonry). Items are formed as flex items are, in
order-modified document order. `GridLayout` reads the explicit grid from `grid-template-columns` and `-rows` (line
names, `repeat()` with a count, `auto-fill` and `auto-fit`, whose empty tracks collapse with their gaps) and
`grid-template-areas`, whose areas name their edge lines `<name>-start` and `<name>-end`; implicit tracks before and
after it take `grid-auto-columns` and `-rows` in turn. Placement resolves numbered, negative and named lines and spans
(§8.3), then auto-places the rest (§8.5, `grid-auto-flow` row or column, sparse or `dense`). The track sizing
algorithm (§12) runs on the columns at the content width and then on the rows, each item laid out at its area's width
for its height: fixed, `auto`, `min-content`, `max-content`, `fit-content()` and `minmax()` tracks take their items'
contributions (the automatic minimum for `auto` minimums, none for text areas and list boxes), spanning items distribute what they need over their tracks
in order of span, free space grows the tracks to their limits, `fr` tracks share what is left (a flexible track larger
than its share becomes inflexible), and auto tracks stretch under `normal` content alignment. An auto height sizes the
rows in an indefinite height, and again in the min or max height when that clamps it, so a `1fr` row or auto rows fill
a `min-height`. `justify-content` and `align-content` place the tracks; `justify-self` and `align-self` (from
`justify-items` and `align-items`, `legacy` read as its side) place each item in its area, stretching auto sizes of
non-replaced items under `normal`, with auto margins first, where an item with an `aspect-ratio` takes its other size
from the one that is set or stretched; `align-self: baseline` aligns the first baselines of a row's items and grows
the row by the shift. The container's baseline is its first item in row-major order's. Its intrinsic widths are its
columns sized under a min-content and a max-content constraint. Lines past `LayoutLimits.MaxGridTracks` (10,000 tracks
on each axis) are clamped to it, placement keeps a bit for each cell taken and starts a dense search where the last item
of the same size and lines went, so its cost follows what it places, and items measured and laid out again
count against the pass's box layout budget as flex items do. An out-of-flow child whose containing block the grid is has the area its lines
name for it, up to the padding edge where one is `auto` or none of the grid's (`LayoutBox.AreaInContainer`); any other stands where
the only item would. An `auto-fill` or `auto-fit`
repetition counted against a minimum size makes the fewest tracks that fill it. A grid that fits its content sizes its rows for it
where the width of an item follows them through a ratio, in the outer four of grids around each
other at most, and the columns are sized again for the rows in the outer eight, since each grid multiplies what is done in it
(`LayoutBox.GridsAround`).

A grid item whose `grid-template-columns` or `-rows` is `subgrid` has the tracks it spans for its own (`SubgridTracks`), with the
names of their lines beside its own ones and the gap, unless it sets another. What stands in it sizes the tracks of the grid
around it as that grid's items do, more by the subgrid's edges at its ends; the subgrid is always stretched and has no implicit
tracks. With layout, paint or size containment, in another writing mode than the grid around it, or outside a grid, `subgrid` is as `none`. Items of a subgrid share no baseline
with those outside it, which Chrome aligns.

`align-content` also moves the content of a block container in a height that is not its own, and makes it a formatting
context; in a table cell it replaces `vertical-align`. `justify-self` moves a block narrower than its container.

Known differences from Chrome, all rare, are also listed under "Compared with Chrome". Of grids: the width of a grid that fits its content does not follow rows whose fixed height
gives an image its width; sizing keywords on an item with an `aspect-ratio`, and `max-width` with a ratio and
`justify-self: start` in a definite row; an item with a ratio around an image with a percentage width and padding; and a
wrapping flex column with empty items inside a grid item.

## Tables, fieldsets and details

Tables follow CSS Tables 3 as Chrome's TablesNG does. The box tree gives each table part its role (`TablePart`) and
wraps stray content in anonymous row groups, rows and cells, and stray parts in an anonymous table, inline in an inline box, and what
is absolutely positioned in a table, row group or row gets an empty cell of its own there, as in Chrome; `TableLayout` builds the grid with the tree: HTML's slot
model places each cell at the first free column of its row, `colspan` and `rowspan` capped as HTML caps them, `rowspan=0`
running to the end of its row group, the header group first and the footer group last; a column no cell starts in joins
the one before it unless a `col` or `colgroup` gives it a width. Columns take the `width` and `min-width` of `col` and
`colgroup` (`span` included; a `col` without a width takes its group's) and their cells'
min-content and max-content widths (spanning cells distributed in order of span), the table's width comes from them
and from its own `width` (percentage columns widen it, but as in Chrome not what a cell or a flex or grid container around it
takes for its content), and the free width is shared as TablesNG shares it. Rows take their cells' heights and the
baselines of their baseline-aligned cells; a cell spanning rows grows them in proportion to their heights. The rows of a
table that is higher than they are (`height`, `min-height`, or stretched by a flex or grid container) share the rest as
Chrome shares it: the row groups between the header and the footer first, one without rows too, and in a group the rows
without a height. A table is never lower than its rows, `max-height` or not, and insets do not stretch it. Cells align
by `vertical-align`. Captions sit above or below the grid by `caption-side`. In the collapsing model each edge takes the
border that wins among the cells, rows, row groups and the table meeting there (§17.6.2.1), and cells and the table
lay out with half of it. The boxes of `col` and `colgroup` are no part of the tree: the grid keeps them, as high as its rows
and as wide as the columns they cover (`TableGrid.ColumnBoxes`). Painting draws the table's background and border on its grid,
then the column groups, columns, row groups, rows and cells in that order, the background of all but a cell in the visible
cells that start in it alone, and last a collapsed table's edges,
each once in the winning border's style, over the cells but under those that a layer of their own lifts out. With
`table-layout: fixed` and a width that is a length or a percentage, columns take their widths from `col` elements and
the first row's cells alone, and cells without one share the rest equally whatever they hold (a table whose width is a
sizing keyword is laid out as auto). Not done:
a `height` on a row group, borders of `col` and `colgroup`, `visibility: collapse` of a column, and Chrome's rule that a spanning cell leaves a row with a height as it is
where another spanned row has none. `LayoutLimits` caps a table at
10,000 columns (`TableColumns`) and a document's spanning cells at 2^24 slots together (`TableSpans`), past which cells
span one slot, so overlapping spans stay linear.

A fieldset's first in-flow `legend` sits shrink-to-fit in its block-start border: the border is centred on a taller
legend, whose excess height goes into the padding and comes out of any height the fieldset is given (its own, a
stretched or a flexed one), and a taller border centres the legend; Chrome drops the legend's top margin, and auto side
margins move it along the border. A flex or grid fieldset's legend is none of its items, and a fieldset keeps its
content's margins inside it. A closed
`details` element shows its first `summary`; the rest is laid out after it in an anonymous formatting context of no
height, which keeps its boxes (`getBoundingClientRect()` finds them in Chrome too) but is neither painted nor hit.

## Columns

`ColumnLayout` (CSS Multi-column Layout 1) lays the content of a block container with `column-count` or `column-width` out one column
wide, in an anonymous flow (`LayoutBox.IsColumnFlow`) up to a child with `column-span: all` and one after it, and has the `Paginator`
of the pages cut it at the column height. Balanced columns start as high as their share of the content and grow by the least that lets
something more into one, as in Chrome, at most 24 times (4 and once in columns inside columns); between breaks that are asked for each
run of the content has its share. Then every box takes its place in its
column. One that goes on in the next is the rectangle around its parts, as `getBoundingClientRect()` has it, and is painted part by part
(`LayoutBox.Slices`); `getClientRects()` gives that rectangle alone. The parts count for `LayoutLimits.MaxLineBytes`; past it a box
stays whole. `break-before`, `-after` and `-inside`, `orphans`, `widows` (where the box has lines for both, as in Chrome),
`column-fill`, `column-gap` and `column-rule` count. The columns of a box from right to left follow each other from its right.
Not there: columns in vertical text, which stays in one and is reported; a box that spans the columns from inside another one, the parts of a
table with collapsed borders, and what is absolutely positioned against a box in several columns has the rectangle around them.

## Quirks mode

In a page in quirks mode (`LayoutContext.IsQuirky`) `html` and `body` fill the viewport, a percentage height is of the next box around
that has one, the margins that the user agent gives text (`LayoutBox.HasQuirkyTop`, `HasQuirkyBottom`) are dropped at the edges of the
body and of cells, and a line of nothing but pictures is no higher than they are, which holds in limited quirks mode too. A flex or grid
`body` does not fill the viewport.

`text-box-trim` and `text-box-edge` trim the first and the last line of a box that holds lines itself, not of one that holds blocks.

## Pages

`DocumentLayout.Paginate` parts a laid-out document into the pages of a `PageStack` (`Layout/Paging`, internal; `Darkraise.Documents.Rendering`
uses it). The boxes stay on one tall sheet whose strips are the pages: lines, pictures, table rows and boxes with `break-inside: avoid`
that a page's end would cut move down with all after them, and boxes that go on are painted in slices. Pages differ in height
only, so no text is broken into lines again. It honours `break-before`, `break-after`, `orphans` and `widows`; a table's head is
not repeated.

The pages of a vertical document lie beside each other, those of `vertical-rl` towards the left, and differ in width. `PageAxis` is the
one place that turns a place on the way from page to page into a rectangle and back. To be parted, the boxes are turned into the frame they were
laid out in and back again. No break is in a box whose lines run across those of the document, as a table in vertical text, and
an absolute box that is put far to the left or to the right (`left: -9999px`) is put out of sight above the pages instead, because it
would make pages there.

## Compared with Chrome

`tools/webview/layout_fuzz.mjs` makes random documents (nested blocks, inline content, positions, flex and grid
containers, tables) from a seed, asks Chrome and `darkraise-webpage` for every element's border box, and prints the documents that
differ by more than a tolerance (0.3 px), each shrunk to the smallest that still does and sorted by what it holds. What it finds and
is mended is held by `FuzzedLayoutTests`. What it still finds, in about one
document in twenty:

- `min-height`, `max-height`, `min-width`, `max-width` and `flex-basis` as sizing keywords on a box with an `aspect-ratio` or a
  definite height.
- The rectangle of an inline box without edges of its own around another with padding, a border or an offset: Chrome's takes in the
  inner one's.
- `vertical-align: top` and `bottom` in a box that is itself shifted, or on a line lower than what stands on it, and pixels of
  rounding with `text-top` and `text-bottom`.
- The narrowest width of an inline box with a trailing edge whose last word is short, inside an element with
  `unicode-bidi: isolate`, such as a `div` made `inline`.
- Ligatures across the border of an inline box.
- A `div`, a `p` or another block made `inline` is not put in order by itself among text of both directions. Chrome's own sheet
  gives such elements `unicode-bidi: isolate`; here the style sheet of the page, or a `dir`, has to.
- Among the pages of the kind `direction`, in about one in a hundred that does not differ from left to right too: where a line
  ends at a width that is that of its words to 1/64 px for each part of one level; the place of an out-of-flow block in the
  middle of a line that wraps; a float wider than its container in front of a block inside an inline.
- A wrapped line of a text area is ordered as if its paragraph held nothing else: a sign or a number at its edge can stand on the
  other side.
- `letter-spacing` in Mongolian and Phags-pa, whose letters join: Chrome adds none there. In Arabic, Syriac, N'Ko, Mandaic and
  Hanifi Rohingya there is none here either, but for the spaces.
- A percentage margin on an inline box around a block in a width that fits its content.
- In tables: the `border-spacing` of one without cells, how a cell that spans columns shares its size among those without one, and the height of a row group.
- Where the line in front of a block inside an inline ends when a text without wrapping is too long for it, or a `br` ends one
  that is, and boxes with edges or another line height open behind it.
- A wrapping flex column whose items are stretched, inside a grid.
- A fixed child of a positioned grid, which Chrome 150 places from the padding edge and Chrome 159 as here.
- A table of collapsed borders whose last columns have none: Chrome takes the first border of the next row for the last one of
  a row, and is right once any cell of the last column has a border. That is not copied.
- From right to left, a table with collapsed borders that is a scroll container too has its rows beside its border; Chrome moves
  them to the right by the width of its left border.
- A container from right to left shows its right end, and what it holds past its left edge cannot be scrolled to. In
  Chrome `scrollLeft` goes below 0 for that. The same holds for the left of a `vertical-rl` container, and for the top of a
  vertical one whose lines run from the bottom up: its `scrollWidth` or `scrollHeight` counts nothing there.
- Two punctuation marks side by side, in lines of either mode, keep their full room, which Chrome trims where the font allows it
  (`text-spacing-trim`).
- A justified line that is cut back to an earlier place behind or in front of a ruby base ends flush here. Chrome forgets there
  what the annotations of the line lie over their neighbours, and the line ends short.
- An annotation on several lines has the background and the border of its `rt` on the first of them alone, and one inside more
  than eight others stands in its line (`LayoutLimits.MaxAnnotationDepth`).
- White space between a base and its `rt` is gone before lines are broken; in Chrome it still takes room there, and a pair that
  would fit without it goes to the next line. A `<br>` in a base ends the line, which Chrome does in some bases only. The last
  four characters of a long base may be parted here, where Chrome lets them run out of a narrow box.
- `line-break` is not read: a small kana and a prolonged sound mark may start a line, as by Chrome's `auto`, when the host breaks
  lines with `UnicodeLineBreaker`. For text in Chinese, Chrome lets a line start with a few other marks too.
- A box sized by its content around a list item with an inside symbol marker lacks the room behind the symbol, in either mode.
- An SVG picture with a ratio and no size that is given vertical lines of its own in horizontal text is as wide as the room; in
  Chrome it is as high as it. In vertical text both are.
- Vertical boxes in rare places: percentage margins and paddings of one that is absolutely positioned inside vertical text (Chrome
  takes them from the size of the containing block along the box's own lines), and of one across the lines of a parent that is sized
  by its content; vertical items in a grid whose rows share a given height, or with a ratio; a horizontal box of a given height in
  vertical text that has vertical text in it; list items with `text-orientation: sideways` in `vertical-lr`; and positioned
  boxes without insets in an inline block of `vertical-lr`, which Chrome places as if that stood at the other side of its line.
- Vertical text in two ways on purpose: upright letters of a font that stands in for missing ones have their middle on the
  baseline of the line, as the others have, where Chrome moves them aside by what the ascents and descents of the two fonts
  differ; and a `text-shadow` falls the same way from all letters, where Chrome turns that of turned ones with them. With
  `text-orientation: upright`, `ch` is the width of a zero, where Chrome takes its room down the line.

`tools/webview/layout_fuzz.mjs --kinds block,inline,writing-mode` makes random vertical documents; add `float`, `position`, `list`,
`flex`, `grid` or `table`. Of 300 with blocks, text and floats one to five differ from Chrome, with the other kinds up to eighteen.

`tools/webview/book_compare.mjs` does the same with the sections of a book in real fonts: the boxes of its blocks, their line counts
and its links. In two Arabic and two Hebrew books nothing differs, and in two English ones one paragraph of 2,228 blocks has a line
more. In a vertical Japanese novel of 10,482 blocks with its ruby, 9,918 lie at a font size of 18px as in Chrome or are only moved; without ruby all but 56
do, and its emphasis marks are left out on both sides. Both sides need a font that has the book's
letters: here a line with `line-height: normal` is as high as the font of its element asks for, and in Chrome a higher font that
stands in for missing letters makes it higher, whichever way the text runs.
Lines end as UAX #14 has it behind a slash and inside `C++`, where Chrome has no break.

## Layouts after a change

`DocumentLayout.Run` with `last` and `keeps` lays a page out over the boxes of its last layout. It gives what a layout of the whole
document gives, which `LayoutReuseTests` checks over random pages and changes, with shadow trees and without (`DARKRAISE_LAYOUT_SEEDS` asks for
more of them).

- The style engine notes each element that got another style object, content or attribute that layout reads, and those around it
  in the flat tree (`StyleEngine.Touch`). `BoxTreeBuilder` takes over the box of any other element with all that is in it, where its place asks for
  the same: the same decorations, no greater depth, the same counters in scope where it asks for one or changes it, the same
  number to follow in the list around where an item in it takes one, and no quote or issue. The next box then finds the counters as
  this one left them.
- A box taken over keeps its layout while it is asked for the same one (`KeptLayout` for blocks, `ItemLayout` for flex and grid
  items) and stood by itself: nothing in it was placed by a box around it, no float from outside reaches into it, and no columns
  around it cut it. Its intrinsic widths, its lines' content and a table's columns stand in any case.
- What answers for an element (`DocumentLayout.BoxOf`, `BorderBox`, `ScrollerOf`) is handed on from the last layout, less the
  boxes that are gone. The walk that places the boxes passes over a settled one that stands where it stood, unless something in it
  is scrolled or sticky, and a settled box remembers what it overflows by.
- Positioning leaves such a box alone too.
- A page with vertical text, or with a style that runs from right to left, is laid out as a whole each time and keeps nothing.
- The whole document is laid out again after a layout that was cut short or reached a limit, for another viewport, top layer or
  `lang`, for a page that turned to quirks mode, and where the boxes turn out not to fit after all.

## Painting

A restyle that moves no box needs no new layout: `DocumentLayout.Restyle` gives the boxes the styles their elements have now
(`StyleRebinding`), measures the scrollable areas again where a transform changed (they do not count transforms yet, as Chrome's do), and the next `Paint` shows it.
What a change needs is `StyleEngine.Versions`' to tell; the randomised `RestylingTests` hold every such layout to a fresh one.

`Darkraise.Layout.Painting` holds what a frame draws: a `DisplayList` of `DisplayItem`s in CSS 2.1 Appendix E's
painting order, at the current scroll offsets. Each stacking context paints its background and border, its negative
z-index layers, its in-flow blocks' backgrounds and borders, its inline content (text runs, inline boxes, inline blocks,
replaced content, and flex and grid items, each atomically), its positioned boxes and zero z-index layers in tree
order, its positive z-index layers, and last its outlines. A stacking context comes from the root, a positioned box
with a z-index, a fixed or sticky box, `opacity` below 1, a `transform` (or `translate`, `rotate`, `scale`),
a `perspective` (nothing is drawn with depth), `clip-path`, a `filter`, a `backdrop-filter`, a mask, a `mix-blend-mode`, `isolation: isolate`, `contain: paint` or `layout`, a `will-change` that names one of these, or a z-index on a flex or
grid item. Groups (`PushClipItem`, `PushTextClipItem`, `PushScrollItem`, `PushOpacityItem`,
`PushTransformItem`, `PushLayerItem`) open around what they apply to and close with a `PopItem`; a layer painted out of tree order gets
the overflow clips of the ancestors its containing block chain passes through, so an absolutely positioned box escapes
a clipping box that does not contain it, and a fixed box held by the viewport escapes all. The top layer (the modal dialogs
`DocumentLayout.Run` is given, each on its `::backdrop`) is laid out in the viewport and painted after the root's stacking
context, whatever the dialog's element is inside; the backdrop hits as its dialog.

A `PushLayerItem` holds what is drawn into a picture first: its `Filters` in their order (a blur, a drop shadow, or a colour
matrix for all the others), its `Mask`'s layers as gradient and image items, its opacity and blend mode, and the
`BackdropFilters` of what is under its box. A host draws, in this order, the filtered backdrop, the filtered content on it,
keeps of both what the mask covers, and lays the result on the page with the opacity and the blend mode; one that cannot
draws the items as they are. `IsReadInside` tells that something inside blends with the layer. A `filter` holds the fixed boxes in
it, as a transform does, on an inline box too but not on the root. The root's filter, mask and opacity apply to the page's background but not to the canvas under it.
A mask image that failed to load, or `none` beside another layer, covers nothing, as in Chrome. A hit counts what a mask or a
filter hides.

A `border-image` takes the place of the `BorderItem` once its picture's size is known, whatever the border's style: each of its
nine parts, and each repetition of one, is the whole picture as an `ImageItem` or a `GradientItem` in a clip and a transform, so
a host needs nothing for it. A repetition starts and ends on whole device pixels, and past 2,048 pictures a part is stretched.
It has no effect on a collapsed table's borders and on a field that keeps Chrome's frame.

The items: the canvas (the `Canvas` colour, then the root's background, or the body's when the root has none),
`FillItem`, `BorderItem` (outlines too), `BoxShadowItem` (outer ones under the background, inset ones over it),
`GradientItem`, `ImageItem` (after `object-fit` and `object-position`, `image-rendering` as its interpolation; a
background layer's image too, once `DocumentLayout.Run`'s `backgroundSizes` knows its natural size),
`TextRunItem` (text, font handle, baseline, per-unit advances with spacing and justification, colour, shadows, and
[the page's font](#text-in-a-font-of-the-page)),
`DecorationItem` (underlines and overlines under the text, line-throughs over it, each with the shadows of its text; `SkippedInk` is the text whose letters a line leaves gaps around, by `text-decoration-skip-ink`),
`MarkerItem` and `FormFieldItem`. What a text field, a text area, a select or a file input shows is a run too, in the case,
spacing, `text-indent`, decorations and shadows of its style. `FieldLines` breaks a text area's text as it is shown into lines,
which are places in its value; where `text-transform` made several characters of one, the run's offsets lead back to it.
A line of a field that holds text from right to left is a run for each part of one direction (`FieldRuns`, up to 64, and one
run for all of a line with more), and a field from right to left begins at its right: its `text-indent`, a select's text, a file
input's button, and the value of a range, a progress bar and a meter. A closed `details` element's triangle points left there.
A text field, drop-down select or button whose border, background and `appearance` the page's rules leave alone gets
Chrome's own fill and thin rounded frame as its `FillItem` and `BorderItem`, not the border `getComputedStyle()` reports.
A `box-shadow` ends that for a text field and a drop-down select, not for a button.
The frame looks the same under the pointer, where Chrome darkens it.
A `PushClipItem` clips to a rounded rectangle, which the circles and ellipses of `clip-path` are too, or to the `DisplayShape`
of a polygon or path: closed outlines of straight lines, at most 100,000 points, filled by `IsEvenOdd`.
A `background-clip: text` layer stands in a `PushTextClipItem`, whose `Shapes` are the runs and lines of the box's own
content; as in Chrome, those of descendants painted apart (positioned, transformed or translucent ones) let nothing
through. `DisplayList.HitTest` answers the
element at a point as `elementFromPoint` does, through the same clips and transforms, leaving out `visibility: hidden`
and `pointer-events: none`.

In an inline `svg` it answers the topmost shape whose fill or stroke is there (`SvgDrawing`, made of the outlines of
`path`, `rect`, `circle`, `ellipse`, `line`, `polyline`, `polygon` and `image` the first time one is asked for after a
layout), with `transform` attributes, nested `svg` elements, `viewBox`, `preserveAspectRatio` and SVG's `pointer-events`
values, or else the `svg` itself. `DocumentLayout.BorderBox` and `ShapeBox` give a shape's or a group's box without its
stroke, on the page and in its own units. Where a rule or the `style` attribute sets `x`, `y`, `width`, `height`, `cx`, `cy`,
`r`, `rx`, `ry`, `transform`, `translate`, `rotate` or `scale` of a shape it takes the place of the attribute
(`SvgGeometry`), and `transform-origin` moves the attribute's transform too, with `transform-box: view-box` or `fill-box`. Curves are flattened to at most 1,000,000 points in all of a layout's drawings,
the text of their attributes counting too; a drawing past that is hit as a whole and its shapes have no boxes. `text` and `use` are not hit, `clip-path`, `mask` and dashes do not change what is hit, and a bevelled corner is hit as
a round one.

Gradients are resolved for their image size (`DisplayGradient`: line, ellipse or centre, stops fixed up and colour
hints expanded, premultiplied sRGB interpolation; stops past `LayoutLimits.MaxGradientStops`, 1,000, are left out and
reported) and rasterized in core by `GradientRasterizer`, so every host draws
the same pixels: a linear gradient as a one-pixel strip along its line, a radial or conic one, or a linear one whose image
a host needs whole, at its drawn size up to `GradientRasterizer.MaxPixels`, smaller beyond. In a group that magnifies it a
host asks for a finer raster of a gradient with hard stops, or they blur. A layer's first image
(`GradientItem.Tile`, a background's `ImageItem.Destination`) is measured on the device pixels the box covers at
`CssMedia.DevicePixelRatio`: an image that fills the box ends with it, and a length keeps its fraction of a pixel, so that a
pattern does not drift. The host draws each image between the device pixels nearest to its edges.
A blurred box shadow is rasterized in core too, as Chrome draws it: a
Gaussian of half the blur radius, 128 device pixels at most, an outer shadow cut out under its box (up to one device pixel in
where `BoxShadowItem.IsBoxOpaque`), an inset one clipped to it. `ShadowShape.Of` gives a shadow at a device scale the shape it
shares with others of its kind, `ShadowRasterizer.Rasterize` that shape's corners and edges once, and
`ShadowRaster.PartsFor` the parts to draw for one box. A shadow of more than `ShadowRasterizer.MaxPixels`, as a wide spread or
blur makes it, has `ShadowShape.NeedsClip` set: its parts run on past the box's edge, where the host clips them itself. The host
also puts parts that meet on whole device pixels, on which those of a shadow rasterized smaller do not end. It draws a shadow
without blur itself, as a filled shape. A host walks the list with a stack of open groups:

```csharp
var open = new Stack<DisplayItem>();
var fills = new List<(DisplayRect Bounds, DisplayColor Color, int Depth)>();
foreach (DisplayItem item in list.Items)
{
    switch (item)
    {
        case PushClipItem or PushTextClipItem or PushScrollItem or PushOpacityItem or PushTransformItem:
            open.Push(item);
            break;
        case PopItem:
            open.Pop();
            break;
        case FillItem fill:
            fills.Add((fill.Bounds, fill.Color, open.Count));
            break;
        case GradientItem gradient when gradient.Gradient.Kind == GradientKind.Linear:
            GradientRaster strip = GradientRasterizer.RasterizeStrip(gradient.Gradient, 64);
            break;
    }
}
HtmlElement? target = list.HitTest(10, 10);
```

### Text in a font of the page

A `TextRunItem` whose `PageFont` is set is painted from that font's glyphs and never by the system: no file of a page is given
to it. `Font` is then the host's font that stands in, for a painter that cannot do more. A line in several fonts is several
items, each of one font and with its own place; text that still waits for its font (`font-display`) has none.

```csharp
foreach (PageGlyph glyph in run.PageFont.Place(run.Text, run.Context, run.Advances))
{
    // Kept by (run.PageFont.Outlines, glyph.Glyph); of an em of 1, y down, filled by the nonzero rule.
    run.PageFont.WriteGlyph(glyph.Glyph, sink);
    // Drawn at run.X + glyph.X, run.Baseline + glyph.Y, scaled by run.PageFont.Size.
}
```

- `Outlines` is the same object for all sizes of a face with the same axes, boldness and slant, and another one otherwise, so
  it is the key of a cache together with the glyph's number. It lives as long as the page uses the face: a cache holds it
  weakly or is emptied with the page, and is bounded, since a page can use any number of them.
- What makes a face bold or slanted whose family has none is in the outlines already. An optical size makes another `Outlines`
  for each size.
- `WriteOutline` gives a whole run at once in CSS pixels, for a painter without a cache, up to two million
  points. Both end early and give what there is
  where a font's outlines take too long, and a damaged glyph shows nothing.
- The ink that `DecorationItem.SkippedInk` leaves gaps for has its `Parts` where it is in several fonts.
- A glyph that has colours or is a picture (`IsPicture`) has no outline that says so: `DrawGlyph` gives it as pixels for a
  text colour and a scale. `DrawShadow` gives the shadow of many glyphs the same way, colour glyphs in the shadow's one colour,
  blurred as Chrome blurs. Both hold a picture to a fixed number of pixels, a coarser one where it would be larger.

