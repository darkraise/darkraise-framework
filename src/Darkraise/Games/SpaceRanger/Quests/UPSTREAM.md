# Upstream: roginvs/space-rangers-quest

The quest reader, formula language and random generator here are ported from
https://github.com/roginvs/space-rangers-quest at commit `8d9a321365b3a462965dd089283cb18b2089253c`
(2025-07-30), MIT licence (see `THIRD-PARTY-NOTICES.md` at the repository root). Nothing of upstream is kept
outside this repository: to re-check a port, fetch that commit again.

| Ours | Upstream |
|---|---|
| `Io/QuestReader.cs` | `src/lib/qmreader.ts` (the `.qmm` paths only) |
| `Io/QuestWriter.cs` | none: the exact inverse of `QuestReader`, not a port of `src/lib/qmwriter.ts` |
| `Formula/FormulaScanner.cs`, `Formula/FormulaParser.cs` | `src/lib/formula/scanner.ts`, `src/lib/formula/parser.ts` |
| `Formula/FormulaEvaluator.cs`, `Formula/QuestFormula.cs` | `src/lib/formula/calculator.ts`, `src/lib/formula/index.ts` |
| `Formula/AleaRandom.cs` | `src/lib/alea.ts`, `src/lib/randomFunc.ts` |
| `tests/.../Quests/Fixtures/*.qmm` | `src/test/*.qmm` |

## Names

Model names are C#-style rather than upstream's: `showingInfo` → `Ranges`, `critValueString` → `CritText`,
`img`/`sound`/`track` → `Image`/`Sound`/`Track`, `locX`/`locY` → `X`/`Y`, `paramsChanges` → `Changes`,
`paramsConditions` → `Conditions` (each entry's `paramId`/`paramN` → `ParameterNumber`), `changingFormula` →
`Formula`, `jumpingCountLimit` → `JumpingCountLimit`, `showingOrder` → `ShowingOrder`. Flags upstream turns into
booleans (`dayPassed`, `active`, `showWhenZero`, `isMoney`, `alwaysShow`, `isTextByFormula`) keep their stored byte
or int here. Upstream's `isChangePercentage`/`isChangeValue`/`isChangeFormula` fold into the one byte `Kind`, its
`isStarting`/`isSuccess`/… into `Type`, a range's `str` is `Text`, and its separate `texts` and `media` lists are one
`Texts` list of `QuestLocationText`.

## Kept on purpose

- **`a to b` with both ends negative** picks from `[a..0]`, because upstream seeds its maximum with 0 (and its
  minimum with 2,000,000,000). Kept: quests were authored against the game's behaviour, which upstream mirrors, and
  whether the game does the same is unverified. Sub-project 4's player tests revisit it.

## Deviations

- **Nothing is normalised.** Upstream's writer forces the header word, zeroes the three unknown parameter bytes,
  writes an absent string as a present empty one, rebuilds change and condition lists from dense per-parameter
  arrays and defaults missing version numbers. Ours keeps every raw value, so an untouched quest writes back byte
  for byte.
- **String flags.** Upstream reads any non-zero flag as "present". Ours rejects a flag other than 0 or 1, because
  writing it back as 1 would change the file.
- **Strings decode as raw UTF-16 code units**, so a lone surrogate survives the round trip.
- **Disabled parameters.** Upstream passes `undefined` for a disabled parameter; ours passes `null` in an
  `IReadOnlyList<double?>`. Both throw when a formula reads it.
- **Parameter numbers too large for an `int`** (`[p99999999999]`) are a syntax error, where upstream would index
  with a huge number and then report the parameter as undefined.
