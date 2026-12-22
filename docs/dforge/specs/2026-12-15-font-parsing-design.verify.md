# Verification: Font parsing

**Plan:** docs/dforge/specs/2026-12-15-font-parsing-design.md · **Head:** c0f59b8b7 · **Date:** 2026-12-16

The branch was replayed on 2026-12-16, at the owner's word, onto the rewritten `origin/master` (`097dbe343` holds the
tree of the old tip `a0fc376ae`). Every commit kept its tree, message, author and date, and none carries attribution.
Local `master` is now `f3bdd01d6`; the old tips are kept under `refs/backup/old-history-2026-12-15/`.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | TrueType (A1) | done and checked | `SfntConformanceTests`, `CharacterMapConformanceTests`, `TrueTypeConformanceTests` pass in push run 49601564407, shard 4 (`Darkraise.Tests` 3,737 run, 0 failed); locally the `Fonts` filter passes 1,812 of 1,812 |
| 2 | OpenType/CFF and CFF2 (A2) | done and checked | `CffConformanceTests`, `VariableConformanceTests`: same runs |
| 3 | Type1, PFA and PFB (A3) | done and checked | `Type1ConformanceTests`, `Type1ScopeTests`: same runs |
| 4 | WOFF and WOFF2 (A4) | done and checked | `WoffConformanceTests` and `Woff2Tests`, the W3C decoder files included: same runs |
| 5 | Collections (A5) | done and checked | `CollectionConformanceTests`: same runs |
| 6 | Variable fonts (A6) | done and checked | `VariableConformanceTests`: same runs. `avar` 2 is deferred by the owner's approval (2026-12-15) |
| 7a | Untrusted input, R2 (A7, gate 7) | done and checked | `FontMalformedTests`, `FontLimitsTests` and `FontThreadingTests` pass. The gate 7 judge found clauses (a) to (c) met, with six Low findings (see Review); clause (d) is met by the three clean campaigns |
| 7b | Fuzz targets, R3 (A8, gates 4 and 5) | done and checked | The three targets are registered with committed seeds; their replay rows and `FontTargetTests` pass in the push run. Campaigns: `font-sfnt`, `font-woff2` and `font-charstrings` each ran 61 minutes at `c0f59b8b7` in nightly 49605502331, with no finding; their ledger lines are committed |
| 7c | Fidelity against a reference, R5 (A9) | done and checked | `FontCorpusFloorTests` passes in the push run |
| 7d | Origin notices, documentation, NativeAOT: R6, R7, R58 (A10) | done and checked for linux-x64 | `PortedFileHeaderTests` and `ReadmeFontTests` pass. Gate 8 is green (CS1591 is an error in `Text/Fonts`). The AOT app passes its 8 `Text/Fonts` checks in both the v128 and x86-64-v3 builds (push run, `aot-app`). The other three platforms are checked at the M3 close, as the plan says |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | pass (local `master` `f3bdd01d6`) | 1 s |
| 2 No new project | `git ls-files 'src/*.csproj' … \| diff - tools/gates/src-projects.txt` | pass | 1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass: `none (no format touched)` | 1 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass: `held (base f3bdd01)` | 1 s |
| 5, 15, 16 Push run | `tools/ci-wait.sh --event push` | pass: run 49601564407. One rerun: the Jobs test A38 failed once under NativeAOT only (`a38_a_missing_claim_names_an_older_server`). It passed under the JIT in the same run, at `33e7d22a6`, and on the rerun. The font work does not touch Jobs | about 900 s |
| 13 Scene budgets | `python3 tools/gates/scene_budgets.py` | pass: `scene budgets: within` (run 49605524428) | about 700 s |
| 7 Untrusted-input contract | review | pass | — |
| 8 Documentation | review | pass | — |
| 4 Fuzz floor | branch nightly 49605502331, `tools/fuzz/run.py take`, `python3 tools/gates/fuzz_floor.py` | pass: `fuzz floor: met (38 targets)` | about 60 s |
| 6, 14 Full corpus, sweep green | branch nightly 49605502331, `python3 tools/gates/sweep_green.py` | pass: nightly 49605502331 at `c0f59b8b7` (after reruns, below); `sweep: green` | 3 attempts |

The nightly needed two reruns, neither for a font cause. On the first attempt, `corpus` failed after a `curl` timeout
while downloading a public suite, and the win-x64 AOT leg failed the Telegram test
`a6_telegram_replays_get_methods_and_sends_once("sendMessage", 503, 1)`. On the second, `corpus` passed and win-x64
failed Jobs test A38 with an `IOException` on `jobs.json`. On the third, win-x64 passed.

The ledger commit after `c0f59b8b7` changes only the three `campaigns.jsonl` files and this report, so the push run
and the nightly at `c0f59b8b7` cover the code. Gate 14's script compares the nightly's commit with the head, so it
reads red on the new head; the owner accepted the nightly at `c0f59b8b7` on 2026-12-16.

At the owner's word, `origin/master` was merged into local `master` (`420f33bca`; one conflict, a comment in
`ManualClockGuardTests.cs`, which both sides had fixed alike) and `master` into the branch (`2d939436d`). The push run
on that merged tree, 49708504339, passed every job.

The first push run, at `33e7d22a6`, failed in `scenes`. The Windows runner's SDK 10.0.405 reports CA1517 for four
methods that write through `foreach (ref …)`; this host has 10.0.404, which does not. `c0f59b8b7` writes those spans
by index.

## UI

None: the plan has no `UI` acceptance line.

## Review

The plan names no code review for this epic: the M3 milestone review covers it (owner rescope 2026-12-14). A nine-part
review was started by mistake and stopped before it reported anything. Gates 7 and 8 were judged by one
`dforge:judge-opus` that did not build the epic.

- **Gate 8:** green. The 19 public types are all under `Text/Fonts`, whose `.editorconfig` makes CS1591 an error. The
  README's three samples equal their `// README:` test bodies, and `ReadmeFontTests` passes.
- **Gate 7:** clauses (a) to (c) are met for every parser. The judge names, for each parser, the cap that is checked
  before each allocation, the token check in each loop, and the failure types. Clause (d) needs the campaigns.
- **Fixed** (`c02046ece`; each test failed before its fix):
  - F1: a WOFF2 collection's table directory had no cap beyond its bytes. It is now refused past `MaxFaces` ×
    `MaxTables` before it is read (`Woff2Tests.Faces_and_the_tables_of_each_are_capped`).
  - F3: the transformed `hmtx` rebuild had no token check, against D3. It now checks per glyph. No test: a later
    token check stops the load either way, so only the delay differs.
  - F6: a composite's component list was walked before anything was charged. Each component is now charged as it is
    counted (`TrueTypeOutlineTests.Components_are_charged_as_they_are_counted`).

**Low, listed and not fixed:**
- F2, `src/Darkraise/Text/Fonts/FontNames.cs:276`: name strings are decoded, under a fixed 1 MiB budget, before their
  cost is charged to `MaxDecompressedBytes`. At most 2 MiB is allocated whatever the caller's cap.
- F4, `src/Darkraise/Text/Fonts/OutlineBuffer.cs:133`: with caps near 2^30 (far from the defaults), the doubling
  outline buffer can request more than `Array.MaxLength` and throw `ArgumentOutOfRangeException`.
- F5, `src/Darkraise/Text/Fonts/FontFile.cs:213` and `Woff/Woff2Glyphs.cs:134`: two copies bypass `AllocationHook`.
  Each is no larger than a buffer that was already reported.

## Not in scope, noticed

- Worktree `-improvement` and doment's copy are still on the history from before the rewrite, and so are the remote
  branches pushed from it, such as `origin/feat/framework-verification-speed`.
- `master`'s own push runs fail in `portable / macos` (run 49586698855 at `43edba72f`).
- The Jobs test A38 (`JobsReliabilityAcceptanceTests.a38_a_missing_claim_names_an_older_server`) is flaky under
  NativeAOT: on Linux an `Assert.Single` failure, on win-x64 an `IOException` because the test writes `jobs.json`
  while the server holds it. The branch changes nothing in Jobs.
- `master`'s last two nightlies failed in `corpus`: `ManualClockGuardTests` finds a second manual time provider,
  `TimeoutTests+DeferredClock` (run 49349634939). That test passed in this branch's corpus job.
