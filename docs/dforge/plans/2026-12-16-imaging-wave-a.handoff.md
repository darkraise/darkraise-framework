# Imaging wave A handoff 22 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: the `docs(imaging)` commit after `340a8df62`, nothing pushed.
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-12 done; phase 13 (HEIC phase 1 of
  `docs/dforge/plans/2026-12-16-heic-decode.md`) is marked `(building from 7f000393d; split at handoff 20)`: this session
  deliberately split it, as the plan's Sessions line allows (1a: HM, patches, vectors, `hevc`; 1b: `hevc-jctvc`, the
  HEIF generator). It was not interrupted; no reconcile is needed beyond reading this note.
- Built this session (commits `b296680d3`, `46d917923`, `c72d445bb`): `tests/assets/verification/conformance/hevc/source.json`
  (HM pin and patch hashes only, no cases yet), `tools/conformance/hevc_hm_patches/{1-trace,2-counts,3-malformed,4-vectors}.patch`,
  `tools/conformance/hevc_build.py`, `tools/conformance/hevc_vectors.cpp`, `.gitattributes` (`*.patch -text`), and five
  build decisions in the HEIC plan's Log (trace format, the `coeff-range` fault replacing "last position outside its
  block", the kernel list, libheif without PNG/JPEG).
- The references are built in `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/`: `bin/`
  holds `TAppEncoder`, `TAppDecoder` (patched), `dec265`, `heif-enc`, `heif-dec`, `heif-info`, `hevc_vectors`; `src/HM`
  is the patched tree, `prefix/` holds libheif, libde265, x265.
- Kodak sources for the HM streams: `tests/assets/verification/benchmark/png/images/kodim*.png` (LFS, present here).
- Gate 1 still fails at the head: `master` gained the data programme's commits on 2026-12-17; the owner decides when
  `master` is merged into the wave branch. The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 3000 python3 tools/conformance/hevc_build.py   # prints bin/
python3 tools/conformance/hevc_build.py --check
B=$(python3 tools/conformance/hevc_build.py --check); $B/hevc_vectors <kernel>    # transform dequant intra deblock-luma deblock-chroma sao cabac-init cabac binarization
DARKRAISE_HM_TRACE=t.txt DARKRAISE_HM_COUNTS=c.jsonl $B/TAppDecoder -b s.hevc -o out.yuv   # "@ name x y values" lines; one JSON line per picture
$B/TAppEncoder -c <HM>/cfg/encoder_intra_main.cfg -i in.yuv -wdt W -hgt H -fr 1 -f 1 -q 22 --SEIDecodedPictureHash=1 [--MalformedSliceData=early-end|qp-delta|escape-prefix|coeff-range] -b s.hevc -o /dev/null
python3 tools/tool-tests.py <tools/tests/test_*.py ...>
python3 tools/conformance/generate.py hevc <new dir>    # about 10 s; then copy over conformance/hevc and rerun hevc_vectors.py syntax-trace
```

## Done and checked

- The four patches apply cleanly to the pinned archive and reproduce the edited tree (`diff -r` empty); HM builds with
  them; two test streams (72x40 Kodak crops, one with transform skip, slices, WPP and QP deltas) decode with HM's MD5
  check OK, and `dec265`'s output equals HM's byte for byte.
- The trace writes one `@` line per element kind used; the counts file gives one JSON line per picture (checked on the
  test streams). Each `--MalformedSliceData` kind changes the stream and is seen in the trace (level −40002, a 33-bit
  escape, `cu_qp_delta` 26) or stops HM (`early-end`).
- `hevc_vectors` runs all nine kernels (312, 360, 490, 1200, 600, 400, 256, 160, 240 cases; each file under 2 MiB);
  the CABAC and binarization kernels round-trip through HM's decoder; luma deblocking reaches all three decisions.
- `tools/tests/test_conformance_generate.py` and `test_conformance_pending.py` pass with the new files; gate 3 reports
  nothing pending.

- Handoff 21 (`f01582150`): `tools/conformance/hevc_vectors.py` writes the nine harness kernels (4.9 MB, in Git LFS at
  the commit gate, register row `verification.hevc-vectors`, README section "HEVC vectors"); regenerating `cabac-init`
  gives the committed file byte for byte. `tools/tests/test_hevc_vectors.py` (13 tests, the reference ones included)
  and the register tool tests pass; the core run filtered to `Imaging.Tests.Verification|Imaging.Tests.Conformance|
  VerificationAssetsPointer|ImagingAssemblyTests` passed 4,973 of 4,974: `SharedAssets_MatchTheirRecordedHashes`
  fails on `corpus/dcp/sony-ilce6400-adobe-standard-no-tables.dcp`, an LFS pointer never pulled in this checkout.

## Not verified

- `hevc_build.py` was run end to end once (libraries) and its tool step rebuilt `hevc_vectors` after each edit; a clean
  run from an empty cache after the last edits was not repeated (the key includes the pins and patches, so it would
  rebuild everything; about 5 minutes).

- Handoff 22 (`fa682984d`, `340a8df62`): `tools/conformance/hevc_generate.py` (registered in `generate.py` as the values
  corpus `hevc`, with `--tools` and `--inputs`) and `conformance/hevc/` (100 streams: 44 decode, 48 malformed, 8
  unsupported; seven rows carry `"trace"`), `hevc-vectors/syntax-trace.json` (354 KB), register row `conformance.hevc`,
  README section "HEVC corpus", `HevcCorpusFloorTests` (7 tests) and `tools/tests/test_hevc_generate.py` (25 tests).
  Checked: two generations are byte-identical (`generate.py hevc --verify`); HM's trace of every rewritten stream reads
  the new value; the floor tests pass; 111 tool tests (hevc_generate, hevc_vectors, conformance_generate,
  conformance_pending) pass; gate 3 reports nothing pending. Decisions are in the HEIC plan's Log (three entries).

## Gaps against the ask (phase 1 still open)

- 1b: `hevc-jctvc` (ITU terms decide commit or nightly; `generate.py --materialize` of a `cases.json` directory),
  `heic_generate.py`, `heic_reference.c` (add it to `hevc_build.py`'s `TOOLS` with `"links": "heif"`), and their tool
  tests (`test_heic_generate.py`). The phase check then runs `<f> "FullyQualifiedName~Codecs.Heic.HevcCorpusFloor"`
  and the three tool test files.
- `THIRD-PARTY-NOTICES.md` has no section for the Kodak-derived HEVC streams; the AVIF corpus names Kodak in its own
  section, and no guard reads `conformance/hevc` licences yet. Add one if phase 6's tests read the licences.

## Gotchas

- HM's headers put `std` in scope: a helper named `list` (or other std names) is ambiguous in `hevc_vectors.cpp`.
- `DEFAULT_INTRA_TC_OFFSET` is defined in `TComLoopFilter.cpp` only; the harness copies it.
- HM writes its libraries and programs into its own source tree (`lib/umake/…/release`, `bin/umake/…/release`).
- HM option names: `--MaxCuDQPDepth` (not `CuQpDeltaSubpartitionSize`); unknown options fail the encoder.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.
- An edit while `tools/test.sh` builds is compiled into that run: wait for its build first.
- TAppEncoder exits 0 and writes an empty stream when its input file is short (it bit `hevc_generate.py` once for
  4:2:2/4:4:4): the generator now refuses an empty stream and the floor test a zero-byte case.
- The SAO trace case (`filtered-sao`) was found by searching crops and QPs; any change to the YUV conversion can
  move SAO choices, so rerun the generator and check its "trace holds no" errors.

## Next

1. 1b: `hevc-jctvc` (read ITU's terms first), `heic_generate.py`, `heic_reference.c`, their tool tests; then mark
   phase 13 done in the wave plan and phase 1 in the HEIC plan.
