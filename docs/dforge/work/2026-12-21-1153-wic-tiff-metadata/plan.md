# WIC TIFF metadata through the portable module

**Asked:** 1. "WicTiffCodec reads EXIF/XMP/IPTC with core's MetadataReader" 2. "and after the WIC pixel encode writes them with MetadataWriter (entry by entry, since the TIFF image directory doubles as EXIF IFD0)" 3. "Works on every Windows build": the four TIFF metadata tests of the Win32UI suite pass on the hosted Windows runners ("take on the 12 Win32UI failures", 2026-12-21)
**Panel:** requirements, design, feasibility, verification, then design and verification again; judge Opus; 20 confirmed and fixed, 0 refuted
**Approved:** 2026-12-22
**Branch:** feat/win32ui-windows-test-fixes
**Closed:** 2026-12-22 — the owner accepted the verify report; the Windows dispatch's A3 timing failure and data-selection cut are accepted as outside this work

## What reading the code found

- No design: the owner chose the approach in the session of 2026-12-21, from a diagnostic run on `windows-2025-vs2026` (Windows NT 10.0.26100).
- The failing tests, red in every hosted Windows run since at least 2026-12-06: `WicEncodeCodecTests.Metadata_IsWrittenAndOrientationReplaced(tiff)`, `CodecArchitectureAcceptanceTests.a14_a_jpeg_or_tiff_export_keeps_exif_xmp_and_iptc(tiff)`, `MetadataPreserveTests.Export_ToADifferentContainer_StillPreserves`, `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, Preserve)`. `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, StripAll)` passes and asserts no EXIF, XMP or IPTC.
- Encode: `WicTiffCodec.EncodeFrame` calls `WicEncoder.EncodeWithBlocks`, which adds EXIF as an IFD metadata writer, XMP and IPTC through `WicMetadataBlocks.Write`/`WriteIptc`, and writes tag 274 only when EXIF was passed or the orientation is not 1. On the runner the TIFF keeps only the encoder's 17 baseline tags (254, 256-259, 262, 273, 274, 277-279, 282-284, 296, 317, 338); the EXIF entries, XMP and IPTC are gone; the query-written orientation survives.
- Read: `WicCodec.Describe` takes `WicMetadataBlocks.Read`; for a TIFF WIC serialises IFD0 with no TIFF header, so `NormaliseExif` drops it and `Identify` reports no EXIF.
- JPEG through WIC is correct on the runner (EXIF, XMP and IPTC round-trip byte for byte); its behaviour does not change.
- Reusable in core, all public: `MetadataReader.Read(source).ToBlocks()` gives a TIFF's EXIF laid out without `TiffContainer.ImageDataTags`, the block tags and SubIFDs (`TiffContainer.LayOut`, never null for a TIFF that parses: a metadata-free WIC file gives IFD0 [282, 283, 296]), its XMP (tag 700) and IPTC-IIM (tag 33723, with the LONG type's zero padding); `MetadataReader.Parse(ImageMetadata)`; `MetadataWriter.Rewrite` edits a TIFF append-only, keeping unchanged entries and strips where they are; `MetadataEdit.SetExifEntry(ifd, tag, type, count, bigEndianValue)` creates a missing directory and its pointer. The panel's reviewer ran hand-built TIFFs through the built `Darkraise.dll` on this host: tags 700 and 33723 set as IFD0 entries come back byte-exact on a little-endian file, and strip tags, strip bytes and an out-of-line StripOffsets stay put.
- Limits: `MetadataEdit` has no whole-block EXIF or IPTC operation; `SetIptc` writes through `IptcData.ToBytes`, which adds dataset 1:90, while `RegistryExportTests` compares IPTC bytes exactly. `Darkraise` grants no internals to `Darkraise.Win32UI`. `ExifEntry.InByteOrder` converts only between differing orders.
- The document opener reads TIFF metadata through the module itself (`DocumentManager.Open.cs` `ReadModuleMetadata`), not through the codec's `ImageInfo`.
- Win32UI test classes that touch no Windows library run on the Linux dev host (`dotnet <dll> --filter-class`); WIC tests run only in a `windows=true` dispatch. Core metadata tests (`tests/Darkraise.Tests/Imaging/Metadata/TiffRewriteTests.cs`) run in every push run.

## Design decisions

- D1 Reading: `WicTiffCodec` takes EXIF, XMP and IPTC from `internal static ImageMetadata ReadTiffBlocks(ReadOnlyMemory<byte> file)` (beside `NormaliseExif`, so tests reach it without WIC), through a `private protected virtual ImageMetadata ReadBlocks(byte[] file, WicImage image)` on `WicCodec` whose default keeps today's WIC blocks. ICC and orientation stay WIC's.
  - "No EXIF": the laid-out block counts as absent when it has no Exif, GPS or Interop directory and its IFD0 holds no tag outside {282, 283, 296} (resolution, which every WIC TIFF carries); orientation counts as metadata.
  - IPTC: cut to the IIM's own length only when a walk of the datasets (standard and extended lengths) ends with nothing after it but fewer than four zero bytes; any other block is returned as stored.
  - A read that throws `MalformedFileException`, `ImageLimitExceededException` or `UnsupportedFormatException` gives no blocks, as WIC's best-effort read does.
  - Why: the module already parses TIFF metadata on every system; a header added to WIC's bare IFD would still depend on WIC's serialiser.
- D2 Orientation: `WicEncoder.EncodeWithBlocks` takes the decision to stamp tag 274 from a `bool stampOrientation` argument instead of `exif is not null`; `WicJpegCodec` passes `metadata?.Exif is not null` (unchanged behaviour), `WicTiffCodec` the same while passing no blocks. So an upright export with EXIF gets 274 = 1, and a StripAll export gets none and reads back with no EXIF under D1's rule.
- D3 Writing: after the WIC encode, `TiffMetadataEmbedder.Embed(byte[] tiff, ImageMetadata blocks)` (internal, `src/Darkraise.Win32UI/Imaging/Codecs/`) rewrites the file once with `MetadataWriter.Rewrite` (`CancellationToken.None`: one in-memory rewrite of the file just encoded) and one `MetadataEdit`:
  - EXIF: parsed leniently with `MetadataReader.Parse`. IFD0 goes into the output's image directory, so only an allowlist of descriptive tags is carried from it: 269 DocumentName, 270 ImageDescription, 271 Make, 272 Model, 282 XResolution, 283 YResolution, 285 PageName, 296 ResolutionUnit, 305 Software, 306 DateTime, 315 Artist, 316 HostComputer, 318 WhitePoint, 319 PrimaryChromaticities, 529 YCbCrCoefficients, 531 YCbCrPositioning, 532 ReferenceBlackWhite, 18246 Rating, 18249 RatingPercent, 33432 Copyright, 40091-40095 the Windows XP title, comment, author, keywords and subject. Every other IFD0 tag stays out: decode-affecting ones such as FillOrder (266), the image-data tags, DNGVersion (50706), ImageSourceData (37724), orientation (274: the encoder's value stands), the pointer tags and the block tags (700, 33723, 34377, 34675). Every entry of the Exif, GPS and Interop directories is carried (they do not describe the pixels), except the maker note (decision 1). IFD1 is never carried (in a TIFF the next IFD is a page). Values are turned big-endian per element (2, 4 or 8 bytes; rationals as two 4-byte halves). Not carried either: deferred entries (over `MaxLoadedValueBytes`); entries of a type the module does not size (Exif 3.0's UTF-8 type 129 among them), whose value field is an offset into the source; and, when the block's byte order differs from the file's, UNDEFINED values whose content follows the block's order (CFAPattern 0xA302, a UserComment 0x9286 starting `UNICODE\0`). A block that does not parse contributes nothing.
  - XMP: `SetExifEntry(Ifd0, 700, BYTE, n, packet)`. IPTC: `SetExifEntry(Ifd0, 33723, LONG, n, iim zero-padded to 4)`, byte-swapped per 4 bytes only when the target file is little-endian, so the writer's conversion lands the bytes unchanged in either order.
  - When `Rewrite` throws, `Embed` returns the pixel-only file: a metadata fault never fails an export (ExportService's rule). `IImageCodec.Encode` has no warning channel, so such a loss (a file WIC has just written failing the rewrite) and an EXIF block that does not parse reach no `ExportResult` warning; for the second, `ExportService.WarnUnreadable`'s "written as stored" is untrue for TIFF. Adding a codec warning channel is outside this plan; the build logs both cases in the plan's Log if a test meets them. No fallback to `SetXmpPacket`/`SetIptc`: if the entry path cannot hold the blocks byte-exact, the build stops for the owner.
  - Memory: `ReadTiffBlocks` and `Embed` read through `ByteSource.FromMemory` over the array they are given (no copy), and the rewrite's `MemoryStream` is sized to the file plus the blocks plus 4 KiB.
  - Should WIC turn out to stamp tag 274 = 1 by itself (phase 3's StripAll result shows it; the hand-built check cannot), the TIFF path removes it with `RemoveExifEntry(Ifd0, 274)` in the same rewrite when it does not stamp.
  - Why entries for XMP and IPTC: byte-exact, which `RegistryExportTests` asks of IPTC; the core test of phase 2 pins the behaviour in the push run.
- D4 `WicMetadataBlocks` and the JPEG path stay as they are.
- Accepted costs: a document opened from a TIFF parses the metadata twice (the codec for `ImageInfo`, the opener for the document), small beside the pixel decode; the opener keeps the module's padded IIM as before, outside this plan.
- Interfaces: `internal static ImageMetadata WicTiffCodec.ReadTiffBlocks(ReadOnlyMemory<byte> file)`; `private protected virtual ImageMetadata WicCodec.ReadBlocks(byte[] file, WicImage image)`; `internal static byte[] TiffMetadataEmbedder.Embed(byte[] tiff, ImageMetadata blocks)`; `WicEncoder.EncodeWithBlocks(..., bool stampOrientation, byte[]? exif, byte[]? xmp, byte[]? iptc)`.
- Out of scope: the portable TIFF codec (wave B); ICC (unchanged and not failing); desktop Windows builds (no runner; the change removes the dependency on WIC's metadata writers, which is what "every Windows build" needs).
- Rules: `CLAUDE.md` (Win32UI conventions, no native import outside `Core/NativeMethods*`, strict analysis, tests never create an HWND), `TreatWarningsAsErrors` in `Darkraise` and `Darkraise.Win32UI`; csharpier at width 130.

## Decisions for the owner

1. The source EXIF's maker note (tag 0x927C) on a TIFF export — owner, 2026-12-22: leave it out, because many maker notes hold offsets counted from the original file's TIFF header, and moved to a new place they point at wrong bytes; the JPEG path keeps it because WIC carries the whole block unchanged.

## Phases

### Phase 1: Read TIFF metadata through the portable reader (done)
Delivers: asked 1 · Changes: `src/Darkraise.Win32UI/Imaging/Codecs/WicCodec.cs`, `WicTiffCodec.cs`, new `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicTiffMetadataReadTests.cs`
- The `ReadBlocks` hook and `ReadTiffBlocks` (D1).
- Tests on hand-built TIFFs, little- and big-endian: descriptive and Exif-IFD tags come back without strip tags; a file with only 282/283/296 gives no EXIF, one with 274 added gives EXIF; the packet; the IIM at its own length, and an IIM that does not walk cleanly as stored; a broken file gives no blocks.
- Check: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 600 dotnet tests/Darkraise.Win32UI.Tests/bin/Debug/net10.0-windows/Darkraise.Win32UI.Tests.dll --filter-class Darkraise.Imaging.Tests.Codecs.WicTiffMetadataReadTests` passes on the dev host.

### Phase 2: Embed the blocks after the WIC encode (done)
Delivers: asked 2 · Changes: new `src/Darkraise.Win32UI/Imaging/Codecs/TiffMetadataEmbedder.cs`, `WicTiffCodec.cs`, `WicJpegCodec.cs`, `src/Darkraise.Win32UI/Imaging/Wic/WicEncoder.cs`, new `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/TiffMetadataEmbedderTests.cs`, `tests/Darkraise.Tests/Imaging/Metadata/TiffRewriteTests.cs`, `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicEncodeCodecTests.cs`
- `stampOrientation` (D2); `TiffMetadataEmbedder` and the TIFF encode path (D3).
- Core test in `TiffRewriteTests`: tags 700 and 33723 set through `SetExifEntry` on a TIFF's IFD0 read back byte-exact through `MetadataReader.Read(...).ToBlocks()`, in both byte orders, strips unchanged.
- Embedder tests on the hand-built TIFFs, both orders: allowlisted IFD0 entries and Exif and GPS entries from a little- and a big-endian block arrive with their values; strip tags and strip bytes unchanged; orientation keeps the file's value; IFD1, the maker note, the image-data tags and a source IFD0 holding FillOrder, DNGVersion and ImageSourceData are not carried; an entry of type 129 and, from a big-endian block, CFAPattern are not carried; XMP and IPTC read back byte-exact through `ReadTiffBlocks`; no metadata leaves the file unchanged; a block that does not parse and a file `Rewrite` refuses give the file unchanged.
- Windows test in `WicEncodeCodecTests`: `Tiff_WithMetadata_RoundTripsBitExactly` over 8 and 16 bits and every `TiffCompression`, with EXIF, XMP and IPTC: decoded pixels equal the source, and both `Identify` and the `ImageInfo` that `Decode` returns report the three blocks.
- Check: on the dev host, the Win32UI class `Darkraise.Imaging.Tests.Codecs.TiffMetadataEmbedderTests` (command as phase 1, the FillOrder case keeping its output under `evidence/`, which `python3 -I -c` with Pillow decodes to the source's pixels) and `timeout 1500 tools/test.sh --project core "FullyQualifiedName~TiffRewriteTests"` pass.

### Phase 3: Prove it on the hosted Windows runner (done)
Delivers: asked 3 · Changes: none, or what the run's failures need
- Push the branch (`ALLOW_PUSH=1`, a `feat/**` branch) and run `tools/ci-dispatch.sh windows=true`; download `test-results` with `gh run download <run> -n test-results`.
- Check: a TRX parse of the run's `win32ui/win32ui.trx` shows outcome `Passed` for each of the four tests above, `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, StripAll)`, `Tiff_WithMetadata_RoundTripsBitExactly` and phases 1-2's classes, each by name, and no `Failed` result at all (baseline run 50723171732 failed only the four and its temporary `WicTiffDiagnosticTests`).

## Sessions

Session 1: phases 1-3 · Session 2: Verify — each ends with a handoff note

## Acceptance

- A1 (asked 1): a TIFF's EXIF, XMP and IPTC come from the portable reader, and a metadata-free TIFF reports none — test `WicTiffMetadataReadTests` on the dev host; in the Windows run `WicEncodeCodecTests.Metadata_IsWrittenAndOrientationReplaced(tiff)` and `RegistryExportTests.JpegAndTiff_KeepExifXmpAndIptc(tiff, StripAll)`.
- A2 (asked 2): the blocks are written entry by entry after the WIC encode with the pixels unchanged — tests `TiffMetadataEmbedderTests` and `TiffRewriteTests` on the dev host; `Tiff_WithMetadata_RoundTripsBitExactly` in the Windows run.
- A3 (asked 3): the four named tests pass in a `windows=true` dispatch on `windows-latest`, and its `win32ui.trx` has no failed result (baseline run 50723171732 failed only the four and the temporary diagnostic) — the run's TRX.

## Gates

- Build: `systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- timeout 1500 dotnet build tests/Darkraise.Win32UI.Tests/Darkraise.Win32UI.Tests.csproj -c Debug -m:2 -nodeReuse:false` with no error or warning — budget 1500 s
- Warnings: `tools/warnings.sh win32ui src/Darkraise.Win32UI/Imaging` adds none — budget 600 s
- Ratchet held (gate 12): `python3 tools/gates/ratchet_held.py --base master` — budget 60 s
- On CI: the push run of the branch (core and tool suites, gates 15 and 16) — budget 1200 s; the `windows=true` dispatch of phase 3 — budget 3000 s.
- Known: the baseline Windows dispatch also failed `Darkraise.Tests.Testing.Running.TimeoutTests.A_body_that_never_stops_is_marked_timed_out_and_names_the_end` once (core, a timing flake that passed in the publish run).

## Log
- 2026-12-22: the owner approved the plan and ruled decision 1: the maker note is left out of a TIFF export.
- 2026-12-22: built in this session with the owner, not as an auto run, because phase 3 needs a push. Owner's files: none (`.superpowers/` is session state).
- 2026-12-22: phase 1 adds one file the plan does not name, `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/HandBuiltTiff.cs`: the TIFF builder that the test classes of phases 1 and 2 share. csharpier also rewrapped the lines of `WicCodec.cs` that were over 130 characters.
- 2026-12-22: `ReadBlocks` and `ReadTiffBlocks` also take the caller's `DecodeLimits` and cancellation token (D1 has neither): an automated review of the phase 1 commit found that the read ignored `DecodeLimits.MaxMetadataBytes`. That cap now bounds the module's block and total limits, and what passes it is left out, as D1's best-effort rule says.
- 2026-12-22: D3's rule on UNDEFINED values in the block's byte order names CFAPattern and a `UNICODE` UserComment. It is applied to the other tags of the same structure too: OECF, SpatialFrequencyResponse, DeviceSettingDescription, SourceExposureTimesOfCompositeImage and any value starting `UNICODE\0` (the GPS text tags). Entries typed IFD or IFD8 are not carried, because their value is an offset into the source.
- 2026-12-22: XMP is added before IPTC in one edit, and an output over the largest array comes back without metadata, like any other failed rewrite.
- 2026-12-22: phase 3, Windows run 50890179223 on 0d4de57: `win32ui.trx` has 17,222 passed, 6 not executed and no failed result; the four tests, the StripAll case, the six `Tiff_WithMetadata_RoundTripsBitExactly` cases and the classes of phases 1 and 2 passed by name (`evidence/windows-run-50890179223.txt`). The StripAll case reads back with no EXIF, so WIC does not stamp tag 274 by itself and D3's `RemoveExifEntry` step is not needed.
- 2026-12-22: that run is not green as a whole: `DataAotTestAppAcceptanceTests.A3_an_announcement_with_problems_…` (core) failed because an empty body took 0.82 s against the test's 300 ms limit (2 ms in run 50723171732), and `data-selection` hit its 12-minute limit (it passed in the push run). Neither touches this work.
- 2026-12-22: push run 50890143538 on 0d4de57 is green on its second attempt. The first lost `data-sample` (the SQL Server 2025 container crashed at start), `data-aot (sqlserver-2025)` (the 12-minute limit) and `serving-memory` (`EncoderTableTests` row `avif-q0-49-s9`: 19.477 working bytes per pixel against 19.25), and all three passed when rerun with no change.
