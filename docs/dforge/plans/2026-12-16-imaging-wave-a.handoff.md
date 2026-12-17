# Imaging wave A handoff 41 — 2026-12-18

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
  `90f16c6eb` (phase 28) and `d8efd3e46` (the `PointD` guard fix); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-28 done; next is phase 29 (JPEG XL phase 6,
  VarDCT core), session 21 (session 20, phase 28's second, went unused). Build it as
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 6 writes; mark both headings `(building from <sha7>)` first.
  Its rows: `synth-vardct-d1`, `-d4`, `-gray`, `-groups` (commit corpus only). The commit set's LFS objects are pulled
  and `jpeg-xl-full` is materialized in this checkout.
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What phases 4-5 left for phase 6 to build on:
  - `Frames/JxlFrameDecoder.Decode` runs the sections in order (LF global with `ReadDcQuant`, LF groups, HF global,
    pass groups) for modular frames only; `RefuseWhatIsNotBuilt` lists what each later phase lifts (VarDCT, XYB and
    YCbCr are phase 6's; spot colours and upsampled extra channels phase 9's).
  - `Modular/JxlModularFrame`: `ModularDcStream`/`ModularAcStream` ids, `DecodeGroup` (min/max shift brackets) and
    `Finish` (undo transforms, then colour and extra planes as float, `int_to_float` for float samples). VarDCT needs
    its modular DC, AC metadata and quant-table streams (ids already laid out) and dec_modular.cc's XYB branch of
    `ModularImageToDecodedRect` (`MultiplySum`, the DC quant factors) for the modular part of a VarDCT frame.
  - `JxlDecodedFrame(Width, Height, Color, Extra)` feeds `Render/JxlImageOutput.Write`, which delivers colour plus
    alpha (or black, as inverted CMYK) and writes 8-bit output with libjxl's dither.
  - `JxlChannel` is a placeholder until allocated; `JxlDecodeBudget.Release` gives back replaced buffers.
  - `JpegXlChecks` has 5 checks (pinned count 199 in four workflow lines and `CheckRegistryTests`).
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

- Phase 28 (JPEG XL phase 5, `90f16c6eb`): build 0 errors 0 warnings; the phase check: 12 of 12, all eight `modular`
  rows within their limits (synthetic ones exact). With the phase 4 regression set and the origin, header, identify,
  profile, registry and guard tests: 693 tests, 690 passed, 3 failed — the two known failures and
  `CodecModuleBoundaryTests` (`PointD` from phase 3), fixed in `d8efd3e46`; `~Imaging.Tests.Architecture` then: 58
  tests, the one failure the known `ServingLayeringTests`. Gates 1, 3 and 12 pass. The new AOT check passed under the
  JIT (`CheckRegistryTests`).
- Squeeze, alpha (straight and premultiplied), gray with alpha, CMYK and CMYK with alpha, multi-group RCT and squeeze,
  16-bit and float squeeze, an RGBA palette and a lossy delta palette with the weighted predictor: 14 cjxl-made files
  equal djxl's float output exactly, every channel, through a temporary test (not committed; see the Log).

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

1. Mark phase 29 and JPEG XL phase 6 `(building from <head>)`, then read libjxl's `dec_group.cc`, `ac_strategy.cc`,
   `quant_weights.cc`, `quantizer.cc`, `chroma_from_luma.cc`, `dct_scales.cc`, `dct-inl.h`, `dec_transforms-inl.h`
   and `dec_xyb.cc`, and build phase 6 as the JPEG XL plan writes it.
