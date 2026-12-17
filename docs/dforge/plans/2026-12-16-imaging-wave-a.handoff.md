# Imaging wave A handoff 46 — 2026-12-18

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
- Owner choice 3 (JPEG XL plan Log): bike and progressive wait for phase 9's patches (both main frames carry the patches
  flag over a reference-only frame); they stay red at "animation and layers" until then and join phase 9's check.
- Owner choice 4 (JPEG XL plan Log): the `colour` area's synthetic VarDCT rows take peak 1.3e-3 and RMSE 3e-5 (twice
  the largest measured; the PQ, HLG and DCI curves amplify owner choice 2's difference).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `24fc1c4a6` (8b), `104849717` (8a) and `b0ec528ec` (the colour limits); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-31 done (31 = JPEG XL phase 8). Next is phase 32,
  JPEG XL phase 9 (patches, splines, noise, upsampling), session 26 of the plan's list (phase 31 took one session of its
  two; the run's cap is planned plus three).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What decodes now (`Frames/JxlFrameDecoder.cs`, `RefuseWhatIsNotBuilt` lists it): a still image whose frames before
  the displayed one are LF frames; modular frames without a colour transform or in XYB (no filters); VarDCT frames in
  XYB (4:4:4), YCbCr with any chroma subsampling, or without a colour transform, with Gaborish, EPF, any number of
  passes, DC their own or an LF frame's. XYB output in every enumerated encoding (`Render/JxlOutputEncoding.cs`,
  `JxlFromLinearStage`: sRGB, linear, PQ, HLG with its inverse OOTF, 709, gamma, DCI); an ICC original falls back to
  linear sRGB (integer choices sRGB-encoded, D5). Chroma upsampling: `Render/JxlChromaUpsamplingStage.cs`, run per
  channel in `JxlVarDctFrame.Render` before the filters.
- Still refused, for phase 9: noise, patches, splines, upsampled frames and extra channels, spot colours, reference-only
  frames; for phase 10: crops, blending, animation. Modular YCbCr frames stay refused (no row has one). Tone mapping is
  not ported (D4: never requested). Phase 9's theory `JxlFeatureConformanceTests` does not exist yet: write it as
  `JxlColourConformanceTests` is, over `JxlConformance.Rows("features")`.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlFeatureConformance|FullyQualifiedName~JxlFilterConformance"   # phase 9's check, with bike and progressive (owner choice 3)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Imaging.Tests.Architecture"   # whole JPEG XL suite and guards, 808 tests
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 8 / wave phase 31 (`b0ec528ec`, `104849717`, `24fc1c4a6`): the whole JPEG XL suite with registry, AOT, origin
  and architecture tests, 808 tests, failures only the three known ones and bike and progressive (owner choice 3). All
  41 `colour` rows pass (14 modular exact; 14 XYB within owner choice 4; the 11 colour `jbrd-*` rows, cafe and
  bench_oriented_brg). `JxlColorTests` passes (DecodeToProfile of `grayscale` into its embedded profile, peak 6.6e-3
  under 8-bit bounds). With `rcpps` swapped in temporarily, 13 of the 14 XYB rows met 3.815e-6, which is how owner
  choice 4's cause was checked. Gates 1, 3 and 12 pass.

## Not verified

- The JPEG XL corpora and `JpegXlChecks` (201 checks now, the LF-frame decode added) have not run on CI or under
  NativeAOT: the AOT app was not published on this host. The five pinned counts are 201.
- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14).

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2 of that plan); `hevc-jctvc`
  excludes seven zips.
- JPEG XL: no preview case exists yet (phase 10 must build one or report the gap). `JxlIccProfiles.Create` returns
  null for the XYB colour space (logged). Owner choice 2 loosens D16's synthetic VarDCT peak to 1e-4 and owner choice 4
  the `colour` area's peak and RMSE (`gap` rows for A1 and A5 in the report name them). Owner choice 3 moves bike and
  progressive from phase 7's check to phase 9's. Modular YCbCr frames and tone mapping are not built (phase 8 Log).

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests.Layering`. Wide
  filters also fail on unfetched LFS objects: read failures by cause.
- D5 is easy to break: `ImageInfo.IccProfile` is always the file's own description; only `ImageHeader.IccProfile`
  follows the delivered rows. `JxlProfileTests` catches a change.
- djxl's default PNM/PNG output of an XYB image with an ICC profile goes through its CMS to the original profile; pass
  `--color_space=…` (e.g. `RGB_D65_SRG_Rel_SRG`) to compare with the codec's integer output. Its npy output is the
  corpus's reference form (`djxl x.jxl x.npy`).
- To test whether a peak miss is owner choice 2's cause, swap AdjustQuantBias's `1.0f / quant` for
  `System.Runtime.Intrinsics.Vector128.ToScalar(System.Runtime.Intrinsics.X86.Sse.ReciprocalScalar(System.Runtime.Intrinsics.Vector128.CreateScalar(quant)))`
  (the static forms: the file imports no intrinsics namespace), run the theory, and restore the file.
- A temporary comparison test with its own float sink (decode, read the npy with `NpyReader`, print peak and RMSE to the
  scratchpad) measures rows and cjxl files; `JxlConformance.Check` prints only on failure. Remove it before committing.
- No numpy on this host: parse npy with `struct` and `array` (the header is a Python literal after 10 bytes).
- Expected 8-bit sums for an AOT check: reference × 255 in float32 plus `JxlImageOutput`'s dither, clamped, rounded
  half to even (the method reproduces the committed sums).
- The AOT check count is pinned in five places: four `--minimum-expected-checks` lines in
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(201, …)`).
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json` (`json.dumps(..., indent=2)`), which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.
- A long foreground command moves to the background after 120 s: wait for its notification.

## Next

1. Read JPEG XL plan phase 9, write `JxlFeatureConformanceTests` over `Rows("features")`, run it with bike and
   progressive to list each refusal, then port reference frames and patches (dec_patch_dictionary.cc,
   stage_patches), splines, noise (dec_noise.cc, stage_noise), upsampling (stage_upsampling) and spot colours.
