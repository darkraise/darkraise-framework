# Darkraise.Css

CSS for the webview renderer (`docs/dforge/plans/2026-12-17-webview.md`): syntax, values and selectors so far; the
cascade and computed style follow in the same namespace. It references only the BCL and `Darkraise.Text.Html`.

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
  `@keyframes` and `@import` are read by the later stages.

## Limits

`CssParseOptions.Limits` caps untrusted input, and no cap throws: `StyleSheet.LimitHits` names the caps reached.

| Cap | Default | Past it |
|---|---|---|
| `MaxSheetLength` | 8,388,608 characters | the rest of the sheet is ignored |
| `MaxRules` | 100,000 rules, nested ones included | the parse stops; the rules before it are kept |
| `MaxNesting` | 64 blocks and functions inside each other | a rule is left out; a simple block or function keeps no contents |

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
  initial value). Logical properties are aliases of the physical ones, since pages are horizontal and left to right.
  `transition*`, `will-change`, `contain` and the other D4 `Ignored` properties take any value and have no effect; a
  value holding `var()` waits for the cascade (`NeedsSubstitution`).
- Units: px, pt, pc, in, cm, mm, Q, em, rem, ex, ch, %, vw, vh, vmin, vmax (the dynamic, small and large viewport
  units as these), fr, deg, rad, grad, turn, s, ms. `calc()`, `min()`, `max()` and `clamp()` fold what they can (a
  sum of absolute lengths is one length); a product needs a number on one side, as in Chrome.
- Colours: hex, the 148 named colours, `transparent`, `currentColor`, the system colours (light and dark, as headless
  Chrome 150 gives them), `rgb()`/`hsl()` in both syntaxes, `hwb()`, `lab()`, `lch()`, `oklab()`, `oklch()`, and
  `color-mix()` in `srgb`, `srgb-linear`, `lab`, `oklab`, `xyz`, `xyz-d50` or `xyz-d65` (oklab when none is named).
  The legacy syntaxes round to 8 bits, alpha included, as Chrome stores them; `none` is zero; a colour outside sRGB
  is clipped when drawn.
- Chrome 150 accepts every value the tests list exactly where this grammar does
  (`tests/Darkraise.Core.Tests/Css/Values/CssChromeVerdicts.cs`), but for values outside D3: 3D transforms,
  `clip-path` shapes other than `inset()`, `subgrid`, `attr()` and `counter()` in `content`, gradient interpolation
  spaces, polar `color-mix()` spaces and the system fonts of `font`.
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
  :disabled :enabled`; pseudo-elements `::before ::after ::marker ::placeholder ::selection ::backdrop`, the legacy
  `:before` and `:after`. `::first-line`, `::first-letter` and `::-webkit-` names keep a rule valid and never match,
  as in Chrome; any other unknown name makes the selector invalid.
- Chrome 150 gives the same verdict and the same matches for every case of
  `tests/Darkraise.Core.Tests/Css/Selectors/CssSelectorChromeCases.cs`. Class and id compare with case, as in a
  document in no-quirks mode (the HTML parser keeps no quirks mode); the values of the HTML standard's listed
  attributes (`type`, `lang`, `rel`, …) compare without ASCII case.
- Outside a page no element is hovered, active, focused or targeted, and `:checked` reads the markup (`checked`,
  and an option's selectedness); the page runtime supplies them through the internal `SelectorContext`.
- `:scope` is the queried element, or the document's root element for a document, a style sheet and
  `CssSelector.Matches`; `&` outside a nested rule is `:scope`.
- Untrusted input is bounded: `:is()`, `:where()`, `:not()`, `:has()` and `of` lists nest 32 deep, and one complex
  selector holds at most 512 simple selectors, counted through its lists and `&`; past either it is invalid (a
  forgiving list drops the item). Descendant and sibling walks stop as soon as no candidate further up can match.
