# Imaging wave A handoff 24 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: the `docs(imaging)` commit
  that updates this note, after the merge of `master` (`5696bb033`); nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-13 done (13 is HEIC phase 1, closed in
  `5304d1d3c`). Next: wave phase 14, HEIC phase 2 "Bitstream and parameter sets" of
  `docs/dforge/plans/2026-12-16-heic-decode.md`; nothing of it is started.
- HEIC phase 2 creates `src/Darkraise/Imaging/Codecs/Heic/` (it does not exist yet): `Codecs/Heic/Hevc/Bitstream/`,
  `Codecs/Heic/HeicCheckpoints.cs`, tests under `tests/Darkraise.Tests/Imaging/Codecs/Heic/Hevc/` beside the existing
  `HevcCorpusFloorTests.cs`. The new `Heic/Hevc/*` folder gets its `ModuleGuardTests` allowlist row in the same phase.
  The values the parameter-set tests compare against are in `tests/assets/verification/conformance/hevc/cases.json`;
  D2 (profile scope by tool) and D11 (untrusted input) say what is refused and with which exception type.
- Phase 2 writes from ITU-T H.265, not from HM (D4 lists what is ported: CABAC tables, intra prediction, transforms,
  scaling lists, deblocking, SAO). Whichever later phase first ports from HM uses the origin
  `https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0` and lists its files in the HM section of
  `THIRD-PARTY-NOTICES.md` (HEIC Log, the last entry).
- The LFS files of `conformance/hevc` (100), `hevc-vectors` (10) and `conformance/dds` are fetched in this checkout. `conformance/heic`
  is not committed until HEIC phase 7.
- HM, libheif, libde265 and x265 are built in
  `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/` (`bin/`, sources in `src/`). All
  147 JCT-VC zips are in `~/.cache/darkraise-conformance/<sha256>.zip`.
- `master` (`46a89b369`) was merged into the branch at the owner's request on 2026-12-17 (`5696bb033`): gate 1 passes.
  The conflicts were list merges (master's DDS, Vorbis and model formats beside the branch's AVIF decoder): the codec
  lists in `CLAUDE.md` and `CodecRegistry.cs`, the fuzz selector targets in `tools/fuzz/run.py` and the fuzz README,
  `.gitattributes`, and the AOT check count, 159 at the base + 12 + 15 = 186 in `CheckRegistryTests` and the three
  workflow `--minimum-expected-checks`. The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
$f "FullyQualifiedName~Heic.Hevc.ParameterSet|FullyQualifiedName~Heic.Hevc.HevcMalformed"   # phase 2's check
$f "FullyQualifiedName~Codecs.Heic.HevcCorpusFloor"                                         # phase 1's check
$f "FullyQualifiedName~PortedFileHeader"                                                    # origin headers vs notices
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic"   # the plan's checks run with this, so pointers fail
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 900 python3 tools/conformance/hevc_build.py   # prints bin/
tools/warnings.sh core Imaging/Codecs/Heic/                                                 # warnings a phase adds
```

## Done and checked

- HEIC phase 1 is committed and closed (`57ea1b1ad` the `hevc-jctvc` corpus, `5304d1d3c` its Log entry and the
  marks); the full `hevc_jctvc_generate.py --out` run's results are in the HEIC Log (140 rows, 413 pictures, seven
  zips excluded with reasons). Checked here by reading the commits and the Log, not by rerunning the phase check.
- `THIRD-PARTY-NOTICES.md` now has an HM section (HM's `COPYING` verbatim from the cached HM-18.0 source) covering
  `tools/conformance/hevc_hm_patches/` and the HM lines copied into `tools/conformance/hevc_vectors.cpp`; the HEVC
  corpora section, which covers the Kodak-derived streams and `hevc-jctvc`, was already there. Checked:
  `$f "FullyQualifiedName~PortedFileHeader"` passed after the change.

## Not verified

- Eight core tests fail on the merged head, none from the merge (judged from the code, not by running either parent):
  - On the branch before the merge (the AVIF epic's lines left them unchanged; its verify filter did not include them):
    `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders` (the AVIF decoder's 32-byte sniff is now
    the longest, the test still expects 22), `ServingLayeringTests.Layering` (A31 says `Codecs.Avif` references
    nothing beyond IO, the codec root, `Pixels` and `Primitives`; the AV1 decoder now uses `Codecs.Heif`), and the
    acceptance tests `a25_the_fuzz_job_passes_seeds_only_for_the_decode_targets…` (the `avif-decode` and `av1-frame`
    seed lines) and `FuzzHarnessAcceptanceTests.a1_list_prints_every_target_as_json` (the AVIF targets missing from
    its expected list).
  - On `master`: `src/Darkraise/Models/Editing` (since `93da80392`) has no AOT check, which fails
    `ModuleGuardTests.Every_module_folder_has_a_check` and the acceptance tests that call it (WebP A26, simple formats
    A28, AOT matrix A12).
  The push run (gate 15) fails until they are fixed; the owner decides who fixes the `master` one.

- HEIC phase 1's check (`HevcCorpusFloor` and the three tool test files) was not rerun after `57ea1b1ad`; handoff 23
  recorded them passing before it. Run them once before phase 2 if anything looks off.
- Two runs of `heic_generate.py` giving equal bytes (x265 determinism with `pools=none`) is not checked; it matters at
  HEIC phase 7, which commits that output.

## Gaps against the ask

- `hevc-jctvc` excludes seven zips. Three of them (RPS_D_ericsson_6, RPS_E_qualcomm_5, RAP_B_Bossen_2) fail only
  because the cut removes pictures their reference picture sets name; keeping a picture only when its RPS's entries are
  all kept would admit the first two, and needs the slice header's RPS parsed (HEIC Log). Phase 2's slice-header parser
  could later serve that; it is not part of phase 2.

## Gotchas

- HM's headers put `std` in scope: a helper named `list` (or other std names) is ambiguous in `hevc_vectors.cpp`.
- HM writes its libraries and programs into its own source tree (`lib/umake/…/release`, `bin/umake/…/release`).
- HM option names: `--MaxCuDQPDepth` (not `CuQpDeltaSubpartitionSize`); unknown options fail the encoder.
- HM prints some warnings without a newline, so a `POC` line can start mid-line: use `hevc_jctvc_generate.poc_lines`.
- TAppEncoder exits 0 and writes an empty stream when its input file is short; the generator and the floor test refuse
  empty streams.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.
- An edit while `tools/test.sh` builds is compiled into that run: wait for its build first.
- `PortedFileHeaderTests.NoticesFault` shortens only GitHub origins: an HM origin must appear in the notices as written.

## Next

1. Read HEIC plan D2, D3, D11 and phase 2, and the `parameterSets` and `sliceHeaders` fields of `conformance/hevc/cases.json`; then write the
   first parameter-set test (VPS/SPS/PPS of one `conformance/hevc` stream against `cases.json`) under
   `tests/Darkraise.Tests/Imaging/Codecs/Heic/Hevc/`, and the NAL unit and RBSP reader it needs.
