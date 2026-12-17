# Imaging wave A handoff 37 — 2026-12-18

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
  `084561a8a`; nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-25 done (AVIF and HEIC built and verified, JPEG
  XL phases 1-2). Next is phase 26, JPEG XL phase 3 (codec, headers, frame headers, Identify):
  `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 3 with D1, D3-D6, D10, D18, D19, built as written there. First
  step: mark phase 26 `(building from <head>)` in the wave plan and phase 3 in the JPEG XL plan, commit, then
  `git lfs pull --include "tests/assets/verification/conformance/jpeg-xl/**"` and read
  `src/Darkraise/Imaging/Codecs/JpegXl/` and the AVIF or HEIC codec as the shape to follow.
- The shared readers now live in `Codecs/JpegXl/Bitstream` (`JxlBitReader`, `JxlEntropyDecoder` with a plain symbol
  cap, `JxlHeader`, `JxlIccPredictor`, `JxlReadLimits`) and `Codecs/JpegXl/Container/JxlBoxes.cs` (box types, walk,
  `CodestreamParts`); the metadata module fills `JxlReadLimits` through `MetadataLimits.ToJxl()`. `JxlHeader` reads
  only what metadata needs (orientation, ICC); phase 3 extends it for the codec. Both folders are allowlisted in
  `ModuleGuardTests` with D18's wording; `JpegXlOriginTests`' `Written` list takes each new non-ported file.
- JPEG XL corpora: `tests/assets/verification/conformance/jpeg-xl` (71 cases, LFS, committed) and `jpeg-xl-full`
  (27 suite rows; its 620 MB of files are materialized in this checkout's ignored `cases/`). The JPEG XL plan's Log
  holds phase 1's and 2's decisions and the findings phases 6-10 need (VarDCT limit risk, spot unrendered, no preview
  case).
- libjxl 0.11.2's `cjxl`/`djxl`/`jxlinfo` are in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`;
  its source is cached as `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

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

- Phase 25 (JPEG XL phase 2, `084561a8a`): readers moved, LZ77 clamped (`lz77-before-start` and `lz77-at-start` decode
  rows), libjxl notices and origin headers, `JpegXlOriginTests`, fuzz prefixes and sources. Checked: the phase check
  once, 725 tests, 721 passed, 2 skipped, 2 failed, both predating the phase (see Gotchas).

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

1. Mark phase 26 (JPEG XL phase 3) building in the wave plan and the JPEG XL plan, then build it as written there.
