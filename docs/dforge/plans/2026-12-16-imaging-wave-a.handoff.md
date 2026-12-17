# Imaging wave A handoff 38 — 2026-12-18

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout). Never two suites at once.
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `4648ef789` (phase 3a); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-25 done; phase 26 (JPEG XL phase 3) is marked
  `(building from 99066a7)` and split: 3a committed, 3b next (session 16, the phase's second). Build it as
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 3 writes, with D1, D3-D6, D10, D18, D19 and owner choice 1
  in that plan's Log. The commit set's LFS objects are pulled and `jpeg-xl-full` is materialized in this checkout.
- 3a gave `Codecs/JpegXl/.editorconfig` (CS1591 error), `Bitstream/JxlFields.cs` (bundle reader: `Reading(reader)` or
  `Defaults`; `Bool/Bits/U32/U64/Enum/F16(default)`, `AllDefault()`, `SkipExtensions()`, `Name()`) and
  `Color/JxlColorEncoding.cs` (fields, enums, `WhitePointXy`, `PrimariesXy`, `GammaValue`, `Srgb`).
- libjxl 0.11.2 source is cached as `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- The shared readers: `Bitstream` (`JxlBitReader`, `JxlEntropyDecoder.Read(reader, contexts, maxSymbols)`,
  `JxlHeader`, `JxlIccPredictor`, `JxlReadLimits(MaxMetadataBytes, MaxBoxes)`) and `Container/JxlBoxes.cs`
  (`Walk`, `CodestreamParts`). The metadata module reads a split codestream through a fetch over the parts
  (`JxlContainer.ReadHeader`/`Fetch`); `JxlBitReader(length, fetch)` buffers from byte 0, so each frame needs its own
  reader starting at the frame's offset, or a skip buffers the whole file.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## 3b design (worked out in session 15; files and libjxl origins)

- `JxlHeader`: return the whole ImageMetadata in `JxlHeaderInfo` (a new last member) while keeping `ReadLayout` and the
  bit ranges the metadata writer uses: SizeHeader with ratios (`headers.cc` FixedAspectRatios 1/1, 12/10, 4/3, 3/2,
  16/9, 5/4, 2/1, floor(ysize·num/den)), intrinsic size, PreviewHeader, AnimationHeader (tps num/den, num_loops,
  have_timecodes), BitDepth, modular_16_bit, ExtraChannelInfo (all_default, type, bit depth, dim_shift, UTF-8 name,
  alpha_associated, spot colour, cfa channel), xyb_encoded, ColorEncoding (custom xy are U32 then UnpackSigned),
  ToneMapping (defaults 255, 0, false, 0; extra_fields false means all defaults), CustomTransformData (opsin inverse
  default matrix from `cms/opsin_params.h`, quant biases from `quantizer.h` kDefaultQuantBias, upsampling weights
  from `image_metadata.cc`). Records in `Bitstream/JxlImageMetadata.cs` (origin `image_metadata.h`).
- `Frames/JxlFrameHeader.cs` (`frame_header.cc`), `Frames/JxlLoopFilter.cs` (`loop_filter.cc`),
  `Frames/JxlFrameDimensions.cs` (`frame_dimensions.h`), `Frames/JxlToc.cs` (`toc.cc`: over 65536 entries fails;
  bit budget 12 bits per entry; permutation flag, then byte boundary, U32 Bits(10), BitsOffset(14,1024),
  BitsOffset(22,17408), BitsOffset(30,4211712)), `Bitstream/JxlPermutation.cs` (`coeff_order.cc` ReadPermutation with
  8 contexts, context = min(hybrid token of value with config 0,0,0, 7), plus `lehmer_code.h` DecodeLehmerCode).
  All-default and conditional fields take their defaults through `JxlFields.Defaults`; the extra channel upsampling
  default is 1 << dim_shift; x/b qm scale 2 unless VarDCT XYB (defaults 3 and 2); TOC entries =
  1 if one group and one pass, else 2 + dc groups + groups × passes.
- `Frames/JxlFrameScan.cs` (`decode.cc`): skip the preview frame if any, then each frame header and TOC, each through
  a reader at the frame's offset, skipping the sections' total; a frame is displayed when is_last or duration > 0, and
  its name and duration are that header's; every frame counts against `MaxFrames`; each frame's
  `xsize_upsampled_padded` × `ysize_upsampled_padded` goes through `CheckImage`; sections past the codestream end are
  `MalformedFileException`; non-444 VarDCT without kSkipAdaptiveDCSmoothing fails as in `dec_frame.cc` InitFrame.
- `Color/JxlIccProfiles.cs` (`cms/jxl_cms_internal.h` MaybeCreateProfile, with 3D tone mapping on: PQ/HLG with
  standard primaries and D65 (or P3 with DCI) write a 9³ `mft1` Lab LUT and a `Lab ` PCS; custom primaries use a
  64-entry `curv`), `Color/JxlTransferFunctions.cs` (`transfer_functions.h`; copysignf rounds to float),
  `Color/JxlToneMapping.cs` (`tone_mapping.h`), `Color/JxlOpsinParams.cs` (`opsin_params.h`),
  `Color/JxlMatrix.cs` (`base/matrix_ops.h`: Matrix3x3 is float, products accumulate in double). Description strings
  use C's `%g` (.NET "G6", lower-case exponent).
- Public (D8): `JpegXlCodec` (id `jxl`, `.jxl`, `image/jxl`; Decode | MultiFrameDecode; `Decode`/`DecodeFrames` throw
  `UnsupportedFormatException` until phase 4; `ReadInfo`), `JpegXlInfo` (size, orientation, colour encoding, bits,
  exponent bits, float, tone mapping four values, extra channels, preview size, `HasJpegReconstruction`, displayed
  frame names), `JpegXlExtraChannelInfo` with `JpegXlExtraChannelType`, `JpegXlColorEncoding` with public enums.
  `Identify`: `PixelFormat` per D4 (CMYK for a Black channel), `BitsPerSample`, frame count, `AnimationInfo` (delay =
  duration × tps_den / tps_num seconds), orientation, `IccProfile` (embedded, else synthesised), Exif (after its
  4-byte offset) and XMP from plain or brob boxes under `MaxMetadataBytes`; box limit from `DecodeLimits.MaxItems`.
- Shared edits: `CodecRegistry.CreateDefault` after `JpegCodec` (and its doc list); `CodecRegistryResolutionTests.
  CreateDefault_HoldsTheBuiltIns`; drop the `jxl` row of `CodecRegistryOperationTests.KnownButUnclaimed`;
  `ModuleGuardTests` (allowlist `Frames` and `Color` with `JxlStage`, and the `UnlistedCodecs` expected list);
  `CodecChecks.Codecs` and its `Registry` built-ins; a new `JpegXlChecks` in `CheckRegistry` after `HeicChecks`
  (few-KB files as byte arrays: Identify's size, frames and profile); the four `-- 194` counts in
  `.github/workflows/portable-tests.yml` and `ci.yml` become the new `CheckRegistry.All.Count`; `PortedFileHeaderTests.
  Ported` rows and `JpegXlOriginTests.Written` for each new file.
- Tests: `JxlIdentifyTests` (every row of both corpora: frame count, durations where `frames` has them, names,
  metadata keys, orientation for `synth-orientation-*`, size against `referenceShape` with 5-8 swapped,
  `HasJpegReconstruction` for `reconstructedJpeg` rows), `JxlProfileTests` (owner choice 1).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlIdentify|FullyQualifiedName~JxlProfile|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"   # phase 3's check
python3 tools/conformance/generate.py jpeg-xl <new dir>          # regenerate the commit set (~10 s), --verify <new> <committed>
python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full
python3 tools/tool-tests.py tools/tests/test_conformance_values.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 25 (JPEG XL phase 2, `084561a8a`): checked by its phase check (725 tests, the 2 failures predate it).
- Phase 3a (`4648ef789`): `tools/build.sh src/Darkraise/Darkraise.csproj` 0 errors 0 warnings; `JpegXlOrigin` and
  `PortedFileHeader` tests 14 of 14.

## Not verified

- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14); all wait on the owner's push
  and dispatches. The JPEG XL corpora have not run on CI: the nightly corpus job materializes `jpeg-xl-full` only once
  the owner pushes.

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2); `hevc-jctvc` excludes
  seven zips.
- JPEG XL: no preview case exists yet (the suite has none at its pinned commit and cjxl cannot write one); phase 10
  must build one or report the gap.

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`
  (expects a 22-byte sniff; AVIF and HEIC sniff 32), `ModuleGuardTests.Every_module_folder_has_a_check`
  (`Models/Editing` from `master`; `~ModuleGuard` in every JPEG XL check shows it) and
  `ServingLayeringTests.Layering` (its AVIF allowlist omits `Codecs.Heif`, named by AVIF since `058cf3c03`; logged in
  the JPEG XL plan for the AVIF report, not fixed). Wide filters also fail on LFS objects this checkout has not
  fetched (`dds-rounding`,
  `vorbis`, the WebP benchmark images): read failures by cause before calling them regressions.
- Session 15 spent its budget reading libjxl: read only the files "3b design" names, in parts, and keep `jxlinfo`
  output short (`-v` lists every frame of the animations).
- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: new files there need `git add -f` (tracked ones need it too when staged by path).
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files. `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <files>` by name, never a folder (it reformats untouched files).
- A tool test that needs built references must sit under `skipUnless(references_built())` itself; check new tool
  tests with `XDG_CACHE_HOME` at an empty folder, as CI's `tools` job sees them.
- A C# `u8` literal encodes `\x93` as two UTF-8 bytes: write binary magic as a byte collection.
- `djxl --metadata_out` reports the output's bit depth (32-bit float), not the file's; `jxlinfo -v` gives the file's.

## Next

1. Build phase 3b from "3b design" above, then run phase 3's check, mark phase 26 and phase 3 `(done)` and commit.
