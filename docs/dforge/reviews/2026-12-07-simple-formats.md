# Review record: 2026-12-07-simple-formats

Plan: docs/dforge/plans/2026-12-07-simple-formats.md
Retained: 2026-12-09

Review depth: full (spec,task-risk:8)
Acceptance QA: complete — 35 pass, 1 fail, 0 flaky, 2 cannot-test, 0 demo
final review lens security — 0 Critical, 0 Important, 1 Minor; fixed 1, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 4 Minor; fixed 3, rejected 1
final review lens test-quality — 0 Critical, 0 Important, 5 Minor; fixed 3, rejected 2
final review lens code-quality — 0 Critical, 0 Important, 6 Minor; fixed 5, rejected 1; parts lang-csharp=1,lang-python=2,type-design=2,docs-comments=1
Test ratio: 36007 test / 12649 code lines (0c4fdfe..81b0fea)
Final review: clean (commits 0c4fdfe..81b0fea)
Final review: clean (commits 0c4fdfe..5352f82)
Final review: clean (commits 0c4fdfe..abf1bb1)

## Amendments

## A1 — Task 6
Reason: Tasks 8 to 10 delete the ruled rows from `BmpCodecTests.cs`, so checking a variant against the live file turns this test red from Task 8 on.
Cost if wrong: a stale variant name could go unflagged; nothing downstream reads it.
### Old
````text
- `...::test_entries_are_well_formed` (unit): every entry of `bmp_outcome_changes.json` has a `test` that is a method of one of the two files, a `variant` that is `null` or a string found in that method's rows, `today` and `new` that are non-empty and differ, a `listRow` matching `B \([a-k]\)|Decision 4`, a `libnsbmp` of `agrees`, `differs` or `refuses`, and a `ruling` of `null`, `"new"` or `"keep"`; fails today because the file does not exist.
````
### New
````text
- `...::test_entries_are_well_formed` (unit): every entry of `bmp_outcome_changes.json` has a `test` that is a method of one of the two files, a `variant` that is `null` or the variant of a `bmp_outcome_probe.TABLE` row for that test (not the C# file's rows: Tasks 8 to 10 remove ruled rows from `BmpCodecTests.cs`, and the record must stay valid after they do), `today` and `new` that are non-empty and differ, a `listRow` matching `B \([a-k]\)|Decision 4`, a `libnsbmp` of `agrees`, `differs` or `refuses`, and a `ruling` of `null`, `"new"` or `"keep"`; fails today because the file does not exist.
````

## A2 — Task 7
Reason: later tasks add and delete matching test files, so comparing the inventory with the working tree fails from Task 8 onward.
Cost if wrong: a matching file added to master after the base goes uninventoried until the gate-1 merge.
### Old
````text
- `...::test_inventory_lists_every_mentioning_test` (unit): the set of files under `tests/Darkraise.Tests`, `tests/Darkraise.Win32UI.Tests` and `tests/Darkraise.AotTests` matching the test's `INVENTORY_PATTERN` (`Bmp[A-Z]\w*`, `"(bmp|ico|cur|tga|pnm|qoi)"`, `\.(bmp|dib|ico|cur|tga|pnm|pbm|pgm|ppm|pam|pfm|qoi)\b`, `image/(bmp|x-icon|x-tga|qoi|vnd\.microsoft\.icon)`, case-sensitive) equals the paths in the first column of the inventory's table; every row's third column is `none` or `Task <k>` with `<k>` between 8 and 30; fails today because the inventory does not exist.
````
### New
````text
- `...::test_inventory_lists_every_mentioning_test` (unit): the inventory's first line is `Base: <40-hex sha>`, the HEAD this task starts from; the set of files under `tests/Darkraise.Tests`, `tests/Darkraise.Win32UI.Tests` and `tests/Darkraise.AotTests` at that commit (listed with `git ls-tree -r --name-only <sha>` and read with `git show <sha>:<path>`, never the working tree, because Tasks 8 to 29 add and delete matching files and the inventory lists only the tests that predate the epic) matching the test's `INVENTORY_PATTERN` (`Bmp[A-Z]\w*`, `"(bmp|ico|cur|tga|pnm|qoi)"`, `\.(bmp|dib|ico|cur|tga|pnm|pbm|pgm|ppm|pam|pfm|qoi)\b`, `image/(bmp|x-icon|x-tga|qoi|vnd\.microsoft\.icon)`, case-sensitive) equals the paths in the first column of the inventory's table; every row's third column is `none` or `Task <k>` with `<k>` between 8 and 30; fails today because the inventory does not exist.
````

## A3 — Task 8
Reason: A13's BMP half has no test to call; today's suite holds only a `MaxPixels` case without an allocation check.
Cost if wrong: one redundant theory.
### Old
````text
- `...::Format_lists_the_dib_extension` (unit): `new BmpCodec().Format.Extensions` equals `[".bmp", ".dib"]`; fails today.
````
### New
````text
- `...::Format_lists_the_dib_extension` (unit): `new BmpCodec().Format.Extensions` equals `[".bmp", ".dib"]`; fails today.
- `...::Limits_are_checked_before_allocation` (unit, theory, A13): a 24-bit header declaring 65,535×65,535 with default limits and one declaring 100,000×1 with `MaxWidth` 65,535 throw `ImageLimitExceededException` from `Identify` and from `Decode`; a complete 100×100 24-bit file with `MaxDecompressedBytes` 39,999 (100 × 100 × 4 = 40,000 delivered `Bgra8` bytes) throws it from `Decode`; in every case no `CodecBuffers.AcquiredForTests` call is above 65,536 bytes. Rows today's `BmpCodec` already refuses may pass before the change: they guard the move to `BmpHeaderReader`, and Step 2 does not require them to fail.
````

## A4 — Task 2
Reason: Step 3.4 edits `generate.py` and the commit stages it, but Files does not list it.
Cost if wrong: none; the list only names a file the task already edits.
### Old
````text
- Create: `tests/Darkraise.Imaging.Testing/FloatRowsFile.cs`
````
### New
````text
- Create: `tests/Darkraise.Imaging.Testing/FloatRowsFile.cs`
- Modify: `tools/conformance/generate.py` (`--verify` treats `pixelFormat`, `frameSizes`, `groups`, `oracle` and `oracleCheck` as strict fields, Step 3.4)
````

## A5 — Task 3
Reason: the test forbids the `owner` verdict Contracts define, leaving no valid record after the owner answers a list-row stop.
Cost if wrong: one optional field that nothing else reads.
### Old
````text
- `...::ListTests::test_lists_b_and_i_are_recorded` (unit): `simple_lists.json` holds exactly one object for each of B (a) to (k) and I (a) to (h), each with a non-empty `expected`, `reference` and `quote` and a `verdict` of `as expected`, `gap`, `excluded` or `owner`; no `verdict` is `owner` (a row that needs the owner stops the task before the file is committed); fails today because the file does not exist.
````
### New
````text
- `...::ListTests::test_lists_b_and_i_are_recorded` (unit): `simple_lists.json` holds exactly one object for each of B (a) to (k) and I (a) to (h), each with a non-empty `expected`, `reference` and `quote` and a `verdict` of `as expected`, `gap`, `excluded` or `owner`; a `verdict` of `owner` appears only on a row that also holds a non-empty `ruling` string (the owner's answer and its date, written when the run resumes after the stop of Step 3.1, with `expected` set to the answer the owner chose, which the decoder then implements); a row that needs the owner and has no `ruling` stops the task before the file is committed; Task 4's rows follow the same rule; fails today because the file does not exist.
````

## A6 — Task 13
Reason: Step 3.4 and the commit edit `CodecChecks.cs`, but Files does not list it.
Cost if wrong: none; the list only names a file the task already edits.
### Old
````text
- Modify: `src/Darkraise/Imaging/Codecs/Ico/IconFile.cs`, `IcoCodec.cs`, `CurCodec.cs`
````
### New
````text
- Modify: `src/Darkraise/Imaging/Codecs/Ico/IconFile.cs`, `IcoCodec.cs`, `CurCodec.cs`
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs` (Task 12's icon check decodes both frames, Step 3.4)
````

## A7 — Task 14
Reason: spec §3 Identify lists TGA's header, colour-map size and footer only, and A3 says Identify reads only those ranges.
Cost if wrong: Identify forgoes an extra read it never needed.
### Old
````text
- `...::Identify_reads_the_header_the_map_size_and_the_footer` (unit): over a `RecordingByteSource`, `Identify` of a 100×100 file with a footer and an extension area reads only inside the first 18 bytes plus the image id, the last 26 bytes and the extension area's 495 bytes.
````
### New
````text
- `...::Identify_reads_the_header_the_map_size_and_the_footer` (unit): over a `RecordingByteSource`, `Identify` of a 100×100 file with a non-empty image id, a footer and an extension area reads only inside the first 18 bytes and the last 26 bytes (spec §3 Identify: the header with its colour-map specification, and the footer). The image id and the extension area are read by `Decode` alone, because the attributes type changes pixel values, never the size, format or warnings `Identify` reports.
````

## A8 — Task 17
Reason: the A3 corpus theory's TGA range is wider than spec §3 Identify allows.
Cost if wrong: same as A7.
### Old
````text
- `SimpleFormatsCrossTests.cs::Identify_agrees_with_decode_on_every_case` (integration, `Category=Conformance`, theory over the decode cases of the five corpora, A3): `Identify`'s size, pixel format, `FrameCount` and structural warnings (Contracts › Warning codes) equal those `Decode` returns; over a `RecordingByteSource`, `Identify`'s reads lie inside the ranges of spec §3's Identify paragraph for the format (BMP: the first 2,048 bytes, the profile, the payload slice; ICO and CUR: the directory and at most 40 bytes of each entry; TGA: the header, image id, footer and extension area; PNM: the first 65,536 bytes; QOI: 14 bytes).
````
### New
````text
- `SimpleFormatsCrossTests.cs::Identify_agrees_with_decode_on_every_case` (integration, `Category=Conformance`, theory over the decode cases of the five corpora, A3): `Identify`'s size, pixel format, `FrameCount` and structural warnings (Contracts › Warning codes) equal those `Decode` returns; over a `RecordingByteSource`, `Identify`'s reads lie inside the ranges of spec §3's Identify paragraph for the format (BMP: the first 2,048 bytes, the profile, the payload slice; ICO and CUR: the directory and at most 40 bytes of each entry; TGA: the first 18 bytes and the last 26; PNM: the first 65,536 bytes; QOI: 14 bytes).
````

## A9 — Task 13
Reason: Task 12's walk keeps 2-bit and 16-bit bitmap entries, and neither `conformance/ico` nor Task 13's tests decode one.
Cost if wrong: two redundant theory rows.
### Old
````text
- `IcoDecodeTests.cs::The_mask_gives_alpha_below_32_bits` (unit, theory over 1, 4, 8 and 24 bits, list I (a)): a 2×2 entry of red pixels with the stored mask rows `10` then `01` (bottom row first) decodes with alpha 255, 0 in the top row and 0, 255 in the bottom row, the opaque pixels `00 00 FF FF`; fails today with `NotSupportedException`.
````
### New
````text
- `IcoDecodeTests.cs::The_mask_gives_alpha_below_32_bits` (unit, theory over 1, 2, 4, 8, 16 and 24 bits, list I (a)): a 2×2 entry of red pixels (a red palette entry at 1 to 8 bits, with a palette of `2^bits` entries; the 5-5-5 word `0x7C00` at 16 bits, whose red widens to 255 by list B (h)) with the stored mask rows `10` then `01` (bottom row first) decodes with alpha 255, 0 in the top row and 0, 255 in the bottom row, the opaque pixels `00 00 FF FF`; the 2-bit and 16-bit rows are there because Task 12's walk keeps such entries and no case of `conformance/ico` holds one; fails today with `NotSupportedException`.
````

## A10 — Header
Reason: `ConformanceTests` decodes through `CreateDefault()`, which gains the new codecs only in Task 17, so Tasks 13 to 16 cannot remove their corpus's marks and pass; and the runner passes no extension hint, which TGA needs.
Cost if wrong: four one-line test edits and one revert are redone another way; a row of another corpus that the hint changes fails visibly in Task 14's Step 4.
### Old
````text
- Unit tests live in `tests/Darkraise.Tests/Imaging/Codecs/<Bmp|Ico|Tga|Pnm|Qoi>/` (namespace `Darkraise.Imaging.Tests.Codecs.<Format>`), on hand-built files from one builder per format. Acceptance statements map to `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs` (Task 7 creates it; Contracts names the filling task of each).
````
### New
````text
- Unit tests live in `tests/Darkraise.Tests/Imaging/Codecs/<Bmp|Ico|Tga|Pnm|Qoi>/` (namespace `Darkraise.Imaging.Tests.Codecs.<Format>`), on hand-built files from one builder per format. Acceptance statements map to `tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs` (Task 7 creates it; Contracts names the filling task of each).
- The conformance theory decodes through a registry holding every decoder written so far. `CodecRegistry.CreateDefault()` gains the five new codecs only in Task 17, and `ConformanceRunner` fails a decode row without a `pending` mark that no codec recognises, so each of Tasks 13, 14, 15 and 16 also edits `tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs` (it counts among that task's Files, and the task's `git add tests/Darkraise.Tests/Imaging` stages it): its `Registry` field is `CodecRegistry.CreateDefault().ToBuilder()`, then one `.Add(new <Codec>())` at the default priority for each new codec that exists, in the order `IcoCodec`, `CurCodec` (Task 13), `TgaCodec` (Task 14), `PnmCodec` (Task 15), `QoiCodec` (Task 16), then `.Build()`. Nothing else changes for this in those tasks: `CodecRegistry.cs`, `CodecRegistryResolutionTests` and the AOT `Registry` check stay as they are until Task 17. Task 17, in the commit that adds the five codecs to `CreateDefault()`, sets the field back to `CodecRegistry.CreateDefault()` alone (the file counts among Task 17's Files), adds `ConformanceTests` to its Step 4 filter and appends `&& ! rg -q 'ToBuilder' tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs` to its Step 4 Run line, so A1 is proved through the default registry (`CodecRegistryBuilder.Add` accepts a second codec of the same id silently, so nothing else would catch a forgotten revert).
- `ConformanceRunner` resolves each row with its file's extension. `TgaCodec.Sniff` is always false and a TGA is detected only with one of its extensions (A17), so Task 14 also edits `tests/Darkraise.Imaging.Testing/ConformanceRunner.cs` (it counts among Task 14's Files; its commit stages the file by name, because the task's `git add` line does not cover that folder): every `registry.Identify`, `registry.Decode` and `registry.DecodeFrames` call of the runner passes `Path.GetExtension(row.Input)` as `extensionHint`. A content match still outranks the hint, so rows of the other corpora resolve as before; the decode rows of `conformance/tga` are this change's test (each is refused as an unknown format without it), and Task 14's Step 4 run of the whole `ConformanceTests` theory shows any row of another corpus the hint changes, which is fixed there and never given a `pending` mark.
````

## A11 — Task 13
Reason: the frozen `PngCodec` refuses a 256x256 Rgba8 still under a limit below 262,400 (its inflated rows, one filter byte per row), so frame 0 cannot decode under the plan's 262,244.
Cost if wrong: the test's limit is 256 bytes looser than needed; it still proves the cumulative charge.
### Old
````text
- `...::Delivered_bytes_are_charged_across_frames` (unit): with `MaxDecompressedBytes` 262,244 (`256 × 256 × 4 + 100`), `Decode` of frame 0 of the four-image icon succeeds and `DecodeFrames` throws `ImageLimitExceededException` after delivering frame 0.
````
### New
````text
- `...::Delivered_bytes_are_charged_across_frames` (unit): with `MaxDecompressedBytes` 262,500 (`256 × 256 × 4 + 256 + 100`: the frozen `PngCodec` checks the inflated rows of the 256-pixel PNG entry, one filter byte per row, 262,400 bytes, against the same limit), `Decode` of frame 0 of the four-image icon succeeds and `DecodeFrames` throws `ImageLimitExceededException` after delivering frame 0 (frame 0's 262,144 bytes plus the 48×48 frame's 9,216 pass the limit).
````

## A12 — Task 16
Reason: Step 3.1 asks for an attestation line dated 2026-12-07, which `PortedFileHeaderTests.HeaderFault` rejects (it compares lines 4 and 5 verbatim with the fixed text dated 2026-11-24), while the task changes only `Ported` in that guard and A33 requires the guard to pass.
Cost if wrong: one comment line in `QoiCodec.cs` and a guard change accepting a second date, if the owner wants an attestation dated per port.
### Old
````text
1. `QoiCodec.cs` opens with the origin header of Global Constraints: `// Origin: https://github.com/phoboslab/qoi/blob/<commit>/qoi.h`, `// Version: <commit>, ported to C#.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, and the attestation line in the wording of the ported files under `Codecs/WebP/`, dated 2026-12-07 (the owner approved the port with the spec, Decision 14). Add the `Ported` row and the notices entry `## QOI: the reference implementation` (the path, the origin and commit, the MIT licence text verbatim).
````
### New
````text
1. `QoiCodec.cs` opens with the origin header of Global Constraints: `// Origin: https://github.com/phoboslab/qoi/blob/<commit>/qoi.h`, `// Version: <commit>, ported to C#.`, `// Licence: MIT (THIRD-PARTY-NOTICES.md).`, and the two attestation lines exactly as `PortedFileHeaderTests.AttestationLine4` and `AttestationLine5` fix them, the lines the ported files under `Codecs/WebP/` carry, dated 2026-11-24 (the guard compares them verbatim and is not changed for this; the owner approved the port with the spec, Decision 14). Add the `Ported` row and the notices entry `## QOI: the reference implementation` (the path, the origin and commit, the MIT licence text verbatim).
````

## A13 — Header
Reason: Task 18 Step 4's `Expected: PASS` (and every later Run line or Integration check that selects a fuzz-floor test) cannot be produced, because the spec-mandated rename changes `gif-decode`'s code hash and its campaign belongs to the deferred Task 30.
Cost if wrong: four earlier-epic acceptance tests stay red until the owner runs Task 30, and a regression inside one of them is seen only through the by-hand gate run.
### Old
````text
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
````
### New
````text
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- The fuzz floor is unmet from Task 18's commit until Task 30's campaigns (spec Decision 9: the rename under `Codecs/Gif/` costs one `gif-decode` campaign; spec §4: gate 4's campaigns run on the final code; the auto run defers Task 30). `python3 tools/gates/fuzz_floor.py` exits 2 while a change under a target's source paths is uncommitted and 1 once it is committed, so four tests that run the gate on this repository fail from Task 18 on: `GifCodecQaAcceptanceTests.a24_the_ledger_holds_a_clean_campaign_of_at_least_61_minutes_and_the_fuzz_floor_is_met`, `WebPCodecQaAcceptanceTests.a24_the_ledger_holds_a_clean_campaign_of_61_minutes_for_webp_decode_and_every_target_the_branch_changed_and_the_floor_is_met` (from Task 26 it may fail earlier, on `no clean ledger line of 61 minutes or more for <new target>`), `tools/tests/test_png_apng_qa_acceptance.py::test_the_fuzz_floor_gate_prints_met` and `tools/tests/test_jpeg_codec_acceptance.py::test_a20_fuzz_target_is_registered_with_seeds_and_the_floor_is_met`. Wherever a Run line or the Integration check of Tasks 18 to 29 says PASS, it means PASS except those of these four the run selects, each failing only on the gate's exit code, its missing `fuzz floor: met` line or the WebP fact's missing clean hour; Task 18's Step 4 therefore expects `rg` to print nothing and every selected test to pass except the GIF fact (exit code 2 before Step 5's commit, 1 after it), the GIF encode hashes unchanged. None of the four is edited, skipped or excluded by a filter, and no ledger line is written by hand. After Task 18's Step 5 and before every Integration check of Tasks 18 to 29, run `python3 tools/gates/fuzz_floor.py` on a clean tree: it must exit 1, and its `below floor` lines must be exactly `gif-decode: below floor — no valid ledger line` (Tasks 18 to 25), plus the same line for `bmp-decode`, `ico-decode`, `tga-decode`, `pnm-decode` and `qoi-decode` (Tasks 26 to 29), plus any target register row 6's note names under the shared-file rule above; another target below the floor, or a `findings at the current hash` line, is a new failure to fix or record under that rule, never an expected one. Task 18 records the set once, in the commit of Step 5: `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-07-simple-formats.md "Fuzz floor unmet from Task 18 (gif-decode: the rename changed Codecs/Gif) and Task 26 (five new targets with empty ledgers) until Task 30's campaigns: GifCodecQaAcceptanceTests a24 (ledger and floor), WebPCodecQaAcceptanceTests a24 (ledger and floor), tools/tests test_png_apng_qa_acceptance test_the_fuzz_floor_gate_prints_met and test_jpeg_codec_acceptance test_a20 fail on the gate" --state deferred --note "ruling seat bp-18-1; closed by Task 30 Step 3.5 and 3.6; a failure outside this row and rows 53 and 54 is new"`. A fifth test found failing only for this reason is added to that row's note and is then expected too; any other failure outside this row and register rows 53 and 54 is new.
````

## A14 — Task 26
Reason: Empty `corpus/` and `repros/` in the five new stores give `FuzzReplayTests.CommittedInputs()` five skipped placeholder rows, so the fuzz-harness fact a9 that Step 4's `Fuzz` filter selects fails and Step 4's PASS cannot be produced.
Cost if wrong: at most 79 small plain-git copies of LFS conformance cases stay in the stores until Task 30's merges replace them; reverting is deleting them and expecting a9 red under register row 55.
### Old
````text
4. The stores: `corpus/.gitkeep`, `repros/.gitkeep`, an empty `campaigns.jsonl`, and the dictionaries (BMP: `BM`, the header sizes and compression values as little-endian words; ICO: the type words 1 and 2, the PNG signature, `IHDR`, `IDAT`; TGA: the image types and `TRUEVISION-XFILE.`; PNM: `P1` to `P7`, `PF`, `Pf`, `WIDTH`, `HEIGHT`, `DEPTH`, `MAXVAL`, `TUPLTYPE`, `ENDHDR`; QOI: `qoif`, the one-byte tags and the end marker). The corpus cases are the seeds; they are not copied.
````
### New
````text
4. The stores: `corpus/.gitkeep`, `repros/.gitkeep`, an empty `campaigns.jsonl`, and the dictionaries (BMP: `BM`, the header sizes and compression values as little-endian words; ICO: the type words 1 and 2, the PNG signature, `IHDR`, `IDAT`; TGA: the image types and `TRUEVISION-XFILE.`; PNM: `P1` to `P7`, `PF`, `Pf`, `WIDTH`, `HEIGHT`, `DEPTH`, `MAXVAL`, `TUPLTYPE`, `ENDHDR`; QOI: `qoif`, the one-byte tags and the end marker). The corpus cases are a campaign's seeds, read from `conformance/<format>/cases`; the store's `seeds/` holds no copy of them. Each store's `corpus/` also holds a starting corpus, as the `webp-decode` store's did, because the fuzz-harness fact `a9_the_replay_theory_has_one_row_per_committed_input_and_runs_on_every_push` fails on a target with no committed input and the replay theory must have real rows for the new targets on a push that fetches no conformance LFS object. The candidates of a format are the cases of `conformance/<format>/manifest.json` that `Undamaged_seeds_reach_a_decode` takes (outcome a decode, no warning), whose file is at most 4,096 bytes, is the real file and not an unfetched LFS pointer, and, replayed through the target (`ico-decode`: behind each of the selector bytes 3, 4 and 5), gives a `Pass` verdict and at least one `RunHook` call; they are ordered by case id with `StringComparer.Ordinal`. `bmp-decode`, `tga-decode`, `pnm-decode` and `qoi-decode` take the first 16 candidates (all of them when there are fewer), each copied byte for byte to `corpus/<case id>` with no extension. `ico-decode` takes the first five candidates (all when fewer), each written three times as `corpus/<case id>-s3`, `-s4` and `-s5`: the selector byte 3, 4 or 5, then the case's bytes. A format with no candidate takes its one smallest case that meets every condition but the size. The copies are plain git files (`.gitattributes` already marks `fuzz/*/corpus/**` `-text`; none is an LFS object), no store is in any target's `SourcePaths`, so no campaign is owed for them, and a Task 30 campaign's `take` replaces the set. `Registered_with_their_stores` also asserts that the store's `corpus/` holds at least one file whose name does not start with `.`; it asserts nothing about which files, so it still passes after a campaign's merge. In `fuzz/README.md`'s section on the simple-format targets, the words `an empty `corpus/` and `repros/`` become `an empty `repros/``, and its last sentence of the first paragraph becomes: `The corpus cases under `conformance/<format>/cases` are the other seeds; `seeds/` holds no copy of them. Until the target's first campaign, `corpus/` holds a starting corpus: the first 16 undamaged conformance cases of at most 4,096 bytes in ordinal order of their ids, named by case id (`ico-decode`: the first five, each behind the selector bytes 3, 4 and 5 as `<case id>-s<selector>`); a campaign's merge replaces it.` The fact a9, `FuzzReplayTests.cs` and register row 55 are not edited for this: with the copies in place Step 4's only expected failure is `GifCodecQaAcceptanceTests.a24_…`, under the fuzz-floor constraint of Global Constraints.
````

## A15 — Task 26
Reason: A budget is bounded by what the limits admit, and for the two targets that reach `PngCodec` the dominant term is PNG metadata, which `MaxPixels` does not bound; "and the budgets with it" told the reviewer to expect budgets cut to the measured seeds, which valid icons would exceed, while the committed 768 MiB is itself below the admitted peak.
Cost if wrong: one budget finding and one extra campaign for the target in Task 30 if an admitted peak is higher than the peak rows; PNG metadata between 1 and 16 MiB is not fuzzed through `bmp-decode` and `ico-decode`, only through `png-decode`.
### Old
````text
5. Each target's worst-case seed, by measurement: build the candidates the limits admit (BMP: an RLE8 stream of 1 MiB whose commands paint the most pixels, and one of delta escapes that paints none; ICO: 16 entries of 256×256, as PNG and as 32-bit BMP; TGA: a type-10 file of the largest admitted size in 128-pixel runs; PNM: a plain `P1` of 1 MiB; QOI: 1 MiB of 62-pixel run chunks), time each through the target, commit the slowest as `seeds/fuzz-worst.<ext>`, and lower `MaxPixels` (and the budgets with it) until `Worst_seeds_run_under_two_seconds` passes with a margin of two; record the measurements in the remarks block.
````
### New
````text
5. Each target's worst-case seed, by measurement: build the candidates the limits admit (BMP: an RLE8 stream of 1 MiB whose commands paint the most pixels, and one of delta escapes that paints none; ICO: 16 entries of 256×256, as PNG and as 32-bit BMP; TGA: a type-10 file of the largest admitted size in 128-pixel runs; PNM: a plain `P1` of 1 MiB; QOI: 1 MiB of 62-pixel run chunks), time each through the target, commit the slowest as `seeds/fuzz-worst.<ext>`, and lower `MaxPixels` until `Worst_seeds_run_under_two_seconds` passes with a margin of two; record the measurements in the remarks block. A budget follows what the target's `Limits()` admits, never the seeds alone: it falls with `MaxPixels` only where its bound is a count of pixels (the bands of `tga-decode`, `pnm-decode` and `qoi-decode`, whose budgets stay as committed). `bmp-decode` and `ico-decode` reach `PngCodec`, and each of its chunk walks (`PngChunkReader.Read`: one per `Identify` and one per `Decode` of a PNG payload, so one per PNG entry an icon decode delivers) keeps up to `DecodeLimits.MaxMetadataBytes` of inflated `iCCP` and XMP `iTXt` and requests up to four times that while `Inflate`'s buffer doubles; neither `MaxPixels` nor `MaxDecompressedBytes` bounds it, and at the default 16,777,216 sixteen PNG entries request more than 768 MiB. So `Limits()` of these two targets also sets `MaxMetadataBytes = 1_048_576` (a BMP profile and a JPEG payload's metadata are stored bytes of an input of at most 1 MiB, so the lower limit refuses only PNG metadata that inflates past 1 MiB, which `png-decode` fuzzes at 16 MiB), and their budgets are, as `MaxRequest`, `IdentifyBudget`, `BufferBudget`, `HeapCeiling`: `bmp-decode` 33,554,432, 16,777,216, 268,435,456, 268,435,456; `ico-decode` 16,777,216, 8,388,608, 268,435,456, 268,435,456. `SimpleDecodeTargetTests.cs::Metadata_peak_inputs_pass_within_budget` (unit, theory) holds them: for `ico-decode` under each of the selectors 3, 4 and 5, a file of sixteen PNG entries of 16,384 by 16 interlaced 16-bit RGBA, each PNG holding before its `IDAT` an `iCCP` chunk whose stream inflates to 524,289 zero bytes and a compressed `iTXt` chunk of keyword `XML:com.adobe.xmp` whose text inflates to 520,000 zero bytes; for `bmp-decode`, a BMP whose PNG payload is 16,384 by 256 interlaced 16-bit RGBA with the same two chunks, and a BMP whose payload is a 2,048 by 2,048 progressive JPEG. Each row asserts that the input is at most `MaxFileBytes`, that the verdict is a pass with no exception (so the limits admitted the file and the decode ran), and that the verdict's largest request, identify bytes, buffer bytes and heap bytes are each at most the target's budget, and writes the four values to the test output; one fact asserts that both targets' `Limits().MaxMetadataBytes` is 1,048,576. If a row decodes but one measure is over its budget, that budget becomes the written value plus a quarter, rounded up to a multiple of 67,108,864, and a `Task 26: Ruling:` ledger line records the value; no limit is lowered further for this and no other target's budget changes. The remarks blocks of the two targets state the `MaxMetadataBytes` limit and each budget by this derivation with the rows' written values, in place of the sentences that give `png-decode`'s budgets as the reason.
````

## A16 — Task 27
Reason: `run.py` starts a native with the row's `operation` and requires its result row to be `<native>.<operation>`, so eight rows of one native cannot share the operations `decode` and `encode`; the rows take the WebP form `decode.<format>` and `encode.<format>`, and the round-trip check `check_encodes` then skips moves into the tests.
Cost if wrong: `run.py` no longer compares a simple encode row with its decode row during a dispatch; only the tests on `kodim01` and on the managed fixture do.
### Old
````text
- `...::SimpleBenchBuildTests::test_both_sides_agree` (integration, skipped without `cc`, `curl`, `dotnet`, `sha256sum`, the network and the fetched corpus, as `GifBenchBuildTests` is): with the native built from `natives.simple.build` and `darkraise-bench` built in Release, each of the eight rows run on the four files of `kodim01` prints the same `checksum` on both sides and its own `row` id; the native's `library` names libnsbmp, stb, Netpbm and `qoi.h` with the versions of the pins; each encode row prints one `bytesOut` size; `qoi.encode`'s `bytesOut` is equal on both sides; fails today because neither side exists.
- `tools/tests/test_bench_run.py::test_simple_native_build` (unit): `natives.simple.build` holds the `url` and `sha256` of every `sources` entry of `conformance/bmp`, `tga`, `pnm` and `qoi`'s `source.json` (so the pins cannot drift), checks each download with `sha256sum -c`, names `{source}` and `{out}` and holds no `-march`; `natives.simple` has no `lossy` key; fails today with `KeyError: 'simple'`.
- `...::test_simple_rows_plan` (unit): `run.py --plan` with the rows `bmp.*`, `tga.*`, `pnm.*` and `qoi.*` selected lists the eight rows with the native `simple` and the corpus `benchmark.simple`; fails today.
- `...::test_byte_checksum_rows_skip_the_pixel_check` (unit): `check_encodes` on a synthetic pair of rows of one corpus, a decode row with checksum `a` and an encode row with checksum `b`, fails the encode row with `encode checksum b differs from the decode checksum a`; the same pair with the encode row's `options` `{"checksum": "bytes"}` leaves it without an error; fails today because the option is not read.
- `BenchRowsTests.cs` (extend its row table): the eight rows exist with corpus `benchmark.simple`, native `simple`, `compare` `exact`, `bar` 2.0 and `gated` false, `options` `{"checksum": "bytes"}` on `qoi.encode` and `{}` on the others, `operation` `decode` or `encode`; every existing row is unchanged; `BenchCommand.DefaultRows` holds a runner for each id; `SimpleInputs.Select` on one file of each format returns only the row's format (BMP by `BM`, QOI by `qoif`, PNM by `P6`, TGA as the rest) and throws `InvalidDataException` with `no tga input` when the list holds none; fails today because the rows do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_bench_run tools.tests.test_benchmark_corpus -v; $CAP tools/test.sh --project core --timeout 900 "BenchRows"`
Expected: FAIL (`KeyError: 'simple'`; the C# row table has no simple row).

- [ ] **Step 3: Implement**

1. `simple-encode-host benchmark <png-dir> <out-dir>`: decode each PNG with `PngCodec` and write it with the managed encoders as `<name>.bmp` (`BmpDepth.Rgb24`), `<name>.tga` (`TgaKind.TrueColor24`, `Rle` on, `BottomUp` off), `<name>.ppm` (`PnmFormat.Ppm`, raw) and `<name>.qoi` (3 channels, sRGB).
2. `simple_corpus.py [--png-dir DIR] [--out DIR] [--host COMMAND]`, after `gif_corpus.py`: build the host through `generate.encode_host()` unless `--host` names one, run the `benchmark` mode, replace `<out>/images` and write `<out>/source.json` (the photographs' origin and licence, the settings, and each file's `name`, `derivedFrom`, `format`, `size`, `sha256`). Register `benchmark.simple` (`pathGlob` `benchmark/simple/**`, `storage` `lfs`, `gate` `milestone`, `requirementIds` `["R4", "R20"]`, the fields of `benchmark.gif`).
3. One corpus serves eight rows, so each side selects its row's files from the inputs by content, as the WebP rows select a kind (`WebPInputs.Select`): `SimpleInputs.Select` on the managed side, the same four tests in `simple_bench.c`. A row with no file of its format fails.
4. `simple_bench.c`, in `png_bench.c`'s command line and output protocol, with the row id as its first argument: `bmp.decode` (libnsbmp), `tga.decode` (`stbi_load_from_memory`), `pnm.decode` (libnetpbm over `fmemopen`), `qoi.decode` (`qoi_decode`); `bmp.encode` (`stbi_write_bmp_to_func`), `tga.encode` (`stbi_write_tga_to_func` with `stbi_write_tga_with_rle` 1), `pnm.encode` (libnetpbm's writer, raw), `qoi.encode` (`qoi_encode`). A decode row checksums the pixels as RGBA 8-bit; an encode row decodes the inputs outside the timed region, times the encodes, then decodes its own outputs and checksums those pixels; with the option `"checksum": "bytes"` it checksums the encoded bytes of every input in order instead. `library` is `libnsbmp <version>; stb <commit>; netpbm <version>; qoi <commit>`.
````
### New
````text
- `...::SimpleBenchBuildTests::test_both_sides_agree` (integration, skipped without `cc`, `curl`, `dotnet`, `sha256sum`, the network and the fetched corpus, as `GifBenchBuildTests` is): with the native built from `natives.simple.build` and `darkraise-bench` built in Release, each of the eight rows is run on the four files of `kodim01` with the row's `options` of `rows.json`, the native started with the row's `operation` as its first argument (`simple_bench decode.bmp …`), the managed side with `run <row id>`; both sides print the same `checksum`, the native prints the `row` `simple.<operation>` (`simple.decode.bmp` for `bmp.decode`) and the managed side the row id; the four decode rows print one checksum, and `bmp.encode`, `tga.encode` and `pnm.encode` print that same checksum on both sides (the lossless round trip, which `run.py`'s `check_encodes` does not check for these rows because none has the operation `decode`), while `qoi.encode`'s checksum differs from it; the native's `library` names libnsbmp, stb, Netpbm and `qoi.h` with the versions of the pins; each encode row prints one `bytesOut` size; `qoi.encode`'s `bytesOut` is equal on both sides; fails today because neither side exists.
- `tools/tests/test_bench_run.py::test_simple_native_build` (unit): `natives.simple.build` holds the `url` and `sha256` of every `sources` entry of `conformance/bmp`, `tga`, `pnm` and `qoi`'s `source.json` (so the pins cannot drift), checks each download with `sha256sum -c`, names `{source}` and `{out}` and holds no `-march`; `natives.simple` has no `lossy` key; fails today with `KeyError: 'simple'`.
- `...::test_simple_rows_plan` (unit): `run.py --plan` with the rows `bmp.*`, `tga.*`, `pnm.*` and `qoi.*` selected lists the eight rows with the native `simple` and the corpus `benchmark.simple`; fails today.
- `...::test_byte_checksum_rows_skip_the_pixel_check` (unit): `check_encodes` on a synthetic pair of rows of one corpus, a decode row with checksum `a` and an encode row with checksum `b`, fails the encode row with `encode checksum b differs from the decode checksum a`; the same pair with the encode row's `options` `{"checksum": "bytes"}` leaves it without an error; fails today because the option is not read.
- `BenchRowsTests.cs` (extend its row table): the eight rows exist with corpus `benchmark.simple`, native `simple`, `compare` `exact`, `bar` 2.0 and `gated` false, `options` `{"checksum": "bytes"}` on `qoi.encode` and `{}` on the others, and the `operation` `decode.<format>` or `encode.<format>` (`bmp.decode` → `decode.bmp`, `bmp.encode` → `encode.bmp`, `tga.decode` → `decode.tga`, `tga.encode` → `encode.tga`, `pnm.decode` → `decode.pnm`, `pnm.encode` → `encode.pnm`, `qoi.decode` → `decode.qoi`, `qoi.encode` → `encode.qoi`: the form of the WebP rows, because `run.py` starts a native with the operation and requires its `row` to be `<native>.<operation>`); every existing row is unchanged; `BenchCommand.DefaultRows` holds a runner for each id; run through those runners on a list holding one small opaque image written by the managed encoders in each of the four formats (the settings of Step 3.1), the four decode rows, `bmp.encode`, `tga.encode`, `pnm.encode` and `qoi.encode` with the options `{}` each return the checksum of that image's pixels (`Checksum.Of`), `qoi.encode` with `{"checksum": "bytes"}` returns another checksum, a decode row's `BytesOut` is null and an encode row's holds one size; `SimpleInputs.Select` on one file of each format returns only the row's format (BMP by `BM`, QOI by `qoif`, PNM by `P6`, TGA as the rest) and throws `InvalidDataException` with `no tga input` when the list holds none; fails today because the rows do not exist.
- `tests/Darkraise.Tests/Benchmarks/BenchCommandTests.cs` (it counts among this task's Files; Step 5's `git add tests/Darkraise.Tests/Benchmarks` stages it): `Run_EveryListedId_RoutesToItsOwnRow` runs every listed id on one PNG, which holds no BMP, PNM or QOI and which a TGA row would take as its own, so for an id starting `bmp.`, `tga.`, `pnm.` or `qoi.` it passes one file of each of the four formats instead, written in the constructor with the managed encoders and deleted in `Dispose`, as the JPEG and WebP files are; nothing else of the theory changes (its `bytesOut` check reads `decode` as a prefix of the operation, and `qoi.encode` runs there with `{}`); it passes today and fails for the eight ids once the rows are registered.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_bench_run tools.tests.test_benchmark_corpus -v; $CAP tools/test.sh --project core --timeout 900 "BenchRows"`
Expected: FAIL (`KeyError: 'simple'`; the C# row table has no simple row).

- [ ] **Step 3: Implement**

1. `simple-encode-host benchmark <png-dir> <out-dir>`: decode each PNG with `PngCodec` and write it with the managed encoders as `<name>.bmp` (`BmpDepth.Rgb24`), `<name>.tga` (`TgaKind.TrueColor24`, `Rle` on, `BottomUp` off), `<name>.ppm` (`PnmFormat.Ppm`, raw) and `<name>.qoi` (3 channels, sRGB).
2. `simple_corpus.py [--png-dir DIR] [--out DIR] [--host COMMAND]`, after `gif_corpus.py`: build the host through `generate.encode_host()` unless `--host` names one, run the `benchmark` mode, replace `<out>/images` and write `<out>/source.json` (the photographs' origin and licence, the settings, and each file's `name`, `derivedFrom`, `format`, `size`, `sha256`). Register `benchmark.simple` (`pathGlob` `benchmark/simple/**`, `storage` `lfs`, `gate` `milestone`, `requirementIds` `["R4", "R20"]`, the fields of `benchmark.gif`).
3. One corpus serves eight rows, so each side selects its row's files from the inputs by content, as the WebP rows select a kind (`WebPInputs.Select`): `SimpleInputs.Select` on the managed side, the same four tests in `simple_bench.c`. A row with no file of its format fails.
4. `simple_bench.c`, in `png_bench.c`'s command line and output protocol, with the row's `operation` as its first argument, as `webp_bench.c` takes one of its six (step 6 writes these operations into the eight rows of `rows.json`): `decode.bmp` (libnsbmp), `decode.tga` (`stbi_load_from_memory`), `decode.pnm` (libnetpbm over `fmemopen`), `decode.qoi` (`qoi_decode`); `encode.bmp` (`stbi_write_bmp_to_func`), `encode.tga` (`stbi_write_tga_to_func` with `stbi_write_tga_with_rle` 1), `encode.pnm` (libnetpbm's writer, raw), `encode.qoi` (`qoi_encode`); any other first argument is a usage error. The printed `row` is `simple.<operation>` (`simple.decode.bmp`), which `run.py`'s `result_problem` requires of a native; the managed rows keep printing their ids (`bmp.decode`). A decode row checksums the pixels as RGBA 8-bit; an encode row decodes the inputs outside the timed region, times the encodes, then decodes its own outputs and checksums those pixels; with the option `"checksum": "bytes"` it checksums the encoded bytes of every input in order instead. `library` is `libnsbmp <version>; stb <commit>; netpbm <version>; qoi <commit>`.
````

## A17 — Task 27
Reason: three tests of other epics pin the complete list of bench rows or the corpora line as literals, so Step 4's and the Integration check's PASS cannot be produced; the one inside `tests/Darkraise.Tests/Benchmarks/` is edited, the two outside the imaging folders are findings for the owner (spec §7, Global Constraints).
Cost if wrong: two foreign test files stay red until the owner applies the list edit the register row spells out; it is owed before Task 30's push.
### Old
````text
Expected: PASS; `SimpleBenchBuildTests` is not skipped on the dev host.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks tools/conformance/simple-encode-host tools/tests/test_bench_run.py tools/tests/test_benchmark_corpus.py tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs tests/assets/verification/benchmark/simple tests/assets/verification/register.json
git commit -m "perf(simple): add the simple format bench rows"
````
### New
````text
Expected: PASS; `SimpleBenchBuildTests` is not skipped on the dev host.

Three tests of other epics hold the complete list of bench rows, or the complete corpora line, as a literal, and each fails once the eight rows are registered. They are handled in this task as follows, after the Run line above.

1. `tests/Darkraise.Tests/Benchmarks/DataBenchmarkRows.acceptance.cs` (it counts among this task's Files: the folder is the Global Constraints' exception for Task 27, and Step 5's `git add tests/Darkraise.Tests/Benchmarks` stages it): in `a2_list_prints_exactly_the_registrys_ids`, the literal list compared with `BenchCommand.Run(["list"])` gains `"bmp.decode"`, `"bmp.encode"`, `"tga.decode"`, `"tga.encode"`, `"pnm.decode"`, `"pnm.encode"`, `"qoi.decode"`, `"qoi.encode"`, in that order, after `"webp.encode.lossless"` and before `"data.postgres.driver.bykey"`. Nothing else in the file changes.
2. `tools/tests/test_data_benchmark_rows_acceptance.py` and `tests/Darkraise.Tests/register-sweep-2.acceptance.cs` are outside the imaging folders and outside that exception, so they are not edited, skipped or excluded by a filter (spec §7: a test outside the imaging folders that needs a change is a finding for the owner, not an edit).
3. Run: `timeout 900 python3 -m unittest tools.tests.test_data_benchmark_rows_acceptance -v; $CAP tools/test.sh --project core --timeout 900 "DataBenchmarkRowsAcceptance|RegisterSweep2AcceptanceTests"`. Expected: every `DataBenchmarkRowsAcceptance` test passes. A failure of the other two files is expected only when its message is one of these: in `RegisterSweep2AcceptanceTests.A13_run_routes_every_listed_id_to_its_own_row_and_refuses_an_unknown_id`, the `Assert.Equal` of the listed ids with the literal list; in `RowTable.test_A1_rows_json_declares_the_forty_data_rows`, the comparison of the non-data ids of `rows.json`; in `Selection.test_A10_plan_prints_the_corpora_and_services`, the comparison of the `--plan` output with no selection (the corpora line now holds `benchmark.simple` after `benchmark.png`); and in any test of the Python file that calls `stub_table_with_real_rows`, `names an unknown native simple` or `is in the table but darkraise-bench does not list it` for one of the eight ids (the stub copies the real rows into a table that has no `natives.simple` and a `list` without the eight ids). A failure of these two files with any other message is judged as every Integration-check failure is: expected only under register rows 53 and 54 or the fuzz-floor row, otherwise new.
4. Record the finding once, before Step 5's commit, with the test names step 3 actually printed in place of `<names>`: `bash <plugin-root>/scripts/register add docs/dforge/registers/2026-12-07-simple-formats.md "Task 27's eight bench rows and the corpus benchmark.simple break literal lists in two tests outside the imaging folders, left unedited for the owner: RegisterSweep2AcceptanceTests A13 and tools/tests test_data_benchmark_rows_acceptance (<names>)" --state deferred --note "ruling seat bp-27-2; spec section 7 and Global Constraints: a finding for the owner, not an edit. The edit that closes it, list entries only: register-sweep-2.acceptance.cs A13 gains the eight ids bmp.decode, bmp.encode, tga.decode, tga.encode, pnm.decode, pnm.encode, qoi.decode, qoi.encode after webp.encode.lossless; test_data_benchmark_rows_acceptance.py gains a SIMPLE_ROWS tuple of those ids appended after *WEBP_ROWS in test_A1's list and in stub_table_with_real_rows' list (before *MANAGED_ROWS), box.table natives simple copied from png in that stub, and benchmark.simple after benchmark.png in test_A10's corpora line. Owed before Task 30's push. Expected red in every run until then; a failure outside this row, rows 53 and 54 and the fuzz-floor row is new"`.
5. From this task's commit through Task 29, wherever a Run line or an Integration check says PASS, it means PASS except the failures of step 3 with the messages listed there, in addition to those the Global Constraints already except. Another test found failing only because it holds the complete list of bench row ids or the complete corpora line as a literal is treated the same way: inside `tests/Darkraise.Tests/Benchmarks/` or the imaging folders it gains the eight ids or `benchmark.simple` and nothing else; anywhere else it is not edited and its name is added to that row's note.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks tools/conformance/simple-encode-host tools/tests/test_bench_run.py tools/tests/test_benchmark_corpus.py tests/Darkraise.Benchmarks tests/Darkraise.Tests/Benchmarks tests/Darkraise.Tests/Imaging/simple-formats.acceptance.cs tests/assets/verification/benchmark/simple tests/assets/verification/register.json
git add -f docs/dforge/registers/2026-12-07-simple-formats.md
git commit -m "perf(simple): add the simple format bench rows"
````
