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
| `Player/QuestGameState.cs`, `Player/QuestPlayTypes.cs` | `src/lib/qmplayer/funcs.ts` (`GameState`, `PlayerState`), `player.ts`, `defs.ts` |
| `Player/QuestPlayer.cs`, `Player/QuestPlayer.Jump.cs` | `src/lib/qmplayer/funcs.ts` |
| `Player/QuestSubstitution.cs` | `src/lib/substitution.ts` |
| `Io/QmReader.cs` | `src/lib/qmreader.ts` (the `.qm` paths) |
| `Io/QmConversion.cs` | none: turns a `.qm` document into one `QuestWriter` accepts |
| `tests/.../Quests/Player/*Tests.cs` | `src/test/08-…`, `09-…`, `10-…`, `11-…`, `12-…` |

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
- **Disabled parameters in the player.** The line above is the formula evaluator's rule. The player never passes
  `undefined`: `Init` starts a disabled parameter at 0, as upstream's `initGame` does, so a formula reads 0. From then
  on upstream's rules hold: conditions skip inactive parameters, but changes, clamping and critical triggers still apply
  to them.
- **Parameter numbers too large for an `int`** (`[p99999999999]`) are a syntax error, where upstream would index
  with a huge number and then report the parameter as undefined.

## Player

Kept on purpose (each has a test in `tests/.../Quests/Player/`):

- A never-visited location has no visit count; upstream's `undefined + 1 >= maxVisits` is false, so it is entered
  whatever its limit, and its first visit stores 0.
- An empty string counts as absent wherever upstream writes `a || b`: crit texts, choice texts (→ "Next"), media names,
  and a text-by-formula index landing on an empty text (→ text 0). A last jump with id 0 counts as none in the
  critical-on-location rule.
- Only the first `h` of a starting value becomes `..`.
- Change and condition entries resolve per slot: the last entry wins (upstream's reader overwrites), an entry naming no
  slot is ignored, a slot without one is a zero units change and a `[min..max]` condition, so every parameter is
  clamped on every arrival. The editor's `QuestEntryLists` edits the first duplicate; the two disagree on duplicates,
  which validation reports as `dup-entry`.
- Old-TGE behaviour switches on `.qm` headers 2, 3 and 4 and on `.qmm` `0x069F6BD7`.

Departures:

- **No wall clock.** `performJump` logs `{dateUnix, jumpId}`; the port logs the jump id only, so a replay compares equal.
- **Recursion caps.** Auto-jump chains stop at 1,000 jumps and `[dN]` nesting at 32 levels with `QuestPlayException`;
  upstream overflows the stack, which .NET cannot catch.
- **Formula failures** while playing become `QuestPlayException` naming the location, transition or parameter.
- **`WithParameter`** (the debug panel, debug only) clamps the value and recomputes the current choices; upstream has no
  such call and computes choices only on arrival. The recompute draws from a copy of the random state, so showing-order
  ties, same-question picks and priority rolls may come out differently from the arrival's.
- **Seeds in tests.** Upstream's test player seeds each start with `Math.random`; the ports pin `upstream-test`.
- **`.qm` quests.** `QmReader` reads a location with both the fail and the death flag as a death location, as
  upstream's player does (`isFailyDeadly` wins), and refuses any other pair of type flags, which the model's single
  type cannot hold; upstream's `test.qm`, `test2.qm` and `test3.qm` carry the fail-and-death pair. An absent string
  reads as null where upstream's `readString` returns `""`, as `QuestReader` does for `.qmm`.
