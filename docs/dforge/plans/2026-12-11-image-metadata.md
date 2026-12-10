# Image Metadata Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: dforge:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add the portable `Darkraise.Imaging.Metadata` module that reads and rewrites EXIF, XMP, IPTC-IIM and ICC in place across JPEG, PNG/APNG, WebP, GIF, TIFF/BigTIFF/DNG and the TIFF raws, HEIF/AVIF and JPEG XL (CR3 and RAF read only), with MWG-reconciled typed properties, and put the engine's open and export and the Export As dialog on it.

**Architecture:** References and the judge come first: ExifTool 13.x, libheif/libavif and libjxl are pinned and wrapped by one judge script, and the riskiest assumptions are checked as soon as the code they cover exists (maker notes in Task 18, HEIF offsets in Task 21, the JPEG XL header in Task 22), each a stop for the owner on a miss. The module sits beside Resampling and Color above the codec module, with its own walkers, sniffer and TIFF writer so that no file under `Imaging/Codecs`, `Imaging/Pixels` or `IO/Containers` changes. Blocks (EXIF, IPTC, XMP, the JPEG XL header) are built before the container reads, then the writer, the rewrites, the MWG edits, the engine and dialog, and last the corpora, fuzz targets, NativeAOT checks, documentation and CI evidence.

**Tech Stack:** C# 13 / .NET 10, core BCL only (`System.Xml`, `System.IO.Compression`, `System.Security.Cryptography.MD5`); xUnit v3 in `Darkraise.Tests`; Python 3 generators; ExifTool 13.x (Perl), libheif, libavif, libjxl as references at generation only.

**Spec:** docs/dforge/specs/2026-12-10-image-metadata-design.md

**Execution:** inline — `claude --model opus --effort high` — the highest total is 8 and Tasks 18 to 22 and 24 have risk 3

**Parallelism:** sequential — inline execution

**Task check:** none — the task's own tests

**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus && python3 -m unittest discover -s tools/tests`

**CI:** `.github/workflows/ci.yml .github/workflows/portable-tests.yml .github/workflows/publish.yml` — platforms: GitHub-hosted Linux (ubuntu-24.04), Windows Git Bash, macOS — local: `tools/test.sh --project core --exclude-trait Category=Corpus`; `python3 -m unittest discover -s tools/tests -v` — uncovered: Windows Git Bash, macOS

**Worktree setup:** none

## Global Constraints

- Core (`Darkraise`) references only the .NET BCL and has no native import (`CorePortabilityTests`); no project is added under `src/`.
- Module home (spec Ruling 12): `src/Darkraise/Imaging/Metadata`, namespace `Darkraise.Imaging.Metadata`, public types at the folder root; internals in `Metadata/Exif`, `Metadata/Xmp`, `Metadata/Iptc`, `Metadata/Jxl` and `Metadata/Containers` (internal types only). `Metadata/.editorconfig` makes CS1591 an error.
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
- Dev host commands: `CAP='systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% --'` wraps every raw `dotnet` build, publish or test executable, with `-m:2`, a `timeout`, and `dotnet build-server shutdown` afterwards; `tools/test.sh` applies the cap itself. A filtered run is `tools/test.sh --project core --timeout 900 "<ClassA>|<ClassB>"`. Format C# with the standalone `csharpier format <files>`.
- Windows-only projects (`Darkraise.Win32UI`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Editor` and its tests) are not built on the dev host; a task editing them greps every call site it changes and leaves the proof to the Windows dispatch of Task 30.
- Commits: local, `<type>(<scope>): <subject>`, subject at most 50 characters, no attribution; files under `docs/dforge` need `git add -f`; `.superpowers/` is never staged. Nothing is pushed except the run's branch, with `ALLOW_PUSH=1`, in Task 30; `master` and tags never.
- Windows Git Bash: a native program given a path built from `$PWD`, `$(pwd)` or `$TMPDIR` gets a POSIX form it cannot open, or has its argument rewritten when path conversion is on (`MSYS_NO_PATHCONV` unset). Convert the path with `cygpath -m` before the call, and feed `jq` a file on stdin in a script that exports `MSYS_NO_PATHCONV`.
- Windows Git Bash: the same directory is `/c/Users/x` in the shell and `C:/Users/x` from a native tool, so a string comparison never matches. Normalise both sides with `cygpath -m`, or compare with `-ef`.
- Windows Git Bash: files a Windows tool wrote, and native program output, end lines with `\r`, which `read`, `awk` and `[ = ]` keep. Pipe through `tr -d '\r'` before comparing or parsing.
- Windows Git Bash: `awk -v name=value` processes backslash escapes in the value, so a regex or a Windows path changes. Pass the value in the environment and read `ENVIRON["NAME"]`.
- Windows Git Bash: Node's `import()` of an absolute `D:/x/y.mjs` reads `d:` as a URL scheme and fails. Import with `import(pathToFileURL(path).href)`.
- macOS: BSD `sed -i` requires a suffix argument, so GNU's `sed -i 's/a/b/' file` fails. Write a temporary file and `mv` it over the original.
- macOS: BSD `date` has no `date -d`. Use `date -r <epoch>` for epoch input, or compute the value in awk or Node.
- macOS: BSD `readlink` lacks `readlink -f` before macOS 12.3. Resolve the directory with `cd "$(dirname "$p")" && pwd -P`.

## Contracts

- **Public API (spec §2, names binding):** `MetadataReader.Read(IByteSource, MetadataReadOptions? = null, CancellationToken = default)` → `MetadataSet`; `MetadataReader.Parse(ImageMetadata, MetadataReadOptions? = null)` → `MetadataSet` with `ContainerId` null. `MetadataSet`: `ContainerId` (`jpeg`, `png`, `webp`, `gif`, `tiff`, `heif`, `avif`, `jxl`, `cr3`, `raf`), `Exif` (`ExifData?`), `Xmp` (`XmpPacket?`), `Iptc` (`IptcData?`), `Icc` (`IccBlock?`), `Thumbnails` (`IReadOnlyList<EmbeddedThumbnail>`), `Properties` (`MetadataProperties`), `Warnings` (`IReadOnlyList<MetadataWarning>`), `ToBlocks()` → `ImageMetadata`. `MetadataWriter.Rewrite(IByteSource, Stream, MetadataEdit, MetadataWriteOptions? = null, CancellationToken = default)` → `MetadataWriteResult`; `MetadataWriter.Apply(ImageMetadata, MetadataEdit, string targetFormatId)` → `ImageMetadata`; `MetadataFilter.Apply(ImageMetadata, MetadataScope)` → `ImageMetadata`; `MetadataScope { All, NoLocation, RightsOnly, None }`.
- **Options and results:** `MetadataLimits` (the Global Constraints values, init properties, `Default`), `MetadataReadOptions { Limits, Strict }`, `MetadataWriteOptions { Limits, ReplaceUnreadableBlocks }`, `MetadataKinds` (flags `Exif`, `Xmp`, `Iptc`, `Icc`, `Thumbnail`), `MetadataWarning(MetadataWarningKind Kind, long Offset, string ExceptionType, string Message)` with `MetadataWarningKind { Exif, Xmp, Iptc, Icc, Thumbnail, Container, Orientation }`, `MetadataWriteResult { BlocksWritten, BlocksMapped, UnplacedProperties, MakerNote (MakerNoteOutcome? : Moved, Kept, Shifted, LeftOut), ReplacedBlocks, Warnings }`.
- **EXIF:** `ExifData { ByteOrder, Ifd0, Ifd1, ExifIfd, Gps, Interop, SubIfds, MakerNote, IsIncomplete, ToBytes(IByteSource? source = null) }`, `ExifDirectory { Entries, Find(ushort tag) }`, `ExifEntry { Tag, Type, Count, IsDeferred, ValueOffset, Value (ReadOnlyMemory<byte>), ReadValue(IByteSource), TryGet… }`, `ExifMakerNote { Bytes, Vendor (MakerNoteVendor), OffsetBase (Self, TiffHeader), Offset }`, `ExifTags` constants. Internal `ExifReader.Read(IByteSource, long tiffStart, long length, MetadataLimits, bool isTiffFamily, List<MetadataWarning>, CancellationToken)` and `ExifLayout.Write(ExifData, ExifLayoutMode { KeepBase, ChangeBase }, IByteSource?)` → `(byte[] Block, MakerNoteOutcome?)`.
- **IPTC:** `IptcData { DataSets (IReadOnlyList<IptcDataSet(byte Record, byte Number, ReadOnlyMemory<byte> Value)>), GetString(byte record, byte number), ToBytes() }`; internal `IrbBlock` (resources in order, `Get(ushort id)`, `With(ushort id, bytes)`, `ToBytes()`, `Digest` for 0x0425).
- **XMP:** `XmpPacket { Namespaces, Properties, Get(string ns, string path), Set(…), Remove(…), IsIncomplete, ToBytes(int padding = 2048) }`; internal `XmpReader`, `XmpWriter`, `ExtendedXmp.Join(main, chunks)` / `ExtendedXmp.Split(packet)` → `(byte[] Main, IReadOnlyList<byte[]> Chunks, string Guid)`.
- **ICC:** `IccBlock { Bytes, TryGetProfile(out ColorProfile?) }`. **JPEG XL:** internal `JxlHeader.Read(ReadOnlySpan<byte> codestream, MetadataLimits)` → `JxlHeaderInfo { Orientation, WantIcc, Icc (byte[]?), FirstFrameOffset, ImageMetadataBitRange }`; `JxlHeaderWriter.Replace(ReadOnlySpan<byte> codestream, JxlHeaderInfo, byte[] icc)` → `byte[]` new prefix up to `FirstFrameOffset`.
- **Containers:** internal `IMetadataContainer { Read(…) → ContainerScan, Rewrite(ContainerScan, ResolvedEdit, Stream, CancellationToken) }`; `ContainerSniffer.Identify(ReadOnlySpan<byte> header)` → container id or null; one adapter per container in `Metadata/Containers`.
- **Edits:** `MetadataEdit` raw edits `SetExifEntry`, `RemoveExifEntry`, `SetXmpProperty`, `RemoveXmpProperty`, `SetXmpPacket(byte[])`, `SetIptc`, `RemoveIptc`, `SetIccProfile(byte[])`, `Remove(MetadataKinds)`, `RemoveThumbnail`, `SetThumbnail(byte[] jpeg)`; typed `SetDescription`, `SetTitle`, `SetCreators`, `SetCopyright`, `SetKeywords`, `SetCaptureDate(DateTimeOffset)`, `SetLocation(…)`, `SetGps(double lat, double lon, double? alt)`, `RemoveGps`, `SetRating(int)`, `SetOrientation(int)`.
- **Judge (Task 1):** `python3 tools/conformance/metadata_judge.py --source S --output O --edit EDIT.json [--tags LIST] [--pixels heif|avif|jxl|none]` prints one JSON object `{"ok": bool, "failures": [...]}` and exits 0 when ok, 1 otherwise; `metadata_judge.py --exiftool-version` prints the pinned version.
- **Corpora (spec §8):** `tests/assets/verification/conformance/metadata` (`cases.json`, `source.json`, `cases/`; register asset `conformance.metadata`, gate `commit`, LFS, at most 8 MiB), `conformance/metadata-raw` (storage `generated`, gate `nightly`; `cases/` fetched), `conformance/metadata-rewrite` (`encode.json`, `references/`; gate `commit`, LFS). A `read` case: `{id, file, container, limits?, mode?, tags, expected, mwg, warnings?, exception?}`.
- **Engine:** `MetadataPolicy` gains `StripLocation`, `CopyrightOnly` after `Preserve`, `StripAll`; `ImportWarningKind.MetadataUnreadable`; export warning codes `export.metadata-unreadable`, `export.metadata-not-carried`.
- **Fuzz targets:** `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header` in `tests/Darkraise.Imaging.Testing/Fuzzing`.

## Assumptions (evidence)

- `TiffReader` reads entries without values and exposes `ReadBytes(TiffEntry, Span<byte>)` — `src/Darkraise/IO/Containers/TiffReader.Values.cs:61`, checked 2026-12-11.
- `KnownSignatures.Match` names no ORF/RW2 and judges `ftyp` by the major brand only — `src/Darkraise/Imaging/Codecs/KnownSignatures.cs:17-34`, checked 2026-12-11.
- Open stores the codec's blocks in `DocumentMetadata` — `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs:651-657`, checked 2026-12-11.
- `png-encode` is the pattern for a corpus that runs our code through a .NET host and records a hash — `tests/assets/verification/conformance/README.md:59-65`, checked 2026-12-11.
- Absolute-offset maker notes stay valid when the block keeps its base and IFD0 moves — unverified; Task 18 verifies it with ExifTool on camera-original Canon and Sony JPEGs and stops for the owner on a miss.
- HEIF/AVIF stay valid after the `meta` rebuild and offset shift — unverified; Task 21 verifies it with `heif-dec`, `avifdec` and ExifTool and stops for the owner on a miss.
- A JPEG XL codestream's first frame starts at a byte boundary after the headers, and libjxl reads the module's ICC encoding — unverified; Task 1 checks the alignment in the pinned libjxl source and Task 22 verifies the rewrite with `djxl`; a miss stops for the owner.
- RW2 keeps its camera EXIF in the `JpgFromRaw` JPEG (tag 0x002E) — unverified (inference); Task 1 settles it with ExifTool on the pinned RW2 and records the answer for Task 14.

## Task index

1. Reference tools and the metadata judge
2. Read corpus and generator
3. Module skeleton, options and sniffer
4. EXIF model and tag constants
5. EXIF reader
6. EXIF layout and maker notes
7. IPTC-IIM and the Photoshop IRB
8. XMP model and reader
9. XMP writer and JPEG extended XMP
10. JPEG XL bit reader and entropy decoder
11. JPEG XL header and ICC stream decoder
12. JPEG XL ICC stream encoder and header writer
13. Segment-container reads
14. TIFF-family, CR3 and RAF reads
15. HEIF, AVIF and JPEG XL reads
16. MWG property reading
17. Edits, writer validation and Apply
18. JPEG rewrite
19. PNG, WebP and GIF rewrites
20. TIFF append-only rewrite
21. HEIF and AVIF rewrite
22. JPEG XL rewrite
23. MWG typed edits
24. Engine open through the module
25. Export policies and filtering
26. Export As dialog and presets
27. Rewrite corpus and raw corpus
28. Robustness, bounded work and fuzz targets
29. NativeAOT checks and documentation
30. CI evidence and campaigns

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

- `tools/tests/test_metadata_judge.py::test_judge_accepts_exiftool_edit` (integration, skipped without the pinned ExifTool): given a JPEG with `Artist=A` and its copy rewritten by ExifTool with `Artist=B`, `--edit {"Artist":"B"}`, asserts exit 0 and `{"ok": true, "failures": []}`; fails today because the script does not exist.
- `…::test_judge_rejects_wrong_value` (integration): same pair, `--edit {"Artist":"C"}`, asserts exit 1 and one failure naming `Artist`.
- `…::test_judge_finds_removed_bytes` (integration): a JPEG with GPS and an output that still holds the GPS rational bytes, `--edit {"remove":["GPS"]}`, asserts exit 1 and a failure `removed-bytes-present`.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_judge -v`
Expected: FAIL (module not found)

- [ ] **Step 3: Implement**

1. Pin ExifTool 13.x (newest 13 release on 2026-12-11) by URL and SHA-256 in `metadata_tools.json`; `generate.py`'s tool step unpacks it under the tool cache and runs it as `perl <dir>/exiftool`. Pin libheif, libavif and libjxl release archives by URL and SHA-256 and build them with the existing recipe style (cmake, static, cached by hash); `djxl` must support `--icc_out`.
2. The judge reads the source's and output's tags with `exiftool -j -G1 -struct -b` for the case's tag list (rationals as stored: settle the option set here and record it in `metadata_tools.json`), compares edited tags to the edit and untouched tags to the source, runs `exiftool -validate -warning -a` on both and fails on any warning the source lacked, for `--pixels` decodes both with `heif-dec`/`avifdec`/`djxl` and compares sample bytes, and for every removed kind searches the output for the source's removed value bytes.
3. Riskiest-assumption probes, recorded in the plan's Assumptions by editing those bullets: run ExifTool on a pinned RW2 from raw.pixls.us and record where its camera EXIF lives; read the pinned libjxl source and record the `file:line` where the decoder jumps to a byte boundary after the ICC stream.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_judge -v`
Expected: PASS (3 tests)

- [ ] **Step 5: Commit**

`git add tools/conformance/metadata_judge.py tools/conformance/metadata_tools.json tools/conformance/generate.py tools/tests/test_metadata_judge.py && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(conformance): add the metadata judge"`

### Task 2: Read corpus and generator

**Files:**
- Create: `tools/conformance/metadata_generate.py`
- Create: `tests/assets/verification/conformance/metadata/source.json`
- Create: `tests/assets/verification/conformance/metadata/cases.json`
- Create: `tests/assets/verification/conformance/metadata/cases/*`
- Modify: `tests/assets/verification/register.json` (asset `conformance.metadata`)
- Modify: `tools/conformance/generate.py` (format `metadata`, kind `values`)
- Test: `tools/tests/test_metadata_generate.py`

**Interfaces:**
- Consumes: Judge contract (ExifTool pin).
- Produces: the `read` case schema of Contracts and the committed corpus.

**Items:** 8

**Depends on:** Task 1

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `tools/tests/test_metadata_generate.py::test_cases_schema` (unit): given the committed `cases.json`, asserts every case has `id`, `file`, `container`, `tags`, `expected`, ids are sorted and unique, every `file` exists with the SHA-256 `source.json` records, and the directory totals at most 8 MiB; fails today because the corpus does not exist.
- `…::test_coverage` (unit): asserts the case set holds at least one case per container id, the four digest cases (`iptc-digest-match`, `iptc-digest-mismatch`, `iptc-no-digest-xmp`, `iptc-only`), `heic-irot-disagree`, `heif-zero-length-extent`, `jpeg-mpf-two-images`, `png-cicp`, `dng-original-raw`, `bigtiff-tile-tables`, `tiff-xmp-over-cap`, every malformed-list entry with both `lenient` and `strict` outcomes, and limit cases each carrying its own `limits`; fails today for the same reason.

- [ ] **Step 2: Run test to verify it fails**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The generator builds the base images (JPEG, PNG, APNG, WebP, GIF through the existing recipes; TIFF/BigTIFF with libtiff; HEIC/AVIF with `heif-enc`/`avifenc`; JPEG XL lossless and XYB, bare and in a container, a profile stream with LZ77, a header spanning `jxlp` boxes, with `cjxl`), commits the HEIC, AVIF, JPEG XL and TIFF bases once as inputs pinned in `source.json`, and gives them metadata with ExifTool from fixed tag sets (spec §8 list).
2. It builds the synthetic shapes (DNG with `OriginalRawFileData`, BigTIFF tile tables, tag-700 XMP over a case cap, zero-length HEIF extent, MPF two-image JPEG, PNG with `cICP`) by byte patching, trims the raws it fetches by URL and SHA-256 from `source.json` (the list Task 27 commits as `metadata-raw`) and writes the hand-written malformed list with each case's `lenient` and `strict` outcome.
3. `expected` is ExifTool's reading with the options pinned in Task 1, plus its MWG composites (`-use MWG`); ICC as the raw profile's SHA-256 (JPEG XL from `djxl --icc_out`).
4. Add the register asset (`gate: commit`, LFS) and the `metadata` format entry so `generate.py metadata` and `--tools` work; generate and commit the corpus with `git lfs track` per the existing `.gitattributes` rule.

- [ ] **Step 4: Run test to verify it passes**

Run: `timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v && timeout 1800 python3 tools/conformance/generate.py metadata --verify`
Expected: PASS; verify reports no difference

- [ ] **Step 5: Commit**

`git add tools/conformance tools/tests/test_metadata_generate.py tests/assets/verification && git commit -m "test(conformance): add the metadata read corpus"`

### Task 3: Module skeleton, options and sniffer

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

### Task 4: EXIF model and tag constants

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/ExifData.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifDirectory.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifEntry.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifMakerNote.cs`
- Create: `src/Darkraise/Imaging/Metadata/MakerNoteVendor.cs`
- Create: `src/Darkraise/Imaging/Metadata/ExifTags.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifEntryTests.cs`

**Interfaces:**
- Produces: the EXIF model of Contracts.

**Items:** 1

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `ExifEntryTests::TryGet_reads_every_type` (unit, theory over the twelve TIFF types and both byte orders): given an entry built from raw value bytes, asserts `TryGetUInt16s`, `TryGetUInt32s`, `TryGetRationals` (numerator and denominator as stored), `TryGetSRationals`, `TryGetDoubles`, `TryGetAscii` return the encoded values and a mismatched getter returns false; fails today because `ExifEntry` does not exist.
- `…::Deferred_entry_reads_from_source` (unit): a deferred entry over a 2 MiB `ByteSource` with `ValueOffset` 100 returns the source's bytes from `ReadValue`, and `Value` is empty with `IsDeferred` true.
- `…::Unknown_type_keeps_value_field` (unit): type 99, count 3, value field `01 02 03 04`, asserts `Value` equals those four bytes and every `TryGet…` returns false.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExifEntryTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Immutable model types per Contracts; ASCII read as UTF-8 when valid, else Latin-1.
2. `ExifTags`: the EXIF 3.0, TIFF 6, GPS and DNG 1.7 tag numbers as `ushort` constants with XML docs.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExifEntryTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): add the EXIF model"`

### Task 5: EXIF reader

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Exif/ExifReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Exif/MakerNotes.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifReaderTests.cs`

**Interfaces:**
- Consumes: EXIF model (Task 4), limits (Task 3).
- Produces: `ExifReader.Read` (Contracts).

**Items:** 1, 7

**Depends on:** Task 4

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

### Task 6: EXIF layout and maker notes

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Exif/ExifLayout.cs`
- Modify: `src/Darkraise/Imaging/Metadata/ExifData.cs` (`ToBytes`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExifLayoutTests.cs`

**Interfaces:**
- Consumes: `ExifReader` (Task 5).
- Produces: `ExifLayout.Write` (Contracts).

**Items:** 1, 5

**Depends on:** Task 5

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

### Task 7: IPTC-IIM and the Photoshop IRB

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/IptcData.cs`
- Create: `src/Darkraise/Imaging/Metadata/IptcDataSet.cs`
- Create: `src/Darkraise/Imaging/Metadata/Iptc/IimCodec.cs`
- Create: `src/Darkraise/Imaging/Metadata/Iptc/IrbBlock.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/IptcTests.cs`

**Interfaces:**
- Produces: IPTC model and `IrbBlock` (Contracts).

**Items:** 1, 2

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `IptcTests::Reads_standard_and_extended_datasets` (unit): IIM with a 2:120 caption and an extended-length 2:120 of 40,000 bytes, asserts both values and file order; fails today because the type does not exist.
- `…::Honours_coded_character_set` (unit, theory): 1:90 `1B 25 47` decodes `"Ünïcode"` from UTF-8; without 1:90 the same bytes decode as Latin-1.
- `…::ToBytes_sets_utf8` (unit): `ToBytes()` output has 1:90 = `1B 25 47` first and parses back to equal datasets.
- `…::Irb_keeps_other_resources` (unit): an IRB with resources 0x0404, 0x0425, 0x040C and 0x03ED, replacing 0x0404, asserts 0x040C and 0x03ED byte for byte and 0x0425 equal to the MD5 of the new IIM (A8).
- `…::Dataset_cap` (unit): 11 datasets with `MaxIptcDataSets = 10` throws `ImageLimitExceededException` before allocation (strict).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "IptcTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. IIM reader/writer per spec §3; IRB parse of `8BIM` resources with names and padding; `Digest` uses `MD5`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "IptcTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read and write IPTC"`

### Task 8: XMP model and reader

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/XmpPacket.cs`
- Create: `src/Darkraise/Imaging/Metadata/XmpProperty.cs`
- Create: `src/Darkraise/Imaging/Metadata/Xmp/XmpReader.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/XmpReaderTests.cs`

**Interfaces:**
- Produces: `XmpPacket` (Contracts).

**Items:** 1, 7

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `XmpReaderTests::Reads_every_supported_form` (unit): a packet with attribute and element properties, `parseType="Resource"`, Bag, Seq, Alt with `xml:lang`, a qualifier, two `rdf:Description` elements and an `rdf:resource` value, asserts each property through `Get` and the resource flagged as a URI; fails today because the type does not exist.
- `…::Unsupported_forms_mark_unparsed_for_edits` (unit, theory over `parseType="Literal"`, `rdf:datatype`, `rdf:nodeID`, `rdf:ID`, `rdf:bagID`, `rdf:aboutEach`): the read gives an `Xmp` warning and no packet.
- `…::Dtd_is_refused` (unit): a packet with a DTD and an external entity throws `MalformedFileException` in strict mode, and no resolver is called (a custom `XmlResolver` that fails if used is not reachable since `XmlResolver = null`).
- `…::Element_cap` (unit): 11 elements with `MaxXmpElements = 10` give a warning in lenient mode and `ImageLimitExceededException` in strict mode.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "XmpReaderTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `XmlReader` settings per Global Constraints; a model of namespaces and properties (simple, struct, bag, seq, alt, language alternatives, qualifiers, URI flag); `rdf:about` kept; a cancellation check every 4,096 nodes.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "XmpReaderTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): read XMP packets"`

### Task 9: XMP writer and JPEG extended XMP

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Xmp/XmpWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/Xmp/ExtendedXmp.cs`
- Modify: `src/Darkraise/Imaging/Metadata/XmpPacket.cs` (`ToBytes`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/XmpWriterTests.cs`

**Interfaces:**
- Consumes: `XmpPacket` (Task 8).
- Produces: `ExtendedXmp.Join`/`Split` (Contracts).

**Items:** 1, 2

**Depends on:** Task 8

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
2. Adobe XMP Part 3 extended XMP: GUID = upper-case hex MD5 of the extension, chunk header (GUID, full length, offset).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "XmpWriterTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): write XMP and extended XMP"`

### Task 10: JPEG XL bit reader and entropy decoder

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlBitReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlEntropyDecoder.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlEntropyTests.cs`

**Interfaces:**
- Produces: `JxlEntropyDecoder` (internal; histograms, hybrid uint, LZ77, clustering) for Task 11.

**Items:** 20

**Depends on:** Task 3

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlEntropyTests::Decodes_reference_icc_streams` (unit, theory over the read corpus's JPEG XL files): the entropy-coded symbol stream of each file's ICC section (located by Task 11's offsets, here by the case's recorded bit offset in `cases.json`) decodes to the symbol sequence recorded in the case (the generator records it from libjxl's own ICC encoding, before the ICC predictor), covering prefix codes, ANS, LZ77 and clustering; fails today because the decoder does not exist.
- `…::Malformed_streams_throw` (unit, theory): a truncated stream, an ANS state out of range and an LZ77 distance before the start throw `MalformedFileException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JxlEntropyTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. ISO/IEC 18181-1 entropy decoding as used by the ICC stream: `U32`/`U64` reads, prefix-coded and ANS histograms, hybrid integer configs, LZ77 with its own context, context map clustering; every count bounded by `MetadataLimits.MaxBlockBytes` before allocation.
2. Record in Assumptions the pinned libjxl `file:line` that byte-aligns the codestream after the ICC stream (Task 1 probe).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JxlEntropyTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): decode JPEG XL entropy streams"`

### Task 11: JPEG XL header and ICC stream decoder

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlHeader.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlIccPredictor.cs`
- Create: `src/Darkraise/Imaging/Metadata/IccBlock.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlHeaderTests.cs`

**Interfaces:**
- Consumes: `JxlEntropyDecoder` (Task 10).
- Produces: `JxlHeader.Read`, `JxlHeaderInfo`, `IccBlock` (Contracts).

**Items:** 13, 20

**Depends on:** Task 10

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlHeaderTests::Icc_equals_djxl` (unit, theory over the corpus's JPEG XL files): `JxlHeader.Read` returns `Icc` whose SHA-256 equals the case's expected ICC hash, `Orientation` equal to the case's `jxl-orientation`, and `FirstFrameOffset` equal to the generator's recorded offset; fails today because the type does not exist.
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

### Task 12: JPEG XL ICC stream encoder and header writer

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlBitWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/Jxl/JxlHeaderWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlHeaderWriterTests.cs`

**Interfaces:**
- Consumes: `JxlHeader.Read` (Task 11).
- Produces: `JxlHeaderWriter.Replace` (Contracts).

**Items:** 20

**Depends on:** Task 11

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `JxlHeaderWriterTests::Replace_round_trips` (unit, theory over the corpus's JPEG XL files and five profiles: sRGB, Display P3, a 300 KB LUT profile, a gray profile, a CMYK profile): `Replace` then `JxlHeader.Read` of the new prefix returns the new profile byte for byte, the source's orientation, `want_icc` true, and every other `ImageMetadata` field equal; fails today because the writer does not exist.
- `…::Encoder_output_decodes_in_module` (unit): for every corpus profile, the module's encoding decodes through `JxlHeader` to the same bytes (A31's round trip).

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

### Task 13: Segment-container reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataReader.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataSet.cs`
- Create: `src/Darkraise/Imaging/Metadata/EmbeddedThumbnail.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/IMetadataContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/JpegContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/PngContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/WebPContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/GifContainer.cs`
- Create: `tests/Darkraise.Imaging.Testing/MetadataCorpus.cs`
- Test: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs`

**Interfaces:**
- Consumes: blocks (Tasks 4-9, 11), sniffer (Task 3), read corpus (Task 2).
- Produces: `MetadataReader.Read`, `MetadataSet`, `IMetadataContainer` (Contracts).

**Items:** 1

**Depends on:** Task 2, Task 6, Task 7, Task 9, Task 11

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 0 = 5

- [ ] **Step 1: Write the failing test**

- `MetadataReadConformanceTests::Read_matches_exiftool` (integration, `Category=Conformance`, theory over `read` cases whose container is in a list this task sets to `jpeg, png, webp, gif`): `MetadataReader.Read` gives the case's EXIF, XMP and IPTC values and ICC SHA-256, exact for text, integers and rationals as fractions, 1e-9 for GPS degrees (A1), and the case's `lenient`/`strict` outcome for malformed cases (A17); fails today because `MetadataReader` does not exist.
- `MetadataReadConformanceTests::ToBlocks_returns_stored_bytes` (integration): for whole-block containers `ToBlocks()` returns the stored blocks, JPEG extended XMP joined, IPTC the bare 0x0404 IIM.
- `…::Jpeg_thumbnail_listed` (integration): a JPEG with IFD1 lists one `EmbeddedThumbnail` of format `jpeg` whose `ReadBytes` equals the thumbnail (A16, JPEG part).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. JPEG walker: first EXIF APP1, first standard XMP APP1, extended XMP, APP2 ICC by sequence, every `Photoshop 3.0` APP13 joined, MPF APP2 noted; stops at the first SOS. PNG: `eXIf`, `iTXt XML:com.adobe.xmp`, `iCCP` (inflated, capped), ImageMagick raw-profile fallbacks. WebP through `RiffReader`: `VP8X`, `ICCP`, `EXIF` (with or without `Exif\0\0`), `XMP `. GIF: `XMP DataXMP` and `ICCRGBG1012` extensions.
2. Lenient sequence failures keep earlier blocks with a `Container` warning; `ToBlocks()` per spec §2 (a).
3. `MetadataCorpus` loads `cases.json` through `VerificationAssets.Path`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read segment-container metadata"`

### Task 14: TIFF-family, CR3 and RAF reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Containers/TiffContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/Cr3Container.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/RafContainer.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (container list)
- Create: `tests/Darkraise.Tests/Imaging/Metadata/TiffBlocksTests.cs`

**Interfaces:**
- Consumes: `IMetadataContainer`, `ExifReader`, `ExifLayout` (Tasks 5, 6, 13).

**Items:** 1

**Depends on:** Task 13

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Add `tiff, cr3, raf` to the container list: every TIFF, BigTIFF, DNG, trimmed raw, CR3 and RAF case matches ExifTool (A1), including `dng-original-raw`, `bigtiff-tile-tables` and `tiff-xmp-over-cap` with its XMP warning (A35); fails today because no adapter reads them.
- `TiffBlocksTests::ToBlocks_lays_out_exif_from_ifd0` (unit): a TIFF's `ToBlocks()` EXIF holds IFD0 without strip/tile and block tags and SubIFDs, with Exif, GPS and Interop IFDs and no IFD1, a deferred value left out with a warning (A35).
- `…::Raw_previews_listed` (unit): a trimmed raw lists its preview IFDs' JPEGs with `ReadBytes` equal to their bytes (A16).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|TiffBlocksTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. TIFF: the file is the EXIF block (IFD0 as EXIF's IFD0), block tags read as XMP, IPTC, IRB, ICC; ORF/RW2 headers accepted; record the RW2 layout from Task 1's probe (if its EXIF lives in `JpgFromRaw`, read EXIF from that embedded JPEG's APP1 and note it in this task).
2. CR3: `CMT1`-`CMT4` TIFF structures and the `XMP ` uuid box through `IsoBmffReader`; RAF: the embedded JPEG's EXIF; `ToBlocks()` per spec §2 (b), (c) with `ExifLayout` `ChangeBase`.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|TiffBlocksTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read TIFF and raw metadata"`

### Task 15: HEIF, AVIF and JPEG XL reads

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/Containers/HeifContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/JxlContainer.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (container list)

**Interfaces:**
- Consumes: `IMetadataContainer`, `JxlHeader` (Tasks 11, 13).

**Items:** 1, 13

**Depends on:** Task 13

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 0 = 4

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Add `heif, avif, jxl`: HEIC, AVIF (still and sequence) and JPEG XL cases match ExifTool, JPEG XL ICC matches `djxl` (A1, A31 read part), `heif-zero-length-extent` reads, a `msf1` and a `mif1`-major AVIF sniff right, HEIF `thmb` items are listed with `ReadBytes` (A16); fails today because no adapter reads them.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. HEIF/AVIF through `HeifMeta` unchanged: `Exif` item (4-byte offset), `mime` item `application/rdf+xml`, `colr` `prof`/`rICC` of the primary item, `irot`/`imir` noted for Task 16, `thmb`; a `HeifMeta` failure throws in both modes.
2. JPEG XL: boxes `Exif` (4-byte offset), `xml `, `brob` (Brotli), codestream header through `JxlHeader` joined across `jxlp`; bare codestream too; reads no byte from the first frame on.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): read HEIF and JPEG XL metadata"`

### Task 16: MWG property reading

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataProperties.cs`
- Create: `src/Darkraise/Imaging/Metadata/MwgReader.cs`
- Modify: `tests/Darkraise.Tests/Imaging/Conformance/MetadataReadConformanceTests.cs` (MWG assertions)
- Create: `tests/Darkraise.Tests/Imaging/Metadata/MwgReadTests.cs`

**Interfaces:**
- Consumes: `MetadataSet` (Task 13).
- Produces: `MetadataProperties` (Contracts).

**Items:** 4

**Depends on:** Task 15

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 1 = 6

- [ ] **Step 1: Extend the test `MetadataReadConformanceTests::Read_matches_exiftool`**

- Assert `Properties` equals the case's MWG composites for every MWG case, the no-digest case included (A9); a disagreement between ExifTool and spec §5's table is recorded as a pending decision for the owner and stops this task; fails today because `Properties` does not exist.
- `MwgReadTests::Orientation_sources` (unit): a HEIC with `irot` 90° and EXIF 1 gives 6 and an `Orientation` warning; one with neither gives 1; a JPEG XL gives its header orientation, warning when EXIF disagrees (A34 read part).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|MwgReadTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Spec §5 table and reading rules: EXIF wins; XMP over IPTC when the digest matches or IPTC is absent; IPTC over XMP when it does not match or there is no digest and no XMP; with both and no digest, XMP wins and IPTC fills what XMP lacks; orientation sources per container.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataReadConformanceTests|MwgReadTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests && git commit -m "feat(imaging): reconcile metadata by MWG rules"`

### Task 17: Edits, writer validation and Apply

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataEdit.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWriter.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataWriteResult.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/MetadataWriterTests.cs`

**Interfaces:**
- Consumes: `MetadataReader` and blocks (Tasks 13-16).
- Produces: `MetadataEdit`, `MetadataWriter.Rewrite`/`Apply`, `MetadataWriteResult` (Contracts); `ResolvedEdit` for the container rewrites.

**Items:** 2

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `MetadataWriterTests::Unparsed_block_refuses_edit` (unit, theory): a JPEG whose XMP does not parse with `SetRating(3)`, whose EXIF IFD0 does not parse with `SetDescription("x")`, whose GPS pointer loops with `SetDescription("x")`, whose extended XMP fails its MD5 with `SetRating(3)`: each throws `MalformedFileException` naming the block and offset and the output stream has length 0 (A33); fails today because the writer does not exist.
- `…::Replace_and_remove_are_allowed` (unit): the first case with `ReplaceUnreadableBlocks` records the replaced block; `Remove(MetadataKinds.Xmp)` passes validation.
- `…::Container_warning_refuses_rewrite` (unit): a JPEG truncated inside a segment after its EXIF refuses any edit with `MalformedFileException`.
- `…::Apply_targets_formats` (unit): `Apply` of a description edit to EXIF+XMP+IPTC blocks for `png` drops IPTC from the result and reports `Description` placed in EXIF and XMP; a raw IPTC edit for `png` throws `NotSupportedException`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataWriterTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `MetadataEdit` records edits; `Rewrite` reads the source, resolves the edit against the model (Ruling 19, container capability, `NotSupportedException` refusals of spec §4/§5), validates fully, then calls the container's `Rewrite`; nothing is written before validation ends. A container without a rewrite yet throws `NotSupportedException` until its task lands.
2. `Apply` works on blocks for a target format id with the same rules.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataWriterTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): validate metadata edits"`

### Task 18: JPEG rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/JpegContainer.cs`
- Create: `tools/conformance/metadata-rewrite-host/Program.cs`
- Create: `tools/conformance/metadata-rewrite-host/metadata-rewrite-host.csproj`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JpegRewriteTests.cs`
- Test: `tools/tests/test_metadata_riskiest.py`

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 17), `ExifLayout`, `ExtendedXmp`, `IrbBlock`, Judge.

**Items:** 2, 5

**Depends on:** Task 17, Task 1

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `JpegRewriteTests::Rewrite_keeps_image_segments` (unit): an EXIF, XMP, ICC and IPTC edit leaves every byte from the first SOS on equal and the output decodes through `CodecRegistry` to the source's pixels (A4); fails today because the JPEG rewrite is missing.
- `…::Large_irb_spans_app13` (unit): an IRB of 100,000 bytes is written as two APP13 segments of at most 65,519 bytes each, each starting `Photoshop 3.0\0`, and reads back whole (A8).
- `…::Mpf_entries_follow` (unit): a two-image MPF JPEG after an EXIF edit has its second image at the MP entry's updated offset, decodable (A35).
- `…::Oversize_exif_refused` (unit): an edit making EXIF 70,000 bytes throws `ImageLimitExceededException` and writes nothing (A35).
- `tools/tests/test_metadata_riskiest.py::test_maker_notes_survive` (integration, needs the pinned tools and the camera JPEGs fetched by Task 27's source list — here fetched by URL and SHA-256 from `metadata_tools.json`): the rewrite host (`dotnet run` of `tools/conformance/metadata-rewrite-host`, created here with only a `--rewrite SRC OUT EDIT.json` command) grows the EXIF block of a Canon and a Sony camera JPEG, and the judge reports the same maker-note tag values (A5, riskiest assumption); a failure stops the run for the owner.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "JpegRewriteTests" ; timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. New segments replace every old segment of their kind at the first one's place, after SOI and APP0; EXIF laid out `KeepBase`; XMP extended when over 65,502; ICC chunked (refuse more than 255); IRB split across APP13; MPF entries updated by the primary length change and the byte change after the MP header; copy from the first SOS on.
2. The host project `tools/conformance/metadata-rewrite-host` (console, references `Darkraise`) with its `--rewrite` command.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "JpegRewriteTests" && timeout 1800 python3 -m unittest tools.tests.test_metadata_riskiest -v`
Expected: PASS; the riskiest assumption bullet for maker notes in Assumptions is updated with this command and date

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests tools && git add -f docs/dforge/plans/2026-12-11-image-metadata.md && git commit -m "feat(imaging): rewrite JPEG metadata in place"`

### Task 19: PNG, WebP and GIF rewrites

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/PngContainer.cs`
- Modify: `src/Darkraise/Imaging/Metadata/Containers/WebPContainer.cs`
- Modify: `src/Darkraise/Imaging/Metadata/Containers/GifContainer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/SegmentRewriteTests.cs`

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 17).

**Items:** 2

**Depends on:** Task 17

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

### Task 20: TIFF append-only rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/TiffContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/TiffAppendWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/TiffRewriteTests.cs`

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 17), `ExifLayout`.

**Items:** 2, 3

**Depends on:** Task 17

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `TiffRewriteTests::Append_only` (unit): a description edit on a TIFF gives an output whose bytes equal the source's except the repointed pointers and the zeroed ranges, with the new IFD after the source's end; strips keep their offsets (A12, A4); fails today because the rewrite is missing.
- `…::Remove_gps_zeroes` (unit, theory over TIFF and DNG): `RemoveGps` leaves no source GPS rational bytes anywhere, every unreferenced range is zeros, and every other byte is unchanged (A32).
- `…::Classic_4gib_refused` (unit): a classic TIFF source whose size plus the new metadata passes 4 GiB (a synthetic `IByteSource` reporting that length) throws before any byte.
- `…::Thumbnail_edits_refused` (unit): `SetThumbnail` and `RemoveThumbnail` throw `NotSupportedException` (A15).
- `…::Later_pages_untouched` (unit): a three-page TIFF keeps its third IFD's offset and bytes.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "TiffRewriteTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Copy the source, append changed IFDs and their values (BigTIFF entries when the source is BigTIFF; unknown types verbatim), repoint the header or parent pointer, zero every range this rewrite unreferences unless another remaining entry references it.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "TiffRewriteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): rewrite TIFF metadata append-only"`

### Task 21: HEIF and AVIF rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/HeifContainer.cs`
- Create: `src/Darkraise/Imaging/Metadata/Containers/HeifMetaWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/HeifRewriteTests.cs`
- Test: `tools/tests/test_metadata_riskiest.py` (HEIF case)

**Interfaces:**
- Consumes: `ResolvedEdit` (Task 17), Judge, the rewrite host (Task 18).

**Items:** 2, 3

**Depends on:** Task 18

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `HeifRewriteTests::Image_items_unchanged` (unit, theory over HEIC, AVIF still, AVIF sequence with `moov`, zero-length extent): an EXIF, XMP and ICC edit leaves every image item's bytes equal (A4, A13), zero-length extents made explicit, shifted `iloc`/`stco` entries pointing at the same bytes; fails today because the rewrite is missing.
- `…::Old_extents_zeroed` (unit): `RemoveGps` and `Remove(Xmp)` on a HEIC leave no old Exif/XMP bytes and the old extents are zeros unless another item references them (A32).
- `…::Refusals` (unit, theory): `moof`, `saio`, an `iloc` inside `trak`, and an `stco` shift past 4 GiB throw `UnsupportedFormatException` with no byte written (A13).
- `test_metadata_riskiest.py::test_heif_rewrite` (integration): the host rewrites the corpus HEIC and AVIF; `heif-dec`/`avifdec` decode to the source's pixels and ExifTool reads the new values (riskiest assumption); a failure stops the run for the owner.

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

### Task 22: JPEG XL rewrite

**Files:**
- Modify: `src/Darkraise/Imaging/Metadata/Containers/JxlContainer.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/JxlRewriteTests.cs`
- Test: `tools/tests/test_metadata_riskiest.py` (JPEG XL case)

**Interfaces:**
- Consumes: `JxlHeaderWriter.Replace` (Task 12), `ResolvedEdit` (Task 17), the rewrite host.

**Items:** 2, 3, 20

**Depends on:** Task 12, Task 18

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 3 = 7
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `JxlRewriteTests::Bare_codestream_wrapped` (unit): EXIF and XMP on a bare codestream give a container whose `jxlc` holds the codestream byte for byte (A14); fails today because the rewrite is missing.
- `…::Icc_replaced_frames_kept` (unit, theory over lossless and XYB, bare and container): `SetIccProfile` gives a file whose `JxlHeader` returns the new profile and whose bytes from the first frame on equal the source's (A31, A4).
- `…::Refusals` (unit, theory): `jbrd` with an EXIF, XMP or ICC edit, `jxli` or headers over several `jxlp` with an ICC edit, and `Remove(Icc)`, throw `NotSupportedException` with no byte written; `SetOrientation` throws `NotSupportedException` (A15, A31, A34).
- `test_metadata_riskiest.py::test_jxl_icc` (integration): `djxl --icc_out` on the host's output reports the new profile, decodes without error, and a lossless file decodes to the source's samples (riskiest assumption); a failure stops the run for the owner.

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

### Task 23: MWG typed edits

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MwgWriter.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/MwgWriteTests.cs`

**Interfaces:**
- Consumes: `MetadataEdit`, `MetadataWriter` (Task 17), every rewrite (Tasks 18-22).

**Items:** 4

**Depends on:** Task 22

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `MwgWriteTests::Typed_edit_writes_every_slot` (unit, theory over containers and the ten properties of A10): the output read back holds the value in every block of spec §5 the container holds, IPTC only when the source had it (1:90 UTF-8, digest updated), and `UnplacedProperties` lists the properties with no slot (A10); fails today because the typed setters do nothing.
- `…::Orientation_refused` (unit, theory over HEIF, AVIF, JPEG XL): `SetOrientation` throws `NotSupportedException` with no byte (A34).
- `…::No_time_stamp` (unit): two rewrites of one edit produce identical bytes, and no `xmp:MetadataDate` or `ModifyDate` appears unless edited.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MwgWriteTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. Map each typed setter onto raw edits by spec §5's table and writing rules.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MwgWriteTests"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging/Metadata tests/Darkraise.Tests/Imaging/Metadata && git commit -m "feat(imaging): write MWG properties"`

### Task 24: Engine open through the module

**Files:**
- Modify: `src/Darkraise/Imaging/Formats/DocumentManager.Open.cs`
- Modify: `src/Darkraise/Imaging/ImportWarning.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/OpenMetadataTests.cs`
- Test: `tests/Darkraise.Tests/Imaging/Metadata/CodecParityTests.cs`

**Interfaces:**
- Consumes: `MetadataReader.Read`, `ToBlocks()` (Tasks 13-16).
- Produces: `ImportWarningKind.MetadataUnreadable` (Contracts).

**Items:** 6

**Depends on:** Task 16

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 3 = 8
**Lenses:** lang-csharp, silent-failures

- [ ] **Step 1: Write the failing test**

- `OpenMetadataTests::Open_uses_module_blocks` (integration): opening a JPEG with extended XMP and a PNG with raw-profile fallbacks gives `DocumentMetadata` blocks equal to `MetadataReader.Read(...).ToBlocks()` (A35); fails today because open stores the codec's blocks.
- `…::Unreadable_block_warns` (integration): a JPEG with broken XMP opens with one `ImportWarning` of kind `MetadataUnreadable` and message `Xmp at <offset>: <cause>`.
- `…::Unsupported_source_keeps_codec_blocks` (integration): a BMP opens with today's blocks and no warning.
- `CodecParityTests::Codec_and_module_agree` (integration, theory over corpus files a codec decodes with one plain block of a kind): the codec's `ImageInfo` EXIF, XMP and ICC bytes equal `ToBlocks()` for that kind and the codec's orientation equals `Properties.Orientation` (A36).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "OpenMetadataTests|CodecParityTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. In open, for a sniffed container of the module, read with the decode request's token and fill the three blocks from `ToBlocks()`; on a module failure keep the codec's blocks; map each warning to an `ImportWarning`; keep `ExifOrientation` from the decoder. Grep `ImportWarningKind` switch sites (`rg -n "ImportWarningKind\." src`) and add the new member where a switch is exhaustive.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "OpenMetadataTests|CodecParityTests|DocumentManager"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging && git commit -m "feat(imaging): open metadata through the module"`

### Task 25: Export policies and filtering

**Files:**
- Create: `src/Darkraise/Imaging/Metadata/MetadataFilter.cs`
- Create: `src/Darkraise/Imaging/Metadata/MetadataScope.cs`
- Modify: `src/Darkraise/Imaging/Formats/Export/ExportService.cs`
- Modify: `src/Darkraise/Imaging/Formats/FormatTypes.cs` (`MetadataPolicy`)
- Test: `tests/Darkraise.Tests/Imaging/Metadata/ExportMetadataTests.cs`

**Interfaces:**
- Consumes: `MetadataFilter`, `MetadataWriter.Rewrite` (Tasks 17, 18).
- Produces: `MetadataPolicy.StripLocation`, `CopyrightOnly`; export warning codes (Contracts).

**Items:** 6, 15

**Depends on:** Task 24

**Evaluation:** files 1 - spec 2 - coupling 2 - risk 2 = 7

- [ ] **Step 1: Write the failing test**

- `ExportMetadataTests::StripLocation_removes_location` (integration): export of a document with GPS, XMP `exif:GPS*`, `drone-dji:GpsLatitude`, IPTC 2:26/2:27/2:90/2:92/2:95/2:100/2:101, `Iptc4xmpCore:CountryCode`, `LocationCreated`/`LocationShown` and a maker note writes none of them and keeps every other block (A22); fails today because the policy does not exist.
- `…::CopyrightOnly_keeps_rights` (integration): only §7's rights properties and the ICC profile `ExportColorMode` allows remain (A22).
- `…::Ifd1_removed` (integration, theory over the four policies): no exported EXIF has IFD1 (A22).
- `…::Unparsed_blocks` (integration): an unparsed XMP is carried as stored with `export.metadata-unreadable` under `Preserve` and dropped with `export.metadata-not-carried` under `StripLocation` (A33).
- `…::Extended_xmp_export` (integration): a JPEG export under `Preserve` of a document opened from an extended-XMP JPEG writes extended XMP reading back equal to `XmpBlock`, with no oversize warning, and segments from SOS on equal to the export without XMP (A37).
- `…::Existing_exports_unchanged` (integration): every existing export test output without a source IFD1 is byte-identical (run the existing export suites in Step 4) (A23).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "ExportMetadataTests"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `MetadataFilter.Apply` per `MetadataScope` (spec §7 lists), removing IFD1 under every scope except an EXIF block carried as stored; `ExportService` maps `MetadataPolicy` to `MetadataScope`, keeps support warnings, `DropOversizeMetadata` and its stamp measuring; a JPEG target with XMP over one segment encodes without XMP into a pooled buffer and runs `Rewrite` with `SetXmpPacket`.
2. `MetadataPolicy` gains `StripLocation`, `CopyrightOnly` after the existing two.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "ExportMetadataTests|Export|Preset"`
Expected: PASS

- [ ] **Step 5: Commit**

`git add src/Darkraise/Imaging tests/Darkraise.Tests/Imaging && git commit -m "feat(imaging): export metadata policies"`

### Task 26: Export As dialog and presets

**Files:**
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsViewModel.cs`
- Modify: `src/Darkraise.Imaging.Editor/Dialogs/ExportAsDialog.View.cs` (its `MetadataLabels`)
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsDialogTests.cs`
- Modify: `tests/Darkraise.Imaging.Editor.Tests/Dialogs/ExportAsViewModelTests.cs`
- Create: `tests/Darkraise.Tests/Imaging/Metadata/PresetPolicyTests.cs`

**Interfaces:**
- Consumes: `MetadataPolicy` values (Task 25).

**Items:** 6

**UI/UX:** UI-1, UX-1, UX-2, UX-3

**Depends on:** Task 25

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Extend the test `ExportAsDialogTests`**

- Add: the Metadata combo holds "Preserve metadata", "Remove location", "Copyright and creator only", "Strip all metadata" in order; its selected index follows `vm.Metadata` for each policy and after a preset; choosing each item sets `Metadata` and `BuildSettings()` carries it (A25); fails today because two items are missing.
- `PresetPolicyTests::New_policies_round_trip` (unit, portable): an export preset and the editor default storing `StripLocation` and `CopyrightOnly` by name load back equal; a preset file written before this epic loads unchanged (A24).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "PresetPolicyTests"` (the editor test runs on the Windows dispatch in Task 30)
Expected: FAIL

- [ ] **Step 3: Implement**

1. Add the two items and labels in UI-1's order; no other control moves; Tab order unchanged. Grep every `MetadataPolicy` switch in the editor (`rg -n "MetadataPolicy\." src/Darkraise.Imaging.Editor`) and cover the new values. Add a demo note if the dialog has a demo entry (`ImageEditorSurfacesDemo` state `dialog-ExportAs` already shows it).

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "PresetPolicyTests"`
Expected: PASS (the editor rows prove on Windows in Task 30)

- [ ] **Step 5: Commit**

`git add src tests && git commit -m "feat(editor): offer the new metadata policies"`

### Task 27: Rewrite corpus and raw corpus

**Files:**
- Modify: `tools/conformance/metadata_generate.py`
- Modify: `tools/conformance/generate.py` (formats `metadata-rewrite` kind `encode`, `metadata-raw`; materialize support for `metadata-raw`)
- Modify: `tools/conformance/metadata-rewrite-host/Program.cs` (case runner beside Task 18's `--rewrite` command)
- Modify: `.github/workflows/ci.yml` (`setup-dotnet` condition and the nightly materialize step)
- Create: `tests/assets/verification/conformance/metadata-rewrite/…`
- Create: `tests/assets/verification/conformance/metadata-raw/…`
- Create: `tests/Darkraise.Tests/Imaging/Conformance/MetadataRewriteConformanceTests.cs`
- Modify: `tests/assets/verification/register.json`

**Interfaces:**
- Consumes: Judge (Task 1), every rewrite (Tasks 18-23).

**Items:** 2, 3, 5, 8

**Depends on:** Task 23

**Evaluation:** files 2 - spec 2 - coupling 1 - risk 1 = 6

- [ ] **Step 1: Write the failing test**

- `MetadataRewriteConformanceTests::Rewrite_matches_judged_hash` (integration, `Category=Conformance`): every `metadata-rewrite` case's rewrite produces the recorded SHA-256 (inflated hash for written deflate streams), reads back through `MetadataReader` with the edited and untouched values, and JPEG, PNG, WebP and GIF outputs decode to the source's pixels (A3, A5, A13, A31); fails today because the corpus does not exist.
- `tools/tests/test_metadata_generate.py::test_raw_corpus_text_committed` (unit): `metadata-raw` commits `source.json`, `cases.json` and references, each source with URL, SHA-256 and licence, the Canon and Sony camera JPEGs included, and no file under `cases/`.

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataRewriteConformanceTests" ; timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v`
Expected: FAIL

- [ ] **Step 3: Implement**

1. `metadata-rewrite`: the generator builds the host, runs each case's edit over `conformance/metadata` inputs, judges each output with `metadata_judge.py` and fails on any failure, then records the hash (spec §8). Generation fits the `references` job's 15-minute limit and its generate-twice comparison.
2. `metadata-raw`: sources from raw.pixls.us (CC0) and the two camera JPEGs, references from ExifTool, `cases/` fetched by URL and SHA-256 at materialize; read and rewrite cases run under `corpus=true`. A source without a clear licence stops for the owner.
3. `ci.yml`: add `metadata-rewrite` to the `references` job's `setup-dotnet` condition and `metadata-raw` to "Generate the nightly corpora".

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataRewriteConformanceTests" && timeout 900 python3 -m unittest tools.tests.test_metadata_generate -v && timeout 1800 python3 tools/conformance/generate.py metadata-rewrite --verify`
Expected: PASS

- [ ] **Step 5: Commit**

`git add tools tests .github && git commit -m "test(conformance): add the metadata rewrite corpus"`

### Task 28: Robustness, bounded work and fuzz targets

**Files:**
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MetadataReadTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/MetadataRewriteTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/XmpTarget.cs`
- Create: `tests/Darkraise.Imaging.Testing/Fuzzing/JxlHeaderTarget.cs`
- Create: `tests/Darkraise.Tests/Imaging/Metadata/MetadataRobustnessTests.cs`
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTargets.cs`

**Interfaces:**
- Consumes: the public API (Contracts).
- Produces: the four fuzz targets (Contracts).

**Items:** 7

**Depends on:** Task 23

**Evaluation:** files 1 - spec 2 - coupling 1 - risk 1 = 5

- [ ] **Step 1: Write the failing test**

- `MetadataRobustnessTests::Truncations_and_corruptions` (unit): for one file per container of at most 8 KiB every truncation and single-byte corruption, and for other corpus files up to 64 KiB a truncation at each block boundary and at 64 even offsets, read and rewritten, give a result or a `FileFormatException` subclass, no call over 10 s, no allocation over four times the input plus 1 MiB (A19); fails today because the test does not exist (red by an assertion over the target list in Step 1's second test).
- `…::Limits_before_allocation` (unit, theory over each cap with a small case limit): A18's outcomes, measured with `GC.GetAllocatedBytesForCurrentThread`.
- `…::Cancellation_checkpoints` (unit, theory): a token cancelled from a counting `IByteSource` after N reads stops each reader and writer with `OperationCanceledException` (A20).
- `…::Bounded_reads` (unit): a counting `IByteSource` over a JPEG, TIFF, PNG, HEIC, AVIF, CR3 and JPEG XL reads none of spec §9's image-data bytes; a 200 MB synthetic TIFF rewrite rents at most the read structure plus twice the written metadata plus 1 MiB (A21).
- `FuzzTargetTests` (existing registry guard) extended: the four targets are registered with stores and seeds and their `SourcePaths` name `Imaging/Metadata` (A28).

- [ ] **Step 2: Run test to verify it fails**

Run: `tools/test.sh --project core --timeout 900 "MetadataRobustnessTests|FuzzTarget"`
Expected: FAIL

- [ ] **Step 3: Implement**

1. The four targets per spec §6 with `FuzzBudgets` and seeds from the corpus; register them; fix any reader or writer fault the sweep finds.

- [ ] **Step 4: Run test to verify it passes**

Run: `tools/test.sh --project core --timeout 900 "MetadataRobustnessTests|FuzzTarget" && python3 tools/gates/fuzz_floor.py`
Expected: PASS; `fuzz_floor.py` names only `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header` below their floor (A28)

- [ ] **Step 5: Commit**

`git add tests && git commit -m "test(imaging): fuzz and harden metadata"`

### Task 29: NativeAOT checks and documentation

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

**Depends on:** Task 26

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

Run: `tools/test.sh --project core --timeout 900 "ReadmeMetadataTests|ModuleGuardTests|CorePortability" && export AOT_OUT=$(mktemp -d) && systemd-run --scope -q -p MemoryMax=6G -p CPUQuota=800% -- bash -c 'timeout 900 dotnet publish tests/Darkraise.AotTests/Darkraise.AotTests.csproj -c Release -r linux-x64 -o "$AOT_OUT" -m:2' && "$AOT_OUT/darkraise-aot" --expect v128 --module Imaging/Metadata; dotnet build-server shutdown`
Expected: PASS; the AOT app reports the six checks passed; `tools/warnings.sh core` shows no new warning (A30)

- [ ] **Step 5: Commit**

`git add tests src CHANGELOG.md CLAUDE.md && git commit -m "docs(imaging): document the metadata module"`

### Task 30: CI evidence and campaigns

**Files:**
- Modify: `tests/Darkraise.Imaging.Testing/Fuzzing`
- Modify: `tools/gates/fuzz_floor.py`
- Modify: `docs/dforge/registers/2026-12-10-image-metadata.md` campaign records (per )

**Interfaces:**
- Consumes: everything.

**Items:** 7, 8

**Depends on:** Task 29

**Evaluation:** files 1 - spec 2 - coupling 0 - risk 1 = 4

- [ ] **Step 1: No new test, because this task runs the existing gates and CI legs; its faults are caught by `fuzz_floor.py`, the conformance verify dispatches and the CI suites**

- [ ] **Step 2: Run the campaigns and gates**

Run: the four 61-minute campaigns (`tools/fuzz` campaign command per target, under the memory cap, `TMPDIR` on the root disk), then `python3 tools/gates/fuzz_floor.py` (expect `fuzz floor: met`, A29) and the full integration check.

- [ ] **Step 3: Push and dispatch**

1. `git merge master` (resolve, re-run the integration check), `ALLOW_PUSH=1 git push origin HEAD:feat/image-metadata`.
2. `tools/ci-dispatch.sh references=metadata:verify`, `references=metadata-rewrite:verify`, `corpus=true`, `windows=true`, `macos=true`, `aot=true`, each until green; the Windows dispatch proves A25 and the TIFF open case; record A26 `unverifiable` until the owner accepts a Windows capture.

- [ ] **Step 4: Verify**

Run: `tools/ci-wait.sh` per dispatch; every named step succeeded. Then `git diff --stat master -- src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels src/Darkraise/IO/Containers` prints nothing (A27).

- [ ] **Step 5: Commit**

`git add tests docs && git add -f docs/dforge/registers/2026-12-10-image-metadata.md && git commit -m "test(imaging): record metadata campaigns"`
