# Darkraise.Scripting

The JavaScript engine of the webview renderer (`docs/dforge/plans/2026-12-17-webview.md`, D9 and D10). It references
only the BCL. The language is ECMAScript 2020 for classic scripts, without generators, modules, `with`, `eval`, tagged
templates, class fields or the syntax after ES2020; such syntax is a `SyntaxError` naming what is not supported.

## Parsing a script

`Scripting/Parsing` (internal, namespace `Darkraise.Scripting.Parsing`) is the front end: `ScriptParser.Parse` reads a
script into a syntax tree with resolved scopes, or returns the first error as a `ScriptError` with V8's wording and
the 1-based line and column (UTF-16 code units) where it was found.

```csharp
ParseResult result = ScriptParser.Parse("const total = items.reduce((sum, item) => sum + item.price, 0);");
ScriptProgram program = result.Program!;
ScriptError? error = ScriptParser.Parse("let a = ;").Error;
string where = $"{error!.Message} at {error.Line}:{error.Column}";
```

- The lexer reads one token at a time; the parser tells it where a `/` starts a regular expression and where a `}`
  continues a template. Arrow parameters and destructuring targets are read as expressions first and converted.
- Declarations are entered into scopes as they are read, with the early errors of redeclaration, strict mode and
  Annex B's allowances (`catch (e) { var e }`, duplicate sloppy parameters, legacy octal). A function declared in a
  block is block-scoped in sloppy code too: Annex B's extra var binding is not made.
- `ScopeResolver` then binds every identifier to its binding, or to none for a global, marks the bindings inner
  functions capture, makes `arguments` only where it is used, and marks where `this` is used and captured.

## Limits

`ScriptLimits` caps untrusted scripts; a script past a cap is refused whole with a `ScriptError` of kind `Limit`
(`RangeError`), and no cap throws.

| Cap | Default | Counts |
|---|---|---|
| `MaxSourceLength` | 16,777,216 characters | the script's length |
| `MaxNesting` | 128 levels | the parser's recursion and the syntax tree's height |

Because the tree's height is capped, every walk over it (scopes, the compiler) recurses at most 128 levels: a nested
function costs four or five levels, a left-to-right chain such as `a + b + c` or `a.b.c` one level per link, while
lists (array elements, statements, template parts) cost nothing. The parse checks its `CancellationToken` at every
token and throws `OperationCanceledException`.
