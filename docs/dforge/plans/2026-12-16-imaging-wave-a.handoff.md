# Imaging wave A handoff 42 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand, `tools/build.sh`
  included (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout). Never two
  suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `0140a2572` (phase 6a); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-28 done; phase 29 (JPEG XL phase 6, VarDCT
  core) is `(building from 619b536)` in both plans and split at the handoff budget: 6a is committed (Log line in the
  JPEG XL plan), 6b is next, session 22. Its rows: `synth-vardct-d1`, `-d4`, `-gray`, `-groups` (commit corpus, all
  `RGB_D65_SRG_Rel_SRG` or gray sRGB, 8-bit, XYB; references are sRGB-encoded floats, unclamped).
- 6a gave `VarDct/`: `JxlDctScales` (Wc multipliers, resample scales), `JxlDct` (`ScaledIdct(rows, cols, from,
  fromOffset, to, toOffset, toStride, scratch)` overwrites `from`; `ScaledDct(rows, cols, from, off, stride, to, toOff,
  scratch, scratchOff)`; `ScratchSize`), `JxlAcStrategy` (type enum, covered blocks, `NaturalCoeffOrder`),
  `JxlCoeffOrder` (`Decode(reader, usedOrders, usedAcs, order)`, `Offset(ord, c)`, `Size(usedAcs)`, `StrategyOrder`),
  `JxlBlockContextMap` (`Read`, `Context`, `NonZeroContext`, `ZeroDensityContextsOffset`, `ZeroDensityContext`,
  `NumAcContexts`). None is called yet.
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What 6b ports, and what reading found (so it need not be re-read in full):
  - `dec_frame.cc` ProcessDCGlobal: (patches, splines, noise: phase 9) then `DequantMatrices::DecodeDC` (keep the three
    `dc_quant` values; `JxlFrameDecoder.ReadDcQuant` discards them today), then for VarDCT `DecodeGlobalDCInfo`:
    `Quantizer::Decode` (global_scale U32(BitsOffset(11,1), (11,2049), (12,4097), (16,8193)), quant_dc U32(Val 16,
    BitsOffset(5,1), (8,1), (16,1))), `JxlBlockContextMap.Read`, `ColorCorrelation::DecodeDC` (bit; else color_factor
    U32(Val 84, Val 256, BitsOffset(8,2), (16,258)), F16 base x and b (|v| <= 4), two bytes - 128), then the modular
    global info. Quantizer numerics: `inv_global_scale = (float)(65536.0 / global_scale)`, `global_scale_float =
    (float)(global_scale / 65536.0)`, `inv_quant_dc = inv_global_scale / quant_dc` (float), `mul_dc[c] = inv_quant_dc *
    dc_quant[c]`. Colour correlation base: color_factor 84, scale `1f / factor`, base x 0, base b 1.0 (kYToBRatio, also
    for non-XYB: the decoder's map is created with XYB true), `YtoXRatio(f) = base_x + f * scale`; `dc_factors[0]` and
    `[2]` from ytox_dc and ytob_dc.
  - ProcessDCGroup: `DecodeVarDCTDC` (2 bits extra precision, `mul = 1f / (1 << p)`; a 3-channel image of the DC group's
    block rect, channel order Y, X, B (`c < 2 ? c ^ 1 : c`), stream id 1 + group, global tree, undo transforms), then
    the modular DC group as today, then `DecodeAcMetadata` (`count = ReadBits(CeilLog2Nonzero(w*h)) + 1`; 4 channels:
    ytox and ytob maps (ceil(w/8) x ceil(h/8), shift 3), strategies and qf (count x 2), sharpness (w x h); stream id
    1 + 2 * numDcGroups + group; clamp the maps to int8; per block: sharpness 0-7, skip already-valid blocks, validate
    the strategy and that it stays inside its 256 group and the image, set it, `qf = 1 + clamp(row2[num], 0, 255)`,
    collect used_acs). `compressed_dc.cc` `DequantDC` (444: `in_y = q_y * (mul_dc[1] * mul)`, x and b fused with the
    cfl dc factors; `quant_dc` bucket bytes when `num_dc_ctxs > 1`) and, after all DC groups, `AdaptiveDCSmoothing`
    unless flag SkipAdaptiveDcSmoothing (w1 0.20345139757231578f, w2 0.0334829185968739f, w0 = 1 - 4(w1 + w2); fused
    as written; gap starts 0.5; edges copied).
  - ProcessACGlobal: `DequantMatrices::Decode` (bit all-default, else 17 encodings: 3-bit mode; library, ID, DCT2,
    DCT4, DCT4X8, AFV (x64 on the first 6 weights), DCT (bands: 4-bit count + 1, F16s, first *64), RAW (F16 den, a
    modular stream id 1 + 3 * numDcGroups + table, 3 channels of 8*sx x 8*sy, all > 0)); EnsureComputed per used
    table (`GetQuantWeights` with fused `dx*dx + dy2`, `FastPowf` from base/fast_math-inl.h, then table = 1 / weight
    and the LLF entries of inv_table zeroed); `num_histograms = 1 + ReadBits(CeilLog2Nonzero(numGroups))`; per pass:
    used_orders U32(Val 0x5F, Val 0x13, Val 0, Bits 13), `JxlCoeffOrder.Decode`, histograms over `num_histograms *
    NumAcContexts` contexts; a context past them (up to 16 more) maps to cluster 0.
  - dec_group.cc: per group a histogram selector (`CeilLog2Nonzero(num_histograms)` bits), one ANS decoder per pass,
    non-zero counts predicted from top and left (32 default); `qf_row[sbx]` and `qdc_row[bx]`; coefficients added
    `(magnitude ^ (neg - 1)) << shift`; ANS final state checked. Dequant: `scaled = inv_global_scale / quant`; x and b
    multipliers `MathF.Pow(0.8f, x_qm_scale - 2f)` (powf, float); `AdjustQuantBias` (|q| < 1.125: sign * bias[c] for
    q != 0, else `q - bias[3] / q` with an exact division, logged); x and b get `fma(cfl, y, x)`; then
    `LowestFrequenciesFromDC` and `TransformToPixels` (dec_transforms-inl.h; the AFV basis table and all the scales
    are generated from the C++ text as `JxlDctScales` was, the script is in this session's Log line's spirit: literals
    without `f` become `(float)x`).
  - Render: XYB stage (`opsin_biases_cbrt = cbrtf`, gamma = y +/- x - cbrt bias, cube fused with the bias, then the
    inverse matrix fused in order); the matrix is the metadata's float inverse matrix (double), times
    `(float)(255f / intensity_target)` per entry; a gray original multiplies by the sRGB luminances (0.2126, 0.7152,
    0.0722) first (all three outputs are luma). Then from-linear: identity for linear, `TF_SRGB::EncodedFromDisplay`
    for sRGB (JXL_HIGH_PRECISION is 1: rational polynomial of `sqrt(|x|)` fused, sign kept, linear below 0.0031308).
    Other encodings, ICC originals and YCbCr stay refused until phase 8.
  - `JxlModularFrame.DecodeGlobalInfo` for VarDCT: tree limit still uses 3 (or 1) colour channels, but no colour
    channel is created; with no extra channel the global stream reads no header, so `Finish` must allow a null one.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlVarDctConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"   # phase 6's check
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlModularConformance|FullyQualifiedName~JxlExtraChannel|FullyQualifiedName~JxlModularCoreConformance"   # phases 4-5, as a regression run
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 6a (`0140a2572`): `tools/build.sh src/Darkraise/Darkraise.csproj` 0 errors 0 warnings; `~JpegXlOrigin|
  ~PortedFileHeader|~ModuleGuard|~CodecModuleBoundary|~JxlModularCoreConformance`: 53 tests, 52 passed, the one
  failure the known `Models/Editing` one. 6a's code has no caller yet, so nothing checks its numerics.
- Phase 28 (JPEG XL phase 5, `90f16c6eb`) and earlier: as handoff 41 recorded (plan Log).

## Not verified

- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14); all wait on the owner's push
  and dispatches. The JPEG XL corpora and `JpegXlChecks` have not run on CI or under NativeAOT: the AOT app was not
  published on this host. Integer (UInt8/UInt16/Float16) delivery is exercised only by the AOT checks' Gray8 and Rgb8
  decodes; libjxl's fast tracks ported for exactness (single-value fill, fjxl gradient runs) have no corpus row
  proving them. Squeeze, alpha and black have no committed corpus row before phase 10's (`alpha_*`, `cmyk_layers`);
  only the scratch comparison above covers them.

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2); `hevc-jctvc` excludes
  seven zips.
- JPEG XL: no preview case exists yet (the suite has none at its pinned commit and cjxl cannot write one); phase 10
  must build one or report the gap. `JxlIccProfiles.Create` returns null for the XYB colour space (libjxl writes a
  scaled-XYB profile); no corpus file signals it (logged).

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`
  (expects a 22-byte sniff; AVIF and HEIC sniff 32), `ModuleGuardTests.Every_module_folder_has_a_check`
  (`Models/Editing` from `master`) and `ServingLayeringTests.Layering` (its AVIF allowlist omits `Codecs.Heif`; logged
  for the AVIF report, not fixed). Wide filters also fail on LFS objects this checkout has not fetched (`dds-rounding`,
  `vorbis`, the WebP benchmark images): read failures by cause before calling them regressions.
- Run `~Imaging.Tests.Architecture` (or at least `~CodecModuleBoundary`) with a phase that adds public types: phase 3's
  `PointD` slipped past every phase check until phase 5.
- The suite's `reference.icc` files come from an older libjxl: compare them through owner choice 1
  (`JxlProfileComparison.WrittenByLibjxl0112` then byte or tag-by-tag), as `JxlConformance` now does.
- The AOT check count is pinned in five places: the four `--minimum-expected-checks` lines of
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(199, …)`).
- A new folder under `Codecs/JpegXl` (phase 6 adds `VarDct`) goes into `ModuleGuardTests`' allowlist with D18's
  wording; every new C# file needs a `PortedFileHeaderTests.Ported` row (ported, with the libjxl header) or a
  `JpegXlOriginTests.Written` entry.
- A `JxlBitReader` over a fetch buffers from its byte 0: take one per frame or section through
  `JxlCodestream.ReaderAt(offset)`, never one reader skipped across the file.
- `JxlU32` has no `Bits(n)` factory (the name is its property): write `JxlU32.BitsOffset(n, 0)`.
- A quick decoder check against djxl: draw inputs with `tools/conformance/jxl_generate.py`'s `picture`/`pnm`/`pam`
  helpers, encode with cjxl, write `djxl <in> <out>.npy --norender_spotcolors`, and compare in a temporary test that
  reads the folder from an environment variable; delete the test before committing.
- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
  The test project must compile as a whole: a test that needs an unmerged type breaks every filter.
- `docs/dforge` is git-ignored: files there need `git add -f`.
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files. `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <files>` by name, never a folder.
- `djxl --metadata_out` reports the output's bit depth (32-bit float), not the file's; `jxlinfo -v` gives the file's.
- Read libjxl in parts (strip comments with `grep -v`); keep `jxlinfo` output short (`-v` lists every animation frame).
- A long foreground command moves to the background after 120 s: wait for its notification, and never pair it with a
  `sleep` that outlives it.

## Next

1. Build phase 6b as the Log's split line lists, on 6a's files, then run phase 6's check (Commands) and the phase 4-5
   regression run; add the `VarDct` and `Render` files to `PortedFileHeaderTests.Ported`, a `JpegXlChecks` VarDCT
   decode (raise the five pinned counts to 200), mark phase 29 and JPEG XL phase 6 `(done)`, commit.
