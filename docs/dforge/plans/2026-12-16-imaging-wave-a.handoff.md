# Imaging wave A handoff 43 — 2026-12-18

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
  `c7cf381d9` (phase 6b); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-28 done; phase 29 (JPEG XL phase 6, VarDCT
  core) is `(building from 619b536)` in both plans, split twice at the handoff budget: 6a (`0140a2572`) and 6b
  (`c7cf381d9`) are committed (Log lines in the JPEG XL plan); 6c is next, session 23 (the plan gives phase 29
  sessions 21-22; the run's cap is planned plus three). Rows: `synth-vardct-d1`, `-d4`, `-gray`, `-groups` (commit
  corpus, all `RGB_D65_SRG_Rel_SRG` or gray sRGB, 8-bit, XYB; references are sRGB-encoded floats, unclamped, limits
  peak and RMS 3.815e-6).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- Built and not yet called (6a, 6b), in `src/Darkraise/Imaging/Codecs/JpegXl`:
  - `VarDct/JxlDct` (`ScaledIdct`, `ScaledDct`, `ScratchSize`), `JxlDctScales`, `JxlAcStrategy` (type enum; strategy
    image byte = raw << 1 | first-block bit, 0xFF unset; `CoveredBlocksX/Y`, `Log2CoveredBlocks`, `IsValid`),
    `JxlCoeffOrder` (`Decode(reader, usedOrders, usedAcs, order)` with `order` of `Size(usedAcs)`, `Offset(ord, c)`,
    `StrategyOrder`), `JxlBlockContextMap` (`Read`, `Context(dcIdx, qf, ord, c)`, `NonZeroContext`,
    `ZeroDensityContextsOffset`, static `ZeroDensityContext`, `NumAcContexts`, `DcThresholds`, `NumDcCtxs`).
  - `VarDct/JxlTransforms` (instance, own scratch: `ToPixels(strategy, coeffs, off, pixels, pixOff, stride)`
    overwrites the coefficients; `LowestFrequenciesFromDc(strategy, dc, dcOff, dcStride, llf, llfOff)`),
    `JxlQuantWeights` (`DecodeDc`, `Decode(reader, rawTable(reader, width, height, index) => int[3*w*h])`,
    `EnsureComputed(usedAcs)`, `Matrix(strategy, c)` = (table, offset), multipliers = 1 / weights, channel c at
    c * covered * 64; `DcQuant`), `JxlQuantizer` (`Read(reader, matrices)` after `DecodeDc`; `InvGlobalScale`,
    `MulDc`; static `AdjustQuantBias(c, q, biases)`), `JxlColorCorrelation` (`Read`, `YToXRatio(int8)`,
    `YToBRatio`, `DcFactors`), `JxlDcDequant` (`Dequantize(dc, quantDc, stride, x0, y0, w, h, quantY, quantX,
    quantB, mulDc, mul, cflFactors, blockCtx)`, `Smooth(mulDc, dc, w, h, allocate)` returns new planes or the same
    ones when w or h <= 2), `JxlFastMath`.
  - `Render/JxlXybStage(codec).Apply(planes, count, ct)` (X, Y, B to linear in place; gray: all three are luma) and
    `Render/JxlFromLinearStage.Apply(transfer, planes, count, ct)` (Linear and Srgb only, `IsPorted`).
- What 6c builds (read from libjxl in session 22; ids from `ModularStreamId`: global 0, VarDCT DC 1 + g, modular DC
  1 + nDc + g, AC metadata 1 + 2 nDc + g, quant table 1 + 3 nDc + q, modular AC as `ModularAcStream`):
  - `JxlModularFrame`: `do_color` false for VarDCT (no colour channel; the tree limit still counts 3, or 1 for gray;
    the 32-bit check only when decoding colour); `Finish` with no channel and a null global header; a
    `DecodeStream(reader, image, streamId, ct)` = Decode with the global tree, `MaxChannelSizeDefault`,
    `GroupDimDefault`, UndoTransforms, CheckRestored (image bit depth = metadata bits).
  - `VarDct/JxlVarDctFrame` (origin dec_cache.h): blocks `XBlocks x YBlocks`; DC planes, `QuantDc` bytes,
    raw quant field ints, strategy bytes filled 0xFF, ytox/ytob int8 maps of ceil(XBlocks/8) x ceil(YBlocks/8),
    `UsedAcs`, padded pixel planes `8 XBlocks x 8 YBlocks`. DC global (after `DecodeDc`): `JxlQuantizer.Read`,
    `JxlBlockContextMap.Read`, `JxlColorCorrelation.Read`. DC group g (rect in blocks: `GroupDim` blocks square,
    clamped): `ReadBits(2)` extra precision, `mul = 1f / (1 << p)`, 3 channels w x h (modular channel 0 = Y, 1 = X,
    2 = B), `Dequantize`; then (caller) the modular DC group; then AC metadata: `count = ReadBits(CeilLog2Nonzero(w
    h)) + 1`, channels (cw, ch, shift 3) x2 with cw = (w + 7) >> 3, (count, 2), (w, h); maps clamped to int8 into
    the tiles at (x0 >> 3, y0 >> 3); per block: sharpness 0-7 else malformed, skip set blocks, `num < count`, valid
    raw, used |= 1 << raw, the varblock stays inside its 32-block group (kGroupDimInBlocks, not `GroupDim`) and the
    image, set every covered block (overwrite, no overlap check), `qf = 1 + clamp(row1[num], 0, 255)` on the first
    block only. After all DC groups: `Smooth` unless `SkipAdaptiveDcSmoothing`. AC global (section 1 + nDc):
    `Matrices.Decode` (raw tables: 3 channels w x h, bit depth 8, stream 1 + 3 nDc + index, row-major per channel),
    `EnsureComputed(UsedAcs)`, `numHistograms = 1 + ReadBits(CeilLog2Nonzero(NumGroups))`, `usedOrders =
    ReadU32(Val 0x5F, Val 0x13, Val 0, BitsOffset(13, 0))`, `JxlCoeffOrder.Decode`, `JxlEntropyCode.Read(reader,
    numHistograms * NumAcContexts, long.MaxValue)`; a context at or past `Contexts` and below `Contexts + 16` reads
    cluster 0 (`ReadHybridUintClustered`), beyond that malformed.
  - `VarDct/JxlGroupDecoder` (origin dec_group.cc), per AC group (block rect `GroupDim >> 3` square, clamped):
    histogram selector `ReadBits(CeilLog2Nonzero(numHistograms))` (< numHistograms), ctxOffset = sel *
    NumAcContexts, one `JxlEntropyDecoder` and `CheckFinalState` at the end. Rows by; colour tiles of 8 blocks:
    xcc = YToXRatio(ytox[ty][absTx]), bcc likewise; skip non-first blocks (bx += coveredX). Per varblock: clear 3 x
    size ints; for c in 1, 0, 2: predicted = PredictFromTopAndLeft(top row or null at by 0, row, bx, 32) ((top +
    left + 1) / 2, else the one present, else 32); ord; blockCtx = Context(quantDc[row][bx], qf[row][bx], ord, c);
    nzeros = Read(NonZeroContext(predicted, blockCtx) + ctxOffset), > size - covered is malformed; write (nzeros +
    covered - 1) >> log2 into every covered entry of a group-sized nzeros plane per channel; prev = nzeros > size /
    16 ? 0 : 1; for k from covered while nzeros: u = Read(ctxOffset + ZeroDensityContextsOffset(blockCtx) +
    ZeroDensityContext(nzeros, k, covered, log2, prev)); coeff = (int)((u >> 1) ^ (((~u) & 1) - 1)) << passShift
    (`Passes.Shift[0]`); block[order[Offset(ord, c) + k]] += coeff; prev = u != 0; nzeros -= prev; leftover nzeros
    malformed. Dequant: scaled = InvGlobalScale / quant; xDm = MathF.Pow(1 / 1.25f, XQmScale - 2f), bDm likewise;
    per k: mul_c = table[off + c size + k] * scaled_c; dqY = AdjustQuantBias(1, qY) * yMul; x = fma(xcc, dqY,
    AdjustQuantBias(0, qX) * xMul), b likewise (biases = custom transform `QuantBiases`); then
    `LowestFrequenciesFromDc` per channel from the DC planes at the block; then `ToPixels` per channel into the
    padded planes at (8 by, 8 bx), stride 8 XBlocks.
  - `JxlFrameDecoder`: VarDCT section order: section 0 = DecodeDc + DC global + modular global info; DC group g = VarDCT
    DC, modular DC group, AC metadata; then smoothing; section 1 + nDc = AC global; section 2 + nDc + g = VarDCT AC
    group then the modular AC group. Lift the VarDCT refusal only for XYB colour transform, `Is444`, one pass, no
    filters, features, upsampling, crop or blend, original not want_icc, primaries sRGB (or gray) with D65 and
    transfer Srgb or Linear; other cases keep "not available yet". Then crop the padded planes to XSize x YSize,
    `JxlXybStage`, `JxlFromLinearStage`, deliver plane 0 only for gray.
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

- Phase 6b (`c7cf381d9`): `tools/build.sh src/Darkraise/Darkraise.csproj` 0 errors 0 warnings;
  `~PortedFileHeader|~ModuleGuard|~CodecModuleBoundary|~JpegXlOrigin`: 39 tests, 38 passed, the one failure the
  known `Models/Editing` one. Nothing calls 6a's or 6b's code yet, so nothing checks their numerics.
- Phase 6a (`0140a2572`), phase 28 (`90f16c6eb`) and earlier: as earlier handoffs recorded (plan Log).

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
- djxl's AVX2 AdjustQuantBias uses `rcpps` (about 12 bits); the port divides exactly. If a `vardct` row misses its
  3.815e-6 limit, compare the DC-only and AC paths separately before suspecting the port, and log the cause.

## Next

1. Build phase 6c as "What 6c builds" lists, then run phase 6's check and the phase 4-5 regression run (Commands);
   add the new files to `PortedFileHeaderTests.Ported`, a `JpegXlChecks` VarDCT decode (raise the five pinned
   counts to 200), mark phase 29 and JPEG XL phase 6 `(done)`, commit.
