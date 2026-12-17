# Darkraise.Css

CSS for the webview renderer (`docs/dforge/plans/2026-12-17-webview.md`): syntax so far; values, selectors, the
cascade and computed style follow in the same namespace. It references only the BCL.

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
