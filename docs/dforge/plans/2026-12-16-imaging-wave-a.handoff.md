# Imaging wave A handoff 71 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `test(shaping): add text fuzz targets and samples` (`c4df0ef9f`, phase 13b); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-50 done; next phase 51, the shaping Verify
  (session 64), then the wave Verify (session 65).
  AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`: phases 1-13 done (its Log: owner choices 1-6, build
  decisions, fixes). Its Verify runs dforge:verifying: review of the epic's diff against the plan, the long gates once,
  and the report `docs/dforge/plans/2026-12-16-text-shaping.verify.md`.
- 13b's test support: `tests/Darkraise.Tests/Shaping/ShapingPeakInputs.cs` writes the text targets' seeds and peak
  inputs (measurements in its remarks); `TextTargetTests` measures them; `tests/Darkraise.Imaging.Testing/Fuzzing/TextRun.cs`
  holds the targets' limits, fonts built in code and checks.
- HarfBuzz 11.4.5 sources: archive
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`.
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

- Shaping phase 13b: `test "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader"`
  (Release, both gates) 26,136 of 26,138 plus 14 of 14 on the framework host, the two failures the known ones above;
  `FuzzHarnessAcceptanceTests` 54 of 54; `darkraise-aot` published with NativeAOT passes `--expect v128 --module
  Text/Unicode --module Text/Shaping` (5 of 5); tool tests of the fuzz harness, fuzz floor, LFS, register, gates
  manifest and workflows 274 of 274.
- The text targets' costliest inputs, measured in Release: 480 ms (`text-shaping`) and 1,334 ms (`text-paragraph`),
  against the campaign's 20 s.
- Shaping phases 1-13a: as the shaping plan's Log records with their checks.

## Not verified

- No fuzz campaign ran: `text-shaping`, `text-paragraph`, and `font-sfnt`, `font-woff2`, `font-charstrings` (void since
  phase 5) need their 61-minute campaigns at the branch head (gate 4, A8): the owner's push and nightly.
- The push run (gate 5): A9's `Test (4/4)` time and A10's AOT checks on CI.
- `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.
- A face without `hhea`/`hmtx` gives TrueType phantom points advance 0 where HarfBuzz uses upem / 2 (variable fonts only).
- USE shaping is exercised only through the corpus; no hand-written `UseShaper` test.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar, thai and hangul shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1). A7's 65-glyph-context row is met as skipped, not
  failed (owner choice 5). D17's glyph-count check is replaced by a finite-position check (owner choice 6).

## Gotchas

- `tools/test.sh` prints only the names of failed tests; details are in the newest `.superpowers/run/test-core-*.log`.
  To iterate, build `tests/Darkraise.Tests` and run its executable with `--filter-class` (several allowed) or
  `--filter-method "*Name*"` under the cap: seconds instead of minutes.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and the Timing test
  `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` (4.4-5.5 s against 4 s; the JPEG XL verify report has it).
- `tools/test.sh` runs `Darkraise.Acceptance.Tests` only when an alternative of the filter contains `acceptance`: add
  `|FullyQualifiedName~Acceptance` (or run `"FullyQualifiedName~FuzzHarnessAcceptance"`) when a change touches what an
  acceptance test pins.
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

1. Wave phase 51: run dforge:verifying on the shaping plan (`docs/dforge/plans/2026-12-16-text-shaping.md`): review its
   diff from the epic's first commit, the gates the plan names, and write `2026-12-16-text-shaping.verify.md`; mark
   phase 51 in the wave plan.
2. Then session 65: the wave Verify (D6).
