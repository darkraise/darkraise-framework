# Imaging wave A handoff 45 — 2026-12-18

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

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after
  `7f3ba675f` (7c, phase 7 done) and `70f2b25f2` (7b); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-30 done (30 = JPEG XL phase 7). Next is phase 31,
  JPEG XL phase 8 (colour output and HDR), session 25 of the plan's list (sessions run one behind the list since phase
  29 took three; the run's cap is planned plus three).
- libjxl 0.11.2 source: `~/.cache/darkraise-conformance/ab38928f7f6248e2a98cc184956021acb927b16a0dee71b4d260dc040a4320ea.tar.gz`
  (extract to the session scratchpad); `cjxl`/`djxl`/`jxlinfo` in `~/.cache/darkraise-conformance/metadata-libjxl-b3d424a8b6f790d2/bin`.
- What decodes now (`Frames/JxlFrameDecoder.cs`, `RefuseWhatIsNotBuilt` lists it): a still image whose frames before
  the displayed one are LF frames (saved in `dcFrames[level - 1]` before the colour transform); modular frames without a
  colour transform or in XYB (no filters); 4:4:4 XYB VarDCT with Gaborish, EPF, any number of passes, DC its own or an
  LF frame's; 4:4:4 YCbCr VarDCT of gray images (`Render/JxlYCbCrStage.cs`, gray = R). Each group's sections of every
  pass are read together (`JxlVarDctFrame.DecodeAcGroup(readers[])`). XYB output: `JxlImageMetadata.OutputEncoding`
  (SetFromMetadata, CanOutputToColorEncoding) — the frame decoder applies `JxlXybStage` and `JxlFromLinearStage` with
  its transfer (only sRGB and linear are ported: `IsPorted`); an image that falls back to linear sRGB gets the sRGB curve
  in `JxlImageOutput.Write` for an integer choice, the header carrying the synthesised profile (D5);
  `ImageInfo.IccProfile` stays the file's own profile (`JxlProfileTests`).
- Still refused, for phase 8: YCbCr frames of colour images and subsampled chroma (chroma upsampling), non-XYB VarDCT
  without a colour transform, XYB output in encodings other than sRGB-primaries or gray, D65, sRGB or linear (P3, Rec.
  2020, custom primaries and white point, DCI, 709, gamma, PQ, HLG, tone mapping). Phase 8's theory class
  `JxlColourConformance` does not exist yet: write it as `JxlFilterConformanceTests` is, over `JxlConformance.Rows("colour")`
  (28 synthetic `colour` rows, 13 `jbrd` rows whose `pixelArea` is `colour`).
- The HEIC and AVIF reports stay open until the owner accepts them; HEIC's asked 6 and 10 and A12 wait on the owner's
  push and dispatches (`docs/dforge/plans/2026-12-16-heic-decode.verify.md`).

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlColourConformance|FullyQualifiedName~JxlColor"   # phase 8's check
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JpegXl|FullyQualifiedName~Jxl|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Darkraise.Tests.Aot|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Imaging.Tests.Architecture"   # whole JPEG XL suite and guards, 766 tests
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 tools/build.sh src/Darkraise/Darkraise.csproj
timeout 600 python3 tools/tool-tests.py tools/tests/test_conformance_values.py
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 7 / wave phase 30 (`70f2b25f2`, `7f3ba675f`): the whole JPEG XL suite with registry, AOT, origin and
  architecture tests, 766 tests, failures only the three known ones and bike and progressive (owner choice 3); every
  other `filters` row within limits (bicycles exact, grayscale peak 2.3e-4, `synth-lf-frame-1`/`-2` 4.1e-5 and 3.8e-5,
  the gray JPEG rows pass). Passes checked against djxl on cjxl files (peaks 1.1e-5 to 2.6e-5, modular exact); the 8-bit
  sRGB fallback against `djxl --color_space=Gra_D65_Rel_SRG` (at most one level). Gates 3 and 12 pass; the branch
  contains `master`; `test_conformance_values.py` 13 of 13.

## Not verified

- The JPEG XL corpora and `JpegXlChecks` (201 checks now, the LF-frame decode added) have not run on CI or under
  NativeAOT: the AOT app was not published on this host. The five pinned counts are 201.
- Everything the HEIC and AVIF reports leave to CI (push run, gates 4, 5, 6, 10, 13, 14).

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2 of that plan); `hevc-jctvc`
  excludes seven zips.
- JPEG XL: no preview case exists yet (phase 10 must build one or report the gap). `JxlIccProfiles.Create` returns
  null for the XYB colour space (logged). Owner choice 2 loosens D16's synthetic VarDCT peak to 1e-4 (a `gap` row for
  A1 in the report names it). Owner choice 3 moves bike and progressive from phase 7's check to phase 9's.

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`,
  `ModuleGuardTests.Every_module_folder_has_a_check` (`Models/Editing`) and `ServingLayeringTests.Layering`. Wide
  filters also fail on unfetched LFS objects: read failures by cause.
- D5 is easy to break: `ImageInfo.IccProfile` is always the file's own description; only `ImageHeader.IccProfile`
  follows the delivered rows. `JxlProfileTests` catches a change.
- djxl's default PNM/PNG output of an XYB image with an ICC profile goes through its CMS to the original profile; pass
  `--color_space=…` (e.g. `RGB_D65_SRG_Rel_SRG`) to compare with the codec's integer output. Its npy output is the
  corpus's reference form (`djxl x.jxl x.npy`).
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

1. Read JPEG XL plan phase 8 and D5, write `JxlColourConformanceTests`, run it to list each `colour` row's refusal,
   then port the from-linear transfers (709, gamma, DCI, PQ, HLG), the primaries and white-point matrices
   (SetColorEncoding), tone mapping, and the colour YCbCr path with chroma upsampling.
