# Darkraise.Scripting

The JavaScript engine of the webview renderer (`docs/dforge/plans/2026-12-17-webview.md`, D9 and D10). It references
only the BCL and `Darkraise.Text.Unicode`, itself BCL only. The language is ECMAScript 2020 for classic scripts and
modules, with import attributes, `await` at a module's top level, logical assignment (`??=`, `||=`, `&&=`), numeric separators, `BigInt`, class fields, private names and static blocks, and without
the rest of the syntax after ES2020; such syntax is a
`SyntaxError` naming what is not supported.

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
- A first line that starts with `#!` is a comment. A keyword spelled with an escape is a property name and nothing else.
- Declarations are entered into scopes as they are read, with the early errors of redeclaration, strict mode and
  Annex B's allowances (`catch (e) { var e }`, duplicate sloppy parameters, legacy octal). A function declared in a
  block of sloppy code is a `var` of the function around it too (`Parser.HoistFromBlocks`), which takes the function when the
  declaration is run.
- When a parameter has a default or a computed key, the body's declarations have a scope of their own inside the
  parameters', so a default never sees them; a body `var` of a parameter's name starts with the parameter's value. Such
  parameters are in their dead zone until they are bound, left to right.
- `with` has a scope of its own (`ScopeKind.With`), whose hidden binding holds the object. An identifier inside one knows the objects
  to ask before its binding (`Identifier.Objects`), the innermost first; every other identifier compiles as if there were no `with`.
- `ScopeResolver` then binds every identifier to its binding, or to none for a global, marks the bindings inner
  functions capture, makes `arguments` only where it is used, and marks where `this` is used and captured.

## Running a script

`ScriptEngine` holds one global environment; `Evaluate` parses, compiles and runs a classic script in it as one task
and returns the value of the last expression statement it ran, or a `ScriptError`: a syntax error before anything
runs (`Syntax`), an exception no `catch` handled (`Exception`, with the error's `name`, `message` and the place it was
made), the end of its time (`Timeout`) or of its memory (`Limit`). Scripts evaluated one after another share their
globals. Promise jobs wait in the engine until `RunMicrotasks` runs them all as one task; it then hands each promise
rejected with no handler, 1,000 at most, to `ScriptEngineOptions.UnhandledRejection`. An error's text (`ErrorOf`) comes from
stored properties alone: it runs no script, asks no proxy, never throws and has at most 100,000 characters. `Date` reads `TimeZone` and `WallClock` (the
system's when null).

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
  exceptions call. `for...of` and array patterns step an iterator kept in a register and close it on every way out
  but its own end.
- A class's instance fields and private methods are one function, its initializer, which the base constructor calls first
  and a derived one after `super()`; each static field and block is a function called once with the class. What they need
  of the class's evaluation (computed keys, private methods, the initializer itself) are hidden bindings of its scope, as
  is each private name (`#x`): a `PrivateName` made per evaluation, the key of a private element that `JsObject` keeps
  apart from its properties.
- A tagged template is a call whose first argument is its place's array of texts (`TemplateSite`), made once and frozen
  with its `raw`; an escape that means nothing leaves `undefined` there and is an error in any other template.
- `Scripting/Runtime` (internal) holds the values and the interpreter: `JsObject` keeps own properties in insertion
  order (array indices first), `JsArray` is dense with holes and turns sparse for a far index or an element with
  attributes, `ScriptFunction` is compiled code with the environment it closes over and, for a method, the object it was
  defined on (where `super.x` starts), `NativeFunction` a built-in. Calls from script to script, `new` and `super()`
  push heap frames in one dispatch loop; a built-in, a getter or a script's iterator calling back into script nests the
  loop. Errors come from `JsException`, pending until the interpreter places them.
- A function called or repeated 64 times runs on, not instruction by instruction, but as blocks (`Runtime/Trees`):
  `BlockBuilder` makes a `Block` of expression nodes and steps from the instructions at a place, when the function first gets
  there (`FunctionTree`). Between two blocks everything is in the frame's slots exactly where the instructions would have
  it, so exceptions, `finally`, limits and suspensions have one implementation, and an instruction without a node of its own
  is run by the interpreter from within the block (`InstructionStep`, `InstructionEnding`). `async` functions and generators
  stay with the instructions. A function that is one block, such as `(a, b) => a - b`, is computed without entering the
  loop, also from a built-in (`CallWhole`). To test the blocks, set `Interpreter.HotFrom` to 1 and run the suite: every
  function then runs on them from its first call.
- A plain object whose properties are all writable, enumerable and configurable, 32 at most, holds an `ObjectLayout` (the
  keys, shared by the objects made alike under one prototype) and an array of values; anything else gives it a
  `PropertyMap` of its own. A place in the code (`KeySite`) remembers the layout it met and where the value was, on the object or a
  prototype. A change of a prototype other than to a value raises `JsObject.s_inheritance`, which ends what was remembered:
  code that adds, removes or redefines a property calls `NoteChange`.
- What a node has evaluated is on the native stack, where the heap walk does not look. A node that evaluates another
  meanwhile, which may run a getter or a conversion, has the interpreter `Hold` it (`Expr.HidesAny` says when that is needed),
  so `MaxLiveBytes` counts it; an accessor or a conversion is called with `JsFunction.CallHeld` for the same reason. A
  `KeySite` names a layout by its number only: code keeps no object's data alive.
- An `arguments` object is the values of the call (`JsArguments.Whole`) until a script asks for more than an element or the
  length of it. `Interpreter.ExecuteCold` holds the frequent ones of the instructions that the loop leaves to others and may have no
  `JsValue` of its own: each one is room that .NET clears at the start of every call; what needs one goes to `ExecuteRare`.
- A frame that returned rests with its caller (`Frame.Idle`) for the next call of the same function. It holds nothing of
  the call, and a heap walk lets go of it.
- A string joined from others is a `JsRope`: it keeps its parts until something reads its text, so a page built with
  `html += row` copies each row once. A built-in iterator (`JsIterator`) is stepped directly, without result objects,
  while its `next` is the built-in one.
- Built-ins: `Object`, `Function`, `Array`, `String`, `Number`, `Boolean`, `Math`, `JSON`, `Symbol`, `Map`, `Set`,
  `WeakMap`, `WeakSet`, `WeakRef` (which keeps its target), `FinalizationRegistry` (which never calls back), `Reflect`, `Proxy`,
  `Promise`, `Date`, `RegExp`, `BigInt`, `Intl` (`NumberFormat`, `DateTimeFormat`, `PluralRules`, `RelativeTimeFormat`, `ListFormat`,
  `Collator`, `Locale` and `getCanonicalLocales`), the `Error` family with `AggregateError`, `structuredClone`, `parseInt`, `parseFloat`, `isNaN`, `isFinite`, the URI functions,
  `escape`, `unescape`,
  `globalThis`, `NaN`, `Infinity`, `undefined` and `console`. Each has every function of ES2020, and the later ones
  pages use: `at`, `findLast`, `findLastIndex`, `toReversed`, `toSorted`, `toSpliced`, `with`, `Object.hasOwn`,
  `Object.groupBy`, `Map.groupBy`, `replaceAll`, `isWellFormed`, `toWellFormed`, `Math.f16round` and the set methods
  (`union`, `intersection` and the others), `Promise.try` and `Promise.withResolvers`. Left out:
  `Symbol.isConcatSpreadable`, `Array.fromAsync`, the HTML methods of
  strings, `RegExp.prototype.compile`, `RegExp.$1` with its kin, `Intl.DisplayNames`, `Intl.Segmenter` and `Intl.DurationFormat`.
  Errors have V8's
  `stack` (their `toString` and the place they were made) and `Error.captureStackTrace`.
- Text as V8 gives it, in a process with invariant globalization: number formats round the double's exact value
  (`NumberConversions`, a radix's digits as V8 computes them), `toLocaleString` is that of `Intl`, case mapping is full
  (`SpecialCasing.g.cs`), `normalize` gives NFC and NFD from core's Unicode data (the compatibility forms are the
  canonical ones), and `localeCompare` compares as ICU's en-US collation at three levels, with the `numeric`,
  `sensitivity`, `ignorePunctuation` and `caseFirst` options (`CollationTable.g.cs`, for the Latin, Greek and Cyrillic
  letters, punctuation and common symbols; other characters by code point), and by the `kn` and `kf` keywords of its
  locale, which is checked and otherwise ignored. It reads both texts only up to their first difference. `node tools/webview/text_tables.mjs`
  writes both tables from Node (`--check` compares).
- `ArrayBuffer`, `DataView` and the typed arrays from `Int8Array` to `BigUint64Array` (`JsTypedArray`, `Realm.Buffers.cs`),
  whose bytes count as memory before they are there. A buffer is never resized, transferred, detached or shared. A host makes one with `Realm.NewBuffer` and a view on a part of it, a typed array
  or a `DataView`, with `Realm.NewView`.
- A `BigInt` is a `JsBigInt` around .NET's `BigInteger`, of at most 2^20 bits (V8 takes 2^30): a larger one is V8's `RangeError`. Its
  operators run beside the arithmetic of numbers: a node of the tree whose operand is not a number gets it from the interpreter's
  `Other`. `toLocaleString` only groups its digits, and `Intl.NumberFormat` formats the nearest number.
- A `Proxy` is a `JsProxy`, or a `JsFunctionProxy` for a target that is called; `ProxyTraps` asks the handler and checks its
  answer against the target. Code that walks a prototype chain by itself has to stop at an object that `IsProxy`, and one that asks
  whether a value is an array uses `IProxy.IsArray`.
- `Map` and `Set` keep insertion order; an iterator goes on past deletions and rebuilds, as V8's do. `structuredClone`
  copies plain data (objects as plain objects, arrays, buffers and their views, `Map`, `Set`, errors, primitive wrappers, `Date`,
  `RegExp`) and keeps shared
  values shared and cycles closed; anything else is a `DataCloneError`. What `transfer` names is copied too, and stays with its owner. The
  objects that a host gives `ToData` stand in the copy for those it gives `FromData` in their places: the ports of a message.
- `call`, `apply` and bound functions called from script push the frame of the function behind them, so recursion
  through them reaches `MaxCallDepth`; any other built-in that calls back nests the loop.
- `Object.freeze` and `Object.seal` keep an array dense. `ArraySorter` is a stable merge sort that asks up to 63 elements
  the same questions in the same order as V8, so a function that is no real comparison, `(a, b) => a > b`, leaves a
  short list as Chrome does; on a longer one the order can differ.
- `async` functions have a prototype of their own, V8's (`AsyncFunction`), and run on their own heap frame until an `await`; the frame then waits in the awaited promise's reaction and a
  promise job resumes it, so awaits need no native stack. Jobs run in V8's order, ticks included (`Realm.Promise.cs`,
  `JsPromise.cs`), and each is a `HeapItem` the heap walk sees, as is a waiting frame.
- Generators (`JsGenerator`, `Interpreter.Generators.cs`) run on the same waiting frames: `yield` leaves the frame in the
  generator's object, and a step pushes it on the frame that asks for one, a `for...of`, a `yield*` or a call of `next`,
  `throw` or `return`. Generators nested in each other therefore need no native stack and reach `MaxCallDepth`; only a
  built-in or a spread that steps one nests the loop. A `return()` leaves through the `finally` blocks around the `yield`
  as a return statement compiled there. A generator whose task was ended while it ran is over.
- Async generators (`JsAsyncGenerator`) queue the calls they have not answered yet, each counted with its promise. `for await`
  and an async `yield*` step sync iterables too, with their values awaited, in V8's order of jobs and closing the iterator
  of a rejected value. `Symbol.asyncDispose` and the methods of `Iterator.prototype` are not there.
- `RegExp` translates a pattern into .NET's (`RegExpTranslator`): every capture numbered as in JavaScript, `.`, `^`,
  `$`, `\b`, `\d`, `\w` and `\s` with JavaScript's sets, a backreference to a group that did not take part matching
  empty, code points under `u` and `v` (never half of a surrogate pair), `\p{…}`, Annex B's leniencies
  without `u`, modifiers (`(?i-s:…)`), one name for groups in different alternatives, and flags `dgimsuvy`. A literal's syntax is checked when its script is compiled, as V8 does; it is
  translated and built by .NET where it is first evaluated, so a literal too large for .NET is a `SyntaxError` thrown
  there. The `i` flag is translated into classes of JavaScript's own case table (`RegExpCase`), never .NET's. Where
  .NET would match differently, `RegExpMachine` matches in its place, a backtracking matcher with the standard's
  rules: a repetition of what can match nothing (`(a*)*`, `(.*)?`), a capture that can sit out an iteration
  (`(?:(a)|b)+`), a repeated capture in a repeated lookaround, a backreference inside the group it names or under `i`,
  `i` with `u`, a name that two groups have, and a property that is no general category of .NET's. It also takes over a pattern
  on which .NET's own matcher fails. `RegExpProperties` gives the sets of `\p{…}` from core's Unicode 16 tables
  (`Darkraise.Text.Unicode`): general categories, `Script`, `Script_Extensions` and the binary properties. The classes of `v`
  are computed into ranges and strings as they are read (`RegExpTranslator.Sets.cs`). Refused with a `SyntaxError`:
  `Changes_When_NFKC_Casefolded` and the properties of strings (`\p{RGI_Emoji}`). `match`, `matchAll`, `replace`, `search` and
  `split` go through the `Symbol.match` family, so a script's own `exec` or pattern object is used.
- `Date` keeps a time value in milliseconds with the standard's arithmetic; local time goes through the engine's
  `TimeZoneInfo`. `Date.parse` reads the ISO format and the forms V8's fallback reads most often (toString's and
  toUTCString's output, `March 5, 2024 2:30 PM`, `5 Mar 2024`, `2024/03/05`, `3/5/2024`), with the zones
  `EST` to `PDT`; V8's other guesses are NaN. `toLocaleString` and its kin are en-US as ICU writes them, with
  `dateStyle`, `timeStyle` and the component options but `era` and `dayPeriod`, which are ignored. `timeZone` takes any
  zone of the system by its IANA name in any letter case, or an offset (`DateZone`; on Windows without culture data, the
  zones of its table). `timeZoneName` names the North American zones and UTC; any other is `GMT+9`, and `GMT+09:00`
  where ICU's generic form has a name. The long form, which is also the name in a date's own text
  (`GMT+0700 (Indochina Time)`), has ICU's names for the zones of the table, and the offset for the rest. On
  Windows, whose zones span several countries, the name is that of the zone's main place: London's in Lisbon and Dublin,
  Bangkok's in Jakarta.
- `DateTimeFormat`, `NumberFormat` and the `toLocaleString` family write the languages of `IntlLocaleData.g.cs` (49 locales:
  English, German, French, Spanish, Italian, Portuguese, Dutch, Polish, Russian, Ukrainian, Czech, Slovak, Hungarian,
  Romanian, Bulgarian, Croatian, Greek, Turkish, Swedish, Danish, Norwegian, Finnish, Japanese, Chinese, Korean, Vietnamese,
  Indonesian, Hindi and Hebrew, with the regions that differ), which `node tools/webview/intl_locales.mjs` writes from Node's
  ICU (the Unicode CLDR's data): a pattern for each choice of fields. `IntlLocale` finds the first locale asked for that is
  known; without one the text is en-US, and `resolvedOptions().locale` names the one it is in. A format that asks for what is
  known in English alone is en-US whole: a time zone's name (also `timeStyle` `long` and `full`), compact and
  scientific notation and a currency's name. `formatRange` of another language writes both ends in full. A locale's `u`
  extension is read for the hour cycle and not told back.
- `Intl.NumberFormat` has the styles `decimal`,
  `percent` and `currency` (thirty-one currencies by symbol, any by code), fraction and significant digits, grouping, sign
  display, `roundingMode`, `roundingPriority` and `trailingZeroDisplay` (not `roundingIncrement`), and `compact`, `scientific` and `engineering` notation, rounding the value's shortest digits, half away
  from zero unless asked otherwise.
- `PluralRules` has the rules of the same languages (`PluralForms.cs`); `RelativeTimeFormat`, `ListFormat` and `Collator` are
  en-US whatever locale is asked, and `resolvedOptions().locale` says so.
  `DateTimeFormat` takes the options `toLocaleString` does (they share `DateTimeFormatOptions`), with every `hourCycle`,
  `formatToParts`, `formatRange` and `formatRangeToParts`; its `resolvedOptions().timeZone` is the engine's zone or the
  one asked for, under the name V8 has for it (`America/New_York` for `US/Eastern`, `Asia/Calcutta` for
  `Asia/Kolkata`; `DateZone.Links.cs`), and a name the system lacks is read by any other of its zone. `PluralRules` has both types,
  `RelativeTimeFormat`, `ListFormat` and their parts are whole, and `Collator` compares as `localeCompare` does. A
  range of a weekday with an hour alone, and components ICU has no pattern for (a year with a day, an hour with
  fractional seconds alone), can read differently.
- `arguments` and the parameters are one variable in sloppy code (`JsArguments`) where the function itself assigns to a parameter or
  to an element of `arguments`; one that another function assigns to changes no parameter. A function's `caller` and `arguments` are null for a sloppy function, also
  while it runs, when V8 gives them, and refused for any other.
- Identifiers take the Unicode version of .NET (16 in .NET 11), and so do the names of capture groups.

## Engines whose scripts share objects

A page and the blank frames that it made hold each other's objects. Their engines are then siblings (`new ScriptEngine(options, sibling)`,
internal): each has a `Realm` with its own globals and built-in objects, and both have one `Agent`. One task runs at a time, whichever
engine began it, with one deadline, one heap with its caps, one queue of promise jobs, one depth of nested built-ins, and one end:
what stops one for good stops both. The well-known symbols and those of `Symbol.for` are the same.

- Each realm has an `Interpreter`, which runs the frames of its own functions alone. A call, a `new` or a step of a generator that
  meets a function of another realm nests the other's loop, so calls back and forth reach 64 levels. Code that pushes a frame
  compares `function.Realm` first. `Agent.Running` is the interpreter of the innermost loop: where an error stands, and whose steps
  are counted.
- The heap walk starts from each realm of the agent. `LeaveAgent` takes one out whose page is gone; from then on what it holds counts
  for as long as something else leads to one of its functions (`Realm.Root`), or one of them runs.
- A promise job runs for the realm that left it, whichever engine runs the jobs, and a rejection that nobody took is told to
  the realm that made it.
- `Realm.GlobalThis` is what scripts have as the global object, which a host may replace by an object that stands for it.

## Modules

`import` and `export` in all their forms, `import()` also from classic scripts and handlers, `import.meta` with `url` and
`resolve`, JSON modules, cycles, live bindings and `await` at the top level, as ECMA-262 has them. The engine knows no address
and reads nothing. A host gives it an `IModuleHost` (internal, `ScriptEngineOptions.ModuleHost`):

- `Resolve(specifier, referrer)` names the address a specifier stands for, or refuses it with the text of a `TypeError`. The
  referrer has the address of the module that imports, null for a classic script or a handler, and the `Origin` the host gave
  the engine with that text. An import map and a page's base address belong here. It must answer the same each time.
- `Fetch(request)` asks for the text at an address, once for each address and type (`JavaScript`, `Json`). The host answers with
  `request.Complete(text, finalAddress, origin)`, `request.Complete(code)` with what `ScriptCode.ReadModule` made of a long text on
  another thread, or `request.Fail(message)`, at once or later, on the engine's thread, and then
  calls `RunMicrotasks` unless a script runs (`IsBusy`). The final address is `import.meta.url` and what the module's own
  specifiers are resolved against; the one asked for stays the module's key. `request.Referrer` is the first import that asked,
  and `request.Tag` what the host gave `LoadModule` or `PreloadModule`.

A host's own entries are on `ScriptEngine` (internal, `ScriptEngine.Modules.cs`):

| Member | For |
|---|---|
| `LoadModule(address, tag, done)` | `<script type=module src>`: loads and links the module with all it needs |
| `LoadModuleText(text, address, origin, done)` | an inline module, which has no key; the address is what its imports resolve against |
| `PreloadModule(address, type, tag)` | `modulepreload`: that text alone |
| `RunModule(module, failed)` | runs what `done` was given, in the host's order; a second run gives what the first ended with |

- `done` gets a `ScriptModule` or a `ModuleFailure`: the error for the report, the address of the file that failed and whether
  its text never came (`IsFetch`). It can come before the call returns, and while a script runs. An address that failed stays so, as
  in Chrome. A script learns of a missing text only by the address it asked for.
- Whoever asks for a module that is loading waits for the one load of it. What a load has met counts to the memory, and all that wait at
  once meet at most 2,000,000 modules together.
- Without a host a module that imports is refused (`ScriptError.IsImport`), and each `import()` is rejected.
- A module's text is compiled to one function (`FunctionTemplate.IsModule`) whose first call, when it is linked, makes its
  environment and its functions and waits (`InitialYield`); running the module resumes that frame once. It is async only when `await`
  stands at its top level, so a module without one runs as blocks like any function. What it exports lives in the one
  environment; an import is an instruction of its own (`LoadImport`), which reads the slot of the other module's environment
  through the script's `ModuleImports`. No other variable knows of modules.
- `Runtime/Modules`: `ModuleLoader` keeps the entries, `ModuleGraphLoad` gets a graph (LoadRequestedModules), `ModuleResolver` finds
  what a name stands for and links, `ModuleEvaluation` runs modules in the standard's order, `ModuleNamespace` is the
  object of `import * as`.
- An engine asks for at most 10,000 modules. A module counts to the heap with its text, and what a limit ended while it ran is a
  `RangeError` for each later import. One whose text the host had not (`Fail`) is not kept, and is asked for again when it is named again.

## Code from text

Scripts make code of text with `eval` and with the constructors of the four kinds of function, once the host allows it:
`ScriptEngineOptions.CodeFromText` (internal) is asked before each text and gives the exception that refuses it, or null. Without
one every text is refused with a `TypeError`, and there is no `eval`. `Runtime/Realm.TextCode.cs` has all of it.

- A text is read, compiled and run within the task that made it: its steps, its memory, its nesting and its length are held to the same
  limits, and the lexer takes a step for every 256 characters. Nothing is cached. `KeptCode` counts the text, its instructions, the
  strings and names cut out of it and the blocks made of them for as long as a function, a frame or an error of it can be reached,
  and the rest is let go. It holds the place where it was made as numbers, so functions that make each other hold no chain.
- It is in the name of the script that made it (`ScriptSource.Origin`), or of `ScriptEngineOptions.OriginOfUnasked` where no script
  runs, as when a timer calls `eval` itself. An error in it is placed by the line and column of the text
  (`ScriptError.IsInMadeCode`), and its `stack` says where the text became code.
- The parameters and the body of `new Function` are each valid by themselves. `toString` gives V8's text.
- A call `eval(...)` by that name is a direct eval if the name stands for the built-in function when it runs. Such a call keeps all
  scopes around it findable: their variables live in environments, and the call has an `EvalSite` that says where each one is.
  Functions without such a call around or inside them compile as before. The code runs as a function of its own on the heap frames, so
  evals in each other need no native stack.
- What a sloppy direct eval declares with `var` or as a function in a function is a property of an object that only names see, asked
  as that of a `with` is; `delete` takes it away again. In strict code, and for `let`, `const` and `class`, the names end with the text.
- The order in which a `with` asks a proxy is V8's, which differs from the standard's in a few places (`expectations.txt`).
- Known differences from V8: `new Function('', '}), (function(){')` is refused with another message, as is
  `yield await 1` as the body of an async function.

## Conformance

`Test262Tests` runs the part of [test262](https://github.com/tc39/test262) this engine claims: the files of
`test/language` and `test/built-ins`, in sloppy and strict code as their front matter asks, one engine for each,
and its modules. The suite is never committed: `python3 tools/webview/conformance_suites.py test262` fetches it at a pinned commit into
`artifacts/tools/test262`, and without it the test skips, as it does in CI. `expectations.txt`
(`tests/assets/verification/webview/test262`) names the features and folders not claimed, and how many files of each folder fail
and why: 36,946 pass and 300 fail, 124 of them in Node 24 too. The test fails on a count that rises or falls.
`DARKRAISE_TEST262_ONLY=<path prefix>` runs a part of it, and `DARKRAISE_CONFORMANCE_REPORT=<folder>` writes each failure
with its message.

## Limits

`ScriptLimits` caps untrusted scripts, and no cap throws. A script too long or too deeply nested is refused whole, and
one past its memory is ended, with a `ScriptError` of kind `Limit` (`RangeError`); one past its time gives `Timeout`.

| Cap | Default | Counts |
|---|---|---|
| `MaxSourceLength` | 16,777,216 characters | the script's length |
| `MaxNesting` | 1,024 levels | the parser's recursion and the syntax tree's height |
| `TaskTimeout` | 1 second | one task's time on the engine's clock, read about every 4,096 instructions |
| `MaxTaskAllocation` | 256 MiB | what one task allocates, still in use or not, until it is given back (below) |
| `MaxLiveBytes` | 512 MiB | what the scripts can still reach, measured when half of what it leaves was allocated since, an eighth of the cap at least |
| `MaxCallDepth` | 5,000 calls | functions running inside each other, the script's top level included |

- A task past its time or a memory cap is ended with no `catch` or `finally` of the script running, and the engine
  stays usable; past `MaxLiveBytes` it is stopped for good: `StoppedBy` holds the error and every later task gives it.
- An exception that is no script's (a fault of the engine, or of a host function a script called) ends the task and stops
  the engine the same way, with a `ScriptError` of kind `Internal` at the place the script was, and its full text goes to
  `Console`. The test processes turn that off (`ScriptEngine.ContainsFaultsByDefault`), so that a fault fails its test.
  A failed allocation (`OutOfMemoryException`) does so everywhere, as a `Limit`; one in a layout that no script forced stops the
  page (`WebPage.Bounded`), and a file that the page reads in the background without memory for it counts as one that could
  not be read (`PageFiles.Make`).
- A script sees the other caps as a `RangeError` it can catch: `MaxCallDepth`, 64 levels of a built-in calling back
  into script and 256 built-ins running inside each other (`Maximum call stack size exceeded`), strings of 2^26 code units (`Invalid string length`) and dense
  arrays of 2^24 elements (`Invalid array length`).
- Memory is counted by `Heap` at an estimated size, within a fifth of .NET's own on ordinary data. Every `HeapItem`
  (objects, environments, ropes, iterators) counts itself when it is made, and element and property storage as it
  grows, on the heap of the task the thread runs. `Trace` visits what an item refers to; a new kind of item, and a new
  root in `Realm.Trace`, must report everything it holds, or it is held uncounted.
- When the live memory is measured and only script runs (`Interpreter.HidesNothing`: no built-in, no nested loop, no text of
  an `eval` being read), all that
  the task holds was counted and the rest is garbage, so its allocation counts from nothing again, up to eight times the
  cap in all: a clock that stands still ends no loop. Past half of the cap the measurement is made for that alone.
- What a built-in holds only while it runs, such as the array `map` is filling, is counted against the task but not seen by
  the walk, so for that time a script can hold up to `MaxTaskAllocation` more than `MaxLiveBytes`.
- `JSON.parse` and its reviver keep their own stacks, so data of any depth reads. `JSON.stringify` and `structuredClone`
  recurse to a depth of 256 (`Maximum call stack size exceeded`), and a cycle is a `TypeError` for `JSON.stringify` alone.
- `RegExpMachine` counts a step for each of its instructions and its backtracking stack as it grows, so a pattern it
  matches ends at the deadline or the allocation cap, on no native stack.
- Any other regular expression matches with .NET's match timeout set to the task's time left, rounded down to a power of two
  milliseconds (one .NET `Regex` per such step, made when needed), so a catastrophic pattern ends its task as a
  deadline does. Patterns nest at most 256 groups deep and hold at most 65,536 characters (1 Mi once
  translated, checked as the translation is made). The 64 most recent patterns are kept translated. A pattern's
  translation and built `Regex`es (64 bytes a character each) are counted as its task makes them and held by its
  `RegExpProgram`, which the RegExp and the realm's cache keep. What .NET allocates on top as it builds one is
  counted first (`RegExpTranslator.Join`): it joins characters that are not plain letters or digits one at a time, and
  makes the set of characters each place of some alternatives can hold one alternative at a time, copying what it has
  so far, so a pattern of 30,000 different ones would allocate gigabytes. Lists of a few thousand words stay far below
  the task's cap. A match reserves what it can hold before it
  starts: 16 bytes for each backtracking entry .NET can push (one at each alternation, capture, lookaround and
  iteration of a repeated atom, one for a repeated character or class, and for any other atom one at each group,
  alternative and quantifier of the .NET text it is translated to, as `.` under `u`, `\b` and backreferences are), and 48 for each capture group (which .NET
  records at each repetition), for each iteration a node can make: one for each character of the text and one more,
  times the counts of repeated atoms that can match nothing (`(?:a?){1000}` iterates a thousand times on an empty text);
  once for the largest text each `Regex` has matched, since .NET keeps its backtracking memory for the next match.
  After it, the captures it kept are charged at 12 bytes each (at least its length for each group), and each group's
  value as a string. Captures a match backtracked out of are not charged: garbage, bounded by the task's time.
- Promise jobs run as one task: `RunMicrotasks` is held to `TaskTimeout`, and an `await` loop that never ends is ended
  there.
- A built-in that loops over a script's data calls `Heap.Step` for each element, or once with their number, and one that
  makes a string calls `Heap.Allocate` first: that is what keeps one instruction from outrunning the caps.

- A script must not end the host's process by overflowing the native stack, which .NET cannot catch. Besides those caps,
  what recurses over a script's text or data (the parser, `ScopeResolver`, the compiler, the pattern translator,
  `JSON.stringify`) calls `Interpreter.EnsureStack` at each level and gives the same `RangeError` (a pattern: "too
  large") when the stack is short. A built-in starts only with `Interpreter.StackReserve` bytes left, which a host sets
  for work of its own that does not check; `NativeStack.Has` measures more.

Because the tree's height is capped, every walk over it (scopes, the compiler) recurses at most `MaxNesting` levels, and
`DeepCode.Read` sees to the stack: the caller's reads scripts of up to 128 levels, and a deeper one, or one that finds the
stack short, is read again from the start on a thread of its own with 16 MiB while the caller waits. What reads text of a
script goes through it, whole, so that nothing of a deep tree is left to walk outside. How deep a script may be therefore
depends on neither the thread nor what already runs on it. Calls among script functions take no native stack. A nested function costs four or five levels, a left-to-right chain such as `a + b + c` or `a.b.c` one level per link, while
lists (array elements, statements, template parts) cost nothing. The parse checks its `CancellationToken` at every
token and throws `OperationCanceledException`.
