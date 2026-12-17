# Imaging wave A handoff 35 — 2026-12-18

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
  `9b082e610` (the HEIC report); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-23 done (AVIF and HEIC built and verified).
  Next is phase 24, JPEG XL phase 1 (Corpus and references): `docs/dforge/plans/2026-12-16-jpeg-xl-decode.md` phase 1,
  built as written there. First step: mark phase 24 `(building from <head>)` in the wave plan and phase 1 in the JPEG XL
  plan, commit, then read the JPEG XL plan's decisions on the corpus (`jxl_generate.py`, `jpeg-xl`, `jpeg-xl-full`).
- The HEIC report `docs/dforge/plans/2026-12-16-heic-decode.verify.md`: asked 1-5, 7-9 done and checked; 6 (fuzz
  campaigns), 10 (four platforms) and A12 (serving job) not verified, waiting on the owner's push and dispatches; gap
  D4 (no real-device files; the public-sample nightly set deferred by owner choice 2). The AVIF and HEIC plans stay open
  until the owner accepts their reports.
- HM, libheif, libde265 and x265 are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`;
  the 140 `hevc-jctvc` streams are materialized in this checkout's ignored `conformance/hevc-jctvc/cases/`.

## Commands

```bash
f="tools/test.sh --project core"
python3 tools/tool-tests.py tools/tests/test_conformance_values.py      # JPEG XL phase 1's check, with:
DARKRAISE_CONFORMANCE_GATES=commit,nightly $f "FullyQualifiedName~JxlCorpusFloor"
python3 tools/conformance/generate.py jpeg-xl-full --materialize tests/assets/verification/conformance/jpeg-xl-full
git merge-base --is-ancestor master HEAD && echo "contains master"; python3 tools/gates/conformance_pending.py; python3 tools/gates/ratchet_held.py
```

## Done and checked

- Phase 23 (HEIC Verify): nine `dforge:judge-opus` reviewers and one judge; 4 High and 5 Medium findings fixed or
  recorded (`8c0ebff4b`..`705f692a8`), each confirmed by the judge; 26 Low listed in the report. After the fixes: the
  Release line (`Heic|Hevc|Fuzz|PortedFileHeader|ModuleGuard|SimdGuard|CheckRegistry|CodecRegistry|Serving.ServeBudget|Notices|HeifLayerContract`,
  commit and nightly corpora) 29,410 of 29,412 passed, the two known failures below; NativeAOT publish with no warning
  and 194 of 194 checks; gates 1, 2, 3, 12 pass; the touched tool tests pass with and without HM's references.

## Not verified

- Everything the HEIC and AVIF reports leave to CI: the push run (gate 5 with `serving-memory`), gate 13, the fuzz
  campaigns of gate 4 (`avif-decode`, `av1-frame`, `heic-decode`, `hevc-stream`, and the voided `serving`, `isobmff`,
  `metadata-read`), gates 6 and 14, gate 10 at the M8 close. All wait on the owner's push and dispatches.

## Gaps against the ask

- HEIC: no real-device files (decision 4) and no public-sample nightly set (owner choice 2); `hevc-jctvc` excludes
  seven zips.

## Gotchas

- Known failures that predate the JPEG XL work: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`
  (expects a 22-byte sniff; AVIF and HEIC sniff 32) and `ModuleGuardTests.Every_module_folder_has_a_check`
  (`Models/Editing` from `master`). Wide filters also fail on LFS objects this checkout has not fetched (`dds-rounding`,
  `vorbis`, the WebP benchmark images): read failures by cause before calling them regressions.
- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`.
- `docs/dforge` is git-ignored: new files there need `git add -f` (tracked ones commit normally, with a warning).
- `RectI` and `PixelBuffer` exist in both `Darkraise.Imaging.Primitives`/`.Pixels` and `Darkraise.Imaging.Testing`:
  alias them in test files. `register.json` is written with ASCII escapes (`json.dumps(..., indent=2)`).
- `csharpier format <files>` by name, never a folder (it reformats untouched files).
- A tool test that needs built references must sit under `skipUnless(references_built())` itself; check new tool
  tests with `XDG_CACHE_HOME` at an empty folder, as CI's `tools` job sees them.

## Next

1. Mark phase 24 (JPEG XL phase 1) building in the wave plan and the JPEG XL plan, then build it as written there.
