# Imaging wave A handoff 48 — 2026-12-18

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

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `4a2a34797` (phase 10: blending, coalescing, modular filters, preview), `f40ba01e6` and `8a4434a57` (phase 9's spline
  bounds, after two background security reviews); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-33 done (33 = JPEG XL phase 10). Next is phase 34,
  JPEG XL phase 11 (JPEG reconstruction), session 31 of the plan's list (session 30 unused; the run's cap is planned
  plus three).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What decodes now: every frame, coalesced as libjxl does (`JpegXlCodec.DecodeDisplayed`; `Render/JxlBlendingStage.cs`
  = stage_blending.cc; reference slots in `JxlDecoderState`), modular frames with Gaborish and EPF
  (`JxlFrameDecoder.FilterModular`), the preview (`DecodePreview`, false without one). Still refused: modular YCbCr
  frames, XYB images in an encoding the codec cannot output, and blending in an XYB image's substitute encoding (an
  ICC profile), as libjxl without a CMS refuses it. `jbrd` reconstruction is phase 11's: `HasJpegReconstruction` is
  already read; `TryReconstructJpeg` does not exist yet.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlReconstruction|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"   # phase 11's check (JxlReconstructionTests does not exist yet)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlAnimationConformance|FullyQualifiedName~JxlUninitialised"   # phase 10's rows, about 4 minutes
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Imaging.Tests.Architecture"   # whole JPEG XL suite and guards, 833 tests, several minutes (background)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
timeout 900 python3 tools/conformance/jxl_generate.py --corpus jpeg-xl --out <scratch dir>   # regenerates the commit corpus byte for byte; diff it against the committed one
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 10 / wave phase 33: its check (`JxlAnimationConformance|JxlUninitialised|Aot`, with `PortedFileHeader`,
  `JpegXlOrigin`, `JxlIdentify`, `ModuleGuard`): 436 tests, the one failure the known `Models/Editing` guard. All 14
  animation rows pass (the three animations, blendmodes, cmyk_layers, the alpha cases, mul_no_extra_channels,
  sunset_logo, grayscale_public_university, spot, synth-crop-empty-canvas, synth-preview with its preview). The whole
  JPEG XL suite with guards: 833 tests, failures only the three known ones. `test_conformance_values.py` passes; gates
  1, 3, 12 pass. The regenerated commit corpus differs from the committed one only by `synth-preview`; the new files
  are LFS objects.
- `with_preview`: jxlinfo reports the 21x13 preview and djxl decodes the main image byte for byte as the image alone.

## Not verified

- The JPEG XL corpora and `JpegXlChecks` (202 checks; phase 10 added one) have not run on CI or under NativeAOT. The
  five pinned counts are 202.
- Noise with a preview frame before it (the preview's header counts as a nonvisible frame) has no row.
- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14).

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2 of that plan); `hevc-jctvc`
  excludes seven zips.
- JPEG XL: the only preview case is the synthetic `synth-preview` (no suite case has one). `JxlIccProfiles.Create`
  returns null for the XYB colour space (logged). Owner choice 2 loosens D16's synthetic VarDCT peak to 1e-4 (vardct,
  filters, features) and owner choice 4 the `colour` area's peak and RMSE (`gap` rows for A1 and A5 in the report name
  them). Modular YCbCr frames and tone mapping are not built (phase 8 Log). The patch dictionary's work is bounded only
  as libjxl bounds it (phase 9 Log, for phase 13).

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
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(202, …)`).
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` (phase 11's `Jpeg/`) goes into `ModuleGuardTests`' allowlist.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json`, which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.

## Next

1. Read JPEG XL plan phase 11 and D9, list the `jbrd` rows (`Rows("jbrd")`), and port `jpeg/jpeg_data.cc`,
   `dec_jpeg_data.cc` and `dec_jpeg_data_writer.cc` into `Codecs/JpegXl/Jpeg/` behind `TryReconstructJpeg`, the
   quantised coefficients taken from the VarDCT frame's JPEG-compatible path.
