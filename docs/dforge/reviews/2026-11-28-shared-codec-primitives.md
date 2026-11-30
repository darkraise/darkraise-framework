# Review record: 2026-11-28-shared-codec-primitives

Plan: docs/dforge/plans/2026-11-28-shared-codec-primitives.md
Retained: 2026-11-29

Review depth: full (spec)
Acceptance QA: complete — 28 pass, 1 fail, 0 flaky, 0 cannot-test, 3 demo
final review lens security — 0 Critical, 1 Important, 1 Minor; fixed 2, rejected 0
final review lens silent-failures — 0 Critical, 0 Important, 4 Minor; fixed 4, rejected 0
final review lens test-quality — 0 Critical, 6 Important, 2 Minor; fixed 8, rejected 0
final review lens code-quality — 0 Critical, 0 Important, 10 Minor; fixed 9, rejected 1
Final review: clean (commits bdd6206d..349cf56d, 2 parked)

## Amendments

## A1 — Task 8
Reason: the zero-bit single-symbol rule is not scoped, and a `FromJpeg` that applied it would pass every Task 8 test.
Cost if wrong: one redundant test that pins libjpeg-turbo's behaviour.
### Old
````text
- `HuffmanDecodeTableTests.cs::Single_symbol_lsb_table_consumes_no_bits` (unit): `FromLengths` with LSB order, `maxLength` 15, `allowIncomplete: false` and lengths that are zero except a 1 for symbol 5 (VP8L's single-symbol case) decodes 5 three times from an empty `LsbBitReader` with `OverrunBits` 0; fails today because the class does not exist.
````
### New
````text
- `HuffmanDecodeTableTests.cs::Single_symbol_lsb_table_consumes_no_bits` (unit): `FromLengths` with LSB order, `maxLength` 15, `allowIncomplete: false` and lengths that are zero except a 1 for symbol 5 (VP8L's single-symbol case) decodes 5 three times from an empty `LsbBitReader` with `OverrunBits` 0; fails today because the class does not exist.
- `HuffmanDecodeTableTests.cs::Single_jpeg_code_consumes_its_length` (unit): `FromJpeg` with `bits` holding one code of length 1 and `huffval` `[5]`, `allowIncomplete: true`, decodes 5 three times from an `MsbBitReader` over `[0x00]`, `BitsRemaining` dropping from 8 to 5; with `allowIncomplete: false` the build throws `MalformedFileException`. The zero-bit single-symbol rule lives in `FromLengths` only (exactly one non-zero length, of any value, whatever `allowIncomplete` says); `FromJpeg` never applies it, as libjpeg-turbo does not; fails today because the class does not exist.
````

## A2 — Task 29
Reason: "default limits" is undefined for `ContainerLimits`, and a guessed cap can silently narrow the inputs DCP, the store and the sniffer accept.
Cost if wrong: DCP's running-total cap stays unbounded, as it is today; its file cap bounds every read.
### Old
````text
2. `CameraProfileStore.ReadHeaderTags(string path)`: `TiffReader` over `ByteSource.FromFile(path)` with `Dcp` rules and default limits; the entry-count check; skip a wrong-type, zero or over-1,024-count entry by its `TiffEntry`; read only the two ASCII values. Both catches widen to `FileFormatException or IOException or UnauthorizedAccessException`.
3. `DocumentFormatSniffer.ReadIfd0Markers`: `TiffReader` over `ByteSource.FromMemory` of the front buffer with `Tiff` rules, tags only; any `FileFormatException` returns `(false, false)`.
````
### New
````text
2. `CameraProfileStore.ReadHeaderTags(string path)`: `TiffReader` over `ByteSource.FromFile(path)` with `Dcp` rules and `DcpReader.Limits` (step 4); the entry-count check; skip a wrong-type, zero or over-1,024-count entry by its `TiffEntry`; read only the two ASCII values. Both catches widen to `FileFormatException or IOException or UnauthorizedAccessException`.
3. `DocumentFormatSniffer.ReadIfd0Markers`: `TiffReader` over `ByteSource.FromMemory` of the front buffer with `Tiff` rules and `new ContainerLimits(MaxNestingDepth: 1, MaxChainLength: 1, MaxValueBytes: long.MaxValue, MaxTotalBytes: long.MaxValue)` (it reads tags only, and the front buffer bounds the one entry table it allocates), tags only; any `FileFormatException` returns `(false, false)`.
4. `DcpReader` declares `internal static readonly ContainerLimits Limits = new(MaxNestingDepth: 1, MaxChainLength: 1, MaxValueBytes: 8 * FormatCaps.DcpBytes, MaxTotalBytes: long.MaxValue)` and opens every profile with it, with one comment giving the reason: a profile over `FormatCaps.DcpBytes` is refused before it is opened, so no widening read allocates more than 8 times that, and today's reader keeps no running total. The `MaxEntries` default stays, and `FormatCaps.DcpIfdEntries` is checked by `DcpReader` itself, as step 1 says.
````

## A3 — Task 36
Reason: under the target's `MaxEntries` 4,096, A19's 65,535-entry IFDs are refused at the first IFD by the entry cap, so "a typed refusal at `MaxTotalBytes`" is false and that input never reaches peak.
Cost if wrong: one extra oracle replay of a 50 KiB file.
### Old
````text
- `ContainerTargetTests.cs::Tiff_ifd_peak_input_passes_within_budget` (unit): `FuzzOracle.Evaluate` on the overlapping-IFD file (just under 1 MiB, 4-byte stride, 65,535 entries each) returns `pass` (a typed refusal at `MaxTotalBytes`) with every measured figure within budget; on each `ContainerSeeds.For("tiff-ifd")` seed returns `pass`; fails today for the same reason.
````
### New
````text
- `ContainerTargetTests.cs::Tiff_ifd_peak_input_passes_within_budget` (unit): `FuzzOracle.Evaluate` returns `pass` with every measured figure within budget on A19's overlapping-IFD file (just under 1 MiB, 4-byte stride, 65,535 entries each), which the target's 4,096-entry cap refuses at its first IFD, and on the same construction with 4,096 entries per IFD (the target's `MaxEntries`), which the walk follows until its chain or total cap refuses it with a typed exception; the test does not pin which cap refuses. On each `ContainerSeeds.For("tiff-ifd")` seed it returns `pass`; fails today for the same reason.
````

## A4 — Task 31
Reason: Task 31 names no `ContainerLimits` for `RiffReader.Open`, and a nesting depth guessed too low refuses `ANMF`.
Cost if wrong: none; WebP nests one level, and its chunk data is sliced from memory.
### Old
````text
2. The span overloads copy once and call the new internal `ReadOnlyMemory<byte>` overloads; `WebPAnimationWriter` calls those.
````
### New
````text
2. The span overloads copy once and call the new internal `ReadOnlyMemory<byte>` overloads; `WebPAnimationWriter` calls those.
3. `RiffReader.Open` takes `new ContainerLimits(MaxNestingDepth: 2, MaxChainLength: 1, MaxValueBytes: long.MaxValue, MaxTotalBytes: long.MaxValue)`: two levels admit the top-level chunks and `ANMF`'s sub-chunks, the only nesting WebP has, and the byte caps refuse nothing because the file is already in memory and chunk data is sliced from it, never read through `ReadData`.
````

## A5 — Task 13
Reason: the plan mandates verbatim copies of about 40 lines of `GifCodecTests`' private builders.
Cost if wrong: a `private` to `internal` change in one test class.
### Old
````text
- `GifEncodeGoldenTests.cs::Encoder_output_matches_todays_goldens` (unit, theory, one row per case): the cases are the files these `GifCodecTests` tests encode, rebuilt in the golden test from copies of `GifCodecTests`' private builders (`Bgra`, `Colour`, `Frame(seed)`, `Write`, `FrameOf`) with the same arguments: `Encode_ThreeFrames_ReadsBackWithDelaysAndLoop` (both `loopForever` rows), `TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal`, `LoopForever_WritesANetscapeBlockWithCountZero_AndOnceWritesNone` (both files), `AStillGif_IsOneFrameWithDelayZero`, every `EveryPaletteSize_RoundTripsExactly` row, `ANoisyFrame_ExercisesCodeSizeGrowthAndTableResets` and `Dither_OnAnExactPaletteFrame_WritesTheSameBytes`; plus one LZW-stream case, `GifLzwTests`' long input (60,000 indices from `new Random(5).Next(4)` at minimum code size 2), whose bytes no other test pins (the single-pixel case is `Gif_lzw_cases_moved`'s). Each case's SHA-256 hex equals a recorded golden. The goldens are recorded by Capture push from today's encoder while `GifLzw` still exists, the LZW-stream case through `GifLzw.Encode`. When Step 3 deletes `GifLzw`, the LZW-stream case is computed through `new LzwEncoder(LzwOptions.Gif(2), writer)` over a `GifSubBlockWriter writer` on a `MemoryStream`, then `Finish()` and `writer.Complete()`, and the golden strings are not edited. Fails today because the goldens are empty.
````
### New
````text
- `GifEncodeGoldenTests.cs::Encoder_output_matches_todays_goldens` (unit, theory, one row per case): the cases are the files these `GifCodecTests` tests encode, rebuilt in the golden test by calling `GifCodecTests`' builders (`Bgra`, `Colour`, `Frame(seed)`, `Write`, `FrameOf`) with the same arguments. This task changes those builders, and the static members they use (`Codec`, `W`, `H`), from `private` to `internal`; that is its only edit to `tests/Darkraise.Tests/Imaging/Codecs/Gif/GifCodecTests.cs`, and no builder is copied. The cases: `Encode_ThreeFrames_ReadsBackWithDelaysAndLoop` (both `loopForever` rows), `TwoFrames_DecodeToTheSamePixels_Delays_AndRestoreToBackgroundDisposal`, `LoopForever_WritesANetscapeBlockWithCountZero_AndOnceWritesNone` (both files), `AStillGif_IsOneFrameWithDelayZero`, every `EveryPaletteSize_RoundTripsExactly` row, `ANoisyFrame_ExercisesCodeSizeGrowthAndTableResets` and `Dither_OnAnExactPaletteFrame_WritesTheSameBytes`; plus one LZW-stream case, `GifLzwTests`' long input (60,000 indices from `new Random(5).Next(4)` at minimum code size 2), whose bytes no other test pins (the single-pixel case is `Gif_lzw_cases_moved`'s). Each case's SHA-256 hex equals a recorded golden. The goldens are recorded by Capture push from today's encoder while `GifLzw` still exists, the LZW-stream case through `GifLzw.Encode`. When Step 3 deletes `GifLzw`, the LZW-stream case is computed through `new LzwEncoder(LzwOptions.Gif(2), writer)` over a `GifSubBlockWriter writer` on a `MemoryStream`, then `Finish()` and `writer.Complete()`, and the golden strings are not edited. Fails today because the goldens are empty.
````

## A6 — Task 22
Reason: pasting today's converter into the test as `LegacyConvert` is verbatim duplication, and spec A15 asks for recorded behaviour, which the Capture push contract provides.
Cost if wrong: one extra capture round trip at Step 2.
### Old
````text
- `PixelConverterTests.cs::Todays_pairs_are_byte_identical` (unit): every pair supported before this task (the `Sources`/`Targets` arrays as they stand at the parent commit, listed in the test) converts 1,000 random rows (seed 13) to the bytes a copy of today's conversion code, pasted into the test as `LegacyConvert`, gives; fails today only on a regression, written with the two above.
````
### New
````text
- `PixelConverterTests.cs::Todays_pairs_are_byte_identical` (unit, theory, one row per pair supported before this task: the `Sources`/`Targets` arrays as they stand at the parent commit, listed in the test): 1,000 random rows (seed 13, random widths and padded strides) converted by `PixelConverter.ConvertRows` hash (SHA-256 of the target rows) to a golden recorded by Capture push from today's converter before Step 3 changes it; the test keeps no copy of today's code. Step 2 commits the tests with these goldens empty, runs the Integration check, fills the goldens from the `capture` lines and pushes again; on that push only the two tests above fail.
````

## A7 — Task 22
Reason: the commit subject is 52 characters, over the Global Constraints' 50.
Cost if wrong: none.
### Old
````text
git commit -m "feat(pixels): widen PixelConverter's supported pairs"
````
### New
````text
git commit -m "feat(pixels): widen PixelConverter's supported set"
````

## A8 — Task 35
Reason: `ci` is not an allowed commit type, and the subject is 51 characters.
Cost if wrong: none.
### Old
````text
git commit -m "ci(fuzz): seed only PNG campaigns from the PngSuite"
````
### New
````text
git commit -m "chore(fuzz): seed only PNG campaigns from PngSuite"
````

## A9 — Task 38
Reason: the commit subject is 52 characters, over the Global Constraints' 50.
Cost if wrong: none.
### Old
````text
git commit -m "test(arch): guard the primitives' module and origins"
````
### New
````text
git commit -m "test(arch): guard primitive visibility and origins"
````

## A10 — Header
Reason: Tasks 15, 16, 20, 23 and 26 must change a base file (`partial`, or the dispatcher) that their Files and `git add` lines omit; for 16, 20 and 23 an uncommitted base file leaves scalar dispatch on CI, and no test detects it.
Cost if wrong: one extra constraint line and a `git status --short` check per commit.
### Old
````text
- Every kernel with SIMD has `Scalar`, `V128` and `V256` internal entry points with bit-identical output, and one dispatching entry point that picks once per process from `SimdSupport` (spec §3.8). Integer arithmetic only on vector paths. Tests run all three on every host; nothing is skipped.
````
### New
````text
- Every kernel with SIMD has `Scalar`, `V128` and `V256` internal entry points with bit-identical output, and one dispatching entry point that picks once per process from `SimdSupport` (spec §3.8). Integer arithmetic only on vector paths. Tests run all three on every host; nothing is skipped.
- A task that adds a part file (`<Type>.<Part>.cs`) or a type's vector paths also modifies the type's base file, which counts among the task's Files and goes into each of its commits: Task 15 `src/Darkraise/Imaging/Codecs/Dct/JpegIdct.cs` (declared `partial`), Task 16 the same file (`Islow8x8` dispatching from `SimdSupport.Detected`), Task 20 `src/Darkraise/Imaging/Pixels/JpegColor.cs` and `src/Darkraise/Imaging/Pixels/JpegResample.cs` (each declared `partial`; `YCbCrToRgb`, `RgbToYCbCr`, `UpsampleH2V1Fancy`, `UpsampleH2V2Fancy`, `DownsampleH2V1` and `DownsampleH2V2` dispatching from `SimdSupport.Detected`), Task 23 `src/Darkraise/Imaging/Pixels/PixelConverter.cs` (declared `partial`; `ConvertRows` dispatching), Task 26 `src/Darkraise/IO/Containers/TiffReader.cs` (declared `partial`). After every commit, `git status --short -- src tests` prints nothing; a file it lists is added to that commit (`git commit --amend` before the push) and to the task's Files.
````

## A11 — Header
Reason: `SimdOps` operations added after Task 16 get no test of their `Isa` and `Portable` branches, against spec §3.8, §3.15/A12 and R17, and on the x64 pool a wrong `Portable` branch never runs.
Cost if wrong: none for a task that adds no operation.
### Old
````text
- **`SimdOps`** (`src/Darkraise/Imaging/Pixels/SimdOps.cs`) — `internal static class SimdOps`: the operations with no cross-platform equivalent, each as a dispatching method plus `<Name>Isa` (the `Sse2`/`Ssse3`/`Avx2`/`AdvSimd` intrinsic under its `IsSupported` check) and `<Name>Portable` (cross-platform fallback) internal entry points: `MultiplyAddAdjacent(Vector128<short>, Vector128<short>) -> Vector128<int>` and its `Vector256` overload; `Shuffle(Vector128<byte>, Vector128<byte>) -> Vector128<byte>` and its `Vector256` overload (within 128-bit lanes, as `Avx2.Shuffle`). Later tasks add operations in the same three-method form.
````
### New
````text
- **`SimdOps`** (`src/Darkraise/Imaging/Pixels/SimdOps.cs`) — `internal static class SimdOps`: the operations with no cross-platform equivalent, each as a dispatching method plus `<Name>Isa` (the `Sse2`/`Ssse3`/`Avx2`/`AdvSimd` intrinsic under its `IsSupported` check) and `<Name>Portable` (cross-platform fallback) internal entry points: `MultiplyAddAdjacent(Vector128<short>, Vector128<short>) -> Vector128<int>` and its `Vector256` overload; `Shuffle(Vector128<byte>, Vector128<byte>) -> Vector128<byte>` and its `Vector256` overload (within 128-bit lanes, as `Avx2.Shuffle`). Later tasks add operations in the same three-method form. A task that adds one also adds it, in its Step 1, to `tests/Darkraise.Tests/Imaging/Codecs/Dct/JpegIdctSimdTests.cs::Isa_helpers_match_their_fallbacks`: `<Name>Isa` equals `<Name>Portable` over 100,000 random vectors per width, behind the same ISA assertions. That file joins the task's Files and its commits, and `SimdOps.cs` does too.
````

## A12 — Task 13
Reason: GifLzw writes End one bit narrow when a decoder widens on the last code, so the "two-frames" golden cannot match an encoder that satisfies A9. Re-record that one golden and leave the rest as captured.
Cost if wrong: one golden differs from the old encoder's bytes; reverting it means option 2 (a narrow GIF End plus an A9 test exception).
### Old
````text
3. Switch `GifEncodeGoldenTests`' LZW-stream case from `GifLzw.Encode` to `LzwEncoder` plus `GifSubBlockWriter` as Step 1 states, leaving every golden string as captured. Delete `GifLzw.cs` (with its `BitPacker`) and `GifLzwTests.cs`; `rg -n "GifLzw|BitPacker" src tests` finds nothing.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — goldens unchanged byte for byte, every `GifCodecTests` test passes (spec A11).
````
### New
````text
3. Switch `GifEncodeGoldenTests`' LZW-stream case from `GifLzw.Encode` to `LzwEncoder` plus `GifSubBlockWriter` as Step 1 states. Leave every golden string as captured except `two-frames`. Its first frame (minimum code size 2) ends where a decoder widens on the last code, and `GifLzw` wrote that End code one bit narrow, which `LzwEncoder.Finish` does not (spec A9). Re-record `two-frames` from `LzwEncoder` by a Capture push, and put a comment on that entry naming this edge and keeping the old hash `00f08dbfdad1a0f1365590c644da74e9105ad9032935950819f64da6124efff5`. Delete `GifLzw.cs` (with its `BitPacker`) and `GifLzwTests.cs`; `rg -n "GifLzw|BitPacker" src tests` finds nothing.

- [ ] **Step 4: Run test to verify it passes**

Run: commit, then the Integration check.
Expected: PASS — every golden except the re-recorded `two-frames` unchanged byte for byte, every `GifCodecTests` test passes (spec A11, except at the narrow-End edge; the ledger records this exception to spec §3.5/§3.13 byte-identity for the owner).
````
