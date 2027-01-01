# Darkraise.Css

CSS for the webview renderer (`docs/dforge/plans/2026-12-17-webview.md`): syntax, values, selectors, the cascade and
computed style. It references only the BCL, `Darkraise.Text.Html` and `Darkraise.Text.Unicode`.

## Parsing a style sheet

`StyleSheet.Parse` reads a sheet by CSS Syntax Level 3 with CSS Nesting, as Chrome does: malformed CSS never throws,
the parse drops what it cannot read and goes on. Selectors and values stay component values (`CssToken`,
`CssFunction`, `CssSimpleBlock`) for the later stages.

```csharp
StyleSheet sheet = StyleSheet.Parse(".card { color: red; &:hover { color: blue !important; } }");
var card = (CssStyleRule)sheet.Rules[0];
CssDeclaration color = card.Declarations[0];
var hover = (CssStyleRule)card.Rules[0];
bool important = hover.Declarations[0].Important;
```

- A block's declarations before its first nested rule are the rule's `Declarations`; a run of declarations after a
  nested rule is a `CssNestedDeclarations` among its `Rules`, in place.
- Property and at-rule names are ASCII-lowercased; custom property names (`--name`) keep their case, and their values
  may hold any tokens, braces included.
- At-rules are kept whatever their name, with their prelude and block: `@media`, `@supports`, `@font-face`,
  `@keyframes`, `@layer`, `@container` and `@import` are read by the later stages.

## Limits

`CssParseOptions.Limits` caps untrusted input, and no cap throws: `StyleSheet.LimitHits` names the caps reached.

| Cap | Default | Past it |
|---|---|---|
| `MaxSheetLength` | 8,388,608 characters | the rest of the sheet is ignored |
| `MaxRules` | 100,000 rules, nested ones included | the parse stops; the rules before it are kept |
| `MaxNesting` | 64 blocks and functions inside each other | a rule is left out; a simple block or function keeps no contents |

The sheets of one document share a budget (`CssBudget`, 128 MiB as parsed and 128 MiB as the rules read from them, both
estimated): the sheet that reaches it is cut there (`CssLimitHits.Memory`), the ones after it are left out, and the
report says so once a sheet. A sheet cut or left out is read again when a later change leaves it more room.

The parse checks its `CancellationToken` in every tokenizer and parser loop and throws `OperationCanceledException`.

## Values

`Css/Values` (internal, namespace `Darkraise.Css.Values`) reads a declaration's component values by its property's
grammar, as the cascade will: `CssDeclarationParser.Parse` gives one specified value per longhand, a shorthand
expanded and a part left out set to the longhand's initial value.

```csharp
CssParsedDeclaration margin = CssDeclarationParser.Parse("margin", CssDeclarationParser.Components("4px auto"));
CssValue right = margin.Values[1].Value;
CssValue width = CssDeclarationParser.Parse("width", CssDeclarationParser.Components("calc(100% - 2em)")).Values[0].Value;
double pixels = ((CssNumeric)width).Resolve(new CssLengthContext(16, 16, 8, 8, 1280, 800), percentBasis: 600);
```

- The properties are D3's and the blind pages' additions (`CssProperties`; each longhand with its id, inheritance and
  initial value). A logical longhand (`margin-inline-start`) is a property of its own without an id: `In(flow)` is the
  physical one it sets in an element of that direction and writing mode, and `Group` what tells the two forms of one
  side from others. `will-change`, `contain` and the other D4 `Ignored` properties take any value and have no effect;
  a value holding `var()` or `env()` waits for the cascade (`NeedsSubstitution`). The `-webkit-` names Chrome aliases
  (`-webkit-user-select`, `-webkit-background-clip`, `-webkit-margin-start`, …) are the unprefixed properties, and so
  are `-webkit-writing-mode`, `-epub-writing-mode` and those of `text-orientation`, whose values are not all the same;
  every other prefixed name is unknown. `font-variant-caps` draws `small-caps` and `all-small-caps`; its other values
  and `font-stretch` are reported, and text looks the same whatever they, `font-variant-numeric`,
  `font-variant-ligatures` and `font-feature-settings` say.
- `all` takes the CSS-wide keywords and sets every property of the subset; custom properties keep their values.
- Units: px, pt, pc, in, cm, mm, Q, em, rem, ex, ch, %, vw, vh, vmin, vmax (the dynamic, small and large viewport
  units as these), cqw, cqh, cqi, cqb, cqmin, cqmax, fr, deg, rad, grad, turn, s, ms. `calc()`, `min()`, `max()` and `clamp()` fold what they can (a
  sum of absolute lengths is one length); a product needs a number on one side, as in Chrome.
- Colours: hex, the 148 named colours, `transparent`, `currentColor`, the system colours (light and dark, as headless
  Chrome 150 gives them), `rgb()`/`hsl()` in both syntaxes, `hwb()`, `lab()`, `lch()`, `oklab()`, `oklch()`,
  `light-dark()`, and `color-mix()` in `srgb`, `srgb-linear`, `lab`, `oklab`, `xyz`, `xyz-d50` or `xyz-d65`
  (oklab when none is named), and in `hsl`, `hwb`, `lch` or `oklch` with `shorter`, `longer`, `increasing` or `decreasing hue`.
  A colour of an Oklab chroma under 0.02 has no hue in `oklch`, as in Chrome, where one written in `oklch()` keeps its own.
  The legacy syntaxes round to 8 bits, alpha included, as Chrome stores them; `none` is zero; a colour outside sRGB
  is clipped when drawn.
- Chrome 150 accepts every value the tests list exactly where this grammar does
  (`tests/Darkraise.Core.Tests/Css/Values/CssChromeVerdicts.cs`), but for values outside D3: 3D transforms,
  `clip-path` shapes other than `inset()`, `subgrid`, gradient interpolation
  spaces and the system fonts of `font`.
- `filter` and `backdrop-filter` take every filter function, 64 at most and together at most 1,024 px of reach; `url()`, a
  filter of the page's own, is reported. `mix-blend-mode`, `isolation` and the `mask` properties (their `-webkit-` names
  too) take Chrome's values, but for `mask-mode: luminance` and an SVG `mask` element, which are
  reported; a box with such an element for a mask is shown without it.
- `@font-face` descriptors are `CssDescriptors.Parse`; `unicode-range` is accepted and covers every character.

## Selectors

`CssSelector.Parse` reads a selector list of Selectors Level 4 and `HtmlSelectorExtensions` gives the DOM's queries
over `Darkraise.Text.Html` nodes; the parser and matcher are internal in `Css/Selectors`
(`Darkraise.Css.Selectors`), where the cascade also reads specificity and nested rules.

```csharp
HtmlDocument document = HtmlDocument.Parse("<ul><li>a</li><li class=done>b</li><li>c</li></ul>");
HtmlElement done = document.QuerySelector("ul > li.done")!;
IReadOnlyList<HtmlElement> odd = document.QuerySelectorAll("li:nth-child(odd)");
bool matches = done.Matches(":is(.done, .todo):nth-child(2)");
HtmlElement? list = done.Closest("ul:has(> li.done)");
CssSelector open = CssSelector.Parse("li:not(.done)");
```

- Selectors: type, universal (with `*|` and `|`), class, id, attribute (every operator, the `i` flag), the four
  combinators, `&`, `:is() :where() :not() :has()`, `:nth-child() :nth-last-child()` (with `of`),
  `:nth-of-type() :nth-last-of-type()`, the child and type positions, `:root :scope :empty :defined`, `:link
  :any-link :visited` (never matches), `:target`, `:hover :active :focus :focus-visible :focus-within`, `:checked
  :disabled :enabled`, `:required :optional :read-only :read-write :open` (a `details` or `dialog`), `:indeterminate` (a
  progress bar without a value, a checkbox a script put in that state and a radio group with nothing chosen), and those the
  page runtime answers from the live value of a field: `:placeholder-shown :default :valid :invalid :user-valid
  :user-invalid :in-range :out-of-range` (none matches in an engine without a page); `:modal` (a dialog the page runtime shows as modal); pseudo-elements
  `::before ::after ::marker ::placeholder ::selection ::backdrop ::file-selector-button` (with its older name
  `::-webkit-file-upload-button`), the legacy `:before` and `:after`. `::first-line`, `::first-letter` and the other
  `::-webkit-` names keep a rule valid and never match, as in Chrome; any other unknown name makes the selector invalid.
- Chrome 150 gives the same verdict and the same matches for every case of
  `tests/Darkraise.Core.Tests/Css/Selectors/CssSelectorChromeCases.cs`. Class and id compare with case, as in a
  document in no-quirks mode (`HtmlDocument.IsQuirksMode` is not looked at); the values of the HTML standard's listed
  attributes (`type`, `lang`, `rel`, …) compare without ASCII case.
- Outside a page no element is hovered, active, focused or targeted, and `:checked` reads the markup (`checked`,
  and an option's selectedness); the page runtime supplies them through the internal `SelectorContext`.
- `:scope` is the queried element, or the document's root element for a document, a style sheet and
  `CssSelector.Matches`; `&` outside a nested rule is `:scope`.
- Untrusted input is bounded: `:is()`, `:where()`, `:not()`, `:has()` and `of` lists nest 32 deep, and one complex
  selector holds at most 512 simple selectors, counted through its lists and `&`; past either it is invalid (a
  forgiving list drops the item). Descendant and sibling walks stop as soon as no candidate further up can match, and
  `:nth-*()` positions are counted once per parent for a whole query or restyle. A caller that bounds its queries, as
  the page does for its scripts, passes an `ISelectorMeter` in the `SelectorContext`: every node walked, every 256
  characters of an attribute read and what a query keeps are counted through it, and it may throw to end the match. The
  page's `StyleEngine` counts a restyle the same way (`Meter`); one that is ended leaves the styles before it in place.

## Cascade

`StyleEngine` computes the style of a document's elements: the user agent sheet (the HTML standard's rendering section
trimmed to the supported elements, with Chrome 150's form-control values), the document's `style` elements and `style`
attributes, cascaded by origin, importance, specificity and order. `ComputedStyle.GetPropertyValue` writes a value as
Chrome's `getComputedStyle()` does for a value that does not depend on layout; the cascade internals are in
`Css/Cascade` (`Darkraise.Css.Cascade`). As in Chrome, a form control that keeps its `appearance` is a block or an
inline block, a checkbox or radio button has no padding or border, and a drop-down select a normal `line-height`, whatever
the page's rules say. A button input and the button of a file input have a normal `line-height` too while no rule of the
page sets their border or background.

`writing-mode` computes to `horizontal-tb` for flex boxes, grids and tables, and so for what they hold, which Chrome lays out
vertically; cells and captions have the mode they are given. `ComputedStyle.Flow` says which side a logical name means: with
`text-orientation: upright`, too, the sides and the lines follow `direction`, as in Chrome, where CSS asks for lines from the top.

```csharp
string html = "<style>p { color: var(--c); font-size: 1.5em } :root { --c: teal }</style><p>Hi</p>";
HtmlDocument document = HtmlDocument.Parse(html);
using var engine = new StyleEngine(document, new CssMedia { ViewportWidth = 800, ViewportHeight = 600 });
ComputedStyle style = engine.GetComputedStyle(document.QuerySelector("p")!);
string color = style.GetPropertyValue("color");
string size = style.GetPropertyValue("font-size");
```

- Order: user agent normal, author normal (width and height attributes of images, tables and cells first, then the layers,
  then the rules in none, the `style` attribute last), the end state of animations, author `!important` (the layers the
  other way round), user agent `!important`. `inherit`, `initial`, `unset`, `revert` (to the user agent's value) and
  `revert-layer` (to the value the layers below give) work on every property.
- `@layer` blocks, statements, nested and anonymous layers, and `@import` with `layer`, `layer(name)` and `supports()`. A
  layer takes its place where it is first named in a sheet or a condition that applies; keyframes and font faces of one
  name follow the layers too.
- `var()` with fallbacks: properties in a cycle are invalid, and so is a substitution past 64 KiB of text, built
  through more than 32 nested references, or nested over 64 blocks and functions (the parser's own cap). Once an
  element's substitutions have built 1 MiB of text, or one restyle's 64 MiB (each rebuilt block counted as up to 12
  characters more, for its memory), the next ones are invalid too; a custom
  property that is one `var()` shares the value it names and adds nothing. An invalid value falls back to the
  property's inherited or initial value, as in Chrome. `env()` is substituted with it: the `safe-area-inset-*`
  variables are `0px`, and any other name takes its fallback.
- `@media` reads `CssMedia` (width, height, aspect ratio, orientation, `resolution`, `prefers-color-scheme`,
  `prefers-reduced-motion`, `hover`, `pointer`; plain, `min-`/`max-` and range forms); `@supports` answers from what
  the value grammar reads, and `selector()` from the selector parser. `link` elements and `@import` are loaded only by
  the page runtime; here they are reported. A restyle follows at most 256 `@import` rules, 16 deep, and the rest are
  reported. A restyle keeps at most 1,000,000 rules, one per selector of a block's
  rule; the rest are left out and reported.
- `@container` (`ContainerQuery`), with `container-type` (`normal`, `inline-size`, `size`), `container-name` and `container`:
  size features (`width`, `height`, `inline-size`, `block-size`, `aspect-ratio`, `orientation`; plain, `min-`/`max-` and range
  forms, with math functions and lengths of the container's font), `style()` of custom properties (set, equal, and ranges of
  numbers), `and`, `or`, `not`, a list of conditions, a name alone, and any nesting. A condition is asked of the nearest ancestor
  with its name that is contained on the axes it asks for, and a pseudo-element's of the element itself. `inline-size` contains
  the height of a container whose lines run down the page, and the query feature of that name asks for it. The container units
  are parts of the nearest such container's content box on each axis, else of the viewport; which of them `cqi` and `cqb` are of
  is said by the writing mode of the element that uses them. The engine keeps the sizes the last
  layout gave (`StyleEngine.Measured`) and makes again only the styles below a container that answers its descendants
  otherwise; a transition starts from what the last layout showed. Without a container there is no such work. As in Chrome a
  condition with a feature that is not known never holds, and it is reported: `scroll-state()`, a `style()` of another property
  than a custom one, and, unlike Chrome, `var()`, `inherit`, `unset` and `revert` in a `style()` value. As in Chrome sizes no
  more than 1/64 px apart are equal. `container-type: scroll-state` is not known: a declaration with it is left out. Custom properties are compared as they are written out
  again, so that `1.0` equals `1`, which it does not in Chrome.
- `direction` and `unicode-bidi`: `all` leaves both out, and no animation changes them. `dir="ltr"` and `dir="rtl"` are a hint
  below every rule of the page, except in SVG. `dir="auto"` and a `bdi` without `dir` take the direction of the first letter
  that has one (`ElementDirection`), and a change of the text asks again; a field asks its `value` attribute or its markup, not
  what was typed or set by a script. `ComputedStyle.Flow` says which way an element's lines run (`StyleFlow`), and
  `StyleEngine.HasFlow` whether any style so far ran from right to left.
- Logical and physical declarations of one side share a slot, so the later one wins. The direction decides the side, so an
  element that sets one cascades with its parent's first, and once more where its own differs. `inherit` takes the
  parent's value of the same physical side, as in Chrome. A page box's logical margins (`@page`) go by
  the direction of the root element, and not by that of `body`, as in Chrome.
- `text-align: match-parent` is the side the parent shows. Chrome knows it only as `-webkit-match-parent`, which is the same here.
- `@keyframes`: a finite animation that fills forwards shows its last keyframe (by direction and iteration count); any
  other shows the base style (D3). `!important` in a keyframe is ignored.
- Animations and transitions on a clock (`Motion`, `StyleEngine.Motion`, off unless the page runtime sets it): every animation
  longhand but `animation-composition` and timelines, a keyframe's own timing function, `cubic-bezier()`, `steps()` and
  `linear()`; `transition-*` with a way back that takes the time it ran, and `transition-behavior: allow-discrete`. Numbers,
  lengths with percentages, colours (premultiplied sRGB), transforms (pairs of functions, else matrices), shadows, positions,
  tracks and shapes with the same functions are interpolated; other values change halfway. What moves is cascaded again with
  the values between, so `em` and inheritance follow, and only children it reaches are styled again. At most 2,048 run at
  once; the ones past it are not run. Not done: custom properties in keyframes, `@starting-style`, transforms of different
  functions with a percentage (they change halfway), an `em` of a keyframe while the font size moves too (it is of the
  keyframe's own size), colours between in another space than sRGB.
- Computed values: font sizes with Chrome's keyword tables (13 px medium for `font-family: monospace` alone), weights
  with `bolder` and `lighter`, relative lengths in px, colours resolved (a value with `currentColor` keeps it, so an
  inherited shadow takes the child's colour), border and outline widths rounded down to whole device pixels of
  `CssMedia.DevicePixelRatio` (`1px` is `0.8px` at 1.25), flex and grid items and positioned
  boxes blockified. `ex` and `ch` are half an em until layout supplies the font's measures. Chrome 150 gives the same
  values for the 116 elements of `tests/Darkraise.Core.Tests/Css/Cascade/CssCascadeChromeCases.cs`.
- The parsed declarations of `style` attributes are kept by their text, up to 4,096 texts and about 16 MiB, then dropped
  and read again as they are needed.
- Elements under one parent style that match the same rules share one `ComputedStyle`, and so do their pseudo-elements.
  The styles of one restyle take at most 384 MiB; the elements left then share one style with `display: none`, reported. The engine follows the
  document's changes and restyles only the subtree a change reaches (its parent's, when a sibling combinator is in
  use; the whole document when a `:has()` is). What no selector can tell apart restyles nothing: an id, a class or another
  attribute none names, and `:hover`, `:active`, a focus state or `:target` on an element whose type, id, classes and
  attributes no selector with that state fits.
- A restyle compares each element's new style with its old one, the styles of its pseudo-elements too, and counts in
  `Versions` what the difference asks for: a new layout, the scrollable areas measured again (a transform that moves), or
  painting alone (colours, backgrounds, shadows, outlines, `opacity`, `visibility`, `z-index`, masks, blend modes, decorations). A property
  not known to be read after layout alone asks for a layout (`CssProperty.Impact`), as do an attribute layout may read, a
  text and an element that came or went.
- What the subset leaves out is recorded for the page report (D4): unknown properties and at-rules, unsupported
  values and selectors, sheets not loaded and invalid variables (`NotShown`), and D4's ignored properties,
  vendor-prefixed duplicates of a supported property in the same block, `@media print` and `@page` (`Ignored`).
- With `CssMedia.IsPrint`, `@media print` applies in place of `@media screen`, and `@page` rules give the size and the margins of the
  paper (`:first`, `:left`, `:right`; pages with names and margin boxes are left out).
