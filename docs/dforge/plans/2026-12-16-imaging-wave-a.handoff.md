# Imaging wave A handoff 51 — 2026-12-18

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
- Owner choice 6 (JPEG XL plan Log): the two fuzz stores hold copies of their seeds (no LFS include lines in `ci.yml`).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `5c97445e5` (phase 13 part a: `JxlCheckpoints`, `JxlCancellationTests`, `JxlLimitsTests`, `JxlThreadingTests`);
  nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-35 done; phase 36 (JPEG XL phase 13) is marked
  `(building from 25ec430)` in both plans and continues in session 36, the phase's second session. After it, phase 37
  is the JPEG XL Verify.
- Part b's work in progress, set aside uncommitted: `/var/tmp/claude/claude-0/s/876248245810/scratchpad/jxl-phase13-fuzz-wip.tar`
  (extract at the checkout root with `tar -xf`; it also holds `jxl-fuzz-registration.patch`, apply with `git apply`, and
  `peak/`, the candidate peak inputs, which belong in a scratch folder, not the tree). It holds
  `tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs` and `JxlJbrdTarget.cs` (with `Store`/`Unstore` for the
  `jbrU` form), `tests/Darkraise.Tests/Imaging/Fuzzing/JxlDecodeTargetTests.cs` and `JxlJbrdTargetTests.cs`, and the
  stores `tests/assets/verification/fuzz/jxl-decode/` (72 seeds, 16-file corpus, dict, empty ledger, `repros/.gitkeep`)
  and `fuzz/jxl-jbrd/` (12 seeds, dict, ledger, repros). None of it was built or run. If the tarball is gone, rebuild it
  from the Next list below; nothing in it is hard to redo.
- libjxl 0.11.2 source and tools: as handoff 50 (`~/.cache/darkraise-conformance/...`, `cjxl`/`djxl`/`jxlinfo` in
  `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`). Pillow 12.3 is installed (for a peak JPEG).
- The HEIC and AVIF reports stay open until the owner accepts them (as handoff 50).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlCancellation|FullyQualifiedName~JxlLimits|FullyQualifiedName~JxlThreading"   # part a, under 2 minutes
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~Fuzz|FullyQualifiedName~ServingTarget|FullyQualifiedName~CodecDocumentation|FullyQualifiedName~PortedFileHeader"   # the phase's check (background, several minutes)
tools/test.sh --project core -c Release "FullyQualifiedName~JxlDecodeTargetTests|FullyQualifiedName~JxlJbrdTargetTests|FullyQualifiedName~ServingTargetTests"   # peak inputs measured in Release (the Timing rows)
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_workflows.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 13 part a (`5c97445e5`): `JxlCancellation|JxlLimits|JxlThreading|JpegXlOrigin|JxlReconstruction|
  JxlVarDctConformance|JxlFilterConformance` (gates commit,nightly) 99 of 99 before formatting; csharpier then changed
  layout only. The checkpoint edits are output-neutral (each replaces a `ThrowIfCancellationRequested` in place).

## Not verified

- Part b (everything in the tarball) was never compiled or run.
- The whole JPEG XL suite was not rerun after phase 12 or part a; the rows its kernels and checkpoints touch were.
- As handoff 50: the JPEG XL corpora, `JpegXlChecks` and the `simd Jxl*` checks have not run on CI or Arm; noise with a
  preview frame has no row; everything the HEIC and AVIF reports leave to CI.

## Gaps against the ask

- As handoff 50 (HEIC real-device files and nightly set; JPEG XL preview only synthetic, XYB ICC synthesis, owner
  choices 2 and 4, modular YCbCr and tone mapping not built, patch work bounded only as libjxl bounds it).
- Owner choice 6: A8's "LFS include lines" are not added; the seeds are copied into the stores instead.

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
- `tools/fuzz/run.py` reads `--seeds` directories flat (non-recursive): a corpus that keeps cases in folders seeds nothing.
- `ServingTargetTests` asserts `jxl-header` directly precedes `serving` in `FuzzTargets.All`; D19 anchors the new
  targets after `JpegDecodeTarget`, and `PngDecodeTargetTests.Ids` pins the whole order.
- A new `ci.yml` seed line needs its twin in `tools/tests/test_workflows.py` (the `seeds` list near line 980).
- The cancellation survey of every corpus case's checkpoints is in `JxlCancellationTests`' choice of rows; a JPEG XL
  test that needs a site per case can reuse it.

## Next

1. Restore part b from the tarball, then finish it: register `fuzz.jxl-decode` and `fuzz.jxl-jbrd` in `register.json`
   (beside `fuzz.jxl-header`, through `generate.write_json`); write the `jbrU` seeds (`JxlJbrdTarget.Store` of each jbrd
   seed, `<id>-jbrU.jxl`) and `fuzz-jbrd`'s corpus (first 16 seeds of at most 4,096 bytes); make both `fuzz-worst.jxl`
   peak inputs (decode: candidates in `peak/`, e.g. 1024x1024 VarDCT with EPF 3, Gaborish and photon noise, 892 KB; jbrd:
   a 1024x1024 progressive JPEG with many scans from Pillow, recompressed with `cjxl --lossless_jpeg=1`), measure them in
   Release and record the figures in the targets' remarks; add the two seed lines to `ci.yml` after `jpeg-decode`'s and
   to `test_workflows.py`; the fuzz README section; serving's JPEG XL seed (`seeds/jxl.jxl`, the seed-name list in
   `ServingTargetTests`) and a JPEG XL peak input test (owner rules if over 20 s; in the run, log an owner choice).
2. `JxlMalformedTests`: named damages built from corpus files (truncations, box sizes past the end or under 8, jxlp out
   of order, no codestream box, damaged brob), each with its expected type.
3. `## JPEG XL` README section after `## JPEG` with `ReadmeJpegXlSample` (`CodecDocumentationTests`, marker
   `jpeg-xl`), the README's codec count and namespace row, CLAUDE.md's codec lists; then the phase check, gates 1, 3, 12,
   mark phase 36/13 done in both plans and commit.
