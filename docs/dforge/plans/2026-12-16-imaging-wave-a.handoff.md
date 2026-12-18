# Imaging wave A handoff 52 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand, `tools/build.sh`
  included (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout). Never two
  suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).
- Owner choice 2 (JPEG XL plan Log): the port divides exactly where djxl's AdjustQuantBias uses `rcpps`; synthetic
  VarDCT rows of the `vardct`, `filters` and `features` areas take peak 1e-4 (`AREA_LIMITS` in `tools/conformance/jxl_generate.py`,
  `areaLimits` in both `source.json`, the rows, `JxlCorpusFloorTests`). A later area whose XYB rows miss for the same
  cause joins it with its measured peak, logged on that line's pattern.
- Owner choice 3 (JPEG XL plan Log) is closed: bike and progressive pass since phase 9's patches.
- Owner choice 5 (JPEG XL plan Log) is carried out: `spot` is in the `animation` area and passes; the runner renders
  the reference's spot channels before comparing.
- Owner choice 4 (JPEG XL plan Log): the `colour` area's synthetic VarDCT rows take peak 1.3e-3 and RMSE 3e-5 (twice
  the largest measured; the PQ, HLG and DCI curves amplify owner choice 2's difference).
- Owner choice 6 (JPEG XL plan Log): the two fuzz stores hold copies of their seeds (no LFS include lines in `ci.yml`).
- Owner choice 7 (JPEG XL plan Log): serving serves a JPEG XL source under `jxl-decode`'s limits, 4,096 a side and
  3 frames, so its summed requests stay inside serving's 64 MiB BufferBudget.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `a852b7017`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-36 done. Phase 36 (JPEG XL phase 13) is
  `5c97445e5` (part a), `9a2af5bac` (libjxl's codestream box checks, `JxlMalformedTests`), `1adc41a8b` (EPF tables
  read once, Debug only), `3e13de841` (the two fuzz targets, stores, seeds, serving's JPEG XL seeds), `a852b7017`
  (README, CLAUDE.md, plan marks). Next: phase 37, the JPEG XL Verify (session 37): dforge:verifying on
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md`, report `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md`
  (D3: its `**Plan:**` line names the JPEG XL plan alone). Then phase 38, shaping phase 1.
- libjxl 0.11.2 source and tools: `~/.cache/darkraise-conformance/metadata-libjxl-source-ab38928f7f6248e2/libjxl-0.11.2`;
  `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`. Pillow 12.3 is installed.
- The HEIC and AVIF reports stay open until the owner accepts them.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader"   # phase 13's check, ~25,000 tests, about 7 minutes in Debug (background)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f -c Release "FullyQualifiedName~JxlDecodeTargetTests|FullyQualifiedName~JxlJbrdTargetTests|FullyQualifiedName~ServingTargetTests"   # peak inputs and their Timing bounds
timeout 900 python3 tools/tool-tests.py --jobs 4 tools/tests/test_workflows.py tools/tests/test_fuzz_floor.py tools/tests/test_register_sweep_2_acceptance.py tools/tests/test_register_sweep_3_acceptance.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 13 whole: its check passed in Debug (24,952 of 24,980, 27 skipped; the README sample after a formatting fix,
  rerun alone); the Release run of both fuzz targets' and serving's tests passed 125 of 125, the Timing bounds included;
  the workflow, register, fuzz-floor, LFS and nightly tool tests passed (231); gates 1, 3 and 12 held.
- Peak inputs measured in Release (figures in the targets' remarks and the JPEG XL plan's Log): `jxl-decode` 2.6 s,
  2.37 GB requested (budgets 4 GiB and 5 GiB); `jxl-jbrd` 93 ms, 7.0 MB; serving's `jxl-peak.jxl` 0.1 s, 56 MB.

## Not verified

- Gates left to CI (D4: the owner pushes): push run (5, with 15 and 16), scene budgets (13, `ci.yml` changed), the
  five fuzz campaigns of D17 plus `metadata-read`, `metadata-rewrite` and `xmp` (4), the branch nightly (6, 10, 14).
  No campaign has run on either new target; a campaign could still find an Overcap the peak inputs did not reach.
- As handoff 50: the JPEG XL corpora, `JpegXlChecks` and the `simd Jxl*` checks have not run on CI or Arm; noise with a
  preview frame has no row; everything the HEIC and AVIF reports leave to CI.
- The background security review of this session's commits had not reported when the note was written.

## Gaps against the ask

- As handoff 50 (HEIC real-device files and nightly set; JPEG XL preview only synthetic, XYB ICC synthesis, owner
  choices 2 and 4, modular YCbCr and tone mapping not built, patch work bounded only as libjxl bounds it).
- Owner choice 6: A8's "LFS include lines" are not added; the seeds are copied into the stores instead.
- Owner choice 7: serving's JPEG XL peak input is three frames, not serving's 64-frame default.

## Gotchas



- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests.Layering`. Wide
  filters also fail on unfetched LFS objects: read failures by cause.
- `tools/test.sh` takes `|`-separated `FullyQualifiedName~` alternatives only: an `&` or `DisplayName~` term matches
  nothing ("no test matched").
- A background security review runs after each commit and reports in the session: address its findings (phase 9's
  splines took two rounds) in commits of their own.
- `grayscale_public_university` takes over a minute in Debug (EPF over 2880x1620); bike and progressive several
  minutes. A test run past 120 s moves to the background; wait for its notification, don't poll.
- The ported-file header is exactly five lines: a "with X of Y" note goes in the class comment, not the Version line.
- D5 is easy to break: `ImageInfo.IccProfile` is always the file's own description; only `ImageHeader.IccProfile`
  follows the delivered rows. `JxlProfileTests` catches a change.
- djxl's default PNM/PNG output of an XYB image with an ICC profile goes through its CMS; pass `--color_space=…` to
  compare with the codec's integer output. Its npy output is the corpus's reference form (`djxl x.jxl x.npy`).
- To test whether a peak miss is owner choice 2's cause, swap AdjustQuantBias's `1.0f / quant` (`VarDct/JxlQuantizer.cs`)
  for `System.Runtime.Intrinsics.Vector128.ToScalar(System.Runtime.Intrinsics.X86.Sse.ReciprocalScalar(System.Runtime.Intrinsics.Vector128.CreateScalar(quant)))`,
  run the theory, and restore the file.
- No numpy on this host: parse npy with `struct` and `array`. `dotnet-dump` is in `~/.dotnet/tools`.
- The AOT check count is pinned in five places: four `--minimum-expected-checks` lines in
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(212, …)`).
- A new JPEG XL lane member that touches a vector goes into `SimdGuardTests.JxlLaneMembers`; a new kernel is a generic
  body over `IJxlLane<T>` with a `simd` check in `SimdChecks.JpegXl.cs`.
- A NativeAOT publish: `TMPDIR` on the root disk (the session scratchpad), under the memory cap, one at a time;
  `darkraise-aot --module Imaging/Codecs/JpegXl` runs the 18 JPEG XL checks in seconds.
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist.
- Commands that `cd` into a subfolder move the session's working directory; give `tools/test.sh` and `tools/build.sh`
  calls a leading `cd` to the checkout.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json`, which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.
- `tools/fuzz/run.py` reads `--seeds` directories flat (non-recursive): a corpus that keeps cases in folders seeds nothing.
- `ServingTargetTests` asserts `jxl-header` directly precedes `serving` in `FuzzTargets.All`; D19 anchors the new
  targets after `JpegDecodeTarget`, and `PngDecodeTargetTests.Ids` pins the whole order.
- A new `ci.yml` seed line needs its twin in `tools/tests/test_workflows.py` (the `seeds` list near line 980).
- The cancellation survey of every corpus case's checkpoints is in `JxlCancellationTests`' choice of rows; a JPEG XL
  test that needs a site per case can reuse it.

- In Debug every read of a `static ReadOnlySpan<int/float/ushort>` constant-data property allocates (Release does not);
  a hot loop reads it into a local first. The `jxl-decode` peak takes about 65 s in Debug, so its budget test uses a
  4-minute deadline.
- `dotnet run --file <x>.cs` with `#:project tests/Darkraise.Imaging.Testing/...csproj` runs scratch measurements
  against the fuzz targets (`FuzzTargets.Find`, `FuzzOracle.Evaluate`); add `#:property PublishAot=false` and
  `EventSourceSupport=true` for an EventListener.
- An adjacent finding for the owner, not fixed (D19 keeps other lanes' lines): the imaging README's intro and
  namespace row do not list AVIF and HEIC.

## Next

1. Phase 37: dforge:verifying on `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` (one `dforge:judge-opus` review of the
   diff, gates 7 and 8 judged, gates 1-3 and 12 run, CI gates reported as left to CI), report
   `docs/dforge/plans/2026-12-16-jpeg-xl-decode.verify.md` with a row for every asked item and owner choices 1-7.
