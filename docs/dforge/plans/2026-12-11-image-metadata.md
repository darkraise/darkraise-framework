# Image Metadata Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the portable `Darkraise.Imaging.Metadata` module that reads and rewrites EXIF, XMP, IPTC-IIM and ICC in place across JPEG, PNG/APNG, WebP, GIF, TIFF/BigTIFF/DNG and the TIFF raws, HEIF/AVIF and JPEG XL (CR3 and RAF read only), with MWG-reconciled typed properties, and put the engine's open and export and the Export As dialog on it.

**Architecture:** References and the judge come first: ExifTool 13.x, libheif/libavif and libjxl are pinned and wrapped by one judge script (Task 1), and Task 2 is spec §10 step 1, the riskiest-assumption slice, before any module code: Python prototypes grow a camera JPEG's EXIF with the maker note pinned, shift a HEIC's and an AVIF's offsets behind a grown `meta`, and splice one JPEG XL header and ICC stream onto another file's frames, each judged by ExifTool, `heif-dec`/`avifdec` and `djxl`, a miss stopping for the owner; the module's own rewrites repeat those checks in Tasks 19, 22 and 23. The module sits beside Resampling and Color above the codec module, with its own walkers, sniffer and TIFF writer so that no file under `Imaging/Codecs`, `Imaging/Pixels` or `IO/Containers` changes. Blocks (EXIF, IPTC, XMP, the JPEG XL header) are built before the container reads, then the writer, the rewrites, the MWG edits, the engine and dialog, and last the corpora, fuzz targets, NativeAOT checks, documentation and CI evidence.

**Tech Stack:** C# 13 / .NET 10, core BCL only (`System.Xml`, `System.IO.Compression`, `System.Security.Cryptography.MD5`); xUnit v3 in `Darkraise.Tests`; Python 3 generators; ExifTool 13.x (Perl), libheif, libavif, libjxl as references at generation only.

**Spec:** docs/dforge/specs/2026-12-10-image-metadata-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest total is 8 and Tasks 19 to 23 and 25 have risk 3

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

**Plan review:** 2026-12-11 — dforge:judge-opus — executability 14 / coherence 14 / coverage 17 / assumptions 13 (round 2)

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); no project is added under `src/`.
- Module home (spec Ruling 12): `src/Darkraise/Imaging/Metadata`, namespace `Darkraise.Imaging.Metadata`, public types at the folder root, with the internals that span several blocks (`MwgReader`, `MwgSlots`, `MwgWriter`); internals in `Metadata/Exif`, `Metadata/Xmp`, `Metadata/Iptc`, `Metadata/Jxl` and `Metadata/Containers` (internal types only). `Metadata/.editorconfig` makes CS1591 an error.
- Frozen files (Ruling 12): no file under `src/Darkraise/Imaging/Codecs`, `src/Darkraise/Imaging/Pixels` or `src/Darkraise/IO/Containers` changes, `DecodeLimits.cs` included. The module reads through `TiffReader`, `RiffReader`, `IsoBmffReader` and `HeifMeta` unchanged.
- Layering (spec §2): the module may reference `Darkraise.IO` (and its internal `Containers`), `Darkraise.IO.Crc32`, `Darkraise.Imaging.Codecs` (public types and internal helpers such as `ExifOrientation`, unchanged), `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Color` (`ColorProfile` for the ICC summary only), `Darkraise.Imaging.Primitives` and the `FileFormatException` family; never `Documents`, `Formats`, `History`, `Develop`, `Rendering`. The codec module, Resampling and Color reference nothing of it.
- Limits (spec §2): `MaxBlockBytes` 16 MiB, `MaxTotalBytes` 64 MiB, `MaxIfds` 256, `MaxEntriesPerIfd` 4,096, `MaxNestingDepth` 8, `MaxXmpElements` 100,000, `MaxXmpDepth` 64, `MaxIptcDataSets` 10,000, `MaxBoxes` 100,000, `MaxItems` 10,000, `MaxLoadedValueBytes` 1 MiB. Every reader honours them before allocating.
- Lenient reading (Ruling 16): a block that fails or passes a per-block cap (`MaxBlockBytes`, `MaxEntriesPerIfd`, the XMP and IPTC caps) becomes one `MetadataWarning` (kind, container offset, exception type, message) and is absent from the model; a TIFF-family IFD0 over `MaxEntriesPerIfd`, the structural caps (`MaxTotalBytes`, `MaxIfds`, `MaxNestingDepth`, `MaxBoxes`, `MaxItems`), a failure of the locating structure (signature, a TIFF-family IFD0, the HEIF `meta` model) and cancellation throw in both modes; in JPEG, PNG, GIF, WebP and JPEG XL a lenient read keeps the blocks found before a sequence failure and adds one `Container` warning. `MetadataReadOptions.Strict` throws instead of warning.
- Failure types (spec §6): readers and writers fail only with `MalformedFileException`, `ImageLimitExceededException`, `UnsupportedFormatException` (all `FileFormatException`), `NotSupportedException` for refused edits, `OperationCanceledException` for cancellation. Tokens are checked once per IFD, box, segment, chunk, dataset, 4,096 XML nodes and copied buffer.
- Ruling 19: an edit touching a kind whose block did not parse or is incomplete throws `MalformedFileException` naming the block and offset before any byte, except `Remove(MetadataKinds)` of that kind and `MetadataWriteOptions.ReplaceUnreadableBlocks` (recorded in `MetadataWriteResult`). A typed edit touches every kind holding one of its property's slots. XMP forms `rdf:parseType="Literal"`, `rdf:datatype`, `rdf:nodeID`, `rdf:ID`, `rdf:bagID`, `rdf:aboutEach` make a packet unparsed for edits; `rdf:resource` is supported.
- Writes (Rulings 15, 17): the writer validates the whole edit and the source's structure before its first byte; untouched blocks and image data are copied, never decoded; the writer never stamps the current time or a tool name; `Rewrite` never writes to its source.
- XMP parsing: `XmlReader` with `DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersInDocument` from `MaxBlockBytes`, a depth cap; a DTD is `MalformedFileException` and resolves nothing.
- Tests: the module's tests live in `tests/Darkraise.Tests/Imaging/Metadata` (xUnit; never `using Darkraise.Testing;`); conformance theories in `tests/Darkraise.Tests/Imaging/Conformance` with `Category=Conformance`; shared helpers in `tests/Darkraise.Imaging.Testing`; assets only through `VerificationAssets.Path`. Foreign tests (Data, Testing, DontStarve, Git) are never edited.
- References at generation only (spec §8): ExifTool 13.x from its release tarball, version and SHA-256 pinned in `source.json`, run with the host's Perl; `heif-enc`/`heif-dec`, `avifenc`/`avifdec`, `cjxl`/`djxl` and libtiff's tools pinned like the existing recipes; none is needed by a test run. An unpinnable tool stops for the owner.
- Dev host commands: `CAP='systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --'` wraps every raw `dotnet` build, publish or test executable, with `-m:2`, a `timeout` and `--disable-build-servers`; this checkout is a linked worktree, so `dotnet build-server shutdown` is never run (it ends sibling worktrees' build servers; `tools/lib.sh` does the same); `tools/build.sh` and `tools/test.sh` apply the cap and the flag themselves. A filtered run is `tools/test.sh --project core --timeout 900 "<ClassA>|<ClassB>"`. Format C# with the standalone `csharpier format <files>`.
- Windows-only projects (`Darkraise.Win32UI`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Editor` and its tests) are not built on the dev host; a task editing them greps every call site it changes and leaves the proof to the Windows dispatch of Task 31.
- Commits: local, `<type>(<scope>): <subject>`, subject at most 50 characters, no attribution; files under `docs/dforge` need `git add -f`; `.superpowers/` is never staged. Nothing is pushed except the run's branch, with `ALLOW_PUSH=1`, in Task 31; `master` and tags never.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Public API (spec §2, names binding):** `MetadataReader.Read(IByteSource, MetadataReadOptions? = null, CancellationToken = default)` → `MetadataSet`; `MetadataReader.Parse(ImageMetadata, MetadataReadOptions? = null)` → `MetadataSet` with `ContainerId` null. `MetadataSet`: `ContainerId` (`string?`: `jpeg`, `png`, `webp`, `gif`, `tiff`, `heif`, `avif`, `jxl`, `cr3`, `raf`), `Exif` (`ExifData?`), `Xmp` (`XmpPacket?`), `Iptc` (`IptcData?`), `Icc` (`IccBlock?`), `Thumbnails` (`IReadOnlyList<EmbeddedThumbnail>`), `Properties` (`MetadataProperties`, added by Task 17), `Warnings` (`IReadOnlyList<MetadataWarning>`), `ToBlocks()` → `ImageMetadata`. `MetadataWriter.Rewrite(IByteSource, Stream, MetadataEdit, MetadataWriteOptions? = null, CancellationToken = default)` → `MetadataWriteResult`; `MetadataWriter.Apply(ImageMetadata, MetadataEdit, string targetFormatId)` → `ImageMetadata` (no report: a caller that needs placement reads the returned blocks); `MetadataFilter.Apply(ImageMetadata, MetadataScope)` → `ImageMetadata`; `MetadataScope { All, NoLocation, RightsOnly, None }`.
- **Options and results:** `MetadataLimits` (the Global Constraints values, init properties, `Default`), `MetadataReadOptions { Limits, Strict }`, `MetadataWriteOptions { Limits, ReplaceUnreadableBlocks }`, `MetadataKinds` (flags `Exif`, `Xmp`, `Iptc`, `Icc`, `Thumbnail`), `MetadataWarning(MetadataWarningKind Kind, long Offset, string ExceptionType, string Message)` with `MetadataWarningKind { Exif, Xmp, Iptc, Icc, Thumbnail, Container, Orientation }`, `MetadataWriteResult { MetadataKinds BlocksWritten, MetadataKinds BlocksMapped, IReadOnlyList<string> UnplacedProperties, MakerNoteOutcome? MakerNote, MetadataKinds ReplacedBlocks, IReadOnlyList<MetadataWarning> Warnings }`, `MakerNoteOutcome { Moved, Kept, Shifted, LeftOut }`.
- **Properties (Task 17):** `MetadataProperties { string? Description, string? Title, IReadOnlyList<string> Creators, string? Copyright, IReadOnlyList<string> Keywords, MetadataDateTime? CaptureDate, MetadataDateTime? CreateDate, MetadataDateTime? ModifyDate, MetadataLocation? Location, GpsPosition? Gps, int Orientation (1-8, 1 when absent), int? Rating, CameraInfo? Camera }`; `MetadataDateTime(DateTime Value, TimeSpan? Offset)` (record struct; `Value` carries the sub-seconds); `MetadataLocation(string? Sublocation, string? City, string? State, string? Country)`; `GpsPosition(double Latitude, double Longitude, double? Altitude)` (degrees, south and west negative, metres); `CameraInfo(string? Make, string? Model, string? LensModel, string? BodySerialNumber, ExifRational? ExposureTime, ExifRational? FNumber, int? Iso, ExifRational? FocalLength, string? Software, int? PixelWidth, int? PixelHeight)`; `ExifRational(uint Numerator, uint Denominator)`. Internal `MwgSlots`: for each typed property, its EXIF (IFD kind and tags), IPTC (datasets) and XMP (namespace and path) slots of spec §5's table.
- **EXIF:** `ExifData { ByteOrder, Ifd0, Ifd1, ExifIfd, Gps, Interop, SubIfds, MakerNote, IsIncomplete, ToBytes(IByteSource? source = null) }`, `ExifDirectory { Entries, Find(ushort tag) }`, `ExifEntry { Tag, Type, Count, IsDeferred, ValueOffset, Value (ReadOnlyMemory<byte>), ReadValue(IByteSource), TryGet… }`, `ExifMakerNote { Bytes, Vendor (MakerNoteVendor), OffsetBase (Self, TiffHeader), Offset }`, `ExifTags` constants, `ExifIfdKind { Ifd0, Ifd1, Exif, Gps, Interop }`. Internal edit members (Task 5): `ExifData.With(ExifIfdKind, ExifEntry)` → new `ExifData` with the entry added or replaced (creating the IFD and its pointer when absent); `ExifData.Without(ExifIfdKind, ushort tag)` → new `ExifData` without it, and removing the pointer tag 0x8769, 0x8825 or 0xA005 removes that IFD; `ExifEntry.Create(ushort tag, ushort type, uint count, byte[] value)`. Internal `ExifReader.Read(IByteSource, long tiffStart, long length, MetadataReadOptions, bool isTiffFamily, List<MetadataWarning> warnings, CancellationToken)` → `ExifData?` (null with a warning when the block does not parse in lenient mode) and `ExifLayout.Write(ExifData, ExifLayoutMode { KeepBase, ChangeBase }, IByteSource?, List<MetadataWarning> warnings)` → `(byte[] Block, MakerNoteOutcome? Outcome)`.
- **IPTC:** `IptcData { DataSets (IReadOnlyList<IptcDataSet(byte Record, byte Number, ReadOnlyMemory<byte> Value)>), GetString(byte record, byte number), GetStrings(byte record, byte number), ToBytes() }`; internal `IptcData.With(byte record, byte number, IReadOnlyList<string> values)` and `Without(byte record, byte number)` → new `IptcData`; internal `IimCodec.Read(ReadOnlySpan<byte>, MetadataReadOptions, List<MetadataWarning> warnings)` → `IptcData?`; internal `IrbBlock` (resources in order, `Parse(ReadOnlySpan<byte>)`, `Get(ushort id)`, `With(ushort id, byte[] bytes)`, `ToBytes()`, `static Digest(ReadOnlySpan<byte> iim)` → 16-byte MD5 for 0x0425).
- **XMP:** `XmpPacket { Namespaces, Properties, Get(string ns, string path) → XmpProperty?, Set(string ns, string path, XmpProperty value) → XmpPacket, Remove(string ns, string path) → XmpPacket, IsIncomplete, ToBytes(int padding = 2048) }` (immutable: `Set` and `Remove` return a new packet; `path` is the property name, with `/ns:field` for a struct field); `XmpProperty { Kind (XmpPropertyKind { Simple, Struct, Bag, Seq, Alt }), Value (string?), IsUri, Language (string?), Items, Fields, Qualifiers }` with factories `XmpProperty.Simple(string)`, `XmpProperty.Uri(string)`, `XmpProperty.Array(XmpPropertyKind, IReadOnlyList<XmpProperty>)`, `XmpProperty.LangAlt(string defaultValue)`. Internal `XmpReader.Read(ReadOnlySpan<byte>, MetadataReadOptions, List<MetadataWarning> warnings, CancellationToken)` → `XmpPacket?`, `XmpWriter`, `ExtendedXmp.Join(ReadOnlySpan<byte> main, IReadOnlyList<ReadOnlyMemory<byte>> chunks, MetadataReadOptions, List<MetadataWarning> warnings)` → `XmpPacket?` (the main packet alone with `IsIncomplete` when a chunk is wrong) and `ExtendedXmp.Split(XmpPacket)` → `(byte[] Main, IReadOnlyList<byte[]> Chunks, string Guid)`.
- **ICC:** `IccBlock { Bytes, TryGetProfile(out ColorProfile?) }`. **JPEG XL:** internal `JxlHeader.Read(ReadOnlySpan<byte> codestream, MetadataLimits)` → `JxlHeaderInfo { Orientation, WantIcc, Icc (byte[]?), FirstFrameOffset, ImageMetadataBitRange }`; `JxlHeaderWriter.Replace(ReadOnlySpan<byte> codestream, JxlHeaderInfo, byte[] icc)` → `byte[]` new prefix up to `FirstFrameOffset`.
- **Thumbnails:** `EmbeddedThumbnail { ThumbnailSource Source, string FormatId, int? Width, int? Height, long Offset, long Length, ReadBytes(IByteSource) → byte[] }`, `ThumbnailSource { ExifIfd1, PreviewIfd, HeifThumbnailItem, JpgFromRaw }`.
- **Containers (Task 14):** internal `IMetadataContainer { string Id; ContainerScan Read(IByteSource, MetadataReadOptions, CancellationToken); void Rewrite(ContainerScan, ResolvedEdit, Stream, MetadataWriteOptions, CancellationToken) }`; internal `ContainerScan { MetadataSet Set, IReadOnlyList<BlockLocation> Blocks, bool HasContainerWarning, object? State }` with `BlockLocation(MetadataKinds Kind, long Offset, long Length, bool Parsed)` (`State` is the adapter's own walk result: segments, chunks, boxes or IFDs); internal `ResolvedEdit { BlockChange<ExifData> Exif, BlockChange<XmpPacket> Xmp, BlockChange<IptcData> Iptc, BlockChange<byte[]> Icc, BlockChange<byte[]> Thumbnail, MetadataKinds Replaced, IReadOnlyList<string> Unplaced }` with `BlockChange<T>(BlockAction Action, T? Value)` and `BlockAction { Keep, Remove, Replace }`; `ContainerSniffer.Identify(ReadOnlySpan<byte> header)` → container id or null; one adapter per container in `Metadata/Containers`. Until its rewrite task lands, an adapter's `Rewrite` throws `NotSupportedException`.
- **Edits (Task 18):** `MetadataEdit` (fluent, every member returns the edit): raw `SetExifEntry(ExifIfdKind ifd, ushort tag, ushort type, uint count, byte[] value)`, `RemoveExifEntry(ExifIfdKind ifd, ushort tag)`, `SetXmpProperty(string ns, string path, XmpProperty value)`, `RemoveXmpProperty(string ns, string path)`, `SetXmpPacket(byte[] packet)`, `SetIptc(byte record, byte number, IReadOnlyList<string> values)`, `RemoveIptc(byte record, byte number)`, `SetIccProfile(byte[] profile)`, `Remove(MetadataKinds kinds)`, `RemoveThumbnail()`, `SetThumbnail(byte[] jpeg)`; typed `SetDescription(string)`, `SetTitle(string)`, `SetCreators(IReadOnlyList<string>)`, `SetCopyright(string)`, `SetKeywords(IReadOnlyList<string>)`, `SetCaptureDate(MetadataDateTime)`, `SetLocation(MetadataLocation)`, `SetGps(double latitude, double longitude, double? altitude)`, `RemoveGps()`, `SetRating(int)`, `SetOrientation(int)`. Task 18 resolves typed edits for validation through `MwgSlots` (Ruling 19); Task 24 makes them write.
- **Judge (Task 1):** `python3 tools/conformance/metadata_judge.py --source S --output O --edit EDIT.json [--tags LIST] [--pixels heif|avif|jxl|none]` prints one JSON object `{"ok": bool, "failures": [...]}` and exits 0 when ok, 1 otherwise; `EDIT.json` is a file holding `{"set": {"<group:tag>": value, ...}, "remove": ["<group or group:tag>", ...]}`; `metadata_judge.py --exiftool-version` prints the pinned version.
- **Prototypes (Task 2):** `python3 tools/conformance/metadata_spike.py exif-grow SRC OUT --artist TEXT`, `heif-shift SRC OUT --grow N --artist TEXT`, `jxl-splice HEADER_SRC FRAMES_SRC OUT` (each exits 0 after writing OUT, 1 with a message on a refusal) and `jxl-splice --offset FILE TWIN SIBLING` (prints FILE's first-frame offset, TWIN being the same lossless pixels under another profile and SIBLING other pixels under FILE's profile; exit 1 when no offset decodes); used only by `tools/tests/test_metadata_riskiest.py`.
- **Rewrite host (Task 19):** built once per test run under the cap (`$CAP timeout 900 dotnet build tools/conformance/metadata-rewrite-host -c Release -m:2 --disable-build-servers`), then run as `dotnet tools/conformance/metadata-rewrite-host/bin/Release/net10.0/metadata-rewrite-host.dll --rewrite SRC OUT EDIT.json [--replace-unreadable]`; `EDIT.json` is `{"ops": [{"op": "<MetadataEdit member name>", "args": [...]}]}` (strings, numbers and arrays as JSON, `byte[]` as a hex string, `ExifIfdKind` and `MetadataKinds` by name, `XmpProperty` as `{"simple": "..."}`, `{"uri": "..."}`, `{"langAlt": "..."}` or `{"bag"|"seq": [...]}`); exit 0 prints the `MetadataWriteResult` as one JSON object, exit 1 prints `<exception type>: <message>` and leaves no OUT. Task 28 adds `--cases DIR` (runs every rewrite case and prints `<id> <sha256>` lines) and `--blocks-to-jpeg SRC OUT` (encodes a fixed 16×16 grey image to JPEG through the codec registry with `MetadataReader.Read(SRC).ToBlocks()` as its metadata).
- **Raw and camera sources (Task 2):** `tests/assets/verification/conformance/metadata-raw/source.json` `{"files": [{"id", "url", "sha256", "licence", "make", "format"}]}`: one CC0 raw per format of spec §1 (DNG, CR2, CR3, NEF, ARW, RAF, ORF, RW2, PEF) from raw.pixls.us and the ids `camera-canon-jpeg` and `camera-sony-jpeg`; Tasks 2, 3 and 28 fetch by URL and SHA-256 from it into the tool cache.
- **Corpora (spec §8):** `tests/assets/verification/conformance/metadata` (`cases.json`, `source.json`, `cases/`; register asset `conformance.metadata`, gate `commit`, LFS, at most 8 MiB), `conformance/metadata-raw` (storage `generated`, gate `nightly`; `cases/` fetched), `conformance/metadata-rewrite` (`encode.json`, `references/`; gate `commit`, LFS). A `read` case: `{id, file, container, limits?, mode?, tags, expected, mwg, orientation?, jxl?, warnings?, exception?}`; `orientation` is the expected `Properties.Orientation` where it does not come from EXIF (HEIF, AVIF from ExifTool's `QuickTime:Rotation` and `Mirroring` through the table of Task 17, JPEG XL from `jxl.orientation`); `jxl` is `{orientation, firstFrameOffset, iccSha256}` for JPEG XL cases, recorded from `source.json`'s base entry (Task 3). A `rewrite` case (Task 28): `{id, source, container, edit, judge, tags, hash, hashMode?}` (`edit` is the host's `EDIT.json` object, `judge` the judge's).
- **Engine:** `MetadataPolicy` gains `StripLocation`, `CopyrightOnly` after `Preserve`, `StripAll`; `ImportWarningKind.MetadataUnreadable`; export warning codes `export.metadata-unreadable`, `export.metadata-not-carried`.
- **Fuzz targets:** `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header` in `tests/Darkraise.Imaging.Testing/Fuzzing`.

## Assumptions (evidence)

- `TiffReader` reads entries without values and exposes `ReadBytes(TiffEntry, Span<byte>)` — `src/Darkraise/IO/Containers/TiffReader.Values.cs:61`, checked 2026-12-11; it refuses unknown types (`IsKnown`), so an unknown type's value field is read through `TiffIfd`'s `ValueOrOffset` — `src/Darkraise/IO/Containers/TiffIfd.cs`, checked 2026-12-11.
- `TiffReader.Open` takes a base offset, as `ExifReader`'s `tiffStart` needs — `src/Darkraise/IO/Containers/TiffReader.cs`, checked 2026-12-11.
- `KnownSignatures.Match` names no ORF/RW2 and judges `ftyp` by the major brand only — `src/Darkraise/Imaging/Codecs/KnownSignatures.cs:17-34`, checked 2026-12-11.
- `HeifMeta` exposes `irot` in anticlockwise degrees (`(U8 & 3) * 90`), `imir` and `colr` — `src/Darkraise/IO/Containers/HeifMeta.cs:443`, checked 2026-12-11; ISO/IEC 23008-12 defines `irot` as anticlockwise, so `irot` 90 is EXIF 8 and 270 is EXIF 6 (inference from the standard; Task 17's oracle is ExifTool's reading of `heic-irot-disagree`, not this table).
- Open stores the codec's blocks in `DocumentMetadata` — `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs:651-657`, checked 2026-12-11.
- `png-encode` is the pattern for a corpus that runs our code through a .NET host and records a hash — `tests/assets/verification/conformance/README.md:59-65`, checked 2026-12-11.
- Existing export bytes are pinned by `ExportBaselineTests.Srgb_export_bytes_are_pinned` (JPEG, PNG, WebP, GIF and the other portable formats × `Preserve`/`StripAll` × both colour modes, no IFD1) — `tests/Darkraise.Tests/Imaging/Formats/ExportBaselineTests.cs:25-140`, checked 2026-12-11; Task 26 relies on it for A23.
- The editor's default policy is `ExportDefaultsSettings.Metadata` with `LenientEnumConverter<MetadataPolicy>` in the Windows-only editor project — `src/Darkraise.Imaging.Editor/EditorSettingsRecords.cs:165-169`, checked 2026-12-11; the export preset store is portable — `src/Darkraise/Imaging/Formats/Export/ExportPresetStore.cs`, tested by `tests/Darkraise.Tests/Imaging/Formats/ExportPresetStoreTests.cs`.
- Fuzz campaigns run as `ci.yml` dispatches `fuzz=<id> fuzz_minutes=61` and merge through `python3 tools/fuzz/run.py take <artifact dir>` — `tools/fuzz/run.py:1-9`, `docs/dforge/plans/2026-12-07-simple-formats.md:1641`, checked 2026-12-11.
- Absolute-offset maker notes stay valid when the block keeps its base and IFD0 moves — verified 2026-12-11 by Task 2 (`python3 -m unittest tools.tests.test_metadata_riskiest`, `test_spike_maker_notes_survive`): `exif-grow` with a 200-character Artist on `camera-canon-jpeg` (Canon PowerShot A520, 80 `Canon` tags) and `camera-sony-jpeg` (Sony DSC-S600, `Sony` tags) judged ok by ExifTool 13.67 over every maker-note tag, the APP1 longer; a control that moved the Canon maker note without fixing its offsets failed the judge (`validate: [minor] Adjusted MakerNotes base`). Task 2 verified it with ExifTool on the camera-original Canon and Sony JPEGs through the `exif-grow` prototype, and Task 19 again on the module's rewrite; a miss stops for the owner. Verified again 2026-12-11 by Task 19 (`tools/test.sh --project core --timeout 900 "JpegRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`, `test_module_maker_notes_survive`): the module's rewrite host grew the EXIF of `camera-canon-jpeg` and `camera-sony-jpeg` with a 200-character Artist, ExifTool 13.67 judged ok over every maker-note tag, and the result's MakerNote was `Kept`.
- HEIF/AVIF stay valid after a grown `meta` and the offset shift — verified 2026-12-11 by Task 2 (`test_spike_heif_offsets_shift`): `heif-shift --grow 4096` on a `heif-enc` 1.23.7 HEIC and an `avifenc` 1.4.2 AVIF, both with EXIF, judged ok by ExifTool with `--pixels heif` and `--pixels avif` (a HEIC from `camera-canon-jpeg`, maker note inside its Exif item, also passed; a control with the free box inserted and no offset shifted failed). Task 2 verified it with `heif-dec`, `avifdec` and ExifTool through the `heif-shift` prototype, and Task 22 again on the module's rewrite; a miss stops for the owner. Verified again 2026-12-11 by Task 22 (`tools/test.sh --project core --timeout 900 "HeifRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`, `test_module_heif_rewrite`): the module's rewrite host set `IFD0:Artist` and `XMP-dc:Description` on the corpus `heic-full` and `avif-full`, growing `meta` and appending an `mdat`, and the judge with `--pixels heif` and `--pixels avif` reported ok: `heif-dec` and `avifdec` decoded the source's pixels and ExifTool 13.67 read the new values.
- A JPEG XL codestream's first frame starts at a byte boundary after the headers, and frames do not depend on the header's ICC stream — verified 2026-12-11 by Task 2 (`test_spike_jxl_splice`): `jxl-splice X_P2 Y_P1` (lossless 64×64, `cjxl -d 0 -e 7`) decodes with `djxl` to Y's samples and P2's exact ICC bytes; header bounds 354..358, frames bounds 246828..246832, chosen (354, 246828). Every offset in a bounds interval gives the same splice bytes, so the rule picks the lower bound, which is the first-frame offset only when the last header byte differs between the twins (Task 12's header reader settles the exact offset for Task 3's `firstFrameOffset`). Task 1 recorded the pinned libjxl `file:line` that byte-aligns after the ICC stream (`lib/jxl/decode.cc:1061` of libjxl 0.11.2: `reader->JumpToByteBoundary()` once the ICC stream is decoded and `got_all_headers` is set, so the frames start at the next byte), and Task 2 splices one file's header and ICC onto another file's frames and decodes the result with `djxl`; a miss stops for the owner.
- libjxl reads the module's own ICC encoding — it could not be checked before the encoder existed, so Task 23 checks it with `djxl` on the module's rewrite (spec §10 step 1's "replaced profile encoded" is checked in Task 2 with libjxl's own encoding); a miss stops for the owner. Verified 2026-12-11 by Task 23 (`tools/test.sh --project core --timeout 900 "JxlRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`, `test_module_jxl_icc`): the rewrite host's `SetIccProfile` with the 6,644-byte matrix profile on the corpus `jxl-bare-lossless` and `jxl-box-xyb`, each also wrapped or unwrapped, decoded with `djxl` 0.11.2; the lossless outputs gave the new profile byte for byte and the source's samples, and `jxlinfo` reported a 6644-byte ICC profile for the XYB outputs.
- `cjxl` keeps an embedded profile as an ICC stream (`want_icc` true) when no enum colour encoding expresses it, so Task 2 and Task 3 use only such profiles — verified 2026-12-11 by Task 2 for its two profiles: `jxlinfo` prints `Color space: 315964-byte ICC profile` for P1 (lut16 A2B0 and B2A0) and `Color space: 6644-byte ICC profile` for P2 (custom primaries, gamma 2.1 as a 1,024-entry `curv`; the same profile with a parametric `para` gamma 2.1 is kept too, as a 444-byte ICC profile); Task 2 asserts `jxlinfo` reports an ICC profile for every encoding first, a miss stopping for the owner.
- `heif-enc` turns a JPEG's EXIF `Orientation` into `irot`/`imir` rather than rotating the pixels — unverified, depends on the libheif version; Task 3's `test_coverage` asserts `heic-irot-disagree` reads with a nonzero `QuickTime:Rotation`.
- Review round 2 scored assumptions 13 (borderline): the remaining unverified items each have a named verifying step and an owner stop above, so execution proceeds; no further review round runs (cap 2).
- RW2 keeps its camera EXIF in the `JpgFromRaw` JPEG (tag 0x002E) — settled 2026-12-11 by Task 2 with `perl exiftool -G3:1 -a -s raw-rw2.rw2` (ExifTool 13.67, Panasonic DMC-LX7): both. The RW2's own IFD0 (`PanasonicRaw`) holds Make, Model, ISO and an ExifIFD of 12 entries (exposure basics); the full camera EXIF (IFD0 10 tags, ExifIFD 33 tags, the `Panasonic` maker note of 82 tags) is only in the `JpgFromRaw` JPEG of tag 0x002E (`Doc1`). Tasks 15 and 21 take the outcome that both exist.
- The camera-original Canon and Sony JPEGs come from Wikimedia Commons under CC0 or a public-domain mark, unedited (ExifTool shows `MakerNotes` and no `Software` of an editor) — verified 2026-12-11 by Task 2: `File:Vitovka1.JPG` (Canon PowerShot A520, 640×480, 215,571 bytes) and `File:Clorofila_3.jpg` (Sony DSC-S600, 1632×1224, 863,985 bytes), both CC0, with maker notes, no `Software`, `ModifyDate` equal to `DateTimeOriginal` and `-validate` OK, pinned in `metadata-raw/source.json`; Task 2 pinned them, and a source without a clear licence stops for the owner (spec §8).

## Task index

1. Reference tools and the metadata judge
2. Riskiest-assumption slice
3. Read corpus and generator
4. Module skeleton, options and sniffer
5. EXIF model and tag constants
6. EXIF reader
7. EXIF layout and maker notes
8. IPTC-IIM and the Photoshop IRB
9. XMP model and reader
10. XMP writer and JPEG extended XMP
11. JPEG XL bit reader and entropy decoder
12. JPEG XL header and ICC stream decoder
13. JPEG XL ICC stream encoder and header writer
14. Segment-container reads
15. TIFF-family, CR3 and RAF reads
16. HEIF, AVIF and JPEG XL reads
17. MWG property reading
18. Edits, writer validation and Apply
19. JPEG rewrite
20. PNG, WebP and GIF rewrites
21. TIFF append-only rewrite
22. HEIF and AVIF rewrite
23. JPEG XL rewrite
24. MWG typed edits
25. Engine open through the module
26. Export policies and filtering
27. Export As dialog and presets
28. Rewrite corpus and raw corpus
29. Robustness, bounded work and fuzz targets
30. NativeAOT checks and documentation
31. CI evidence and campaigns

---

### Task 1: Reference tools and the metadata judge

**Files:**
- Create: `tools/conformance/metadata_judge.py`
- Create: `tools/conformance/metadata_tools.json` (pins: ExifTool tarball URL and SHA-256, libheif, libavif and libjxl recipes)
- Modify: `tools/conformance/generate.py` (recipes `exiftool`, `libheif`, `libavif`, `libjxl` in its tool table)
- Test: `tools/tests/test_metadata_judge.py`

**Interfaces:**
- Produces: the Judge contract.

**Items:** 8

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_metadata_judge.py::test_judge_accepts_exiftool_edit` (integration, skipped without the pinned ExifTool): given a JPEG with `IFD0:Artist=A` and its copy rewritten by ExifTool with `IFD0:Artist=B`, an edit file `{"set": {"IFD0:Artist": "B"}, "remove": []}`, asserts exit 0 and stdout `{"ok": true, "failures": []}`; fails today because the script does not exist.
- `…::test_judge_rejects_wrong_value` (integration): same pair, edit file `{"set": {"IFD0:Artist": "C"}, "remove": []}`, asserts exit 1 and exactly one failure, whose text names `IFD0:Artist`.
- `…::test_judge_finds_removed_bytes` (integration): a JPEG with GPS and an output that still holds the source's GPS rational bytes, edit file `{"set": {}, "remove": ["GPS"]}`, asserts exit 1 and a failure starting `removed-bytes-present`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_judge -v`
Expected: FAIL (module not found)

- [ ] **Step 3: Implement**

1. Pin ExifTool 13.x (newest 13 release on 2026-12-11) by URL and SHA-256 in `metadata_tools.json`; `generate.py`'s tool step unpacks it under the tool cache and runs it as `perl <dir>/exiftool`. Pin libheif, libavif and libjxl release archives by URL and SHA-256 and build them with the existing recipe style (cmake, static, cached by hash); `djxl` must support `--icc_out`.
2. The judge reads the source's and output's tags with `exiftool -j -G1 -struct -b` for the case's tag list (rationals as stored: settle the option set here and record it in `metadata_tools.json`), compares edited tags to the edit and untouched tags to the source, runs `exiftool -validate -warning -a` on both and fails on any warning the source lacked, for `--pixels` decodes both with `heif-dec`/`avifdec`/`djxl` and compares sample bytes, and for every removed kind searches the output for the source's removed value bytes.
3. Read the pinned libjxl source and record in the plan's JPEG XL Assumptions bullet the `file:line` where the decoder jumps to a byte boundary after the ICC stream; confirm the pinned `jxlinfo` prints the orientation and record its line format in `metadata_tools.json` (`jxlinfoOrientation`), which Task 3's generator parses; read the pinned ExifTool's `lib/Image/ExifTool/QuickTime.pm` definition of the `irot` tag `Rotation` and record in `metadata_tools.json` (`rotationSense`: `clockwise` or `anticlockwise`, with the `file:line`) the sense it reports, which Task 3 uses to turn it into clockwise degrees.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_judge -v`
Expected: PASS (3 tests)

- [ ] **Step 5: Commit**

`git add tools/conformance/metadata_judge.py tools/conformance/metadata_tools.json tools/conformance/generate.py tools/tests/test_metadata_judge.py && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(conformance): add the metadata judge"`

### Task 2: Riskiest-assumption slice

**Files:**
- Create: `tools/conformance/metadata_spike.py`
- Create: `tests/assets/verification/conformance/metadata-raw/source.json`
- Modify: `tools/conformance/metadata_tools.json` (the JPEG XL encoding settings of the splice)
- Test: `tools/tests/test_metadata_riskiest.py`

**Interfaces:**
- Consumes: Judge (Task 1).
- Produces: the Prototypes and the Raw and camera sources entries of Contracts; `test_metadata_riskiest.py`, which Tasks 19, 22 and 23 extend.

**Items:** 3, 5, 20

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 2 = 6

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_metadata_riskiest.py::test_spike_maker_notes_survive` (integration, skipped without the pinned ExifTool; subTest per id `camera-canon-jpeg`, `camera-sony-jpeg`): `metadata_spike.py exif-grow SRC OUT --artist "<200 × 'x'>"` on the camera JPEG, then the judge with `{"set": {"IFD0:Artist": "<the same text>"}, "remove": []}` and the tag list "every tag of the source's maker-note group (`-G1` group named by the source's `ExifTool:MakerNotes` family) plus `IFD0:Artist`", asserts exit 0 and `"ok": true`, and asserts the output's EXIF block is longer than the source's; fails today because `metadata_spike.py` does not exist.
- `…::test_spike_heif_offsets_shift` (integration, skipped without `heif-dec`/`avifdec`; subTest per a HEIC from `heif-enc` and an AVIF still from `avifenc`, both carrying EXIF): `heif-shift SRC OUT --grow 4096 --artist B`, then the judge with `--pixels heif` (`avif` for the AVIF) and `{"set": {"IFD0:Artist": "B"}, "remove": []}`, asserts exit 0 and `"ok": true`.
- `…::test_spike_jxl_splice` (integration, skipped without `cjxl`/`djxl`): from four lossless `cjxl` encodings X_P1, X_P2, Y_P1, Y_P2 of 64×64 images X and Y with profiles no enum colour encoding expresses (P1 a 300 KB LUT-based RGB profile, P2 a matrix profile with custom primaries and a gamma of 2.1), first asserts `jxlinfo` reports an ICC profile for each encoding (a miss stops for the owner: the check cannot run), then `jxl-splice X_P2 Y_P1 OUT` writes X_P2's header and ICC with Y_P1's frames; `djxl OUT --icc_out` gives P2's bytes and the decoded samples equal Y's. XYB is not spliced (its frames change with the profile); Task 23 checks XYB on the module's rewrite.
- `…::test_raw_sources_pinned` (unit): `metadata-raw/source.json` holds one entry per format DNG, CR2, CR3, NEF, ARW, RAF, ORF, RW2, PEF and the ids `camera-canon-jpeg` and `camera-sony-jpeg`, each with `url`, a 64-hex `sha256`, and `licence` in {`CC0-1.0`, `PDM-1.0`}.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: FAIL (`metadata_spike` and `source.json` missing)

- [ ] **Step 3: Implement**

1. Pin the sources in `metadata-raw/source.json`: one CC0 file per raw format from raw.pixls.us, and a Canon and a Sony camera-original JPEG from Wikimedia Commons (CC0 or a public-domain mark, ExifTool shows `MakerNotes`, at most 8 MiB, no editor in `Software`); a candidate without a clear licence is skipped, and no candidate for a format stops for the owner (spec §8). The test fetches by URL and SHA-256 into the tool cache.
2. `exif-grow`: in the first EXIF APP1, copy IFD0 with `Artist` added or replaced (its value after it) to the end of the TIFF block, repoint the header's IFD0 offset, leave every other byte at its offset, fix the APP1 length; refuse (exit 1) when the APP1 would pass 65,533 bytes. This is spec §3's `KeepBase` rule in its smallest form.
3. `heif-shift`: insert a `free` box of N bytes at the end of `meta` and fix `meta`'s size, add N to every `iloc` offset (construction method 0) and every `stco`/`co64` entry that points past the old end of `meta`, then append an `mdat` with the Exif item's block (`Artist` changed through `exif-grow`'s IFD0 copy) and repoint that item's single extent; refuse (exit 1) when a field would need widening.
4. `jxl-splice` (lossless inputs): for each of the two files, the start of the common suffix of the same image under P1 and P2 (identical frames) is a lower bound of its first-frame offset, and the end of the common prefix of X and Y under the same profile is an upper bound; try offset pairs in increasing order from the two lower bounds and take the first pair whose splice `djxl` decodes to Y's samples with P2's profile; record the bounds and the chosen offsets in the test output. No pair that decodes is a miss. `jxl-splice --offset FILE TWIN SIBLING` prints one file's chosen offset by the same rule (Task 3 uses it).
5. Run ExifTool (`-G1 -a -s`) on the pinned RW2 and edit the RW2 Assumptions bullet with where its camera EXIF lives (in IFD0, or in the `JpgFromRaw` JPEG of tag 0x002E) and the command and date.
6. Edit the three riskiest-assumption bullets of Assumptions with this task's command, date and result. Any failing subTest is a miss: stop for the owner with the judge's failures (spec "Riskiest assumption").

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: PASS (4 tests, no skip on the dev host)

- [ ] **Step 5: Commit**

`git add tools/conformance/metadata_spike.py tools/conformance/metadata_tools.json tools/tests/test_metadata_riskiest.py tests/assets/verification/conformance/metadata-raw/source.json && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "test(conformance): check the metadata rewrite risks"`

### Task 3: Read corpus and generator

**Files:**
- Create: `tools/conformance/metadata_generate.py`
- Create: `tests/assets/verification/conformance/metadata/source.json`
- Create: `tests/assets/verification/conformance/metadata/cases.json`
- Create: `tests/assets/verification/conformance/metadata/cases/*`
- Modify: `tests/assets/verification/register.json` (asset `conformance.metadata`)
- Modify: `tools/conformance/generate.py` (format `metadata`, kind `values`)
- Test: `tools/tests/test_metadata_generate.py`

**Interfaces:**
- Consumes: Judge contract (ExifTool pin), the Raw and camera sources and `jxl-splice` (Task 2).
- Produces: the `read` case schema of Contracts (with `orientation` and `jxl`) and the committed corpus.

**Items:** 8

**Depends on:** Task 2

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_metadata_generate.py::test_cases_schema` (unit): given the committed `cases.json`, asserts every case has `id`, `file`, `container`, `tags`, `expected`, every `jxl` case has `jxl.orientation` (1-8), `jxl.firstFrameOffset` (a positive integer for lossless, null for XYB) and `jxl.iccSha256` (64 hex or null), every `heif` and `avif` case has `orientation` (1-8), ids are sorted and unique, every `file` exists with the SHA-256 `source.json` records, and the directory totals at most 8 MiB; fails today because the corpus does not exist.
- `…::test_coverage` (unit): asserts the case set holds at least one case per container id, the four digest cases (`iptc-digest-match`, `iptc-digest-mismatch`, `iptc-no-digest-xmp`, `iptc-only`), `heic-irot-disagree`, `heif-zero-length-extent`, `avif-major-mif1`, `heif-major-msf1`, `jpeg-mpf-two-images`, `jpeg-extended-xmp`, `png-cicp`, `png-raw-profiles`, `dng-original-raw`, `bigtiff-tile-tables`, `tiff-xmp-over-cap`, `rw2-trimmed`, `orf-trimmed`, `jxl-brob`, `jxl-lz77-icc`, `jxl-jxlp-header`, `jxl-bare-lossless`, `jxl-box-xyb`, `makernote-canon`, `makernote-nikon`, `makernote-sony`, `makernote-fujifilm`, `makernote-olympus`, `makernote-panasonic`, `makernote-pentax` (small JPEGs given each vendor's maker note from Task 2's raws by ExifTool), every malformed-list entry with both `lenient` and `strict` outcomes, and limit cases each carrying its own `limits`; and that `heic-irot-disagree`'s `expected` holds a `QuickTime:Rotation` other than 0 (so `heif-enc` wrote `irot`, not rotated pixels); fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The generator builds the base images (JPEG, PNG, APNG, WebP, GIF through the existing recipes; TIFF/BigTIFF with libtiff; HEIC/AVIF with `heif-enc`/`avifenc`; JPEG XL lossless and XYB, bare and in a container, a profile stream with LZ77, a header spanning `jxlp` boxes, an `Exif` box wrapped in `brob`, with `cjxl`), commits the HEIC, AVIF, JPEG XL and TIFF bases once as inputs pinned in `source.json`, and gives them metadata with ExifTool from fixed tag sets (spec §8 list). `heic-irot-disagree` is `heif-enc` of a JPEG with `Orientation` 6, its EXIF `Orientation` then set to 1 by ExifTool.
2. For each JPEG XL base, when it is encoded, `source.json` records `jxl.firstFrameOffset` for a lossless base by Task 2's method (`jxl-splice --offset` over a twin with another profile and a sibling with other pixels, used only then; null for an XYB base), and every base with an embedded profile is checked with `jxlinfo` to hold an ICC stream (profiles no enum expresses); `jxl.orientation` from `jxlinfo` (line format from `metadata_tools.json`) and `jxl.iccSha256` from `djxl --icc_out` (null for an enum colour space); each JPEG XL case copies them, so a regeneration needs no `cjxl`.
3. It builds the synthetic shapes (DNG with `OriginalRawFileData`, BigTIFF tile tables, tag-700 XMP over a case cap, zero-length HEIF extent, MPF two-image JPEG, PNG with `cICP`, an AVIF with major brand `mif1` and a HEIF with major `msf1`) by byte patching, trims the raws it fetches by URL and SHA-256 from Task 2's `metadata-raw/source.json` and writes the hand-written malformed list with each case's `lenient` and `strict` outcome.
4. `expected` is ExifTool's reading with the options pinned in Task 1, plus its MWG composites (`-use MWG`); ICC as the raw profile's SHA-256 (JPEG XL from `jxl.iccSha256`). A HEIF or AVIF case's `orientation` maps ExifTool's `QuickTime:Rotation` (made clockwise by `rotationSense`) and `Mirroring` through Task 17's table (0 → 1, 90 → 6, 180 → 3, 270 → 8; a mirror gives 2, 7, 4, 5); a JPEG XL case's is `jxl.orientation`.
5. Add the register asset (`gate: commit`, LFS) and the `metadata` format entry so `generate.py metadata` and `--tools` work; generate and commit the corpus with `git lfs track` per the existing `.gitattributes` rule.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v && timeout 1800 python3 tools/conformance/generate.py metadata --verify`
Expected: PASS; verify reports no difference

- [ ] **Step 5: Commit**

`git add tools/conformance tools/tests/test_metadata_generate.py tests/assets/verification && git commit -m "test(conformance): add the metadata read corpus"`

### Task 4: Module skeleton, options and sniffer

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataLimits.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataReadOptions.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWriteOptions.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataKinds.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWarning.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWarningKind.cs`
- Create: `src/Darkraise/Imaging/Metadata/.editorconfig`
- Create: `src/Darkraise/Imaging/Metadata/Containers/ContainerSniffer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ContainerSnifferTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Architecture/MetadataLayeringTests.cs`

**Interfaces:**
- Produces: options, limits, warnings and `ContainerSniffer.Identify` (Contracts).

**Items:** 8

**Depends on:** none

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ContainerSnifferTests::Identify_names_every_container` (unit, theory): given headers `FF D8 FF`, PNG, `RIFF….WEBP`, `GIF89a`, `II*\0`, `MM\0+`, `IIRO`, `IIRS`, `MMOR`, `IIU\0`, `ftyp` major `heic`, major `msf1`, major `mif1` with compatible `avif`, major `crx `, `FUJIFILMCCD-RAW`, `FF 0A`, the JPEG XL box signature, asserts `jpeg`, `png`, `webp`, `gif`, `tiff`, `tiff`, `tiff`, `tiff`, `tiff`, `tiff`, `heif`, `heif`, `avif`, `cr3`, `raf`, `jxl`, `jxl`; fails today because the type does not exist.
- `…::Identify_refuses_others` (unit): `BM`, `8BPS` and 32 zero bytes give null.
- `MetadataLayeringTests::Metadata_references_no_document_model` (unit): over the core assembly's types in `Darkraise.Imaging.Metadata*`, asserts no referenced type lies in `Darkraise.Imaging.Documents`, `.Formats`, `.History`, `.Develop` or `.Rendering`, and no type of `Darkraise.Imaging.Codecs`, `.Resampling`, `.Color` references `Darkraise.Imaging.Metadata` (A27); fails today because the namespace is empty (the test asserts at least one type exists).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ContainerSnifferTests|MetadataLayeringTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The option and limit types with the Global Constraints defaults and XML docs; `.editorconfig` `dotnet_diagnostic.CS1591.severity = error` scoped to the folder.
2. `ContainerSniffer.Identify` calls `KnownSignatures.Match` and keeps `jpeg`, `png`, `webp`, `gif`, `tiff`, `jxl`; then ORF and RW2 headers; any `ftyp` is judged by major and compatible brands (spec §4 lists; `avif` wins when both appear); `crx ` gives `cr3`; `FUJIFILMCCD-RAW` gives `raf`; anything else null.
3. The layering test walks types through reflection in the test (the test project may use reflection).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ContainerSnifferTests|MetadataLayeringTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging && git commit -m "feat(imaging): add the metadata module skeleton"`

### Task 5: EXIF model and tag constants

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/ExifData.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifDirectory.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifEntry.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifMakerNote.cs`
- Create: `src/Darkraise/Imaging/Metadata/MakerNoteVendor.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifTags.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifIfdKind.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifEntryTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifDataEditTests.cs`

**Interfaces:**
- Produces: the EXIF model of Contracts, its internal `With`/`Without`/`Create` edit members and `ExifIfdKind`.

**Items:** 1

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ExifEntryTests::TryGet_reads_every_type` (unit, theory over the twelve TIFF types and both byte orders): given an entry built from raw value bytes, asserts `TryGetUInt16s`, `TryGetUInt32s`, `TryGetRationals` (numerator and denominator as stored), `TryGetSRationals`, `TryGetDoubles`, `TryGetAscii` return the encoded values and a mismatched getter returns false; fails today because `ExifEntry` does not exist.
- `…::Deferred_entry_reads_from_source` (unit): a deferred entry over a 2 MiB `ByteSource` with `ValueOffset` 100 returns the source's bytes from `ReadValue`, and `Value` is empty with `IsDeferred` true.
- `…::Unknown_type_keeps_value_field` (unit): type 99, count 3, value field `01 02 03 04`, asserts `Value` equals those four bytes and every `TryGet…` returns false.
- `ExifDataEditTests::With_and_without` (unit): on an `ExifData` with IFD0 (`Artist`), ExifIFD and GPS, `With(Ifd0, Artist "B")` replaces the entry and leaves the source unchanged; `With(Gps, …)` on a block with no GPS IFD creates it with the 0x8825 pointer in IFD0; `Without(Ifd0, 0x8825)` returns a block whose `Gps` is null; `Without(Exif, 0x9003)` removes that entry only.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExifEntryTests|ExifDataEditTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Immutable model types per Contracts; ASCII read as UTF-8 when valid, else Latin-1. `With`/`Without` return new instances sharing unchanged directories; a value set by `With` is loaded (never deferred).
2. `ExifTags`: the EXIF 3.0, TIFF 6, GPS and DNG 1.7 tag numbers as `ushort` constants with XML docs.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExifEntryTests|ExifDataEditTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): add the EXIF model"`

### Task 6: EXIF reader

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Exif/ExifReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Exif/MakerNotes.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifReaderTests.cs`

**Interfaces:**
- Consumes: EXIF model (Task 5), limits (Task 4).
- Produces: `ExifReader.Read` (Contracts).

**Items:** 1, 7

**Depends on:** Task 5

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ExifReaderTests::Reads_every_ifd` (unit): a block built in the test with IFD0, IFD1 (with a JPEG thumbnail), ExifIFD, GPS, Interop and two SubIFDs and an unknown tag of type 99, asserts each directory's entries and the unknown entry's value field (A2); fails today because the reader does not exist.
- `…::Defers_large_and_structure_values` (unit): `StripOffsets` and a 2 MiB `OriginalRawFileData` are deferred, a 10-byte `Artist` is loaded, and neither deferred value counts toward a `MaxTotalBytes` of 1 MiB.
- `…::Loop_is_warning_and_incomplete` (unit): a GPS pointer to IFD0 gives one `Exif` warning, `Gps` null and `IsIncomplete` true; strict mode throws `MalformedFileException`.
- `…::Tiff_family_reads_two_ifds` (unit): a three-page TIFF reads IFD0 and IFD1 only and its third IFD does not count toward `MaxIfds = 2`.
- `…::Ifd0_over_cap_throws_in_both_modes` (unit): `isTiffFamily` and IFD0 of 5 entries with `MaxEntriesPerIfd = 4` throws `ImageLimitExceededException` in lenient mode; a non-TIFF-family block gives a warning instead.
- `…::Recognises_vendors` (unit, theory): maker notes with the Nikon type 3, Fujifilm, Olympus new, Apple, Pentax `AOC` headers and `Make` Canon, Sony, Panasonic, Samsung, other, assert `Vendor` and `OffsetBase` per spec §3.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExifReaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Open `TiffReader` over the block with `ContainerLimits` from `MetadataLimits`; read entries with `ReadIfd`, never `ReadChain`; follow 0x8769, 0x8825, 0xA005, 0x014A and IFD0's next pointer; load a value only when at most `MaxLoadedValueBytes`, not an image-structure tag, and within `MaxTotalBytes`; block tags 700, 33723, 34377, 34675 load up to `MaxBlockBytes`.
2. A loop or out-of-range pointer is a warning, the pointer dropped, `IsIncomplete` set; per-block and structural caps per Global Constraints.
3. `MakerNotes.Recognise` maps header bytes and `Make` to vendor and offset base.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExifReaderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read EXIF blocks"`

### Task 7: EXIF layout and maker notes

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Exif/ExifLayout.cs`
- Modify: `src/Darkraise/Imaging/Metadata/ExifData.cs` (`ToBytes`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifLayoutTests.cs`

**Interfaces:**
- Consumes: `ExifReader` (Task 6).
- Produces: `ExifLayout.Write` (Contracts).

**Items:** 1, 5

**Depends on:** Task 6

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ExifLayoutTests::Unedited_block_round_trips` (unit, theory over both byte orders): `ToBytes()` of a read block parses back to equal entries in every directory (A2); fails today because `ToBytes` does not exist.
- `…::KeepBase_keeps_absolute_note_offset` (unit): a block with a Canon-type note at offset 600 and an IFD0 grown by 40 entries, `KeepBase`, asserts the note's bytes sit at 600 in the output, IFD0 is placed after it, the outcome is `Kept`, and gaps are zeros (A6).
- `…::ChangeBase_shifts_ifd_note_and_leaves_others` (unit): `ChangeBase` with a note that parses as an IFD gives `Shifted` and its value offsets moved by the delta; a note that does not parse gives `LeftOut` and one warning, no exception (A6).
- `…::Keeps_unreferenced_ranges_beside_absolute_note` (unit): a source range no entry references, in a block with an absolute note, keeps its offset under `KeepBase`.
- `…::Deferred_values_stream_from_source` (unit): a block with a deferred 2 MiB value laid out with the source gives that value's bytes at the new offset.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExifLayoutTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Layout: header, IFDs, then values, word-aligned, in the source byte order; every unchanged entry kept; `KeepBase` pins the maker note and every unreferenced source range (when the note is absolute or unknown) at their offsets and places the rest around them (the `TiffIfdWriter` `Pin` idea, own code); IFD0 may move anywhere after the header.
2. `ChangeBase`: self-relative notes copied; absolute IFD-shaped notes shifted; other absolute notes left out with a warning.
3. Self-relative notes move freely; outcome recorded.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExifLayoutTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): lay out EXIF blocks"`

### Task 8: IPTC-IIM and the Photoshop IRB

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/IptcData.cs`
- Create: `src/Darkraise/Imaging/Metadata/IptcDataSet.cs`
- Create: `src/Darkraise/Imaging/Metadata/Iptc/IimCodec.cs`
- Create: `src/Darkraise/Imaging/Metadata/Iptc/IrbBlock.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/IptcTests.cs`

**Interfaces:**
- Produces: IPTC model and `IrbBlock` (Contracts).

**Items:** 1, 2

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `IptcTests::Reads_standard_and_extended_datasets` (unit): IIM with a 2:120 caption and an extended-length 2:120 of 40,000 bytes, asserts both values and file order; fails today because the type does not exist.
- `…::Honours_coded_character_set` (unit, theory): 1:90 `1B 25 47` decodes `"Ünïcode"` from UTF-8; without 1:90 the same bytes decode as Latin-1.
- `…::ToBytes_sets_utf8` (unit): `ToBytes()` output has 1:90 = `1B 25 47` first and parses back to equal datasets.
- `…::Irb_keeps_other_resources` (unit): an IRB with resources 0x0404, 0x0425, 0x040C and 0x03ED, replacing 0x0404, asserts 0x040C and 0x03ED byte for byte and 0x0425 equal to the MD5 of the new IIM (A8).
- `…::Dataset_cap` (unit): 11 datasets with `MaxIptcDataSets = 10` throws `ImageLimitExceededException` in strict mode and gives one `Iptc` warning and null in lenient mode.
- `…::With_and_without` (unit): `With(2, 25, ["a", "b"])` replaces every 2:25 dataset with two in place of the first, `Without(2, 120)` removes every 2:120, other datasets keep their order and bytes.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "IptcTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. IIM reader/writer per spec §3 with `IimCodec.Read`'s Contracts signature; `With`/`Without`; IRB parse of `8BIM` resources with names and padding; `Digest` uses `MD5`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "IptcTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read and write IPTC"`

### Task 9: XMP model and reader

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/XmpPacket.cs`
- Create: `src/Darkraise/Imaging/Metadata/XmpProperty.cs`
- Create: `src/Darkraise/Imaging/Metadata/Xmp/XmpReader.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/XmpReaderTests.cs`

**Interfaces:**
- Produces: `XmpPacket` (Contracts).

**Items:** 1, 7

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `XmpReaderTests::Reads_every_supported_form` (unit): a packet with attribute and element properties, `parseType="Resource"`, Bag, Seq, Alt with `xml:lang`, a qualifier, two `rdf:Description` elements and an `rdf:resource` value, asserts each property through `Get` and the resource flagged as a URI; fails today because the type does not exist.
- `…::Unsupported_forms_mark_unparsed_for_edits` (unit, theory over `parseType="Literal"`, `rdf:datatype`, `rdf:nodeID`, `rdf:ID`, `rdf:bagID`, `rdf:aboutEach`): the read gives an `Xmp` warning and no packet.
- `…::Dtd_is_refused` (unit): a packet with a DTD declaring an external entity `&ext;` to a file `secret.txt` written in the test's temporary directory (content `LEAK`), used in `dc:title`, throws `MalformedFileException` in strict mode, gives one `Xmp` warning and a null packet in lenient mode, and no warning message or exception message contains `LEAK`.
- `…::Set_and_remove_return_new_packets` (unit): `Set("http://purl.org/dc/elements/1.1/", "title", XmpProperty.LangAlt("T"))` returns a packet whose `Get` gives `T` under `x-default` and leaves the source unchanged; `Remove` of `xmp:Rating` returns a packet without it.
- `…::Element_cap` (unit): 11 elements with `MaxXmpElements = 10` give a warning in lenient mode and `ImageLimitExceededException` in strict mode.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "XmpReaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `XmlReader` settings per Global Constraints and `XmpReader.Read`'s Contracts signature; `XmpProperty` and its factories; `Set`/`Remove` returning new packets; a model of namespaces and properties (simple, struct, bag, seq, alt, language alternatives, qualifiers, URI flag); `rdf:about` kept; a cancellation check every 4,096 nodes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "XmpReaderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read XMP packets"`

### Task 10: XMP writer and JPEG extended XMP

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Xmp/XmpWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/Xmp/ExtendedXmp.cs`
- Modify: `src/Darkraise/Imaging/Metadata/XmpPacket.cs` (`ToBytes`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/XmpWriterTests.cs`

**Interfaces:**
- Consumes: `XmpPacket` (Task 9).
- Produces: `ExtendedXmp.Join`/`Split` (Contracts).

**Items:** 1, 2

**Depends on:** Task 9

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `XmpWriterTests::Round_trips_the_model` (unit, theory over the reader test's packets): parse, `ToBytes()`, parse again gives an equal model, one `rdf:Description`, UTF-8, an `<?xpacket?>` wrapper and 2,048 bytes of padding; fails today because `ToBytes` does not exist.
- `…::Splits_over_65502` (unit): a 200,000-byte packet splits into a main packet with `xmpNote:HasExtendedXMP` equal to the MD5 GUID and chunks of at most 65,458 bytes, and `Join` returns the packet (A7).
- `…::Bad_chunk_offset_or_md5_is_incomplete` (unit): a chunk set with a wrong offset, and one with a wrong MD5, give one warning each, the main packet alone, and `IsIncomplete` true.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "XmpWriterTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Canonical RDF/XML writer; URI properties as `rdf:resource`.
2. Adobe XMP Part 3 extended XMP: GUID = upper-case hex MD5 of the extension, chunk header (GUID, full length, offset); `Join` adds one `Xmp` warning per wrong chunk set to the caller's list (Contracts signature).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "XmpWriterTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): write XMP and extended XMP"`

### Task 11: JPEG XL bit reader and entropy decoder

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlBitReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlEntropyDecoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlEntropyTests.cs`

**Interfaces:**
- Produces: `JxlEntropyDecoder` (internal; histograms, hybrid uint, LZ77, clustering) for Task 12.

**Items:** 20

**Depends on:** Task 4

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlEntropyTests::Decodes_hand_built_streams` (unit, theory): streams the test builds with a test-local bit writer and a test-local rANS encoder (ISO/IEC 18181-1 C.2 run in reverse), each with a known symbol sequence: (a) one context with a simple prefix code of four symbols, (b) one context with a complex prefix code over 20 symbols, (c) one context with an ANS histogram in the flat and the explicit encodings, (d) an LZ77-enabled stream whose copies of length 3 and 70 refer back by distances 1 and 40, (e) three contexts clustered to two by a simple context map, (f) a hybrid-uint config with split exponent 4 decoding the values 0, 15, 16 and 1,000,000; each decodes to its sequence exactly; fails today because the decoder does not exist. The end-to-end check against libjxl is Task 12's comparison with `djxl`.
- `…::Malformed_streams_throw` (unit, theory): a truncated stream, an ANS state out of range and an LZ77 distance before the start throw `MalformedFileException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JxlEntropyTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. ISO/IEC 18181-1 entropy decoding as used by the ICC stream: `U32`/`U64` reads, prefix-coded and ANS histograms, hybrid integer configs, LZ77 with its own context, context map clustering; every count bounded by `MetadataLimits.MaxBlockBytes` before allocation.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JxlEntropyTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): decode JPEG XL entropy streams"`

### Task 12: JPEG XL header and ICC stream decoder

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlHeader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlIccPredictor.cs`
- Create: `src/Darkraise/Imaging/Metadata/IccBlock.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlHeaderTests.cs`

**Interfaces:**
- Consumes: `JxlEntropyDecoder` (Task 11).
- Produces: `JxlHeader.Read`, `JxlHeaderInfo`, `IccBlock` (Contracts).

**Items:** 13, 20

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlHeaderTests::Icc_equals_djxl` (unit, theory over the corpus's JPEG XL files): `JxlHeader.Read` returns `Icc` whose SHA-256 equals the case's `jxl.iccSha256` (null `Icc` when it is null), `Orientation` equal to the case's `jxl.orientation`, and, where the case's `jxl.firstFrameOffset` is not null, `FirstFrameOffset` equal to it (offsets in the codestream, after joining `jxlp` boxes); fails today because the type does not exist.
- `…::Enum_colour_has_no_icc` (unit): a codestream with `want_icc` false returns `Icc` null.
- `…::IccBlock_summary` (unit): `IccBlock.TryGetProfile` returns true for sRGB bytes and false for 200 random bytes.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JxlHeaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Parse `SizeHeader` and `ImageMetadata` (orientation, `want_icc`, colour encoding, extensions skipped by their bit counts), record the bit range of `ImageMetadata`; decode the ICC stream (size, then 41-context symbols, then the ICC predictor of 18181-1 Annex) under `MaxBlockBytes`; `FirstFrameOffset` is the byte after the ICC stream once byte-aligned (and after a preview header when present, not parsed: the offset of the first frame or preview frame).
2. `IccBlock` holds bytes and calls `ColorProfile.Parse` with `ColorProfileLimits`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JxlHeaderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read the JPEG XL header and ICC"`

### Task 13: JPEG XL ICC stream encoder and header writer

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlBitWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlHeaderWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlHeaderWriterTests.cs`

**Interfaces:**
- Consumes: `JxlHeader.Read` (Task 12).
- Produces: `JxlHeaderWriter.Replace` (Contracts).

**Items:** 20

**Depends on:** Task 12

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlHeaderWriterTests::Replace_round_trips` (unit, theory over the corpus's JPEG XL files and five profiles: sRGB, Display P3, a 300 KB LUT profile, a gray profile, a CMYK profile): `Replace` then `JxlHeader.Read` of the new prefix returns the new profile byte for byte, the source's orientation, `want_icc` true, and every other `ImageMetadata` field equal; fails today because the writer does not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JxlHeaderWriterTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Bit writer; re-encode `ImageMetadata` copying the source's bits except `want_icc` (and the colour-encoding fields it implies); ICC stream with the forward predictor, one prefix-code histogram per used context, no LZ77, trivial clustering; pad to a byte boundary; the returned prefix ends where `FirstFrameOffset` content begins.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JxlHeaderWriterTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): encode the JPEG XL ICC stream"`

### Task 14: Segment-container reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataSet.cs`
- Create: `src/Darkraise/Imaging/Metadata/EmbeddedThumbnail.cs`
- Create: `src/Darkraise/Imaging/Metadata/ThumbnailSource.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/IMetadataContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/ContainerScan.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/ResolvedEdit.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/JpegContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/PngContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/WebPContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/GifContainer.cs`
- Create: `tests/Darkraise.Imaging.Testing/MetadataCorpus.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs`

**Interfaces:**
- Consumes: blocks (Tasks 5-10, 12), sniffer (Task 4), read corpus (Task 3).
- Produces: `MetadataReader.Read`/`Parse`, `MetadataSet`, `EmbeddedThumbnail`, `IMetadataContainer`, `ContainerScan`, `BlockLocation`, `ResolvedEdit`, `BlockChange<T>` (Contracts).

**Items:** 1

**Depends on:** Task 3, Task 7, Task 8, Task 10, Task 12

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `MetadataReadConformanceTests::Read_matches_exiftool` (integration, `Category=Conformance`, theory over `read` cases whose container is in a list this task sets to `jpeg, png, webp, gif`): `MetadataReader.Read` gives the case's EXIF, XMP and IPTC values and ICC SHA-256, exact for text, integers and rationals as fractions, 1e-9 for GPS degrees (A1), and the case's `lenient`/`strict` outcome for malformed cases (A17); fails today because `MetadataReader` does not exist.
- `MetadataReadConformanceTests::ToBlocks_returns_stored_bytes` (integration): for whole-block containers `ToBlocks()` returns the stored blocks, JPEG extended XMP joined, IPTC the bare 0x0404 IIM.
- `…::Jpeg_thumbnail_listed` (integration): a JPEG with IFD1 lists one `EmbeddedThumbnail` with `Source` `ExifIfd1` and `FormatId` `jpeg` whose `ReadBytes` equals the thumbnail (A16, JPEG part).
- `…::Parse_reads_blocks_without_container` (integration): `MetadataReader.Parse` of a JPEG case's `ToBlocks()` gives `ContainerId` null and the same EXIF entries, XMP properties and IPTC datasets as `Read`, and a block that does not parse gives the same warning kind as `Read` with offset 0.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. JPEG walker: first EXIF APP1, first standard XMP APP1, extended XMP, APP2 ICC by sequence, every `Photoshop 3.0` APP13 joined, MPF APP2 noted; stops at the first SOS. PNG: `eXIf`, `iTXt XML:com.adobe.xmp`, `iCCP` (inflated, capped), ImageMagick raw-profile fallbacks. WebP through `RiffReader`: `VP8X`, `ICCP`, `EXIF` (with or without `Exif\0\0`), `XMP `. GIF: `XMP DataXMP` and `ICCRGBG1012` extensions.
2. Lenient sequence failures keep earlier blocks with a `Container` warning; `ToBlocks()` per spec §2 (a).
3. `MetadataReader.Parse` parses each block of an `ImageMetadata` with the block readers; offsets in its warnings are block-relative.
4. `ContainerScan`, `BlockLocation`, `ResolvedEdit` and `BlockChange<T>` per Contracts; every adapter's `Rewrite` throws `NotSupportedException` until its rewrite task.
5. `MetadataCorpus` loads `cases.json` through `VerificationAssets.Path`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read segment-container metadata"`

### Task 15: TIFF-family, CR3 and RAF reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Containers/TiffContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/Cr3Container.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/RafContainer.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (container list)
- Create: `tests/Darkraise.Tests/Imaging/Metadata/TiffBlocksTests.cs`

**Interfaces:**
- Consumes: `IMetadataContainer`, `ExifReader`, `ExifLayout` (Tasks 6, 7, 14).

**Items:** 1

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Add `tiff, cr3, raf` to the container list: every TIFF, BigTIFF, DNG, trimmed raw, CR3 and RAF case matches ExifTool (A1), including `dng-original-raw`, `bigtiff-tile-tables` and `tiff-xmp-over-cap` with its XMP warning (A35); fails today because no adapter reads them.
- `TiffBlocksTests::ToBlocks_lays_out_exif_from_ifd0` (unit): a TIFF's `ToBlocks()` EXIF holds IFD0 without strip/tile and block tags and SubIFDs, with Exif, GPS and Interop IFDs and no IFD1, a deferred value left out with a warning (A35).
- `…::Raw_previews_listed` (unit): a trimmed raw lists its preview IFDs' JPEGs with `Source` `PreviewIfd` and `ReadBytes` equal to their bytes (A16).
- `…::Rw2_reads_camera_exif` (unit, on `rw2-trimmed`): when Task 2's RW2 bullet in Assumptions says the camera EXIF lives in `JpgFromRaw`, `Exif.ExifIfd` holds the embedded JPEG's `ExposureTime` and `Thumbnails` lists that JPEG with `Source` `JpgFromRaw`; when it says IFD0, `Exif.ExifIfd` is IFD0's Exif IFD; either way `Exif.ExifIfd.Find(ExifTags.ExposureTime)` equals the case's `ExifIFD:ExposureTime`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|TiffBlocksTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. TIFF: the file is the EXIF block (IFD0 as EXIF's IFD0), block tags read as XMP, IPTC, IRB, ICC; ORF/RW2 headers accepted. RW2 follows Task 2's recorded probe: if its camera EXIF lives in the `JpgFromRaw` JPEG (tag 0x002E), the EXIF model is that JPEG's APP1 EXIF (read through the JPEG walker at the tag's offset) and IFD0's own tags fill only what it lacks; otherwise RW2 is read like the other TIFF raws.
2. CR3: `CMT1`-`CMT4` TIFF structures and the `XMP ` uuid box through `IsoBmffReader`; RAF: the embedded JPEG's EXIF; `ToBlocks()` per spec §2 (b), (c) with `ExifLayout` `ChangeBase`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|TiffBlocksTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read TIFF and raw metadata"`

### Task 16: HEIF, AVIF and JPEG XL reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Containers/HeifContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/JxlContainer.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (container list)

**Interfaces:**
- Consumes: `IMetadataContainer`, `JxlHeader` (Tasks 12, 14).

**Items:** 1, 13

**Depends on:** Task 14

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Add `heif, avif, jxl`: HEIC, AVIF (still and sequence) and JPEG XL cases match ExifTool, JPEG XL ICC matches `djxl` (A1, A31 read part), `heif-zero-length-extent` reads, `heif-major-msf1` and `avif-major-mif1` sniff as `heif` and `avif`, HEIF `thmb` items are listed with `Source` `HeifThumbnailItem` and `ReadBytes` (A16), and `jxl-brob` gives the EXIF of its `brob`-wrapped `Exif` box (A14); fails today because no adapter reads them.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. HEIF/AVIF through `HeifMeta` unchanged: `Exif` item (4-byte offset), `mime` item `application/rdf+xml`, `colr` `prof`/`rICC` of the primary item, `irot`/`imir` noted for Task 17, `thmb`; a `HeifMeta` failure throws in both modes.
2. JPEG XL: boxes `Exif` (4-byte offset), `xml `, `brob` (Brotli), codestream header through `JxlHeader` joined across `jxlp`; bare codestream too; reads no byte from the first frame on.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read HEIF and JPEG XL metadata"`

### Task 17: MWG property reading

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataProperties.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataDateTime.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataLocation.cs`
- Create: `src/Darkraise/Imaging/Metadata/GpsPosition.cs`
- Create: `src/Darkraise/Imaging/Metadata/CameraInfo.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifRational.cs`
- Create: `src/Darkraise/Imaging/Metadata/MwgSlots.cs`
- Create: `src/Darkraise/Imaging/Metadata/MwgReader.cs`
- Modify: `src/Darkraise/Imaging/Metadata/MetadataSet.cs` (`Properties`)
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (MWG assertions)
- Create: `tests/Darkraise.Tests/Imaging/Metadata/MwgReadTests.cs`

**Interfaces:**
- Consumes: `MetadataSet` (Task 14).
- Produces: the Properties entry of Contracts (`MetadataProperties` and its value types, `MwgSlots`).

**Items:** 4, 13

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Assert `Properties` equals the case's MWG composites for every MWG case, the no-digest case included (A9); a disagreement between ExifTool and spec §5's table is recorded as a pending decision for the owner and stops this task; fails today because `Properties` does not exist.
- Assert `Properties.Orientation` equals the case's `orientation` for every HEIF, AVIF and JPEG XL case (A31, A34 read part).
- `MwgReadTests::Orientation_sources` (unit): `heic-irot-disagree` gives `Properties.Orientation` equal to its case's `orientation` (ExifTool's reading, Task 3) and one `Orientation` warning; a HEIC with neither `irot` nor `imir` gives 1 and no warning; a JPEG XL case whose EXIF `Orientation` differs from `jxl.orientation` gives `jxl.orientation` and one `Orientation` warning (A34 read part).
- `…::Irot_table` (unit, theory over `HeifIrot` 0, 90, 180, 270 anticlockwise, each with and without `imir`): the EXIF value equals the row of spec §5's mapping as Task 3's clockwise table states it (anticlockwise 90 → 8, 270 → 6).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|MwgReadTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `MwgSlots` holds spec §5's table (for each property its EXIF IFD kind and tags, IPTC datasets and XMP namespace and path); `MwgReader` applies the reading rules: EXIF wins; XMP over IPTC when the digest matches or IPTC is absent; IPTC over XMP when it does not match or there is no digest and no XMP; with both and no digest, XMP wins and IPTC fills what XMP lacks; orientation sources per container.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|MwgReadTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): reconcile metadata by MWG rules"`

### Task 18: Edits, writer validation and Apply

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataEdit.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWriteResult.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/MetadataWriterTests.cs`

**Interfaces:**
- Consumes: `MetadataReader`, blocks and their `With`/`Without` members (Tasks 5-17), `ResolvedEdit` (Task 14), `MwgSlots` (Task 17).
- Produces: the Edits entry of Contracts, `MetadataWriter.Rewrite`/`Apply`, `MetadataWriteResult`, `MakerNoteOutcome`; `ResolvedEdit` values for the container rewrites.

**Items:** 2

**Depends on:** Task 17

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MetadataWriterTests::Unparsed_block_refuses_edit` (unit, theory; each row once with the typed edit and once with its raw form): a JPEG whose XMP does not parse with `SetRating(3)` / `SetXmpProperty("http://ns.adobe.com/xap/1.0/", "Rating", XmpProperty.Simple("3"))`; whose EXIF IFD0 does not parse with `SetDescription("x")` / `SetExifEntry(Ifd0, ExifTags.ImageDescription, 2, 2, "x\0"u8)`; whose GPS pointer loops with the same two; whose extended XMP fails its MD5 with the same two as the first row: each throws `MalformedFileException` whose message contains the block kind (`Xmp` or `Exif`) and its decimal offset, and the output stream has length 0 (A33 refusal part); fails today because the writer does not exist.
- `…::Container_warning_refuses_rewrite` (unit): a JPEG truncated inside a segment after its EXIF refuses `SetExifEntry(Ifd0, ExifTags.Artist, …)` with `MalformedFileException` and writes no byte.
- `…::Unsupported_kind_refused` (unit, theory): `SetIptc(2, 120, ["x"])` on a GIF and on a PNG, and `SetExifEntry(Ifd0, ExifTags.Artist, …)` on a GIF, throw `NotSupportedException` whose message names the refused kind and the container id (`Iptc` and `gif`, `Iptc` and `png`, `Exif` and `gif`), unlike the adapters' placeholder, and write no byte (A15).
- `…::Apply_targets_formats` (unit): `Apply` of `SetExifEntry(Ifd0, ExifTags.ImageDescription, 2, 2, "x\0"u8)` and `SetXmpProperty(dc, "description", XmpProperty.LangAlt("x"))` to EXIF, XMP and IPTC blocks for `png` returns blocks whose EXIF `ImageDescription` is `x`, whose XMP `dc:description` is `x`, and whose `Iptc` is null; `Apply` of `SetIptc(2, 120, ["x"])` for `png` throws `NotSupportedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataWriterTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `MetadataEdit` records edits in order. `Rewrite` reads the source, resolves raw edits into a `ResolvedEdit` through the blocks' `With`/`Without` members, checks Ruling 19 (a typed edit touches every kind `MwgSlots` gives its property a slot in and the container holds), the container's capabilities and spec §4/§5's `NotSupportedException` refusals, validates fully, then calls the adapter's `Rewrite`; nothing is written before validation ends. A typed edit that passes validation resolves to no block change until Task 24.
2. `Apply` resolves the same way against blocks parsed with `MetadataReader.Parse` for a target format id and returns the new blocks.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataWriterTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): validate metadata edits"`

### Task 19: JPEG rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/JpegContainer.cs`
- Create: `tools/conformance/metadata-rewrite-host/Program.cs`
- Create: `tools/conformance/metadata-rewrite-host/metadata-rewrite-host.csproj`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JpegRewriteTests.cs`
- Modify: `tools/tests/test_metadata_riskiest.py` (the module's maker-note case)

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 18), `ExifLayout`, `ExtendedXmp`, `IrbBlock`, Judge, the Raw and camera sources (Task 2).
- Produces: the Rewrite host entry of Contracts.

**Items:** 2, 5

**Depends on:** Task 18, Task 2

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `JpegRewriteTests::Rewrite_keeps_image_segments` (unit): an EXIF, XMP, ICC and IPTC edit leaves every byte from the first SOS on equal and the output decodes through `CodecRegistry` to the source's pixels (A4); fails today because the JPEG rewrite is missing.
- `…::Large_irb_spans_app13` (unit): an IRB of 100,000 bytes is written as two APP13 segments of at most 65,519 bytes each, each starting `Photoshop 3.0\0`, and reads back whole (A8).
- `…::Mpf_entries_follow` (unit): a two-image MPF JPEG after an EXIF edit has its second image at the MP entry's updated offset, decodable (A35).
- `…::Oversize_exif_refused` (unit): an edit making EXIF 70,000 bytes throws `ImageLimitExceededException` and writes nothing (A35).
- `…::Replace_unreadable_and_remove` (unit, theory over Task 18's four unparsed-block JPEGs): the raw edit of that row with `ReplaceUnreadableBlocks` writes, the output reads back with the edited value, and `MetadataWriteResult.ReplacedBlocks` holds the block's kind; `Remove(MetadataKinds.Xmp)` on the unparsed-XMP file writes an output with no XMP APP1 (A33 write part).
- `…::Thumbnail_edits` (unit): `SetThumbnail(jpeg)` on a JPEG without IFD1 gives an output whose `Thumbnails` lists one `ExifIfd1` thumbnail whose `ReadBytes` equals `jpeg`; `RemoveThumbnail()` on a JPEG with IFD1 gives `Exif.Ifd1` null and no thumbnail listed; each output decodes to the source's pixels.
- `tools/tests/test_metadata_riskiest.py::test_module_maker_notes_survive` (integration, the camera JPEGs of Task 2's `metadata-raw/source.json`): the rewrite host grows the EXIF block of `camera-canon-jpeg` and `camera-sony-jpeg` with `SetExifEntry(Ifd0, Artist, <200 × 'x'>)`, and the judge, with Task 2's tag list, reports `"ok": true` and the host's result has `MakerNote` `Kept` (A5, riskiest assumption); a failure stops the run for the owner.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JpegRewriteTests" ; timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. New segments replace every old segment of their kind at the first one's place, after SOI and APP0; EXIF laid out `KeepBase`, IFD1 written, replaced or removed for the thumbnail edits (its JPEG after the IFD, `JPEGInterchangeFormat` and its length set); XMP extended when over 65,502; ICC chunked (refuse more than 255); IRB split across APP13; MPF entries updated by the primary length change and the byte change after the MP header; copy from the first SOS on.
2. The host project `tools/conformance/metadata-rewrite-host` (console, references `Darkraise`) with its `--rewrite` command per Contracts.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JpegRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: PASS; the riskiest assumption bullet for maker notes in Assumptions is updated with this command and date

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests tools && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(imaging): rewrite JPEG metadata in place"`

### Task 20: PNG, WebP and GIF rewrites

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/PngContainer.cs`
- Modify: `src/Darkraise/Imaging/Metadata/Containers/WebPContainer.cs`
- Modify: `src/Darkraise/Imaging/Metadata/Containers/GifContainer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/SegmentRewriteTests.cs`

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 18).

**Items:** 2

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `SegmentRewriteTests::Png_places_chunks` (unit): an EXIF, XMP and ICC edit writes `iCCP` before `PLTE`, `eXIf` and `iTXt` before the first `IDAT` with valid CRCs, removes raw-profile chunks of rewritten kinds and `sRGB` on an ICC edit, and decodes to the source's pixels (A4); fails today because the rewrite is missing.
- `…::Png_cicp_refuses_icc` (unit): `SetIccProfile` on a PNG with `cICP` throws `NotSupportedException` with no byte written (A15).
- `…::WebP_simple_gains_vp8x` (unit, theory over a `VP8` and a `VP8L` file with alpha): adding EXIF writes a `VP8X` whose canvas and alpha flag match the bitstream, RIFF size and padding correct, decoding to the source's pixels (A11).
- `…::Gif_extensions` (unit): XMP and ICC extensions are written after the global table, before the first image, and the GIF decodes to the source's frames; a raw EXIF edit throws `NotSupportedException` (A15).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "SegmentRewriteTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Per spec §4 rows; PNG CRC through `Darkraise.IO.Crc32`; `iCCP` deflated with `System.IO.Compression.ZLibStream` at a fixed level.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "SegmentRewriteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): rewrite PNG, WebP and GIF metadata"`

### Task 21: TIFF append-only rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/TiffContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/TiffAppendWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/TiffRewriteTests.cs`

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 18), `ExifLayout`, the JPEG rewrite (Task 19).

**Items:** 2, 3

**Depends on:** Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `TiffRewriteTests::Append_only` (unit): a description edit on a TIFF gives an output whose bytes equal the source's except the repointed pointers and the zeroed ranges, with the new IFD after the source's end; strips keep their offsets (A12, A4); fails today because the rewrite is missing.
- `…::Remove_gps_zeroes` (unit, theory over TIFF and DNG): `RemoveExifEntry(Ifd0, 0x8825)` (the GPS pointer, which removes the GPS IFD) leaves no source GPS rational bytes anywhere, every unreferenced range is zeros, and every other byte is unchanged (A32).
- `…::Classic_4gib_refused` (unit): a classic TIFF source whose size plus the new metadata passes 4 GiB (a synthetic `IByteSource` reporting that length) throws before any byte.
- `…::Thumbnail_edits_refused` (unit): `SetThumbnail` and `RemoveThumbnail` throw `NotSupportedException` (A15).
- `…::Later_pages_untouched` (unit): a three-page TIFF keeps its third IFD's offset and bytes.
- `…::Rw2_rewrite` (unit, on `rw2-trimmed`): `SetExifEntry(Ifd0, ExifTags.Artist, …)` writes an output that reads back with the new `Artist` and the source's `ExposureTime`; when Task 2 found the camera EXIF in `JpgFromRaw`, the edit lands in a new copy of that JPEG appended at the end with tag 0x002E repointed, its old bytes zeroed and its image segments from SOS on equal to the source's; otherwise the RW2 rewrites like any TIFF.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "TiffRewriteTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Copy the source, append changed IFDs and their values (BigTIFF entries when the source is BigTIFF; unknown types verbatim), repoint the header or parent pointer, zero every range this rewrite unreferences unless another remaining entry references it.
2. RW2 per Task 2's probe: when its camera EXIF lives in `JpgFromRaw`, an EXIF edit rewrites that embedded JPEG with Task 19's JPEG rewrite into the appended data, repoints 0x002E and its length, and zeroes the old JPEG.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "TiffRewriteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): rewrite TIFF metadata append-only"`

### Task 22: HEIF and AVIF rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/HeifContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/HeifMetaWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/HeifRewriteTests.cs`
- Modify: `tools/tests/test_metadata_riskiest.py` (the module's HEIF case)

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 18), Judge, the rewrite host (Task 19).

**Items:** 2, 3

**Depends on:** Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `HeifRewriteTests::Image_items_unchanged` (unit, theory over HEIC, AVIF still, AVIF sequence with `moov`, zero-length extent): an EXIF, XMP and ICC edit leaves every image item's bytes equal (A4, A13), zero-length extents made explicit, shifted `iloc`/`stco` entries pointing at the same bytes; fails today because the rewrite is missing.
- `…::Old_extents_zeroed` (unit): `RemoveExifEntry(Ifd0, 0x8825)` (the GPS pointer, which removes the GPS IFD) and `Remove(MetadataKinds.Xmp)` on a HEIC leave no old Exif/XMP bytes and the old extents are zeros unless another item references them (A32).
- `…::Refusals` (unit, theory): `moof`, `saio`, an `iloc` inside `trak`, and an `stco` shift past 4 GiB throw `UnsupportedFormatException` with no byte written (A13).
- `test_metadata_riskiest.py::test_module_heif_rewrite` (integration): the host rewrites the corpus HEIC and AVIF with `SetExifEntry(Ifd0, Artist, "B")` and an XMP edit, and the judge with `--pixels heif`/`avif` reports `"ok": true`: `heif-dec`/`avifdec` decode to the source's pixels and ExifTool reads the new values (riskiest assumption); a failure stops the run for the owner.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "HeifRewriteTests" ; timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Rebuild `meta` (`iinf`, `iloc`, `iref cdsc`, `ipco`/`ipma` for `colr`, replacing `prof`/`rICC` and keeping `nclx`), new items' data in a new `mdat` at the end, explicit lengths for zero-length extents, a size-0 last box made explicit, shift only offsets past the old `meta`, widen fields when needed, stream the `stco`/`co64` shift, zero old extents.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "HeifRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: PASS; the HEIF bullet in Assumptions is updated with the command and date

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests tools && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(imaging): rewrite HEIF and AVIF metadata"`

### Task 23: JPEG XL rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/JxlContainer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlRewriteTests.cs`
- Modify: `tools/tests/test_metadata_riskiest.py` (the module's JPEG XL case)

**Interfaces:**
- Consumes: `JxlHeaderWriter.Replace` (Task 13), `ResolvedEdit` (Task 18), the rewrite host.

**Items:** 2, 3, 20

**Depends on:** Task 13, Task 19

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `JxlRewriteTests::Bare_codestream_wrapped` (unit): EXIF and XMP on a bare codestream give a container whose `jxlc` holds the codestream byte for byte (A14); fails today because the rewrite is missing.
- `…::Icc_replaced_frames_kept` (unit, theory over lossless and XYB, bare and container): `SetIccProfile` gives a file whose `JxlHeader` returns the new profile and whose bytes from the first frame on equal the source's (A31, A4).
- `…::Refusals` (unit, theory): `jbrd` with an EXIF, XMP or ICC edit, `jxli` or headers over several `jxlp` with an ICC edit, and `Remove(MetadataKinds.Icc)`, throw `NotSupportedException` with no byte written (A15, A31).
- `test_metadata_riskiest.py::test_module_jxl_icc` (integration, lossless and XYB, bare and in a container): `djxl --icc_out` on the host's `SetIccProfile` output reports the new profile (libjxl reads the module's own ICC encoding), decodes without error, and a lossless file decodes to the source's samples (riskiest assumption); a failure stops the run for the owner.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JxlRewriteTests" ; timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Boxes replaced or added before the codestream; bare codestream wrapped (signature, `ftyp`, `jxlc`); ICC: `Replace` then copy from `FirstFrameOffset`, updating the holding box's size; refusals per spec §4.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JxlRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: PASS; the JPEG XL bullet in Assumptions is updated with the command and date

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests tools && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(imaging): rewrite JPEG XL metadata"`

### Task 24: MWG typed edits

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MwgWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/MwgWriteTests.cs`

**Interfaces:**
- Consumes: `MetadataEdit`, `MetadataWriter` (Task 18), every rewrite (Tasks 19-23).

**Items:** 4

**Depends on:** Task 23

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `MwgWriteTests::Typed_edit_writes_every_slot` (unit, theory over containers and the ten properties of A10): the output read back holds the value in every block of spec §5 the container holds, IPTC only when the source had it (1:90 UTF-8, digest updated), and `UnplacedProperties` lists the properties with no slot (A10); fails today because a typed edit that passes validation resolves to no block change (Task 18).
- `…::Orientation_refused` (unit, theory over HEIF, AVIF, JPEG XL): `SetOrientation(6)` throws `NotSupportedException` and writes no byte (A34).
- `…::RemoveGps_removes_every_slot` (unit, theory over TIFF, DNG, HEIC, JPEG): `RemoveGps()` leaves no source GPS rational bytes and no XMP `exif:GPS*` property in the output, and in the TIFF, DNG and HEIC outputs every range it unreferenced is zeros (A32 typed part).
- `…::Typed_edit_on_unparsed_block` (unit, theory over Task 18's four unparsed-block JPEGs with their typed edit): with `ReplaceUnreadableBlocks` the edit writes, reads back with the new value, and `ReplacedBlocks` holds the block's kind (A33 typed part).
- `…::No_time_stamp` (unit): two rewrites of one edit produce identical bytes, and no `xmp:MetadataDate` or `ModifyDate` appears unless edited.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MwgWriteTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `MwgWriter` expands each typed setter through `MwgSlots` (Task 17) into raw block changes by spec §5's writing rules: EXIF when the container holds EXIF; IPTC only when the source has IPTC, then 1:90 set to UTF-8 and the IRB's 0x0425 digest replaced by `IrbBlock.Digest` of the new IIM; XMP wherever the container holds XMP, a new packet when the source has none; a property with no slot in any block the container holds goes to `UnplacedProperties`; `SetOrientation` on `heif`, `avif` and `jxl` is refused during validation; no date or tool name is written unless edited. `MetadataWriter` replaces Task 18's no-change resolution of typed edits with this expansion.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MwgWriteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): write MWG properties"`

### Task 25: Engine open through the module

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`
- Modify: `src/Darkraise/Imaging/ImportWarning.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/OpenMetadataTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/CodecParityTests.cs`
- Test: `tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicTiffMetadataTests.cs`

**Interfaces:**
- Consumes: `MetadataReader.Read`, `ToBlocks()` (Tasks 14-17).
- Produces: `ImportWarningKind.MetadataUnreadable` (Contracts).

**Items:** 6

**Depends on:** Task 17

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `OpenMetadataTests::Open_uses_module_blocks` (integration): opening a JPEG with extended XMP and a PNG with raw-profile fallbacks gives `DocumentMetadata` blocks equal to `MetadataReader.Read(...).ToBlocks()` (A35); fails today because open stores the codec's blocks.
- `…::Unreadable_block_warns` (integration): a JPEG with broken XMP opens with one `ImportWarning` of kind `MetadataUnreadable` and message `Xmp at <offset>: <cause>`.
- `…::Unsupported_source_keeps_codec_blocks` (integration): a BMP opens with today's blocks and no warning.
- `WicTiffMetadataTests::Open_tiff_through_wic` (integration, Windows suite, proven by Task 31's `windows=true` dispatch): opening the corpus TIFF with EXIF, XMP and ICC through a `DocumentManager` whose registry has `AddWindowsCodecs()` (so `WicTiffCodec` decodes it) gives `DocumentMetadata` EXIF, XMP and ICC bytes equal to `MetadataReader.Read(...).ToBlocks()` (A35).
- `CodecParityTests::Codec_and_module_agree` (integration, theory over corpus files a codec decodes with one plain block of a kind): the codec's `ImageInfo` EXIF, XMP and ICC bytes equal `ToBlocks()` for that kind and the codec's orientation equals `Properties.Orientation` (A36).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "OpenMetadataTests|CodecParityTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. In open, for a sniffed container of the module, read with the decode request's token and fill the three blocks from `ToBlocks()`; on a module failure keep the codec's blocks; map each warning to an `ImportWarning`; keep `ExifOrientation` from the decoder. Grep `ImportWarningKind` switch sites (`rg -n "ImportWarningKind\." src`) and add the new member where a switch is exhaustive.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "OpenMetadataTests|CodecParityTests|DocumentManager"`
Expected: PASS (`WicTiffMetadataTests` needs WIC and is proven by Task 31's Windows dispatch)

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging tests/Darkraise.Win32UI.Tests/Imaging/Codecs/WicTiffMetadataTests.cs && git commit -m "feat(imaging): open metadata through the module"`

### Task 26: Export policies and filtering

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataFilter.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataScope.cs`
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportService.cs`
- Modify: `src/Darkraise/Imaging/Formats/FormatTypes.cs` (`MetadataPolicy`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExportMetadataTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/PresetPolicyTests.cs`

**Interfaces:**
- Consumes: `MetadataWriter.Rewrite` (Tasks 18, 19), `ExtendedXmp` (Task 10).
- Produces: `MetadataFilter`, `MetadataScope` (Contracts).
- Produces: `MetadataPolicy.StripLocation`, `CopyrightOnly`; export warning codes (Contracts).

**Items:** 6, 15

**Depends on:** Task 25

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ExportMetadataTests::StripLocation_removes_location` (integration): export of a document with GPS, XMP `exif:GPS*`, `drone-dji:GpsLatitude`, IPTC 2:26/2:27/2:90/2:92/2:95/2:100/2:101, `Iptc4xmpCore:CountryCode`, `LocationCreated`/`LocationShown` and a maker note writes none of them and keeps every other block (A22); fails today because the policy does not exist.
- `…::CopyrightOnly_keeps_rights` (integration): only §7's rights properties and the ICC profile `ExportColorMode` allows remain (A22).
- `…::Ifd1_removed` (integration, theory over the four policies): no exported EXIF has IFD1 (A22).
- `…::Unparsed_blocks` (integration, theory over Task 18's four unparsed-block JPEGs): the unparsed block is carried as stored with `export.metadata-unreadable` under `Preserve` and dropped with `export.metadata-not-carried` under `StripLocation` (A33).
- `…::Extended_xmp_export` (integration): a JPEG export under `Preserve` of a document opened from an extended-XMP JPEG writes extended XMP reading back equal to `XmpBlock`, with no oversize warning, and segments from SOS on equal to the export without XMP (A37).
- `PresetPolicyTests::New_policies_round_trip` (unit): `ExportPresetStore.Save` of presets holding `StripLocation` and `CopyrightOnly` writes the names `"StripLocation"` and `"CopyrightOnly"`, and `Load` returns equal presets; an `export-presets.json` with `Preserve` and `StripAll` written by the current code loads unchanged (A24 store part); fails today because the members do not exist.
- `ExportMetadataTests::Metadata_export_bytes_unchanged` (integration, characterization, written and run before Step 3): a document carrying an EXIF block without IFD1, an XMP packet, IPTC and an ICC profile, exported to `jpeg`, `png` and `webp` under `Preserve` and `StripAll`, gives the SHA-256 values recorded from the unchanged code at this task's start (first run with empty expected values, the printed hashes pasted into the test); it passes before Step 3 and must still pass after (A23). The existing `ExportBaselineTests.Srgb_export_bytes_are_pinned` pins the metadata-free exports and must pass unchanged.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExportMetadataTests|PresetPolicyTests"`
Expected: FAIL (except `Metadata_export_bytes_unchanged`, which passes)

- [ ] **Step 3: Implement**

1. `MetadataFilter.Apply` per `MetadataScope` (spec §7 lists), removing IFD1 under every scope except an EXIF block carried as stored; `ExportService` maps `MetadataPolicy` to `MetadataScope`, keeps support warnings, `DropOversizeMetadata` and its stamp measuring; a JPEG target with XMP over one segment encodes without XMP into a pooled buffer and runs `Rewrite` with `SetXmpPacket`.
2. `MetadataPolicy` gains `StripLocation`, `CopyrightOnly` after the existing two.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExportMetadataTests|ExportBaselineTests|Export|Preset"`
Expected: PASS, `Metadata_export_bytes_unchanged` and `Srgb_export_bytes_are_pinned` included

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging && git commit -m "feat(imaging): export metadata policies"`

### Task 27: Export As dialog and presets

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsViewModel.cs`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs` (its `MetadataLabels`)
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsDialogTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs`
- Create: `tests/Darkraise.Imaging.Editor.Tests/EditorSettingsMetadataPolicyTests.cs`

**Interfaces:**
- Consumes: `MetadataPolicy` values (Task 26).

**Items:** 6

**UI/UX:** UI-1, UX-1, UX-2, UX-3

**Depends on:** Task 26

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsDialogTests.cs::Metadata_combo_lists_four_policies` (unit, editor suite): the dialog built through `ExportAsDialog.ShowAsync` has a Metadata combo whose items are "Preserve metadata", "Remove location", "Copyright and creator only", "Strip all metadata" in that order, and whose selected index is 0, 1, 2, 3 for `vm.Metadata` `Preserve`, `StripLocation`, `CopyrightOnly`, `StripAll`, also after applying a preset holding each (A25 UI-1, UX-2); fails today because the combo has two items.
- `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs::Choosing_each_policy_sets_metadata` (unit, editor suite, theory over the four policies): setting the item sets `vm.Metadata` to that policy and `BuildSettings().Metadata` equals it (A25 UX-1); fails today for the two new policies.
- `tests/Darkraise.Imaging.Editor.Tests/EditorSettingsMetadataPolicyTests.cs::Default_policy_round_trips` (unit, editor suite, theory over `StripLocation`, `CopyrightOnly`): an `ExportDefaultsSettings` with that `Metadata` serialises with the policy's name and deserialises equal (A24 editor part); it passes as soon as Task 26's members exist and is A24's proof, not this task's red.

- [ ] **Step 2: Run test to verify it fails**

Run: `rg -n "StripLocation|CopyrightOnly" src/Darkraise.Imaging.Editor tests/Darkraise.Imaging.Editor.Tests` (the editor suite is refused off Windows: `tools/test.sh --project editor` runs on the Windows dispatch of Task 31)
Expected: matches only in the three test files; the tests' red is the editor's missing items, observed on Windows

- [ ] **Step 3: Implement**

1. Add the two items and labels in UI-1's order; no other control moves; Tab order unchanged. `EditorSettingsRecords.cs` needs no edit: `LenientEnumConverter<MetadataPolicy>` stores the name, which `Default_policy_round_trips` proves. Grep every `MetadataPolicy` switch in the editor (`rg -n "MetadataPolicy\." src/Darkraise.Imaging.Editor`) and cover the new values. Add a demo note if the dialog has a demo entry (`ImageEditorSurfacesDemo` state `dialog-ExportAs` already shows it).

- [ ] **Step 4: Run test to verify it passes**

Run: `rg -n "MetadataPolicy\." src/Darkraise.Imaging.Editor` and `tools/build.sh src/Darkraise/Darkraise.csproj`
Expected: every `MetadataPolicy` switch in the editor names the four members; core builds; the editor tests pass on Task 31's Windows dispatch

- [ ] **Step 5: Commit**

`git add src tests && git commit -m "feat(editor): offer the new metadata policies"`

### Task 28: Rewrite corpus and raw corpus

**Files:**
- Modify: `tools/conformance/metadata_generate.py`
- Modify: `tools/conformance/generate.py` (formats `metadata-rewrite` kind `encode`, `metadata-raw`; materialize support for `metadata-raw`)
- Modify: `tools/conformance/metadata-rewrite-host/Program.cs` (case runner beside Task 19's `--rewrite` command)
- Modify: `.github/workflows/ci.yml` (the `references` job's `setup-dotnet` condition)
- Create: `tests/assets/verification/conformance/metadata-rewrite/encode.json`
- Create: `tests/assets/verification/conformance/metadata-rewrite/references/*`
- Create: `tests/assets/verification/conformance/metadata-raw/cases.json`
- Create: `tests/assets/verification/conformance/metadata-raw/references/*`
- Create: `tests/Darkraise.Tests/Imaging/Conformance/MetadataRewriteConformanceTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Conformance/MetadataRawCorpusTests.cs`
- Modify: `tests/assets/verification/register.json`

**Interfaces:**
- Consumes: Judge (Task 1), the Raw and camera sources (Task 2), the Rewrite host (Task 19), every rewrite (Tasks 19-24).
- Produces: the host's `--cases` and `--blocks-to-jpeg` commands (Contracts).

**Items:** 2, 3, 5, 8

**Depends on:** Task 24

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `MetadataRewriteConformanceTests::Rewrite_matches_judged_hash` (integration, `Category=Conformance`): every `metadata-rewrite` case's rewrite produces the recorded SHA-256 (inflated hash for written deflate streams), reads back through `MetadataReader` with the edited and untouched values, and JPEG, PNG, WebP and GIF outputs decode to the source's pixels (A3, A5, A13, A31); fails today because the corpus does not exist.
- `tools/tests/test_metadata_generate.py::test_rewrite_coverage` (unit): `metadata-rewrite/encode.json` holds the case ids `jpeg-grow-makernote-canon`, `-nikon`, `-sony`, `-fujifilm`, `-olympus`, `-panasonic`, `-pentax` (A5), `tiff-makernote-shift-to-jpeg` (A5, a `--blocks-to-jpeg` case over a trimmed raw whose maker note has `OffsetBase` `TiffHeader` and parses as an IFD), `jpeg-extended-xmp-write` (A7), `heic-exif-xmp-icc`, `avif-still-exif-xmp-icc`, `avif-sequence-moov`, `heif-zero-length-extent-rewrite` (A13), `jxl-lossless-icc-bare`, `jxl-lossless-icc-box`, `jxl-xyb-icc-bare`, `jxl-xyb-icc-box`, `jxl-bare-add-exif-xmp` (A14, A31), `png-exif-xmp-icc` (inflated hash), `webp-vp8-add-exif`, `webp-vp8l-alpha-add-exif` (A11), `gif-xmp-icc`, `tiff-description`, `dng-remove-gps`, `heic-remove-gps` (A32), and every case has `edit`, `judge`, `tags` and a 64-hex `hash`; fails today because the corpus does not exist.
- `…::test_raw_corpus_text_committed` (unit): `metadata-raw` commits `source.json` (Task 2), `cases.json` and `references/`, every case names a `source.json` id, read cases exist for every raw format and the two camera JPEGs, rewrite cases `camera-canon-grow` and `camera-sony-grow` exist with a hash, and no file is committed under `cases/`.
- `MetadataRawCorpusTests::Raw_reads_and_rewrites` (integration, `Category=Corpus`, skipped with a reason when `metadata-raw/cases/` is not materialized): every read case matches its committed ExifTool reference values (A1), and `camera-canon-grow` and `camera-sony-grow` produce their recorded SHA-256 and read back with maker-note bytes equal to the source's (A5 under `corpus=true`).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataRewriteConformanceTests|MetadataRawCorpusTests" ; timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `metadata-rewrite`: the generator builds the host, runs each case's edit over `conformance/metadata` inputs, judges each output with `metadata_judge.py` and fails on any failure, then records the hash (spec §8). Generation fits the `references` job's 15-minute limit and its generate-twice comparison.
2. `metadata-raw`: the sources Task 2 pinned, references from ExifTool, `cases/` fetched by URL and SHA-256 at materialize; its rewrite cases are judged at generation like `metadata-rewrite`'s; read and rewrite cases run under `corpus=true` through `MetadataRawCorpusTests`.
3. The host's `--cases` and `--blocks-to-jpeg` commands per Contracts.
4. `ci.yml`: add `metadata-rewrite` to the `references` job's `setup-dotnet` condition; `portable-tests.yml`'s "Generate the nightly corpora" already materializes every `generated` asset, so `metadata-raw` needs only its register entry.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataRewriteConformanceTests|MetadataRawCorpusTests" && timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v && timeout 1800 python3 tools/conformance/generate.py metadata-rewrite --verify && timeout 1800 python3 tools/conformance/generate.py metadata-raw --materialize tests/assets/verification/conformance/metadata-raw && tools/test.sh --project core --timeout 900 "MetadataRawCorpusTests"`
Expected: PASS; the last run reads the materialized raws, not skipped

- [ ] **Step 5: Commit**

`git add tools tests .github && git commit -m "test(conformance): add the metadata rewrite corpus"`

### Task 29: Robustness, bounded work and fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MetadataReadTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MetadataRewriteTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/XmpTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/JxlHeaderTarget.cs`
- Create: `tests/Darkraise.Tests/Imaging/Metadata/MetadataRobustnessTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Fuzzing/MetadataFuzzTargetTests.cs`
- Create: `tests/assets/verification/fuzz/metadata-read/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/metadata-read/metadata-read.dict`
- Create: `tests/assets/verification/fuzz/metadata-read/corpus/*`
- Create: `tests/assets/verification/fuzz/metadata-rewrite/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/metadata-rewrite/metadata-rewrite.dict`
- Create: `tests/assets/verification/fuzz/metadata-rewrite/corpus/*`
- Create: `tests/assets/verification/fuzz/xmp/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/xmp/xmp.dict`
- Create: `tests/assets/verification/fuzz/xmp/corpus/*`
- Create: `tests/assets/verification/fuzz/jxl-header/campaigns.jsonl`
- Create: `tests/assets/verification/fuzz/jxl-header/jxl-header.dict`
- Create: `tests/assets/verification/fuzz/jxl-header/corpus/*`
- Modify: `tests/assets/verification/register.json` (the four `fuzz/<id>/**` assets)
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/PngDecodeTargetTests.cs` (its `Ids` list)
- Modify: `tests/Darkraise.Tests/Imaging/Fuzzing/fuzz-harness.acceptance.cs` (its `AllIds` list)

**Interfaces:**
- Consumes: the public API (Contracts).
- Produces: the four fuzz targets (Contracts).

**Items:** 7

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `MetadataRobustnessTests::Truncations_and_corruptions` (unit): for one file per container of at most 8 KiB every truncation and single-byte corruption, and for other corpus files up to 64 KiB a truncation at each block boundary and at 64 even offsets, read and rewritten, give a result or a `FileFormatException` subclass, no call over 10 s, no allocation over four times the input plus 1 MiB (A19); it guards code already written, so its red is a fault the sweep finds (fixed in Step 3) or none.
- `…::Limits_before_allocation` (unit, theory over each cap, each case limit set one below the input's count): `MaxIfds`, `MaxTotalBytes`, `MaxNestingDepth`, `MaxBoxes` and `MaxItems` throw `ImageLimitExceededException` in lenient and strict mode; `MaxBlockBytes`, `MaxEntriesPerIfd` (outside a TIFF-family IFD0), `MaxXmpElements`, `MaxXmpDepth` and `MaxIptcDataSets` throw `ImageLimitExceededException` in strict mode and in lenient mode give exactly one warning of the block's kind, that block absent and the other blocks present; a TIFF-family IFD0 over `MaxEntriesPerIfd` throws in both modes; in every row `GC.GetAllocatedBytesForCurrentThread` grows by less than the value the cap refused (A18).
- `…::Cancellation_checkpoints` (unit, theory): a token cancelled from a counting `IByteSource` after N reads stops each reader and writer with `OperationCanceledException` (A20).
- `…::Bounded_reads` (unit): a counting `IByteSource` over a JPEG, TIFF, PNG, HEIC, AVIF, CR3 and JPEG XL reads none of spec §9's image-data bytes; a 200 MB synthetic TIFF rewrite rents at most the read structure plus twice the written metadata plus 1 MiB (A21).
- `MetadataFuzzTargetTests::Registered_with_their_stores` (unit, theory over `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header`): each is found by `FuzzTargets.Find` and its `SourcePaths` contain `src/Darkraise/Imaging/Metadata` (A28; the existing `FuzzStoreTests` checks every target's dictionary, store and register asset, and `PngDecodeTargetTests.Registry_lists_every_target` and `fuzz-harness.acceptance.cs` pin the id list, which gains the four ids in order); fails today because the targets do not exist.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataRobustnessTests|MetadataFuzzTargetTests"`
Expected: FAIL (`MetadataFuzzTargetTests`)

- [ ] **Step 3: Implement**

1. The four targets per spec §6 with `FuzzBudgets` and seeds from the read corpus, their stores (`corpus/`, dictionary, empty `campaigns.jsonl`) and register assets as the simple-formats targets have them; fix any reader or writer fault the sweep finds, each with its own failing test first.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataRobustnessTests|MetadataFuzzTargetTests|FuzzStoreTests|PngDecodeTargetTests|FuzzHarness" && python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz_floor.py` names only `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header` below their floor (A28)

- [ ] **Step 5: Commit**

`git add tests && git commit -m "test(imaging): fuzz and harden metadata"`

### Task 30: NativeAOT checks and documentation

**Files:**
- Create: `tests/Darkraise.AotTests/Modules/MetadataChecks.cs` (one check per folder: `Imaging/Metadata`, `/Exif`, `/Xmp`, `/Iptc`, `/Jxl`, `/Containers`)
- Modify: `.github/workflows/ci.yml` (its `--minimum-expected-checks` values)
- Modify: `.github/workflows/portable-tests.yml` (its `--minimum-expected-checks` value)
- Modify: `tests/Darkraise.AotTests/README.md` (the check count)
- Modify: `src/Darkraise/Imaging/README.md` ("Metadata")
- Modify: `CHANGELOG.md`
- Modify: `CLAUDE.md` (1a and Imaging lines)
- Create: `tests/Darkraise.Tests/Imaging/ReadmeMetadataTests.cs`

**Interfaces:**
- Consumes: the public API.

**Items:** 8

**Depends on:** Task 27

**Evaluation:** files 2 - spec 2 - coupling 0 - risk 0 = 4

- [ ] **Step 1: Write the failing test**

- `ReadmeMetadataTests` (unit): bodies marked `// README:metadata` (read, typed edit, rewrite, export policy) equal the README samples through the existing README sample guard; fails today because neither exists.
- `ModuleGuardTests` (existing) fails today because `Imaging/Metadata` folders have no check.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ReadmeMetadataTests|ModuleGuardTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. AOT checks read and rewrite in-memory JPEG, PNG, WebP, GIF, TIFF, HEIF and JPEG XL with XMP; raise the minimum check counts by six at the four places (`rg -n "minimum-expected-checks" .github tests/Darkraise.AotTests`).
2. README section (lenient reading, Ruling 19, growth of TIFF/HEIF files per rewrite, orientation as the stored-to-displayed transform, TIFF raws judged by ExifTool only, caller's temporary file for in-place replacement); CHANGELOG; CLAUDE.md lines.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ReadmeMetadataTests|ModuleGuardTests|CorePortability" && export AOT_OUT=$(mktemp -d) && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2 --disable-build-servers' && "$AOT_OUT/darkraise-aot" --expect v128 --module Imaging/Metadata && tools/warnings.sh core Imaging/Metadata/`
Expected: PASS; the AOT app reports the six checks passed; `tools/warnings.sh` exits 0, no warning under `Imaging/Metadata/` (A30)

- [ ] **Step 5: Commit**

`git add tests src CHANGELOG.md CLAUDE.md && git commit -m "docs(imaging): document the metadata module"`

### Task 31: CI evidence and campaigns

**Files:**
- Modify: `tests/assets/verification/fuzz/metadata-read/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/metadata-rewrite/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/xmp/campaigns.jsonl`
- Modify: `tests/assets/verification/fuzz/jxl-header/campaigns.jsonl`
- Modify: `docs/dforge/registers/2026-12-10-image-metadata.md` (the evidence column of rows 1-8, 13, 15, 20)

**Interfaces:**
- Consumes: everything.

**Items:** 7, 8

**Depends on:** Task 30

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because this task runs the existing gates and CI legs; its faults are caught by `fuzz_floor.py`, the conformance verify dispatches and the CI suites**

- [ ] **Step 2: Push and dispatch**

1. `git merge master` (resolve, re-run the integration check), `ALLOW_PUSH=1 git push origin HEAD:feat/image-metadata`.
2. `tools/ci-dispatch.sh references=metadata:verify`, `references=metadata-rewrite:verify`, `corpus=true`, `windows=true`, `macos=true`, `aot=true`, each until green (`--expect-step "Corpus tests"` for `corpus=true`); the Windows dispatch proves A25 and the TIFF open case; record A26 `unverifiable` until the owner accepts a Windows capture.

- [ ] **Step 3: Run the campaigns and gates**

Run (campaigns run on hosted runners, on the pushed branch): for each id of `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header`, `tools/ci-dispatch.sh --expect-step Campaign fuzz=<id> fuzz_minutes=61` (61 minutes = 3,660 s), then `gh run download <run id> -D /var/tmp/fuzz-<id>` and `python3 tools/fuzz/run.py take /var/tmp/fuzz-<id>/<artifact dir>` (add `--repros` when its `fuzz-report.json` lists a finding); a finding is a defect: reproduce it with the committed repro, fix it by dforge:systematic-debugging with a test, push, and run that target's campaign again. Then `python3 tools/gates/fuzz_floor.py` prints `fuzz floor: met` (A29), and the integration check passes.

- [ ] **Step 4: Verify**

Run: `tools/ci-wait.sh` per dispatch; every named step succeeded. Then `git diff --stat master -- src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels src/Darkraise/IO/Containers` prints nothing (A27).

- [ ] **Step 5: Commit**

`git add tests docs && git add -f docs/dforge/registers/2026-12-10-image-metadata.md && git commit -m "test(imaging): record metadata campaigns"`
