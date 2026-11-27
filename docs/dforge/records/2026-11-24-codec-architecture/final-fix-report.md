# Final fix report — codec-architecture (fix range 5e6ab87d..03471066; re-review range 371308f1..03471066 includes QA's 69de989a, 5e6ab87d)

One list (external round skipped), so every finding was triaged here. Reproduction: each fixed code finding was checked by reading the cited code at 371308f1 (all matched); the new tests below fail without the fix by construction (each asserts the refused or kept behaviour the finding names).

## Fixed
- [opus I2 + lens:silent-failures I1] IPTC lost across .dfp save/open — 5a73a5e0: DfpWriter writes metadata/iptc.bin, DfpReader reads it (FormatCaps.IptcBlockBytes 16 MiB); stale carrier comment replaced. Test: DfpIptcRoundTripTests.IptcBin_IsReadBackAndWrittenAgain.
- [opus I4 + lens:silent-failures I3 + lens:security minor + lens:type-design minor] Format/Options mismatch and unknown or missing preset format — 123c7bb3: ExportSettings checks Format against ExportSettings.FormatIdOf(Options) on construction, ExportService re-checks before encoding (covers `with`), ExportPresetStore.Load treats ArgumentException as a corrupt file. Supersedes the Task 25 ruling that a mismatched pair encodes with defaults. Tests: ExportPresetStoreTests.Load_AFormatTheOptionsDoNotMatch_ReturnsEmpty_WithoutThrowing (jpg / missing / gif+png), Settings_RefuseAFormatTheOptionsAreNotFor.
- [lens:security I1] PNG sink Begin before plausibility — 6581cf8d: Decode refuses compressed bytes < raw/1032 before sink.Begin for every PNG (was interlaced only, after Begin). Test: PngCodecDecodeTests.ImageDataTooSmallForTheDeclaredSize_FailsBeforeTheSinkBegins (both interlace modes; sink header null, no buffer > 64 KiB). PngDecoderTests.Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSinkBeforeAnyRowIsRead re-pointed to a 40,000x1 header with incompressible data so the sink, not the new check, still refuses (assertion unchanged).
- [lens:security I2 + lens:lang-csharp minor] chunk-length-sized buffers — 6581cf8d: CrcMatches folds 64 KiB slices (Crc32.Update made internal-public on the internal class); IHDR length 13 and PLTE length checked before allocating; duplicate PLTE CRC-checked without allocating; duplicate tRNS/eXIf/iCCP and metadata chunks over 16 MiB skipped before allocating.
- [opus m5 = Task 13 deferred] interlaced token once per pass — 6581cf8d: checked every 256 rows inside each Adam7 pass.
- [opus m6] checked overflow → OverflowException — 6581cf8d: even-row buffer size computed in long, ImageLimitExceededException past Array.MaxLength.
- [lens:test-quality I1] MaxDecompressedBytes untested — 6581cf8d: PngCodecDecodeTests.DecompressedSizeOverTheLimit_FailsBeforeAllocating.
- [opus m11] region early stop unpinned — 6581cf8d: PngCodecDecodeTests.ARegionAboveTruncatedImageData_DecodesWithoutReadingFurther (removing LastRow makes the region decode reach the truncation and throw).
- [lens:test-quality I3] TIFF sniff tests non-discriminating — b19724e1: both now also assert the registry names the file as tiff (CodecUnavailableException containing "tiff"); unused engines dropped. BmpCodecTests double decode removed.
- [lens:test-quality minor] ByteSourceTests release check inert on Linux — 88cd0186: exclusive FileShare.None open after Dispose (flock on Unix).
- [lens:lang-csharp] SeekableStreamSource past-end seek — 88cd0186: empty read returns 0 before seeking. FileSource handle leak on GetLength failure — 88cd0186.
- [lens:type-design] CodecRegistry.Codecs castable array — 88cd0186: Array.AsReadOnly. CodecRegistryBuilder.Add enforces SniffLength 0-4096 — 88cd0186.
- [lens:lang-csharp] GifCodec token once per frame — 88cd0186: checked every 256 rows of the frame copy and before LZW (quantise and LZW of one frame stay uninterruptible: partial).
- [lens:security minor] pooled PixelBuffer not cleared — 88cd0186: Allocate clears each rented plane.
- [lens:silent-failures minor] ScmlUpdate catch hides CodecFaultException — 88cd0186: CodecFaultException now propagates.
- [opus I3] CHANGELOG ChromaSubsampling/TiffCompression namespaces — 03471066 (and the codec Breaking entry gains the moves, the ExportSettings refusal and the iptc.bin entry).
- [opus m9 = Task 31 discovered] AddWindowsCodecs summary — 03471066. [lens:docs-comments] editor README unwrapped set, WicDecoder IRasterSink comment, WicMetadata.HasAnyBlocks (no caller, carrier doc) deleted, BMP RLE comment — 03471066.

## REJECTED
- REJECTED: [opus I1] Windows-only code never run; and [qa] A1, A4, A10, A14, A19 cannot-test: no-surface — not reproducible on this Linux host; owner ruling keeps CI off (billing). Carried to finishing as the open gap: run ci.yml (core, win32ui, editor) and the macOS leg before release.
- REJECTED: [lens:silent-failures I2] WIC TryAdd results ignored — Windows-only, unverifiable here; spec §3.6 defines export.metadata-not-carried from the codec's MetadataSupport, which this follows. Recorded for the Windows CI run (RegistryExportTests arbitrates).
- REJECTED: [lens:silent-failures minor] NormaliseExif drops an EXIF block without a TIFF header — spec Decision (Task 19 ruling): the boundary strips to the byte-order mark; a block without one is not EXIF. Unverifiable WIC form, same CI gap.
- REJECTED: [lens:silent-failures minor] CodecFaultException message/ArgumentException wrapping — A21 requires every exception except the four families be wrapped with the original as inner; the inner carries the message.
- REJECTED: [lens:silent-failures minor] encoder options of the wrong type / ICC ignored — wrong type now refused at ExportSettings (fixed above for the engine path); ImageMetadata.IccProfile stays per spec §3.6 ("embedding the document's profile on export belongs to the colour epic (R32)").
- REJECTED: [lens:security minor] PNG chunk walk has no token / chunk cap — the walk is bounded by MaxInputBytes and now allocates nothing per skipped chunk; Read takes no token by contract (Identify/Decode check before and after). Residual: a 2 GiB file of empty IDATs grows the segment list.
- REJECTED: [lens:security minor] BMP RLE whole-stream buffer — pre-existing (the old reader held the whole file), bounded by MaxInputBytes; comment corrected.
- REJECTED: [opus m7] decode resolves Find(id) not the sniffing codec — spec §3.5 states this resolution; a spec issue for a later epic.
- REJECTED: [opus m8] DfpReader.BareExif compat branch — plan Task 23 Step 3 requires it.
- REJECTED: [lens:test-quality I2] PngCodecDecodeTests oracle duplicates — they are A3's comparisons the plan placed (Task 28: the A3 oracle mutation kills them).
- REJECTED: [lens:test-quality minor] pinned encode SHA-256 — plan Task 28 pins the hash.
- REJECTED: [lens:test-quality minor] WIC MaxFrames/MaxInputBytes untested, RegistryOpenTests CMYK colour — Windows-only, CI gap.

## Verification
- Whole slnx Release build with EnableWindowsTargeting: 0 warnings, 0 errors.
- Focused (PngCodecDecode, DfpIptcRoundTrip, ExportPresetStore, DocumentFormatSniffer, BmpCodec, ByteSource, PngChunkReader, PngDecoder, CodecRegistry*, GifCodec, CodecArchitectureAcceptance, Scml*, Export*): 936 tests, 1 failed (PngDecoderTests sink-refusal test, re-pointed as above), then PngDecoderTests 93/93.
- Full portable suite on 03471066 tree: 9409 tests, 7 failed — 4 local baseline (GitInteractiveRebase, GitDiff, ColorRows MaxAndMin, AnimCorpusIndex) and 3 RestClientBodyTimeoutTests cases; RestClientBodyTimeoutTests rerun 42/42 (load-flaky, A11).
