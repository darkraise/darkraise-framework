# Verification: Shaping and layout

**Plan:** `docs/dforge/plans/2026-12-16-text-shaping.md` · **Head:** the commit that adds this report, after
`eb0c98e42` (reviewed at `0b8c45c6e`; fixes `d9abfe7eb`..`8c1c45cd2` and `8faecb959`: see Review) · **Date:** 2026-12-18

## Choices made for the owner

| # | Choice | The question, and why this option | Not taken | What it affected | To change it |
|---|---|---|---|---|---|
| 1 | floor names the corpus's kern formats | D14's floor asks for a running case of every `kern` format D10 names, but HarfBuzz 11.4.5's suites hold no OpenType format 2, no Apple format 3 and no format 1 subtable: no reference case exists and no native binary runs | synthetic cases with self-computed expectations in the floor | asked 6 (A6), phase 8, `ShapingCorpusFloorTests`; `KernTableTests` covers OpenType format 2 and Apple format 3 with synthetic fonts worked out from the table | add reference cases once a HarfBuzz binary or a corpus with those formats is available, and name them in the floor |
| 2 | a `*` case may hit a cap | D14 says a `*` case only completes without an exception, but D11 says a reached cap fails the call; `text-rendering-tests/GSUB-3/2` reaches the glyph cap in HarfBuzz too, whose buffer is then unsuccessful: D11 is what gate 7 rests on | a truncated run as HarfBuzz returns; excluding the case | asked 1, `ShapingConformanceTests` (a `*` case accepts `ImageLimitExceededException`, no other exception) | return a partial run on a cap, against D11 |
| 3 | load fonts without outline tables | the font module refused an sfnt with no `glyf`, `CFF ` or `CFF2`, so three corpus cases and CBDT emoji fonts could not be shaped where HarfBuzz shapes them from `hmtx`: shaping as HarfBuzz does is asked 1 | a gap carried to phase 8; an exclusion | asked 1, public `FontFormat.NoOutlines`, `SfntDescription`, `SfntFace`, the font README, `SfntTests`; the font fuzz campaigns (void, retaken with gate 4) | remove `NoOutlines` and exclude the cases |
| 4 | load fonts without hhea or hmtx | the font module refused an sfnt with no `hhea` or `hmtx`, so `in-house/indic-decompose/1` could not be shaped, where HarfBuzz gives every glyph half an em: as choice 3 | an exclusion | asked 1, `SfntFace` (a warning, advances 0), `FontFace.HasHorizontalMetrics`, `GlyphMetrics` (upem / 2), the font README, `SfntTests`; such a face's TrueType phantom points take advance 0 where HarfBuzz's take the default | refuse such fonts again and exclude the case |
| 5 | skip over-long contexts, as HarfBuzz | A7 lists "a 65-glyph context" among floods that fail with `ImageLimitExceededException`, but HarfBuzz 11.4.5 skips a rule past `HB_MAX_CONTEXT_LENGTH` and goes on: failing would refuse fonts HarfBuzz shapes and change conformance output | failing the call | A7's row (tested as skipped past 64 and applied at 65), `ShapingLimitsTests.A_context_longer_than_the_limit_is_skipped_as_HarfBuzz_skips_it` | throw in `ContextLookups` past the context length, and drop the conformance cases it changes |
| 6 | no glyph-count check in fuzz runs | D17 fails a run when "a glyph id passes the count", but HarfBuzz passes a cmap's glyph through unchecked and SingleSubst format 1 masks only to 16 bits, so the check fails correct output on the first mutated cmap | bounding glyph ids in the module | asked 7 (A8), `TextRun.CheckRun` (fails a non-finite advance or offset instead), the fuzz README | add the check and accept the targets' failures, or bound ids in the module against R5 |

Checked against the diff: `KernTableTests` holds the format 2 and format 3 rows; `ShapingConformanceTests` accepts only
`ImageLimitExceededException` on a `*` case; `FontFormat.NoOutlines` is the last member and `SfntTests` pins both
loads; the 64/65 context row is in `ShapingLimitsTests`; `TextRun.CheckRun` checks finite positions.

## Asked items

| # | Asked | Result | Evidence or what is missing |
|---|---|---|---|
| 1 | OpenType GSUB and GPOS, every lookup type, under variations | done and checked | Test line below: `ShapingConformanceTests` (`basic` 16 rows, `gsub`, `gpos`, `extended`, commit and nightly cases) and `ShapingCorpusFloorTests` (every lookup type, `FeatureVariations`, VariationIndex deltas in `GPOS-5`) pass; with GPOS switched off 117 of the 191 `gsub`/`gpos` cases fail (phase 7). Not reached by any corpus case: `ConditionValue` and the and, or and not `FeatureVariations` conditions (implemented, unchecked); choices 2, 3, 4 |
| 2 | Complex scripts: Arabic, Indic, Southeast Asian, Hangul | done and checked | `arabic`, `indic` and `use` groups pass over the commit and nightly sets on this host (`DARKRAISE_CONFORMANCE_GATES=commit,nightly`): Arabic and Syriac with `stch`, 151 Indic, 119 Khmer, 7 Myanmar, 1 Zawgyi, USE, Thai, Lao, Hangul; `ShapingExclusionTests` re-derives every exclusion. Hebrew, Khmer, Myanmar, Thai and Hangul have only nightly cases, so the commit gate does not see them (gate 6 runs them on CI) |
| 3 | UAX #9 bidi | done and checked | `BidiConformanceTests` (every line of `BidiTest.txt` and `BidiCharacterTest.txt` 16.0.0), `BidiScalingTests`, `BidiSplitTests`, `BidiHandWrittenTests` in the test line |
| 4 | UAX #14 line breaking, laying a paragraph out into lines | done and checked | `LineBreakConformanceTests`, `TextBlockTests` (lines equal shaping each line alone, paragraph separators, both overflow modes, the over-wide line flagged as an emergency break after P09-F1), `UnicodeScalingTests` |
| 5 | Font fallback | done and checked | `GraphemeConformanceTests`, `ScriptRunTests`, `FontFallbackTests` (emoji modifier, ZWJ, flag and variation-selector clusters in one font, D12's order) |
| 6 | The legacy `kern` table | done and checked | `KernTableTests` (format 0, OpenType format 2, Apple format 3, format 1 and cross-stream warnings, GPOS precedence, a `morx`/`kerx`-only font shapes as without them) and the corpus `kern` cases; choice 1: formats 2 and 3 have synthetic rows only |
| 7a | R2, untrusted input (A7) | done and checked | `ShapingLimitsTests`, `ShapingWorkTests`, `ShapingMalformedTests`, `ShapingCancellationTests`, `ShapingThreadingTests`, `FontFeatureTests` pass; every flood row of the review's fixes fails with its charge reverted. Gate 7 failed in review and passes after the fixes (judge). Choice 5: the 65-glyph context is skipped, not failed |
| 7b | R3, a fuzz target (A8) | not verified | `text-shaping` and `text-paragraph` registered with 16-entry corpora; replay rows, peak-input tests and `FuzzHarnessAcceptanceTests` (54 of 54) pass. The five 61-minute campaigns (the two targets and the voided `font-sfnt`, `font-woff2`, `font-charstrings`) and their ledger lines run only from a nightly (gate 4); owner: push the branch, dispatch `nightly.yml` on it, `tools/fuzz/run.py take`, `python3 tools/gates/fuzz_floor.py`. Choice 6 |
| 7c | R5, fidelity against a reference (A9) | not verified | Floor, exclusion and nightly rows pass on this host. The corpus leg (gate 6) and the push run's `Test (4/4)` bound of 281 s (D15) are measured on CI only; owner: after the push, `gh run view <run id> --json jobs` for that step's time |
| 7d | R6 origin notices, R7 documentation, R58 NativeAOT (A10) | done and checked locally; push run on CI | `PortedFileHeaderTests` and the README sample tests pass; CS1591 is an error in both folders (gate 8 pass); the generated Unicode tables are current (`test_unicode_generate.py` 10 of 10); the NativeAOT publish has no warning and `darkraise-aot --expect v128` passes 217 of 217 on linux-x64. Gate 5 (push run) and gate 10 (four platforms, at the milestone close) on CI |

## Gates

| Gate | Command | Result | Time |
|---|---|---|---|
| 1 Branch contains master | `git merge-base --is-ancestor master HEAD` | fail: `master` has 28 commits the branch lacks (the data findings sweep, fuzz ledger lines); the run never merges, the owner does | 1 s |
| 2 No new project | `git ls-files 'src/*.csproj' \| LC_ALL=C sort \| diff - tools/gates/src-projects.txt` | pass | 1 s |
| 3 Conformance pending | `python3 tools/gates/conformance_pending.py` | pass (`none (no format touched)`) | 1 s |
| 12 Ratchet held | `python3 tools/gates/ratchet_held.py` | pass (`held (base 46a89b3)`) | 1 s |
| Test line | `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping\|FullyQualifiedName~Unicode\|FullyQualifiedName~Fuzz\|FullyQualifiedName~Aot\|FullyQualifiedName~PortedFileHeader\|FullyQualifiedName~Darkraise.Tests.Fonts"` | pass, known failures only: 27,966 of 27,968, the framework host 14 of 14 | about 3 min |
| Fuzz harness acceptance | `… tools/test.sh --project core -c Release "FullyQualifiedName~FuzzHarnessAcceptance"` | pass: 54 of 54 | about 2 min |
| NativeAOT (local) | `dotnet publish tests/Darkraise.AotTests … -r linux-x64`; `darkraise-aot --expect v128` | pass: no warning, 217 passed | about 6 min |
| Tool tests touched | `python3 tools/tool-tests.py tools/tests/test_unicode_generate.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py` | pass: 83 tests, 0 failed | 3 s |
| 7, 8 Untrusted input, documentation | review | 7: fail in review, pass after the fixes; 8: pass | — |
| 5 Push run (with 15, 16) | `tools/ci-wait.sh --event push` | on CI: the owner pushes | — |
| Shard time (D15) | `gh run view <run id> --json jobs`, step `Test (4/4)` ≤ 281 s | on CI | — |
| 13 Scene budgets | `python3 tools/gates/scene_budgets.py` | on CI: starts its own run; after the push | — |
| 4 Fuzz floor | `tools/fuzz/run.py take`; `python3 tools/gates/fuzz_floor.py` | on CI: no campaign run | — |
| 6, 14 Full corpus, sweep | `nightly.yml` on the branch | on CI | — |

Known failures, none from this epic: `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing` from
`master`, no AOT check) and the Timing test `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` (about 6 s against 4 s;
the JPEG XL report has it). `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` (the AVIF epic's) is
outside this line's filter.

## UI

None: the plan has no `UI` acceptance line.

## Review

Ten part reviewers over `261c2f9ae..0b8c45c6e` and one gate 7/8 reviewer, all `dforge:judge-opus` (the plan's Gates: Opus
in Verify, Fable at the M3 close); one `dforge:judge-opus` judge: 54 findings, 5 High, 9 Medium, 34 Low, 5 merged,
1 refuted. Findings, rulings and both confirmations are in `docs/dforge/plans/2026-12-16-text-shaping.review.md`.

Fixed, each confirmed by the judge (`4948bc828..8c1c45cd2`, then `8faecb959`):
- High: deletion merges charged (P03-F1); mark filtering sets exact, as GDEF's accelerator (P05-F1); skipping
  iterators, rule sets, ligature sets and subtable scans charged and token-checked (P06-F1, with G-F1 and G-F2); every
  shaper's moves charged (P07-F1); the Indic sort charged (P08-F1).
- Medium: per-lookup buffer walks charged (P05-F2); `kern` subtables charged (P05-F3); over-wide lines cut or flagged
  (P09-F1); block metrics shared per call (P09-F2); test rows for the cross-stream warning, the `morx`/`kerx`-only font
  and GPOS over `kern` (P09-F7, with P05-F5); fuzz store notices (P10-F2); and the three test gaps of the first
  confirmation (`8faecb959`): rows for the Myanmar sort, the Khmer pre-base move, `stch` and the Indic would-substitute
  query (P07-F2, with P08-F2), a CFF bounds row decided by outline length (P09-F4), and a 65,535-link cursive reversal
  with every offset checked (P09-F5). Each row fails with its charge reverted. The charges leave about 13x headroom on
  valid long text (Noto Nastaliq Urdu and Amiri on Persian).

Refuted: P10-F1 (the phase 5 Log records the position tolerance rule).

**Low, listed and not fixed:**
- G-F3 `GlyphDefinitionTable.Create`'s mark-set loop has no token check (bounded by the sanitize budget).
- G-F4 `BidiParagraph.Split` takes no token; `TextBlock.Create` runs it uncancellable (linear).
- G-F5 `GetVisualRuns` takes no token (linear in the line).
- G-F6 `ShapingBudget.For` and `ShapeWithin`'s character count walk the text without a token check (linear).
- G-F8 the output `ShapedGlyph[]` (`TextShaper.cs:139`), bidi per-unit arrays and metric dictionaries are allocated
  outside `AllocationHook`.
- G-F9 no fuzz target shapes a mutated font over a long text, so the quadratic paths are out of fuzz reach.
- P01-F1 a BMP unit then only surrogate pairs skips the classification pass's token check (the resolver still checks).
- P01-F2 `6 * capacity` overflows past about 119 M runs (a 120 M code unit line).
- P01-F3 the long-text cancellation test cancels before the call; no mid-resolution cancellation is tested.
- P02-F1 `ReadsRuntimeData` passes `StringNormalizationExtensions` span calls through the D1 guard (none exist).
- P03-F2 `Ensure` lets up to about 1.5x the glyph cap through (HarfBuzz has the same slack).
- P03-F3 a run starting on a low surrogate reads the combined code point as pre-context where HarfBuzz gives U+FFFD.
- P03-F4 D5's hb-limits caps on language systems and feature indices are absent, unlogged (with G-F7).
- P03-F5 plan-build collections (`FeatureMap.cs:603`, lookup lists) are not reported to `AllocationHook`.
- P03-F6 a cached plan charges nothing, so a call near the cap depends on cache history.
- P03-F7 `ClusterLevel` is not validated; an undefined value shapes as an unnamed hybrid.
- P03-F8 `(ushort)info.Codepoint` truncates a 32-bit cmap glyph id, unlogged.
- P03-F9 `SetMasks` runs per non-global user feature over the whole buffer, uncharged.
- P04-F1 `FindSideBearing(glyphId) ?? left` keeps xMin past hmtx where HarfBuzz writes 0.
- P04-F2 `BoundingSink.MoveTo` includes a moveto point that HarfBuzz's CFF extents leave out.
- P04-F3 the default-variant answer zeroes ids at or past the glyph count, unlogged; a comment says otherwise.
- P04-F4 `TryReadInt` refuses numbers past `int.MaxValue` that HarfBuzz truncates, against the phase 5 Log's wording.
- P04-F5 variable advances are not clamped at 0.
- P04-F6 `FontPage` accepts a 64-77-byte OS/2 that HarfBuzz refuses.
- P04-F7 a vertical advance past the glyph count falls to the line height where HarfBuzz gives 0.
- P04-F8 `ParseBounds` returns the header box whatever the contour count; a short glyph gets no extents, not zero.
- P05-F4 `kern` format 3 returns 0 at or past the face's glyph count, not the subtable's.
- P06-F2 `CursiveLinks` grows to the chain length outside `AllocationHook`, uncharged (linear).
- P09-F3 U+001C-U+001E end a bidi paragraph but are class CM, so `IsLineSeparator` misses them.
- P09-F6 the linear-time line-breaking test asserts only lengths.
- P09-F8 the A4 sweep asserts summed lengths, not `Width <= width` or the emergency flag.
- P09-F9 the vertical-origin cancellation row drives internal `GlyphMetrics`, not a vertical `Shape`.
- P10-F3 `FontFeature.cs` ports hb-common.cc's `parse_one_feature` without the origin header or a Ported row.
- P10-F4 the Jellee font's copyright is in name record 13, against the notice's "name record 0".
- New, `SfntInstance.cs:163`: no row covers the variable-instance CFF bounds charge (a CFF2 instance at a non-default
  location would).
- New, `LayoutTables.cs`: `Table(string script, …)` does not check the tag is 4 bytes.

## Not in scope, noticed

- A GSUB whose only script is `DFLT` sends Devanagari, Bengali and the other Indic scripts and Syriac to the default
  shaper (`ShaperSelection.cs`), as HarfBuzz does; a synthetic test font for those shapers needs the script's own tag.
