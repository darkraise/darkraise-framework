# Imaging wave A handoff 29 — 2026-12-17

- Build the four epic plans in order on `feat/imaging-wave-a` in this worktree; never push, never merge (wave plan D4).
- Mark each phase in both the wave plan and the epic plan; build decisions go in the epic plan's Log (D2).
- Builds and test runs under the memory cap; `tools/test.sh` caps itself, wrap anything else by hand
  (`systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- …`, `-m:2`, an explicit timeout).
- `.superpowers/` is the owner's (tool run logs, untracked): never commit it.
- Any change to `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` (with its guard and table) or new `DecodeLimits` members is a commit of its own whose
  message starts `heif-layer:`, with `HeifLayerContractTests` and gates 1-3 and 12 run before it (AVIF D7).

## Where things are

- `/root/repositories/darkraise-framework-imaging`, branch `feat/imaging-wave-a`, head: this note's commit, after `d232cb6d6` (the phase 5 docs
  commit; its code is `f4fcdef77`); nothing pushed. `master` was merged in on 2026-12-17 (`5696bb033`).
- Wave plan `docs/dforge/plans/2026-12-16-imaging-wave-a.md`: phases 1-18 done. Next: wave phase 19, HEIC phase 6
  "Picture structure and the conformance sets" of `docs/dforge/plans/2026-12-16-heic-decode.md` (changes
  `Heic/Hevc/Syntax/` and `Heic/Hevc/Filters/`; check
  `<f> "FullyQualifiedName~Heic.Hevc.HevcConformance|FullyQualifiedName~Heic.Hevc.HevcMalformed"`: every `hevc` and
  `hevc-jctvc` commit-gate case matches or fails as recorded).
- What phase 6 replaces: `HevcPictureDecoder.Decode` refuses dependent segments, tiles and WPP with
  `UnsupportedFormatException`; CTBs are walked in raster order (`TileScanAddress` is used as a raster address). The
  filters (`Hevc/Filters/HevcDeblocking.Filter`, `HevcSaoFilter.Neighbours`) test slices only: phase 6 adds
  `loop_filter_across_tiles_enabled_flag` to both, as HM's `getPULeft`/`getPUAbove` and
  `deriveLoopFilterBoundaryAvailibility` do. The SAO neighbour test compares `CtbSlice` values as slice start
  addresses, which are tile-scan addresses once tiles exist. Details in the HEIC Log's phase 4b and phase 5 entries.
- Phase 5's shape: `HevcPictureDecoder` exposes `Sps`, `Pps`, `UnitsWide`, `Flags` (per 4x4 unit: `PcmFlag`,
  `BypassFlag`, `LeftEdgeFlag`, `TopEdgeFlag`), `QpY`, `CtbSlice`, `CtbHeader`, `Sao`; `HevcDecoder.DecodePicture`
  runs `HevcDeblocking.Deblock` then `HevcSaoFilter.Apply` after `CheckComplete`.
- The tests' helpers: `HevcVectors.cs` (`Load`, `Indexes`, `Int16s`), `HevcStreams.cs` (`Cases`, `Row`, `Read`,
  `Split`, `Ids`), `HevcConformanceUnfilteredTests.Decode(row)`, `.Planes(hashes)` and `.Hashes(picture, cropped)`
  (now internal; `HevcConformanceFilteredTests` uses them).
- The 140 `hevc-jctvc` streams are materialized in this checkout's ignored
  `tests/assets/verification/conformance/hevc-jctvc/cases/`. HM, libheif, libde265 and x265 are built in
  `~/.cache/darkraise-tools/hevc/HM-18.0-libheif-1.23.7-de265-1.1.3-9fec5d9d02ed/` (HM's source under `src/HM`).
- The AVIF plan stays open until the owner accepts its report.

## Commands

```bash
f="tools/test.sh --project core"
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~Heic.Hevc.HevcConformanceFiltered"  # 2,237
DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Notices"
$f "FullyQualifiedName~Heic.Hevc.HevcConformance"   # no gate named: the jctvc rows run too, from the materialized cases
python3 tools/tool-tests.py tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py
tools/warnings.sh core Imaging/Codecs/Heic/
csharpier format <the changed files by name>
```

## Done and checked

- HEIC phase 5 (`f4fcdef77`), with `DARKRAISE_CONFORMANCE_GATES=commit $f "FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~Heic.Hevc.HevcConformanceFiltered"`:
  2,237 passed: the 1,200 luma, 600 chroma and 400 SAO HM vectors (each deblocking vector also transposed across a
  horizontal edge), the beta, tc and chroma QP tables, the coverage facts, all 12 `filtered` streams to their hash SEI
  and output MD5s, and the `heic.filter-row` cadence. With the phase 4b and malformed sets added: 2,309 passed.
- With `FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Notices`
  under the commit gate on `f4fcdef77`: 4,305 passed, 140 jctvc rows skipped, 1 failed:
  `ModuleGuardTests.Every_module_folder_has_a_check`, whose log lists only `Models/Editing` (below); the new
  `Heic/Hevc/Filters` row passes it.
- `tools/warnings.sh core Imaging/Codecs/Heic/`: 0 warnings.
- A scratch test (deleted, not committed) decoded the 140 materialized jctvc streams access unit by access unit
  (a new picture at each VCL unit with `first_slice_segment_in_pic_flag`): all 106 without dependent segments, tiles
  or WPP matched HM's output MD5s (DBLK_A-C, SAO_A and C-H, SAODBLK_A, SLICES_A, ipcm_A-E, LS_A-B among them); 33
  were refused as phase 6 tools; OPFLAG_B failed only in the scratch test, which read the `output` of a picture whose
  row holds `null` there (a picture not output).

## Not verified

- Eight core tests fail on the head, none from this work (judged from the code at the merge, not by running either
  parent):
  - From the AVIF epic, before the merge: `CodecRegistryResolutionTests.Detect_IsContentOnlyAndAsksOnlyDecoders`
    (the AVIF decoder's 32-byte sniff; the test expects 22), `ServingLayeringTests.Layering` (A31 forbids
    `Codecs.Avif` from using `Codecs.Heif`), and the acceptance tests `a25_the_fuzz_job_passes_seeds_only…`
    (`avif-decode` and `av1-frame` seed lines) and `FuzzHarnessAcceptanceTests.a1_list_prints_every_target_as_json`
    (the AVIF targets missing from its list).
  - From `master`: `src/Darkraise/Models/Editing` (since `93da80392`) has no AOT check, failing
    `ModuleGuardTests.Every_module_folder_has_a_check` and acceptance WebP A26, simple formats A28, AOT matrix A12.
  The owner was asked who fixes them; no answer yet. The push run (gate 15) fails until they are fixed.
- HEIC phase 1's own check was not rerun after `57ea1b1ad` beyond `HevcCorpusFloorTests`, which passes.
- Two runs of `heic_generate.py` giving equal bytes is not checked; it matters at HEIC phase 7.

## Gaps against the ask

- `hevc-jctvc` excludes seven zips; three fail only because the cut removes pictures their reference picture sets
  name (HEIC Log). Phase 2's slice header parser now reads those sets, so the cut could later keep only pictures
  whose sets are all kept; not part of any phase yet.
- The commit `filtered` group has no stream with several slices or with SAO beside PCM or bypass; only the jctvc
  streams (nightly) cover the filters' slice-boundary and exemption-restore paths, and only once phase 6 adds a kept
  jctvc decode test.

## Gotchas

- `tools/test.sh` prints failed names only; the assertion text is in the newest `.superpowers/run/test-core-*.log`
  (the pass and fail counts are its `succeeded:`/`failed:`/`skipped:` lines).
- `tools/build.sh` takes a project path, not `core`; `tools/test.sh` builds what it runs anyway.
- `AllocationHook.Allocate<T>` takes unmanaged types only: a reference array (`HevcSliceHeader[]`) is a plain `new`,
  charged through `MapBytes`.
- `csharpier format <folder>` also reformats files the session did not touch: format the changed files by name.
- MD5 in tests needs the `CA5351` suppression with a justification (see `HevcConformanceUnfilteredTests`).
- A C# conditional of two interpolated strings is a `string`, not a `FormattableString`: `HevcCtuTrace.Add` takes the
  latter, so branch with `if` instead.
- The hash SEI MD5 covers the whole coded picture, one byte per sample at 8 bits or less (two little-endian above);
  `output` MD5s are the cropped planes, always 16-bit. A jctvc row's picture may have `output: null`.
- No `rsync` and no `fd` on this host; `docs/dforge/` needs `git add -f`.

## Next

1. Read HEIC plan phase 6 and D2/D3/D11, the jctvc rows' `expected` fields, and HM's `TDecSliceDecoder` tile and WPP
   handling; write the jctvc conformance test (decoding access unit by access unit) first.
