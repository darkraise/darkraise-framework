# Shaping and layout

**Written 2026-12-16.** M3 epic of the portable media stack, requirement R37 of
`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`; one of the four wave A lanes of
`docs/dforge/plans/2026-12-16-portable-media-stack.md` (phase 2). Waits for Font parsing, merged into `master` at
8127272cb.
**Asked:** 1. OpenType GSUB and GPOS, every lookup type, under variations 2. complex scripts: Arabic, Indic, Southeast
Asian, Hangul 3. UAX #9 bidi 4. UAX #14 line breaking, laying a paragraph out into lines 5. font fallback 6. the legacy
`kern` table (owner ruling 2026-12-16; the AAT tables `morx`, `kerx` and `trak` stay for later) 7. the programme's
rules: untrusted input (R2), a fuzz target (R3), fidelity against a reference (R5), origin notices (R6), documentation
(R7), NativeAOT (R58), under the owner's 2026-12-14 rescope
**Panel:** requirements, design, feasibility, verification, risk (dforge:judge-fable); judge dforge:judge-opus; round
1: 29 confirmed and fixed, 0 refuted; round 2 (feasibility, verification): 12 confirmed and fixed; round 3
(risk): 13 confirmed and fixed
**Approved:** 2026-12-16 by the owner, every decision for the owner as recommended (accepted risks included)
**Amended:** 2026-12-16 by the owner: built in sequence with the other wave A epics on `feat/imaging-wave-a` by one dforge auto run (`docs/dforge/plans/2026-12-16-imaging-wave-a.md`); the run never pushes or merges, so where this plan says a session pushes its branch, the owner pushes the wave branch for CI instead.
**Closed:** 2026-12-19 — landed with imaging wave A, merged into local master on the owner's word; open report rows stay with their owners

## What reading the code found

- **The font module hands this epic what it promised** (`docs/dforge/specs/2026-12-15-font-parsing-design.md`, D2 and
  "Interfaces"): `FontFace.TryGetTable(tag)` gives `GDEF`, `GSUB`, `GPOS` and `kern` as bytes; `FontFace.CharacterMap`
  answers `TryGetGlyph(code)`, and the format 14 entry of `FontFace.CharacterMaps` answers variation sequences
  (`TryGetGlyph(codePoint, variationSelector, out glyph)`); `FontInstance` gives advances, vertical advances and
  origins, and its normalized coordinates (`FontInstance.Location`, internal, not rounded to 2.14: the font plan's Log,
  phase 7, leaves the rounding to R37); the item variation store reader (`Text/Fonts/Variations`) serves `GDEF` and
  `GPOS` deltas. A loaded face is immutable and thread-safe.
- **Metrics can cost glyph work.** An advance away from a variable TrueType font's default without `HVAR` comes from
  `gvar` phantom points (`Sfnt/SfntInstance.cs`); a vertical origin in any font without `VORG` reads the glyph's top
  (`SfntFace.cs`, a CFF glyph's bounds run with `CancellationToken.None`). Each costs up to `MaxGlyphWork` (1,000,000)
  steps a glyph with no token, and throws `MalformedFileException` for a damaged glyph; the internal `GlyphWork` carries
  a budget and a token for outlines. The font fuzz targets hash `Fonts/Sfnt`, `GlyphWork.cs`, `InstanceData.cs` and
  `FontInstance.cs` (`FontRun.cs`), so changing them voids those targets' campaigns.
- **Reusable:** `FontLayeringTests` (the model for the layering guards); the R2 failure types; `AllocationHook`, which
  `FuzzOracle` watches; the fuzz infrastructure; `PortedFileHeaderTests.Ported`; README sample tests; the `fonts` corpus
  layout (`cases.json`, LFS `cases/`, no `manifest.json`); manifest-less generated storage as `metadata-raw` does it (a
  `"kind": "values"` entry in `tools/conformance/generate.py` with `"materialize"` arguments and `.gitignore` lines;
  `jpeg-full` materializes from a manifest and is not the model); the pinned fontTools 4.69.1.
- **Nothing to reuse for shaping, bidi or line breaking in core.** Win32UI's DirectWrite shaper is Windows only and
  stays. `src/Darkraise/Imaging/Text` holds the engine's seams (`ITextBackend`, `ITextLayout.ClusterBoundaries`,
  `IFontCatalog`) and `TextContent` with UTF-16 style runs; R38 implements them.
- **Constraints found:**
  - `SliceGuardTests` forbids files under `tests/Darkraise.Tests/Text`, and `Darkraise.Core.Tests` sets no
    `DARKRAISE_CONFORMANCE_GATES`, so tests go to `tests/Darkraise.Tests/Unicode` and `tests/Darkraise.Tests/Shaping`,
    which fall into the push run's catch-all shard 4 (Release, 12-minute bound; its step `Test (4/4)` took 206-221 s
    over five push runs since 2026-12-14, run 49708504339 the 221 s).
  - `ModuleGuard.Folders` needs an AOT check per folder under a CS1591-error `.editorconfig`; `AotWorkflowTests` pins
    `CheckRegistry.All.Count` (159) in two lines of `ci.yml` and two of `portable-tests.yml`.
  - The BCL's Unicode data follows the runtime's Unicode version, and normalization goes through ICU off Windows.
  - Gate 3 reads only `manifest.json` directories; gates 6 and 13 apply. `generate.py` exits 2 for a format it does not
    list, so a generated asset without its `FORMATS` entry breaks the nightly corpus step for every lane.
  - HarfBuzz 11.4.5 is the last release on Unicode 16.0 (11.5.0 moved to 17.0). Its `in-house` tests have no licence
    file; `aots` and `text-rendering-tests` have theirs. The three suites hold 5,959 cases (`@` lines are directives),
    3,649 of them in `emoji-clusters.tests`; the panel counted 651 a portable API cannot run (D14) and seven that
    expect `*`, which `run-tests.py` passes with no assertion (six MORX, one `GSUB-3`).

## Design decisions

- **D1 Modules and layering.** Two namespaces, each a folder under `src/Darkraise/Text` with a CS1591-error
  `.editorconfig`. `Darkraise.Text.Unicode` (`Text/Unicode`, generated tables in `Text/Unicode/Data`): properties,
  scripts, graphemes, bidi and line breaking; it needs no font, so PDF text extraction (R43) reorders text with it
  alone, and references only the BCL. `Darkraise.Text.Shaping` (`Text/Shaping`, internals in `Shaping/OpenType` and
  `Shaping/Shapers`): shaping, fallback and line layout; it references the BCL, `Darkraise.IO`,
  `Darkraise.Text.Unicode`, `Darkraise.Text.Fonts` and the R2 failure types. `UnicodeLayeringTests` and
  `ShapingLayeringTests` (IL references) fail on any other `Darkraise.*` reference and on any member that follows the
  runtime's Unicode version: `CharUnicodeInfo`, `StringInfo`, `TextInfo`, `CompareInfo`, `string.Normalize`,
  `string.IsNormalized`, and the property methods of `char` and `Rune` (`GetUnicodeCategory`, `GetNumericValue` and
  every `Is*` but the surrogate and ASCII ones). `FontLayeringTests` already keeps `Text.Fonts` from naming either.
- **D2 Unicode data.** Unicode 16.0 (owner). `tools/unicode/generate.py` reads inputs committed as plain text and
  pinned by SHA-256 in `tools/unicode/inputs.json`: the eighteen UCD 16.0 files the properties need (about 5 MB, from
  `UnicodeData.txt` to `auxiliary/GraphemeBreakProperty.txt` and `emoji/emoji-data.txt`) and, under `ms-use/`,
  Microsoft's `IndicSyllabicCategory-Additional.txt`, `IndicPositionalCategory-Additional.txt` and
  `IndicShapingInvalidCluster.txt` (MIT, as HarfBuzz 11.4.5 carries them), which the USE table and vowel constraints
  need. It writes `Text/Unicode/Data/*.g.cs`, three-stage tables as `ReadOnlySpan<byte>` literals, with the USE,
  Indic and vowel-constraint tables derived as HarfBuzz's `gen-use-table.py`, `gen-indic-table.py` and
  `gen-vowel-constraints.py` derive them (those parts carry HarfBuzz's origin header). **Budget 256 KiB:** the panel
  built these properties as three-stage tables in 168 KiB (USE approximated, Indic tables left out); two stages took
  421 KiB. `UnicodeDataSizeTests` pins phase 2's measure within 5 %; a measure over 256 KiB goes to the owner before
  phase 3. `tools/tests/test_unicode_generate.py` regenerates and fails on any difference from the committed files.
- **D3 Bidi (UAX #9).** Written from the UAX #9 revision for Unicode 16.0 in linear passes per isolating run sequence
  (W1-W7 and N1-N2 as forward scans carrying the last strong type; BD16 pairing with its 63-entry stack, N0 per pair in
  one pass); the reference code (`BidiReference`, last updated for Unicode 8.0, quadratic in W2 and W7) only
  cross-checks rule order and is not ported. `BidiParagraph.Split(ReadOnlySpan<char>)` enumerates P1's paragraphs
  (each ends after a B character: U+000A, U+000D, U+001C-U+001E, U+0085, U+2029, CR LF kept together);
  `BidiParagraph.Create(ReadOnlySpan<char> paragraph, BidiDirection direction, CancellationToken)` (`Auto`,
  `LeftToRight`, `RightToLeft`) gives `ParagraphLevel`, per-code-unit `Levels`, and per line `GetVisualRuns(int start,
  int length)` (L1-L2, mirroring per L4). Every offset of both namespaces is a UTF-16 code-unit index, as `TextContent`
  counts; a surrogate pair's units share their values. The token is checked per 4,096 code units; `BidiScalingTests`
  counts steps per code unit on adversarial text (a megabyte of digits, nested brackets, 125 isolates) against a
  fixed constant.
- **D4 Graphemes, line breaks, scripts.** All written from the specifications, each an allocation-free enumerator that
  takes a `CancellationToken` and checks it per 4,096 code units: `Graphemes.Enumerate` (UAX #29 extended grapheme
  clusters, Indic_Conjunct_Break included); `LineBreaks.Enumerate` gives `LineBreakOpportunity(int Index, bool
  Mandatory)` under UAX #14's default rules (LB1-LB31 with LB15a-d, LB20a, LB28a, LB30b; SA resolved to AL or CM as LB1
  says); `ScriptRuns.Enumerate` gives `UnicodeScript` runs (ISO 15924) per UAX #24: Common and Inherited join their
  neighbours, Script_Extensions narrow, and paired punctuation takes its opener's script through a 63-entry stack.
  Each carries its context forward (regional-indicator parity, the LB9 and GB9c chains, the bracket stack) instead
  of scanning back, and `UnicodeScalingTests` counts steps per code unit on a megabyte of regional indicators,
  combining marks, ZWJ chains and conjunct chains against a fixed constant. Dictionary breaking for Thai, Lao, Khmer
  and Myanmar is decision for the owner 4; tailorings (CSS `word-break`,
  `line-break`) and hyphenation are R76's.
- **D5 Shaping API.** `ShapingFont.Create(FontInstance instance, ShapingLimits? limits = null, CancellationToken
  cancellationToken = default)` reads and sanitizes `GDEF`, `GSUB`, `GPOS` and `kern` once (D11), then is immutable and
  thread-safe but for a bounded thread-safe plan cache (32 plans by script, language, direction and features; a
  miss builds the plan under the call's operation budget, token and `AllocationHook`, and HarfBuzz's `hb-limits.hh`
  caps on language systems, features and feature indices apply);
  `Warnings` lists each `ShapingWarning` (table tag, reason) of a dropped table or skipped subtable.
  `TextShaper.Shape(ShapingFont font, ReadOnlySpan<char> text, int start, int length, ShapingOptions options,
  CancellationToken cancellationToken = default)` shapes `text[start..start+length]` with the rest as context, as
  HarfBuzz's pre- and post-context. `ShapingOptions`: `Direction` (both horizontal and both vertical ways; default
  from the script), `Script`, `Language` (BCP 47, at most 64 characters; an unknown tag gives the default language
  system), `Features` (`FontFeature(tag, value, start, end)`; `FontFeature.TryParse` reads untrusted strings such as
  CSS's `"liga=0"`, at most 128 characters, and returns false on any other; `Parse` throws `FormatException`),
  `ClusterLevel` (HarfBuzz 11's four), and the flags HarfBuzz's tests use (beginning and end of text, keep or remove
  default ignorables, no dotted circle).
- **D6 Glyph run.** `GlyphRun`: `Font`, `Direction`, `Script`, `Start`, `Length`, `Glyphs`
  (`ReadOnlyMemory<ShapedGlyph>`, visual order for horizontal text, as HarfBuzz). `ShapedGlyph(ushort GlyphId, int
  Cluster, float XAdvance, float YAdvance, float XOffset, float YOffset, ShapedGlyphFlags Flags)`: the cluster is the
  UTF-16 index of its first code unit; positions are font units, y up, whole for a static font, unrounded under
  variations; flags `UnsafeToBreak` and `UnsafeToConcat`. R36 scales by size over `UnitsPerEm`; R45 takes ids, advances
  and the cluster-to-text map for `ToUnicode`; R76 breaks where no glyph is `UnsafeToBreak` and reshapes elsewhere.
- **D7 The pipeline, ported from HarfBuzz 11.4.5** (D13): properties, font-aware normalization (by what the cmap
  holds, per shaper mode, over D2's data), cmap mapping with variation selectors, the shaper's preprocessing, feature
  selection (OpenType tags from ISO 15924 and BCP 47 through HarfBuzz's tag tables, the shaper choice, default and user
  features), `GSUB`, advances, `GPOS` or D10's fallbacks, zero-width marks, default ignorables, glyph flags. Shapers as
  in HarfBuzz: default; Arabic and the other joining scripts (`stch`, and fallback shaping through presentation forms
  for fonts without `GSUB`, whose lookups a small writer emits as `GSUB` single and ligature subtables for the same
  engine, HarfBuzz's serializer not being ported); Hebrew; Indic (nine scripts); Khmer; Myanmar; the USE; Thai and Lao;
  Hangul; vowel constraints. The Ragel-generated syllable machines are ported as their state tables with a small
  driver, the header naming the `.rl` source. Vertical runs apply `vert`/`vrt2` and vertical metrics (decision 3).
  HarfBuzz's cursive chain reversal (`reverse_cursive_minor_offset`) recurses once per chained glyph without a limit;
  it is ported as a loop with the same result, so no chain reaches the stack.
- **D8 The lookup engine.** `GDEF` (classes, mark attachment classes, mark glyph sets, variation store), every `GSUB`
  type (single, multiple, alternate, ligature, context, chained context, extension, reverse chained) and `GPOS` type
  (single, pair, cursive, mark-to-base, mark-to-ligature, mark-to-mark, context, chained context, extension), lookup
  flags and mark filtering, VariationIndex deltas through the font module's item variation store reader (its region pass,
  `GetScales`, gains a token, and a load budget it exceeds in `ShapingFont.Create` drops the store with a warning
  instead of throwing), and
  `FeatureVariations` at the instance's location rounded to 2.14 (the rounding the font plan left here). Device
  tables adjust by pixels per em, and the API has no size: they are read past and contribute nothing, as in HarfBuzz
  with no ppem set; R36 adds a ppem when it hints.
- **D9 Lines.** `TextBlock.Create(string text, IReadOnlyList<TextStyleRun> runs, BidiDirection direction,
  CancellationToken)`, with `TextStyleRun(int Start, int Length, FontFallback Fonts, float Size,
  IReadOnlyList<FontFeature> Features, string? Language)`: the text may hold several bidi paragraphs (D3), each with
  its own level, and is itemized by paragraph, level, script, style run and fallback font (D12), each item shaped.
  `BreakLines(float width, LineOverflow overflow = LineOverflow.BreakClusters, CancellationToken)` gives `TextLine`s
  (start, length, width, ascent, descent, and `LineRun`s in visual order after L1-L2, each a `GlyphRun` with its level,
  size and x offset), breaking at D4's opportunities and paragraph ends, and reshaping only items cut at an
  `UnsafeToBreak` glyph. When nothing fits, `BreakClusters` cuts at grapheme boundaries (at least one grapheme a line,
  so every call ends) and `Overflow` keeps the segment whole on a wider line; `TextLine.EndsInEmergencyBreak` says
  which. A `TextBlock` is immutable: `BreakLines` keeps no reshaped item, so any number of threads may call it.
  Layout here ends at lines (decision 2).
- **D10 `kern` and the fallbacks** (owner ruling). `kern` applies when `GPOS` has no `kern` feature for the script, as
  HarfBuzz does: OpenType version 0 formats 0 and 2, Apple version 1 formats 0, 2 and 3; format 1 (a state machine)
  and cross-stream subtables are skipped with a warning. `morx`, `kerx` and `trak` are not read. With no `GPOS` mark
  feature, marks are placed by combining class (HarfBuzz's fallback positioning); U+2000 spaces a font lacks take their
  widths from the space glyph.
- **D11 Untrusted input (R2, gate 7).** `ShapingLimits` (setters throw `ArgumentOutOfRangeException` outside the
  ranges: `MaxNestingLevel` 1-256, since it is a recursion depth, as the font plan capped `MaxCompositeDepth`;
  `MaxContextLength` 1-1,024; every other value 1 to `int.MaxValue`) takes HarfBuzz 11.4.5's
  values: `MaxNestingLevel` 64, `MaxContextLength` 64, `MaxGlyphFactor` 256 times the input with a floor of 65,536,
  `MaxOperationFactor` 4,096 times with a floor of 65,536, `MaxSanitizeFactor` 64 times a table's length with
  `hb-sanitize.hh`'s floor; and `MaxMetricWork` (16,777,216 glyph-work units a call), this port's own, because
  HarfBuzz's advances and origins never cost outline work. A `TextBlock` holds one budget for all its items:
  glyphs at most `MaxGlyphFactor` times its whole text and operations at most `MaxOperationFactor` times (each with
  its floor once), so splitting a text into many items buys no more than one `Shape` over all of it would.
  - `ShapingFont.Create` sanitizes each table as HarfBuzz does: offsets, counts, its budget and
    `HB_SANITIZE_MAX_SUBTABLES`, the token checked per table and per 4,096 steps; a failing offset is nulled (HarfBuzz's
    `neuter`, at most `HB_SANITIZE_MAX_EDITS`, 32, on a copy of the table made through `AllocationHook`) and the table
    checked again; only a table that still fails is dropped with a warning. It throws only
    `OperationCanceledException` and `ArgumentException`.
  - `Shape`, `TextBlock.Create` and `BreakLines` check the token per lookup and per 1,024 glyphs inside one; a cap
    reached fails the call with `ImageLimitExceededException`, no partial run, as HarfBuzz fails the shape. Advances,
    vertical advances and vertical origins go through internal font-module overloads that charge one `GlyphWork` a call
    (`MaxMetricWork`, the token checked per 4,096 units; the CFF bounds path takes it instead of
    `CancellationToken.None`) and cache each glyph's values for the call. They throw `ImageLimitExceededException` (a cap
    here or the per-glyph `MaxGlyphWork`), `MalformedFileException` naming a glyph whose metric cannot be read (an
    advance away from a variable font's default, a vertical origin without `VORG`), `OperationCanceledException` and
    `ArgumentException`; nothing else. Buffer growth is reported through `AllocationHook`.
  - `ArgumentException` leaves these APIs only from the checks of the caller's arguments, made before any font byte
    is read. Table reads go through a bounds-checked reader that throws `MalformedFileException`, never through
    unchecked slicing: in `Create` that becomes the table's drop warning, and in the calls above it is the
    `MalformedFileException` they may throw. An `ArgumentException` or `IndexOutOfRangeException` from inside is a
    defect, and the fuzz run fails on it (D17).
  - The Unicode APIs throw only `OperationCanceledException` and `ArgumentException`; the algorithms bound their depth.
- **D12 Font fallback.** `FontFallback(IReadOnlyList<ShapingFont> fonts)` over faces the caller supplies (system
  enumeration is R38's): each extended grapheme cluster (D4, so emoji modifier, ZWJ and regional-indicator sequences
  stay whole) takes the first font that maps all of it, else the first that maps its base, else the first font's
  `.notdef`; default ignorables never force a switch; a cluster with VS16 prefers a font with `COLR`, `CBDT`, `sbix` or
  `SVG `, one with VS15 a font without.
- **D13 Port origin and licences (R6).** Pending decision 5, HarfBuzz 11.4.5 ("Old MIT"): pipeline, normalizer,
  shapers, lookup engine, sanitizer, `kern`, fallback positioning, tag tables, the three table generators. Weighed
  against rustybuzz (MIT): memory-safe Rust closer to C# than HarfBuzz's templates, built on ttf-parser (the font
  module's origin), passing 2,221 of HarfBuzz's 2,252 shaping tests; but it omits Arabic fallback shaping, its HarfBuzz
  base and Unicode version are unchecked here, and whatever it lags behind 11.4.5 fails 11.4.5's expectations.
  `ms-use` files: MIT. UCD and Unicode test files: Unicode License v3. UAX #9, #14, #24 and #29 code is written from
  the specifications, without origin header. Each ported file opens with the five-line origin header and joins
  `PortedFileHeaderTests.Ported`, with its notice, in the phase that ports it.
- **D14 Fidelity (R5) as vector tests** (rescope: ported expectations, no native binary run).
  - `conformance/unicode` (register `conformance.unicode`, gate `commit`, LFS): `BidiTest.txt`,
    `BidiCharacterTest.txt`, `LineBreakTest.txt` and `GraphemeBreakTest.txt` of Unicode 16.0.0 with `source.json`;
    every line must match exactly (levels, visual order, break positions). Rows are groups of 1,000 lines, each failure
    naming its first 20 lines.
  - `conformance/shaping` (`conformance.shaping`, gate `commit`, LFS) and `conformance/shaping-nightly` (gate
    `nightly`, storage `generated`): `tools/conformance/shaping_generate.py` reads HarfBuzz 11.4.5's
    `test/shape/data/{in-house,aots,text-rendering-tests}` and writes one case per `.tests` line: font, options, code
    points, expected glyphs, clusters (`hb-shape`'s code-point indices, converted from D6's), positions and flags. A
    font is committed only when the generator confirms a redistributable licence (the `aots` and
    `text-rendering-tests` licence files, or a known licence in `name` records 13 and 14), its text under
    `cases/licences/`; the rest are fetched from HarfBuzz at the pinned commit by `--materialize` (decision 1).
  - Each case also carries, computed with the pinned fontTools: its shaper, by a port of HarfBuzz's
    `hb_ot_shaper_categorize` (`hb-ot-shaper.hh`: script, direction and the script tag chosen from the font's `GSUB`;
    `DFLT` or `latn` gives the default shaper, an Indic tag ending in `3` the USE, `mym2` the Myanmar shaper); the
    lookup types and tables used; whether fallback positioning applies; and its `group`, the latest phase whose work it
    needs: `basic` (no `GSUB`, `GPOS` or `kern` used), `gsub`, `gpos`, `extended`, `arabic`, `indic`, `use`. Glyphs
    HarfBuzz prints by name become ids through fontTools' glyph order; a name two glyphs share stays a name, compared
    through `FontFace.GetGlyphName`.
  - Tolerance (in `cases.json`): glyph ids, clusters and flags exact; positions exact for a static font at its units
    per em, within 1 unit at another `--font-size` or under variations (HarfBuzz rounds each value at its scale). A
    case whose expectation is `*` asserts only that shaping completes without an exception, as `run-tests.py` counts it
    (the non-AAT one is `GSUB-3.tests` line 2).
  - **Exclusions, two kinds.** Cases a portable API cannot run are listed by id in the committed
    `conformance/shaping/exclusions.json` with one reason the generator derives and `ShapingExclusionTests` re-derives
    from the case, so none can hide a defect: `disabled-upstream` (HarfBuzz's `meson.build` disabled list), `aat`,
    `system-font` (a `/System/Library` path), `dfont`, `hinted-funcs`, `extents`, and `option-not-offered` for
    `--shaper=fallback` and `--not-found-variation-selector-glyph` only: 651 cases, leaving 5,308 that run (by file
    name about 414 of the USE family's 660 and 273 of the Indic family's 320). The one reason that can hide this port's
    defect is `deviation` (a case that runs and differs, each with a Log line): at most 20 in all, 2 in one `.tests`
    file, none in `emoji-clusters.tests`, none at a phase's end without the owner's word. The test fails on another
    reason, on a by-design entry its case no longer bears out, and on a count above phase 1's (counts only fall).
  - `ShapingCorpusFloorTests` fails unless each shaper of D7, each lookup type of D8, each `kern` format of D10,
    `FeatureVariations`, VariationIndex deltas, vertical text, fallback positioning and Arabic fallback shaping has at
    least one running case over the commit and nightly sets together, and pins each group's commit and nightly counts
    from phase 1. A shaper with no commit-gate case is listed in phase 1's Log and reported to the owner.
- **D15 Phase rule and where the rows run.** Each phase adds its group's theory (`ShapingConformanceTests.Basic` and
  so on), no row carries a skip, and earlier groups stay green. Every phase check runs both sets on the dev host, so
  complex-script cases are checked in the phase that builds them, not first at gate 6. The rows run in shard 4;
  estimate in Release: the bidi files in seconds, breaks in about one, commit-gate shaping cases in about ten. Bound:
  the push run's step `Test (4/4)` at most 281 s (its 221 s high plus 60 s), read in Verify from `gh run view <run id>
  --json jobs`; over it, the conformance theories move to a namespace shard 1 runs (a `portable-tests.yml` edit).
- **D16 Parallel lanes.** Shared files are edited only by insertion at fixed places, so a conflict is a keep-both:
  `ci.yml` seed lines after the `font-charstrings` lines of both blocks; `register.json` after `conformance.fonts` and
  `fuzz.font-charstrings`; `generate.py` `FORMATS` after `metadata-raw`, as `"shaping-nightly": {"kind": "values",
  "generator": "shaping_generate.py", "arguments": ["--nightly"], "materialize": ["--materialize-nightly"]}`;
  `.gitignore` after `metadata-raw`'s lines; `FuzzTargets.All` after the font targets; `Ported` after the last
  `Text/Fonts` row; notices before `## Fonts conformance corpus`, not at the end, where the codec lanes' go; the
  conformance README after the fonts section; CLAUDE.md's `Text` lines. The four AOT counts conflict by nature: the
  merge of `master` before the push sets them to `CheckRegistry.All.Count`. Lanes merge one at a time.
- **D17 Fuzz (R3).** Two targets in `tests/Darkraise.Imaging.Testing/Fuzzing`. `fuzz.text-shaping` loads the whole
  input as a font (the font targets' tight `FontLimits`), as HarfBuzz's `hb-shape-fuzzer.cc` does, and shapes, as it
  does, its fixed string `ABCDEXYZ123@_%&)*$!` first, then a fixed sample per shaper of D7 (code points taken from the
  corpus cases) by forced script, then the input's last up to 256 bytes as UTF-16; each with default features, every
  listed feature on, at one variation location, and vertically once; then runs `FontFallback`, `TextBlock.Create` and
  `BreakLines` with the input font first and an embedded font after it. `ShapingLimits` and `MaxMetricWork` are cut to
  stay inside the oracle's 20 s. `fuzz.text-paragraph` runs the input as UTF-16 through graphemes, bidi, line breaks,
  script runs and `TextBlock` over two embedded fonts. Seeds: the commit-gate shaping fonts, synthetic fontTools fonts
  (each lookup type, deep nesting, long contexts, cursive chains, shared feature tables) and `seeds/fuzz-worst.<otf|txt>`
  with a peak-input test; HarfBuzz's `test/fuzzing/fonts`, of unknown origin, are not used. Until the first campaign
  `corpus/` holds, as the fuzz README asks, the first 16 commit-gate fonts of at most 4,096 bytes (`text-shaping`) and
  the first 16 lines of `BidiCharacterTest.txt` as UTF-16 files (`text-paragraph`). A run fails on any exception but
  the three R2 types (an `ArgumentException` included), and when clusters break their `ClusterLevel`'s order or leave
  the text, a glyph id passes the count, a level passes 126, or a break leaves the text.
- **D18 Documentation and NativeAOT (R7, R58).** `Text/Unicode/README.md` (`bidi`, `line-breaks`) and
  `Text/Shaping/README.md` (`shaping`, `lines`), samples equal to `ReadmeUnicodeTests` and `ReadmeShapingTests`. Each
  phase that adds a folder adds its check in `tests/Darkraise.AotTests/Modules/` (over subsets of a few KB the
  generator emits) and raises the four counts: five checks, 164 on today's `master`.
- **No benchmark rows** (R4 names no shaping time). **Interfaces others depend on:** `BidiParagraph` (R38, R43, R76),
  `Graphemes`, `LineBreaks` (R38, R76), `TextShaper`, `GlyphRun` (R36, R38, R41, R45), `FontFallback`, `TextBlock`
  (R38, R41, R76).
- **Out of scope:** AAT, Graphite; UAX #29 words and sentences; UAX #50; tailorings, hyphenation (R76); alignment,
  justification, hit-testing, carets, `ITextBackend`, `IFontCatalog`, system fonts (R38); rasterization and Device
  tables (R36); public `GDEF` ligature carets; Win32UI's DirectWrite path.
- **Rules:** CLAUDE.md (no dependency, no native import, `TreatWarningsAsErrors` at `latest-recommended`), R2's failure
  types, `docs/dforge/gates.md`, the conformance and fuzz READMEs.

## Decisions for the owner

1. **HarfBuzz test fonts without a confirmed licence.** Recommended: fetch them at generation and run their cases on
   the dev host and in the nightly corpus leg (D14, D15), because they hold most Indic and Southeast Asian cases and
   the repository then redistributes nothing it may not. The other way drops those cases.
2. **Where layout stops.** Recommended: lines (D9); alignment, justification and hit-testing go to R38, boxes,
   hyphenation and writing modes to R76, because R38 needs no more than lines and R76 owns what CSS decides.
3. **Vertical text.** Recommended: shape top-to-bottom runs now and leave UAX #50 orientation to R76, because the font
   module gives the vertical metrics and HarfBuzz's vertical cases come with the corpus.
4. **Dictionary breaking for Thai, Lao, Khmer and Myanmar** (a Thai paragraph has no spaces, so D4 finds no opportunity
   inside it, and D9 then breaks at graphemes). Recommended: a named row of its own after this epic and before the
   layout engine (R76), porting ICU's break engines and dictionaries (Unicode License v3), because the dictionaries add
   an estimated 2 MB to core (unmeasured) and no M3 consumer needs more than grapheme breaks for these scripts. The
   other way adds a phase of its own here.
5. **Port origin.** Recommended: HarfBuzz 11.4.5 in C++, because its behaviour is exactly what the expectations test,
   it is on Unicode 16.0, and it holds the Arabic fallback; rustybuzz may be read as a guide, and a file that follows its
   structure names it as a second origin. Costly to reverse once phases 5-11 are built.

6. **Accepted risks.** Recommended: accept these, each named here so Verify reports against it. Under hostile fonts
   the added caps (`MaxMetricWork`, the block budget, the loop that replaces cursive recursion) can fail a call
   HarfBuzz would finish, so parity is exact on the corpus only. Bidi beyond the Unicode files (UTF-16, supplementary
   planes, several lines) rests on this epic's own tests. Phase 6 (`GDEF`, the shared lookup engine and `GSUB`, about
   430 KB of HarfBuzz source) is the largest, and may need a handoff mid-phase. Fuzzing is one hour per target until
   M13's 24-hour campaigns. Commit-gate shaping cases cover fewer complex-script fonts than the nightly set (decision
   1), and Thai, Lao, Khmer and Myanmar break only at graphemes until decision 4's row.

## Phases

Before each check, the corpora are fetched and the nightly set materialized:
`git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"`
and `python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly`.
`test "<filter>"` abbreviates `DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core "<filter>"`.

### Phase 1: Corpora (done)
Delivers: asked 7 (R5) and the evidence for 1-6 · Changes: `tools/conformance/shaping_generate.py`,
`tools/conformance/generate.py` (`shaping-nightly` entry), `.gitignore`, `tests/assets/verification/conformance/
{unicode,shaping,shaping-nightly}/`, `register.json`, the conformance README, `THIRD-PARTY-NOTICES.md`,
`tests/Darkraise.Tests/Shaping/` (`ShapingCorpus`, `ShapingCorpusFloorTests`, `ShapingExclusionTests`)
- Pin HarfBuzz 11.4.5, confirm licences, write cases with groups, glyph names and exclusions (D14).
- Check: `test "FullyQualifiedName~Shaping.ShapingCorpusFloor|FullyQualifiedName~Shaping.ShapingExclusion"`

### Phase 2: Unicode data (done)
Delivers: asked 2-5 (their data) · Changes: `tools/unicode/`, `tools/tests/test_unicode_generate.py`,
`src/Darkraise/Text/Unicode/` (`.editorconfig`, `README.md`, `UnicodeScript`, `Data/`), `tests/Darkraise.Tests/Unicode/`
(`UnicodePropertyTests`, `UnicodeDataSizeTests`, `UnicodeLayeringTests`), notices, AOT checks
- Check: `python3 tools/tool-tests.py tools/tests/test_unicode_generate.py` and `test "FullyQualifiedName~Unicode"`

### Phase 3: Bidi (done)
Delivers: asked 3 · Changes: `Text/Unicode/` (bidi), `BidiConformanceTests`, `BidiScalingTests`, `BidiSplitTests`,
`BidiHandWrittenTests`
- `BidiSplitTests` covers what `BidiTest.txt` leaves out (its header asks for P1 tests of one's own): CR LF, a lone CR,
  U+0085, U+2029, U+001C-U+001E, text with no separator, empty text. `BidiHandWrittenTests` covers what neither
  file has (`BidiCharacterTest.txt` 16.0.0 holds nothing above U+FFFF and no lone surrogate; `BidiTest.txt` assumes
  one line): Adlam and other supplementary RTL text, surrogate pairs and lone surrogates, and L1-L2 over several lines
  (trailing white space of an interior line, runs reordered per line), each expectation worked out by hand from the
  rules and commented with them.
- Check: `test "FullyQualifiedName~Unicode.Bidi"`

### Phase 4: Graphemes, line breaks, script runs (done)
Delivers: asked 4, 5 · Changes: `Text/Unicode/` (`Graphemes`, `LineBreaks`, `ScriptRuns`),
`GraphemeConformanceTests`, `LineBreakConformanceTests`, `ScriptRunTests`, `UnicodeScalingTests`
- Check: `test "FullyQualifiedName~Unicode"`

### Phase 5: Shaping core (done)
Delivers: asked 1 · Changes: `src/Darkraise/Text/Shaping/` (`.editorconfig`, `README.md`, `ShapingFont`, `TextShaper`,
`ShapingOptions`, `FontFeature`, `GlyphRun`, `ShapedGlyph`, `ShapingLimits`, `ShapingWarning`), `Shaping/Shapers/`
(default), `ShapingLayeringTests`, `FontFeatureTests`, notices, AOT checks for `Text/Shaping` and `Shaping/Shapers`
- Buffer (`hb-buffer`), cmap mapping with variation selectors, normalizer, tags, feature selection and the shaper
  choice, plan cache, glyph flags, default ignorables; no lookup is applied yet.
- Check: `test "FullyQualifiedName~Shaping"`: group `basic` passes.

### Phase 6: GDEF and GSUB (done)
Delivers: asked 1 · Changes: `Shaping/OpenType/` (sanitizer, `GDEF`, the shared context and chaining engine of
`hb-ot-layout-gsubgpos`, the common tables of `hb-ot-layout-common`, every `GSUB` type), AOT check for
`Shaping/OpenType`
- Check: `test "FullyQualifiedName~Shaping"`: groups `basic` and `gsub` pass.

### Phase 7: GPOS (done)
Delivers: asked 1 · Changes: `Shaping/OpenType/` (every `GPOS` type, mark filtering, zero-width marks)
- Check: `test "FullyQualifiedName~Shaping"`: groups up to `gpos` pass.

### Phase 8: Variations, `kern`, fallbacks, vertical text (done)
Delivers: asked 1, 6 · Changes: `Shaping/OpenType/` (`FeatureVariations`, VariationIndex, `kern`), `Shaping/` (fallback
positioning, spaces, vertical runs, metric budget), `src/Darkraise/Text/Fonts/` (internal metric overloads with
`GlyphWork`; the CFF bounds path and `GetScales` take the token), `KernTableTests`. The font change voids the three
font fuzz targets' campaigns, retaken at the end (Gates).
- Check: `test "FullyQualifiedName~Shaping|FullyQualifiedName~Fonts"` (about two minutes): group `extended` passes, and
  every font test, `VariableConformanceTests` included, stays green.

### Phase 9: Arabic and Hebrew (done)
Delivers: asked 2 · Changes: `Shaping/Shapers/` (Arabic family, fallback writer, Hebrew)
- Check: `test "FullyQualifiedName~Shaping"`: group `arabic` passes.

### Phase 10: Indic, Khmer, Myanmar (done)
Delivers: asked 2 · Changes: `Shaping/Shapers/` (syllable machines, reordering, dotted circle)
- Check: `test "FullyQualifiedName~Shaping"`: group `indic` passes.

### Phase 11: USE, Thai, Lao, Hangul (done)
Delivers: asked 2 · Changes: `Shaping/Shapers/` (USE, Thai and Lao, Hangul, vowel constraints)
- Check: `test "FullyQualifiedName~Shaping"`: every group passes.

### Phase 12: Font fallback and lines (done)
Delivers: asked 4, 5 · Changes: `Text/Shaping/` (`FontFallback`, `TextBlock`, `TextStyleRun`, `TextLine`, `LineRun`,
`LineOverflow`), `FontFallbackTests`, `TextBlockTests`
- Check: `test "FullyQualifiedName~Shaping.FontFallback|FullyQualifiedName~Shaping.TextBlock"`

### Phase 13: Untrusted input, fuzz, documentation (done)
Delivers: asked 7 · Changes: `tests/Darkraise.Imaging.Testing/Fuzzing/` (two targets), `fuzz/text-*` (seeds, starting
`corpus/`), `register.json`, `ci.yml`, `ShapingLimitsTests`, `ShapingMalformedTests`, `ShapingThreadingTests`,
`ShapingCancellationTests`, peak-input tests, `ReadmeUnicodeTests`, `ReadmeShapingTests`, both READMEs, CLAUDE.md
- Check: `test "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"`
  (about three minutes), and `darkraise-aot`, published locally with NativeAOT under the memory cap, passes
  `--module Text/Unicode --module Text/Shaping`.

## Sessions

One phase per session, sessions 1 to 13 in phase order; the run does not merge or push (the owner merges `master` and pushes
the wave branch for the push run) · Session 14: Verify — each ends with a handoff note (dforge:handoff)

## Acceptance

- A1 (asked 1): groups `basic`, `gsub`, `gpos` and `extended` pass, and the floor sees every lookup type,
  `FeatureVariations` and VariationIndex deltas — `ShapingConformanceTests`, `ShapingCorpusFloorTests`
- A2 (asked 2): groups `arabic`, `indic` and `use` pass over the commit and nightly sets, every exclusion a by-design
  one `ShapingExclusionTests` re-derives or a `deviation` within D14's bound — `ShapingConformanceTests`,
  `ShapingExclusionTests`; the nightly set also at gate 6
- A3 (asked 3): every line of `BidiTest.txt` and `BidiCharacterTest.txt` 16.0.0 gives its levels and order, work per
  code unit stays under the constant, P1 splits at every B character, and the hand-written supplementary-plane,
  surrogate and multi-line cases pass — `BidiConformanceTests`, `BidiScalingTests`, `BidiSplitTests`,
  `BidiHandWrittenTests`
- A4 (asked 4): every line of `LineBreakTest.txt` 16.0.0 gives its breaks; lines equal what shaping each line alone
  gives, paragraph separators start a paragraph with its own level, and both overflow modes end every line —
  `LineBreakConformanceTests`, `TextBlockTests`; graphemes, line breaks and script runs stay under their step
  constant — `UnicodeScalingTests`
- A5 (asked 5): every line of `GraphemeBreakTest.txt` 16.0.0 passes; script runs follow UAX #24 (Common, Inherited,
  extensions, brackets); emoji modifier, ZWJ, flag and variation-selector clusters take one font in D12's order —
  `GraphemeConformanceTests`, `ScriptRunTests`, `FontFallbackTests`
- A6 (asked 6): the `kern` cases pass, `GPOS` takes precedence, format 1 and cross-stream subtables appear in
  `ShapingFont.Warnings`, and a font holding only `morx`/`kerx` shapes as without them — `KernTableTests`,
  `ShapingConformanceTests`
- A7 (asked 7, R2): one row per `ShapingLimits` property (by reflection, as `FontLimitsTests`), each value past its
  range refused: a recursive contextual lookup, a 65-glyph context, a multiple-substitution flood, an operation flood,
  a shared feature table of 65,535 lookups across varied features (the plan build), a variable font's advances, a
  vertical run over a CFF font without `VORG`, and a `TextBlock` of 10,000 alternating-script items over a font that
  multiplies glyphs each fail with `ImageLimitExceededException`; two cursive lookups of opposite direction over 65,536
  glyphs finish on a 1 MiB thread stack, as do 256 nesting levels; a table with up to 32 bad offsets is repaired and one
  with 33 dropped, with warnings; a variation store past its load budget is dropped with a warning; a damaged variable
  glyph's advance and a damaged glyph's vertical origin without `VORG` fail with `MalformedFileException`; a token
  cancelled before each entry point or during a vertical run's origins stops it; eight threads sharing one
  `ShapingFont`, and eight calling `BreakLines` on one `TextBlock`, give the single-thread results;
  `FontFeature.TryParse` refuses malformed and over-long strings — `ShapingLimitsTests`, `ShapingMalformedTests`,
  `ShapingCancellationTests`, `ShapingThreadingTests`, `FontFeatureTests`; gate 7 in Verify
- A8 (asked 7, R3): both targets registered with seeds and a starting `corpus/` of 16 entries, so their replay rows
  run before any campaign; peak-input tests pass; the two new targets and the three font targets phase 8 voids each
  have a clean 61-minute campaign at the branch head and its ledger line committed — gates 5 and 4
- A9 (asked 7, R5): floor and exclusion tests pass and the nightly rows pass in the corpus leg — gates 5 and 6; the
  push run's step `Test (4/4)` takes at most 281 s — the shard check under Gates
- A10 (asked 7, R6, R7, R58): `PortedFileHeaderTests` passes with every ported file, the README sample tests pass,
  CS1591 is an error in both folders, the generated tables are current, and the AOT app passes the `Text/Unicode` and
  `Text/Shaping` checks on linux-x64 in the push run — gate 5 (four platforms at the milestone close, gate 10)

## Gates

- Branch contains master, no new project, conformance pending, ratchet held (gates 1, 2, 3, 12) — budget 1 s each
- On CI, push run green (gate 5, with gates 15 and 16 and gate 13's scene jobs): `tools/ci-wait.sh --event push` —
  900 s. Integration check `tools/test.sh --project core --exclude-trait Category=Corpus` (gate 15), CI `ci.yml`:
  covered by that run, not run on the dev host.
- Scene budgets (gate 13): its command in `gates.md` — 720 s
- Untrusted input and documentation (gates 7, 8): judged in Verify by a `dforge:judge-opus` reviewer that did not build
  the epic — no command
- Fuzz floor (gate 4): five 61-minute campaigns from the branch nightly at the head after phase 13: `text-shaping`,
  `text-paragraph`, and `font-sfnt`, `font-woff2` and `font-charstrings`, whose hashed sources phase 8 changes; each
  taken with `tools/fuzz/run.py take` and its ledger line committed, then `python3 tools/gates/fuzz_floor.py` — 4,500 s
- Shard time (D15), in Verify: the push run's step `Test (4/4)` from `gh run view <run id> --json jobs` (`startedAt`,
  `completedAt`) is at most 281 s — 10 s
- Full corpus and sweep green (gates 6, 14): a `nightly.yml` run dispatched on the branch at its head — 5,400 s; gate
  14's own check 5 s
- Review: the Opus review in Verify only; Fable reviews once at the M3 close (rescope 2026-12-14)
- Known: none recorded on `master` at 0246f4266; the build logs any it meets.

## Log

- 2026-12-16, panel round 1: 29 findings, all confirmed and fixed: HarfBuzz 11.4.5 limits, a cap fails the call;
  budgeted, cancellable metrics and sanitizing; linear bidi written from the specification; P1 paragraphs; graphemes;
  overflow modes; Device tables read past; `ms-use` inputs; per-phase case groups run with the nightly set on the dev
  host; closed exclusion reasons; whole-input fuzz fonts; owner decisions 4 and 5; shard and table budgets.
- 2026-12-16, panel round 2 (feasibility, verification): 12 confirmed and fixed: re-derived by-design exclusions (651 of
  5,959) and a capped `deviation`; phase 5 split again; font campaigns retaken; vertical origins budgeted; HarfBuzz's
  shaper choice in the generator; `*` expectations, fuzz corpora, P1 tests, `metadata-raw`, the 281 s shard bound.
- 2026-12-16, panel round 3 (risk): 13 confirmed and fixed: cursive reversal as a loop; a `TextBlock` budget; argument
  checks before font reads and a bounds-checked reader; HarfBuzz's 32-edit repair; budgeted plan building; enumerator
  scaling and hand-written bidi tests; wider fuzzing; `GetScales` token; limit ranges; bounded parsing; decision 6.
- 2026-12-18 · phase 1 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 1 · Owner choice 1 (floor names the corpus's kern formats): D14's floor asks for a running case of every `kern` format D10 names, but HarfBuzz 11.4.5's suites hold no OpenType version 0 format 2, no Apple version 1 format 3 and no format 1 subtable — because no reference case exists and no native binary runs; not synthetic cases with self-computed expectations now; affects asked 6 (A6), phase 8 (`KernTableTests` covers OpenType format 2 and Apple format 3 with synthetic fonts whose expectations are worked out from the table), `ShapingCorpusFloorTests`.
- 2026-12-18 · phase 1 · 665 by-design exclusions, not the panel's 651: the extra 14 are `directwrite.tests` and `kbts.tests`, whose `@shapers` directives leave out HarfBuzz's `ot` shaper (their expectations are DirectWrite's and kb_text_shape's), counted as `disabled-upstream`. Pinned: disabled-upstream 330, system-font 145 (any absolute path, `/Library/Fonts` included), dfont 1, option-not-offered 2, hinted-funcs 3, extents 2, aat 182; 5,294 cases run.
- 2026-12-18 · phase 1 · Running cases per group, commit: basic 3,698, gsub 147, gpos 173, extended 136, arabic 10, indic 36, use 12; nightly: basic 12, gsub 13, gpos 18, extended 158, arabic 151, indic 278, use 452. The commit set holds 275 fonts (262 aots and text-rendering-tests, 13 in-house with OFL, CC0 or fontTools' MIT), 4.96 MB of its 25 MB budget; 181 in-house fonts go to the nightly set.
- 2026-12-18 · phase 1 · Shapers with no commit-gate case (reported to the owner): hebrew, khmer, myanmar and thai; each has nightly cases (33, 119, 7 and 56).
- 2026-12-18 · phase 1 · Build decisions: `lookups` are the lookup types the enabled features reach (a superset of those applied, so a case may sit in a later group than it needs, never an earlier one); `kern`, fallback positioning and fallback spaces count only where a case asserts positions (`emoji-clusters.tests` asserts none); `cases.json` keeps one compact line per case without fields the id and options give (1.6 MB commit, 0.66 MB nightly); the nightly fonts are copied from HarfBuzz's release archive (`harfbuzz-11.4.5.tar.xz`, SHA-256 pinned, commit `22f77d48a`); `generate.py` also lists `shaping` and `unicode` as values corpora.
- 2026-12-18 · phase 2 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 2 · Inputs: seventeen UCD 16.0.0 files, not D2's eighteen, because the tables need no more (`UnicodeData`, `PropertyValueAliases`, `Scripts`, `ScriptExtensions`, `Blocks`, `DerivedCoreProperties`, `CompositionExclusions`, `BidiBrackets`, `BidiMirroring`, `extracted/DerivedBidiClass`, `LineBreak`, `EastAsianWidth`, `auxiliary/GraphemeBreakProperty`, `emoji/emoji-data`, `ArabicShaping`, `IndicSyllabicCategory`, `IndicPositionalCategory`; 4.66 MB) with the Unicode License v3 text and the three `ms-use` files with their `COPYING`. `CompositionExclusions.txt` (9 KB) stands for `DerivedNormalizationProps.txt` (1.4 MB): the generator derives Full_Composition_Exclusion from it, and the derivation equalled that file's 1,120 code points when checked once. `.gitattributes` keeps `tools/unicode/ucd/**` and `tools/unicode/ms-use/**` byte-exact.
- 2026-12-18 · phase 2 · Build decisions: the tables take 138,219 bytes (104,048 in nine three-stage tables, a stage index `ushort` where it passes 256 blocks), pinned by `UnicodeDataSizeTests`; properties an algorithm reads together share a byte (bidi class, bracket type and mirrored; line break, East_Asian_Width F/W/H and unassigned Extended_Pictographic; grapheme break, Indic_Conjunct_Break and Extended_Pictographic). `UnicodeScript` is public and generated (`Text/Unicode/UnicodeScript.g.cs`): each value is the ISO 15924 code as a big-endian tag, as HarfBuzz's `hb_script_t`, with `None = 0`. The property enums are internal, hand-written in `UnicodePropertyValues.cs` with the UCD's short names, and `UnicodePropertyTests` reads every code point back by name from the files. Decomposition and composition follow `hb-ucd.cc`'s one-step semantics (Hangul from the Unicode Standard, section 3.12). Arabic joining types and the fallback presentation-form tables (`gen-arabic-table.py`) are left to phase 9, which extends the generator; HarfBuzz's hard-coded default ignorables are phase 5's.
- 2026-12-18 · phase 2 · Fidelity of the ported generators: the USE and Indic tables equalled HarfBuzz 11.4.5's generated `hb-ot-shaper-use-table.hh` and `hb-ot-shaper-indic-table.cc` at all 1,114,112 code points (both compiled into a scratch harness, once), and HarfBuzz's own `gen-vowel-constraints.py`, run on the committed inputs, reproduced its committed `hb-ot-shaper-vowel-constraints.cc` exactly. AOT: two checks (`Text/Unicode`, `Text/Unicode/Data`, the latter against `UnicodeSamples.g.cs`, 3 KB the generator writes), counts 212 → 214.
- 2026-12-18 · phase 2 · done: the Check passed, `tools/tool-tests.py tools/tests/test_unicode_generate.py` 9 of 9 and `test "FullyQualifiedName~Unicode"` (Release, both gates, with `Darkraise.Tests.Aot` and `PortedFileHeader`) 316 of 317, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 3 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 3 · Build decisions: the algorithm runs on code points (`BidiResolver`, internal) and `BidiParagraph` spreads the levels over code units, so a surrogate pair's units share them and a lone surrogate is a character of class L; `Levels` are the levels after I2, and `GetVisualRuns` applies L1 per line (with section 5.2's BN and explicit formatting characters in the trailing white space) and L2; X9's removed characters take the level before them. L4 is `BidiParagraph.TryGetMirror` (Bidi_Mirroring_Glyph) for a right-to-left run (`BidiRun.IsRightToLeft`). `Split` yields `TextRange(Start, Length)`, a public record struct for the later enumerators. BD16 keeps the pairs found before its 63-entry stack overflows, as the reference code does. L2 builds a level tree with one node per run (levels a line skips make none), so a line that jumps between 0 and 126 at each tab costs no more than a flat one. `BidiTest.txt` has 490,846 data lines (492 rows with `BidiCharacterTest.txt`'s 92, all passing).
- 2026-12-18 · phase 3 · `BidiScalingTests` constant: 96 steps per code unit, against 80 measured on 63 open brackets followed by a megabyte of unmatched closing ones (BD16 searches its whole stack) and at most 22.5 on the seven other adversarial texts (a megabyte of digits after an Arabic letter, mixed numbers and separators, bracket pairs, 63-deep nested pairs, 125 nested FSIs, 63 RLEs before tab-separated letters, alternating directions). The AOT check `Text/Unicode` also resolves and reorders one mixed paragraph (no new check, counts unchanged); it ran under the JIT only (`CheckRegistryTests`).
- 2026-12-18 · phase 3 · done: the Check passed, `test "FullyQualifiedName~Unicode.Bidi"` (Release, both gates) 617 of 617; with `Unicode`, `Darkraise.Tests.Aot` and `PortedFileHeader` 933 of 934, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 4 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 4 · Build decisions: `LineBreaks` works on LB9's units (a character with the CM and ZWJ characters it absorbs; a CM or ZWJ LB10 makes AL absorbs those after it) and reads them through a queue of three, so every code point is read twice at most; the opportunity at the text's end is `Mandatory` (LB3's `!`), and one after a hard line break at the end is that same opportunity. `ScriptRuns` treats Unknown (unassigned) like Common, so it joins the run around it; a run of Common, Inherited and unassigned characters alone is Common; a run still left with several Script_Extensions scripts takes the first in ISO 15924 code order (the palette's order); a combining mark (Mn, Mc, Me) narrows a run when it shares a script with it and never ends one (UAX #24 section 5.2); only Bidi_Paired_Bracket brackets pair (quotation marks do not: section 5.1 calls their use language dependent), U+2329 and U+232A pair as U+3008 and U+3009, and an opening bracket past the 63-entry stack is not pushed. `TextRange`, `LineBreakOpportunity` and `ScriptRun` (`Start`, `Length`, `Script`, `End`) are the enumerators' items. `GraphemeBreakTest.txt` has 1,093 data lines (2 rows), `LineBreakTest.txt` 16,672 (17 rows).
- 2026-12-18 · phase 4 · `UnicodeScalingTests` constants: graphemes 4 and line breaks 4 steps per code unit (2.0 measured on each of eleven texts at most), script runs 80 (65 measured on 63 open square brackets followed by a megabyte of closing parentheses, at most 20 on the other texts). The AOT check `Text/Unicode` also enumerates clusters, line breaks and script runs (no new check, counts unchanged); it ran under the JIT only (`CheckRegistryTests`).
- 2026-12-18 · phase 4 · done: the Check passed, `test "FullyQualifiedName~Unicode"` (Release, both gates, with `Darkraise.Tests.Aot` and `PortedFileHeader`) 1,008 of 1,009, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 5 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 5 · Build decisions: `Shaping/OpenType/` starts here, not in phase 6, because `basic` needs GDEF's glyph classes (`zero-width-marks/11` zeroes a GDEF mark) and the plan reads GSUB's and GPOS's script, language and feature lists: `TableReader` (bounds-checked, `MalformedFileException`), `ClassDefinition`, `GlyphDefinitionTable`, `LayoutTable`; its AOT check comes with it, so the counts go 214 → 217 (`Text/Shaping`, `Text/Shaping/Shapers`, `Text/Shaping/OpenType`). `LayoutTable.Read` checks only that the lists, scripts, language systems and features lie in the table, within the sanitize budget; a failure drops the table with a warning. Phase 6 replaces it with HarfBuzz's sanitizer and its 32-edit repair. The buffer's output array is a second `GlyphInfo[]` where HarfBuzz reuses the positions; its caps throw `ImageLimitExceededException` where HarfBuzz marks itself unsuccessful. Every complex shaper kind is categorized as HarfBuzz does and runs the default shaper until its phase; `ShapingFont.HasKerning` (and the machine and cross variants) stay false until phase 8.
- 2026-12-18 · phase 5 · cmap: `NominalGlyphs` ports HarfBuzz's subtable choice over the font module's maps: a symbol (3,0) subtable first with its private-use remaps (U+F000 + c, and the Simplified and Traditional Arabic font pages of OS/2 version 0, whose maps `tools/shaping/port_harfbuzz_tables.py` writes from `hb-ot-shaper-arabic-pua.hh`; the `basic` cases `arabic-fallback-shaping/5,6,10,11` need them), then the 32- and 16-bit Unicode subtables, Mac Roman and ASCII. Glyph ids are not checked against the glyph count, as HarfBuzz's (`aots/cmap4/2,4,7` expect ids past it), through the new internal `CharacterMap.TryGetUncheckedGlyph`. `CharacterMap.cs` is one of `FontRun`'s hashed sources, so this phase, not phase 8, voids the `font-sfnt`, `font-woff2` and `font-charstrings` campaigns; the retake after phase 13 that Gates plans covers it. A format 14 sequence asking for the default glyph takes the font module's best map, not HarfBuzz's symbol-aware one.
- 2026-12-18 · phase 5 · Tags and features: `port_harfbuzz_tables.py` writes `OpenTypeLanguageTags.g.cs` from `hb-ot-tag-table.hh` (204 two-letter and 1,229 three-letter languages, 148 rules of several subtags, translated to C# conditions). `FontFeature.TryParse` follows `hb_feature_from_string` except that it refuses a range that ends before it starts (the constructor's rule); an index of -1 or past `int.MaxValue` reads as the end of the text. Vertical advances and origins are provisional (`vmtx` or the line height; half the advance across, and the vertical origin or the ascender up) until phase 8 ports `hb_ot_get_glyph_v_origins`; no `basic` case is vertical.
- 2026-12-18 · phase 5 · `ShapingConformanceTests`: each group's theory has rows of 250 running cases per set, counted from `ShapingCorpusFloorTests.PinnedGroups` so discovery reads no corpus file (`basic`: 15 commit rows and 1 nightly row); glyphs compare by id, or by name where `glyphs` is absent; clusters convert back to hb-shape's code-point indices of the item; positions are exact without `--font-size` and `--variations`, within 1 unit otherwise; a `*` expectation only shapes. The corpus record `ShapingFont` is renamed `ShapingCorpusFont`, the public type's name.
- 2026-12-18 · phase 5 · done: the Check passed, `test "FullyQualifiedName~Shaping"` with `Unicode`, `Darkraise.Tests.Aot` and `PortedFileHeader` (Release, both gates) 1,552 of 1,553, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`); `ShapingConformanceTests.Basic` passes all 16 rows (3,698 commit and 12 nightly cases). The new AOT checks ran under the JIT only (`CheckRegistryTests`).
- 2026-12-18 · phase 6 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 6 · Build decisions (first half, commit `feat(shaping): add the sanitizer, GDEF and GSUB engine`): HarfBuzz's lookup caches (class caches in the syllable byte, the ligature `seconds` digest) and its buffer and lookup digests only skip work, so they are not ported (the `HB_NO_OT_LAYOUT_LOOKUP_CACHE` behaviour: the ligature fast path may add `UnsafeToConcat` flags HarfBuzz's cached build leaves out; two corpus cases assert flags). GDEF's mark filtering sets are tested through `hb_set_digest_t` as HarfBuzz's default build does (`HB_NO_GDEF_CACHE` unset), false positives included (`SetDigest`). The sanitizer replaces phase 5's `LayoutTable` checks and `ShapingFontBudget`: a kept table with repairs gets a warning naming their count. HarfBuzz's FeatureVariations Condition sanitize recurses without a bound; here a chain deeper than 256 fails as a bad offset. A nesting level past `MaxNestingLevel` throws `ImageLimitExceededException` where HarfBuzz marks the buffer unsuccessful (D11). GPOS's subtables are accepted unchecked until phase 7. The GDEF blocklist has HarfBuzz's 40 entries. The `MaxMetricWork` budget an automated review asked for is phase 8's (D11).
- 2026-12-18 · phase 6 · Owner choice 2 (a `*` case may hit a cap): D14 says a `*` case asserts only that shaping completes without an exception, but D11 says a reached cap fails the call, and `text-rendering-tests/GSUB-3/2` (`TestGSUBThree`: 19 chained lookups, each turning every `o` between two `l`s into ten more) reaches the glyph cap in HarfBuzz too, which marks its buffer unsuccessful — because D11 is the untrusted-input design gate 7 rests on, and the case's `*` exists only because HarfBuzz's output there is a failed buffer; not returning a truncated run as HarfBuzz does, not excluding the case; affects asked 1, `ShapingConformanceTests` (a `*` case accepts `ImageLimitExceededException`, no other exception).
- 2026-12-18 · phase 6 · Owner choice 3 (load fonts without outline tables): the font module refused an sfnt with no `glyf`, `CFF ` or `CFF2` (its README and `SfntTests` pinned it), so `in-house/context-matching/5` (gsub, nightly), `emoji/3,4` (extended) and Noto Color Emoji-style CBDT fonts could not be shaped, where HarfBuzz shapes them from `hmtx` — because shaping as HarfBuzz does is asked 1 and the face code already allowed neither glyph source; not a gap carried to phase 8, not an exclusion (no closed reason fits); affects asked 1, the public `FontFormat` (new last member `NoOutlines`; `GetOutline` returns null for every glyph), `SfntDescription`, `SfntFace`, the font README, `SfntTests.A_font_without_outlines_loads_with_metrics_and_no_outline`; `FontFormat.cs` is hashed by the font fuzz targets, whose campaigns are void since phase 5 and retaken after phase 13.
- 2026-12-18 · phase 6 · Build decisions (second half): `ShapingConformanceTests.Gsub` has 1 commit and 1 nightly row (147 and 13 cases); with `--ned` or `--no-advances` the harness compares and prints the pen position plus the offset, as `hb_buffer_serialize` does (`text-rendering-tests/GSUB-1/2` was a harness fault, not an engine one). `PortedFileHeaderTests.Ported` gains the seven new ported files.
- 2026-12-18 · phase 6 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 18 of 18 (`basic` 16 rows, `gsub` 2 rows: 160 cases); with `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,364 of 3,365 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`); the AOT check `Text/Shaping/OpenType` passed under the JIT through `CheckRegistryTests`.
- 2026-12-18 · phase 7 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 7 · Build decisions: every GPOS type is in `Shaping/OpenType/PositioningLookups.cs` (origin `GPOS.hh`), applied in place by `LookupApplier.Position` through the shared context engine. GPOS is sanitized at load as HarfBuzz's accelerator does it (`lazy_some_gpos`): value records, pair sets, cursive records and anchor matrices by extent only, mark anchors in full; a cursive or matrix anchor is checked when it is used, by the apply context's own read-only sanitizer (`Sanitizer.ForApply`, a fresh budget per call), and one that fails reads as not found, as HarfBuzz's Null. Device tables contribute nothing (D8). Anchor arithmetic is not rounded: HarfBuzz's `roundf` changes nothing for a static font's whole units, and D6 leaves positions unrounded under variations. PairPos formats 3 and 4 are not ported (HarfBuzz's default build defines `HB_NO_BEYOND_64K`), nor the compiled-out `HB_SPLIT_KERN` branch. `reverse_cursive_minor_offset` is a loop with the same result (D7); it and `propagate_attachment_offsets` (bounded by `MaxNestingLevel`, HarfBuzz's `HB_MAX_NESTING_LEVEL`) stop where a 16-bit attachment chain, truncated over a buffer longer than 32,767 glyphs, leaves the buffer, where HarfBuzz would read out of bounds. A mark's offset takes the advances back to its base from prefix sums in doubles, the same totals as HarfBuzz's per-mark loop, which is quadratic in a long run of marks. `kern`, fallback kerning and fallback mark positioning keep their places for phase 8. The AOT check `Text/Shaping/OpenType` also sanitizes a small GPOS (kept whole; a coverage offset past the table set to Null) and finishes a mark attachment (no new check, counts unchanged). The shaping README's account of what the module does is brought up to date.
- 2026-12-18 · phase 7 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 20 of 20 (`basic` 16 rows, `gsub` 2, `gpos` 2: 173 commit and 18 nightly cases); with the GPOS pass switched off 117 of those 191 fail (106 and 11), so the rows test positioning. With `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,366 of 3,367 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`); the AOT check `Text/Shaping/OpenType` passed under the JIT through `CheckRegistryTests`.
- 2026-12-18 · phase 8 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 8 · Build decisions (variations): `ShapingFont.Create` rounds the instance's normalized location to 2.14 (`roundf`, HarfBuzz's `font->coords`) and finds each table's FeatureVariations record there (`LayoutTable.FindVariationsIndex`, every condition format: axis range, `ConditionValue` through GDEF's store, and, or, not; the sanitizer's depth bound and budget bound the evaluation); the plan's map reads the substituted feature (`FeatureOffset(feature, variationsIndex)`). GDEF's ItemVariationStore is read only away from the default, by the font module's `ItemVariationStore` under a `LoadContext` of `FontLimits.Default` (its `MaxDecompressedBytes` is D8's load budget) and `GetScales`, which now takes the token; a damaged or over-budget store is left out with a `GDEF` warning and gives deltas of 0 (`VariationDeltas`, origin `hb-ot-layout-common.hh`). Value-record and anchor Device tables apply only with nonzero coordinates, each checked when used by the apply sanitizer; their deltas are not rounded (D6), where HarfBuzz's `em_scalef` rounds them.
- 2026-12-18 · phase 8 · Build decisions (`kern`): `KernTable` ports OpenType version 0 and Apple version 1 with formats 0, 2 and 3 for both (HarfBuzz reads format 3 in either), the sanitize checks and `hb_kern_machine_t`; format 1 and cross-stream subtables are skipped with a `kern` warning each, and HarfBuzz's plan conditions on them (`has_machine_kerning`, `has_cross_kerning`) are dropped, so such a font shapes as if they were absent. The checks have no repair step: a subtable that fails drops the table, where HarfBuzz may Null format 2's class table offsets first; format 1 bodies are not checked. Fallback kerning is not ported: it asks the font functions for kerning, which HarfBuzz's OpenType ones do not give. `KernTableTests` (owner choice 1): OpenType format 2 and Apple format 3 in synthetic fonts with hand-worked expectations, a skipped format 1 subtable, a dropped damaged table.
- 2026-12-18 · phase 8 · Build decisions (metrics, fallbacks, vertical): one `GlyphMetrics` per `Shape` call (origin `hb-ot-font.cc`) reads advances, vertical advances, vertical origins and extents through new internal `FontInstance` overloads that charge a `MetricWork` of `MaxMetricWork` one unit a read plus the outline work (`GlyphWork` forwards its charges to it; TrueType phantoms and CFF bounds take its token instead of `CancellationToken.None`), each glyph's values kept for the call. Vertical origins follow `hb_ot_get_glyph_v_origins`: x half the rounded advance (integer division), y from VORG (VVAR-varied), else the top phantom point for vmtx with TrueType outlines, else the glyph centred in the line height by its extents, else the ascender; the line extents fall back to 0.8 em when the ascender and descender are both 0. Extents: a TrueType glyph's declared box with its left edge at hmtx's side bearing at the default, the varied points' box elsewhere, CFF control points with degenerate axes zeroed, all `roundf`; bitmap and COLR extents are not read, and a damaged glyph has none (zeroed marks, ascender origin). `ShapingFallback` (origin `hb-ot-shape-fallback.cc`) recategorizes marks before glyph mapping, positions marks by combining class after GPOS, and widens fallback spaces after the advances, all in HarfBuzz's integer arithmetic.
- 2026-12-18 · phase 8 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 22 of 22 (`basic` 16 rows, `gsub` 2, `gpos` 2, `extended` 2: 136 commit and 158 nightly cases; 97 of those failed before this phase); with `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,372 of 3,373 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`). The font fuzz targets' source lists (`FontRun`) name the two new font files; their campaigns stay void until the retake after phase 13. Not checked here: VariationIndex deltas (their only cases, `text-rendering-tests/GPOS-5`, are in the `arabic` group, phase 9), `ConditionValue` and the and, or and not conditions (no corpus case), and the `MaxMetricWork` cap (phase 13's `ShapingLimitsTests`).
- 2026-12-18 · phase 9 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 9 · Build decisions (data): `tools/unicode/generate.py` ports `gen-arabic-table.py` into two more outputs with HarfBuzz's origin header: `ArabicJoiningTable` (a three-stage table of HarfBuzz's joining numbers, U 0 to DALATH RISH 5, T 7, unlisted 8; 2,560 bytes) and `ArabicShapingData` (the presentation forms of U+0621..06D3 and the three ligature tables, 1,778 bytes). Both equalled HarfBuzz 11.4.5's `hb-ot-shaper-arabic-table.hh` in full (joining type at every code point, forms, each ligature list in order) when compared once in a scratch script; `test_unicode_generate.py` pins a few of those values and the output count (18). `UnicodeProperties.TableBytes` counts both: 142,557 bytes, inside `UnicodeDataSizeTests`' 5 % of phase 2's 138,219.
- 2026-12-18 · phase 9 · Build decisions (shapers): `Shapers/ArabicShaper.cs` ports `hb-ot-shaper-arabic.cc` (features and pauses, the joining machine over pre- and post-context, Mongolian free variation selectors, `stch`, the reordering of modifier combining marks to modified classes 25 and 26); the joining action lives in `GlyphInfo.ShaperPosition` (HarfBuzz's auxiliary byte), and `CreatePlan`, `SetupMasks` and `HasArabicJoining` are static for the USE shaper of phase 11. `apply_stch` keeps HarfBuzz's integer arithmetic over float positions (each division truncated), its sign is +1 (no negative scale here), and the copy count is capped one past `MaxLength`, so a stretch that would grow past the glyph cap fails through `Ensure`. `Shapers/ArabicFallback.cs` ports `hb-ot-shaper-arabic-fallback.hh`: per fallback feature the plan masks, a lookup (SingleSubst format 2 or LigatureSubst format 1, format 1 coverages, in HarfBuzz's stable glyph order) written into a GSUB table with no scripts or features and run by `LookupApplier.SubstituteSynthesized`, built once per plan (`Interlocked.CompareExchange`); HarfBuzz's quirk of keeping the components mapped before an unmapped one, which shifts later ligatures' components, is kept. The Windows-1256 lookups are not ported: HarfBuzz builds them only on Windows (`HB_WITH_WIN1256`), and no corpus case needs them. `Shapers/HebrewShaper.cs` ports `hb-ot-shaper-hebrew.cc` (the composition fallback while the plan has no GPOS `mark`, the patah/qamats + sheva/hiriq + meteg/below swap, GPOS only under `hebr`). The AOT check `Text/Shaping/Shapers` also names both shapers and shapes BEH BEH ALEF through joining and the fallback (no new check, counts unchanged); the shaping README lists the ported shapers.
- 2026-12-18 · phase 9 · For phase 13 (security review of phase 8's commit): a VariationIndex delta costs the store's region count per evaluation with no charge to the call's budget (`VariationDeltas` indexer), and `LayoutTable.FeatureOffset`'s scan of a FeatureVariations record's substitutions is linear and uncharged while a plan compiles; phase 13's `ShapingLimitsTests` and peak-input tests should bound both (a charge per region and per record scanned, or a per-font cache).
- 2026-12-18 · phase 9 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 24 of 24 (`arabic` 1 commit and 1 nightly row: 10 and 151 cases, `GPOS-5`'s VariationIndex deltas, the fallback shaping, `stch` and Hebrew diacritics among them), `test "FullyQualifiedName~Shaping|FullyQualifiedName~Darkraise.Tests.Aot"` on a fresh build 830 of 831, `CheckRegistryTests` 219 of 219, `tools/tool-tests.py tools/tests/test_unicode_generate.py` 10 of 10; with `Unicode`, `PortedFileHeader` and `Darkraise.Tests.Fonts` too 3,374 of 3,375 plus 3 of 3 on the framework host. The one failure each time is the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 10 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 10 · Fix of phase 9 (security review of its commit): with a joining pre-context and a run of only transparent characters, `ArabicShaper`'s post-context step called `UnsafeToConcat(-1, Len)` and indexed `Info[-1]`; HarfBuzz's unsigned loop from `UINT_MAX` does nothing there, so the step is now skipped without a previous glyph (`fix(shaping): guard the Arabic post-context step`, `ArabicShaperTests` failed before it).
- 2026-12-18 · phase 10 · Owner choice 4 (load fonts without hhea or hmtx): the font module refused an sfnt with no `hhea` or `hmtx` (`SfntTests` pinned it), so `in-house/indic-decompose/1` (indic, nightly) could not be shaped, where HarfBuzz's hmtx accelerator gives every glyph a default advance of half an em — because shaping as HarfBuzz does is asked 1, as owner choice 3 decided for fonts without outlines; not an exclusion; affects asked 1, `SfntFace` (such a face loads with a warning naming the missing table, `MetricsTable.None`, advances and left side bearings 0), the internal `FontFace.HasHorizontalMetrics`, `GlyphMetrics` (upem / 2 for such a face), the font README, `SfntTests.A_font_without_horizontal_metrics_loads_with_zero_advances` (replacing `A_required_table_may_not_be_missing`). TrueType phantom points of such a face take advance 0 where HarfBuzz's take the default; only a variable font's phantom deltas would show it.
- 2026-12-18 · phase 10 · Build decisions: the three Ragel machines are their `.hh` tables unchanged (`IndicMachine`, `KhmerMachine`, `MyanmarMachine`, origin the `.rl`), lifted by a scratch script, each with an action table that encodes the generated action switch in six forms (set `te`, found including, found excluding, found at `te`, by `act`, set `act`) for one driver, `SyllableMachine` (Ragel 6.10's flat-table exec loop over `ShaperCategory`, origin `hb-ot-shaper-indic-machine.hh`), which the USE machine of phase 11 can reuse. `Syllabic` ports `hb-ot-shaper-syllabic.cc` and `foreach_syllable`. `IndicShaper`, `KhmerShaper` and `MyanmarShaper` (with `MyanmarZawgyiShaper`) port their `.cc` files; HarfBuzz's Uniscribe-bug-compatible mode (`HB_OPTIONS`, off by default) is not ported. The vowel constraints (`VowelConstraints`, origin `hb-ot-shaper-vowel-constraints.cc`) moved here from phase 11 because Indic preprocessing calls them; they match the generated table's prefix-reduced sequences, which equals the generated switch. `hb_ot_layout_lookup_would_substitute` is ported (`LookupApplier.WouldSubstitute`, `SubstitutionLookups.WouldApply`/`CollectCoverage`, `ContextLookups.WouldApplyContext`/`WouldApplyChainContext`) with the accelerator's per-lookup coverage digest, built once per lookup and cached in `LayoutTable.GetLookupDigest`, because context formats 2 and 3 do not check the first glyph's coverage; `FeatureMap.GetFeatureStage` ports `get_feature_stage`. The AOT check `Text/Shaping/Shapers` was not extended (counts unchanged).
- 2026-12-18 · phase 10 · For phase 13: the lookup digest is collected without a charge to the call's budget, once per lookup and font (linear in the GSUB's coverage data); `ShapingLimitsTests` should bound or charge it.
- 2026-12-18 · phase 10 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 27 of 27 (`indic` 1 commit and 2 nightly rows: 36 and 278 cases, 151 Indic, 119 Khmer, 7 Myanmar and 1 Zawgyi among the nightly ones); with `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,378 of 3,379 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 11 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 11 · Build decisions: `UseMachine` holds `hb-ot-shaper-use-machine.hh`'s tables unchanged (origin the `.rl`), lifted by the same scratch script as phase 10's machines, and runs on `SyllableMachine`, which gained an overload over an index map: `find_syllables_use` feeds the machine only the glyphs HarfBuzz's iterator keeps (no CGJ, no ZWNJ whose next glyph other than CGJ is a mark), and a syllable found over the kept glyphs covers the original indexes from its first kept glyph to the next syllable's, so a skipped glyph joins the syllable before it and one before the first kept glyph keeps syllable 0, as in HarfBuzz. `UseShaper` ports `hb-ot-shaper-use.cc` (the pauses, the rphf and topographical masks, the Arabic joining plan of `ArabicShaper` for the joining USE scripts, `record_rphf`/`record_pref`, the repha and pre-base reordering, `_hb_clear_substitution_flags`); `ThaiShaper` ports `hb-ot-shaper-thai.cc` with its PUA fallback (run when the plan found no Thai GSUB script); `HangulShaper` ports `hb-ot-shaper-hangul.cc`, keeping the jamo feature in `GlyphInfo.ShaperPosition` (HarfBuzz's auxiliary byte) and reading a zero-width tone mark from the shaping metrics' advance. `ShaperSelection.For` maps all three, so every shaper kind now has its own shaper. The AOT check `Text/Shaping/Shapers` now requires a shaper of its own for every kind and shapes KO KAI SARA AM and an uncomposed Hangul L,V pair (no new check, counts unchanged); the shaping README lists every ported shaper, phase 10's included.
- 2026-12-18 · phase 11 · For phase 13 (security review of phase 10's commit): `IndicShaper`'s consonant-position update calls `WouldSubstitute` per base consonant without a charge to the call's budget or a cancellation check, and `ShapingBuffer.Sort`, which the Myanmar reordering uses on a syllable, is a quadratic insertion sort with no charge; HarfBuzz charges neither, but `ShapingLimitsTests` and the peak-input tests should bound both (a per-call cache of consonant positions by glyph, a charge per move).
- 2026-12-18 · phase 11 · done: the Check passed, `ShapingConformanceTests` (Release, both gates) 30 of 30 (`use` 1 commit and 2 nightly rows: 12 and 452 running cases, USE, Thai, Lao and Hangul among the nightly ones); with `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` (four new rows) and `Darkraise.Tests.Fonts` 3,381 of 3,382 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 12 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 12 · Build decisions (fallback): `FontFallback.SelectFont(cluster)` returns the font's index, or -1 for an empty cluster or one of default ignorables only (HarfBuzz's set, `UnicodeFunctions.IsDefaultIgnorable`), which keeps the font before it (the one after it at the start of a stretch). Mapping is `ShapingFont`'s nominal cmap, symbol remaps included; default ignorables need no glyph, so a ZWJ sequence takes the font that maps its emoji. With U+FE0F alone a colour font (a `COLR`, `CBDT`, `sbix` or `SVG ` table) is tried first at each of the two steps (all of the cluster, then its base), with U+FE0E alone a font without; with both or neither there is no preference. A composed character the font holds only decomposed counts as unmapped.
- 2026-12-18 · phase 12 · Build decisions (lines): items are shaped with their paragraph as context (`TextShaper.ShapeWithin` gained a context range), since HarfBuzz ignores `BeginningOfText` after pre-context; an item at its paragraph's start or end is shaped with `BeginningOfText` or `EndOfText`. A block's caps (D11) are those of `ShapingBudget`: glyphs, operations and metric work counted over all items, each cap the smallest of the fonts' limits, its floor once; `BreakLines` takes a fresh budget of the same size per call for its reshaping. Breaking is greedy: the last opportunity that fits by the items' own advances, stepping back while the line, cut and reshaped, is wider than asked (a tolerance of 1e-4 plus 1e-6 of the width for summation order). `Width` excludes the line's trailing white space (line break classes SP, ZW, BK, CR, LF, NL), which is what must fit; the line or paragraph separator that ends a line has no glyphs in its runs. A line piece is sliced from its item's run when both cuts start a cluster whose glyph is not `UnsafeToBreak`, else reshaped alone, so each line costs at most a few reshapes and the whole call stays linear in the text but for the step-back retries. `EndsInEmergencyBreak` marks a line cut between graphemes (`BreakClusters`) or left wider than asked (`Overflow`). `LineRun` also carries its `Width`. The AOT check `Text/Shaping` also lays out two paragraphs, wide and at width 0 (no new check, counts unchanged); the shaping README describes lines.
- 2026-12-18 · phase 12 · For phase 13 (security review of phase 11's commit): `ThaiShaper`'s NIKHAHIT decomposition calls `MergeOutClusters` back to the previous cluster, which rewalks a cluster that grows with each such character, and `UseShaper.ReorderSyllable` merges clusters and shifts glyphs per moved glyph, both uncharged to the call's operation budget and without a token check; `ShapingLimitsTests` and the peak-input tests should bound both (a charge per glyph walked or moved), with phase 11's Indic and Myanmar findings.
- 2026-12-18 · phase 12 · done: the Check passed, `test "FullyQualifiedName~Shaping.FontFallback|FullyQualifiedName~Shaping.TextBlock"` (Release, both gates) 22 of 22; with `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,403 of 3,404 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`); `CheckRegistryTests` ran the extended `Text/Shaping` check under the JIT.
- 2026-12-18 · phase 13 · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 13 · split: 13a (this commit) bounds the uncharged work and adds `ShapingLimitsTests`, `ShapingMalformedTests`, `ShapingCancellationTests` and `ShapingThreadingTests`; 13b adds the two fuzz targets with seeds, corpora and peak-input tests, `register.json`, `ci.yml`, the README samples and their tests, CLAUDE.md and the NativeAOT publish.
- 2026-12-18 · phase 13 · Owner choice 5 (skip over-long contexts, as HarfBuzz): A7 lists "a 65-glyph context" among the floods that fail with `ImageLimitExceededException`, but HarfBuzz 11.4.5 only skips a rule longer than `HB_MAX_CONTEXT_LENGTH` and goes on, as this port does — because failing would refuse fonts HarfBuzz shapes and change conformance output (R5) for a cap the text never reaches; not failing the call; affects A7 (that row is tested as skipped at 64 and applied at 65), `ShapingLimitsTests.A_context_longer_than_the_limit_is_skipped_as_HarfBuzz_skips_it`.
- 2026-12-18 · phase 13 · Build decisions (bounding): `ShapingBuffer.ConsumeOperations` checks the token every 4,096 operations, and now also charges the walks HarfBuzz leaves uncharged: each cluster merge (`MergeClusters`, `MergeOutClusters`: the glyphs walked, so Thai NIKHAHIT and the USE, Indic and Khmer reorderings are bounded through the merges that precede their moves), each `Sort` step (comparisons and moves, Myanmar), each would-substitute query (1 per lookup and subtable, a ligature or rule set's count before it is scanned, and a lookup digest's coverage entries when it is collected), a FeatureVariations substitution scan while the plan builds, and each GPOS VariationIndex delta (1 plus its list's region count). A ConditionValue delta is read once per index while the font is created (a per-call cache), so each store row costs its regions once; conditions check the token every 4,096. A context lookup that finds the operations spent now fails the call (D11) where HarfBuzz stops applying nested lookups and goes on; every conformance row still passes. The GDEF variation store is parsed under the table's own budget, `MaxSanitizeFactor` times its length (it was `FontLimits.Default`, whose 256 MiB a store's parse never reaches), so a store past it is left out with a warning.
- 2026-12-18 · phase 13 · Fixed (phase 6's sanitizer): `Sanitizer.Run` returned `sane ? data : null` typed as `ReadOnlyMemory<byte>`, so a failing table came back as an empty one through byte[]'s implicit conversion and `ShapingFont` never added its "damaged and was left out" warning (the table was still left out); found by `Up_to_32_bad_offsets_are_repaired_and_33_drop_the_table`.
- 2026-12-18 · phase 13 · Fixed (security review of phase 12's commit, two medium findings in `TextBlock.BreakLines`): a line's content end rescanned its trailing white space on every fit test, quadratic for a bracket followed by many spaces at width 0; each paragraph now keeps where each trailing-space run starts (`SpaceStart`), so the test is constant time (`A_bracket_and_a_long_run_of_spaces_break_in_linear_time`). A line too wide after reshaping stepped back one opportunity at a time, rebuilding the whole line each time; it now bisects the earlier opportunities for the last whose line fits (identical when a line's width grows with its end, as it does unless reshaping shrinks a longer line), each build's glyphs charged to the block's operation budget, the token checked per build. This departs from phase 12's "stepping back while the line is wider than asked".
- 2026-12-18 · phase 13 · 13a checked: the four new classes 31 of 31 (Release, both gates); `Shaping`, `Unicode`, `Darkraise.Tests.Aot`, `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,435 of 3,436 plus 3 of 3 on the framework host, the one failure the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- 2026-12-18 · phase 13 · 13b · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · phase 13 · Owner choice 6 (no glyph-count check in fuzz runs): D17 fails a run when "a glyph id passes the count", but HarfBuzz 11.4.5 passes a cmap's glyph through unchecked (`hb_ot_get_nominal_glyph`) and SingleSubst format 1 only masks to 16 bits, as this port does, so the check would fail correct output on the first mutated cmap — because R5 asks for HarfBuzz's output and the check would make both targets useless; the run instead fails a glyph placed at no number (a non-finite advance or offset); not bounding glyph ids in the module, which would change conformance output; affects asked 7 (A8), `TextRun.CheckRun`, the fuzz README.
- 2026-12-18 · phase 13 · Build decisions (13b): `TextRun.cs` holds what the two targets share: the cut `ShapingLimits` (`MaxOperationFactor` 1,024, `MaxMetricWork` 1,048,576), two fonts built in code (printable ASCII at 600 units; every code point to one glyph through a format 13 cmap, 1,000 units), and the checks. `text-shaping` loads face 0 under `FontRun`'s limits and runs each shaping step in its own try, so a documented refusal ends that step only, as HarfBuzz shapes each string whatever the one before did; its samples are the code points of eleven corpus cases, one per shaper (Arabic and Syriac both, Myanmar and Zawgyi both); the variation location is `FontRun.Settings`; the four cluster levels rotate over the texts; `FontFallback.SelectFont`'s -1 is accepted for a cluster of default ignorables only, as documented. `text-paragraph` keeps the whole input (no length cap) and gets budgets of its own, measured: a text of 524,288 code units asks the shaping buffer for about 114 bytes a code unit at once (60 MB, cap 64 MiB), 319 MB in all (cap 512 MiB) and 1.94 GB of heap (cap 4 GiB); `text-shaping` keeps the font targets' budgets. Synthetic seeds are written by `ShapingPeakInputs` with the tests' own table writers, not fontTools (not on the host), and every lookup type comes from the commit-gate `aots` fonts the campaign seeds from; the costliest inputs, measured in Release: 480 ms for `fuzz-worst.otf` (`FontPeakInputs`' variable TrueType font with a 3,000-record context and a cursive lookup), 1,334 ms for `fuzz-worst.txt` (262,144 one-letter paragraphs), the other candidates in `ShapingPeakInputs`' remarks. No `text-paragraph` LFS fetch: its seeds are its store's own. The README samples run on `noto-sans-ttf`, since the small Noto subset has no lowercase letters.
- 2026-12-18 · phase 13 · Fixed (found by this phase's acceptance run, from earlier epics of the wave): `FuzzHarnessAcceptanceTests.a1_list_prints_every_target_as_json` failed since the JPEG XL epic: its id list lacked `jxl-decode`, `jxl-jbrd`, `avif-decode`, `av1-frame`, `heic-decode` and `hevc-stream`, and its prefix pins lacked those targets and `jxl-header`'s and the metadata targets' `Darkraise.Imaging.Codecs.JpegXl` (since `084561a8a`); no Check of those phases ran the acceptance assembly. The list now equals `FuzzTargets.All` and each target's prefixes are pinned as it instruments them, the text targets' included.
- 2026-12-18 · phase 13 · done: the Check passed but for two failures outside the phase: `test "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"` (Release, both gates) 26,136 of 26,138 plus 14 of 14 on the framework host, the failures the known `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and the Timing test `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` (5.5 s alone against 4 s; the JPEG XL verify report records it); `FuzzHarnessAcceptanceTests` 54 of 54 after the fix above; `darkraise-aot`, published with NativeAOT under the memory cap, passes `--expect v128 --module Text/Unicode --module Text/Shaping` (5 of 5); the tool tests of the fuzz harness, fuzz floor, LFS, register, gates manifest and workflows 274 of 274. Not run here, the owner's: the 61-minute campaigns of `text-shaping`, `text-paragraph` and the three voided font targets (gate 4, A8) and the push run (gate 5).
- 2026-12-18 · Verify · Owner's files: `.superpowers/` (tool run logs, untracked).
- 2026-12-18 · Verify · Review: ten parts and gates 7 and 8 (`dforge:judge-opus`), 54 findings; judged 5 High, 9 Medium, 34 Low, 5 merged, 1 refuted (`2026-12-16-text-shaping.review.md`). Gate 7 failed in review. Fixed `d9abfe7eb`..`8c1c45cd2`: apply-time, deletion and reorder work charged (P03-F1, P06-F1, P07-F1, P08-F1, P05-F2, P05-F3), mark filtering sets exact (P05-F1; the phase 6 Log line misread HarfBuzz's accelerator, which holds exact sets), over-wide lines flagged or cut and block metrics shared (P09-F1, P09-F2), test rows (P07-F2, P09-F4, P09-F5, P09-F7), notices (P10-F2). A lookup's first subtable is paid by its walk or by the nested lookup's operation, so only the others are charged. The judge's confirmation: Highs fixed, gate 7 passes; P07-F2 and P09-F5 partial, P09-F4 not fixed (test gaps).
- 2026-12-18 · Verify · Owner's files: `.superpowers/` (tool run logs, untracked), as the session's prompt names them.
- 2026-12-18 · Verify · Test gaps closed in `8faecb959` (P07-F2: Myanmar sort, Khmer pre-base move, `stch` copies, Indic would-substitute; P09-F4: two CFF outlines of different length; P09-F5: one 65,535-link reversal, every offset checked), each row failing with its charge reverted; found on the way: a GSUB whose only script is DFLT sends Devanagari and Syriac to the default shaper, so those rows name `dev2` and `syrc`. The judge confirmed all three fixed and listed two Lows (`.review.md`); the comment width one fixed in the next commit.
