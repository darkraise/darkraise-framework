# Imaging wave A handoff 70 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `feat(shaping): bound uncharged work, test limits` (50a); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-49 done; phase 50 (shaping phase 13) split, 50a
  committed; next 50b (session 63), then phase 51 (shaping Verify).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-12 done, 13a done (its Log: split, owner choice
  5, bounding decisions, the sanitizer fix, the TextBlock fixes). Next 13b: the fuzz targets `fuzz.text-shaping` and
  `fuzz.text-paragraph` (D17) in `tests/Darkraise.Imaging.Testing/Fuzzing/` with `FuzzTargets.All` after the font
  targets, `fuzz/text-*` stores (seeds incl. `seeds/fuzz-worst.<otf|txt>`, a 16-entry `corpus/`, dictionary if any,
  `campaigns.jsonl`, `repros/`), `register.json` after `fuzz.font-charstrings`, `ci.yml` seed and LFS lines after the
  `font-charstrings` lines of both blocks (and `tools/tests/test_workflows.py` if it pins them), the target id lists in
  `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` and
  `tests/Darkraise.Acceptance.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs`, peak-input tests (as
  `tests/Darkraise.Tests/Fonts/FontTargetTests.cs` with `FontPeakInputs`), `ReadmeUnicodeTests` and
  `ReadmeShapingTests` with samples tagged `bidi`, `line-breaks`, `shaping`, `lines` in the two READMEs (pattern:
  `tests/Darkraise.Tests/Fonts/ReadmeFontTests.cs`), CLAUDE.md's `Text` lines, then the phase Check and `darkraise-aot`
  published with NativeAOT, `--module Text/Unicode --module Text/Shaping`.
- 13a's test support: `tests/Darkraise.Tests/Shaping/LayoutTables.cs` writes GSUB/GPOS tables (`Table`, `Coverage`,
  `Single`, `Multiple`, `Context`, `Cursive`); `ShapingLimitsTests.Shape`, `.Font`, `.Gsub`, `.Gdef` and
  `.VariableFont` are internal helpers; `ShapingConformanceTests.Check(c, fonts)` and `.AddFont` shape one corpus case
  against a font dictionary of one's own.
- Owner choices taken in this run (shaping plan Log): 1, 2, 3, 4 and 5.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`;
  `hb-shape-fuzzer.cc` (D17's model) is under `test/fuzzing/`.
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/`
  (git-ignored); the corpus loader is `tests/Darkraise.Tests/Shaping/ShapingCorpus.cs`.

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping"
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Darkraise.Tests.Fonts"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -E DARKRAISE_CONFORMANCE_GATES=commit,nightly -- timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-class "Darkraise.Tests.Shaping.ShapingConformanceTests"   # about 7 s after a build
python3 tools/conformance/generate.py shaping-nightly --materialize tests/assets/verification/conformance/shaping-nightly
git lfs pull --include "tests/assets/verification/conformance/unicode/**,tests/assets/verification/conformance/shaping/**"
csharpier format <files>
```

## Done and checked

- Shaping phase 13a: the four new classes 31 of 31 (Release, both gates); `Shaping`, `Unicode`, `Darkraise.Tests.Aot`,
  `PortedFileHeader` and `Darkraise.Tests.Fonts` 3,435 of 3,436 plus 3 of 3 on the framework host, the one failure the
  known `ModuleGuardTests` one. A7's rows are tested but for owner choice 5 (the 65-glyph context is skipped, as HarfBuzz).
- The two medium findings of the security review of phase 12's commit (`TextBlock.BreakLines`) are fixed and logged.
- Shaping phases 1-12: as the shaping plan's Log records with their checks.

## Not verified

- `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.
- No test of its own for: the Arabic `stch` path past the glyph cap, the 16-bit attachment-chain guards, long mark runs,
  the GDEF blocklist, and the charges of the Indic consonant positions, the Myanmar sort, Thai NIKHAHIT and the USE
  reordering (bounded through the operation budget; 13b's peak-input tests and fuzzing should reach them).
- The bisecting step-back of `BreakLines` is exercised only by the existing reshaping tests (one step).
- `darkraise-aot` was not published with NativeAOT here (13b does).
- A face without `hhea`/`hmtx` gives TrueType phantom points advance 0 where HarfBuzz uses upem / 2 (variable fonts only).
- USE shaping is exercised only through the corpus; no hand-written `UseShaper` test.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar, thai and hangul shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1). A7's 65-glyph-context row is met as skipped, not
  failed (owner choice 5).
- The `font-sfnt`, `font-woff2` and `font-charstrings` fuzz campaigns are void since phase 5; the retake after phase 13
  covers them (the owner's push and nightly).

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
  To iterate, build `tests/Darkraise.Tests` and run its executable with `--filter-class` (several allowed) or
  `--filter-method "*Name*"` under the cap: seconds instead of minutes.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` and
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`).
- A `cd` inside a Bash call persists to later calls; use absolute paths or `cd` back to the repository root.
- A new file under `src/Darkraise/Text/Fonts` must be named in `tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs`
  (`FontTargetTests`); a new ported file needs a `PortedFileHeaderTests` row.
- `ShapingBuffer` needs `Metrics = new GlyphMetrics(font, token)` wherever one is made; `ConsumeOperations` now throws
  past the cap and checks the token every 4,096.
- `cond ? readOnlyMemory : null` converts null through byte[] to an empty memory: cast the null to the nullable type.
- Vertical metrics without `vhea`: the fallback ascender is half an em (HarfBuzz's), not hhea's.
- `MetricWork` checks the token at its first charge, then every 4,096 units: a short run sees a late cancel only at the
  next check.
- `tools/unicode/generate.py` changes need `tools/tests/test_unicode_generate.py`'s output count raised, and
  `UnicodeDataSizeTests` holds the tables within 5 % of 138,219 bytes (142,557 now).
- An internal overload of a public method named in a `cref` makes the cref ambiguous (CS0419): give it another name.
- No uharfbuzz, fontTools or hb-shape on the host: inspect fonts with a short `struct` parser in the scratchpad.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed. A csharpier hook reformats files on write.

## Next

1. Shaping phase 13b: read `tests/assets/verification/fuzz/README.md`, `docs/dforge/gates.md` gate 4,
   `FontSfntTarget.cs`/`FontRun.cs`, `FontTargetTests.cs` with `FontPeakInputs.cs`, and `ReadmeFontTests.cs`; then
   write the two targets, their stores and registrations, the peak-input tests, the README samples and tests, and the
   CLAUDE.md lines.
2. Run the phase Check (`test "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|
   FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"`, Release, both gates) and publish `darkraise-aot` with
   NativeAOT under the cap (`--module Text/Unicode --module Text/Shaping`).
3. Mark phase 13 (wave phase 50) done in both plans with its Log line and commit; the campaigns of gate 4 and the push
   run are the owner's (the run never pushes), so Verify reports them as not run.
