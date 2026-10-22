# Script Builtin Metadata and the Builtin Token Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give every `ScriptBuiltin` a return type, typed parameters and bilingual descriptions extracted from the three RScript reference sources, and give the framework's code editors a `TokenKind.Builtin` that colours known builtin names without the tokenizers ever referencing the game library.

**Architecture:** `tools/extract-script-builtins.py` grows three optional inputs — the Russian `Script functions list.txt` (descriptions and per-argument text), RScript's `cfg.txt` `Function {}` block (return types and argument types), and a committed JSON side file holding the English column — and emits a richer `ScriptBuiltins.Generated.cs` whose entries carry `ReturnType`, `Parameters`, `DescriptionEn`, `DescriptionRu` and `EnglishVerified`. `ScriptBuiltin` computes a `Signature` string from those. On the UI side, `SyntaxTokenizers` gains a process-wide name registry (`RegisterKnownNames`) that `SrScriptTokenizer` and `SrConfigTokenizer` consult; the modder registers the 647 names at startup, so `Darkraise.Win32UI` keeps its zero references to `Darkraise.Games.SpaceRanger`.

**Tech Stack:** .NET 10 (`net10.0` for `Darkraise`, `net10.0-windows` for `Darkraise.Win32UI` and the test project), C# with nullable and file-scoped namespaces, Python 3 (`python`, no third-party packages) for the extractor, xUnit 2.9.3 tests in `tests/Darkraise.Tests`, csharpier 1.2.6 (global tool).

**Spec:** `D:\Repositories\Personal\darkraise-framework\docs\superpowers\specs\2026-09-02-script-builtin-metadata-and-builtin-token-design.md` — the whole document. The consumer half (hover, completion, signature help) is the modder's plan `D:\Repositories\Personal\darkraise-modder\docs\superpowers\plans\2026-09-02-script-builtin-help.md` and is out of scope here.

## Global Constraints

- Branch: `feat/script-builtin-metadata` off local `master` in `D:\Repositories\Personal\darkraise-framework`. Create it before Task 1: `git checkout -b feat/script-builtin-metadata master`.
- Do not modify anything under `D:\Repositories\Personal\darkraise-modder` from this plan.
- The three reference inputs are **not** vendored into the repository. Their absolute paths, verified 2026-09-02:
  - `D:\Repositories\Personal\Space-Rangers-Universe-Sources\aScriptFun.pas` — CP1251, LF endings, 15,997 lines.
  - `D:\Repositories\Personal\Space-Rangers-Universe-Sources\Script functions list.txt` — **UTF-16 LE with BOM**, LF endings (no CR at all), 5,630 lines.
  - `D:\Games Modding\SRHD\_tools\RScript_4.15f\cfg.txt` — **CP1251**, CRLF endings; the `Function {` block opens at line 58 and closes at line 124, holding exactly 65 rows.
- Names the extractor produces are exactly the names `aScriptFun.pas` registers (647 today). A name that appears in the Russian list or in `cfg.txt` but is not registered is dropped — matching is **case-sensitive and exact** (the list has both `Rnd` and a separate lowercase `rnd`; only `Rnd` is registered, and `ScriptBuiltins.Find` is case-insensitive, so a case-insensitive match would let `rnd`'s text overwrite `Rnd`'s).
- Exact type names other tasks and the modder plan depend on, all in namespace `Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang`:
  - `public sealed record ScriptBuiltinParameter(string Name, string? Type, string? DescriptionEn, string? DescriptionRu, bool Optional);`
  - `public sealed record ScriptBuiltin(string Name, int MinArity, int MaxArity)` with the existing `ArityKnown`, `ArityIsFixed` plus `string? ReturnType`, `IReadOnlyList<ScriptBuiltinParameter> Parameters` (default `[]`), `string? DescriptionEn`, `string? DescriptionRu`, `bool EnglishVerified`, and computed `string Signature`.
  - `ScriptBuiltins.All`, `ScriptBuiltins.ByName`, `ScriptBuiltins.Find`, `ScriptBuiltins.ArityText` — unchanged.
- `TokenKind.Builtin` lives in namespace `Darkraise.Win32UI.Controls.CodeHighlighting`; `SyntaxTokenizers.RegisterKnownNames(CodeLanguage language, IReadOnlySet<string> names, StringComparer comparer)` is public, process-wide and idempotent (a second call for the same language replaces the set).
- `Darkraise.Win32UI` must keep having **no** reference to `Darkraise.Games.*`. The tokenizers classify against the registry only; nothing in `src/Darkraise.Win32UI` may `using Darkraise.Games...`.
- `KeywordCompletionProvider` is not touched by this plan.
- Analyzer DRUI020 (hardcoded theme literal) is an **error** in `Controls/**` and `Builder/**`: literals passed to `Color`/`Padding`/`Margin`/`CornerRadius` constructors fail the build. The new syntax hue therefore lands as a `[ThemeExempt("reason")]` `private static readonly Color` field in `SyntaxTheme.cs`, exactly the way `DarkBracketColors`/`LightBracketColors` already do.
- Repo rules: file-scoped namespaces, `Nullable enable`, usings placed **after** the namespace declaration (the convention in every `CodeHighlighting` file), comments only where the WHY is non-obvious and never referencing this plan or a task, English only.
- Format with the global `csharpier format .` — **never** `dotnet csharpier` (there is no tool manifest; it fails). Run `dotnet build-server shutdown` after every `dotnet build` or `dotnet test` so no compiler servers linger.
- Commit subjects `<type>(<scope>): <subject>`, at most 50 characters, imperative, no period. **No trailer lines of any kind** (no `Claude-Session`, no `Co-Authored-By`).

---

## Test harness

Run everything from `D:\Repositories\Personal\darkraise-framework`. The test project builds `Darkraise` and `Darkraise.Win32UI` itself, so a separate solution build is not needed per task; the solution build runs once at the end of the plan.

```powershell
# One test class (fast, ~1-2 min including the incremental build). Always follow with the shutdown.
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptBuiltinsTests"; dotnet build-server shutdown

# Several classes at once
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SrScriptTokenizerTests|FullyQualifiedName~SrConfigTokenizerTests"; dotnet build-server shutdown

# The extractor golden (no .NET involved)
python tools/test-extract-script-builtins.py

# Full solution build + full suite (end of plan)
dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown
dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown

# Format before every commit
csharpier format .
```

Give each `dotnet test` invocation a 10-minute timeout in the tool call.

Conventions these tests rely on (all verified 2026-09-02):

- `Darkraise.Tests` has `ImplicitUsings enable` plus `<Using Include="Xunit" />`, so `Assert`, `System.Linq` and `System.Collections.Generic` need no using directive. `Nullable` is enabled, and xUnit 2.9.3's `Assert.NotNull` carries `[NotNull]`, so narrowing a `ScriptBuiltin?` with `Assert.NotNull(x)` satisfies the compiler.
- Win32UI test classes that touch `ThemeManager` carry `[Collection("ThemeManager")]` and call `ThemeManager.Initialize(...)` — `SyntaxTokensTests` and `SyntaxThemesTests` do. Tokenizer test classes (`SrScriptTokenizerTests`, `TokenizerSemanticTests`, `TokenizerInvariantTests`) do **not**, because tokenizers never read the theme; the new `SrConfigTokenizerTests` follows them and carries no collection attribute.
- `Tok` (`tests/Darkraise.Tests/Win32UI/CodeHighlighting/TokenizerTestHarness.cs`) is the shared helper: `Tok.KindOf(lang, line, fragment)` returns the `TokenKind` of the token covering the first occurrence of `fragment`; `Tok.Line`, `Tok.Document`, `Tok.KindInDoc` and `Tok.AssertInvariants` round it out.
- **The name registry is process-wide, so registrations from one test class are visible to every other class in the run.** The names registered below (`Dist`, `StarShips` for `SrScript`; `Hull` for `SrConfig`) were checked against every existing tokenizer assertion — `TokenizerSemanticTests` asserts SrConfig `Desc`/`Priority`/`ABMap`, `SrScriptTokenizerTests` asserts `GRun`, and `TokenizerSamples.SrScript` uses `InventNewCustomWeapon`, `newarray`, `ShipIsTakeoff`, `Player`, `DAnswer`, `CT`. None collides. Keep it that way when adding names.
- The repo has **no** existing verification of generated files (no CI step, no round-trip test) — `ScriptBuiltins.Generated.cs` is simply committed. Task 2 introduces the first one, a Python golden runner, and the plan keeps it Python-side because the extractor is Python and the inputs are not vendored.

---

### Task 1: `ScriptBuiltinParameter`, the metadata members and `Signature`

Adds the record shape every later task and the modder's plan compile against. No data changes yet: `ScriptBuiltins.Generated.cs` keeps producing the three-argument `new("Name", min, max)` entries, which still bind because every new member is init-only with a default.

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.cs:1-18` (usings and the `ScriptBuiltin` record)
- Test: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs` (create)

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `public sealed record ScriptBuiltinParameter(string Name, string? Type, string? DescriptionEn, string? DescriptionRu, bool Optional);`
  - `ScriptBuiltin.ReturnType` (`string?`, init), `ScriptBuiltin.Parameters` (`IReadOnlyList<ScriptBuiltinParameter>`, init, default `[]`), `ScriptBuiltin.DescriptionEn` / `DescriptionRu` (`string?`, init), `ScriptBuiltin.EnglishVerified` (`bool`, init), `ScriptBuiltin.Signature` (`string`, computed on every read, never cached).
  - Signature grammar: `"{ReturnType} "` when `ReturnType` is non-empty, then `Name`, then `(`, then the parameters joined with `", "`, then `)`. A parameter renders as `"{Type} {Name}"` when `Type` is non-empty and `"{Name}"` otherwise, wrapped in `[` `]` when `Optional`. Example: `int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)`; `ChangeState(a, [b])`.
  - Tasks 2-5 emit this shape; Task 5 asserts it over the real table; the modder's plan consumes `Signature`, `Parameters`, `ReturnType`, `DescriptionEn`, `DescriptionRu`, `ScriptBuiltinParameter.Name/Type`.

- [ ] **Step 1: Create the branch**

```powershell
cd D:\Repositories\Personal\darkraise-framework
git checkout -b feat/script-builtin-metadata master
```

- [ ] **Step 2: Write the failing tests**

Create `tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs`:

```csharp
namespace Darkraise.Tests.Games.SpaceRanger;

using Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

public sealed class ScriptBuiltinsTests
{
    [Fact]
    public void ANewBuiltinHasNoMetadataAndAnEmptySignature()
    {
        var builtin = new ScriptBuiltin("GRun", -1, -1);

        Assert.Null(builtin.ReturnType);
        Assert.Null(builtin.DescriptionEn);
        Assert.Null(builtin.DescriptionRu);
        Assert.False(builtin.EnglishVerified);
        Assert.Empty(builtin.Parameters);
        Assert.Equal("GRun()", builtin.Signature);
    }

    [Fact]
    public void ATypedBuiltinRendersItsReturnTypeAndTypedParameters()
    {
        var builtin = new ScriptBuiltin("Dist", 2, 2)
        {
            ReturnType = "int",
            Parameters =
            [
                new("a", "<Ship,Place,Star,Planet>", "the first object", "первый объект", false),
                new("b", "<Ship,Place,Star,Planet>", "the second object", "второй объект", false),
            ],
        };

        Assert.Equal("int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)", builtin.Signature);
    }

    [Fact]
    public void AnOptionalParameterIsBracketedAndAnUntypedOneShowsItsNameAlone()
    {
        var builtin = new ScriptBuiltin("ChangeState", 1, 2)
        {
            Parameters = [new("a", null, null, null, false), new("b", null, null, null, true)],
        };

        Assert.Equal("ChangeState(a, [b])", builtin.Signature);
    }

    [Fact]
    public void AnEmptyTypeIsTreatedAsNoTypeAndAnEmptyReturnTypeIsOmitted()
    {
        var builtin = new ScriptBuiltin("Rnd", 2, 3)
        {
            ReturnType = "",
            Parameters = [new("min", "", null, null, false), new("max", "", null, null, false)],
        };

        Assert.Equal("Rnd(min, max)", builtin.Signature);
    }

    [Fact]
    public void MetadataDoesNotDisturbTheExistingArityMembers()
    {
        var builtin = new ScriptBuiltin("ShipMoney", 1, 2)
        {
            ReturnType = "int",
            DescriptionEn = "Returns or sets a ship's current money",
            DescriptionRu = "возвращает или устанавливает текущее количество денег корабля",
            EnglishVerified = true,
            Parameters = [new("a", "<Ship>", "the ship", "корабль", false), new("b", "int", "the amount", "количество", true)],
        };

        Assert.True(builtin.ArityKnown);
        Assert.False(builtin.ArityIsFixed);
        Assert.Equal("1-2 arguments", ScriptBuiltins.ArityText(builtin));
        Assert.True(builtin.EnglishVerified);
        Assert.Equal("int ShipMoney(<Ship> a, [int b])", builtin.Signature);
    }

    [Fact]
    public void TwoBuiltinsWithTheSameMetadataStayEqualAfterReadingTheSignature()
    {
        var first = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };
        var second = new ScriptBuiltin("Dist", 2, 2) { ReturnType = "int", Parameters = [new("a", "<Ship>", null, null, false)] };

        _ = first.Signature;

        Assert.Equal(first.ReturnType, second.ReturnType);
        Assert.Equal(first.Signature, second.Signature);
    }
}
```

- [ ] **Step 3: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptBuiltinsTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0246: The type or namespace name 'ScriptBuiltinParameter' could not be found` and `CS0117: 'ScriptBuiltin' does not contain a definition for 'ReturnType'`.

- [ ] **Step 4: Add the record members**

In `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.cs`, add `using System.Text;` to the using block so it reads:

```csharp
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
```

Then replace the whole `ScriptBuiltin` record (currently lines 7-18, the doc comment through the closing brace) with:

```csharp
/// <summary>One parameter of a <see cref="ScriptBuiltin"/>. <see cref="Type"/> is RScript's own
/// notation — an alternation such as <c>&lt;Ship,Place,Star,Planet&gt;</c> or a primitive like
/// <c>int</c> — and is null for a parameter only the Russian reference list describes.</summary>
public sealed record ScriptBuiltinParameter(string Name, string? Type, string? DescriptionEn, string? DescriptionRu, bool Optional);

/// <summary>
/// One script-visible builtin. <see cref="MinArity"/> and <see cref="MaxArity"/> are both -1 when the
/// Pascal body carries no <c>High(av)</c> guard at all — 64 of the 647 — which means "unknown",
/// never "takes none". A body with only upper-bound guards records a minimum of 0, because nothing
/// in it raises on too few arguments.
/// <para/>
/// The metadata members are filled by <c>tools/extract-script-builtins.py</c> from RScript's
/// reference sources and are all optional: a builtin neither reference documents keeps them null.
/// <see cref="DescriptionEn"/> is a machine translation until an owner review flips
/// <see cref="EnglishVerified"/>, so a consumer may show it but must not treat it as authoritative.
/// </summary>
public sealed record ScriptBuiltin(string Name, int MinArity, int MaxArity)
{
    public bool ArityKnown => MinArity >= 0;

    public bool ArityIsFixed => MinArity >= 0 && MinArity == MaxArity;

    /// <summary>RScript's declared return type (<c>int</c>, <c>str</c>, <c>dword</c>, <c>boolean</c>), or null for a
    /// void builtin and for every builtin cfg.txt does not list.</summary>
    public string? ReturnType { get; init; }

    public IReadOnlyList<ScriptBuiltinParameter> Parameters { get; init; } = [];

    public string? DescriptionEn { get; init; }

    public string? DescriptionRu { get; init; }

    /// <summary>False while <see cref="DescriptionEn"/> is still the committed machine translation.</summary>
    public bool EnglishVerified { get; init; }

    /// <summary>
    /// The builtin as one line, e.g. <c>int Dist(&lt;Ship,Place,Star,Planet&gt; a, &lt;Ship,Place,Star,Planet&gt; b)</c>.
    /// Optional parameters are bracketed. Recomputed per read rather than cached: a record's generated
    /// equality compares every instance field, so a lazily populated cache field would make two
    /// otherwise-equal builtins compare unequal once one of them had been rendered.
    /// </summary>
    public string Signature
    {
        get
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrEmpty(ReturnType))
            {
                builder.Append(ReturnType).Append(' ');
            }

            builder.Append(Name).Append('(');
            for (int i = 0; i < Parameters.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                var parameter = Parameters[i];
                if (parameter.Optional)
                {
                    builder.Append('[');
                }

                if (!string.IsNullOrEmpty(parameter.Type))
                {
                    builder.Append(parameter.Type).Append(' ');
                }

                builder.Append(parameter.Name);
                if (parameter.Optional)
                {
                    builder.Append(']');
                }
            }

            return builder.Append(')').ToString();
        }
    }
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptBuiltinsTests"; dotnet build-server shutdown`
Expected: PASS, 6 tests.

- [ ] **Step 6: Format and commit**

```powershell
csharpier format .
git add src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.cs tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs
git commit -m "feat(script): add builtin metadata and Signature"
```

---

### Task 2: Extractor reads the Russian function list

Teaches `extract-script-builtins.py` the `Script functions list.txt` grammar, adds the fixture slices and the golden runner. `cfg.txt` and the English side file arrive in Tasks 3 and 4.

**Observed grammar of `Script functions list.txt`** (UTF-16 LE, LF endings, verified by parsing the real file 2026-09-02):

- The file is a modding reference, not only a function list: lines 0-570 document EXE switches, Lang.dat parameters and animation tags in the same `Name - description` shape. Nothing special is needed to skip them — none of those names is a registered builtin (checked: no registered name has its first column-0 occurrence before line 571).
- An **entry** is a column-0 line matching `^([A-Za-z_][A-Za-z0-9_]*)\s+-\s+(.+)$`. The description ends with `:` when parameters follow and with `;` or `.` when they do not, so trailing `;.:` is stripped. 820 lines match; 642 of them name a registered builtin; 641 names are distinct.
- `CurInfo` is the only name listed twice (lines 4704 and 5248) with different text — the **first** entry wins.
- The entry owns every following line that starts with a space or a tab, up to the next column-0 line or a blank line.
- A **parameter** line is exactly one leading tab, then a digit: `\t1 - первый объект;`. The ordinal must be the next one in sequence (1, 2, 3 …). Out-of-sequence numbers are value enumerations, not arguments — `GalaxyDiffLevels` lists `\t0 - пираты;` … `\t7 - удача;` (its own difficulty codes) and `PlanetCurInvention` follows its two real parameters with `\t0 (HullAlloy) - …` … `\t19 (Weapon12) - …`. The sequence rule drops both without special-casing.
- Multi-number parameter lines exist but are rare (30 in the whole file): `\t2, 3, 4 и т.д - номера групп;`, `\t2, 3, 4 ... N - …`, `\t8, 9, 10 - …`. The regex `^\t(\d+)[^\-]*?\s+-\s+(.+)$` takes the first number and treats the line as one variadic parameter.
- `  Опционально:` — exactly two spaces, 306 occurrences, always that exact indent — flips every following parameter to optional.
- `  Примечание: …` (219× at two spaces, plus 60 at other indents) and `  Важно: …` (26× at two spaces) are prose notes. **`Важно` is not mentioned in the spec but occurs 33 times and must be handled**; both are simply not parameters.
- Any other two-space sub-header ending in `:` (e.g. `  Типы проектов:` under `PlanetCurInvention`) closes the parameter list.
- Deeper-indented lines (`\t   128 - …`, `\t    - корабль/станция;`, `\t\t- звезда …`) are values or bullets and are ignored.
- `\tБез аргументов - …` (38×) documents the zero-argument call and is not a parameter (no leading digit, so it is ignored).

**Files:**
- Modify: `tools/extract-script-builtins.py` (whole file — the docstring, a new `argparse` CLI, the list parser, the merge and the renderer)
- Create: `tools/fixtures/aScriptFun-slice.pas`
- Create: `tools/fixtures/script-functions-list-slice.txt`
- Create: `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt`
- Create: `tools/test-extract-script-builtins.py`
- Create: `.csharpierignore`

**Interfaces:**
- Consumes: `ScriptBuiltin` / `ScriptBuiltinParameter` from Task 1 (the generated file's syntax targets them).
- Produces:
  - CLI `python tools/extract-script-builtins.py PAS OUT [--list PATH] [--cfg PATH] [--translations PATH] [--dump-untranslated PATH]`. With no options the output is byte-identical to today's except the header comment.
  - Python functions Task 3 and Task 4 extend: `parse_list(path)` → `{name: (description, [(parameter description, optional)])}`, `build(entries, listed, cfg)` → `[(name, min, max, return, ru, [(name, type, ru, optional)])]`, `render(merged, translations)` → the file text, `positional_name(index)` → `"a"`, `"b"`, … `"z"`, `"p27"` …
  - `python tools/test-extract-script-builtins.py` — exit 0 when the fixture run matches `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt`, exit 1 with a unified diff otherwise.

- [ ] **Step 1: Write the fixture inputs**

The list fixture must be UTF-16 with LF endings and the `.pas` fixture CP1251, so write both with a script rather than by hand. Create `tools/fixtures/` and run this from the repo root (it is a one-off; do not commit the script):

```python
python - <<'PY'
import os

os.makedirs("tools/fixtures", exist_ok=True)

PAS = """// Excerpt of aScriptFun.pas: four registrations plus the bodies behind them, and one
// commented-out registration the current REGISTRATION regex still picks up.
  va.Add('ChangeState',vtExternFun).VExternFun:=SF_ChangeState;
  va.Add('Dist',vtExternFun).VExternFun:=SF_Dist;
  va.Add('GRun',vtExternFun).VExternFun:=SF_GRun;
  //va.Add('HaveCommunicator',vtExternFun).VExternFun:=SF_HaveCommunicator;
  va.Add('ShipMoney',vtExternFun).VExternFun:=SF_ShipMoney;

procedure SF_ChangeState(av:array of TVarEC; code:TCodeEC);
var st:ScriptSnapState;
    ship:TShip;
    no,i:integer;
begin
    if High(av)<1 then raise Exception.Create('Error.Script ChangeState');

    if av[1].VType<>vtStr then no:=av[1].VInt
    else begin
      for no:=0 to GScriptCur.FState.Count-1 do
        if TScriptState(GScriptCur.FState[no]).FName = av[1].VStr then break;

      if no>=GScriptCur.FState.Count then raise Exception.Create('Error.Script ChangeState '+av[1].VStr);
    end;

    st:=ScriptSnap();

    if High(av)>=2 then ship:=TShip(av[2].VDW) else ship:=GScriptCur.FCurScriptShip;
    GScriptCur.ChangeState(SctiptGetSS(ship,GScriptCur),no);

    ScriptUnSnap(st);
end;

procedure SF_Dist(av:array of TVarEC; code:TCodeEC);
var
  obj: TObject;
  pos1,pos2: TPos;
begin
  if(High(av) < 2) then raise Exception.Create('Error.Script Dist');
  av[0].VInt:=0;
  // body truncated: the remaining 1.7 KB resolve the two operands and never guard the arity again.
end;

procedure SF_GRun(av:array of TVarEC; code:TCodeEC);
begin
  GScriptGlobalRun:=true;
end;

procedure SF_ShipMoney(av:array of TVarEC; code:TCodeEC);
var
    ship:TShip;
begin
    if High(av)<1 then raise Exception.Create('Error.Script ShipMoney');
    ship:=TShip(av[1].VDW);
    av[0].VInt:=ship.SMoney;
    if High(av)>=2 then begin
        ship.SMoney:=max(0,av[2].VInt);
    end;
end;
"""

LIST = "\n".join([
    "Полезные параметры запуска для игрового EXE файла:",
    "GalaxySizeX - размер галакарты по ширине (по умолчанию 140);",
    "",
    "Вызов скрипта и всё с этим связанное:",
    "GRun - без аргументов, запускает текущий скрипт (работает только из глобал-кода скрипта);",
    "",
    "Скриптовые группы кораблей и стейткод:",
    "ChangeState - сменить State корабля на другой, игнорируя обычную схему переходов:",
    "\t1 - стэйт (название как str или номер как int);",
    "  Опционально:",
    "\t2 - корабль (по умолчанию стэйт будет изменён для корабля в текущем стэйте CurShip);",
    "  Примечание: При смене стейта будет сразу же исполнен любой прикреплённый к нему код.",
    "",
    "Функции для общей работы с различными объектами:",
    "Dist - возвращает расстояние между двумя объектами в системе:",
    "\t1 - первый объект;",
    "\t2 - второй объект;",
    "\t  Возможные типы объектов:",
    "\t    - корабль/станция;",
    "\t    - планета;",
    "  Важно: Данную функцию НЕЛЬЗЯ использовать для измерения расстояния до ЧД.",
    "",
    "Деньги:",
    "ShipMoney - возвращает или устанавливает текущее количество денег корабля:",
    "\t1 - корабль;",
    "\t2 - какое количество денег установить;",
    "",
    "Служебные:",
    "rnd - возвращает псевдослучайное целое число, начиная с нуля:",
    "\t1 - верхняя граница диапазона минус один;",
    "GalaxyDiffLevels - возвращает среднюю сложность игры, номера отдельных настроек:",
    "\t0 - пираты;",
    "\t1 - разброс цен;",
    "",
])

with open("tools/fixtures/aScriptFun-slice.pas", "w", encoding="cp1251", newline="\n") as h:
    h.write(PAS)
with open("tools/fixtures/script-functions-list-slice.txt", "w", encoding="utf-16", newline="\n") as h:
    h.write(LIST)
print("fixtures written")
PY
```

The slice deliberately carries every edge case the parser must survive: a preamble parameter (`GalaxySizeX`), an entry with no parameters (`GRun`), an `Опционально` block followed by a `Примечание` (`ChangeState`), a `Важно` block and deeper-indented bullets (`Dist`), a name the .pas never registers (`rnd`, `GalaxyDiffLevels`), a value enumeration starting at 0 (`GalaxyDiffLevels`), and a registered name that appears in no reference at all (`HaveCommunicator`, whose registration line is commented out in the real .pas yet still matched by the existing regex).

- [ ] **Step 2: Write the golden runner and the expected output**

Create `tools/test-extract-script-builtins.py`:

```python
#!/usr/bin/env python3
"""Golden test for extract-script-builtins.py.

Runs the extractor over the checked-in fixture slices in tools/fixtures and compares the
generated text with tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt.

Usage:
    python tools/test-extract-script-builtins.py
"""

import difflib
import os
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
FIXTURES = os.path.join(HERE, "fixtures")
EXPECTED = os.path.join(FIXTURES, "expected-ScriptBuiltins.Generated.cs.txt")


def main():
    with tempfile.TemporaryDirectory() as work:
        actual_path = os.path.join(work, "actual.cs")
        command = [
            sys.executable,
            os.path.join(HERE, "extract-script-builtins.py"),
            os.path.join(FIXTURES, "aScriptFun-slice.pas"),
            actual_path,
            "--list",
            os.path.join(FIXTURES, "script-functions-list-slice.txt"),
        ]
        result = subprocess.run(command, capture_output=True, text=True, encoding="utf-8")
        if result.returncode != 0:
            sys.stderr.write(result.stdout + result.stderr)
            print("FAIL: the extractor exited %d" % result.returncode)
            return 1
        with open(actual_path, encoding="utf-8") as handle:
            actual = handle.read()

    with open(EXPECTED, encoding="utf-8") as handle:
        expected = handle.read()

    if actual == expected:
        print("PASS: the fixture run matches the golden output")
        return 0

    diff = difflib.unified_diff(
        expected.splitlines(), actual.splitlines(), fromfile="expected", tofile="actual", lineterm=""
    )
    print("\n".join(diff))
    print("FAIL: the fixture run does not match the golden output")
    return 1


if __name__ == "__main__":
    sys.exit(main())
```

Create `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt` with exactly this content (LF endings; the extractor writes CRLF, and Python's text-mode read normalises them, so the golden file's own endings do not matter):

```csharp
// <auto-generated />
// Generated by tools/extract-script-builtins.py. Do not edit by hand.
// Sources: aScriptFun.pas (names, arity), Script functions list.txt (Russian text),
// RScript cfg.txt Function block (parameter names and types),
// tools/script-builtin-translations.json (English text).
namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

internal static class ScriptBuiltinTable
{
    internal static readonly ScriptBuiltin[] Entries =
    [
        new("ChangeState", 1, 2)
        {
            DescriptionRu = "сменить State корабля на другой, игнорируя обычную схему переходов",
            Parameters =
            [
                new("a", null, null, "стэйт (название как str или номер как int)", false),
                new("b", null, null, "корабль (по умолчанию стэйт будет изменён для корабля в текущем стэйте CurShip)", true),
            ],
        },
        new("Dist", 2, 2)
        {
            DescriptionRu = "возвращает расстояние между двумя объектами в системе",
            Parameters =
            [
                new("a", null, null, "первый объект", false),
                new("b", null, null, "второй объект", false),
            ],
        },
        new("GRun", -1, -1)
        {
            DescriptionRu = "без аргументов, запускает текущий скрипт (работает только из глобал-кода скрипта)",
        },
        new("HaveCommunicator", -1, -1),
        new("ShipMoney", 1, 2)
        {
            DescriptionRu = "возвращает или устанавливает текущее количество денег корабля",
            Parameters =
            [
                new("a", null, null, "корабль", false),
                new("b", null, null, "какое количество денег установить", true),
            ],
        },
    ];
}
```

Create `.csharpierignore` at the repo root so csharpier never reflows the generated table or the fixtures (the generated lines run well past the 130-column print width):

```
src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs
tools/fixtures/
```

- [ ] **Step 3: Run the golden to verify it fails**

Run: `python tools/test-extract-script-builtins.py`
Expected: FAIL — the current extractor takes exactly two positional arguments, so it prints its docstring and exits 2, and the runner reports `FAIL: the extractor exited 2`.

- [ ] **Step 4: Rewrite the extractor**

Replace the whole of `tools/extract-script-builtins.py` with:

```python
#!/usr/bin/env python3
"""Generate ScriptBuiltins.Generated.cs from RScript's aScriptFun.pas.

Names and arity come from the .pas registration table. Three optional inputs add metadata:
the Russian "Script functions list.txt" (descriptions), RScript's cfg.txt Function block
(parameter names and types), and tools/script-builtin-translations.json (the English column).
None of them is vendored into the repository, so the generated table is committed and this
script is re-run only when one of the sources changes.

Usage:
    python tools/extract-script-builtins.py \
        "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" \
        src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs \
        --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" \
        --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" \
        --translations tools/script-builtin-translations.json
"""

import argparse
import re
import sys

# The script-visible name and the Pascal procedure behind it. This registration table, not the
# procedure declarations, is what the language actually exposes.
REGISTRATION = re.compile(r"va\.Add\('([^']+)',vtExternFun\)\.VExternFun:=(SF_\w+)")
DECLARATION = re.compile(r"^procedure (SF_\w+)\(av:array of TVarEC; code:TCodeEC\);", re.M)

# av[0] is the RETURN slot -- SF_Rnd writes av[0].VInt and reads av[1], av[2] -- so High(av) is the
# argument count itself, not the count minus one.
EXACT = re.compile(r"[Hh]igh\(av\)\s*<>\s*(\d+)")
MINIMUM = re.compile(r"[Hh]igh\(av\)\s*<\s*(\d+)")
ABOVE = re.compile(r"[Hh]igh\(av\)\s*>\s*(\d+)")
AT_LEAST = re.compile(r"[Hh]igh\(av\)\s*>=\s*(\d+)")

# "Script functions list.txt" (UTF-16, LF): a `Name - description:` line at column 0, then
# `\tN - parameter;` lines. `  Опционально:` flips the rest of the list to optional; a
# `  Примечание:`/`  Важно:` block or any other two-space sub-header ends it.
OPTIONAL_MARK = "\u041e\u043f\u0446\u0438\u043e\u043d\u0430\u043b\u044c\u043d\u043e:"
LIST_ENTRY = re.compile(r"^([A-Za-z_][A-Za-z0-9_]*)\s+-\s+(.+)$")
LIST_PARAM = re.compile(r"^\t(\d+)[^\-]*?\s+-\s+(.+)$")


def bodies(source):
    marks = [(m.group(1), m.start()) for m in DECLARATION.finditer(source)]
    spans = {}
    for index, (name, start) in enumerate(marks):
        end = marks[index + 1][1] if index + 1 < len(marks) else len(source)
        spans[name] = source[start:end]
    return spans


def arity(body):
    exact = [int(v) for v in EXACT.findall(body)]
    if exact:
        n = max(exact)
        return n, n

    lower = [int(v) for v in MINIMUM.findall(body)]
    # "> n" reads av[n + 1]; ">= n" reads av[n]. Both mark an argument the body can use.
    optional = [int(v) + 1 for v in ABOVE.findall(body)] + [int(v) for v in AT_LEAST.findall(body)]

    if not lower:
        # No lower-bound guard: the body never raises on too few arguments, so nothing is required.
        # With an upper bound that still yields a real range (SF_PlayerBridge is 0..2); with no
        # guard at all it is genuinely unknown.
        return (0, max(optional)) if optional else (-1, -1)

    low = max(lower)
    return low, max([low] + optional)


def positional_name(index):
    return chr(ord("a") + index) if index < 26 else "p%d" % (index + 1)


def trim(text):
    return text.rstrip().rstrip(";.:").rstrip()


def parse_list(path):
    """{name: (description, [(parameter description, optional)])} from the Russian list."""
    with open(path, encoding="utf-16") as handle:
        lines = handle.read().replace("\r\n", "\n").split("\n")

    entries = {}
    index = 0
    while index < len(lines):
        line = lines[index]
        index += 1
        if not line or line[0].isspace():
            continue
        match = LIST_ENTRY.match(line)
        if match is None:
            continue
        name = match.group(1)
        description = trim(match.group(2))
        params, optional, closed = [], False, False
        # The entry owns every following indented line, up to the next column-0 line or a blank.
        while index < len(lines) and lines[index] and lines[index][0] in " \t":
            indented = lines[index]
            index += 1
            if closed:
                continue
            if indented.strip() == OPTIONAL_MARK:
                optional = True
                continue
            param = LIST_PARAM.match(indented)
            if param is not None:
                # Parameter ordinals run 1, 2, 3 ...; a number out of sequence is a value
                # enumeration (`\t0 - пираты;` under GalaxyDiffLevels), not an argument.
                if int(param.group(1)) != len(params) + 1:
                    closed = True
                    continue
                params.append((trim(param.group(2)), optional))
                continue
            if indented.startswith("\t"):
                continue
            # A two-space sub-header ("  Типы проектов:", "  Примечание: …") ends the arguments.
            closed = True
        # CurInfo is listed twice; the first entry wins.
        entries.setdefault(name, (description, params))
    return entries


def build(entries, listed, cfg):
    """Merge the sources into [(name, min, max, return, ru, [(name, type, ru, optional)])]."""
    merged = []
    for name, low, high in entries:
        description, list_params = listed.get(name, (None, []))
        returns = None
        shape = [(positional_name(i), None, opt) for i, (_, opt) in enumerate(list_params)]

        params = []
        for index, (param_name, param_type, optional) in enumerate(shape):
            russian = list_params[index][0] if index < len(list_params) else None
            if index < len(list_params) and list_params[index][1]:
                optional = True
            # Everything at or past the registered minimum arity is optional by construction.
            if low >= 0 and index >= low:
                optional = True
            params.append((param_name, param_type, russian, optional))
        merged.append((name, low, high, returns, description, params))
    return merged


def literal(text):
    if text is None:
        return "null"
    return '"%s"' % text.replace("\\", "\\\\").replace('"', '\\"')


def render(merged, translations):
    lines = [
        "// <auto-generated />",
        "// Generated by tools/extract-script-builtins.py. Do not edit by hand.",
        "// Sources: aScriptFun.pas (names, arity), Script functions list.txt (Russian text),",
        "// RScript cfg.txt Function block (parameter names and types),",
        "// tools/script-builtin-translations.json (English text).",
        "namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;",
        "",
        "internal static class ScriptBuiltinTable",
        "{",
        "    internal static readonly ScriptBuiltin[] Entries =",
        "    [",
    ]
    for name, low, high, returns, russian, params in merged:
        entry = translations.get(name, {})
        english = entry.get("description")
        english_params = entry.get("params", [])
        header = '        new("%s", %d, %d)' % (name, low, high)
        members = []
        if returns is not None:
            members.append("            ReturnType = %s," % literal(returns))
        if english is not None:
            members.append("            DescriptionEn = %s," % literal(english))
        if russian is not None:
            members.append("            DescriptionRu = %s," % literal(russian))
        if bool(entry.get("verified", False)):
            members.append("            EnglishVerified = true,")
        if params:
            members.append("            Parameters =")
            members.append("            [")
            for index, (param_name, param_type, param_ru, optional) in enumerate(params):
                param_en = english_params[index] if index < len(english_params) else None
                members.append(
                    "                new(%s, %s, %s, %s, %s),"
                    % (
                        literal(param_name),
                        literal(param_type),
                        literal(param_en),
                        literal(param_ru),
                        "true" if optional else "false",
                    )
                )
            members.append("            ],")
        if not members:
            lines.append(header + ",")
            continue
        lines.append(header)
        lines.append("        {")
        lines.extend(members)
        lines.append("        },")
    lines += ["    ];", "}", ""]
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description="Generate ScriptBuiltins.Generated.cs.")
    parser.add_argument("pas", help="path to aScriptFun.pas")
    parser.add_argument("target", help="path of the generated .cs file")
    parser.add_argument("--list", dest="list_path", help="path to 'Script functions list.txt' (UTF-16)")
    args = parser.parse_args()

    # The .pas file is CP1251: its comments are Russian and a UTF-8 read raises.
    with open(args.pas, encoding="cp1251", errors="replace") as handle:
        source = handle.read()

    spans = bodies(source)
    entries = []
    for name, symbol in REGISTRATION.findall(source):
        low, high = arity(spans.get(symbol, ""))
        entries.append((name, low, high))
    entries.sort(key=lambda entry: entry[0])

    listed = parse_list(args.list_path) if args.list_path else {}
    # A name either source knows but the .pas never registers is not part of the language.
    registered = {name for name, _low, _high in entries}
    listed = {name: value for name, value in listed.items() if name in registered}

    merged = build(entries, listed, {})

    with open(args.target, "w", encoding="utf-8", newline="\r\n") as handle:
        handle.write(render(merged, {}))

    fixed_count = sum(1 for _n, low, high, _r, _d, _p in merged if low >= 0 and low == high)
    ranged = sum(1 for _n, low, high, _r, _d, _p in merged if low >= 0 and low != high)
    unknown = sum(1 for _n, low, _h, _r, _d, _p in merged if low < 0)
    described = sum(1 for _n, _l, _h, _r, description, _p in merged if description is not None)
    print(
        "%d builtins: %d fixed, %d ranged, %d unknown; %d described"
        % (len(merged), fixed_count, ranged, unknown, described)
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
```

- [ ] **Step 5: Run the golden to verify it passes**

Run: `python tools/test-extract-script-builtins.py`
Expected: `PASS: the fixture run matches the golden output`

Also confirm the arity table is unchanged against the real source (this rewrites the committed file; the only diff must be the header comment):

Run: `python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs; git diff --stat src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs`
Expected: `647 builtins: 306 fixed, 277 ranged, 64 unknown; 0 described` and a diff of 1 changed line plus 4 added lines (the header only). Then restore the file so Task 5 owns the regeneration: `git checkout -- src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs`

- [ ] **Step 6: Commit**

```powershell
csharpier format .
git add tools/extract-script-builtins.py tools/test-extract-script-builtins.py tools/fixtures .csharpierignore
git commit -m "feat(script): extract builtin text from Ru list"
```

---

### Task 3: Extractor reads RScript's `cfg.txt` and takes precedence over the list

Adds parameter names and types. Precedence per the spec: parameter names and types come from `cfg.txt` when it lists the name, otherwise from the Russian list's numbered lines; descriptions always come from the list.

**Observed grammar of `cfg.txt`** (CP1251, CRLF, verified 2026-09-02):

- The `Function {` block runs from line 58 to its closing `}` on line 124 — 65 rows. Everything before it is the RScript editor's own colour configuration.
- A row is `\t3=<ret>` then tabs, then `~<Name>` then tabs or a single space, then `~<args>` then tabs, then `~` and an optional trailing comment. Splitting the line on `~` gives field 0 = `3=<ret>` (the `3` is the get+set mask documented in the `// 1=get` comments above the block; every row uses `3=`), field 1 = the name, field 2 = the argument list, field 3 = the note.
- The name field is trimmed: most rows pad with tabs, but `ChangeGlobalRelationsShips ` and three others pad with a space.
- `<ret>` is `int`, `str`, `dword`, `boolean` or **empty** (a void builtin). Empty means no return type, not "unknown".
- Arguments are comma-separated, but commas also appear **inside** `<…>` alternations: `<Ship,Place,Star,Planet>,<Ship,Place,Star,Planet>` is two arguments, not eight. Split on commas only at angle-bracket depth 0.
- Optional arguments are wrapped in square brackets, and the brackets do not nest cleanly: `<Ship>,[<Star,Ship>],typechange,procent,setship,setowner`, `GScriptName[,zn]`, `[<class>]`, `<Ship>,ItemType[[,Explotable],<Item>]`. The rule that handles all four: split on top-level commas ignoring square brackets, record the square-bracket depth at each token's start (skipping leading `[`), then strip every `[` and `]` from the token. A token whose recorded depth is above 0 is optional.
- An argument token is a **type** when it starts with `<` or is one of `str`, `int`, `dword`, `float`, `boolean`; then the parameter takes a positional name (`a`, `b`, `c` …). Otherwise the token is the parameter **name** (`min`, `max`, `turn`, `type`, `cnt`, `itemType`, `GScriptName`, `owner`, `setship` …) and it has no type. This is what makes `Dist` render as the spec's `int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)` and `Rnd` as `int Rnd(min, max)`.
- Five names appear twice, once as a getter and once as a setter: `CountIn`, `SetData`, `GetData`, `ShipMoney`, `ItemCost`. The row with the **most** arguments wins for the shape (ties keep the first), and the return type is the first non-empty one across that name's rows — so `ShipMoney` keeps `int` from the getter row and `<Ship>,int` from the setter row.
- 60 distinct names; 59 of them are registered. `EndState` is not registered and is dropped.
- 14 of those 59 have fewer `cfg.txt` arguments than the Russian list documents (`Rnd` 2 vs 3, `Hit` 1 vs 3, `ShipJoin` 2 vs 4 …). Per the spec's precedence, `cfg.txt` wins outright — the extra list parameters are **not** appended, and their Russian text is dropped for those builtins.

**Optionality** is the union of three signals, so the strongest available evidence wins: the `cfg.txt` square brackets, the list's `Опционально` block, and the registered `MinArity` (any parameter at or past a known minimum arity is optional by construction — this is what marks `ShipMoney`'s second parameter and `GetData`'s only one optional, which neither reference states directly).

**Files:**
- Modify: `tools/extract-script-builtins.py` (add `split_cfg_args`, `parse_cfg`, the `--cfg` option, and the cfg branch of `build`)
- Modify: `tools/test-extract-script-builtins.py` (pass `--cfg`)
- Create: `tools/fixtures/cfg-slice.txt`
- Modify: `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt`

**Interfaces:**
- Consumes: `parse_list`, `build`, `render`, `positional_name` (Task 2).
- Produces: `parse_cfg(path)` → `{name: (return type or None, [(name, type or None, optional)])}` and `split_cfg_args(text)` → `[(token, optional)]`; `build(entries, listed, cfg)` now takes a populated `cfg` dict.

- [ ] **Step 1: Write the fixture input and update the golden**

Create `tools/fixtures/cfg-slice.txt` — CP1251, CRLF, tab-separated exactly as the real file (copy the tabs verbatim; every gap below between `3=…` and `~` is one or more literal tab characters):

```
// Excerpt of RScript 4.15f cfg.txt: the Function block header and five of its 65 rows.
// 1=get
// 2=set
// 3=1(get)+2(set)
Function {
	3=boolean	~EndState			~									~
	3=int		~Dist				~<Ship,Place,Star,Planet>,<Ship,Place,Star,Planet>~
	3=int		~ShipMoney			~<Ship>								~
	3=		~ShipMoney			~<Ship>,int							~
	3=		~GRun				~									~
}
```

If reproducing those tabs by hand is awkward, write the file with a script instead:

```python
python - <<'PY'
CFG = "\r\n".join([
    "// Excerpt of RScript 4.15f cfg.txt: the Function block header and five of its 65 rows.",
    "// 1=get",
    "// 2=set",
    "// 3=1(get)+2(set)",
    "Function {",
    "\t3=boolean\t~EndState\t\t\t~\t\t\t\t\t\t\t\t\t~",
    "\t3=int\t\t~Dist\t\t\t\t~<Ship,Place,Star,Planet>,<Ship,Place,Star,Planet>~",
    "\t3=int\t\t~ShipMoney\t\t\t~<Ship>\t\t\t\t\t\t\t\t~",
    "\t3=\t\t~ShipMoney\t\t\t~<Ship>,int\t\t\t\t\t\t\t~",
    "\t3=\t\t~GRun\t\t\t\t~\t\t\t\t\t\t\t\t\t~",
    "}",
    "",
])
with open("tools/fixtures/cfg-slice.txt", "w", encoding="cp1251", newline="") as h:
    h.write(CFG)
print("cfg fixture written")
PY
```

Replace `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt` with:

```csharp
// <auto-generated />
// Generated by tools/extract-script-builtins.py. Do not edit by hand.
// Sources: aScriptFun.pas (names, arity), Script functions list.txt (Russian text),
// RScript cfg.txt Function block (parameter names and types),
// tools/script-builtin-translations.json (English text).
namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

internal static class ScriptBuiltinTable
{
    internal static readonly ScriptBuiltin[] Entries =
    [
        new("ChangeState", 1, 2)
        {
            DescriptionRu = "сменить State корабля на другой, игнорируя обычную схему переходов",
            Parameters =
            [
                new("a", null, null, "стэйт (название как str или номер как int)", false),
                new("b", null, null, "корабль (по умолчанию стэйт будет изменён для корабля в текущем стэйте CurShip)", true),
            ],
        },
        new("Dist", 2, 2)
        {
            ReturnType = "int",
            DescriptionRu = "возвращает расстояние между двумя объектами в системе",
            Parameters =
            [
                new("a", "<Ship,Place,Star,Planet>", null, "первый объект", false),
                new("b", "<Ship,Place,Star,Planet>", null, "второй объект", false),
            ],
        },
        new("GRun", -1, -1)
        {
            DescriptionRu = "без аргументов, запускает текущий скрипт (работает только из глобал-кода скрипта)",
        },
        new("HaveCommunicator", -1, -1),
        new("ShipMoney", 1, 2)
        {
            ReturnType = "int",
            DescriptionRu = "возвращает или устанавливает текущее количество денег корабля",
            Parameters =
            [
                new("a", "<Ship>", null, "корабль", false),
                new("b", "int", null, "какое количество денег установить", true),
            ],
        },
    ];
}
```

In `tools/test-extract-script-builtins.py`, extend the command list — after the two `--list` entries, add:

```python
            "--cfg",
            os.path.join(FIXTURES, "cfg-slice.txt"),
```

- [ ] **Step 2: Run the golden to verify it fails**

Run: `python tools/test-extract-script-builtins.py`
Expected: FAIL — `extract-script-builtins.py: error: unrecognized arguments: --cfg …`, reported by the runner as `FAIL: the extractor exited 2`.

- [ ] **Step 3: Add the cfg parser**

In `tools/extract-script-builtins.py`, after the `LIST_PARAM` constant add:

```python
# cfg.txt Function block rows: `\t3=<ret>\t~<Name>\t~<args>\t~<trailing note>`.
CFG_PRIMITIVES = {"str", "int", "dword", "float", "boolean"}
```

After `parse_list`, add both functions:

```python
def split_cfg_args(text):
    """Split a cfg argument list on top-level commas, reporting which tokens were bracketed."""
    tokens, buffer, angle, square, opened_at = [], "", 0, 0, 0
    for char in text:
        if char == "," and angle == 0:
            tokens.append((buffer, opened_at))
            buffer, opened_at = "", square
            continue
        if char == "<":
            angle += 1
        elif char == ">":
            angle = max(0, angle - 1)
        elif char == "[":
            square += 1
            if buffer.strip() == "":
                opened_at = square
        elif char == "]":
            square = max(0, square - 1)
        buffer += char
    tokens.append((buffer, opened_at))

    result = []
    for token, depth in tokens:
        cleaned = token.replace("[", "").replace("]", "").strip()
        if cleaned:
            result.append((cleaned, depth > 0))
    return result


def parse_cfg(path):
    """{name: (return type or None, [(name, type or None, optional)])} from cfg.txt."""
    with open(path, encoding="cp1251") as handle:
        lines = handle.read().replace("\r\n", "\n").split("\n")

    rows = {}
    inside = False
    for line in lines:
        stripped = line.strip()
        if not inside:
            inside = stripped == "Function {"
            continue
        if stripped == "}":
            break
        fields = line.split("~")
        if len(fields) < 3 or "=" not in fields[0]:
            continue
        rows.setdefault(fields[1].strip(), []).append((fields[0].split("=", 1)[1].strip(), split_cfg_args(fields[2])))

    signatures = {}
    for name, variants in rows.items():
        # ShipMoney, GetData, SetData, CountIn and ItemCost each get a getter row and a setter row.
        # The longest argument list is the fullest signature; the return type is whichever row has one.
        _, args = max(variants, key=lambda variant: len(variant[1]))
        returns = next((ret for ret, _ in variants if ret), None)
        params = []
        for index, (token, optional) in enumerate(args):
            if token.startswith("<") or token in CFG_PRIMITIVES:
                params.append((positional_name(index), token, optional))
            else:
                params.append((token, None, optional))
        signatures[name] = (returns, params)
    return signatures
```

Replace the first four lines of the `build` loop body:

```python
        description, list_params = listed.get(name, (None, []))
        returns = None
        shape = [(positional_name(i), None, opt) for i, (_, opt) in enumerate(list_params)]
```

with:

```python
        description, list_params = listed.get(name, (None, []))
        if name in cfg:
            returns, shape = cfg[name]
        else:
            returns = None
            shape = [(positional_name(i), None, opt) for i, (_, opt) in enumerate(list_params)]
```

In `main`, add the option after `--list`:

```python
    parser.add_argument("--cfg", dest="cfg_path", help="path to RScript's cfg.txt")
```

and replace the two lines that filter `listed` and the `build` call with:

```python
    listed = parse_list(args.list_path) if args.list_path else {}
    cfg = parse_cfg(args.cfg_path) if args.cfg_path else {}
    # A name either source knows but the .pas never registers is not part of the language.
    registered = {name for name, _low, _high in entries}
    listed = {name: value for name, value in listed.items() if name in registered}
    cfg = {name: value for name, value in cfg.items() if name in registered}

    merged = build(entries, listed, cfg)
```

Finally extend the summary line at the end of `main`:

```python
    print(
        "%d builtins: %d fixed, %d ranged, %d unknown; %d described, %d typed from cfg.txt"
        % (len(merged), fixed_count, ranged, unknown, described, len(cfg))
    )
```

- [ ] **Step 4: Run the golden to verify it passes**

Run: `python tools/test-extract-script-builtins.py`
Expected: `PASS: the fixture run matches the golden output`

Sanity-check the real inputs too:

Run: `python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" "$env:TEMP/builtins-probe.cs" --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt"`
Expected: `647 builtins: 306 fixed, 277 ranged, 64 unknown; 641 described, 59 typed from cfg.txt`. Delete the probe file afterwards.

- [ ] **Step 5: Commit**

```powershell
git add tools/extract-script-builtins.py tools/test-extract-script-builtins.py tools/fixtures
git commit -m "feat(script): type builtin params from RScript cfg"
```

---

### Task 4: The English side file, the drift check, and the translation itself

Adds the third input and the gate that keeps it in step with the Russian list, then produces the 641-entry translation. This is the long task; the code lands first and the translation follows in batches.

**The side file schema** (`tools/script-builtin-translations.json`, UTF-8, 2-space indent, keys sorted):

```json
{
  "ChangeState": {
    "description": "Switches a ship's State to another one, ignoring the normal transition scheme",
    "verified": false,
    "params": [
      "the state (a name as str or a number as int)",
      "the ship (by default the state changes for the ship in the current CurShip state)"
    ]
  },
  "Dist": {
    "description": "Returns the distance between two objects in a system",
    "verified": false,
    "params": ["the first object", "the second object"]
  }
}
```

- Each key must be a registered builtin name, spelled exactly as registered.
- `description` — required, a non-empty string, no Cyrillic. Becomes `DescriptionEn`.
- `params` — required, a list whose length equals that builtin's **final** parameter count (after the cfg/list precedence of Task 3). Each entry is a string (no Cyrillic) or `null` where the references say nothing about that parameter. Entry `i` becomes `Parameters[i].DescriptionEn`.
- `verified` — optional bool, default `false`. `true` emits `EnglishVerified = true`. The owner flips these over time; the implementer leaves every entry `false`.

**The drift check** runs whenever `--list` is supplied and reports, at most 20 at a time: a key that is not a registered builtin, a builtin the Russian list describes but the side file omits, a missing or empty `description`, a `params` list of the wrong length, a non-string `params` entry, and any English field still holding Cyrillic text (which is what a half-finished translation looks like). A failing check exits 1 without writing the generated file.

**Files:**
- Modify: `tools/extract-script-builtins.py` (add `skeleton`, `check_translations`, `--translations`, `--dump-untranslated`)
- Modify: `tools/test-extract-script-builtins.py` (pass `--translations`)
- Create: `tools/fixtures/script-builtin-translations.json`
- Modify: `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt`
- Create: `tools/script-builtin-translations.json` (the real 641-entry file)

**Interfaces:**
- Consumes: `parse_list`, `parse_cfg`, `build`, `render` (Tasks 2-3).
- Produces: `skeleton(merged)` → the side-file shape for every described builtin; `check_translations(merged, translations)` → a list of human-readable problem strings; the CLI options `--translations PATH` and `--dump-untranslated PATH`; and the committed `tools/script-builtin-translations.json`, which Task 5 feeds into the real regeneration.

- [ ] **Step 1: Write the fixture side file and update the golden**

Create `tools/fixtures/script-builtin-translations.json`:

```json
{
  "ChangeState": {
    "description": "Switches a ship's State to another one, ignoring the normal transition scheme",
    "params": [
      "the state (a name as str or a number as int)",
      "the ship (by default the state changes for the ship in the current CurShip state)"
    ],
    "verified": false
  },
  "Dist": {
    "description": "Returns the distance between two objects in a system",
    "params": ["the first object", "the second object"],
    "verified": true
  },
  "GRun": {
    "description": "Takes no arguments, runs the current script (global code only)",
    "params": [],
    "verified": false
  },
  "ShipMoney": {
    "description": "Returns or sets a ship's current money",
    "params": ["the ship", "the amount of money to set"],
    "verified": false
  }
}
```

(`Dist` is marked verified only so the golden pins the `EnglishVerified = true` emission path; the real file ships every entry `false`.)

Replace `tools/fixtures/expected-ScriptBuiltins.Generated.cs.txt` with:

```csharp
// <auto-generated />
// Generated by tools/extract-script-builtins.py. Do not edit by hand.
// Sources: aScriptFun.pas (names, arity), Script functions list.txt (Russian text),
// RScript cfg.txt Function block (parameter names and types),
// tools/script-builtin-translations.json (English text).
namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptLang;

internal static class ScriptBuiltinTable
{
    internal static readonly ScriptBuiltin[] Entries =
    [
        new("ChangeState", 1, 2)
        {
            DescriptionEn = "Switches a ship's State to another one, ignoring the normal transition scheme",
            DescriptionRu = "сменить State корабля на другой, игнорируя обычную схему переходов",
            Parameters =
            [
                new("a", null, "the state (a name as str or a number as int)", "стэйт (название как str или номер как int)", false),
                new("b", null, "the ship (by default the state changes for the ship in the current CurShip state)", "корабль (по умолчанию стэйт будет изменён для корабля в текущем стэйте CurShip)", true),
            ],
        },
        new("Dist", 2, 2)
        {
            ReturnType = "int",
            DescriptionEn = "Returns the distance between two objects in a system",
            DescriptionRu = "возвращает расстояние между двумя объектами в системе",
            EnglishVerified = true,
            Parameters =
            [
                new("a", "<Ship,Place,Star,Planet>", "the first object", "первый объект", false),
                new("b", "<Ship,Place,Star,Planet>", "the second object", "второй объект", false),
            ],
        },
        new("GRun", -1, -1)
        {
            DescriptionEn = "Takes no arguments, runs the current script (global code only)",
            DescriptionRu = "без аргументов, запускает текущий скрипт (работает только из глобал-кода скрипта)",
        },
        new("HaveCommunicator", -1, -1),
        new("ShipMoney", 1, 2)
        {
            ReturnType = "int",
            DescriptionEn = "Returns or sets a ship's current money",
            DescriptionRu = "возвращает или устанавливает текущее количество денег корабля",
            Parameters =
            [
                new("a", "<Ship>", "the ship", "корабль", false),
                new("b", "int", "the amount of money to set", "какое количество денег установить", true),
            ],
        },
    ];
}
```

In `tools/test-extract-script-builtins.py`, extend the command list again — after the `--cfg` entries, add:

```python
            "--translations",
            os.path.join(FIXTURES, "script-builtin-translations.json"),
```

- [ ] **Step 2: Run the golden to verify it fails**

Run: `python tools/test-extract-script-builtins.py`
Expected: FAIL — `unrecognized arguments: --translations …`, reported as `FAIL: the extractor exited 2`.

- [ ] **Step 3: Add the side file, the drift check and the dump mode**

In `tools/extract-script-builtins.py`, add `import json` to the import block (before `import re`) and add this constant after `LIST_PARAM`:

```python
CYRILLIC = re.compile(r"[\u0400-\u04ff]")
```

After `build`, add both functions:

```python
def skeleton(merged):
    """The side-file shape for every builtin the Russian list describes."""
    return {
        name: {
            "description": description,
            "verified": False,
            "params": [russian for _, _, russian, _ in params],
        }
        for name, _low, _high, _returns, description, params in merged
        if description is not None
    }


def check_translations(merged, translations):
    known = {name for name, _l, _h, _r, _d, _p in merged}
    problems = []
    for name in sorted(translations):
        if name not in known:
            problems.append("%s: not a registered builtin" % name)
    for name, _low, _high, _returns, description, params in merged:
        if description is None:
            continue
        entry = translations.get(name)
        if entry is None:
            problems.append("%s: missing from the side file" % name)
            continue
        english = entry.get("description")
        if not isinstance(english, str) or not english.strip():
            problems.append("%s: 'description' must be a non-empty string" % name)
        elif CYRILLIC.search(english):
            problems.append("%s: 'description' still holds Cyrillic text" % name)
        english_params = entry.get("params", [])
        if not isinstance(english_params, list) or len(english_params) != len(params):
            found = len(english_params) if isinstance(english_params, list) else "a non-list"
            problems.append("%s: 'params' must hold %d entries, found %s" % (name, len(params), found))
            continue
        for index, value in enumerate(english_params):
            if value is None:
                continue
            if not isinstance(value, str):
                problems.append("%s: params[%d] must be a string or null" % (name, index))
            elif CYRILLIC.search(value):
                problems.append("%s: params[%d] still holds Cyrillic text" % (name, index))
    return problems
```

In `main`, add the two options after `--cfg`:

```python
    parser.add_argument("--translations", dest="translations_path", help="path to the English side file")
    parser.add_argument("--dump-untranslated", dest="dump_path", help="write the entries still needing English and stop")
```

Then replace the `merged = build(...)` line and everything down to (but not including) the `with open(args.target, ...)` write with:

```python
    merged = build(entries, listed, cfg)

    translations = {}
    if args.translations_path:
        with open(args.translations_path, encoding="utf-8") as handle:
            translations = json.load(handle)

    if args.dump_path:
        pending = {name: value for name, value in skeleton(merged).items() if name not in translations}
        with open(args.dump_path, "w", encoding="utf-8", newline="\n") as handle:
            json.dump(pending, handle, ensure_ascii=False, indent=2, sort_keys=True)
            handle.write("\n")
        print("%d entries still need English -> %s" % (len(pending), args.dump_path))
        return 0

    if listed:
        problems = check_translations(merged, translations)
        if problems:
            for problem in problems[:20]:
                print("error: " + problem, file=sys.stderr)
            if len(problems) > 20:
                print("error: ... and %d more" % (len(problems) - 20), file=sys.stderr)
            print("Run again with --dump-untranslated to write the entries still needing English.", file=sys.stderr)
            return 1
```

Finally change the two remaining `render(merged, {})` and summary lines: `render(merged, translations)`.

- [ ] **Step 4: Run the golden to verify it passes**

Run: `python tools/test-extract-script-builtins.py`
Expected: `PASS: the fixture run matches the golden output`

Prove the gate bites, using a deliberately broken copy of the fixture side file:

```powershell
python - <<'PY'
import json
d = json.load(open("tools/fixtures/script-builtin-translations.json", encoding="utf-8"))
del d["GRun"]
d["Dist"]["params"][0] = "первый объект"
json.dump(d, open("$env:TEMP/bad-translations.json", "w", encoding="utf-8"), ensure_ascii=False, indent=2, sort_keys=True)
PY
python tools/extract-script-builtins.py tools/fixtures/aScriptFun-slice.pas "$env:TEMP/probe.cs" --list tools/fixtures/script-functions-list-slice.txt --cfg tools/fixtures/cfg-slice.txt --translations "$env:TEMP/bad-translations.json"
```

Expected: exit code 1 with

```
error: Dist: params[0] still holds Cyrillic text
error: GRun: missing from the side file
Run again with --dump-untranslated to write the entries still needing English.
```

Delete `$env:TEMP/bad-translations.json` and `$env:TEMP/probe.cs`.

- [ ] **Step 5: Commit the extractor half**

```powershell
git add tools/extract-script-builtins.py tools/test-extract-script-builtins.py tools/fixtures
git commit -m "feat(script): gate builtin English on a side file"
```

- [ ] **Step 6: Dump the entries needing translation**

```powershell
python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" --dump-untranslated tools/untranslated.json
```

Expected: `641 entries still need English -> tools/untranslated.json` and a ~285 KB file holding 641 entries and 1,207 parameter slots, each carrying the Russian text in the `description` / `params` fields.

Create `tools/script-builtin-translations.json` holding just `{}` for now, so the batches below have somewhere to merge into.

- [ ] **Step 7: Translate, in batches of about 40 builtins**

Repeat until the dump reports 0 entries. For each batch:

1. Read the first ~40 still-untranslated entries out of `tools/untranslated.json` (they are sorted by name, so the batches are stable).
2. Translate each `description` and each non-null `params` entry from Russian into English. Rules:
   - Use the terms the **English release of the game** uses: Ranger, Peleng, Maloc, Fei, Gaal, Kling, hyperspace, black hole, Coalition, Dominator, artifact, micromodule, hull, droid, Tranclucator. Do not invent new coinages and do not transliterate a term the game already translates.
   - Keep identifiers exactly as written: builtin names (`CurShip`, `Dist()`), types (`str`, `int`, `dword`), state and parameter names, and cache paths (`Bm.Tail.TailName00`).
   - Keep the source's voice: descriptions start lowercase in Russian and read as a verb phrase ("returns the distance between two objects in a system"); parameter texts are noun phrases ("the first object").
   - Do not add information the Russian text does not carry, and do not drop its parenthetical caveats.
   - Leave a `null` params slot as `null`.
   - Leave `verified` at `false` for every entry.
3. Merge the batch into `tools/script-builtin-translations.json`, keeping the file sorted by key with 2-space indent:

```powershell
python - <<'PY'
import json

with open("tools/script-builtin-translations.json", encoding="utf-8") as handle:
    current = json.load(handle)
with open("tools/batch.json", encoding="utf-8") as handle:
    current.update(json.load(handle))
with open("tools/script-builtin-translations.json", "w", encoding="utf-8", newline="\n") as handle:
    json.dump(current, handle, ensure_ascii=False, indent=2, sort_keys=True)
    handle.write("\n")
print("%d entries translated so far" % len(current))
PY
```

4. Re-dump to see what is left, which also confirms the merge parsed:

```powershell
python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" --dump-untranslated tools/untranslated.json
```

5. Commit the batch before starting the next one, so a long run is resumable:

```powershell
git add tools/script-builtin-translations.json
git commit -m "chore(script): translate builtin batch N"
```

- [ ] **Step 8: Verify the drift check passes and clean up**

```powershell
python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" "$env:TEMP/builtins-probe.cs" --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" --translations tools/script-builtin-translations.json
```

Expected: exit 0 with `647 builtins: 306 fixed, 277 ranged, 64 unknown; 641 described, 59 typed from cfg.txt` and no `error:` lines. Delete `$env:TEMP/builtins-probe.cs` and `tools/untranslated.json` (the dump is a scratch artefact and is never committed).

- [ ] **Step 9: Commit**

```powershell
git add tools/script-builtin-translations.json
git commit -m "chore(script): finish builtin English side file"
```

---

### Task 5: Regenerate the real table and pin it with data-driven tests

**Files:**
- Modify: `src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs` (regenerated in full)
- Modify: `tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs` (append the data-driven tests)

**Interfaces:**
- Consumes: `ScriptBuiltin`, `ScriptBuiltinParameter`, `Signature` (Task 1); the extractor and the side file (Tasks 2-4); `ScriptBuiltins.All`, `ScriptBuiltins.Find`.
- Produces: the committed table the modder's `ScriptBuiltinRegistry`, `ScriptCompletionProvider`, `ScriptHoverProvider` and `ScriptSignatureHelpProvider` read.

- [ ] **Step 1: Write the failing tests**

Append inside the `ScriptBuiltinsTests` class (before its closing brace) in `tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs`:

```csharp
    [Fact]
    public void EveryRegisteredBuiltinRendersASignature()
    {
        Assert.Equal(647, ScriptBuiltins.All.Count);
        foreach (var builtin in ScriptBuiltins.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(builtin.Signature), builtin.Name);
            Assert.Contains(builtin.Name + "(", builtin.Signature, StringComparison.Ordinal);
            Assert.EndsWith(")", builtin.Signature, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MostBuiltinsCarryARussianDescriptionAndSomeCarryTypes()
    {
        Assert.Equal(641, ScriptBuiltins.All.Count(b => b.DescriptionRu is not null));
        Assert.Equal(641, ScriptBuiltins.All.Count(b => b.DescriptionEn is not null));
        Assert.Equal(568, ScriptBuiltins.All.Count(b => b.Parameters.Count > 0));
        Assert.Equal(49, ScriptBuiltins.All.Count(b => b.Parameters.Any(p => p.Type is not null)));
        Assert.Equal(39, ScriptBuiltins.All.Count(b => b.ReturnType is not null));
        Assert.All(ScriptBuiltins.All, b => Assert.False(b.EnglishVerified));
    }

    [Fact]
    public void DistTakesTwoTypedParametersFromCfgTxt()
    {
        var dist = ScriptBuiltins.Find("Dist");

        Assert.NotNull(dist);
        Assert.Equal("int", dist.ReturnType);
        Assert.Equal(2, dist.Parameters.Count);
        Assert.Equal("a", dist.Parameters[0].Name);
        Assert.Equal("b", dist.Parameters[1].Name);
        Assert.All(dist.Parameters, p => Assert.Equal("<Ship,Place,Star,Planet>", p.Type));
        Assert.All(dist.Parameters, p => Assert.False(p.Optional));
        Assert.All(dist.Parameters, p => Assert.NotNull(p.DescriptionRu));
        Assert.All(dist.Parameters, p => Assert.NotNull(p.DescriptionEn));
        Assert.Equal("int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)", dist.Signature);
    }

    [Fact]
    public void ChangeStateTakesItsParametersFromTheRussianListWithTheOptionalBlockApplied()
    {
        var changeState = ScriptBuiltins.Find("ChangeState");

        Assert.NotNull(changeState);
        Assert.Null(changeState.ReturnType);
        Assert.Equal(2, changeState.Parameters.Count);
        Assert.All(changeState.Parameters, p => Assert.Null(p.Type));
        Assert.False(changeState.Parameters[0].Optional);
        Assert.True(changeState.Parameters[1].Optional);
        Assert.All(changeState.Parameters, p => Assert.NotNull(p.DescriptionRu));
        Assert.Equal("ChangeState(a, [b])", changeState.Signature);
    }

    [Fact]
    public void ShipMoneyMergesTheCfgTypesWithTheRussianText()
    {
        var shipMoney = ScriptBuiltins.Find("ShipMoney");

        Assert.NotNull(shipMoney);
        Assert.Equal("int ShipMoney(<Ship> a, [int b])", shipMoney.Signature);
    }

    [Fact]
    public void ABuiltinNeitherReferenceDescribesHasNullTextAndStillRendersASignature()
    {
        var orphan = ScriptBuiltins.Find("HaveCommunicator");

        Assert.NotNull(orphan);
        Assert.Null(orphan.DescriptionEn);
        Assert.Null(orphan.DescriptionRu);
        Assert.Null(orphan.ReturnType);
        Assert.Empty(orphan.Parameters);
        Assert.False(orphan.ArityKnown);
        Assert.Equal("HaveCommunicator()", orphan.Signature);
        Assert.Equal("arity unknown", ScriptBuiltins.ArityText(orphan));
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptBuiltinsTests"; dotnet build-server shutdown`
Expected: the six new tests FAIL — `MostBuiltinsCarryARussianDescriptionAndSomeCarryTypes` with `Assert.Equal() Failure: Expected: 641, Actual: 0`, and the four lookups with `Assert.NotNull(dist.ReturnType)`-style failures because the committed table still has no metadata.

- [ ] **Step 3: Regenerate the table**

```powershell
python tools/extract-script-builtins.py "D:/Repositories/Personal/Space-Rangers-Universe-Sources/aScriptFun.pas" src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs --list "D:/Repositories/Personal/Space-Rangers-Universe-Sources/Script functions list.txt" --cfg "D:/Games Modding/SRHD/_tools/RScript_4.15f/cfg.txt" --translations tools/script-builtin-translations.json
```

Expected: `647 builtins: 306 fixed, 277 ranged, 64 unknown; 641 described, 59 typed from cfg.txt`.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~ScriptBuiltinsTests"; dotnet build-server shutdown`
Expected: PASS, 12 tests.

If `EveryRegisteredBuiltinRendersASignature` fails on a name containing a character the renderer did not escape, fix `literal()` in the extractor rather than hand-editing the generated file, then regenerate.

- [ ] **Step 5: Confirm csharpier leaves the generated file alone**

Run: `csharpier format .; git status --short src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs`
Expected: the file is listed as modified only by the regeneration in Step 3 — csharpier must not have touched it (`.csharpierignore` from Task 2 covers it). If csharpier reformatted it, the ignore file is wrong; fix that instead of accepting the reflow, because the next regeneration would undo it.

- [ ] **Step 6: Commit**

```powershell
git add src/Darkraise/Games/SpaceRanger/Res/Formats/ScriptLang/ScriptBuiltins.Generated.cs tests/Darkraise.Tests/Games/SpaceRanger/ScriptBuiltinsTests.cs
git commit -m "feat(script): regenerate builtins with metadata"
```

---

### Task 6: `TokenKind.Builtin`, its hue, the name registry, and SrScript classification

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CodeHighlighting/TokenKind.cs:20-23` (a new value after `Function`)
- Modify: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs` (a `Builtin` colour, its two authored hexes, the `Resolve` arm, the `FromHues` assignment)
- Modify: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTokenizers.cs:1-2` (usings) and `:44` (the registry, before `For`)
- Modify: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SrScriptTokenizer.cs:174-183` (`Classify`)
- Modify: `docs/win32ui/design/code.md:34-39` ("Nine hues, hard cap")
- Test: `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SyntaxTokensTests.cs` (append), `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrScriptTokenizerTests.cs` (append)

**Interfaces:**
- Consumes: `SyntaxTheme.FromHues(AppTheme flavor, SyntaxTokens hues)`, `ThemeExemptAttribute`, `LexerCursor`, `CodeToken`.
- Produces:
  - `TokenKind.Builtin` (namespace `Darkraise.Win32UI.Controls.CodeHighlighting`).
  - `public Color SyntaxTheme.Builtin { get; init; }`, returned by `SyntaxTheme.Resolve(TokenKind.Builtin)`. Dark `#FF79C6`, light `#A01060`.
  - `public static void SyntaxTokenizers.RegisterKnownNames(CodeLanguage language, IReadOnlySet<string> names, StringComparer comparer)` — process-wide, idempotent, thread-safe.
  - `internal static bool SyntaxTokenizers.IsKnownName(CodeLanguage language, string name)` — Task 7 calls it too.
  - `SrScriptTokenizer.Classify` returns `TokenKind.Builtin` for a registered SrScript name whether or not `(` follows.

- [ ] **Step 1: Write the failing tests**

Append inside the `SyntaxTokensTests` class (before its closing brace) in `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SyntaxTokensTests.cs`:

```csharp
    // ── Builtin is a tenth hue on SyntaxTheme only: ThemeTokens.SyntaxTokens still holds nine ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Resolve_Builtin_MapsToItsOwnHue_DistinctFromFunctionAndKeyword(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.ForTheme(mode);

        Assert.Equal(palette.Builtin, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.Function, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.Keyword, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.ControlKeyword, palette.Resolve(TokenKind.Builtin));
    }

    [Fact]
    public void SyntaxTheme_BuiltinHexes_ArePinnedPerMode()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

        Assert.Equal(new Color(0xFF, 0x79, 0xC6), SyntaxTheme.Dark.Builtin);
        Assert.Equal(new Color(0xA0, 0x10, 0x60), SyntaxTheme.Light.Builtin);
    }
```

Append inside the `SrScriptTokenizerTests` class (before its closing brace) in `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrScriptTokenizerTests.cs`:

```csharp
    // Process-wide and idempotent, so a static constructor is enough: whichever test runs first
    // registers, and every other class sees the same set. The names below appear in no other
    // tokenizer assertion, so nothing else changes colour because of this.
    static SrScriptTokenizerTests() =>
        SyntaxTokenizers.RegisterKnownNames(
            CodeLanguage.SrScript,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Dist", "StarShips" },
            StringComparer.OrdinalIgnoreCase
        );

    [Fact]
    public void A_registered_builtin_call_is_a_builtin() => Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "d = Dist(a, b);", "Dist"));

    [Fact]
    public void A_registered_builtin_without_a_call_is_still_a_builtin() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "x = Dist;", "Dist"));

    [Fact]
    public void A_registered_builtin_matches_case_insensitively() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "d = starships(s);", "starships"));

    [Fact]
    public void An_unregistered_call_site_is_still_a_function() =>
        Assert.Equal(TokenKind.Function, Tok.KindOf(Lang, "  MyFunc();", "MyFunc"));

    [Fact]
    public void An_unregistered_bare_identifier_is_still_default() =>
        Assert.Equal(TokenKind.Default, Tok.KindOf(Lang, "x = MyFunc;", "MyFunc"));

    [Fact]
    public void A_keyword_wins_over_the_registry() =>
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(Lang, "if (x) { }", "if"));

    [Fact]
    public void An_unregistered_language_classifies_as_before() =>
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.CSharp, "var d = Dist(a, b);", "Dist"));
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SyntaxTokensTests|FullyQualifiedName~SrScriptTokenizerTests"; dotnet build-server shutdown`
Expected: build FAILS with `CS0117: 'TokenKind' does not contain a definition for 'Builtin'`, `CS1061: 'SyntaxTheme' does not contain a definition for 'Builtin'` and `CS0117: 'SyntaxTokenizers' does not contain a definition for 'RegisterKnownNames'`.

- [ ] **Step 3: Add the token kind**

In `src/Darkraise.Win32UI/Controls/CodeHighlighting/TokenKind.cs`, directly after the `Function` value (and before `Variable`):

```csharp
    /// <summary>Identifier naming a builtin of the host language's runtime library — a name registered
    /// through <see cref="SyntaxTokenizers.RegisterKnownNames"/>, coloured apart from a user-defined
    /// <see cref="Function"/> so a script author can see at a glance which calls the engine provides.</summary>
    Builtin,
```

- [ ] **Step 4: Add the hue**

In `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs`, after the `Function` property:

```csharp
    /// <summary>Runtime-library builtin hue — a tenth colour outside code.md's nine-hue token group,
    /// carried by <see cref="SyntaxTheme"/> alone so <see cref="ThemeTokens.SyntaxTokens"/> stays the
    /// nine authored VS 2022 hexes.</summary>
    public Color Builtin { get; init; }
```

In `Resolve`, add an arm above the `TokenKind.Function or TokenKind.Property` arm:

```csharp
            TokenKind.Builtin => Builtin,
```

In `FromHues`, add the assignment directly after `Function = hues.Function,`:

```csharp
            Builtin = flavor == AppTheme.Dark ? DarkBuiltin : LightBuiltin,
```

And beside the bracket-rainbow fields at the bottom of the class:

```csharp
    // The builtin hue is authored per mode like the nine syntax hues, but lives here rather than in
    // SyntaxTokens: VS 2022 has no builtin category, so there is no reference hex to add to that
    // group, and widening it would change every consumer of the code.md palette. Magenta is the one
    // family the VS scheme leaves free in both modes — dark #FF79C6 clears 8.04:1 against
    // SurfaceSunken and light #A01060 clears 6.72:1, both well over the §10 4.5:1 floor.
    [ThemeExempt("authored builtin hue, dark — outside the nine-hue SyntaxTokens group by design")]
    private static readonly Color DarkBuiltin = new(0xFF, 0x79, 0xC6);

    [ThemeExempt("authored builtin hue, light — outside the nine-hue SyntaxTokens group by design")]
    private static readonly Color LightBuiltin = new(0xA0, 0x10, 0x60);
```

In `docs/win32ui/design/code.md` (lines 34-39, the "**Nine hues, hard cap.**" paragraph), replace these two lines:

```markdown
keywords, so `ControlKeyword` is its own ninth hue rather than collapsing into `Keyword`. Every remaining `TokenKind`
still maps onto these — more hues makes snippets noisy, not clearer:
```

with:

```markdown
keywords, so `ControlKeyword` is its own ninth hue rather than collapsing into `Keyword`. `Builtin` is the one
exception and is deliberately NOT part of this group: a host application registers the names of its runtime library
(`SyntaxTokenizers.RegisterKnownNames`) and those are coloured with an authored magenta carried by `SyntaxTheme` alone
— dark `#FF79C6` (8.04:1 on `SurfaceSunken`), light `#A01060` (6.72:1) — because VS 2022 has no builtin category to
borrow a hex from and widening `ThemeTokens.SyntaxTokens` would change every consumer of this table. Every remaining
`TokenKind` still maps onto the nine — more hues makes snippets noisy, not clearer:
```

- [ ] **Step 5: Add the name registry**

In `src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTokenizers.cs`, after the `namespace` line add:

```csharp
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
```

Then, inside the class and directly above `public static ISyntaxTokenizer For(CodeLanguage language)`:

```csharp
    private static readonly ConcurrentDictionary<CodeLanguage, IReadOnlySet<string>> _knownNames = new();

    /// <summary>
    /// Register the names a host application's runtime library exposes for <paramref name="language"/>,
    /// so its tokenizer can colour them <see cref="TokenKind.Builtin"/>. Process-wide and idempotent:
    /// a later call for the same language replaces the set, and the framework never inspects the names,
    /// which is what keeps the tokenizers independent of any game or host library.
    /// </summary>
    public static void RegisterKnownNames(CodeLanguage language, IReadOnlySet<string> names, StringComparer comparer)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(comparer);
        _knownNames[language] = new HashSet<string>(names, comparer);
    }

    internal static bool IsKnownName(CodeLanguage language, string name) =>
        _knownNames.TryGetValue(language, out var names) && names.Contains(name);
```

- [ ] **Step 6: Classify registered names in SrScript**

In `src/Darkraise.Win32UI/Controls/CodeHighlighting/SrScriptTokenizer.cs`, replace `Classify` (lines 174-183) with:

```csharp
    private static TokenKind Classify(string text, in LexerCursor c)
    {
        if (_keywords.Contains(text))
            return TokenKind.Keyword;
        if (_types.Contains(text))
            return TokenKind.Type;
        // A builtin reads as a builtin even without the parentheses: script sources pass them by name
        // (ImportedFunction('Dist')) as often as they call them.
        if (SyntaxTokenizers.IsKnownName(CodeLanguage.SrScript, text))
            return TokenKind.Builtin;
        if (NextNonSpaceIsCall(in c))
            return TokenKind.Function;
        return TokenKind.Default;
    }
```

- [ ] **Step 7: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SyntaxTokensTests|FullyQualifiedName~SrScriptTokenizerTests|FullyQualifiedName~SyntaxThemesTests|FullyQualifiedName~TokenizerSemanticTests|FullyQualifiedName~TokenizerInvariantTests"; dotnet build-server shutdown`
Expected: PASS. `SyntaxThemesTests` is included because every named preset resolves through `FromHues` and now carries a `Builtin`; `TokenizerSemanticTests` and `TokenizerInvariantTests` are included because the registry is process-wide and they must be unaffected.

- [ ] **Step 8: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/CodeHighlighting/TokenKind.cs src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTheme.cs src/Darkraise.Win32UI/Controls/CodeHighlighting/SyntaxTokenizers.cs src/Darkraise.Win32UI/Controls/CodeHighlighting/SrScriptTokenizer.cs docs/win32ui/design/code.md tests/Darkraise.Tests/Win32UI/CodeHighlighting/SyntaxTokensTests.cs tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrScriptTokenizerTests.cs
git commit -m "feat(codehl): add Builtin token and name registry"
```

---

### Task 7: SrConfig keys resolve against the registry

**Files:**
- Modify: `src/Darkraise.Win32UI/Controls/CodeHighlighting/SrConfigTokenizer.cs:107-113` (the key/section classification)
- Test: `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrConfigTokenizerTests.cs` (create)

**Interfaces:**
- Consumes: `SyntaxTokenizers.RegisterKnownNames`, `SyntaxTokenizers.IsKnownName`, `TokenKind.Builtin` (Task 6).
- Produces: a key (an identifier immediately before `=`) that is registered for `CodeLanguage.SrConfig` is `TokenKind.Builtin`; every other key stays `TokenKind.Property`, section names stay `TokenKind.Type`, and `<bon…>` markers stay `TokenKind.Annotation`.

- [ ] **Step 1: Write the failing tests**

Create `tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrConfigTokenizerTests.cs`:

```csharp
namespace Darkraise.Tests.Win32UI.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

public class SrConfigTokenizerTests
{
    private const CodeLanguage Lang = CodeLanguage.SrConfig;

    // "Hull" appears in no other SrConfig assertion (TokenizerSemanticTests uses Desc, Priority and
    // ABMap), so this process-wide registration cannot recolour another class's expectations.
    static SrConfigTokenizerTests() =>
        SyntaxTokenizers.RegisterKnownNames(
            Lang,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Hull" },
            StringComparer.OrdinalIgnoreCase
        );

    [Fact]
    public void A_registered_key_is_a_builtin() => Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "Hull=120", "Hull"));

    [Fact]
    public void A_registered_key_matches_case_insensitively() => Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "hull=120", "hull"));

    [Fact]
    public void An_unregistered_key_is_a_property() => Assert.Equal(TokenKind.Property, Tok.KindOf(Lang, "Speed=120", "Speed"));

    [Fact]
    public void A_registered_name_used_as_a_section_is_still_a_type() =>
        Assert.Equal(TokenKind.Type, Tok.KindOf(Lang, "Hull ^{", "Hull"));

    [Fact]
    public void A_bonus_marker_is_still_an_annotation() =>
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(Lang, "Desc=gives <bonHull> and more", "<bonHull>"));

    [Fact]
    public void The_equals_sign_and_the_value_are_unchanged()
    {
        Assert.Equal(TokenKind.Operator, Tok.KindOf(Lang, "Hull=120", "="));
        Assert.Equal(TokenKind.Number, Tok.KindOf(Lang, "Hull=120", "120"));
    }

    [Fact]
    public void Every_character_is_still_covered() => Tok.AssertInvariants(Lang, "Hull=120\nSpeed=<clr>fast<clrEnd>\nABMap ^{\n}\n");
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SrConfigTokenizerTests"; dotnet build-server shutdown`
Expected: `A_registered_key_is_a_builtin` and `A_registered_key_matches_case_insensitively` FAIL with `Assert.Equal() Failure: Expected: Builtin, Actual: Property`. The other five pass.

- [ ] **Step 3: Consult the registry when classifying a key**

In `src/Darkraise.Win32UI/Controls/CodeHighlighting/SrConfigTokenizer.cs`, replace the classification block (the `// Classify by what follows` comment through the `output.Add` that follows it) with:

```csharp
            // Classify by what follows (key before '=', section name before '{'/'^'/'~').
            c.SkipWhitespace();
            var kind =
                !c.Eof && c.Current == '='
                    ? SyntaxTokenizers.IsKnownName(CodeLanguage.SrConfig, line.Substring(nameStart, nameLen))
                        ? TokenKind.Builtin
                        : TokenKind.Property
                : !c.Eof && c.Current is '{' or '^' or '~' ? TokenKind.Type
                : TokenKind.Default;
            output.Add(new CodeToken(nameStart, nameLen, kind));
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj --filter "FullyQualifiedName~SrConfigTokenizerTests|FullyQualifiedName~TokenizerSemanticTests|FullyQualifiedName~TokenizerInvariantTests"; dotnet build-server shutdown`
Expected: PASS.

- [ ] **Step 5: Format and commit**

```powershell
csharpier format .
git add src/Darkraise.Win32UI/Controls/CodeHighlighting/SrConfigTokenizer.cs tests/Darkraise.Tests/Win32UI/CodeHighlighting/SrConfigTokenizerTests.cs
git commit -m "feat(codehl): colour registered SrConfig keys"
```

---

### Task 8: Whole-solution build and full suite

**Files:**
- No source changes expected. Test: the whole `tests/Darkraise.Tests` project plus the extractor golden.

**Interfaces:**
- Consumes: Tasks 1-7.
- Produces: a green framework suite on `feat/script-builtin-metadata` — the gate the modder's `feat/script-builtin-help` branch builds on.

- [ ] **Step 1: Confirm Win32UI still has no game reference**

Run: `git grep -n "Darkraise.Games" -- src/Darkraise.Win32UI; git grep -n "Darkraise.csproj" -- src/Darkraise.Win32UI/Darkraise.Win32UI.csproj`
Expected: no output from either. Any hit means a tokenizer reached for `ScriptBuiltins` directly instead of the registry — undo it.

- [ ] **Step 2: Run the extractor golden**

Run: `python tools/test-extract-script-builtins.py`
Expected: `PASS: the fixture run matches the golden output`

- [ ] **Step 3: Build the whole solution**

Run: `dotnet build "Darkraise Framework.slnx"; dotnet build-server shutdown`
Expected: `0 Error(s)`. A DRUI020 error here means a colour literal landed outside a `[ThemeExempt]` member — move it onto the exempted field rather than suppressing the rule.

- [ ] **Step 4: Run the full test suite**

Run: `dotnet test tests/Darkraise.Tests/Darkraise.Tests.csproj; dotnet build-server shutdown`
Expected: every test passes. A failure outside the classes this plan touched is almost certainly a tokenizer test seeing a name this plan's test classes registered process-wide; read the assertion, and if so rename the registered probe name rather than relaxing the older test.

- [ ] **Step 5: Confirm nothing is left running and report**

Run: `Get-Process -Name dotnet,VBCSCompiler,MSBuild,python -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,StartTime`
Expected: no process started by this session remains (the `build-server shutdown` calls end the compiler servers; kill by PID only what you started). Then report the branch name and the commit list; do not merge or push.

---

## Self-review

**Spec coverage.**

| Spec item | Task |
|---|---|
| `ScriptBuiltinParameter` record | Task 1 step 4 |
| `ScriptBuiltin.ReturnType / Parameters / DescriptionEn / DescriptionRu / EnglishVerified / Signature` | Task 1 step 4 |
| `ArityText` unchanged | Task 1 step 2 (`MetadataDoesNotDisturbTheExistingArityMembers`) |
| Extractor takes the Russian list | Task 2 |
| Extractor takes `cfg.txt` | Task 3 |
| Extractor takes the JSON side file | Task 4 steps 1-3 |
| Precedence: cfg names/types else list; descriptions from the list; English from the side file | Task 3 step 3 (`build`'s cfg branch), Task 4 step 3 (`render`) |
| Unregistered names dropped | Task 2 step 4 (`registered` filter), Task 3 step 3 (same filter for cfg) |
| Extractor errors on side-file drift | Task 4 step 3 (`check_translations`), proven in step 4 |
| Generated file gains the new columns | Task 2/3/4 `render`, landed on real data in Task 5 |
| The translation task itself, every entry `verified: false` | Task 4 steps 6-9 |
| `TokenKind.Builtin` themed distinctly in light and dark | Task 6 steps 3-4 |
| `SyntaxTokenizers.RegisterKnownNames`, process-wide and idempotent | Task 6 step 5 |
| `SrScriptTokenizer.Classify` returns `Builtin` with or without `(` | Task 6 step 6 |
| `SrConfigTokenizer` key returns `Builtin` | Task 7 step 3 |
| `<bon…>` stays `Annotation` | Task 7 step 1 (`A_bonus_marker_is_still_an_annotation`) |
| `KeywordCompletionProvider` unchanged | Not touched by any task; asserted implicitly by the full suite in Task 8 |
| `Darkraise.Win32UI` keeps no game reference | Task 8 step 1 |
| Test: every entry has `Signature` | Task 5 step 1 |
| Test: `Dist` has two typed parameters from cfg | Task 5 step 1 |
| Test: `ChangeState` parameters from the list with `Optional` | Task 5 step 1 |
| Test: an entry with no description has null descriptions and no exception | Task 5 step 1 (`HaveCommunicator`) |
| Test: extractor golden over fixture slices in `tools/fixtures` | Tasks 2-4, run again in Task 8 |
| Test: `SrScriptTokenizerTests` (`Dist(`, `MyFunc(`, bare `Dist`, unregistered language) | Task 6 step 1 |
| Test: `SrConfigTokenizerTests` (registered key, unregistered key, `<bonHull>`) | Task 7 step 1 |

**Placeholder scan.** No "TBD", "similar to Task N", "add appropriate…" or bare prose steps. Every code step carries its full code, including all four stages of the Python file and all three stages of the golden fixture.

**Type consistency.** `ScriptBuiltinParameter` and every `ScriptBuiltin` member defined in Task 1 are the names Tasks 5-7 and the modder's plan use verbatim. `positional_name`, `parse_list`, `parse_cfg`, `split_cfg_args`, `build`, `render`, `literal`, `skeleton`, `check_translations` are each defined once (Tasks 2-4) and referenced only by later steps of the same file. `SyntaxTokenizers.RegisterKnownNames` / `IsKnownName` are defined in Task 6 step 5 and consumed in Task 6 step 6 and Task 7 step 3. `SyntaxTheme.Builtin`, `DarkBuiltin` and `LightBuiltin` are defined and used only in Task 6 step 4. The golden fixture file name `expected-ScriptBuiltins.Generated.cs.txt` and the fixture slice names are identical across Tasks 2, 3 and 4.

**Interface parity with the modder's plan.** `D:\Repositories\Personal\darkraise-modder\docs\superpowers\plans\2026-09-02-script-builtin-help.md` names, in its Global Constraints, exactly: `ScriptBuiltinParameter(string Name, string? Type, string? DescriptionEn, string? DescriptionRu, bool Optional)`; `ScriptBuiltin(string Name, int MinArity, int MaxArity)` with `ReturnType`, `Parameters` (default `[]`), `DescriptionEn`, `DescriptionRu`, `EnglishVerified`, `Signature`, `ArityKnown`, `ArityIsFixed`; `ScriptBuiltins.All`, `Find`, `ArityText`; `TokenKind.Builtin`; and `SyntaxTokenizers.RegisterKnownNames(CodeLanguage, IReadOnlySet<string>, StringComparer)`. All are produced here with the same spelling and the same signature; `ScriptBuiltins.All` stays `IReadOnlyList<ScriptBuiltin>` and `Find` stays case-insensitive. The modder's `ScriptSignatureHelpProvider.ParameterLabel` renders `"{Type} {Name}"` or `Name` alone, which matches the parameter shape this plan emits (a synthesized positional `a`, `b`, `c` … when the source gives only a type, the source's own word when it gives a name).
