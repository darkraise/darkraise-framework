# Imaging wave A handoff 72 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, `--disable-build-servers`, an explicit
  timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `docs(shaping): cover the text fuzz stores' copies` (`8c1c45cd2`); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-50 done; phase 51 (the shaping Verify) is in
  progress; then the wave Verify (D6). AVIF, HEIC and JPEG XL each have a verify report and stay open until the owner
  accepts it.
- Shaping plan `docs/dforge/plans/2026-12-16-text-shaping.md`, Verify under dforge:verifying. The epic's diff is
  `261c2f9ae..` (base: the commit before `acd076cf0`). Done this session:
  - Review: ten parts plus gates 7 and 8, 54 findings, judged, in `docs/dforge/plans/2026-12-16-text-shaping.review.md`
    (findings, rulings, and the judge's confirmation of the fixes). The per-part files and rulings are also in
    `.dforge/shaping-review/` (git-ignored).
  - Fixes `d9abfe7eb`..`8c1c45cd2`: all 5 High and 9 Medium. The confirmation leaves three test gaps open:
    - P07-F2 (partial): no row for the Myanmar sort, the Khmer moves, `stch`, or the Indic would-substitute charge.
    - P09-F4 (not fixed): `ShapingLimitsTests.A_vertical_run_over_a_CFF_font_without_VORG_stops_at_the_metric_work_cap`
      still passes with the CFF bounds charge removed, because a font without VORG pays two flat metric charges first
      (`FontInstance.cs:110`, `:116`).
    - P09-F5 (partial): `Cursive_chains_over_65_536_glyphs_finish_on_a_small_stack`'s YOffset assertion shows only that
      the lookups ran, not that the chains were resolved.
  - Gates: 1 fails (`master` has 28 commits the branch lacks: the data findings sweep and fuzz ledger lines; the run never
    merges, the owner does); 2, 3 and 12 pass (`ratchet: held (base 46a89b3)`, `conformance pending: none`). Gate 7
    passes after the fixes, gate 8 passes (review).
- HarfBuzz 11.4.5 sources: extracted at `/var/tmp/claude/claude-0/s/644725805500/scratchpad/hb/harfbuzz-11.4.5`
  (may be gone after a reboot); the archive is
  `~/.cache/darkraise-conformance/0f052eb4ab01d8bae98ba971c954becb32be57d7250f18af343b1d27892e03fa-harfbuzz-11.4.5.tar.xz`.
- Nightly shaping fonts are materialized in `tests/assets/verification/conformance/shaping-nightly/cases/` (git-ignored).

## Commands

```bash
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~Shaping|FullyQualifiedName~Unicode|FullyQualifiedName~Fuzz|FullyQualifiedName~Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Darkraise.Tests.Fonts"
DARKRAISE_CONFORMANCE_GATES=commit,nightly tools/test.sh --project core -c Release "FullyQualifiedName~FuzzHarnessAcceptance"
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1200 dotnet build tests/Darkraise.Tests/Darkraise.Tests.csproj -c Release -m:2 --disable-build-servers -nologo -v q
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -E DARKRAISE_CONFORMANCE_GATES=commit,nightly -- timeout 900 tests/Darkraise.Tests/bin/Release/net10.0/Darkraise.Tests --filter-namespace "Darkraise.Tests.Shaping"   # 10 s after a build
export AOT_OUT=$(mktemp -d -p /var/tmp); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'; "$AOT_OUT/darkraise-aot" --expect v128
python3 tools/tool-tests.py tools/tests/test_unicode_generate.py tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py
csharpier format <files>
```

## Done and checked

- Every new test of this session (`ShapingWorkTests`, `MarkFilteringSetTests`, `TextBlockTests.A_line_wider_than_asked_is_an_emergency_break`,
  `TextBlockTests.A_block_reads_each_glyph_s_metrics_once`) failed with its source fix reverted and passed with it.
- `Darkraise.Tests.Shaping` namespace (Release, both gates): 613 of 613 after the charges; the changed classes pass
  at `87d659bce` (`ShapingWorkTests` 10, `KernTableTests` and `ShapingLimitsTests` 25); notice tests 6 of 6.
- The judge's confirmation: the new charges never trip on valid long text (Noto Nastaliq Urdu and Amiri on Persian need at
  most about 306 operations a character against 4,096).

## Not verified

- The broad test line above has not run since the fixes; run it once (gate evidence for the report).
- The NativeAOT publish and `darkraise-aot` after the fixes: run it once.
- No fuzz campaign ran (gate 4: `text-shaping`, `text-paragraph`, and the font targets `font-sfnt`, `font-woff2`,
  `font-charstrings`, whose campaigns phase 5 voided), nor the push run (gate 5, with A9's `Test (4/4)` time and A10's
  AOT checks), the nightly (gates 6, 14) or scene budgets (gate 13): all on CI, the owner's push.
- `ConditionValue` and the and, or and not FeatureVariations conditions have no corpus case.

## Gaps against the ask

- JPEG XL, HEIC and AVIF reports' open items as their reports list them (owner).
- Shaping: hebrew, khmer, myanmar, thai and hangul shapers have only nightly cases; OpenType `kern` format 2 and Apple
  format 3 are covered by `KernTableTests` only (owner choice 1). A7's 65-glyph-context row is met as skipped (owner
  choice 5). D17's glyph-count check is replaced by a finite-position check (owner choice 6).

## Gotchas

- `tools/test.sh` prints only failed test names; details are in the newest `.superpowers/run/test-core-*.log`.
- Known failures: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and the Timing test
  `JxlDecodeTargetTests.Worst_seed_runs_within_the_bound` (the JPEG XL report has it).
- A mutation check: `git diff -- <files> > patch`, `git checkout HEAD -- <files>`, build, run, `git apply patch`; never
  `git stash` (shared with other worktrees).
- The kern table's value is split across the pair (`(460, 0), (480, -50)` for -100), as HarfBuzz's kern machine does.
- Thai SARA AM floods only at the monotone cluster levels; at `Characters` nothing merges.
- `src/Darkraise` runs `latest-recommended` analyzers as errors; `docs/dforge` needs `git add -f`; commit with explicit
  paths and check `git show --stat HEAD`. `fd` is not installed. A csharpier hook reformats files on write.

## Next

1. Close the three test gaps (P09-F4: a row the CFF bounds charge alone decides, e.g. with `MaxMetricWork` above the two
   flat charges; P09-F5: compare the long run's offsets with a short run's, or check a resolved chain's values; P07-F2:
   rows for the Myanmar sort, Khmer moves, `stch` and the Indic would-substitute charge), each checked by reverting its
   charge; commit; then the broad test line, the FuzzHarnessAcceptance run, the AOT publish and the tool tests, once.
2. Write `docs/dforge/plans/2026-12-16-text-shaping.verify.md` (dforge:verifying's template, `## Choices made for the
   owner` with owner choices 1-6 of the shaping Log, every asked item 1-7 a row, the gates above, the review), delete
   nothing but this note's shaping parts, mark wave phase 51 done, and hand off to session 65: the wave Verify (D6).
