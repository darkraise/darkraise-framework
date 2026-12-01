# JPEG Codec Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build `Darkraise.Imaging.Codecs.Jpeg.JpegCodec`, a managed port of libjpeg-turbo 3.1.4.1's decoder (R15) and compressor (R16) on M1's kernels, bit-exact with the reference on a generated, real-world and encode corpus, with its shared API, fuzz target, benchmark rows, NativeAOT check, Windows routing and documentation.

**Architecture:** Python and C tools under `tools/conformance` build libjpeg-turbo 3.1.4.1 (SIMD off, static) on the pool and generate three corpora (`conformance/jpeg` committed, `conformance/jpeg-full` regenerated in CI from hashes, `conformance/jpeg-encode` committed). The decoder is a set of internal units in `src/Darkraise/Imaging/Codecs/Jpeg` (marker reader, metadata, scan decoders, coefficient store, output stage) driven by `JpegDecoder`; the encoder is `JpegEncoder` with `HuffmanScanEncoder` and `JpegMarkerWriter`. Built bottom-up: references and the baseline decoder first (the riskiest assumption), then every other scan type, recovery and limits, then the encoder, then the programme duties.

**Tech Stack:** .NET 10 BCL (core `Darkraise`, no native import), xUnit v3 on Microsoft Testing Platform, Python 3 tools with `unittest`, C (libjpeg-turbo 3.1.4.1 via CMake), GitHub Actions on the ghr pool, Git LFS, SharpFuzz/libFuzzer.

**Spec:** docs/dforge/specs/2026-12-01-jpeg-codec-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest task total is 8, with risk-3 tasks (untrusted input parsing, recovery, limits)

**Parallelism:** sequential — inline execution

**Task check:** none — full suite every 3 tasks

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: self-hosted Linux pool, Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-01 — dforge:judge-opus — executability 14 / coherence 13 / coverage 14 / assumptions 16 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); the change adds no project (gate 2: `tools/gates/src-projects.txt` unchanged).
- `Darkraise.csproj` keeps `TreatWarningsAsErrors` and `AnalysisLevel=latest-recommended`; the core builds with zero warnings (`tools/warnings.sh core` adds none). Every new public type and member carries XML documentation (CS1591 is an error under `src/Darkraise/Imaging`).
- Reference: libjpeg-turbo `3.1.4.1` (commit `9217719d3a58633923b096af4c1d50d304768a64`), built from its pinned source archive with `-DWITH_SIMD=0 -DENABLE_SHARED=0` for the conformance tools, with SIMD on for the bench native only. Decode reference options are djpeg's defaults: `JDCT_ISLOW`, fancy upsampling on, block smoothing on, no colour quantization.
- Every file ported from libjpeg-turbo opens with the origin header M1 uses (`src/Darkraise/Imaging/Codecs/Dct/JpegIdct.cs` lines 1-5): the `Origin:` line naming the upstream file at tag `3.1.4.1`, the version line, and the owner attestation of 2026-11-24 (`PortedFileHeaderTests`).
- Bound B = 1173: the largest dequantized-coefficient magnitude for which the 8-bit `jpeg_idct_islow` port is exact (shared-primitives Port facts). A corpus file exceeding it is left out and listed in its `source.json` `excluded` list.
- Errors: malformed input fails only with `MalformedFileException`, unsupported features with `UnsupportedFormatException`, limits with `ImageLimitExceededException`; every `MalformedFileException` and `UnsupportedFormatException` message from the decoder names the marker (as `SOF0`, `DHT`, `SOS`, `APP1`, ... or `entropy data`) and its byte offset as `at offset <n>`.
- Tolerance is zero on every conformance row; a deviation is a `pending` mark naming `docs/dforge/registers/2026-12-01-jpeg-codec.md#1`, never a wider tolerance, and no `pending` mark remains when Task 23 ends (gate 3).
- Builds and filtered test runs on the dev host run under the memory cap: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- <command>` with `-m:2` for raw `dotnet` calls and an explicit timeout, then `dotnet build-server shutdown` (`tools/test.sh` and `tools/build.sh` shut the build server down themselves). Never run two core suites at once (earlyoom kills them with exit 143).
- Format every changed C# file with `csharpier format <files>` (standalone CLI, printWidth 130), never `dotnet csharpier`.
- Test files of this epic's portable units live in `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/` (namespace `Darkraise.Tests.Imaging.Codecs.Jpeg`); hand-built streams come from a test helper `JpegStreamBuilder` in that folder (Task 8 creates it).
- Commits stay local. The branch `feat/jpeg-codec` is pushed with `ALLOW_PUSH=1 git push -u origin feat/jpeg-codec` only for a `references=jpeg*` dispatch (Tasks 2, 13, 25) and once at the end (Task 36); `master` and tags are never pushed. Commit messages are `<type>(<scope>): <subject>`, subject at most 50 characters, imperative, no AI attribution. `docs/dforge` is git-ignored: stage tracked files there with `git add -f`.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

**Public API (spec §2):**
- `DecodeRequest.TargetSize` — `SizeI?`, default `null`; `init` throws `ArgumentOutOfRangeException` for a width or height below 1. `CodecRegistry.Decode`/`DecodeToBuffer` and `JpegCodec.Decode` throw `ArgumentException` for a request with both `Region` and `TargetSize`.
- `ImageInfo.Warnings` — `IReadOnlyList<DecodeWarning>`, default empty (`[]`).
- `DecodeWarning` — `public sealed record DecodeWarning(string Code, string Message)` in `Darkraise.Imaging.Codecs`.
- `DecodeLimits.MaxMetadataBytes` — `long`, default `16_777_216`; `DecodeLimits.MaxScans` — `int`, default `1_000`.
- Warning codes: `jpeg.truncated`, `jpeg.corrupt-data` (each at most once per decode, never from `Identify`).
- `ImportWarningKind.RecoveredCorruptData` — new enum member; the `ImportWarning` text is `<code>: <message>`.
- `JpegEncoderOptions.Progressive` (`bool`, default false), `JpegEncoderOptions.OptimizeHuffman` (`bool`, default false).
- `JpegCodec` — `public sealed class` in `Darkraise.Imaging.Codecs.Jpeg`: `Format` id `jpeg`, extensions `.jpg .jpeg .jpe .jfif`, `SniffLength` 3, `Sniff` true for `FF D8 FF`; `Capabilities` `Decode | Encode`; `MetadataSupport` `IccProfile | Exif | Xmp | Iptc`; `EncodeFormats` `Gray8, Rgb8, Rgba8, Bgra8`.

**Internal units (`src/Darkraise/Imaging/Codecs/Jpeg/`):**
- `JpegMarkerReader` — `static JpegHeaders ReadHeaders(JpegInput input, DecodeLimits limits, bool stopAtFirstSos, CancellationToken ct)`; `JpegInput` wraps either a `byte[]` (decode) or an `IByteSource` (identify) and counts bytes read.
- `JpegHeaders` — `Frame` (`JpegFrame`), `QuantTables` (`ushort[]?[4]`), `HuffmanDc`/`HuffmanAc` (`JpegHuffmanTable?[4]`), `ArithmeticConditioning` (DAC values), `RestartInterval`, `Jfif` (`JfifInfo?`), `Adobe` (`AdobeInfo?`), `Metadata` (`JpegMetadata`), `FirstSosOffset`.
- `JpegFrame` (`Marker` SOFn, `Precision`, `Width`, `Height`, `Components`, `Progressive`, `Arithmetic`, `Lossless`, `MaxH`, `MaxV`, `McusPerLine`, `McuRows`), `JpegComponent` (`Id`, `Index`, `H`, `V`, `QuantTable`, `BlocksPerLine`, `BlockRows`), `JpegScan` (`Components`, `Ss`, `Se`, `Ah`, `Al`, `DcTable`/`AcTable` per component, `DataOffset`).
- `JpegMetadata` — `Exif`, `Xmp`, `IccProfile`, `Iptc` (`byte[]?`), `Orientation` (`int`, 1 when absent).
- `JpegMetadataCollector` — receives each APP0, APP1, APP2, APP13 and APP14 segment from `JpegMarkerReader`, charges kept blocks to `MaxMetadataBytes`, and yields `JpegMetadata`, `JfifInfo` and `AdobeInfo`.
- `JpegColorSpaceRules.Resolve(JpegHeaders) → JpegColorSpace` (`Gray`, `YCbCr`, `Rgb`, `Cmyk`, `Ycck`).
- `HuffmanScanDecoder`, `ArithmeticScanDecoder`, `LosslessScanDecoder` — each `DecodeScan(JpegScan scan, JpegDecodeState state, CancellationToken ct)`; `JpegDecodeState` owns the input span, position, restart counter, `JpegWarnings` and the coefficient or sample sink.
- `JpegCoefficientStore` — single-MCU-row mode and whole-image mode; `JpegOutputStage` — `JpegOutputStage(JpegFrame frame, JpegColorSpace colorSpace, JpegScalePlan scale, IPixelSink sink)` and `void EmitMcuRow(JpegCoefficientStore store, int mcuRow, CancellationToken ct)` (DCT) / `void EmitSampleRows(ReadOnlySpan<ushort> samples, int firstRow, int rowCount, CancellationToken ct)` (lossless), writing rows to the sink in bands of one MCU row; `JpegScalePlan` holds the denominator and each component's IDCT size (full scale: denominator 1, every size 8).
- `JpegDecoder` — `const int MaxBlockVisitsPerBlock = 64`; `ImageInfo Decode(byte[] input, DecodeRequest request, IPixelSink sink, CancellationToken ct)`.
- `JpegDecodeState`, `JpegWarnings` and `JpegTestHooks` live in `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecodeState.cs` (Task 11 creates it). `JpegTestHooks` — `[ThreadStatic] internal static Action<string>? OnMcuRow`, invoked once per MCU row with `"sequential"`, `"progressive"`, `"output"` (or `"lossless"`, `"arithmetic"`), visible to `Darkraise.Tests` through the existing `InternalsVisibleTo`.
- `JpegEncoder` — `static void Encode(EncodeFrame frame, ImageMetadata? metadata, JpegEncoderOptions options, Stream output)`; `HuffmanScanEncoder`; `JpegMarkerWriter`; `JpegExifOrientation.Stamp(byte[]? exif, int orientation) → byte[]?`; `JpegGenOptimalTable.Build(ReadOnlySpan<long> frequencies, Span<byte> bits, Span<byte> values)`.
- `MetadataBlockLimits` — `internal static class` in `src/Darkraise/Imaging/Codecs/MetadataBlockLimits.cs`: `static long? For(string formatId, MetadataBlock block)`, with `MetadataBlock` `Exif`, `Xmp`, `IccProfile`, `Iptc`; JPEG values 65,527 / 65,502 / 16,707,345 / 65,506.

**Tools:**
- `tools/conformance/generate.py` `FORMATS` entries `jpeg`, `jpeg-full`, `jpeg-encode`: `{"source": <C file>, "build": "libjpeg-turbo", "tolerance": "conformance/jpeg", "kind": "decode" | "encode"}` (`source` keeps its meaning: the reference tool's C file); the `png` entry gains `"tolerance": "conformance/png"`, `"kind": "decode"` and keeps `source`, `pkg_config` and `apt`. `--tools` for a `libjpeg-turbo` build prints `cc=gcc cmake python3 curl git-lfs`.
- JPEG `source.json`: `{"set": "commit" | "full" | "encode", "byteCap": <bytes>, "excluded": [{"id", "reason"}], "sources": [{"name", "kind": "library" | "archive" | "generator", "url", "sha256", "size", "version", "origin", "licence", "member"?, "mirror"?}]}`; the `library` source is the libjpeg-turbo archive.
- `jpeg_reference [--scale 1/2|1/4|1/8] <in.jpg> <out.pam>` — exit 0 with a PAM (`RGB_ALPHA`, `MAXVAL 65535` for grayscale and three-component files; `CMYK`, `DEPTH 4`, `MAXVAL 65535` for four-component), exit 2 with libjpeg's message when it refuses or the file has two or more than four components, exit 3 with `coefficient <v> exceeds B` when an 8-bit DCT file has a dequantized coefficient magnitude over 1173; `--version` prints `libjpeg-turbo 3.1.4.1`.
- `jpeg_generate --set commit|full <sources-dir> <out-dir>` — writes `<id>.jpg` files deterministically, ids `<source>-<mode>` where `<source>` is `photo`, `synthetic` or `grayphoto` and `<mode>` names the matrix values joined by `-` (for example `synthetic-arith-seq-420-q90-rst1`); the commit set always holds `synthetic-arith-seq-rst1` (restart interval 1) and `synthetic-arith-dac` (non-default DAC conditioning: DC L 2, U 5, AC Kx 10); `generate.py` derives the truncated and corrupted copies from them (`<id>-trunc-<pct>`, `<id>-trunc-sos-header`, `<id>-trunc-after-sos`, `<id>-bad-restart`, `<id>-garbage-before-marker`, `<id>-flip-huffman`, `<id>-flip-arith`).
- JPEG decode manifests add, per case, `referenceSha256` (`decode` rows) and optional `decode` (`{"scale": "1/2" | "1/4" | "1/8"}`); `STRICT_CASE_FIELDS` adds both.
- `generate.py <format> --materialize <dir>` — for a `generated` asset: regenerates into `${DARKRAISE_CORPUS_CACHE:-$HOME/.cache/darkraise-framework-corpus}/<format>/<manifest sha256>/` when absent, checks every case and reference against the manifest's hashes (`::error::<file> has sha256 <x>, the manifest says <y>`, exit 1), then copies `cases/` and `references/` into `<dir>`.
- `jpeg_encode_reference --quality <q> --mode baseline|optimized|progressive [--subsampling 4:4:4|4:2:2|4:2:0] [--exif f] [--xmp f] [--icc f] [--iptc f] <in.pam> <out.jpg>`; `encode.json` as spec §6 Encode states.
- Register assets: `conformance.jpeg` (storage `lfs`, gate `commit`, pathGlob `conformance/jpeg/**`), `conformance.jpeg-full` (storage `generated`, gate `nightly`, pathGlob `conformance/jpeg-full/**`), `conformance.jpeg-encode` (storage `lfs`, gate `commit`), `benchmark.jpeg` (storage `lfs`, gate `milestone`), `fuzz.jpeg-decode` (storage `git`, gate `commit`); tolerance row `conformance/jpeg` (depth 16, zero).
- Conformance skip and fail reasons: `corpus not generated: <file>` (Skip when `DARKRAISE_CONFORMANCE_GATES` is unset, Fail when it selects the row's gate).
- `EncodeConformanceManifest.Load(string directory)` (`tests/Darkraise.Imaging.Testing/EncodeConformanceManifest.cs`) — the `encode.json` cases as records; `CodecRowHelpers` (`tests/Darkraise.Benchmarks/Rows/CodecRowHelpers.cs`) — corpus loading, buffer reuse and the timed-output checksum shared by the PNG and JPEG rows.
- Bench rows `jpeg.decode`, `jpeg.decode.progressive`, `jpeg.decode.scaled8`, `jpeg.encode`, `jpeg.encode.progressive`; native key `jpeg` (`tools/benchmarks/jpeg_bench.c`).
- Fuzz target id `jpeg-decode`, class `JpegDecodeTarget`; AOT module check for `Imaging/Codecs/Jpeg`.

## Assumptions (evidence)

- The commit set departs from spec §6 Bounds ("no pairs") by two rows, `synthetic-arith-seq-rst1` (arithmetic × restart interval 1) and `synthetic-arith-dac` (arithmetic with non-default DAC conditioning): plan decision 2026-12-01, so that Task 16's arithmetic restart and conditioning paths run on every push; both are 64×64 at most and add under 70 KiB to the 2 MiB cap.
- The pool has `cmake` and `nasm` on both hosts — unverified — Task 2 verifies it: its push run's `Bench tools` step and its dispatch's `Tool check` check them on the hosts they land on, and Task 2 Step 4 repeats the `references=jpeg-full` dispatch until two distinct runner host names are recorded (at most three repeats; past that, a ruling records the unchecked host and Task 36's runs check it).
- The riskiest assumption (ported decoding equals djpeg's on the whole corpus) — unverified — Task 1 verifies its reference half (the build, the census of refusals, bound-B exceedances and visits per block, run on the pool in Task 2), and Task 13 verifies its decode half on the generated and real-world rows before Task 14 builds any other scan type. The spec asks the first task to do both; one task cannot hold the reference tools and a decoder under Rule S, so the order keeps its intent: no other scan type is built before the baseline rows match.
- The 12-bit IDCT has no separately recorded bound — unverified — Task 1 reads `JpegIdct.Islow8x8Bits12`'s intermediate widths and records in this section whether a 12-bit bound applies; `jpeg_reference.c` checks only the bound that applies.
- `MsbBitReader` in `ByteStuffing.Jpeg` mode stops at a marker and supplies zero bits (`src/Darkraise/IO/Bits/MsbBitReader.cs` header comment); `QmDecoder` exposes `Marker` and `Overrun` (`src/Darkraise/IO/Compression/QmDecoder.cs`).
- M1's kernels cover every size and depth the decoder needs: `JpegIdct.Islow8x8`, `Islow4x4`, `Islow2x2`, `Islow1x1` and their `Bits12` forms; `JpegResample` fancy H2V1/H1V2/H2V2 and box; `JpegColor.YCbCrToRgb`, `YcckToCmyk`, `RgbToYCbCr`; `JpegFdct.Islow8x8`, `ComputeDivisors`, `Quantize` (read 2026-12-01).
- `CodecRegistry.CreateDefault()` and the PNG codec are the registration and codec patterns (`src/Darkraise/Imaging/Codecs/CodecRegistry.cs`, `Png/PngCodec.cs`, read 2026-12-01).
- `lfs-include.py` fetches only assets whose `storage` is `lfs` (`tools/lfs-include.py:36`), so a `generated` asset is never fetched.
- Early CI: the spec's decision is "reference dispatches only — consented 2026-12-01", which is neither the first nor the midway point, so the header has no `Early CI:` line; the consented pushes are the three `references=jpeg*` dispatches named in Global Constraints.
- The M2 register already records this epic's ownership of the shared API, recipes, runner fields and gate-3 mapping (its rows #2-#9 and #12, written at the spec stage, Fable ruling R29); Task 6 adds only the landing note to row 12.
- libjpeg-turbo installs the standard Annex K tables into Huffman slots 0 and 1 when a scan references them undefined (`jstdhuff.c` `std_huff_tables`, called from `jinit_huff_decoder` and `jinit_phuff_decoder`), by inference from the 3.1.4.1 sources — Task 8 Step 3 confirms it against the source archive Task 2 pins before writing the refusal rule.
- Register row 4 (ICC unreachable from `ExportService`) is deferred: the spec records it as adjacent and not changed here, and it needs the owner's decision.

## Task index

1. Reference decode tool and libjpeg-turbo build recipe
2. Pool tool check and real-world reference census
3. Generated matrix tool
4. Generated corpus storage
5. TargetSize on DecodeRequest
6. Decode warnings and metadata and scan limits
7. Conformance runner: generated rows, scaled rows and CMYK
8. Marker reader and frame model
9. Metadata blocks and colour-space rules
10. JpegCodec Identify and the default registry
11. Sequential Huffman scan decoder
12. Output stage at full scale
13. Baseline decode end to end and the commit corpus
14. Progressive Huffman decoding and the coefficient store
15. Block smoothing
16. Arithmetic decoding
17. Lossless decoding
18. Twelve-bit, CMYK and YCCK output
19. Scaled decode
20. Truncation and corrupt-data recovery
21. Decode warnings reach the user
22. Regenerating jpeg-full in CI
23. Gate 3 mapping and corpus documentation
24. Encode reference tool and encode.json
25. Encode corpus and its loader
26. Baseline and optimized encode
27. Progressive encode
28. Encoder metadata and the orientation stamp
29. Export of oversize metadata and orientation
30. Windows routing and the Win32UI tests
31. Bench checksum follow-ups
32. JPEG bench rows
33. Fuzz target jpeg-decode
34. NativeAOT jpeg check
35. Documentation and origin headers
36. CI evidence: Windows, fuzz and bench dispatches

---

### Task 1: Reference decode tool and libjpeg-turbo build recipe

**Files:**
- Create: `tools/conformance/jpeg_reference.c`
- Modify: `tools/conformance/generate.py`
- Test: `tools/tests/test_conformance_generate.py`

**Interfaces:**
- Consumes: none
- Produces: Contracts › Tools: the `FORMATS` entries, the JPEG `source.json` schema, the `libjpeg-turbo` build recipe, `jpeg_reference`'s command line and exit codes, `referenceSha256` and `decode` case fields.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_conformance_generate.py::JpegRecipeTests::test_tools_line_names_cmake` (unit): given `generate.py jpeg --tools`, asserts stdout is exactly `cc=gcc cmake python3 curl git-lfs` and exit 0; fails today because `jpeg` is not in `FORMATS` (exit 2).
- `...::JpegRecipeTests::test_tolerance_from_entry` (unit): given a fake reference tool (a Python script that copies a fixed PAM and prints `libjpeg-turbo 3.1.4.1` for `--version`) passed with `--reference-tool` and a `jpeg-full` source list whose `archive` source is a `file://` tarball of two `.jpg` members, asserts the written manifest's `toleranceId` is `conformance/jpeg` and its `format` is `jpeg-full`; fails today because the tolerance id is derived from the format name.
- `...::JpegRecipeTests::test_exit_3_fails_unless_excluded` (unit): given a fake tool exiting 3 with `coefficient 1400 exceeds B` on case `x`, asserts generation exits 1 with `::error::x exceeds bound B` when `excluded` lacks `x`, and succeeds without a row `x` when `excluded` holds `{"id": "x", "reason": "..."}`; fails today because exit 3 is treated as a tool failure with no exclusion list.
- `...::JpegRecipeTests::test_reference_hash_and_scale_rows` (unit): given the fake tool and a source list, asserts each `decode` row carries `referenceSha256` equal to the SHA-256 of its reference file, and that a case generated with scale `1/4` carries `"decode": {"scale": "1/4"}` and id `<id>-scale4`; fails today because neither field exists.
- `...::JpegRecipeTests::test_verify_strict_on_decode_fields` (unit): given two generated directories differing only in one case's `decode` object, asserts `--verify` prints `differs: <id>/decode` and exits 1; fails today because `decode` is not a strict field.
- `...::JpegRecipeTests::test_visits_per_block` (unit): given a hand-written byte string with SOF2 (two components, 2×2 and 1×1 sampling, 16×16 pixels: 4 + 1 blocks) and three SOS headers (both components; component 1 only; component 2 only), asserts `scan_visits(path)` returns `2.0` ((5 + 4 + 1) / 5); fails today because `scan_visits` is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: FAIL in every `JpegRecipeTests` test (`jpeg` unknown, missing fields, `scan_visits` undefined).

- [ ] **Step 3: Implement**

1. `generate.py`: reshape `FORMATS` as Contracts › Tools says; the manifest's `toleranceId` comes from the entry. Source lists: when `source.json` has `sources`, the `library` source is fetched like today's archive (same cache and hash check) and the `archive` sources' members become inputs; the old single-archive form stays for `png`.
2. Build recipe `libjpeg-turbo`: unpack the library archive into the work directory, `cmake -G "Unix Makefiles" -DCMAKE_BUILD_TYPE=Release -DWITH_SIMD=0 -DENABLE_SHARED=0 -DWITH_TURBOJPEG=0`, `cmake --build . -j 2`, then `cc -O2 -o <tool> <tool.c> -I<src> -I<build> <build>/libjpeg.a -lm`. Raise the build command timeout from 300 s to 900 s for this recipe only (`run(command, timeout=...)`).
3. `reference_case`: exit 3 → `GenerateError("::error::<id> exceeds bound B: <stderr>")` unless `excluded` names the id, in which case the case is dropped. Record `referenceSha256`. When `source.json` lists `"scales": ["1/2", "1/4", "1/8"]` for a source, also run the tool with `--scale` for each image whose three scaled sizes differ (larger side at least 5) and write `<id>-scale<d>` rows with the `decode` object.
4. Add `scan_visits(path)`: walks markers from SOI, reads SOFn component sampling factors and computes each component's blocks (`ceil(ceil(W * h / Hmax) / 8) * ceil(ceil(H * v / Vmax) / 8)`), sums the blocks of every SOS's components, divides by the frame's total blocks. `generate()` prints `::notice::max visits per block <x> (<id>)` once per run.
5. `jpeg_reference.c`: decode with `jpeg_read_header` defaults (djpeg's: `JDCT_ISLOW`, `do_fancy_upsampling`, `do_block_smoothing`), `--scale 1/d` sets `scale_num=1, scale_denom=d`; output RGB for one or three components, CMYK for four; widen per spec Decision 10 (8-bit or less: `v` replicated to 16 bits as `v * 257` after replication to 8 bits; above 8: bit replication to 16 bits); 12-bit through `jpeg12_read_scanlines`, lossless 2-16 bit through `jpeg16_read_scanlines`; components other than 1, 3, 4 → exit 2. Bound check: for an 8-bit DCT file read the coefficients with `jpeg_read_coefficients` on a second decompressor and exit 3 when any `|coef * quant| > 1173`. `--version` prints `libjpeg-turbo 3.1.4.1`. Error manager: `longjmp` to exit 2 with the formatted message.
6. Read `JpegIdct.Islow8x8Bits12` and record in this plan's Assumptions whether a 12-bit bound applies (amend through `scripts/plan-amend` in an auto run); if it does, `jpeg_reference.c` checks it for 12-bit files the same way.
7. The `png` path behaves exactly as before.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v` and `timeout 120 cc -fsyntax-only -Wall tools/conformance/jpeg_reference.c -I<libjpeg-turbo include dir> || true` (the syntax check runs only when the headers are installed on the dev host; the pool build of Task 2 is the real check)
Expected: PASS, every existing PNG test included.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/jpeg_reference.c tools/conformance/generate.py tools/tests/test_conformance_generate.py
git commit -m "feat(conformance): add the libjpeg-turbo reference"
```

### Task 2: Pool tool check and real-world reference census

**Files:**
- Create: `tests/assets/verification/conformance/jpeg-full/source.json`
- Modify: `.github/workflows/portable-tests.yml` (step `Bench tools`), `.github/workflows/ci.yml` (job `references`, `timeout-minutes`), `THIRD-PARTY-NOTICES.md`
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: Task 1's recipe and tool.
- Produces: the pinned `library` and `archive` sources (libjpeg-turbo 3.1.4.1, its `testimages`, image-rs `jpeg-decoder` reftests) in `jpeg-full/source.json`, with `excluded` holding every bound-B file.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_workflows.py::test_portable_linux_job_checks_bench_tools_before_tool_tests`**

- The assertion of the step before `Tool tests` changes to `r"(?m)^\s+run: tools/ci-tool-check\.sh cc=gcc pkg-config pkg:libpng=libpng-dev pkg:zlib=zlib1g-dev cmake nasm$"`; it fails until the step gains `cmake nasm`. The source list and the CI run are checked by the run's own steps (`Tool check`, `Generate twice`, the `diff -r` of the two generations).

Run: `timeout 600 python3 -m unittest tools.tests.test_workflows -v`
Expected: FAIL in `test_portable_linux_job_checks_bench_tools_before_tool_tests`.

- [ ] **Step 2: Pin the sources**

Write `jpeg-full/source.json` with `set` `full`, `byteCap` 419430400, the libjpeg-turbo 3.1.4.1 source archive (GitHub release tarball, SHA-256 and size measured with `curl -L` and `sha256sum` on the dev host into the scratchpad), the `testimages` directory as an `archive` source (the same tarball with member glob `*/testimages/*.jpg`), and the image-rs `jpeg-decoder` reftest images at a pinned commit archive (member glob `*/tests/reftest/images/*.jpg`; record its licence `MIT OR Apache-2.0`). Check each file's licence; a file of unclear licence goes to `excluded` with reason `licence`. Add the `## libjpeg-turbo testimages` and `## image-rs jpeg-decoder reftests` notices to `THIRD-PARTY-NOTICES.md`. Add `cmake nasm` to the end of the `Bench tools` step's tool list and run `timeout 600 python3 -m unittest tools.tests.test_workflows -v` (PASS). No `manifest.json` yet: a directory without one is skipped by the theory, the manifest check and gate 3.

- [ ] **Step 3: Run on the pool**

Run: `ALLOW_PUSH=1 git push -u origin feat/jpeg-codec`, then `timeout 3600 tools/ci-dispatch.sh --expect-step "Tool check" --expect-step "Generate twice" references=jpeg-full`
Expected: exit 0. On a failure, read the failed log (`gh run view <id> --log-failed`): a missing `cmake` is the owner's to install (record it with `scripts/auto-run ruling add` and stop the task); an over-long build raises `timeout-minutes` of the `references` job to 30 and the run is repeated; a bound-B exit names the file, which goes into `excluded`, and the run is repeated.

- [ ] **Step 4: Record the census**

Repeat `timeout 3600 tools/ci-dispatch.sh --expect-step "Tool check" references=jpeg-full` until `tools/ci-wait.sh --run <id>` has reported two distinct runner host names across this task's runs (at most three repeats; past that, record the unchecked host with `scripts/auto-run ruling add`). Download the artifact (`gh run download <id> -n conformance-jpeg-full -D <scratchpad>/census`), count `refuse` rows and read the `max visits per block` notice from the run log. If any file exceeds 64 visits per block, raise `MaxBlockVisitsPerBlock` in Contracts to the next power of two above the maximum through `scripts/plan-amend` before Task 14. Record the host names, the build time and the census in the ledger. Confirm the push run's `Bench tools` step passed (`tools/ci-wait.sh --event push`).

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/conformance/jpeg-full/source.json .github/workflows/portable-tests.yml .github/workflows/ci.yml THIRD-PARTY-NOTICES.md tools/tests/test_workflows.py
git commit -m "chore(conformance): pin the JPEG reference sources"
```

### Task 3: Generated matrix tool

**Files:**
- Create: `tools/conformance/jpeg_generate.c`
- Modify: `tools/conformance/generate.py`
- Test: `tools/tests/test_conformance_generate.py`

**Interfaces:**
- Consumes: Task 1's recipe (`generator` source kind compiles `jpeg_generate.c` against the same static library).
- Produces: Contracts › Tools: `jpeg_generate`'s command line and the derived-copy case ids; the `byteCap` check.

**Items:** 1
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tools/tests/test_conformance_generate.py::JpegRecipeTests`**

- `...::JpegRecipeTests::test_derived_copies` (unit): given a fake generator that writes one 300-byte baseline file `g.jpg` (SOI, DQT, SOF0, DHT, SOS header at offset 200, 90 bytes of entropy data containing one `FF D0` restart marker, EOI), asserts the cases include `g-trunc-50` (the first 150 bytes), `g-trunc-sos-header` (cut 3 bytes into the SOS header), `g-trunc-after-sos` (cut at the SOS header's end), `g-bad-restart` (the `D0` byte replaced by `D3`), `g-garbage-before-marker` (bytes `00 11 22` inserted before EOI) and `g-flip-huffman` (bit 0 of the entropy byte at the data's midpoint flipped), all byte-exact; fails today because derived copies are not made.
- `...::JpegRecipeTests::test_byte_cap` (unit): given `byteCap` 1000 and generated files totalling 1,500 bytes, asserts exit 1 with `::error::generated directory is 1500 bytes; byteCap is 1000`; fails today because nothing checks the size.
- `...::JpegRecipeTests::test_case_cap` (unit): generating `jpeg-full` when the committed `conformance/jpeg/manifest.json` (read from `--root`) holds 1,500 cases and the new set would hold 501 → exit 1 with `::error::the decode directories would hold 2001 cases; the cap is 2000`; fails today because nothing counts cases.
- `...::JpegRecipeTests::test_generator_deterministic` (integration, skipped unless `cmake` and the library archive are in the conformance cache): runs the real generator twice into two directories, asserts identical file lists and hashes, and that the `commit` set's ids include `synthetic-arith-seq-rst1` and `synthetic-arith-dac` and every id matches `^(photo|synthetic|grayphoto)-[a-z0-9-]+$`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: FAIL in `test_derived_copies`, `test_byte_cap` and `test_case_cap`.

- [ ] **Step 3: Implement**

1. `jpeg_generate.c` writes the covering matrix of spec §6 from the `generator` source's three images (decoded from their PNG/PAM files): for `--set full`, baseline and extended at qualities 10, 50, 90, 100; 12-bit (`jpeg12_write_scanlines`); progressive (`jpeg_simple_progression`); arithmetic sequential and progressive (`arith_code`); lossless predictors 1-7 × point transforms 0 and 2 × precisions 2, 8, 12, 16 (`jpeg_enable_lossless`, `jpeg16_write_scanlines`); sampling 4:4:4, 4:2:2, 4:2:0, 4:4:0, 4:1:1 and the odd combinations 1×2/2×1/1×1 and 3×1/1×1/1×1; grayscale; Adobe RGB (`jpeg_set_colorspace(JCS_RGB)`); CMYK and YCCK with and without APP14 (`write_Adobe_marker`); restart intervals 1 and 7 MCUs; sizes 1×1, 7×3, 17×9; the large photograph (at most 4 MP, at most 6 rows); ICC, EXIF, XMP and IPTC variants on one file per kind; pairs entropy coding × sampling and mode × precision. For `--set commit`: every source cropped to at most 64×64 and one row per value of each axis, no pairs, plus two arithmetic rows Task 16 tests: `synthetic-arith-seq-rst1` (`arith_code` TRUE, `restart_interval` 1) and `synthetic-arith-dac` (`arith_code` TRUE, `arith_dc_L[0]` 2, `arith_dc_U[0]` 5, `arith_ac_K[0]` 10). Every id follows Contracts › Tools (`<source>-<mode>`). Fixed seeds; no timestamps.
2. `generate.py`: the `generator` source kind compiles and runs the tool into the work directory, then derives copies (spec §6: fractions 25, 50, 75; inside and right after the first SOS header; corrupted restart; garbage before a marker; flipped Huffman and arithmetic bits) for one baseline, one progressive and one arithmetic file in `commit`, every sequential and progressive file in `full`. A flipped bit whose reference exceeds B is not written. After the references, sum the generated `cases/` and `references/` sizes and fail over `byteCap`; for a `jpeg` or `jpeg-full` generation, add the other decode directory's committed case count (from its `manifest.json` under `--root`, 0 when absent) and fail over 2,000 cases.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/jpeg_generate.c tools/conformance/generate.py tools/tests/test_conformance_generate.py
git commit -m "feat(conformance): generate the JPEG matrix"
```

### Task 4: Generated corpus storage

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/AssetRegister.cs`, `tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceManifestTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contracts › Tools: storage `generated` for register assets.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `ConformanceManifestTests::Generated_asset_allows_absent_files` (unit): given a temporary conformance root with directory `x-full` whose `manifest.json` names `cases/a.jpg` and `references/a.pam` that do not exist, and a register whose asset `conformance.x-full` has storage `generated`, asserts `ConformanceManifestCheck.Problems(...)` is empty; fails today because a missing named file is a problem.
- `ConformanceManifestTests::Lfs_asset_still_requires_files` (unit): the same with storage `lfs`, asserts the problem list contains `x-full: cases/a.jpg is missing`; guards the existing rule.
- `ConformanceManifestTests::Register_accepts_generated_storage` (unit): given a register JSON with one asset of storage `generated`, asserts `AssetRegister.Load` returns it with `Storage == "generated"`; fails today because only `lfs` and `git` are accepted.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ConformanceManifestTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL in the two new positive tests.

- [ ] **Step 3: Implement**

1. `AssetRegister`: accept `generated` beside `lfs` and `git` wherever storage is validated; a `generated` asset needs no file under its glob in git other than its `source.json` and `manifest.json`.
2. `ConformanceManifestCheck`: for a directory whose asset is `generated`, skip the "named file present" and "no unnamed file" checks for `cases/` and `references/`; every other check (schema, unique ids, tolerance row, pending values) stays.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Conformance" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/AssetRegister.cs tests/Darkraise.Imaging.Testing/ConformanceManifestCheck.cs tests/Darkraise.Tests/Imaging/Conformance/ConformanceManifestTests.cs
git commit -m "test(conformance): accept generated corpus storage"
```

### Task 5: TargetSize on DecodeRequest

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/DecodeRequest.cs`, `src/Darkraise/Imaging/Codecs/CodecRegistry.cs`, `src/Darkraise/Imaging/Codecs/ImageHeader.cs`, `src/Darkraise/Imaging/Codecs/IImageCodec.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryOperationTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contracts › Public API: `DecodeRequest.TargetSize`, the `Region` + `TargetSize` refusal in `CodecRegistry`.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryOperationTests.cs`**

- `CodecRegistryOperationTests::TargetSize_below_one_throws` (unit): `new DecodeRequest { TargetSize = new SizeI(0, 5) }` and `(5, 0)` each throw `ArgumentOutOfRangeException`; fails today because the property does not exist.
- `CodecRegistryOperationTests::Region_and_TargetSize_together_throw` (unit): `CodecRegistry.CreateDefault().Decode(<a 4×4 PNG source>, new DecodeRequest { Region = new RectI(0, 0, 2, 2), TargetSize = new SizeI(2, 2) }, sink, default)` throws `ArgumentException`; fails today (no property).
- `CodecRegistryOperationTests::Png_ignores_TargetSize` (unit): decoding a 16×16 PNG with `TargetSize = (2, 2)` yields a header of size 16×16 and pixels equal to the plain decode; fails today (no property).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~CodecRegistryOperationTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile (`TargetSize` not defined).

- [ ] **Step 3: Implement**

1. `DecodeRequest.TargetSize` (`SizeI?`, backing field validated in `init`), XML doc per spec §2.2: largest denominator rule, stored coordinates, axis swap for EXIF orientations 5-8, codecs that cannot scale ignore it, lossless JPEG ignores it.
2. `CodecRegistry`: every decode entry point that takes a `DecodeRequest` throws `ArgumentException` naming both properties when both are set, before resolving a codec.
3. Doc text only: `ImageHeader.Size` "the decoded size: the stored size, or the scaled size a `TargetSize` chose"; `ImageHeader.Extent` "in decoded coordinates"; `IImageCodec.Decode` "returns what `Identify` would, plus the warnings of the decode".

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging.Codecs" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/DecodeRequest.cs src/Darkraise/Imaging/Codecs/CodecRegistry.cs src/Darkraise/Imaging/Codecs/ImageHeader.cs src/Darkraise/Imaging/Codecs/IImageCodec.cs tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryOperationTests.cs
git commit -m "feat(imaging): add a target-size decode hint"
```

### Task 6: Decode warnings and metadata and scan limits

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/DecodeWarning.cs`
- Modify: `src/Darkraise/Imaging/Codecs/ImageInfo.cs`, `src/Darkraise/Imaging/Codecs/DecodeLimits.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/DecodeLimitsTests.cs`

**Interfaces:**
- Consumes: none
- Produces: Contracts › Public API: `DecodeWarning`, `ImageInfo.Warnings`, `DecodeLimits.MaxMetadataBytes`, `DecodeLimits.MaxScans`.

**Items:** 1
**Depends on:** none
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Codecs/DecodeLimitsTests.cs`**

- `DecodeLimitsTests::New_limits_have_their_defaults` (unit): asserts `DecodeLimits.Default.MaxMetadataBytes == 16_777_216` and `DecodeLimits.Default.MaxScans == 1_000`; fails today because neither member exists.
- `DecodeLimitsTests::ImageInfo_warnings_default_empty` (unit): a new `ImageInfo { FormatId = "x", Width = 1, Height = 1, PixelFormat = PixelFormat.Rgba8, BitsPerSample = 8 }` has `Warnings` empty and not null, and `new DecodeWarning("jpeg.truncated", "m")` equals another with the same values; fails today (no members).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~DecodeLimitsTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

The three members and the record as Contracts states, XML-documented: `MaxMetadataBytes` with spec Decision 9's definition (blocks kept, ICC at assembled size, APP13 at concatenated size, over it refused with `ImageLimitExceededException`), `MaxScans` (scan headers per file), `Warnings` ("recoveries the decode made; `Identify` returns none"). Then set M2 register row 12's note to say the member landed here (`scripts/register set docs/dforge/registers/2026-11-24-m2-web-formats-serving.md 12 open --note "<existing note>; DecodeLimits.MaxMetadataBytes added by the JPEG epic (feat/jpeg-codec)"`).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/DecodeWarning.cs src/Darkraise/Imaging/Codecs/ImageInfo.cs src/Darkraise/Imaging/Codecs/DecodeLimits.cs tests/Darkraise.Tests/Imaging/Codecs/DecodeLimitsTests.cs
git add -f docs/dforge/registers/2026-11-24-m2-web-formats-serving.md
git commit -m "feat(imaging): add decode warnings and limits"
```

### Task 7: Conformance runner: generated rows, scaled rows and CMYK

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/ConformanceManifest.cs`, `tests/Darkraise.Imaging.Testing/ConformanceRunner.cs`, `tests/Darkraise.Imaging.Testing/PamFile.cs`, `tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs`

**Interfaces:**
- Consumes: Task 4 (`generated` storage), Task 5 (`DecodeRequest.TargetSize`).
- Produces: Contracts › Tools: the `corpus not generated` reasons, the `decode` object turned into `TargetSize`, CMYK comparison; `PamFile` reads `CMYK` (`DEPTH 4`, `MAXVAL 65535`) and 8-bit `GRAYSCALE` and `RGB` (`MAXVAL 255`).

**Items:** 1
**Depends on:** Task 4, Task 5
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs`**

- `ConformanceRunnerTests::Absent_file_skips_when_gates_unset` (unit): a row whose `input` file does not exist, `ConformanceGates` unset, returns `Skip("corpus not generated: cases/a.jpg")`; fails today because the file open throws and the verdict is `Fail`.
- `ConformanceRunnerTests::Absent_file_fails_when_gate_selected` (unit): the same with `ConformanceGates.Only([nightly])` and gate `nightly` returns `Fail("corpus not generated: cases/a.jpg")`.
- `ConformanceRunnerTests::Decode_scale_becomes_TargetSize` (unit): given a fake codec registered for a test format that records the `DecodeRequest` it receives, a 17×9 image and a row with `"decode": {"scale": "1/4"}`, asserts the codec saw `TargetSize == new SizeI(5, 3)`; fails today because the field is ignored.
- `ConformanceRunnerTests::Cmyk_reference_compares_stored_values` (unit): a fake codec decoding to `Cmyk8` values (10, 20, 30, 40) and a CMYK PAM holding (2570, 5140, 7710, 10280) returns `Pass`, and one holding 2571 in the first sample returns `Fail` naming sample 0; fails today because `PamFile` rejects `CMYK`.
- `ConformanceRunnerTests::Pam_reads_8bit_rgb_and_gray` (unit): `PamFile.Read` of a 2×1 `RGB` `MAXVAL 255` file and a `GRAYSCALE` one returns their samples; fails today with the `RGB_ALPHA`-only refusal.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ConformanceRunnerTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

1. `ConformanceCase` gains `Decode` (`{ Scale }`) and `ReferenceSha256`; the JSON context learns both.
2. `Evaluate`: after the pointer check, a missing input or reference returns the Contracts reason (Skip when gates are unset, Fail when the row's gate is selected).
3. `Disagreement`: with a `decode.scale` of `1/d`, decode through `registry.Decode` with `TargetSize = (ceil(W/d), ceil(H/d))` (W and H from `Identify`); when the reference's tuple type is `CMYK`, decode to the codec's native CMYK format and compare the stored values widened to 16 bits by Decision 10 against the reference, sample by sample, under the row's tolerance; otherwise keep today's `Rgba16` path.
4. `PamFile`: the three new tuple types; `RGB_ALPHA` reading unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Conformance" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS, the PNG rows included.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/ConformanceManifest.cs tests/Darkraise.Imaging.Testing/ConformanceRunner.cs tests/Darkraise.Imaging.Testing/PamFile.cs tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs tests/Darkraise.Tests/Imaging/Conformance/ConformanceRunnerTests.cs
git commit -m "test(conformance): run scaled, CMYK and generated rows"
```

### Task 8: Marker reader and frame model

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerReader.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegFrame.cs` (with `JpegComponent`, `JpegScan`, `JpegHeaders`, `JpegInput`)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegMarkerReaderTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegStreamBuilder.cs`

**Interfaces:**
- Consumes: Task 6 (`DecodeLimits.MaxScans` is read by later tasks; this task reads `CheckImage`).
- Produces: Contracts › Internal units: `JpegMarkerReader.ReadHeaders`, `JpegHeaders`, `JpegFrame`, `JpegComponent`, `JpegScan`, `JpegInput`; `JpegStreamBuilder` (test helper: `Soi()`, `Dqt(...)`, `Sof(marker, precision, w, h, components)`, `Dht(...)`, `Dac(...)`, `Dri(n)`, `Sos(...)`, `App(n, bytes)`, `Com(...)`, `Raw(bytes)`, `Eoi()`, `ToArray()`).

**Items:** 1
**Depends on:** Task 6
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

`JpegMarkerReaderTests` (unit), each on a `JpegStreamBuilder` stream; the asserted exception messages contain the marker and `at offset <n>` with the segment's marker offset:
- `Parses_baseline_headers`: SOI, DQT (table 0, 8-bit), SOF0 (8-bit, 17×9, components 1:2×2 q0, 2:1×1 q0, 3:1×1 q0), DHT (DC 0, AC 0), SOS → frame 17×9, `MaxH` 2, `MaxV` 2, `McusPerLine` 2, `McuRows` 1, component 1 `BlocksPerLine` 3 and `BlockRows` 2, quant table 0 present, `FirstSosOffset` equal to the SOS marker's offset.
- `Malformed_segments_throw` (theory, one row each): DQT with table index 4 → `MalformedFileException` containing `DQT`; DQT 16-bit precision in an 8-bit frame accepted (libjpeg accepts it); DHT with 257 values → `DHT`; DHT class 2 → `DHT`; SOF with 0 components → `SOF0`; SOF height 0 with no DNL → `UnsupportedFormatException` containing `DNL`; SOF sampling factor 5 → `SOF0`; SOS naming a component not in the frame → `SOS`; SOS with Ss/Se/Ah/Al outside the frame type's range → `SOS`; SOS referencing undefined Huffman table 2 or 3 when its scan starts → `SOS`; SOS referencing undefined table 0 or 1 → `ReadHeaders` returns, and `HuffmanDc[0]` and `HuffmanAc[0]` hold the Annex K luminance tables (the `bits` and `huffval` arrays of `jstdhuff.c`), `HuffmanDc[1]` and `HuffmanAc[1]` the chrominance ones; a segment length running past the end → the marker; SOF5 → `UnsupportedFormatException` containing `SOF5`; two components → `UnsupportedFormatException`; five components → `UnsupportedFormatException`; a stream not starting with SOI → `MalformedFileException` containing `SOI` and `at offset 0`; a file cut before its first SOS → `MalformedFileException`.
- `Checks_dimensions_before_allocation`: SOF0 1,001×1 with `MaxWidth` 1,000 → `ImageLimitExceededException`, SOF0 1×1,001 with `MaxHeight` 1,000 → `ImageLimitExceededException`, and SOF0 60,000×60,000 with default limits (3.6 billion pixels over `MaxPixels`) → `ImageLimitExceededException`; in both, `AllocationHook` (`src/Darkraise/IO/AllocationHook.cs`) records no allocation above 64 KiB during the call.
- `Cancels_per_segment`: a token cancelled by a `JpegInput` over an `IByteSource` whose `ReadAt` cancels on its second call → `OperationCanceledException` and no further `ReadAt` call.
- `Stops_at_first_sos_for_identify`: with `stopAtFirstSos` true over a counting `IByteSource`, the bytes read end at the SOS segment's end.
- `Restart_interval_and_dac`: DRI 7 → `RestartInterval` 7; DAC (class 0 table 1 value 0x21, class 1 table 0 value 5) is stored.

Fails today because `JpegMarkerReader` is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

Port `jdmarker.c`'s segment parsing (origin header, Global Constraints) into `JpegMarkerReader`: `first_marker`, `next_marker` (skipping fill `FF`s and, outside a scan, counting discarded bytes for Task 20's warning), `get_soi`, `get_sof` (every SOFn: 0,1,2,3,9,10,11 accepted; 5-7, 13-15 refused), `get_sos` with the per-frame-type range checks of `jdinput.c`'s `initial_setup` and `jdmaster.c`, `get_dht`, `get_dqt`, `get_dri`, `get_dac`, APPn and COM skipping (Task 9 adds collection). Before writing the undefined-table rule, read `jdhuff.c` `jinit_huff_decoder`, `jdphuff.c` `jinit_phuff_decoder` and `jstdhuff.c` in the archive Task 2 pins; if they do not install standard tables for slots 0 and 1, amend the test row to a refusal (and the Assumptions line) through `scripts/plan-amend`. Port `jstdhuff.c` for the fallback. `CheckImage` runs at SOF before any array sized by the image; component and table indices are validated where read. The walk checks the token once per segment. Messages: `<marker> at offset <n>: <reason>`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerReader.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegFrame.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegMarkerReaderTests.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegStreamBuilder.cs
git commit -m "feat(jpeg): read JPEG markers"
```

### Task 9: Metadata blocks and colour-space rules

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegMetadataCollector.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegColorSpaceRules.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerReader.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegMetadataTests.cs`

**Interfaces:**
- Consumes: Task 8 (`JpegMarkerReader`, `JpegHeaders`), Task 6 (`MaxMetadataBytes`).
- Produces: Contracts › Internal units: `JpegMetadata`, `JpegColorSpaceRules.Resolve`, `JfifInfo`, `AdobeInfo`.

**Items:** 1
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

`JpegMetadataTests` (unit):
- `First_exif_wins`: two APP1 `Exif\0\0` segments with bodies A and B → `Exif` equals A (without the `Exif\0\0` prefix, the TIFF bytes only, as `ImageInfo.Exif` holds them in the PNG codec).
- `Orientation_from_exif`: a little-endian and a big-endian EXIF whose IFD0 holds 0x0112 = 6 → `Orientation` 6; no EXIF → 1; a value outside 1-8 → 1.
- `Xmp_standard_only`: APP1 `http://ns.adobe.com/xap/1.0/\0` + body → `Xmp` equals body; an extended-XMP APP1 (`http://ns.adobe.com/xmp/extension/\0`) is ignored.
- `Icc_reassembled_by_sequence`: APP2 `ICC_PROFILE\0` chunks 2/2 then 1/2 → bytes of chunk 1 then chunk 2; a set missing chunk 2 → `IccProfile` null (as `jpeg_read_icc_profile`).
- `Iptc_across_app13_segments`: two APP13 `Photoshop 3.0\0` segments whose concatenation holds one `8BIM` resource 0x0404 split across them → `Iptc` equals its data; an odd-length resource's pad byte is not included.
- `Metadata_over_limit_refused`: `MaxMetadataBytes` 100 and an XMP of 101 bytes → `ImageLimitExceededException` and `AllocationHook` records no allocation of 101 bytes or more; an unknown APP5 of 1,000 bytes costs nothing and passes.
- `Colour_space_rules` (theory over `jdapimin.c` `default_decompress_parms`): 1 component → `Gray`; 3 with JFIF → `YCbCr`; 3 with Adobe transform 0 → `Rgb`; 3 with ids `R`,`G`,`B` and no markers → `Rgb`; 3 with Adobe transform 1 → `YCbCr`; 4 with Adobe transform 2 → `Ycck`; 4 with Adobe transform 0 → `Cmyk`; 4 without Adobe → `Cmyk`; a duplicate APP14 resolves as `jdmarker.c` does (the last one read).

Fails today because the collector does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

1. `JpegMetadataCollector`: the reader hands it each APP0, APP1, APP2, APP13 and APP14 segment; it charges each kept block to a running total against `MaxMetadataBytes` before copying, keeps the first EXIF and first standard XMP, gathers ICC chunks by sequence number (complete set only, assembled size charged), concatenates APP13 bodies and parses `8BIM` resources for 0x0404, reads JFIF (`jdmarker.c` `examine_app0`) and Adobe (`examine_app14`), and parses EXIF IFD0 tag 0x0112 with bounds checks (a malformed EXIF yields orientation 1, never an exception).
2. `JpegColorSpaceRules.Resolve`: a port of `default_decompress_parms`' colour-space choice (origin header).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/JpegMetadataCollector.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegColorSpaceRules.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerReader.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegMetadataTests.cs
git commit -m "feat(jpeg): collect metadata and colour space"
```

### Task 10: JpegCodec Identify and the default registry

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCodec.cs`
- Modify: `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`CreateDefault`), `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryResolutionTests.cs`, `tests/Darkraise.Tests/Imaging/Codecs/CodecArchitectureAcceptanceTests.cs`, `tests/Darkraise.Tests/Imaging/Formats/SystemCodecExportTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegIdentifyTests.cs`

**Interfaces:**
- Consumes: Task 8, Task 9.
- Produces: Contracts › Public API: `JpegCodec` (format, sniff, capabilities, `Identify`); `Decode` and `Encode` throw `NotSupportedException` until Tasks 13 and 26.

**Items:** 1
**Depends on:** Task 9
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `JpegIdentifyTests::Identify_reports_header_and_metadata` (unit): a `JpegStreamBuilder` stream with SOF0 8-bit 17×9 three components, EXIF (orientation 6), XMP, ICC in two APP2 chunks and IPTC in APP13, read through a counting `IByteSource` → `ImageInfo` with `FormatId` `jpeg`, `Width` 17, `Height` 9, `PixelFormat` `Rgb8`, `BitsPerSample` 8, `FrameCount` 1, `Orientation` 6, the four blocks byte-equal to the inputs, `Warnings` empty, and the source read no byte past the SOS segment (A7).
- `JpegIdentifyTests::Identify_formats` (theory): one component → `Gray8`/8; SOF1 12-bit three components → `Rgb16`/12; SOF3 precision 2 grayscale → `Gray8`/2; precision 16 → `Gray16`/16; four components with APP14 → `Cmyk8` with `Inverted` true, without → `Inverted` false (A15's format half).
- `JpegIdentifyTests::Sniff_and_registry` (unit): `Sniff([0xFF, 0xD8, 0xFF])` is true and `[0xFF, 0xD8, 0x00]` false; `CodecRegistry.CreateDefault()` resolves `.jpg`, `.jpeg`, `.jpe`, `.jfif` and the sniffed bytes to a `JpegCodec`.
- Existing tests that assert "no JPEG codec without system codecs" (`CodecRegistryResolutionTests`, `CodecArchitectureAcceptanceTests`' A1 case, `SystemCodecExportTests.Export_Jpeg_WithoutSystemCodecs_IsCodecUnavailable`, and any other hit of `rg -n -i "jpe?g" tests/Darkraise.Tests` asserting the absence) are changed to TIFF, which still has no portable codec.

Fails today because `JpegCodec` is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging.Codecs" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

`JpegCodec` per Contracts; `Identify` runs `JpegMarkerReader.ReadHeaders(new JpegInput(source), limits, stopAtFirstSos: true, ct)` and maps the frame and colour space to `PixelFormat` (Decision 10 and 11; `Inverted` from APP14). `CreateDefault()` adds `new JpegCodec()` at `CodecPriority.Default`; its XML doc no longer says JPEG is Windows-only.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/JpegCodec.cs src/Darkraise/Imaging/Codecs/CodecRegistry.cs tests/Darkraise.Tests/Imaging/Codecs tests/Darkraise.Tests/Imaging/Formats/SystemCodecExportTests.cs
git commit -m "feat(jpeg): identify JPEG files"
```

### Task 11: Sequential Huffman scan decoder

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanDecoder.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegHuffmanDerivedTable.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecodeState.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegStreamBuilder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/HuffmanScanDecoderTests.cs`

**Interfaces:**
- Consumes: Task 8 (`JpegScan`, `JpegHeaders`, `JpegStreamBuilder`).
- Produces: Contracts › Internal units: `HuffmanScanDecoder.DecodeScan` (sequential), `JpegDecodeState`, `JpegWarnings` (records codes; Task 20 fills the recoveries), `JpegTestHooks`; `JpegStreamBuilder` gains `HuffmanBlocks(JpegHuffmanSpec dc, JpegHuffmanSpec ac, params short[][] zigzagBlocks)` (sequential entropy data, restart markers by `restartEvery`), `ProgressiveScan(...)` (DC/AC first and refine bit patterns, EOB runs) and `LosslessDifferences(...)`, each writing the entropy bytes with `MsbBitWriter` and byte stuffing; Tasks 14, 15, 17 and 20 use them.

**Items:** 1
**Depends on:** Task 8
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

`HuffmanScanDecoderTests` (unit), with the standard tables of ITU T.81 Annex K and streams the builder encodes with `MsbBitWriter`:
- `Decodes_dc_and_ac`: one 8×8 grayscale block with DC difference 5 and AC coefficients at zigzag 1 = -3 and 63 = 1 → coefficient array (natural order) with `[0] = 5`, `[1] = -3`, `[63] = 1`, the rest 0.
- `Dc_prediction_across_blocks`: three blocks with DC differences 5, -2, 0 → DCs 5, 3, 3.
- `Restart_resets_prediction`: restart interval 1 with `FF D0` between two blocks with differences 5 and 5 → DCs 5, 5.
- `Long_codes_take_the_slow_path`: a custom DHT with a 16-bit code for symbol 0x01 → decoded the same as libjpeg's `jpeg_huff_decode` (value 1).
- `Unassigned_code_yields_zero`: a 16-bit all-ones code with no symbol → the coefficient is 0 and decoding continues with the next bits, as `jpeg_huff_decode` returns 0 after its warning (the warning itself is Task 20's).
- `Byte_stuffing`: an entropy byte `FF 00` decodes as `FF`.
- `Cancels_per_mcu_row` (A9 sequential): a 16×64 grayscale stream (8 MCU rows) with `JpegTestHooks.OnMcuRow` cancelling the token on its first `"sequential"` call → `OperationCanceledException`, and the hook records exactly one call.

Fails today because the decoder is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

Port `jdhuff.c`: `jpeg_make_d_derived_tbl` (lookahead table, `maxcode`, `valoffset`, bad-table checks as `MalformedFileException` naming `DHT`), `jpeg_huff_decode`'s slow path, `decode_mcu` for sequential DCT with `HUFF_EXTEND`, over `MsbBitReader` in `ByteStuffing.Jpeg` mode. `HuffmanDecodeTable` (`src/Darkraise/IO/Compression/HuffmanDecodeTable.cs`) is not used. Restart processing reads the expected `RSTn` (resync is Task 20's) and resets predictions and the bit reader. The token is checked once per MCU row; `JpegTestHooks.OnMcuRow?.Invoke("sequential")` per MCU row.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanDecoder.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegHuffmanDerivedTable.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegDecodeState.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegStreamBuilder.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/HuffmanScanDecoderTests.cs
git commit -m "feat(jpeg): decode sequential Huffman scans"
```

### Task 12: Output stage at full scale

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCoefficientStore.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegScalePlan.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegOutputStageTests.cs`

**Interfaces:**
- Consumes: Task 8 (`JpegFrame`), Task 9 (`JpegColorSpace`).
- Produces: Contracts › Internal units: `JpegCoefficientStore` (single-MCU-row mode), `JpegOutputStage` (constructor, `EmitMcuRow`, `EmitSampleRows`), `JpegScalePlan` (full scale only; Task 19 adds the reduced sizes).

**Items:** 1
**Depends on:** Task 9
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`JpegOutputStageTests` (unit), each against values computed in the test from M1's kernels called directly (the oracle is the kernel composition `jdmainct.c`/`jdsample.c`/`jdcolor.c` specify, written out in the test):
- `Gray_dc_block`: one grayscale 8×8 block with dequantized DC 80 (quant 1, coefficient 80) → every pixel 138 (`128 + 80/8`), delivered as one band of 8 rows of `Gray8`.
- `Ycc_444_to_rgb`: three 1×1-sampled components with DCs giving Y 128, Cb 128, Cr 200 → each pixel equals `JpegColor.YCbCrToRgb` of (128, 128, 200).
- `H2v2_fancy_uses_context_rows`: a 32×32 4:2:0 image whose chroma varies by row → rows 15 and 16 equal `JpegResample.UpsampleH2V2Fancy` applied with the neighbouring chroma rows (the context-row arrangement of `jdmainct.c`), not with the edge row duplicated.
- `Odd_size_cropped`: a 17×9 4:2:0 image → the sink receives exactly 9 rows of 17 pixels.
- `Bands_of_one_mcu_row`: a 16×32 4:2:0 image → the sink's `WriteRows` calls cover rows 0-15 and 16-31.
- `Cancels_in_output_pass` (A9 output): a sink that cancels the token inside its first `WriteRows` → `OperationCanceledException` before a second `WriteRows` call.

Fails today because the stage is not defined.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

Port `jdmainct.c` (context rows for fancy vertical upsampling), `jdsample.c` (choice of H2V1/H1V2/H2V2 fancy, or box upsampling for other ratios, as `jinit_upsampler` chooses) and `jdcolor.c`'s dispatch onto M1's `JpegIdct.Islow8x8`, `JpegResample` and `JpegColor`; `JpegCoefficientStore` single-MCU-row mode holds one MCU row of blocks per component (`jdcoefct.c` single-pass). Output format per Decision 10/11; rows go to the sink in bands of one MCU row, cropped to the image size; `JpegTestHooks.OnMcuRow?.Invoke("output")` and a token check per band.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegCoefficientStore.cs src/Darkraise/Imaging/Codecs/Jpeg/JpegScalePlan.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegOutputStageTests.cs
git commit -m "feat(jpeg): add the decode output stage"
```

### Task 13: Baseline decode end to end and the commit corpus

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`
- Create: `tests/assets/verification/conformance/jpeg/source.json`
- Create: `tests/assets/verification/conformance/jpeg/{manifest.json,cases/**,references/**}` (generated)
- Create: `tests/assets/verification/conformance/jpeg-full/manifest.json` (generated)
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCodec.cs` (`Decode`), `tests/assets/verification/register.json`, `tests/assets/verification/tolerances.json`, `.gitignore`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegDecodeTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/ConformanceTests.cs` (existing theory, now with `jpeg` rows)

**Interfaces:**
- Consumes: Tasks 3, 4, 7, 10, 11, 12.
- Produces: Contracts › Internal units: `JpegDecoder.Decode` (single-scan sequential path); Contracts › Tools: register assets `conformance.jpeg` and `conformance.jpeg-full`, tolerance row `conformance/jpeg`.

**Items:** 1
**Depends on:** Task 12
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegDecodeTests.cs::Decode_checks_input_and_output_size` (unit): an input longer than `MaxInputBytes` (limit set to 100, input 101 bytes) → `ImageLimitExceededException` before the array copy; a 64×64 three-component SOF0 with `MaxDecompressedBytes` 12,287 → `ImageLimitExceededException` at SOF (64 × 64 × 3 = 12,288), with `AllocationHook` recording no allocation of 12,288 bytes or more during the call.
- `JpegDecodeTests::Format_choosing_sink_offered_native_only` (unit): a sink implementing `IFormatChoosingSink` is offered exactly [`Rgb8`] for an 8-bit three-component file and [`Gray8`] for a grayscale one.
- `JpegDecodeTests::Parallel_decodes_match_serial` (unit, A19): one `JpegCodec` decoding 8 different baseline files of `conformance/jpeg/cases` on 8 threads (`Parallel.ForEach` behind a `Barrier`) returns pixels equal to the serial decodes; skipped when LFS is not fetched.
- The conformance theory `ConformanceTests` gains the `jpeg` rows once the corpus is committed: every baseline sequential row (Huffman, 8-bit, every sampling, grayscale, Adobe RGB, restart intervals, metadata variants) of `conformance/jpeg` passes at zero tolerance; rows of modes built later carry `pending` marks naming `docs/dforge/registers/2026-12-01-jpeg-codec.md#1`. Fails today because `JpegCodec.Decode` throws `NotSupportedException`.

- [ ] **Step 2: Generate the corpora on the pool**

Write `conformance/jpeg/source.json` (`set` `commit`, `byteCap` 2097152, the library and `generator` sources with the three source images' URLs, hashes and licences), and add the same `generator` source to `jpeg-full/source.json` (its `set` `full` makes the generator write the whole matrix, the pairs, every lossless precision and the derived copies there). Add register assets `conformance.jpeg` and `conformance.jpeg-full` and the tolerance row `conformance/jpeg` (depth 16, zero) as Contracts states; add `tests/assets/verification/conformance/jpeg-full/cases/` and `.../references/` to `.gitignore`. Commit, push (`ALLOW_PUSH=1 git push`), run `timeout 3600 tools/ci-dispatch.sh --expect-step "Generate twice" references=jpeg` and the same for `references=jpeg-full`; download both artifacts; copy `conformance-jpeg` into `conformance/jpeg/` (LFS: `git lfs ls-files` lists every case and reference) and only `manifest.json` of `conformance-jpeg-full` into `conformance/jpeg-full/`; copy the `jpeg-full` cases and references into the git-ignored checkout paths for local runs.

- [ ] **Step 3: Implement**

`JpegCodec.Decode` reads the source into one array (length checked against `MaxInputBytes` and `Array.MaxLength` first), refuses `Region` + `TargetSize`, and calls `JpegDecoder.Decode`: headers, `CheckImage`, the decoded-bytes check against `MaxDecompressedBytes` (decoded width × height × channels × sample bytes), then for a single-scan sequential Huffman file one MCU row at a time into the output stage; other modes throw `UnsupportedFormatException` naming the SOF marker until their task. Returns `Identify`'s `ImageInfo` plus `Warnings`. Header size is the stored size.

- [ ] **Step 4: Run the riskiest-assumption check**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` with `DARKRAISE_CONFORMANCE_GATES` unset (under the memory cap), the `jpeg-full` files materialized locally.
Expected: PASS: every baseline row of both directories, the generated `full` rows, the testimages and the image-rs baseline files included, equals the reference. Mark each failing row of a later mode `pending`; a failing baseline row is a defect to fix in this task, never a mark. Record the counts (rows passed, rows pending by mode) in the ledger and as a `scripts/auto-run ruling add` line: the decode half of the riskiest assumption holds.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegDecodeTests.cs tests/assets/verification/conformance/jpeg tests/assets/verification/conformance/jpeg-full/manifest.json tests/assets/verification/register.json tests/assets/verification/tolerances.json .gitignore
git commit -m "feat(jpeg): decode baseline JPEG"
```

### Task 14: Progressive Huffman decoding and the coefficient store

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanDecoder.Progressive.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCoefficientStore.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, `tests/assets/verification/conformance/jpeg/manifest.json` and `jpeg-full/manifest.json` (pending marks removed for progressive Huffman and multi-scan sequential rows)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ProgressiveDecodeTests.cs`

**Interfaces:**
- Consumes: Task 11, Task 13.
- Produces: `JpegCoefficientStore` whole-image mode; the multi-scan path of `JpegDecoder` (Tasks 15-20 extend it); `MaxBlockVisitsPerBlock`.

**Items:** 1
**Depends on:** Task 13
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

`ProgressiveDecodeTests` (unit, hand-built streams):
- `Dc_first_and_refine`: a DC-first scan (Al 1) giving DC 6 then a DC-refine scan adding bit 1 → DC 7.
- `Ac_first_with_eob_run`: an AC-first scan (Ss 1, Se 63, Al 0) whose first block has coefficient 1 = 4 then EOB, then an EOB run of 2 over the next two blocks → blocks 2 and 3 have no AC coefficients.
- `Ac_refine_corrects_nonzero_history`: an AC-refine scan (Ah 1, Al 0) over a block holding coefficient 2 = 2 from the first scan adds the correction bit and one new coefficient ±1 at zigzag 5, as `jdphuff.c` `decode_mcu_AC_refine` does.
- `Coefficient_store_checked_first`: a progressive SOF2 4096×4096 three-component (1×1 sampling) frame with `MaxDecompressedBytes` 60,000,000 → `ImageLimitExceededException` whose message names the coefficient store (decoded bytes 50,331,648 pass the SOF check; store = 3 × 512 × 512 × 128 bytes = 100,663,296 does not), and `AllocationHook` records no allocation above 1 MiB.
- `Too_many_scans`: `MaxScans` 3 and a file with 4 SOS → `ImageLimitExceededException` at the fourth SOS.
- `Visit_budget`: a 16×16 grayscale progressive file with a DC-first scan plus 63 one-EOB-run AC-first scans (64 visits per block in all) decodes; the same with 64 AC scans (65 visits per block) → `ImageLimitExceededException` naming the visit budget, raised at the SOS of the 65th scan. Both run with `MaxScans` at its default.
- `Cancels_per_mcu_row` (A9 progressive): a progressive 16×64 grayscale file with `JpegTestHooks.OnMcuRow` cancelling on its first `"progressive"` call → `OperationCanceledException`, and the hook records exactly one call.

Fails today because progressive files are refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL (`UnsupportedFormatException` for SOF2).

- [ ] **Step 3: Implement**

Port `jdphuff.c` (`decode_mcu_DC_first`, `decode_mcu_AC_first`, `decode_mcu_DC_refine`, `decode_mcu_AC_refine`, EOB runs, `process_restart`), with the `jdhuff.c` derived table of Task 11. `JpegCoefficientStore` whole-image mode allocates after checking its byte size (blocks per component × 64 × 2, summed) against `MaxDecompressedBytes`. `JpegDecoder`: a multi-scan file (progressive, or sequential with more than one scan) decodes every scan into the store, checks `MaxScans` at each SOS and charges each scan's block count to the budget `MaxBlockVisitsPerBlock` × frame blocks before the scan, then runs one output pass. Remove the `pending` marks of the rows this task makes pass; a row of this mode that still fails is fixed here.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; progressive Huffman rows without smoothing-sensitive incomplete scans pass (rows that need block smoothing stay pending for Task 15).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ProgressiveDecodeTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): decode progressive Huffman scans"
```

### Task 15: Block smoothing

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCoefficientStore.cs`, the two decode manifests (pending marks)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/BlockSmoothingTests.cs`

**Interfaces:**
- Consumes: Task 14 (whole-image store, scan progression state).
- Produces: none

**Items:** 1
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `BlockSmoothingTests::Smooths_when_ac_incomplete` (unit): a 24×24 grayscale progressive file with only a DC-first scan (Al 0) and DCs forming a horizontal ramp, quant table with Q01 = Q10 = 16 → the AC coefficients 1, 8, 16, 9, 2 (`jdcoefct.c`'s `decompress_smooth_data` estimates) of the centre block equal the values computed in the test by that function's formulas written out (`Q00`, `Q01`, ... `pred` with `Al` clamping).
- `BlockSmoothingTests::No_smoothing_when_complete` (unit): the same image with every AC coefficient sent → coefficients unchanged.

Fails today because smoothing is not implemented.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~BlockSmoothingTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL in `Smooths_when_ac_incomplete`.

- [ ] **Step 3: Implement**

Port `jdcoefct.c`'s `smoothing_ok` and `decompress_smooth_data` (3.1.4.1's 5×5 neighbourhood version with `coef_bits_latch`), applied in the output pass when the decode is progressive and some coefficient's bits are incomplete, exactly as libjpeg-turbo decides. Remove the pending marks of the rows it fixes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; every progressive Huffman row passes, the truncated progressive ones excepted (Task 20).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg/JpegCoefficientStore.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/BlockSmoothingTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): smooth incomplete progressive blocks"
```

### Task 16: Arithmetic decoding

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/ArithmeticScanDecoder.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, the two decode manifests (pending marks)
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ArithmeticDecodeTests.cs`

**Interfaces:**
- Consumes: Task 14 (store, multi-scan path), `QmDecoder`.
- Produces: `ArithmeticScanDecoder.DecodeScan`.

**Items:** 1
**Depends on:** Task 14
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

`ArithmeticDecodeTests` (unit), on commit-corpus cases (read through `VerificationAssets.Path`, skipped when LFS is not fetched); there is no managed QM encoder to build streams with:
- `Cancels_per_mcu_row` (A9 arithmetic): case `synthetic-arith-seq-rst1` with `JpegTestHooks.OnMcuRow` cancelling the token on its first `"arithmetic"` call → `OperationCanceledException`, and the hook records exactly one call.
- The `ConformanceTests` rows of every arithmetic case lose their pending marks and pass at zero tolerance; `synthetic-arith-seq-rst1` covers the statistics reset at each restart and `synthetic-arith-dac` the DAC conditioning, so a decoder that skips either fails its row.

Fails today because SOF9 and SOF10 are refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ArithmeticDecodeTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

Port `jdarith.c` (sequential `decode_mcu`, progressive DC/AC first and refine, `process_restart`, statistics areas sized per DAC) over `QmDecoder` (`src/Darkraise/IO/Compression/QmDecoder.cs`); `JpegTestHooks.OnMcuRow?.Invoke("arithmetic")` and a token check per MCU row. Remove the pending marks of the rows it fixes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; every arithmetic row passes except the corrupted and truncated ones (Task 20).

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ArithmeticDecodeTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): decode arithmetic-coded scans"
```

### Task 17: Lossless decoding

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/LosslessScanDecoder.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs` (sample rows without IDCT), the two decode manifests
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/LosslessDecodeTests.cs`

**Interfaces:**
- Consumes: Task 11 (Huffman tables), Task 16 (arithmetic statistics), Task 12 (output stage).
- Produces: `LosslessScanDecoder.DecodeScan`.

**Items:** 1
**Depends on:** Task 16
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7

- [ ] **Step 1: Write the failing test**

`LosslessDecodeTests` (unit):
- `Predictors` (theory, predictors 1-7): a 3×3 grayscale 8-bit SOF3 stream with point transform 0 whose differences are all 1 → each sample equals the predictor's formula (`jdlossls.c`: Ra, Rb, Rc, Ra+Rb−Rc, Ra+((Rb−Rc)>>1), Rb+((Ra−Rc)>>1), (Ra+Rb)>>1) applied in the test, with the first row and column rules (`2^(P−Pt−1)` start, predictor 1 on row 0, predictor 2 on column 0).
- `Point_transform`: Pt 2 → samples shifted left by 2.
- `Precision_widening` (theory): precision 2 → `Gray8` values replicated (sample 1 → 0x55), precision 12 → `Gray16` bit-replicated (0xABC → 0xABCA), precision 16 → unchanged (A16).
- `Refuses_converted_high_precision`: a three-component 16-bit SOF3 with JFIF (YCbCr) → `UnsupportedFormatException` naming `SOF3`; a 16-bit RGB one (Adobe transform 0) decodes.
- `Ignores_TargetSize`: `TargetSize` (1, 1) on a 16×16 lossless file → header size 16×16 (A4).
- `Cancels_per_mcu_row` (A9 lossless): a 16×64 grayscale 8-bit SOF3 builder stream (predictor 1) with `JpegTestHooks.OnMcuRow` cancelling the token on its first `"lossless"` call → `OperationCanceledException`, and the hook records exactly one call.

Fails today because SOF3 and SOF11 are refused.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~LosslessDecodeTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

Port `jdlossls.c` (predictors, undifferencing, point transform scaling) and `jddiffct.c` (difference buffers per MCU row, restart handling), with Huffman (`jdlhuff.c`) and arithmetic (`jdarith.c` lossless parts) difference decoding. The output stage takes sample rows directly (no IDCT), up-samples and colour-converts as `jdmaster.c` allows for lossless, and widens per Decision 10. A lossless file ignores `TargetSize`. The token is checked and `JpegTestHooks.OnMcuRow?.Invoke("lossless")` called once per MCU row. Remove the pending marks of the rows it fixes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; every lossless row passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/LosslessDecodeTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): decode lossless JPEG"
```

### Task 18: Twelve-bit, CMYK and YCCK output

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, the two decode manifests
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/SampleFormatTests.cs`

**Interfaces:**
- Consumes: Task 12 (output stage), Task 14 (multi-scan path).
- Produces: none

**Items:** 1
**Depends on:** Task 17
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

`SampleFormatTests` (unit):
- `Twelve_bit_widened`: a 12-bit grayscale SOF1 block with DC giving sample 0x800 → `Gray16` value 0x8008 and `BitsPerSample` 12 (A16).
- `Cmyk_with_app14_inverted`: a four-component file with APP14 transform 0 and stored samples (10, 20, 30, 40) → `Cmyk8` with `Inverted` true and samples (10, 20, 30, 40) (A15).
- `Cmyk_without_app14`: the same without APP14 → `Inverted` false, same samples.
- `Ycck_converted`: APP14 transform 2 → samples equal `JpegColor.YcckToCmyk` of the decoded YCCK values (computed in the test).
- `Twelve_bit_cmyk_is_cmyk16`: a 12-bit four-component file → `Cmyk16`.

Fails today because 12-bit and four-component output are refused or wrong.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~SampleFormatTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

The output stage's 12-bit path (`JpegIdct.Islow8x8Bits12`, 16-bit upsampling and colour kernels) and the four-component path (`Cmyk8`/`Cmyk16`, YCCK through `JpegColor.YcckToCmyk`, `Inverted` from APP14); Decision 10 widening. Remove the pending marks of the rows it fixes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; every 12-bit, CMYK and YCCK row passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/SampleFormatTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): decode 12-bit, CMYK and YCCK"
```

### Task 19: Scaled decode

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegOutputStage.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegScalePlan.cs` (the denominator chosen from `TargetSize` and each component's reduced IDCT size), `src/Darkraise/Imaging/Codecs/Jpeg/JpegCodec.cs`, the two decode manifests
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ScaledDecodeTests.cs`

**Interfaces:**
- Consumes: Task 5 (`TargetSize`), Task 12, Task 18.
- Produces: none

**Items:** 1
**Depends on:** Task 18
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

`ScaledDecodeTests` (unit, on a 100×60 4:2:0 baseline stream):
- `Picks_largest_denominator` (theory): `TargetSize` (13, 8) → header 13×8 (d 8); (14, 8) → 25×15 (d 4); (50, 30) → 50×30 (d 2); (51, 30) → 100×60 (d 1); `null` → 100×60; and the returned `ImageInfo` reports 100×60 in every case (A3, A4).
- `Region_and_TargetSize_throw`: `JpegCodec.Decode` with both → `ArgumentException` (A4).
- `Chroma_idct_size_follows_jdmaster`: at d 2, the 4:2:0 file's chroma components use the 8×8 IDCT and no upsampling (observed through an internal `JpegOutputStage` plan property `ComponentIdctSizes` = [4, 8, 8] and `Upsampling` = none for chroma).
- The conformance rows with a `decode.scale` object pass (A3's pixel clause).

Fails today because `TargetSize` is ignored by the JPEG decoder.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ScaledDecodeTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

`JpegDecoder` chooses `d` per spec §2.2 for DCT files; `jdmaster.c`'s `jpeg_core_output_dimensions` and the per-component `DCT_scaled_size` doubling rule (fancy upsampling, factors divide, size fits in 8) choose each component's IDCT size from {1, 2, 4, 8}; the output stage calls `Islow4x4`, `Islow2x2`, `Islow1x1` (and `Bits12` forms) and the upsampler chosen for the scaled ratios. Header `Size` and `Extent` are the scaled size. Remove the pending marks of the scaled rows.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/ScaledDecodeTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): decode at reduced scales"
```

### Task 20: Truncation and corrupt-data recovery

**Files:**
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanDecoder.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanDecoder.Progressive.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/ArithmeticScanDecoder.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerReader.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegDecoder.cs`, the two decode manifests
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/RecoveryTests.cs`

**Interfaces:**
- Consumes: Tasks 11, 14, 16, 17 (every scan decoder), Task 6 (`DecodeWarning`).
- Produces: Contracts › Public API: the two warning codes in `ImageInfo.Warnings`.

**Items:** 1
**Depends on:** Task 19
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 3 = 8

- [ ] **Step 1: Write the failing test**

`RecoveryTests` (unit, hand-built streams plus the corpus rows):
- `Truncated_entropy_data`: a 16×32 baseline grayscale stream cut halfway through its entropy data → all 32 rows delivered, `Warnings` equals exactly [`jpeg.truncated`] (A5).
- `Truncated_progressive`: a progressive stream cut inside its third scan → all rows delivered, [`jpeg.truncated`].
- `Cut_in_or_before_first_sos_header`: cut 3 bytes into the SOS header, and before it → `MalformedFileException` (A5).
- `Cut_right_after_sos_header`: decodes with [`jpeg.truncated`].
- `Corrupt_kinds` (theory): a restart marker `D0` replaced by `D3`; bytes `00 11 22` before a marker; a flipped bit in Huffman data; a flipped bit in arithmetic data → decodes, `Warnings` equals exactly [`jpeg.corrupt-data`] (one entry even when several recoveries happen) (A6).
- `Remaining_mcus_skipped_after_end`: after `insufficient_data`, the remaining MCUs of the restart interval are not decoded from zero bits (their coefficients are zero, as `jdhuff.c` leaves them).
- The corpus's truncated and corrupted rows of both directories pass.

Fails today because the decoder throws on these inputs or adds no warning.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~RecoveryTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

Port the recovery paths: `jdhuff.c` `insufficient_data` and `jpeg_fill_bit_buffer`'s virtual EOI (zero fill, the rest of the restart interval skipped), `jdmarker.c` `next_marker` (discarded bytes → `jpeg.corrupt-data`), `read_restart_marker` and `jpeg_resync_to_restart` (the four actions by marker distance), `jpeg_huff_decode`'s bad-code warning, `jdarith.c`'s invalid code handling and the progressive "bogus progression" and non-sequential restart warnings; each sets its code in `JpegWarnings`, which yields each code at most once. A premature end anywhere after the first SOS header adds `jpeg.truncated`; recoveries after the virtual EOI add nothing. Remove the pending marks of the rows it fixes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~ConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Codecs/Jpeg/RecoveryTests.cs tests/assets/verification/conformance/jpeg/manifest.json tests/assets/verification/conformance/jpeg-full/manifest.json
git commit -m "feat(jpeg): recover truncated and corrupt data"
```

### Task 21: Decode warnings reach the user

**Files:**
- Modify: `src/Darkraise/Imaging/ImportWarning.cs`, `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`, `src/Darkraise/Imaging/Formats/PlacedSourceLoader.cs`, `src/Darkraise/Imaging/Codecs/CodecRegistry.cs` (`DecodeToBuffer` XML doc)
- Test: `tests/Darkraise.Tests/Imaging/Formats/DocumentOpenWarningTests.cs`

**Interfaces:**
- Consumes: Task 20 (warnings), Contracts › `ImportWarningKind.RecoveredCorruptData`.
- Produces: Contracts › `ImportWarningKind.RecoveredCorruptData`.

**Items:** 1
**Depends on:** Task 20
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `DocumentOpenWarningTests::Truncated_jpeg_opens_with_warning` (integration, A27): opening a truncated JPEG (a commit-corpus `-trunc-50` case copied to a temp file; skipped when LFS is not fetched) through `DocumentManager` succeeds and `OpenResult.Warnings` holds exactly one warning of kind `RecoveredCorruptData` whose text contains `jpeg.truncated`.
- `DocumentOpenWarningTests::Placed_source_carries_warning` (integration): placing the same file through `PlacedSourceLoader` yields the same warning.

Fails today because the kind does not exist and warnings are dropped.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~DocumentOpenWarningTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

Add the enum member (XML doc), map each `DecodeWarning` of the decode's `ImageInfo` to `ImportWarning(RecoveredCorruptData, "<code>: <message>")` at the two decode call sites (they must call `Decode`, not `DecodeToBuffer`, to see the warnings), and state in `DecodeToBuffer`'s XML doc that it drops warnings and a caller that needs them uses `Decode`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging.Formats" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/ImportWarning.cs src/Darkraise/Imaging/Formats/DocumentManager.Open.cs src/Darkraise/Imaging/Formats/PlacedSourceLoader.cs src/Darkraise/Imaging/Codecs/CodecRegistry.cs tests/Darkraise.Tests/Imaging/Formats/DocumentOpenWarningTests.cs
git commit -m "feat(imaging): report recovered decode warnings"
```

### Task 22: Regenerating jpeg-full in CI

**Files:**
- Modify: `tools/conformance/generate.py` (`--materialize`), `.github/workflows/portable-tests.yml` (a step `Generate the nightly corpora` before `Test`, when `inputs.corpus`)
- Test: `tools/tests/test_conformance_generate.py`
- Test: `tools/tests/test_workflows.py`

**Interfaces:**
- Consumes: Task 1 (recipe), Task 4 (`generated` storage), Task 13 (`jpeg-full/manifest.json`).
- Produces: Contracts › Tools: `generate.py <format> --materialize <dir>`.

**Items:** 1
**Depends on:** Task 13
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_conformance_generate.py::MaterializeTests::test_copies_from_cache` (unit): a cache directory keyed by the manifest's SHA-256 already holding matching files → `--materialize <dir>` copies them into `<dir>/cases` and `<dir>/references`, runs no tool, exits 0.
- `...::MaterializeTests::test_hash_mismatch_stops` (unit, A31): a cached reference whose bytes differ from the manifest's `referenceSha256` → exit 1 with `::error::references/<id>.pam has sha256 <x>, the manifest says <y>` and nothing copied.
- `...::MaterializeTests::test_generates_when_absent` (unit): an empty cache and a fake reference tool → generates into the cache, then copies.
- `tools/tests/test_workflows.py::...::test_corpus_generation_step` (unit): `portable-tests.yml`'s Linux job has a step `Generate the nightly corpora` before `Test`, conditioned on `inputs.corpus`, running `generate.py jpeg-full --materialize tests/assets/verification/conformance/jpeg-full`; the Windows and publish jobs have no such step.

Fails today because `--materialize` and the step do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate tools.tests.test_workflows -v`
Expected: FAIL in the new tests.

- [ ] **Step 3: Implement**

`--materialize` as Contracts states, generating with the format's recipe when the cache entry is absent (into a temporary directory renamed into place), checking every file against the manifest's `sha256` and `referenceSha256`, then copying. The workflow step runs it for every register asset of storage `generated`, listing them with a one-line `python3 -c` over `tests/assets/verification/register.json` that prints each such asset's directory name (`pathGlob` without `conformance/` and `/**`); `lfs-include.py` is unchanged.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest discover -s tools/tests -p 'test_*.py'`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/generate.py .github/workflows/portable-tests.yml tools/tests/test_conformance_generate.py tools/tests/test_workflows.py
git commit -m "ci(conformance): regenerate the nightly JPEG corpus"
```

### Task 23: Gate 3 mapping and corpus documentation

**Files:**
- Modify: `tools/gates/conformance_pending.py`, `docs/dforge/gates.md` (gate 3 "Why"), `tests/assets/verification/conformance/README.md`
- Test: `tools/tests/test_conformance_pending.py`

**Interfaces:**
- Consumes: Task 13 (the `jpeg` and `jpeg-full` directories).
- Produces: none

**Items:** 1
**Depends on:** Task 22
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: Extend the test `tools/tests/test_conformance_pending.py`**

- `...::test_hyphenated_directory_maps_to_prefix` (unit): directories `jpeg`, `jpeg-full` and codec folder `Jpeg` → a change under `src/Darkraise/Imaging/Codecs/Jpeg/` touches both directories; a `pending` row in `jpeg-full` fails the gate.
- `...::test_own_folder_wins` (unit): directories `jpeg` and `jpeg-xl`, folders `Jpeg` and `JpegXl` → a change under `Codecs/Jpeg/` touches only `jpeg`.
- `...::test_unmapped_hyphenated_exits_2` (unit): directory `foo-bar` with no `Foo` or `FooBar` folder → exit 2.
- `...::test_encode_directory_ignored` (unit): `jpeg-encode` with `encode.json` and no `manifest.json` → not read.

Fails today because hyphenated directories exit 2.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 300 python3 -m unittest tools.tests.test_conformance_pending -v`
Expected: FAIL in the first two.

- [ ] **Step 3: Implement**

The mapping of spec §6 (own name first, else the part before the first hyphen; folder names compared case-insensitively after removing hyphens) used by `touched()`. Rewrite gate 3's "Why" in `gates.md` to state the mapping (no longer "to be extended"). In the conformance README: several assets and directories per format (`<format>-<suffix>`), the `generated` storage and `--materialize`, the `decode` object and `referenceSha256`, the `CMYK` tuple type, the JPEG `source.json` list form, and the encode layout (`encode.json`). Then run `python3 tools/gates/conformance_pending.py` and expect `conformance pending: none` (every pending mark removed by Tasks 14-20; a remaining one is fixed now).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 300 python3 -m unittest tools.tests.test_conformance_pending -v && python3 tools/gates/conformance_pending.py`
Expected: PASS and `conformance pending: none`.

- [ ] **Step 5: Commit**

```bash
git add tools/gates/conformance_pending.py tools/tests/test_conformance_pending.py tests/assets/verification/conformance/README.md
git add -f docs/dforge/gates.md
git commit -m "feat(gates): map hyphenated conformance folders"
```

### Task 24: Encode reference tool and encode.json

**Files:**
- Create: `tools/conformance/jpeg_encode_reference.c`
- Modify: `tools/conformance/generate.py`
- Test: `tools/tests/test_conformance_generate.py`

**Interfaces:**
- Consumes: Task 1 (recipe).
- Produces: Contracts › Tools: `jpeg_encode_reference`'s command line, `encode.json` writing, loading and verification.

**Items:** 2
**Depends on:** Task 1
**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_conformance_generate.py`**

- `...::EncodeTests::test_writes_encode_json` (unit): with a fake encode tool that writes `b"\xff\xd8" + args` as the output and a source list of two 8-bit PAM sources, `generate.py jpeg-encode <out>` writes `encode.json` with `schemaVersion` 1, the `reference` block, `sources` with `file` and `sha256`, and cases sorted by `id`, each with `source`, `quality`, `subsampling` (absent for a grayscale source), `mode`, `metadata` when set, `orientation`, `expected` (`references/<id>.jpg`) and `sha256` of the expected file; fails today because `jpeg-encode` is unknown.
- `...::EncodeTests::test_verify_strict_on_every_case_field` (unit): two generations differing in one case's `quality` → `--verify` prints `differs: <id>/quality`, exit 1.
- `...::EncodeTests::test_case_matrix` (unit): the case list covers sizes 1×1, 7×3, 17×9, 33×65 and the photograph × qualities 1, 25, 50, 75, 90, 95, 100 × {4:4:4, 4:2:2, 4:2:0, grayscale} × {baseline, optimized, progressive}, plus the metadata cases (each of EXIF, XMP, ICC over 65,519 bytes, IPTC, and all four together, with EXIF orientation equal to the case's `orientation`); fails today.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: FAIL in `EncodeTests`.

- [ ] **Step 3: Implement**

`jpeg_encode_reference.c`: read an 8-bit PAM (`GRAYSCALE` or `RGB`), `jpeg_set_defaults`, `jpeg_set_quality(q, TRUE)`, sampling factors for the subsampling, `optimize_coding` for `optimized`, `jpeg_simple_progression` for `progressive`; write the metadata markers in the order EXIF, XMP, ICC (`jpeg_write_icc_profile`), IPTC (APP13 as spec §5 lays it out) after `jpeg_start_compress`. `generate.py`: the `encode` kind writes, loads and verifies `encode.json` (every case field strict; the file comparison of `cases/` and `references/` unchanged), the encode `byteCap` check, and the case matrix above from the `generator` source images (the photograph at most 256×256).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools.tests.test_conformance_generate -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tools/conformance/jpeg_encode_reference.c tools/conformance/generate.py tools/tests/test_conformance_generate.py
git commit -m "feat(conformance): add the JPEG encode reference"
```

### Task 25: Encode corpus and its loader

**Files:**
- Create: `tests/assets/verification/conformance/jpeg-encode/{source.json,encode.json,cases/**,references/**}` (generated)
- Create: `tests/Darkraise.Imaging.Testing/EncodeConformanceManifest.cs`
- Modify: `.github/workflows/ci.yml` (job `references`: the three `manifest.json` tests), `tools/tests/test_conformance_attributes.py`, `tests/assets/verification/register.json`, `tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceManifestTests.cs`

**Interfaces:**
- Consumes: Task 24, Task 7 (`PamFile` 8-bit types).
- Produces: `EncodeConformanceManifest.Load(string directory)` returning the cases; register asset `conformance.jpeg-encode`.

**Items:** 2
**Depends on:** Task 24
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `EncodeConformanceManifestTests::Manifest_is_consistent` (unit, `Category=Conformance`): `encode.json` of `conformance/jpeg-encode` loads; ids are unique and sorted; every `source`, `expected` and metadata file is present (or an LFS pointer when not fetched); no unnamed file in `cases/` or `references/`; the register asset `conformance.jpeg-encode` exists with gate `commit`; fails today because neither the corpus nor the loader exists.
- `tools/tests/test_workflows.py::...::test_references_job_accepts_encode_json` (unit): the references job's `Committed corpus`, `Generate twice` (carry) and `Verify against the committed corpus` steps test for `manifest.json` or `encode.json`.
- `tools/tests/test_conformance_attributes.py` globs `*/encode.json` beside `*/manifest.json` (Extend: its existing test covers the encode directory's files).

- [ ] **Step 2: Generate the encode corpus on the pool**

Write `jpeg-encode/source.json` (`set` `encode`, `byteCap` 4194304, the library and generator sources), the register asset (storage `lfs`, gate `commit`), the `ci.yml` changes; commit, push (`ALLOW_PUSH=1 git push`), `timeout 3600 tools/ci-dispatch.sh --expect-step "Generate twice" references=jpeg-encode`, download the artifact and copy it into `conformance/jpeg-encode/` (LFS for `cases/` and `references/`). If the directory exceeds 4 MiB, raise `byteCap` to the measured size rounded up to the next MiB and record the value with `scripts/auto-run ruling add` (spec §6: "an estimate the first generation settles").

- [ ] **Step 3: Implement**

`EncodeConformanceManifest` (record types, JSON context entries) and its loader; the manifest check test; the workflow and attribute-test edits.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Conformance" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap) and `timeout 600 python3 -m unittest tools.tests.test_workflows tools.tests.test_conformance_attributes -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/conformance/jpeg-encode tests/Darkraise.Imaging.Testing/EncodeConformanceManifest.cs tests/Darkraise.Imaging.Testing/ImagingTestingJsonContext.cs tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceManifestTests.cs tests/assets/verification/register.json .github/workflows/ci.yml tools/tests
git commit -m "test(conformance): add the JPEG encode corpus"
```

### Task 26: Baseline and optimized encode

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoder.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanEncoder.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerWriter.cs`
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegGenOptimalTable.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegCodec.cs` (`Encode`), `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoderOptions.cs` (`OptimizeHuffman`)
- Test: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeTests.cs`

**Interfaces:**
- Consumes: Task 25 (corpus and loader), M1's `JpegFdct`, `JpegColor.RgbToYCbCr`, `JpegResample.Downsample*`, `MsbBitWriter`.
- Produces: Contracts › `JpegEncoder.Encode`, `JpegGenOptimalTable.Build`, `JpegEncoderOptions.OptimizeHuffman`; the encode theory.

**Items:** 2
**Depends on:** Task 25
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `EncodeConformanceTests::Encodes_byte_identical` (theory, `Category=Conformance`, A10): one row per `encode.json` case whose `mode` is `baseline` or `optimized` and which has no `metadata`; reads the source PAM into a `PixelBuffer` (`Gray8` or `Rgb8`) whose `Orientation` is the case's `orientation`, encodes through `CodecRegistry.CreateDefault()` with `JpegEncoderOptions { Quality, Subsampling, OptimizeHuffman = mode == "optimized" }`, and asserts the bytes equal `expected` (first differing offset in the message). It follows `DARKRAISE_CONFORMANCE_GATES` as `ConformanceRunner.Evaluate` does (unselected gate → skip; pointer → skip when unset, fail when set). Task 27 widens the row set to `progressive`, Task 28 to metadata cases.
- `JpegEncodeTests::Rgba_and_bgra_ignore_alpha` (unit, A14): encoding `Rgba8` and `Bgra8` buffers whose colour channels equal an `Rgb8` buffer's (alpha random) gives identical bytes to the `Rgb8` encode.
- `JpegEncodeTests::Gen_optimal_table_matches_jchuff` (unit): frequencies {0: 10, 1: 5, 2: 5, 3: 1} → `bits[1..16]` = 1, 1, 1, 1, 0, … 0 and `values` = 0, 1, 2, 3 (`jpeg_gen_optimal_table` adds pseudo-symbol 256 with count 1, giving lengths 1, 2, 3, 4, 4, then removes it from the longest length).
- `JpegEncodeTests::Refuses_formats_and_frames` (unit, A12 part): calling `new JpegCodec().Encode(...)` directly (not through `CodecRegistry`, which wraps a codec's `ArgumentException` in `CodecFaultException`) with a `Gray16` frame or two frames → `ArgumentException` and an empty output stream.

Fails today because `JpegCodec.Encode` throws `NotSupportedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncodeConformanceTests|FullyQualifiedName~JpegEncodeTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

Port `jcparam.c` (`jpeg_set_defaults`, `jpeg_set_quality` with `force_baseline`, the standard tables), `jccolor.c` dispatch onto `JpegColor.RgbToYCbCr`/gray, `jcprepct.c` and `jcsample.c` (edge expansion, `JpegResample.Downsample*`), `jccoefct.c` (dummy blocks), `jcdctmgr.c` (`JpegFdct.Islow8x8`, `ComputeDivisors`, `Quantize`), `jchuff.c` (sequential encode, statistics pass, `jpeg_gen_optimal_table` in `JpegGenOptimalTable`), `jcmarker.c` (SOI, JFIF APP0 as `jpeg_set_defaults` writes it, DQT, SOF0, DHT, SOS, EOI) and `jcmaster.c`'s ordering; origin headers. `JpegCodec.Encode` validates the frame and options before writing any byte.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~EncodeConformanceTests|FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeTests.cs
git commit -m "feat(jpeg): encode baseline JPEG"
```

### Task 27: Progressive encode

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/HuffmanScanEncoder.Progressive.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoder.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoderOptions.cs` (`Progressive`)
- Test: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeTests.cs`

**Interfaces:**
- Consumes: Task 26.
- Produces: Contracts › `JpegEncoderOptions.Progressive`.

**Items:** 2
**Depends on:** Task 26
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs::Encodes_byte_identical`**

- The theory's rows include every `progressive` case without metadata, encoded with `Progressive = true` (A10); fails today because `Progressive` does not exist.
- `JpegEncodeTests::Progressive_forces_optimized_tables` (unit, A13): a progressive encode with `OptimizeHuffman` false equals the one with it true, byte for byte.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~EncodeConformanceTests|FullyQualifiedName~JpegEncodeTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

Port `jcphuff.c` (DC/AC first and refine, EOB runs, correction bits, statistics) and `jcparam.c`'s `jpeg_simple_progression` script; progressive always gathers statistics (`jcmaster.c` forces `optimize_coding`), SOF2.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~EncodeConformanceTests|FullyQualifiedName~Codecs.Jpeg" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeTests.cs
git commit -m "feat(jpeg): encode progressive JPEG"
```

### Task 28: Encoder metadata and the orientation stamp

**Files:**
- Create: `src/Darkraise/Imaging/Codecs/Jpeg/JpegExifOrientation.cs`
- Create: `src/Darkraise/Imaging/Codecs/MetadataBlockLimits.cs`
- Modify: `src/Darkraise/Imaging/Codecs/Jpeg/JpegMarkerWriter.cs`, `src/Darkraise/Imaging/Codecs/Jpeg/JpegEncoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeMetadataTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs`

**Interfaces:**
- Consumes: Task 26, Task 10 (decode of the output for round trips).
- Produces: Contracts › `JpegExifOrientation.Stamp`, `MetadataBlockLimits.For`.

**Items:** 2
**Depends on:** Task 27
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`JpegEncodeMetadataTests` (unit):
- `Stamp_cases` (A30), each against bytes written out in the test: (1) a little-endian EXIF whose IFD0 holds 0x0112 = 1, orientation 6 → the 12-byte entry rewritten as `12 01 03 00 01 00 00 00 06 00 00 00`, every other byte unchanged; the same for a big-endian block in its byte order; (2) tag absent, orientation 1 → the block unchanged; (3) tag absent, orientation 6 → IFD0 copied to the next even offset with the entry inserted in tag order, the next-IFD field copied, header bytes 4-7 repointed, the original IFD0 left in place; (4) no EXIF, orientation 6 → exactly `49 49 2A 00 08 00 00 00 01 00 12 01 03 00 01 00 00 00 06 00 00 00 00 00 00 00`; a block that does not parse as TIFF → unchanged.
- `Round_trip_metadata` (A11): encoding with EXIF (0x0112 = 1, frame orientation 3), XMP, an ICC profile of 70,000 bytes and IPTC, then `Identify` → XMP, ICC and IPTC byte-identical, EXIF byte-identical except the 0x0112 entry, which reads 3.
- `Limits_refuse_before_writing` (theory, A12, calling `new JpegCodec().Encode(...)` directly): EXIF of 65,528 bytes after the stamp, XMP of 65,503, IPTC of 65,507, ICC of 16,707,346 → `ArgumentException` and an empty output stream; each at its limit encodes.
- `Codec_orientation_case_4` (A26 codec half): encoding a frame whose `PixelBuffer.Orientation` is 3 with no EXIF through `JpegCodec` writes an APP1 whose body is the 26-byte block with orientation 3.
- The encode theory's rows include the metadata cases (Extend: `EncodeConformanceTests::Encodes_byte_identical`).

Fails today because the encoder writes no metadata.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JpegEncodeMetadataTests|FullyQualifiedName~EncodeConformanceTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL.

- [ ] **Step 3: Implement**

`JpegExifOrientation.Stamp` per spec §5's four cases; `JpegMarkerWriter` writes EXIF (APP1 `Exif\0\0`), XMP (APP1 with the namespace and NUL), ICC (APP2 `ICC_PROFILE\0`, chunks of at most 65,519 bytes, as `jcicc.c`), IPTC (APP13 layout of spec §5) after the JFIF APP0; `MetadataBlockLimits` holds the JPEG limits and `JpegEncoder` checks every block against them, and the frame format and count, before writing.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Codecs.Jpeg|FullyQualifiedName~EncodeConformanceTests" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS; every case of `conformance/jpeg-encode` is in the theory and passes.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Codecs/Jpeg src/Darkraise/Imaging/Codecs/MetadataBlockLimits.cs tests/Darkraise.Tests/Imaging/Codecs/Jpeg/JpegEncodeMetadataTests.cs tests/Darkraise.Tests/Imaging/Conformance/EncodeConformanceTests.cs
git commit -m "feat(jpeg): carry metadata when encoding"
```

### Task 29: Export of oversize metadata and orientation

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportService.cs`
- Test: `tests/Darkraise.Tests/Imaging/Formats/ExportJpegTests.cs`

**Interfaces:**
- Consumes: Task 28 (`MetadataBlockLimits`), the existing `export.metadata-not-carried` warning.
- Produces: none

**Items:** 2
**Depends on:** Task 28
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `ExportJpegTests::Oversize_xmp_dropped_with_warning` (integration, A28): exporting a document whose XMP is 200,000 bytes as JPEG on the portable engine succeeds, the output has no XMP APP1, and the result's warnings hold `export.metadata-not-carried` naming `XMP` and `200000`.
- `ExportJpegTests::Orientation_six_exports_upright` (integration, A26 engine half): opening a JPEG whose EXIF says orientation 6 (built with the managed encoder from a 4×2 image) through the engine and exporting it as JPEG yields 2×4 upright pixels (equal, within the JPEG round-trip tolerance the test states as max channel difference 8, to the source rotated) and an EXIF whose orientation reads 1.

Fails today because the oversize block reaches the encoder and throws.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~ExportJpegTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL in `Oversize_xmp_dropped_with_warning`.

- [ ] **Step 3: Implement**

Before encoding, `ExportService` drops each metadata block larger than `MetadataBlockLimits.For(targetFormatId, block)` (EXIF measured after the stamp the encoder applies: its size plus 12 bytes plus the IFD0 copy for the append case, computed by `JpegExifOrientation.Stamp` itself) and adds the existing warning naming the block and its size. No change to which blocks are carried (register row 4 stays open).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Imaging.Formats" --exclude-trait Category=Corpus --timeout 1800` (under the memory cap)
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/Formats/Export/ExportService.cs tests/Darkraise.Tests/Imaging/Formats/ExportJpegTests.cs
git commit -m "feat(imaging): drop oversize export metadata"
```

### Task 30: Windows routing and the Win32UI tests

**Files:**
- Modify: `src/Darkraise.Win32UI/Imaging/WindowsCodecs.cs` (XML doc), `CLAUDE.md` (principle 1a and the CI paragraph), the Win32UI tests of spec §7 (`tests/Darkraise.Win32UI.Tests/Imaging/Formats/SystemCodecOpenTests.cs`, `.../Codecs/RegistryOpenTests.cs`, `.../Codecs/RegistryExportTests.cs`, `.../Formats/ExportServiceJpegTests.cs`, `.../Formats/ExportGoldenTests.cs` and its JPEG goldens, `.../Formats/MetadataPreserveTests.cs`, `.../Codecs/CodecArchitectureAcceptanceTests.cs`, `.../Codecs/WicDecodeCodecTests.cs`, `.../Codecs/WicEncodeCodecTests.cs`)
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/RegistryOpenTests.cs` (A17's Windows clause)

**Interfaces:**
- Consumes: Task 10 (`JpegCodec` in `CreateDefault`), Task 28 (managed encoder output for the goldens).
- Produces: none

**Items:** 1, 2
**Depends on:** Task 29
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Extend the test `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/RegistryOpenTests.cs`**

- `RegistryOpenTests::Jpeg_resolves_to_managed_codec_with_windows_imaging` (unit, A17): after `UseWindowsImaging()`, the engine's registry resolves `.jpg` and JPEG bytes to `JpegCodec`, not `WicJpegCodec`; fails today on Windows before Task 10 (WIC registered), passes after it, and pins Decision 7.
- Every test of WIC itself in the listed files constructs `new WicJpegCodec()` directly; every test of engine behaviour runs on the default registry (the managed codec); a test asserting the registry holds a WIC JPEG codec is changed to assert `JpegCodec`. Re-pin `ExportGoldenTests`' JPEG goldens from the managed encoder's output, computed on the dev host by a portable run of the same export (the managed encoder is deterministic across operating systems).

- [ ] **Step 2: Run test to verify it fails**

Run: no local run: the Win32UI suite runs only on Windows. Build the Win32UI test project for errors on the dev host is not possible either (`net10.0-windows`); the check is Task 36's `windows=true` dispatch.
Expected: n/a here; Task 36 records the result.

- [ ] **Step 3: Implement**

Sort the listed tests into the two groups of spec §7 by reading each test's intent; update `WindowsCodecs.cs`' XML doc (WIC JPEG is skipped because the managed codec covers it; a host adds `new WicJpegCodec()` at a priority above `CodecPriority.Default` to use WIC) and CLAUDE.md's principle 1a ("PNG, BMP, GIF and JPEG are portable") and the CI paragraph's codec mention. Search the Win32UI suite (`rg -n -i "jpe?g" tests/Darkraise.Win32UI.Tests`) for any other test the routing change affects.

- [ ] **Step 4: Verify**

Run: `tools/build.sh src/Darkraise/Darkraise.csproj` (under the memory cap) and `tools/test.sh --project core "FullyQualifiedName~Imaging" --exclude-trait Category=Corpus --timeout 1800`
Expected: build with zero warnings, PASS; the Windows result comes from Task 36.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise.Win32UI/Imaging/WindowsCodecs.cs CLAUDE.md tests/Darkraise.Win32UI.Tests
git commit -m "test(win32ui): route JPEG through the managed codec"
```

### Task 31: Bench checksum follow-ups

**Files:**
- Create: `tests/Darkraise.Benchmarks/Rows/CodecRowHelpers.cs`
- Modify: `tests/Darkraise.Benchmarks/Rows/PngDecodeRow.cs`, `tests/Darkraise.Benchmarks/Rows/PngEncodeRow.cs`, `tools/benchmarks/png_bench.c`, `tools/benchmarks/run.py`
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: none
- Produces: `CodecRowHelpers` (the helpers moved off `PngDecodeRow`); the bench protocol's checksum of each timed run's own output, compared by `run.py` for `compare: exact` rows.

**Items:** 3
**Depends on:** none
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_bench_run.py`**

- `...::test_exact_rows_compare_timed_checksums` (unit): with fake managed and native sides whose last timed iteration reports checksums `aa` and `ab`, an `exact` row fails with `checksum mismatch: managed aa, native ab`; equal checksums pass; fails today because the checksum is taken outside the timed run (register `2026-11-27-portable-benchmark-harness.md` #5).

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_bench_run -v`
Expected: FAIL in the new test.

- [ ] **Step 3: Implement**

Both sides compute the checksum over the output of the timed decode or encode itself (the last timed iteration's buffer), not a separate untimed run; `run.py` compares them for `exact` rows. Move the shared helpers (corpus loading, checksum, buffer reuse) off `PngDecodeRow` into `CodecRowHelpers` (#16 C17). Close the two rows of the bench register with `scripts/register set` (`done`, note naming this commit).

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools.tests.test_bench_run -v` and `tools/build.sh tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` (under the memory cap)
Expected: PASS and a clean build.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Benchmarks/Rows tools/benchmarks/png_bench.c tools/benchmarks/run.py tools/tests/test_bench_run.py
git add -f docs/dforge/registers/2026-11-27-portable-benchmark-harness.md
git commit -m "fix(bench): checksum the timed output"
```

### Task 32: JPEG bench rows

**Files:**
- Create: `tools/benchmarks/jpeg_bench.c`
- Create: `tests/Darkraise.Benchmarks/Rows/JpegDecodeRow.cs`
- Create: `tests/Darkraise.Benchmarks/Rows/JpegEncodeRow.cs`
- Create: `tests/assets/verification/benchmark/jpeg/**` (LFS)
- Modify: `tests/Darkraise.Benchmarks/rows.json`, `tests/assets/verification/register.json` (`benchmark.jpeg`), `tests/Darkraise.Benchmarks/README.md`
- Test: `tools/tests/test_native_references.py`
- Test: `tools/tests/test_bench_run.py`

**Interfaces:**
- Consumes: Task 31 (`CodecRowHelpers`, timed checksums), Task 19 (scaled decode), Task 27 (progressive encode).
- Produces: Contracts › bench rows and native key `jpeg`.

**Items:** 3
**Depends on:** Task 31
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Extend the test `tools/tests/test_native_references.py`**

- `...::test_jpeg_native_recipe` (unit): `rows.json` has `natives.jpeg` with source `tools/benchmarks/jpeg_bench.c`, tools including `cmake` and `nasm`, a build that compiles libjpeg-turbo 3.1.4.1 with SIMD on, and the five rows of Contracts with `bar` 2.0, `gated` false, `compare` `exact`, corpus `benchmark.jpeg`; fails today because the entry does not exist.
- `tools/tests/test_bench_run.py::...::test_tools_line` (existing, Extend): with `jpeg` appended as the last `natives` key (tools `cc=gcc`, `cmake`, `nasm`), the expected line becomes `cc=gcc pkg-config=pkg-config pkg:libpng=libpng-dev clang pkg:zlib=zlib1g-dev cmake nasm python3 git-lfs taskset=util-linux`; any other test of `run.py` that lists every corpus (`corpora: benchmark.png`) gains `benchmark.jpeg` in sorted order.
- `tools/tests/test_bench_run.py::RowTableTests::test_real_table_holds_the_png_and_data_rows` (existing, Extend): the JPEG rows go directly after the two PNG rows in `rows.json`; the test selects the data rows by the id prefix `data.` instead of `rows[2:]`, and asserts that the ids of the rows whose `native` is `jpeg` are exactly the five Contracts names in that order; it fails today on the missing JPEG rows.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 600 python3 -m unittest tools.tests.test_native_references tools.tests.test_bench_run -v`
Expected: FAIL.

- [ ] **Step 3: Implement**

`jpeg_bench.c` (decode, progressive decode, scaled 1/8 decode, q90 4:2:0 encode, progressive encode, each timed with the checksum of its own output per Task 31's protocol); the two managed rows through `JpegCodec` with `CodecRowHelpers`; `benchmark.jpeg` corpus: q90 4:2:0 baseline and progressive JPEGs of the `benchmark.png` photographs, made on the dev host with the managed encoder (byte-identical to libjpeg-turbo 3.1.4.1 by A10, so no pool run and no push): a file-based app in the scratchpad (`#:project /root/repositories/darkraise-framework-imaging/src/Darkraise/Darkraise.csproj`) decodes each `benchmark/png` file and encodes it with `JpegEncoderOptions { Quality = 90, Subsampling = Y420 }` and again with `Progressive = true` into `tests/assets/verification/benchmark/jpeg/<name>.jpg` and `<name>-progressive.jpg`, run with `timeout 900 dotnet run <file>.cs` under the memory cap, then `dotnet build-server shutdown`. Commit them to LFS with the asset (`storage` `lfs`, gate `milestone`, provenance naming the Kodak suite and the encoder settings); README rows.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 600 python3 -m unittest tools.tests.test_native_references tools.tests.test_bench_run -v` and `tools/build.sh tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj` (under the memory cap)
Expected: PASS; the `bench=true` run is Task 36's.

- [ ] **Step 5: Commit**

```bash
git add tools/benchmarks/jpeg_bench.c tests/Darkraise.Benchmarks tests/assets/verification/benchmark/jpeg tests/assets/verification/register.json tools/tests/test_native_references.py tools/tests/test_bench_run.py
git commit -m "feat(bench): add JPEG benchmark rows"
```

### Task 33: Fuzz target jpeg-decode

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/JpegDecodeTarget.cs`
- Create: `tests/assets/verification/fuzz/jpeg-decode/campaigns.jsonl` (empty)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`, `tests/assets/verification/register.json` (`fuzz.jpeg-decode`), `.github/workflows/ci.yml` (the fuzz job's two `png-decode` conditionals)
- Test: `tests/Darkraise.Tests/Imaging/Fuzzing/JpegDecodeTargetTests.cs`

**Interfaces:**
- Consumes: Task 20 (the decoder with its recoveries and limits), Task 13 (`conformance/jpeg/cases` seeds).
- Produces: Contracts › fuzz target `jpeg-decode`.

**Items:** 1
**Depends on:** Task 20
**Evaluation:** files 2 - spec 2 - coupling 1 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

`JpegDecodeTargetTests` (unit), modelled on `PngDecodeTargetTests`:
- `Registered_with_assets`: `FuzzTargets.All` holds `jpeg-decode` with asset `fuzz.jpeg-decode`, source paths covering `src/Darkraise/Imaging/Codecs/Jpeg/` and `DecodeLimits.cs`, seeds from `conformance/jpeg/cases`.
- `Limits_and_budgets`: its `DecodeLimits` are 16,384 per axis, 4,194,304 pixels, 67,108,864 decompressed bytes, `MaxScans` 100, and its `FuzzBudgets` are derived from those limits (the worst-case time and memory the target states for them).
- `Runs_identify_full_and_scaled`: on a seed, the target calls `Identify`, a full decode and a 1/8 `TargetSize` decode; on random bytes it raises only `FileFormatException` subclasses other than `CodecFaultException`, or nothing (A2).
- `Replays_seeds` (A2): every file of `conformance/jpeg/cases` passes through the target without an unexpected exception type (skipped when LFS is not fetched).

Fails today because the target does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~JpegDecodeTargetTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL to compile.

- [ ] **Step 3: Implement**

The target class, its registration and asset, the empty ledger file, and the fuzz job's LFS fetch (`lfs-include.py --asset conformance.jpeg`) and seed path for `jpeg-decode` beside `png-decode`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Fuzzing" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap) and `timeout 600 python3 -m unittest tools.tests.test_workflows tools.tests.test_fuzz_harness_acceptance -v`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.Imaging.Testing/Fuzzing tests/assets/verification/fuzz/jpeg-decode tests/assets/verification/register.json .github/workflows/ci.yml tests/Darkraise.Tests/Imaging/Fuzzing/JpegDecodeTargetTests.cs
git commit -m "test(fuzz): add the jpeg-decode target"
```

### Task 34: NativeAOT jpeg check

**Files:**
- Modify: `tests/Darkraise.AotTests/Modules/CodecChecks.cs`, `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` (remove the `Imaging/Codecs/Jpeg` allowlist entry), `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs`
- Test: `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs`
- Test: `tests/Darkraise.Tests/Aot/CheckRegistryTests.cs`

**Interfaces:**
- Consumes: Task 20 (decoder), Task 28 (encoder).
- Produces: Contracts › AOT module check for `Imaging/Codecs/Jpeg`.

**Items:** 1, 2
**Depends on:** Task 28
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs::Every_module_folder_has_a_check`**

- With the allowlist entry removed, the guard requires a check whose module is `Imaging/Codecs/Jpeg`; fails until `CodecChecks` registers one (A22). `CheckRegistryTests` runs the new check under the JIT: baseline, progressive, arithmetic, lossless and 12-bit decodes of small in-memory streams built by the check itself (made with the managed encoder for baseline and progressive, and embedded byte arrays copied from commit-corpus cases for arithmetic, lossless and 12-bit) equal recorded checksums, and baseline and progressive encodes equal recorded checksums.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~Aot" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL in `Every_module_folder_has_a_check`.

- [ ] **Step 3: Implement**

Add the `jpeg` check in `CodecChecks.cs` (module `Imaging/Codecs/Jpeg`), remove the allowlist entry and update the `aot-matrix.acceptance.cs` expectation that names it.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Aot" --exclude-trait Category=Corpus --timeout 1200`; then `export AOT_OUT=$(mktemp -d); systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2'; dotnet build-server shutdown; "$AOT_OUT/darkraise-aot" --expect v128 --module Imaging/Codecs/Jpeg` and the same published with `-p:IlcInstructionSet=x86-64-v3` run with `--expect v128,v256`
Expected: PASS; the publish has no trim or AOT warning; both runs pass the `jpeg` check.

- [ ] **Step 5: Commit**

```bash
git add tests/Darkraise.AotTests/Modules/CodecChecks.cs tests/Darkraise.Tests/Aot
git commit -m "test(aot): add the JPEG module check"
```

### Task 35: Documentation and origin headers

**Files:**
- Modify: `src/Darkraise/Imaging/README.md` (JPEG section), `THIRD-PARTY-NOTICES.md` (libjpeg-turbo section names the decoder and encoder files)
- Test: `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs`

**Interfaces:**
- Consumes: Tasks 10-28.
- Produces: none

**Items:** 1, 2
**Depends on:** Task 34
**Evaluation:** files 1 - spec 2 - coupling 0 - risk 0 = 3

- [ ] **Step 1: Extend the test `tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs`**

- A `// README:jpeg` … `// README:end` test body that opens a JPEG, decodes it at a `TargetSize`, reads `Warnings`, and encodes with `JpegEncoderOptions { Quality = 85, Progressive = true }`; the existing documentation test asserts the README's `jpeg` sample equals it (A24); fails today because the README has no such section. `PortedFileHeaderTests` (existing) covers every new ported file's header (A25).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core "FullyQualifiedName~CodecDocumentationTests|FullyQualifiedName~PortedFileHeaderTests" --exclude-trait Category=Corpus --timeout 1200` (under the memory cap)
Expected: FAIL in the documentation test.

- [ ] **Step 3: Implement**

The README's JPEG section (what is decoded and encoded, `TargetSize`, warnings, limits, Windows routing, the sample); the notices section lists the ported files. Check `tools/warnings.sh core` adds no warning and every new public member has XML docs.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core "FullyQualifiedName~Architecture" --exclude-trait Category=Corpus --timeout 1200` and `tools/warnings.sh core`
Expected: PASS and no new warning.

- [ ] **Step 5: Commit**

```bash
git add src/Darkraise/Imaging/README.md THIRD-PARTY-NOTICES.md tests/Darkraise.Tests/Imaging/Architecture/CodecDocumentationTests.cs
git commit -m "docs(imaging): document the JPEG codec"
```

### Task 36: CI evidence: Windows, fuzz and bench dispatches

**Files:**
- Modify: `tests/assets/verification/fuzz/jpeg-decode/campaigns.jsonl` and the other four targets' ledgers (`png-decode`, `tiff-ifd`, `riff`, `isobmff`), `tests/Darkraise.Benchmarks/results.jsonl` (only when a baseline is kept)

**Interfaces:**
- Consumes: every earlier task.
- Produces: none

**Items:** 1, 2, 3
**Depends on:** Task 35
**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: No new test, because this task produces CI evidence for A17, A18, A20 and A21 from the dispatches below; their own steps are the checks.**

- [ ] **Step 2: Merge master and push**

Run: `git merge master` (resolve conflicts in the shared files of spec §10 by keeping both sides' members), the Integration check under the memory cap, then `ALLOW_PUSH=1 git push` and `tools/ci-wait.sh --event push`.
Expected: the integration check passes; the push run is green (gate 5).

- [ ] **Step 3: Dispatch the evidence runs**

Run, one at a time: `tools/ci-dispatch.sh windows=true` (A17, A18: the Win32UI and core suites green on Windows; a failure is fixed in the test or code and the run repeated), `tools/ci-dispatch.sh --expect-step "Corpus tests" corpus=true` (A1, A31: every row of both decode directories after the generation step), `tools/ci-dispatch.sh bench=true bench_rows=jpeg.*` (A21: the five rows run with equal checksums), and for each of `jpeg-decode`, `png-decode`, `tiff-ifd`, `riff`, `isobmff`: `gh workflow run ci.yml --ref feat/jpeg-codec -f fuzz=<id> -f fuzz_minutes=61`, `python3 tools/fuzz/run.py take <artifact dir>` (A20).
Expected: each run green; `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met`.

- [ ] **Step 4: Record**

Record each run id and conclusion in the ledger; set register rows 1, 2 and 3 of `docs/dforge/registers/2026-12-01-jpeg-codec.md` with notes naming the runs (finishing decides `done` or `verify`).

- [ ] **Step 5: Commit**

```bash
git add tests/assets/verification/fuzz tests/Darkraise.Benchmarks/results.jsonl
git add -f docs/dforge/registers/2026-12-01-jpeg-codec.md
git commit -m "test(fuzz): record the JPEG epic campaigns"
```
