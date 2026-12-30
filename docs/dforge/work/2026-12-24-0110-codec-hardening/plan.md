# Hardening of the merged codecs, and the engine's export on managed codecs

**Asked:** 1. Every carried row of "Wave C, hardening of merged code" checked against today's code, then fixed or dropped with evidence (R2, R33) 2. Resampling and colour at most 2 times native (R4, owner decision 18); one-bit TIFF rows and TIFF LZW faster 3. A JPEG XL frame bound that counts what decoding costs (R2) 4. Fuzz targets for DFP, PSD and DCP (R3) 5. The eight excluded ICC cases (R5) 6. "The engine imports and exports every R15-R30 format through the managed codecs on every OS; WIC becomes an opt-in on Windows" (R56), with the editor's export dialog, old preset files and open tests
**Panel:** -
**Approved:** -
**Branch:** a branch cut after wave B's integrations are joined
**Closed:** -

## What reading the code found

Read at `5cfc6ba79` and in the five integration worktrees of wave B (JBIG2, JPEG XL, JPEG 2000, HEIC, DNG), which are not joined yet. None of them changes `Imaging/Color`, `Imaging/Resampling`, the LZW coder, `Codecs/{Tiff,Png,WebP,Ico}`, `Formats/{Psd,Dcp,Export}` or the editor. DNG changes `DocumentManager.Open.cs`, `DocumentFormatSniffer.cs` and `DfpDocumentSerializer.cs`; HEIC changes `AvifPushSession.cs`; JBIG2, HEIC and JPEG 2000 change the serving tables. Each part reads its files again once they are joined.

### Rows that still hold, each with the test that must fail first

| Row | Where | What shows it | Test that fails first |
|---|---|---|---|
| JPEG XL bound | `JxlDecodeBudget.ChargeFrame` | 13 frames of 4 MP in 3,583 bytes cost 12.4 times what is charged | `JxlLimitsTests`, new cases of D1 |
| New: JPEG XL patches | `JxlPatches.Read`, `Apply` | a 17-byte section; 2,048 patches on a 1 MP frame take 11.2 s, and the format's own cap allows 1,052,672 | `JxlLimitsTests.Patches_over_the_work_cap_are_refused_before_they_are_applied` |
| New: JPEG XL splines | `JxlSplines.cs:309`, `AddTo` | an 81-byte section draws for 28.6 s; only 96 bytes a segment and 4 a row are charged | `JxlLimitsTests.Splines_over_the_work_cap_are_refused_before_they_are_drawn` |
| New: JPEG XL trees | `JxlModularDecoder.cs:388`, `JxlMaTree.cs:59` | a chain of 2,047 splits makes a megapixel cost 4.1 s, against 27 ms for one split | `JxlLimitsTests.A_deep_tree_over_the_work_cap_is_refused` |
| New: JPEG XL transforms | `JxlGroupHeader.Read`, `JxlPalette.InvPalette` | a stream may name 273 transforms; a delta palette with the weighted predictor costs 45 ms a megapixel and channel each time | `JxlLimitsTests.Repeated_transforms_over_the_work_cap_are_refused` |
| JPEG XL tree bytes | `JxlMaTree.cs:60` | `NodeBytes` is 32, the node is about 40 | `JxlLimitsTests`: the constant equals `Unsafe.SizeOf<JxlTreeNode>()` |
| JPEG XL worst seed | `JxlDecodeTargetTests.cs:175` | the deadline is 4 minutes, libFuzzer's own timeout | the test itself, at 30 s after D1 |
| 5 WIC sizes | `WicColorProfile.cs:63`, `WicMetadataBlocks.cs:334` | a `uint` length from the file goes straight to `new byte[]` | new `WicMetadataLimitTests` (Windows) |
| 5 WIC sink | `WicDecoder.cs:51` | `DecodeToSink` has test callers only | builds after the removal |
| 6, 9 DCP | `DcpReader.cs`, `CameraProfileStore.cs:383`, `:435` | no token | `DcpReaderTests`: a cancelled token throws |
| New: PSD token | `PsdReader`, `PsdChannelData`, `PsdRle`, `PsdCodec` | no token inside; `DocumentManager.Open.cs:247` passes none | new `PsdCancellationTests` |
| New: PSD channels | `PsdLayerImporter.BuildRaster` | a repeated channel id rents another whole plane and loses the first; up to 65,535 a layer | new `PsdMalformedTests.A_repeated_channel_is_refused` |
| New: DFP profile | `DfpReader.cs`, about 201 | an unreadable embedded profile entry is dropped with no warning | `DfpProfileRoundTripTests` |
| New: DFP chunks | `ZipTileResolver.GetChunk` | one chunk is cached and nothing counts the total: a zip of 67,780 bytes with 40 names over one stream inflates 2,560 MiB in 2.4 s | new `DfpChunkWorkTests` |
| 8 | `Sharpening.cs:216`, `:279` | `Math.Clamp` throws when the bounds cross and passes NaN | `SharpeningTests`, a NaN neighbourhood |
| 11.6, 11.7 | `PngChunkReader.Walk`, `PngCodec.cs:617`, `:672` | one class does three jobs; buffers are rented per frame | `PngCodec` rent count for a 100-frame file |
| 12 | `WebPPushSession.cs:115`, `Vp8Decoder.cs:250`, `WebPCodec.cs:326`, `Vp8LDecoder.cs:59` | time wraps past 2^31 ms; planes outside the hook; hint re-read per key frame; a repeated constant | `WebPAnimEncoderTests`, `WebPDecodeTests` |
| 13.17 | `ServingFormatLimits.MaxSide` | no `ico`, `cur` (256) or `tga` (65,535): fails after decode and resize | `ServeValidationTests` |
| 13.19 | `ServingEncoderTable.cs:80`, `"gif"` 112.5 bytes a pixel | no 2048 by 2048 GIF fits the 256 MiB budget | `ServeBudgetTests`; `EncoderTableTests` moves with the number |
| 13.20 | `AvifPushSession.cs:106` | the track keeps sample 0 to the end | new `AvifPushSessionTests`, a weak reference |
| 13.21 | `ServeBudgetTests.cs:87` | counts a fake codec's calls, not bytes read | the test itself, on a counting `IByteSource` |
| 13.22, 13.23 | `ServingTarget.cs:158`; `ci.yml:789` | every unknown input goes to TGA; no seeds line | `ServingTargetTests` |
| 13.24 | `ci.yml:148` | the concurrency group lacks `windows` and `macos` | `tools/tests/test_workflows.py` |
| 13.25, 27, 28 | `tools/test.sh:42`, `tools/build.sh`, gate 11's `Paths` | 1,800 s default; no core target; `Paths` wider than `Applies` | tool tests |
| 14 | `IccExcludedCaseTests` | eight Adobe RGB cases differ by over 257 of 65,535 at two samples | that test, inverted |
| 15 | `MeasuredPlatform` | the measures run on linux-x64 only | none: see D9 |
| 16 | `IconFile.cs:292` | a PNG entry decodes under the caller's full limits | `IcoDecodeTests` |
| JBIG2 work | `Jbig2` decode limits | 21 KB cost about 71 s of one core at the default limits | none: accepted, owner decision 8 |
| One-bit rows | `TiffSampleRows.SampleOf` | per-pixel expansion; 24 times libtiff | benchmark row |
| Small rows | `ServeBudgetTests.AssertCovers`; `GraphBlockTests.cs:163`, `:176`; `CLAUDE.md:56` | least of five; "retains" measures allocation; five named jobs have no Summary step | reworded tests |

Dropped: row 10 (owner decision 30) and rows 11.11, 11.13, 13.18 and 13.26 (done). Not re-checked: WebP register rows 25, 26, 42, 50, 73 and 84, PNG row 12 (needs Windows) and whether the bench natives' download mirrors may be pruned; parts E and G open with the first two.

### Measured

JIT, Release, medians on a loaded development host, against the wave B snapshot. Ratios to native are the kept results of 2026-12-10 divided by the gain, so they are **expected, not measured**.

| Work | Kept ratio | Now | Prototype | Gain | Largest difference | Expected ratio |
|---|---|---|---|---|---|---|
| `colour.rgb.table16`, 1 MP | 11.46 | 179.1 ms | 21.0 ms | 8.5 | 1 of 65,535 | about 1.4 |
| `resample` bicubic, linear light | 6.87 | 190.8 | 33.3 | 5.7 | 1 of 255, 8 bytes | about 1.2 |
| `colour.rgb.matrix`, 4 MP | 6.74 | 176.9 | 44.0 | 4.0 | none | about 1.7 |
| `resample` Lanczos3 down | 6.57 | 134.1 | 33.7 | 4.0 | 1 of 255, 15 bytes | about 1.6 |
| `resample` Mitchell up | 5.98 | 40.1 | 12.2 | 3.3 | 1 of 255, 63 bytes | about 1.8 |
| `colour.cmyk.table`, 2 MP | 4.24 | 269.2 | 47.8 | 5.6 | 1 of 255, 4 bytes | about 0.8 |
| LZW decode, 12.6 MB | 3.2 to 3.9 | 70.1 | 22.9 | 3.1 | none | about 1.1 to 1.3 |
| One-bit rows, 34.8 MP | 24 | 130.2 (whole decode) | 3.4 (expansion alone) | - | none | unknown |

The table16 prototype and its "now" were timed in different runs; in the prototype's own, more loaded run "now" was 253.8 ms (gain 12.1). The lower gain is used.

JPEG XL: decoding allocates 12.3 to 12.4 times the charged bytes for constant 8-bit frames and costs 60 to 184 CPU ms a megapixel. By extrapolation, today's 2 GiB admits a 42 KB file that costs 47 to 130 s. The other multipliers (splines and tree filter one run each, the rest medians of three or five; patches from the first draft's spike):

| Work | Cost | Charge | At the 2 GiB cap |
|---|---|---|---|
| Frame, RGB | 60 to 184 ms a megapixel | 6 bytes a pixel | 21 to 66 s |
| Patch | 5.5 ms a patch-megapixel | 1 byte a pixel | 12 s |
| Spline | 2.2 to 2.8 ns a drawn pixel | 1 byte a pixel | 5 to 6 s |
| Tree | 2.0 ns a split passed | 1 byte for 4 | 17 s |
| Reference properties, up to 240 a sample | about 1 ns each | 1 byte for 4 | 9 s |
| Delta palette, weighted | 45 ns a sample | 4 bytes | 24 s |
| Other transforms | 0.7 to 11 ns a sample | 1 byte | up to 23 s |
| Tree nodes filtered for each channel of each stream | 34 to 69 ns a node | 4 bytes | 18 to 37 s |

**No legal file of the corpus is refused.** A prototype of the frame, patch, spline and tree charges decoded all 163 JPEG XL files under the default limits. The largest charge is `jpeg-xl-full/progressive` at 64 MiB, 3% of the cap (the first draft gave 189 MiB, which did not reproduce). The corpus uses at most 2 passes, 6 transforms in a stream, 12.9 splits a sample and 0.8 million spline pixels. With every transform of every file charged at 4 bytes, which is more than D1 asks, the largest would be 120 MiB. Under a 64 MiB cap the prototype stopped the 2,047-split tree after 0.5 s and the spline section in 6 ms, before drawing. Small frames cost 0.9 ms each whatever their size, so `MaxFrames` (10,000) already holds them to about 9 s and they need no charge of their own.

That 11 MP file ran out of memory in 14 of 25 runs under a 1 GB process limit, in the loop filters' padded plane copies.

## Design decisions

- **D1 JPEG XL work.** `JxlDecodeBudget` keeps one running total for a decode, in bytes of work, never given back, against `MaxDecompressedBytes`. `ChargeFrame` adds a frame; the new `ChargeWork` adds what a section asks for on top.
  - *Frame:* `max(nominal bytes at the file's depth, P × planes × (2 + max(0, passes − 3)))`. P is the largest of the padded, the upsampled and, when the frame is blended, the image size; planes are 3 (1 for gray modular) plus the extra channels. The pass term is reasoned, not measured: up to 11 passes may each code every coefficient at no bits.
  - *Tree:* after each row, a quarter of the splits passed and reference properties copied beyond 16 a sample; for each channel of a stream, 4 bytes for each node its filter visits beyond the channel's own samples. Without these allowances a legal 268 MP RGBA picture, whose frame charge is the default cap to the byte, would be refused. A refusal comes within one row of the cap. The splits are counted, not bounded by the tree's depth, so a deep tree whose samples leave early is not refused.
  - *Transforms:* from the stream's header, before its channels decode: 4 bytes a sample for each delta palette with the weighted predictor, 1 byte a sample for every other transform past a stream's fourth (a squeeze counts the samples each step writes).
  - One function, `JxlFrameDecoder.DecodedBytes`, gives the frame charge everywhere. `JpegXlCodec.DecodeDisplayed` sums it over the frames up to `request.Frame` before it reads a section or allocates a plane, and passes "already charged" to the frame decoder. `DecodeFrames` cannot know how many frames its sink will take, so it charges the first frame up front and each later one when it is reached, before its sections. The preview and `TryReconstructJpeg` charge their one frame through the same function. `Identify` is unchanged.
  - The prototype charged the tree without the allowances, so more than this, and did not charge transforms; part A runs the final rule over the corpus.
  - At the defaults: 358 MP of RGB in all frames together (715 today), 268 MP of RGBA, 172 RGB frames at 1080p.
- **D2 JPEG XL patches, splines and filters.** `JxlPatches.Read` charges `(XSize + 16) × YSize × (3 + extras) / 3` bytes per position; 16 stands for the cost of a row. `JxlSplines` charges `drawn width + 16` for each row of a segment as it cuts the segments, before `AddTo` draws. Both sit in the frame's global section, so a bomb is refused after that section and before any group section is read. Under the fuzz limits each costs under 0.5 s. `Apply` checks its token per patch. The loop filters reuse one set of padded planes across their passes: `JxlStageBorders.Padded` gains an overload that fills a caller's planes, and the stages' present signatures stay, because the encoder's `JxlSharpnessSearch` and the AOT checks call them.
- **D3 Colour tables.** `ColorTransform.Create` compiles a pipeline of curves, one 3-input grid, curves, matrices and tone curves into: 65,536-entry word tables for the input curves that give the grid position; a grid of four-lane `Vector128<int>` nodes walked as a tetrahedron; one joined single-precision matrix; an encode table. Matrix profiles at 8 bits use a 256-entry decode table and exact level thresholds; `FastTable8` holds 17^4 padded nodes. Any other pipeline keeps the present path. `Create` has no picture size to decide by, so every pipeline that qualifies is compiled, whatever the picture, and one colour gives one result in small and large pictures. The encode tables of the built-in curves are shared; part B measures what `Create` costs (aim: 3 ms at most) and reports it. Tables are read-only afterwards and stay within the 2 MiB a transform that `ColorConvertingSink.MemoryBound` already reserves. `internal bool IsCompiled` tells the tests. Scalar and vector paths give the same bits.
- **D4 Resampling.** Vector decode with premultiply, a 256-entry linear-light table, a horizontal pass with two accumulators over tap pairs, a four-tap vertical pass and a vector encode. The order of summation changes, so **every width and the scalar path take the new order**, or `ResampleSimdTests`' equal-bits rule breaks. `ResamplingSink.MemoryBound` adds the tables.
- **D5 LZW and one-bit rows.** An LZW entry holds its last block of at most 8 bytes, a link to the entry that ends the previous block, its length and its first byte; expansion writes 8 bytes at a time from the end. The resumable contract GIF relies on, both bit orders and the early change stay. Packed 1, 2 and 4-bit gray and palette rows expand through a 256-entry table a byte at a time.
- **D6 Adobe RGB.** The built-in profile takes its RGB to XYZ matrix from the rounded colourants its own written profile stores. The list `excluded` in `icc/cases.json` and in its generator becomes empty, `IccExcludedCaseTests` goes, and the acceptance test that called it asserts the empty list.
- **D7 Format readers.** PSD, DFP and DCP readers take a token and check it per layer, channel, row, tile and directory entry. A PSD layer that repeats a channel id is malformed; lengths over `int.MaxValue` are refused before the cast. A DFP reader takes its bound from the manifest, not from counts a file may inflate: with T the total length of the distinct tile slices the manifest names, one read inflates at most `MaxChunkBytes + 2 T` and never over `FormatReadLimits.MaxDecodedBytes`; a chunk that inflates past the slices naming it plus 64 KiB is refused while it inflates, since the writer leaves no holes; one encoded tile is at most `BytesPerTile + BytesPerTile / 1000 + 64`. A surface's tiles are read in chunk and offset order. Part F proves the factor 2 on the writer's files first. Fixed caps stay (owner decision 30), reached through the internal seam below so that a fuzz run can lower them.
- **D8 Export.** One options record per format, kept immutable with structural equality because `EstimateSizeAsync` keys its cache by it. `ExportService` picks a pixel format from the codec's `EncodeFormats` and swizzles to it: AVIF and HEIC take no BGRA, 16-bit PNM only RGB order. A JPEG XL or JPEG 2000 export of an entirely opaque picture is written without alpha, as the AVIF, HEIC and WebP encoders already do by themselves, so neither has an alpha option. `Bpc16` means 10 bits for AVIF and HEIC, their encoders' default for 16-bit input, and the dialog says "10 bits" (a lossless AVIF: "lossless at 10 bits"); JPEG XL, JPEG 2000 and PNM write 16. An encoder's `ArgumentException` becomes a message in the dialog, for the estimate as for the export. Kinds and property names of today's presets do not change, so old files load; an unknown kind skips that preset alone.
- **D9 Measures.** The memory measures stay on linux-x64, where the meter's numbers were taken, and the row closes as accepted. `AssertCovers` takes the median of five with a stated slack of 128 KiB.
- **D10 GIF in serving.** Part G measures first which of the three rented frames and the palette dictionaries holds the memory. If a 2048 by 2048 GIF cannot fit 256 MiB without changing the output, the row closes with the number documented.
- **D11 Stale comment.** `DecodeLimitsExtensions.cs:8` is hashed by 20 targets over the five integration worktrees together on 2026-12-24, `jpeg2000-decode` included; part J counts again once they are joined. It is corrected only by a change that voids them anyway.

```csharp
// Formats/FormatReadLimits.cs (part F). MaxDecodedBytes counts work over one read: every channel plane and composite
// band of a PSD, every byte a DFP's chunks inflate to. Default: 200,000,000 pixels, 1,000 layers, long.MaxValue.
internal sealed record FormatReadLimits(long MaxCanvasPixels, int MaxLayers, long MaxDecodedBytes)
{
    public static FormatReadLimits Default { get; } =
        new(DocumentLimits.MaxTotalPixels, DocumentLimits.MaxLayers, long.MaxValue);
}

// JxlDecodeBudget (part A): adds to the total ChargeFrame keeps; over the cap, ImageLimitExceededException names what.
public void ChargeWork(long bytes, string what)

// ColorTransform (part B)
internal bool IsCompiled { get; }

// Formats/Export/ExportSettings.cs (part I; the integration's export checks read these)
public sealed record BmpOptions(bool Alpha) : FormatOptions;
public sealed record TgaOptions(bool Alpha, bool Rle) : FormatOptions;
public sealed record PnmOptions(PixelDepthOption Depth, bool Alpha) : FormatOptions;
public sealed record QoiOptions(bool Alpha) : FormatOptions;
public sealed record IcoOptions(IcoSizes Sizes) : FormatOptions;
[Flags] public enum IcoSizes { None = 0, S16 = 1, S24 = 2, S32 = 4, S48 = 8, S64 = 16, S128 = 32, S256 = 64 }
public sealed record AvifOptions(bool Lossless, int Quality, PixelDepthOption Depth) : FormatOptions;
public sealed record HeicOptions(int Quality, PixelDepthOption Depth) : FormatOptions;
public sealed record JpegXlOptions(bool Lossless, double Distance, PixelDepthOption Depth) : FormatOptions;
public sealed record Jpeg2000Options(bool Lossless, double Ratio, PixelDepthOption Depth) : FormatOptions;
```

The option records, `IcoSizes` and `FormatReadLimits` were compiled in a lane with warnings as errors, with their `JsonDerivedType` lines (kinds `bmp`, `tga`, `pnm`, `qoi`, `ico`, `avif`, `heic`, `jxl`, `jpeg2000`): ten presets were saved, loaded back equal, and an unknown kind dropped only its own preset. `ChargeWork` ran in the prototype; `IsCompiled` is a signature only. No contract file is in the checkout, where another commit could take it: parts F and I write theirs from this text. Metadata follows each codec's `MetadataSupport`: ICC, EXIF and XMP for AVIF, HEIC, JPEG XL and JPEG 2000; ICC for BMP; none for ICO, TGA, PNM and QOI, where `WarnIfMetadataCannotBeCarried` already reports it.

### Fuzz targets

| Target | Input | Limits of a run | Seeds |
|---|---|---|---|
| `psd-read` | at most 1 MiB, structure, composite and layers | canvas and layer 1 MP, 64 layers, 64 MiB decoded | built from `PsdCorpusTests`' and `MalformedCorpusTests`' small files |
| `dfp-read` | at most 1 MiB, a zip | canvas 1 MP, 64 layers, 64 MiB inflated | written by `DfpWriter` for one document per layer kind, and `DfpManifestCapTests`' cases |
| `dcp-read` | at most 1 MiB | the reader's own caps | `DcpTestFixtures`, `DcpMalformedCorpusTests` |

Each has a dictionary, a worst-seed test under 10 s, and `Expected` left null so only `FileFormatException` passes. Limits are read when used, not in a static initializer, because the type is instrumented.

## Decisions for the owner

Each is taken as recommended (Owner choice) unless the owner says otherwise.

1. **JPEG XL charge.** 2 bytes a sample (recommended), 1, or 4. With 4, today's bound for 8-bit RGB barely changes; with 2, long 1080p animations over 172 frames need a higher `MaxDecompressedBytes`, and so does an RGBA picture at the 268 MP pixel limit with patches, splines, trees deeper than 16 or more than four transforms, because its frame charge alone fills the cap.
2. **Rounding.** Accept that some 8-bit resampled and colour-converted samples move by one level, and 16-bit ones by one of 65,535. Recommended: without it the 2 times bound is out of reach.
3. **Adobe RGB** uses the colourants stored in its profile (D6); 16-bit conversions move slightly.
4. **ICO export** writes a chosen set of sizes no larger than the picture. Recommended over one entry, which would refuse any picture over 256 pixels.
5. **`WicDecoder.DecodeToSink`** is removed and its tests use a helper of their own.
6. **`DcpReader.Read`** gains an optional token, a source-compatible public change.
7. **A repeated PSD channel** fails the file rather than keeping one of the two.
8. **JBIG2's bound stays as merged:** about 71 s of one core for the worst file at the default limits, the order of JPEG XL's new bound. Charging two units an arithmetic pixel would halve it and also halve what a call may hold, from about 490 to 245 A4 pages at 600 dpi.
9. **AVIF and HEIC export 16-bit pictures at 10 bits** (recommended: it is the encoders' own default for 16-bit input). AVIF at 12 bits keeps more; that fewer viewers open it is a judgement, not measured here.

## Parts

Step 1 runs side by side; no path is in two parts. Every part adds its tests in the test folder beside its code, works in a lane, and reports measured numbers. "Voids" lists fuzz campaigns; `serving` is voided by A to E and G and is taken once at the end.

- **A JPEG XL bound** (step 1, about 800 lines; voids `jxl-decode`, `jxl-encode`, `jxl-jbrd`, `raw-dng`). Owns, in `Codecs/JpegXl/`: `JpegXlCodec.cs`, `Frames/{JxlDecodeBudget,JxlFrameDecoder,JxlPatches,JxlSplines}.cs`, `Modular/{JxlMaTree,JxlModularDecoder,JxlModularImage,JxlTransform,JxlPalette,JxlSqueeze,JxlModularFrame}.cs`, `VarDct/JxlVarDctFrame.cs`, `Render/{JxlEpfStage,JxlGaborishStage,JxlNoiseStage,JxlUpsamplingStage,JxlStageBorders}.cs`; tests `Codecs/JpegXl/{JxlLimitsTests,JxlBudgetReleaseTests,JxlHandBuilt}.cs`, `Fuzzing/JxlDecodeTargetTests.cs`, `tests/Darkraise.Imaging.Testing/Fuzzing/JxlDecodeTarget.cs`. D1, D2.
- **B Colour** (step 1, about 1,300 lines; voids `icc-profile`). Owns `Imaging/Color/Icc/`, `Color/{ColorTransform,ColorProfile,Matrix3}.cs`; tests `tests/Darkraise.Tests/Imaging/Color/`, `Conformance/{IccConformanceTests,IccExcludedCaseTests}.cs`, `tests/Darkraise.Acceptance.Tests/Imaging/resampling-colour.acceptance.cs`; `conformance/icc/cases.json`, `tools/conformance/icc_generate.py`; new `tests/Darkraise.AotTests/Modules/SimdChecks.ColorTables.cs`. D3, D6. Order: table16, matrix, CMYK.
- **C Resampling** (step 1, about 800 lines; voids `serving` only). Owns `Imaging/Resampling/`, `tests/Darkraise.Tests/Imaging/Resampling/`, `SimdChecks.Resampling.cs`. D4.
- **D TIFF rows and LZW** (step 1, about 550 lines; voids `tiff-decode`, `gif-decode`). Owns `Codecs/Tiff/TiffSampleRows.cs`, `IO/Compression/{LzwDecoder,LzwEncoder,LzwOptions}.cs`; tests `Core.Tests/IO/Compression/LzwTests.cs`, new `Codecs/Tiff/TiffPackedRowsTests.cs`. D5. The encoder is measured against libtiff before it is changed.
- **E PNG, WebP, ICO, sharpening** (step 1, about 600 lines; voids `png-decode`, `bmp-decode`, `ico-decode`, `webp-decode`). Owns `Codecs/Png/{PngChunkReader,PngCodec}.cs`, `Codecs/WebP/{WebPPushSession,Vp8Decoder,Vp8Frame,WebPCodec,Vp8LDecoder}.cs`, `Codecs/Ico/IconFile.cs`, `Develop/Pipeline/Spatial/Sharpening.cs`, `SimdChecks.Detail.cs`, and those classes' tests.
- **F Format readers and fuzz targets** (step 1, about 1,400 lines; voids none). Owns `Formats/Psd/`, `Formats/Dcp/`, `Formats/Dfp/{DfpReader,ZipTileResolver}.cs`, new `Formats/FormatReadLimits.cs`, `Formats/DocumentManager.Open.cs`; new `Fuzzing/{PsdRead,DfpRead,DcpRead}Target.cs` with their tests and `tests/assets/verification/fuzz/{psd-read,dfp-read,dcp-read}/`; the `Psd*`, `Dfp*`, `Dcp*` and `Malformed*` tests of `Imaging/Formats`. D7.
- **G Serving and measures** (step 1, about 450 lines; voids `avif-decode`, `avif-encode`, `gif-decode`, `heic-encode`). Owns `Imaging/Serving/{ServingFormatLimits,ServingEncoderTable}.cs`, `Codecs/Avif/AvifPushSession.cs`, `Codecs/Gif/{GifPushSession,GifEncoder}.cs`, `Fuzzing/ServingTarget.cs` with `ServingTargetTests.cs`, `tests/Darkraise.Tests/Imaging/Serving/`, `Codecs/Avif/AvifPushSessionTests.cs`, `Codecs/Gif/GifEncode*Tests.cs`, `Core.Tests/Git/GraphBlockTests.cs`, `tools/{test,build}.sh` and their tool tests. D9, D10.
- **H WIC** (step 1, about 300 lines; needs `windows=true`). Owns `src/Darkraise.Win32UI/Imaging/Wic/` and, in `tests/Darkraise.Win32UI.Tests/Imaging/Formats`, `Wic*Tests.cs`, `WicDecoderTestExtensions.cs`, `Png/PngWicParityTests.cs`, `Bmp/BmpWicParityTests.cs`, `GifWicParityTests.cs`, `ExportServiceJpegTests.cs`. Row 5: both sizes against `MaxMetadataBytes`.
- **I Engine export** (step 1, about 1,500 lines; the editor suite needs `windows=true`). Owns `Formats/Export/`, `src/Darkraise.Imaging.Editor/Dialogs/Export*.cs`, `Ports/{ExportServiceAdapter,DevelopedExportPort,IExportPort}.cs`, `tests/Darkraise.Imaging.Editor.Testing/Fakes/FakeExportPort.cs`; tests `Imaging/Formats/{Export*,SystemCodecExport,BuiltInCodecOpen,RegistryOpenPortable,SimpleFormatsOpen}Tests.cs`, the editor's `Dialogs/*Export*` and `Ports/ExportPortTests.cs`, and `tests/Darkraise.Win32UI.Tests/Imaging/{Codecs/RegistryExport,Formats/ExportProfileWindows,Formats/MetadataPreserve,Formats/ExportGolden}Tests.cs`. D8. Opens one file each of AVIF, HEIC, JPEG XL, JBIG2 and JPEG 2000 through `DocumentManager`. Adds PackBits to the TIFF pane. Commits a preset file written by today's build as a fixture before it changes anything.
- **J Integration** (step 2, about 500 lines). Owns every shared file: `register.json`, `tolerances.json`, `FuzzTargets.cs`, `PngDecodeTargetTests.cs` (`Ids`), `fuzz-harness.acceptance.cs`, `DecodeLimitsExtensions.cs` (D11), `ci.yml` (seed lines for the three targets and `serving`, the concurrency group), `rows.json` with new rows for TIFF LZW, one-bit TIFF and JPEG XL decode, the SIMD check registry, `docs/dforge/gates.md` (gate 11), `Imaging/README.md`, `CLAUDE.md`, `CHANGELOG.md`, the programme plan's open items. Then the campaigns, once, on the final code.

At most six agents at a time: A, B, C, D, F and I first; E, G and H, the short ones, as places free up. Builds go one at a time.

## Acceptance

- A1 (asked 1): each row's named test fails on the old code and passes; the dropped rows are listed above.
- A2 (asked 2): a `bench=true` run shows every `resample.*` and `colour.*` row at 2.0 or less, and records the new TIFF and JPEG XL rows. The bench decides, not the prototypes' numbers.
- A3 (asked 2): `ResampleSimdTests`, `IccConformanceTests` and the AOT SIMD checks pass at the scalar, 128 and 256-bit widths, with no tolerance raised; every ICC case whose pipeline qualifies asserts that it ran compiled, and the same colours give the same samples in a small and a large picture.
- A4 (asked 3): a counting source proves when each bomb is refused. Small frames: before any section is read. Patches and splines: after the frame's global section, before any group section and before anything is drawn. Deep trees: within one row of the cap. Repeated transforms: before the stream's channels decode. `DecodeFrames` under a cap that the whole file exceeds succeeds when its sink stops after two frames, and otherwise fails at the frame that passes the cap with that frame's sections unread. Every conformance file still decodes under the default limits.
- A5 (asked 4): `psd-read`, `dfp-read` and `dcp-read` are registered, replay their seeds, and have a clean 61-minute campaign. The 24 CPU-hours of R3 are cumulative (owner decision 30).
- A6 (asked 5): no ICC case is excluded and the tolerance is unchanged.
- A7 (asked 6): a new `ExportFormatsTests` exports each of the nine formats and opens it again on Linux at each depth the dialog offers, and `Identify` reports the coded depth of D8 and no alpha for an opaque JPEG XL or JPEG 2000; the preset fixture loads unchanged; a registry without WIC does the same on Windows.
- A8 (asked 6): the dialog lists every format with its options, looked at in a capture of the editor.
- A9: opening a cancelled PSD, DFP or DCP stops within one row, tile or entry.

## Gates

- 1, 2, 3, 12 and 14: always. 7: parts A, E, F, G, H. 8: the new public option records. 13: the scenes, since core changes. 4, 6: the nightly sweep. 5, 15, 16: the push run.
- `windows=true`: parts H and I, PNG row 12 and `ExportGoldenTests`, whose hashes move if a conversion or resize is in them.
- **Order at the end:** campaigns before the last push. Part E voids `png-decode`, and the push run is red until that campaign is taken.
- Campaigns, one batch of 18: `jxl-decode`, `jxl-encode`, `jxl-jbrd`, `raw-dng`, `icc-profile`, `tiff-decode`, `gif-decode`, `png-decode`, `bmp-decode`, `ico-decode`, `webp-decode`, `avif-decode`, `avif-encode`, `heic-encode`, `serving`, `psd-read`, `dfp-read`, `dcp-read`. The voids were computed from each target's source list over the five integration worktrees; part J computes them again on the joined branch.
- 18: the export dialog, by capture. 10 and 17: not called for.

## Out of scope

Encoder speed of WebP, GIF and AVIF; WIC fuzzing and the DCP, DFP and sniffing readers' fixed caps (owner decision 30); XML documentation of `Imaging/Formats` (wave N); JPEG XL's bound on live bytes, which already counts every plane.

## Log

- 2026-12-24: designed from the code of `feat/imaging-wave-b` and four worktrees, all read only. The prototypes ran in a scratch lane and are not kept; D3 to D5 describe what they did.
- 2026-12-24: a critic's 16 findings, each checked in the code or by a run. All were right; the plan now holds: splines, tree depth and the paths part A needs (D1, D2); no size rule for colour tables, which `Create` could not apply (D3); JBIG2's bound (owner decision 8); a DFP bound from the manifest (D7); the ICC list, generator and acceptance test in part B; the voided campaigns, 18 for 14; A4 and `DecodeFrames` stated for what a decoder can know; the default of `FormatReadLimits`; the GIF number's file; alpha and depth of the new exports; `FakeExportPort`; D11's count.
- 2026-12-24: found while checking: repeated transforms multiply the cost of a JPEG XL stream too, so D1 charges them.
- 2026-12-24: refused: AVIF at 12 bits for `Bpc16`, as the critic proposed, because 10 is the encoder's default and fewer viewers are expected to open 12 (owner decision 9); a double charge for JBIG2, because it halves legal calls for a bound of the same order as JPEG XL's (owner decision 8).
- 2026-12-26: parts E to I built. Part E dropped: the WebP time wrap (correct modulo 2^32), the alpha hint's second read (one byte a key frame), the repeated constant in `Vp8LDecoder`, splitting `PngChunkReader`'s walk and the PNG rents a frame, and the icon limit on shared bytes, which the directory walk covers.
- 2026-12-26: part F. A `.dfp` with an unknown node or a damaged manifest failed with untyped exceptions; both crash inputs are kept as repro files. The `dfp-read` target lends one engine to 256 runs, which made it 80 times faster. Not covered: a host's own raw decoder.
- 2026-12-26: part G. The GIF encoder keeps 42 bytes a pixel, measured; 288 encodes are byte-identical to the old encoder's. Dropped: the AVIF sample at 0, the TGA hint of the serving target, `tools/test.sh`'s 1,800 s, gate 11's `Paths` and the rename in `GraphBlockTests`.
- 2026-12-26: part H builds here; its WIC tests run only on Windows, in the one CI run at the end (owner rule of this day).
- 2026-12-26: found in part I: export and Image Size made the border of an opaque picture see-through, because the resampler counted what lies beyond it as transparent. Fixed for both; Free Transform still fades its edges, by design, and Nearest on a sub-layer of odd size may leave its last column transparent (open).
- 2026-12-26: D11 is left alone: a change to `DecodeLimitsExtensions.cs` still voids campaigns that hold (`heic-decode`, `jpeg2000-decode`, `metadata-read`).
- 2026-12-26: A2 met on the dev host: `resample.*` 1.56 to 1.74, `colour.*` 0.68 to 1.71. New rows: `jxl.decode.lossless` 2.01, `jxl.decode.d1` 4.57, `tiff.decode.lzw` 2.57, `tiff.decode.onebit` 4.35 (24 before part D). Open: the speed of JPEG XL's lossy decode.
