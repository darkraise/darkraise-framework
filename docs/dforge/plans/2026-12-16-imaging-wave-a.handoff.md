# Imaging wave A handoff 47 — 2026-12-18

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
- Owner choice 5 (JPEG XL plan Log): the `spot` row joins phase 10's check (its second layer is a cropped, blended
  frame); phase 10's runner must render the reference's spot channels (the suite decodes with `--norender_spotcolors`)
  before comparing, since D4 renders them.
- Owner choice 4 (JPEG XL plan Log): the `colour` area's synthetic VarDCT rows take peak 1.3e-3 and RMSE 3e-5 (twice
  the largest measured; the PQ, HLG and DCI curves amplify owner choice 2's difference).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `54a44bc39` (splines, spot), `554b6fd15` (patches, reference frames), `b60193fd7` (noise), `5123a1ec8` (features
  limit), `bff399f7e` (upsampling); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-32 done (32 = JPEG XL phase 9). Next is phase 33,
  JPEG XL phase 10 (animation, layers, preview), session 29 of the plan's list (session 28 unused; the run's cap is
  planned plus three).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What decodes now (`Frames/JxlFrameDecoder.cs`, `RefuseWhatIsNotBuilt` lists it): a still image whose frames before the
  displayed one are LF frames or reference-only frames (any size); modular frames without a colour transform or in XYB;
  VarDCT frames in XYB, YCbCr (any subsampling) or without a transform, with Gaborish, EPF, passes, LF-frame DC; patches
  (`Frames/JxlPatches.cs`, `JxlBlending.cs` = PerformBlending), splines (`JxlSplines.cs`), noise (`JxlNoise.cs`,
  `Render/JxlNoiseStage.cs`), upsampling of colour and extra channels (`Render/JxlUpsamplingStage.cs`), spot colours
  (`Render/JxlSpotStage.cs`). `JxlDecoderState` holds the LF frames, the four reference slots (`JxlReferenceFrame`) and
  the frame index (`JxlFrameIndex`, noise seeds). A frame that can be referenced is saved before or after its colour
  transform as it signals (`Save`); after-transform saving runs `FromLinear` first, as PreparePipeline does.
- Still refused, for phase 10: animation (`JpegXlCodec.DecodeFrame`'s `IsStill`), crops of displayed frames and every
  blend mode but Replace (`RefuseWhatIsNotBuilt`). Frame blending reuses `JxlBlending.Perform` (blending.cc's
  PerformBlending; stage_blending.cc maps `JxlBlendMode` onto the patch modes); the reference slots are already kept.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlAnimationConformance|FullyQualifiedName~JxlUninitialised|FullyQualifiedName~Aot"   # phase 10's check (JxlAnimationConformanceTests and JxlUninitialisedTests do not exist yet)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlFeatureConformance|FullyQualifiedName~JxlFilterConformance"   # phase 9's rows with bike and progressive (spot waits, owner choice 5)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Imaging.Tests.Architecture"   # whole JPEG XL suite and guards, 816 tests, several minutes (run it in the background)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 9 / wave phase 32: the whole JPEG XL suite with registry, AOT, origin and architecture tests, 816 tests,
  failures only the three known ones and `spot` (owner choice 5). Every other `features` row passes: the four
  upsampling rows (the three synthetic ones within owner choice 2's extended limit, measured 3.5e-5 to 4.0e-5, all
  under 3.815e-6 with `rcpss` swapped in), `noise`, `patches`, `patches_lossless`; bike and progressive pass in
  `JxlFilterConformanceTests`. Splines: a temporary first-frame test of `animation_spline` met its limits and missed by
  0.95 with the drawing off (removed). `test_conformance_values.py` and `JxlCorpusFloorTests` pass. Gates 1, 3, 12 pass.

## Not verified

- The JPEG XL corpora and `JpegXlChecks` (201 checks; phase 9 added none, its Changes line names none) have not run on
  CI or under NativeAOT. The five pinned counts are 201.
- The spot stage has no passing row yet (owner choice 5). Noise with a preview frame before it (the frame index counts
  every frame header as InitFrame does) has no row.
- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14).

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2 of that plan); `hevc-jctvc`
  excludes seven zips.
- JPEG XL: no preview case exists yet (phase 10 must build one or report the gap). `JxlIccProfiles.Create` returns
  null for the XYB colour space (logged). Owner choice 2 loosens D16's synthetic VarDCT peak to 1e-4 (vardct, filters,
  features) and owner choice 4 the `colour` area's peak and RMSE (`gap` rows for A1 and A5 in the report name them).
  Owner choice 5 moves `spot` to phase 10's check. Modular YCbCr frames and tone mapping are not built (phase 8 Log).
  The patch dictionary's work is bounded only as libjxl bounds it (phase 9 Log, for phase 13).

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests.Layering`. Wide
  filters also fail on unfetched LFS objects: read failures by cause.
- Since phase 9 bike and progressive decode fully: a run with `JxlFilterConformance` takes several minutes in Debug (EPF
  over large frames). A test run past 120 s moves to the background; wait for its notification, don't poll.
- The ported-file header is exactly five lines: a "with X of Y" note goes in the class comment, not the Version line.
- D5 is easy to break: `ImageInfo.IccProfile` is always the file's own description; only `ImageHeader.IccProfile`
  follows the delivered rows. `JxlProfileTests` catches a change.
- djxl's default PNM/PNG output of an XYB image with an ICC profile goes through its CMS; pass `--color_space=…` to
  compare with the codec's integer output. Its npy output is the corpus's reference form (`djxl x.jxl x.npy`).
- To test whether a peak miss is owner choice 2's cause, swap AdjustQuantBias's `1.0f / quant` (`VarDct/JxlQuantizer.cs`)
  for `System.Runtime.Intrinsics.Vector128.ToScalar(System.Runtime.Intrinsics.X86.Sse.ReciprocalScalar(System.Runtime.Intrinsics.Vector128.CreateScalar(quant)))`,
  run the theory, and restore the file.
- To check one frame of an animated row before phase 10, a temporary environment switch in `DecodeFrame` (skip
  `IsStill`, stop after the first decoded frame) and in `JxlConformance.Check` (compare frame 0 only) worked; remove both.
- No numpy on this host: parse npy with `struct` and `array`. `dotnet-dump` is in `~/.dotnet/tools` (stack of a slow
  test: `dotnet-dump collect -p <pid>` then `analyze -c "clrstack -all"`).
- The AOT check count is pinned in five places: four `--minimum-expected-checks` lines in
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(201, …)`).
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json`, which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.

## Next

1. Read JPEG XL plan phase 10, write `JxlAnimationConformanceTests` over `Rows("animation")` and run it with `spot`
   to list each refusal; then port stage_blending.cc (crops, blend modes onto `JxlBlending.Perform`, the reference
   slots as sources), coalescing of zero-duration layers into displayed frames, `DecodeFrames`, cleared planes
   (`JxlUninitialisedTests`), the runner's spot rendering for `spot`, and the preview.
