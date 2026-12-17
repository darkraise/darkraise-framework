# Imaging wave A handoff 39 — 2026-12-18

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
  `be2652111` (phase 26); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-26 done; next is phase 27 (JPEG XL phase 4,
  Modular core), session 17. Build it as `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 4 writes; mark both
  headings `(building from <sha7>)` first. The commit set's LFS objects are pulled and `jpeg-xl-full` is materialized
  in this checkout.
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What phase 3 left for phase 4 to build on:
  - `JxlHeader.Read(...)` returns `JxlHeaderInfo.Codec` (`JxlCodecMetadata`: `Width`, `Height`, `Image`
    (`JxlImageMetadata`: bit depth, extra channels, `XybEncoded`, `ColorEncoding`, tone mapping), `Transform`
    (`JxlCustomTransform`: opsin matrix and biases, quant biases, upsampling weights)).
  - `Container/JxlCodestream` (`Open`, `Length`, `Fetch`, `ReaderAt(offset)`, `Boxes`); `Frames/JxlFrameScan.Read`
    gives every `JxlFrame` (header, `JxlFrameDimensions`, `JxlToc` with `Sizes`/`Ids`/`Total`, `Offset`,
    `SectionsOffset`, `End`, `IsDisplayed`); `JxlFrameScan.CheckSize` refuses sizes over `DecodeLimits`.
  - `Frames/JxlFrameHeader` (all fields, flags constants, `Dimensions(codec)`), `JxlLoopFilter`, `JxlPasses`,
    `JxlBlendingInfo`, `JxlChromaSubsampling`; `Bitstream/JxlPermutation.Read(decoder, skip, size)` for coefficient
    orders.
  - `JpegXlCodec.Decode`/`DecodeFrames` read the file then throw `UnsupportedFormatException("JPEG XL pixel decoding is
    not available yet.")`: phase 4 replaces that for modular frames. Native formats (D4) are in `JxlFile.NativeFormat`.
  - `tests/Darkraise.AotTests/Modules/JpegXlChecks.cs` (3 checks) and `JpegXlSamples.cs` (embedded corpus files,
    `JxlIdentifyTests.The_AOT_samples_are_the_corpus_files` compares them); phase 4 adds a modular decode check there.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlModularCoreConformance|FullyQualifiedName~Aot|FullyQualifiedName~ModuleGuard"   # phase 4's check
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlIdentify|FullyQualifiedName~JxlProfile"   # phase 3's check, as a regression run
tools/build.sh src/Darkraise/Darkraise.csproj
python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 26 (JPEG XL phase 3, `5e2bdcd8a` ICC synthesis and `be2652111` the rest): build 0 errors 0 warnings; the phase
  check plus origin, header and registry tests: 694 tests, 691 passed, 3 failed (the two known failures below and the
  check-count pin, then fixed: `~Darkraise.Tests.Aot` 258 tests, 257 passed, the known `Models/Editing`). Every row of
  both corpora passes `JxlIdentifyTests` and `JxlProfileTests`; `JxlIccProfilesTests` 23 of 23.

## Not verified

- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14); all wait on the owner's push
  and dispatches. The JPEG XL corpora and `JpegXlChecks` have not run on CI or under NativeAOT: the AOT app was not
  published on this host this session.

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
- The AOT check count is pinned in five places: the four `--minimum-expected-checks` lines of
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(197, …)`).
- A new folder under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist with `JxlStage`; every new C# file needs a
  `PortedFileHeaderTests.Ported` row (ported, with the libjxl header) or a `JpegXlOriginTests.Written` entry.
- A `JxlBitReader` over a fetch buffers from its byte 0: take one per frame or section through
  `JxlCodestream.ReaderAt(offset)`, never one reader skipped across the file.
- A self-contained port (a libjxl file group with a narrow interface) went well as a background subagent in an
  isolated worktree (`isolation: worktree`, new files only, its own branch fast-forwarded here); the harness cuts that
  worktree from the primary checkout's `master`, so tell it to branch from `feat/imaging-wave-a`'s head.
- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
  The test project must compile as a whole: a test that needs an unmerged type breaks every filter.
- `docs/dforge` is git-ignored: files there need `git add -f`.
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files. `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <files>` by name, never a folder.
- A C# `u8` literal encodes `\x93` as two UTF-8 bytes: write binary magic as a byte collection.
- `djxl --metadata_out` reports the output's bit depth (32-bit float), not the file's; `jxlinfo -v` gives the file's.
- Read libjxl in parts (strip comments with `grep -v`); keep `jxlinfo` output short (`-v` lists every animation frame).

## Next

1. Mark phase 27 and JPEG XL phase 4 `(building from <head>)`, then read libjxl's `modular/` (`encoding/dec_ma.cc`,
   `encoding/context_predict.h`, `modular/encoding/encoding.cc`) and `dec_modular.cc` for the LF global, global and
   group streams, and build phase 4 as the JPEG XL plan writes it.
