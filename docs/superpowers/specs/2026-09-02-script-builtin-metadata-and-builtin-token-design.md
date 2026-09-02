# Script builtin metadata and the Builtin token — design

Date: 2026-09-02
Repo: `darkraise-framework`
Status: approved by the owner in chat; the framework half of sub-project E of the 2026-09-02
review. The consumer half is `darkraise-modder/docs/superpowers/specs/2026-09-02-mod-context-
design.md`.

## Why

- `ScriptBuiltin(Name, MinArity, MaxArity)` (`Res/Formats/ScriptLang/ScriptBuiltins.cs`) is
  647 names with arity and nothing else; `ScriptBuiltins.Generated.cs` is produced by
  `tools/extract-script-builtins.py` from `aScriptFun.pas`.
- Descriptions exist in Russian in `Space-Rangers-Universe-Sources/Script functions list.txt`
  (UTF-16, 5,629 lines): a `Name - description:` line, then tab-indented `N - parameter;` lines,
  optional `Опционально:` and `Примечание:` blocks. RScript 4.15f `cfg.txt` `Function {}`
  holds 65 typed signatures `ret ~Name ~args` with argument types such as
  `<Group>,<Star,Planet,Place>`. Neither is consumed.
- `SrScriptTokenizer.Classify` colours any identifier followed by `(` as `Function`
  (`SrScriptTokenizer.cs:174-182`) and never consults the builtin table, so user functions
  and builtins look the same; `Darkraise.Win32UI` has no reference to the game library.
- `SrConfigTokenizer` types section names and keys generically (`Type`, `Property`) and
  already lexes `<bon…>` tags as `Annotation`.

## Decisions

1. English descriptions are a one-time machine translation committed with an
   `EnglishVerified = false` flag; Russian originals are kept alongside.
2. The tokenizer stays game-agnostic: it classifies against a name set registered at startup,
   not against the game library.

## Changes

### 1. Builtin metadata

```csharp
public sealed record ScriptBuiltinParameter(string Name, string? Type, string? DescriptionEn, string? DescriptionRu, bool Optional);

public sealed record ScriptBuiltin(string Name, int MinArity, int MaxArity)
{
    public string? ReturnType { get; init; }
    public IReadOnlyList<ScriptBuiltinParameter> Parameters { get; init; } = [];
    public string? DescriptionEn { get; init; }
    public string? DescriptionRu { get; init; }
    public bool EnglishVerified { get; init; }
    public string Signature => …; // "int Dist(<Ship,Place,Star,Planet> a, <Ship,Place,Star,Planet> b)"
}
```

`extract-script-builtins.py` takes two optional extra inputs, the Russian list and `cfg.txt`,
and a JSON side file `tools/script-builtin-translations.json` (`{name: {description, params:
[...]}}`) holding the English column. Precedence per builtin: parameter names and types from
`cfg.txt` when it has the name, else parameter lines from the Russian list; descriptions from
the list; English from the side file. A name in either source that is not in the 647
registrations is dropped. The generated file gains the new columns; `ArityText` is unchanged.

The English side file is produced during implementation by translating the extracted Russian
entries; it is reviewed by the owner over time and `EnglishVerified` flips per entry as they
are confirmed. The extractor errors when the side file is missing an entry the Russian list
has, so the two cannot drift silently.

### 2. `TokenKind.Builtin` and the known-name registry

- `TokenKind` gains `Builtin`, themed with its own colour in `SyntaxTheme` (defaults: a
  distinct hue from `Function` in both light and dark themes).
- `SyntaxTokenizers` gains `RegisterKnownNames(CodeLanguage language, IReadOnlySet<string>
  names, StringComparer comparer)`. `SrScriptTokenizer.Classify` returns `Builtin` for an
  identifier in the SrScript set (case-insensitive, matching `ScriptBuiltins.Find`) whether or
  not a `(` follows; otherwise the current rule. `SrConfigTokenizer` returns `Builtin` for a
  key (the identifier before `=`) in the SrConfig set. `KeywordCompletionProvider` is unchanged.
- Registration is process-wide and idempotent; tests call it in setup.

## Tests

- `ScriptBuiltinsTests`: every entry has `Signature`; `Dist` has two typed parameters from
  `cfg.txt`; `ChangeState` has parameters from the list with `Optional` set for the
  `Опционально` block; an entry with no description has null descriptions and no exception.
- Extractor: a golden run over fixture slices of the three inputs checked into `tools/fixtures`.
- `SrScriptTokenizerTests`: `Dist(` is `Builtin`, `MyFunc(` is `Function`, `Dist` without a
  call is `Builtin`; unregistered language behaves as today.
- `SrConfigTokenizerTests`: a registered key is `Builtin`, an unregistered key is `Property`,
  `<bonHull>` stays `Annotation`.

## Out of scope

- Hover, signature help and completion providers (modder).
- Translating anything but the builtin descriptions.
