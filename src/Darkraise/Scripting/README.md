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

## Running a script

`ScriptEngine` holds one global environment; `Evaluate` parses, compiles and runs a classic script in it as one task
and returns the value of the last expression statement it ran, or a `ScriptError`: a syntax error before anything
runs (`Syntax`), an exception no `catch` handled (`Exception`, with the error's `name`, `message` and the place it was
made), or the end of its time (`Timeout`). Scripts evaluated one after another share their globals.

```csharp
var lines = new List<string>();
var engine = new ScriptEngine(new ScriptEngineOptions { Console = (level, text) => lines.Add(text) });
ScriptResult result = engine.Evaluate("const owners = [{ name: 'Mara' }]; console.log(owners[0].name); owners.length");
double count = result.Value.AsNumber();
ScriptError error = engine.Evaluate("owners[1].name").Error!;
string report = $"{error.Name}: {error.Message} at {error.Line}:{error.Column}";
```

- `Scripting/Compiling` (internal) turns the tree into bytecode for a stack machine (`OpCode`, `FunctionTemplate`).
  A binding no inner function captures lives in its frame's registers; captured ones live in an environment per scope
  that has any, and a captured `let` of a `for` loop gets a fresh environment per iteration. Program-level `var` and
  function declarations are properties of the global object; program-level `let`, `const` and `class` share one
  global lexical environment across scripts. A `finally` block is a subroutine that normal exits, jumps out and
  exceptions call.
- `Scripting/Runtime` (internal) holds the values and the interpreter: `JsObject` keeps own properties in insertion
  order (array indices first), `JsArray` is dense with holes and turns sparse for a far index or an element with
  attributes, `ScriptFunction` is compiled code with the environment it closes over, `NativeFunction` a built-in.
  Calls from script to script push heap frames in one dispatch loop; a built-in calling back into script nests the
  loop. Errors come from `JsException`, pending until the interpreter places them.
- Built-ins so far: `Object` (`hasOwnProperty`, `toString`, `valueOf`), `Function` (which refuses code from strings),
  `Array`, the `Error` family with `toString`, `globalThis`, `NaN`, `Infinity`, `undefined` and `console`.
- Not yet: classes, getters and setters, destructuring, spread, `for...of`, `async`, regular expressions; such a
  script is refused with a `SyntaxError` saying so. `arguments` is never mapped to the parameters.

## Limits

`ScriptLimits` caps untrusted scripts; a script past a cap is refused whole with a `ScriptError` of kind `Limit`
(`RangeError`), and no cap throws.

| Cap | Default | Counts |
|---|---|---|
| `MaxSourceLength` | 16,777,216 characters | the script's length |
| `MaxNesting` | 128 levels | the parser's recursion and the syntax tree's height |
| `TaskTimeout` | 1 second | one task's time on the engine's clock, read every 4,096 instructions |

Two caps are fixed: 400 frames of script calls, and 64 levels of a built-in calling back into script; past either a
script gets a catchable `RangeError` (`Maximum call stack size exceeded`). A task past its time is ended with no
`catch` or `finally` of the script running, and comes back as a `Timeout` error; the engine stays usable. Strings are
capped at 2^26 code units (`RangeError: Invalid string length`).

Because the tree's height is capped, every walk over it (scopes, the compiler) recurses at most 128 levels: a nested
function costs four or five levels, a left-to-right chain such as `a + b + c` or `a.b.c` one level per link, while
lists (array elements, statements, template parts) cost nothing. The parse checks its `CancellationToken` at every
token and throws `OperationCanceledException`.
