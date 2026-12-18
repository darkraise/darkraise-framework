# Imaging wave A handoff 50 — 2026-12-18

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
  `7d71ee04c` (phase 12, SIMD kernels) and `8ab616f72` (jbrd scan work charged); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-35 done (35 = JPEG XL phase 12). Next is phase 36,
  JPEG XL phase 13 (untrusted input, fuzz, documentation), the plan's session 35 (sessions 33 and 34 went unused; the
  run's cap is planned plus three). After it, phase 37 is the JPEG XL Verify.
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What decodes now: every frame, coalesced as libjxl does, modular frames with Gaborish and EPF, the preview, and
  `JpegXlCodec.TryReconstructJpeg`. D13's kernels are generic over `IJxlLane<T>` (`Codecs/JpegXl/Simd/`), dispatched on
  `JxlSimd.Width`. Still refused: modular YCbCr frames, XYB images in an encoding the codec cannot output, blending in
  an XYB image's substitute encoding, and a jbrd file with a preview or more than one frame.
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlVarDctConformance|FullyQualifiedName~JxlFilterConformance|FullyQualifiedName~SimdGuard|FullyQualifiedName~Aot"   # phase 12's check (plus the NativeAOT publishes the JPEG XL plan names)
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlReconstruction"   # phase 11's rows, 20 tests, under a minute
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlAnimationConformance|FullyQualifiedName~JxlUninitialised"   # phase 10's rows, about 4 minutes
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Imaging.Tests.Architecture"   # whole JPEG XL suite and guards, about 853 tests, several minutes (background)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
timeout 900 python3 tools/conformance/jxl_generate.py --corpus jpeg-xl --out <scratch dir>   # regenerates the commit corpus byte for byte; diff it against the committed one
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 12 / wave phase 35: `JxlVarDctConformance|JxlFilterConformance|JxlColourConformance|JxlFeatureConformance|
  JxlReconstruction` (gates commit,nightly) 84 of 84 at the host's 256-bit width; `Darkraise.Tests.Aot|JpegXlOrigin|
  PortedFileHeader` 286 of 287, the failure the known `Models/Editing` guard; NativeAOT publishes of `darkraise-aot`
  (warning-free) pass `--module Imaging/Codecs/JpegXl` 18 of 18 at `--expect v128` and, built at x86-64-v3, at
  `--expect v128,v256`. Gates 1, 3, 12 pass. The AOT check count is 212 in all five places.
- `8ab616f72`: `JxlJpegWriter` charges every scan's blocks to the budget before writing (a background security review
  of phase 11); `JxlReconstructionTests` 21 of 21.

## Not verified

- The JPEG XL corpora, `JpegXlChecks` and the nine `simd Jxl*` checks have not run on CI or on Arm (the branch
  nightly's `aot=true` legs run osx-arm64 and linux-arm64).
- The whole JPEG XL suite was not rerun after phase 12; the rows its kernels touch (VarDCT, filters, colour, features,
  reconstruction) were. The modular and animation rows go through Gaborish, EPF and the output stages too.
- Noise with a preview frame before it has no row.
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
  `.github/workflows/portable-tests.yml` and `ci.yml`, and `CheckRegistryTests` (`Assert.Equal(212, …)`).
- A new JPEG XL lane member that touches a vector goes into `SimdGuardTests.JxlLaneMembers`; a new kernel is a generic
  body over `IJxlLane<T>` with a `simd` check in `SimdChecks.JpegXl.cs`.
- A NativeAOT publish: `TMPDIR` on the root disk (the session scratchpad), under the memory cap, one at a time;
  `darkraise-aot --module Imaging/Codecs/JpegXl` runs the 18 JPEG XL checks in seconds.
- Phase 13 (A7) needs a cancellation test of a large baseline jbrd write: `JxlJpegWriter` checks the token per marker
  and per MCU row; the Brotli part and the coefficients are charged to `JxlDecodeBudget`.
- Every new C# file needs a `PortedFileHeaderTests.Ported` row or a `JpegXlOriginTests.Written` entry; a new folder
  under `Codecs/JpegXl` goes into `ModuleGuardTests`' allowlist.
- Commands that `cd` into a subfolder move the session's working directory; give `tools/test.sh` and `tools/build.sh`
  calls a leading `cd` to the checkout.
- `tools/test.sh` prints failed names only; assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: `git add -f`. `register.json` and the corpus JSON are written with
  `generate.write_json`, which round-trips the committed files byte for byte.
- `csharpier format <files>` by name; it does not rewrap comments, so wrap long comment lines by hand.

## Next

1. Read JPEG XL plan phase 13 with D10, D11, D17 and A7/A8/A10, and build it: the two fuzz targets with seeds and
   replay rows, `JxlMalformedTests`, `JxlLimitsTests`, `JxlCancellationTests` (a large baseline jbrd write included),
   `JxlThreadingTests`, peak-input tests, `ReadmeJpegXlSample`, the imaging README and CLAUDE.md's codec lists.
