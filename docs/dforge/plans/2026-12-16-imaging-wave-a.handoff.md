# Imaging wave A handoff 44 — 2026-12-18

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
  VarDCT rows of the `vardct` and `filters` areas take peak 1e-4 (`AREA_LIMITS` in `tools/conformance/jxl_generate.py`,
  `areaLimits` in both `source.json`, the rows, `JxlCorpusFloorTests`). A later area whose XYB rows miss for the same
  cause joins it with its measured peak, logged on that line's pattern.

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `b2c1de168` (the filters' scratch planes charged to `JxlDecodeBudget`, from a security review of part 7a) and
  `f94c61615` (part 7a); nothing pushed. Stage scratch buffers go through the budget and are released after use.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-29 done (29 = JPEG XL phase 6, `594b42e9d`);
  phase 30 (JPEG XL phase 7) is `(building from 594b42e)` in both plans. Part 7a (Gaborish, EPF) is committed; 7b is
  next, session 24 (sessions run one behind the plan's list since phase 29 took three; the run's cap is planned plus
  three).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- How VarDCT decodes now (`Frames/JxlFrameDecoder.cs`): section 0 `JxlVarDctFrame.ReadDcGlobal` then the modular
  global info; each DC group `DecodeDc`, modular DC, `DecodeAcMetadata`; `FinishDc` (smoothing); section 1 + nDc
  `ReadAcGlobal`; each AC group `JxlGroupDecoder.Decode` into whole-frame padded XYB planes, then the modular AC group;
  `JxlVarDctFrame.Render` crops, runs Gaborish and EPF (whole frame, mirrored borders, `JxlStageBorders`), then
  `JxlXybStage` and `JxlFromLinearStage`; gray keeps plane 0. `JxlModularFrame` codes no colour channel for VarDCT and
  decodes the VarDCT streams through `DecodeStream`. Refusals in `RefuseWhatIsNotBuilt`: VarDCT only 4:4:4 XYB, one
  pass, no features, upsampling, crop, blending; encoding not ICC, RGB with sRGB primaries or gray, D65, sRGB or linear
  transfer; filters refused on modular frames; one frame only in `JpegXlCodec` ("animation and layers").
- What the `filters` rows still need (from the 7a run): `synth-lf-frame-1`/`-2` and `progressive` (LF frames:
  `kUseDcFrame`, a DC frame at `dc_level` saved and used as the DC; passes; TOC permutation), `bike` (several frames:
  the codec refuses any file with more than one frame, so check whether bike's extra frames are LF frames or
  reference frames), `bicycles` (XYB modular frames with squeeze: `ModularImageToDecodedRect`'s XYB branch, factor
  `DCQuants()[c]`, channels swapped, `MultiplySum` for B), `grayscale` (an ICC gray encoding, phase 8 territory: check
  whether phase 7's check lists it — it names bike, bicycles, opsin_inverse, progressive, grayscale_jpeg's pixels and
  the LF frame cases), `grayscale_jpeg` and `jbrd-grayscale` (JPEG recompressed frames: "grayscale_jpeg's pixels (one
  channel, no YCbCr)" per the phase's check). `opsin_inverse` is in another area: find it with
  `JxlCorpus.InArea("filters")` rules or its features.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlFilterConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"   # phase 7's check
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlVarDctConformance|FullyQualifiedName~JxlCorpusFloor|FullyQualifiedName~JxlModularConformance|FullyQualifiedName~JxlModularCoreConformance"   # regressions
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~PortedFileHeader|FullyQualifiedName~JpegXlOrigin|FullyQualifiedName~Imaging.Tests.Architecture|FullyQualifiedName~ModuleGuard"   # guards
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Part 7a (`f94c61615`, `767a7ded0`): `~JxlFilterConformance|~JxlVarDctConformance|~JxlCorpusFloor` 22 tests,
  `synth-gaborish`, `synth-epf-3`, the four `vardct` rows and the corpus guards pass, eight failures at unbuilt
  features (listed above); guards 80 tests, only the known failures; `test_conformance_values.py` 13 of 13.
- Phase 6 / wave phase 29 (`594b42e9d`, `ce419b947`): the phase check 473 tests and `~Darkraise.Tests.Aot|~JxlIdentify`
  364 tests, only known failures; all four `vardct` rows within limits; the AOT VarDCT check passes under the JIT;
  modular regression 267 tests, only the known failure; gates 3 and 12 pass; the branch contains `master`.

## Not verified

- The JPEG XL corpora and `JpegXlChecks` (200 checks now) have not run on CI or under NativeAOT: the AOT app was not
  published on this host. The five pinned counts are 200.
- `synth-lf-frame-1`/`-2` take the `filters` area limit unmeasured; measure them when 7b decodes them.
- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14).

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2 of that plan); `hevc-jctvc`
  excludes seven zips.
- JPEG XL: no preview case exists yet (phase 10 must build one or report the gap). `JxlIccProfiles.Create` returns
  null for the XYB colour space (logged). Owner choice 2 loosens D16's synthetic VarDCT peak to 1e-4 (a `gap` row for
  A1 in the report names it).

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests.Layering`. Wide
  filters also fail on unfetched LFS objects: read failures by cause.
- `JxlConformance.Check` prints only the peak; to locate differences, add a temporary list of pixels over a threshold
  to its comparison loop and remove it before committing. A temporary `Sse.ReciprocalScalar` (fully qualified
  `System.Runtime.Intrinsics.Vector128.ToScalar(...)`, the extension methods need a using) in
  `JxlQuantizer.AdjustQuantBias` reproduces djxl's AVX2 result on this host.
- libjxl's `common.h` sets `JXL_HIGH_PRECISION 1`: every `#if JXL_HIGH_PRECISION` takes the exact path.
- The codec's 8-bit output is dithered (`JxlImageOutput.Dither`): expected 8-bit values must include it.
- The AOT check count is pinned in five places: four `--minimum-expected-checks` lines in
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(200, …)`).
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist.
- A `JxlBitReader` over a fetch buffers from its byte 0: one per section through the frame's `Sections`.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json` (`json.dumps(..., indent=2)`), which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.
- A long foreground command moves to the background after 120 s: wait for its notification.

## Next

1. Read libjxl's LF-frame and passes paths (dec_frame.cc `kUseDcFrame`, `dc_level`, `PassesDecoderState` saved DC,
   coefficient accumulation over passes in dec_group.cc, `Passes::shift`), build 7b, run phase 7's check.
