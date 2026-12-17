# Imaging wave A handoff 40 — 2026-12-18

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
  `c308e1ca2` (phase 27); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-27 done; next is phase 28 (JPEG XL phase 5,
  modular transforms and channels), session 19. Build it as `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 5
  writes; mark both headings `(building from <sha7>)` first. The commit set's LFS objects are pulled and
  `jpeg-xl-full` is materialized in this checkout.
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What phase 4 left for phase 5 to build on:
  - `Modular/JxlModularDecoder.Decode` reads `JxlGroupHeader` (use_global_tree, `JxlWpHeader`, transform count) and
    throws `UnsupportedFormatException` for any transform: phase 5 reads the Transform bundles there, runs
    `MetaApply` before decoding and the inverses after (`ModularGenericDecompress`'s `undo_transforms`; the global
    stream keeps its transforms for `FinalizeDecoding`, and dec_modular.cc's single-RCT `global_transform` case).
  - `Modular/JxlModularFrame` (dec_modular.cc): `DecodeGlobalInfo` already sizes extra channels by their upsampling
    shift; `ColorPlanes()` converts colour only; phase 5 adds `int_to_float` (float samples) and the extra channels.
  - `Frames/JxlFrameDecoder.RefuseWhatIsNotBuilt` lists what each later phase lifts (extra channels, float samples
    are phase 5's); `Render/JxlImageOutput` writes 1 or 3 channels, its `Interleaved`/`NativeFormat` already carry
    alpha modes and CMYK (D4).
  - `JxlConformance` (tests) decodes into Float32, orients and compares; it asserts the delivered profile equals
    `reference.icc` (conversion waits for phase 8) and compares frame 0 only (animation is phase 10).
  - `JpegXlChecks` has 4 checks (pinned count 198 in four workflow lines and `CheckRegistryTests`).
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlModularConformance|FullyQualifiedName~JxlExtraChannel"   # phase 5's check
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlModularCoreConformance|FullyQualifiedName~JxlEntropyTests|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~ModuleGuard"   # phase 4's check, as a regression run
tools/build.sh src/Darkraise/Darkraise.csproj
python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 27 (JPEG XL phase 4, `c308e1ca2`): build 0 errors 0 warnings; the phase check plus origin, header, identify,
  entropy and profile tests: 598 tests, 596 passed, 2 failed (the known `Models/Editing` guard and an ANS-state
  refusal the entropy split had dropped, restored); rerun `~JxlEntropyTests|~JxlModularCoreConformance`: 25 of 25.
  All 14 `modular-core` rows decode exactly; the new AOT check passed under the JIT (`CheckRegistryTests`).

## Not verified

- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14); all wait on the owner's push
  and dispatches. The JPEG XL corpora and `JpegXlChecks` have not run on CI or under NativeAOT: the AOT app was not
  published on this host. Integer (UInt8/UInt16/Float16) delivery is exercised only by the AOT check's Gray8 decode;
  libjxl's fast tracks ported for exactness (single-value fill, fjxl gradient runs) have no corpus row proving them.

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
- The entropy split is `JxlEntropyCode` (shared) plus `JxlEntropyDecoder.Create(code, reader, maxSymbols,
  distanceMultiplier)`; keep the metadata tests' behaviour (D2), as the dropped ANS-state check showed.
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

1. Mark phase 28 and JPEG XL phase 5 `(building from <head>)`, then read libjxl's `modular/transform/` (`transform.h`
   and `.cc` for the bundle and `MetaApply`, `rct.cc`, `palette.cc`/`palette.h`, `squeeze.cc`) and `dec_modular.cc`'s
   `int_to_float` and extra-channel output, and build phase 5 as the JPEG XL plan writes it.
