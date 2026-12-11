# Image metadata — design

**Written 2026-12-10.** M2 epic #7 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R34 metadata — EXIF (every IFD, GPS, maker notes
kept raw, embedded thumbnails), XMP, IPTC-IIM and ICC read and written across JPEG, PNG, WebP, TIFF, HEIF/AVIF and
JPEG XL, typed accessors for common tags, write-back without recompression where the container allows; R1 core only,
R2 untrusted input, R3 fuzz, R4 speed, R5 conformance, R6 ported code, R7 documentation, R58 NativeAOT). Designed
against local `master` `e716ece53`, the merge of `auto/resampling-colour` (Decision 2). darkcloud's move off
MetadataExtractor is M2 epic #9 (R51), which this epic serves and does not do.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-10).

1. **Process.** Asked: the full dforge flow or fast mode. Answer: **"Full dforge flow (Recommended)"**.
2. **Where the epic starts.** Asked because `auto/resampling-colour` was finished (gates met under the owner's
   2026-12-10 ruling) and kept, 62 commits ahead of `master`, and this epic's ICC part builds on its colour module.
   Options: Claude merges it locally, the owner merges it, or stack on its head. Answer: **"I merge it locally
   (Recommended)"**: merged into local `master` in the primary checkout as `e716ece53` (no push), the home worktree
   detached there, and this epic branches from that commit.
3. **Containers.** Asked which containers the epic reads and writes, given that only JPEG, PNG and WebP have managed
   codecs and darkcloud needs metadata from HEIC phone photos and raw files. Options: read every R34 container and
   write the web three, read and write all, or the web three only. Answer: **"Read and write all"**: JPEG, PNG,
   WebP, GIF, TIFF and TIFF-based raw (DNG and the vendor raws built on TIFF), HEIF/HEIC/AVIF and JPEG XL are read
   and rewritten in place, before TIFF, HEIF/AVIF and JPEG XL have pixel codecs.
4. **One fact in several blocks.** Asked how typed accessors treat a fact stored in EXIF, XMP and IPTC at once.
   Options: MWG rules, per block only, or a merged read with block-scoped writes. Answer: **"MWG rules
   (Recommended)"**: the Metadata Working Group guidelines — one reconciled value per property on read with a fixed
   precedence and the IPTC digest check, and a write updates every block that holds the property.
5. **Maker notes.** Asked how far the epic goes past R34's "kept raw". Options: raw and kept valid, raw plus the
   main tags of the top vendors, or raw bytes only. Answer: **"Raw, kept valid (Recommended)"**: maker notes stay raw
   bytes and stay readable after a rewrite — their position is preserved, or their internal offsets are fixed for
   the vendors whose notes use absolute offsets; no per-vendor tag decoding.
6. **Reference.** Asked which tool is the conformance reference (tests and reference generation only, never
   shipped). Options: ExifTool, exiv2, or both. Answer: **"ExifTool (Recommended)"**: ExifTool 13.x, its JSON output
   per corpus file as the reference.
7. **Reach into the editor.** Asked whether the epic touches `Darkraise.Imaging.Editor`. Options: library plus
   export options, library only, or library plus a metadata panel. Answer: **"Library plus export options
   (Recommended)"**: the engine's open and export carry parsed metadata, and export gains policies finer than
   `Preserve`/`StripAll` in `ExportSettings` and the Export As dialog; no viewer or editing panel.
8. **Architecture (the approach).** Asked between A, a separate `Darkraise.Imaging.Metadata` module above the codec
   module with one container adapter per format and the codec contract unchanged; B, metadata read and rewrite
   members on `IImageCodec` plus metadata-only codecs for TIFF, HEIF and JPEG XL; and C, the do-less option, parsers
   over `ImageInfo`'s raw blocks with writes through a re-encode (no HEIC, raw or JPEG XL, and every write
   recompresses). Answer: **"A: metadata module (Recommended)"**.
9. **UI profile: users.** Asked who uses the editor, for the project's first UI profile
   (`docs/dforge/ui-ux/profile.md`). Answer: **"darkfoto photographers"**.
10. **UI proof.** Asked how the Export As change is proven, since `tools/capture.sh` needs Windows and the dev host
    is Linux. Options: view-model tests on the Windows dispatch with the rendering rows `unverifiable` until the
    owner accepts them after a Windows capture, the owner captures on Windows mid-run, or accept unproven now.
    Answer: **"Windows CI + view-model tests (Recommended)"**.
11. **State boards.** Asked whether to build boards of the dialog's states before implementation. Answer: **"No
    boards"**.

Finish: keep

The `Finish:` line follows `CLAUDE.md`'s standing rule (end of a plan: commit locally, keep the branch), not a
question.

Answers at the spec review (2026-12-11):

20. **JPEG XL's ICC profile (A31).** Asked whether to defer JPEG XL's ICC profile, entropy-coded in the codestream
    header, to the JPEG XL codec epic or to build its decoder and encoder here. Answer: **"Build it in this epic"**:
    Ruling 14 holds the design.
21. **Extended XMP in a JPEG export** (Fable left it undecided). Asked how a JPEG export treats a joined XMP packet
    over one segment, which `DropOversizeMetadata` would drop. Options: the writer adds extended XMP, keep the drop
    and record it, or open keeps the main packet. Answer: **"Writer adds extended XMP (Recommended)"** (§7).

Early CI: none

Worktree: in-place

Rulings made while writing, not asked (the critic and Fable check them):

12. **One new module, no codec or container file changes.** The module is `src/Darkraise/Imaging/Metadata`
    (`Darkraise.Imaging.Metadata`, public), its internals in `Metadata/Exif`, `Metadata/Xmp`, `Metadata/Iptc` and
    `Metadata/Jxl` (Ruling 14) and `Metadata/Containers` (internal types only). No file under `Imaging/Codecs`, `IO/Containers` or `Imaging/Pixels`
    changes, and `DecodeLimits.cs` is untouched: thirteen fuzz targets list `DecodeLimits.cs` and four list
    `IO/Containers` files, so any change there re-opens their fuzz floors (gate 4), and the codecs' decode and encode
    bytes stay as they are. The module reads through `TiffReader`, `RiffReader`, `IsoBmffReader` and `HeifMeta`
    unchanged and has its own segment walkers for JPEG, PNG, GIF and JPEG XL, because no codec walker records where a
    metadata block sits (`JpegMarkerReader.CollectApp` is private and keeps no offsets; `PngFile` and `GifFile` keep
    none; only `WebPFile.Chunks` lists offsets). It has its own writer for TIFF structures, because `TiffIfdWriter`
    rejects unknown entry types and writes no BigTIFF, which the append-only IFDs of §4 need (its `Pin` and
    `AddBytes`, the fixed-offset mechanism, are what the module's writer copies). It has its own sniffer too:
    `KnownSignatures.Match` first, then the module's rules for what that file does not name (§4). Because the codecs
    keep their own walkers, A36 holds the two in agreement: for every block both read, the codec's bytes and the
    module's are equal, and so are the orientations.
13. **Non-R34 raw containers are read-only.** Canon CR3 (ISO-BMFF with `CMT1`-`CMT4` boxes) and Fujifilm RAF are
    read so darkcloud gets their capture facts; a rewrite of either is refused with `NotSupportedException` before
    any byte is written. Every TIFF-based raw (DNG, CR2, NEF, NRW, ARW, SR2, PEF, ORF, RW2, ERF, 3FR, IIQ) is read
    and written like TIFF. The README says that rewrites of TIFF-based raws are judged by ExifTool only, not by the
    vendors' software.
14. **JPEG XL's codestream header (Decision 20).** In JPEG XL the ICC profile is entropy-coded inside the codestream
    header. The module decodes and encodes that part alone (`Metadata/Jxl`, internal): a bit reader and writer, the
    `SizeHeader` and `ImageMetadata` fields, and the ICC stream. Its decoder takes every entropy coding the format
    allows there (prefix and ANS histograms, hybrid integers, LZ77, context clustering, the ICC predictor); its
    encoder writes one valid choice (prefix codes, no LZ77). No frame is ever parsed. Orientation is read from the
    same `ImageMetadata`. Replacing the profile re-encodes `ImageMetadata` (its `want_icc` and colour-encoding fields)
    and the ICC stream and copies every byte from the first frame on, which starts at a byte boundary after the
    headers (Riskiest assumption). The JPEG XL codec epic may move this code into its codec; until then nothing under
    `Imaging/Codecs` changes (Ruling 12).
15. **Untouched blocks are copied, not re-serialised.** A rewrite copies every byte the edit does not change; a
    block the edit does not touch is copied as stored even when it did not parse. Image data (JPEG entropy-coded
    segments, PNG `IDAT`/`fdAT`, WebP and JPEG XL bitstreams, TIFF strips and tiles, HEIF/AVIF item data and
    `mdat`) is never decoded or re-encoded. The rule binds the export too: an EXIF block with no IFD1 comes out of
    `MetadataFilter.Apply(…, All)` byte for byte.
16. **Lenient reading, warnings, strict mode.** Reading a file returns every block that parsed and one
    `MetadataWarning` per block that did not (the block then absent from the model, its kind and location kept
    internally for Ruling 19), because darkcloud indexes whatever it can; `MetadataReadOptions.Strict` throws instead.
    A `MetadataWarning` holds the block kind, its container offset, the exception type and its message. A per-block
    cap (`MaxBlockBytes`, `MaxEntriesPerIfd`, the XMP and IPTC caps) is lenient like a parse failure: that block is
    dropped with a warning and the others are read, except a TIFF-family file's IFD0 over `MaxEntriesPerIfd`, which
    fails the read in both modes because every block of the file is located through it. A value whose load would
    pass `MaxTotalBytes` is deferred like one over `MaxLoadedValueBytes` (§3), so `MaxTotalBytes` fails a read only
    for structure. The structural caps (`MaxTotalBytes`, `MaxIfds`, `MaxNestingDepth`, `MaxBoxes`, `MaxItems`) and
    cancellation are never lenient. A failure of the structure that locates the blocks (the signature, a TIFF-family
    file's IFD0, the ISO-BMFF `meta` model `HeifMeta` reads) throws in both modes. In a container that is a sequence
    of independent segments, chunks or boxes (JPEG, PNG, GIF, WebP, JPEG XL) a lenient read keeps the blocks found
    before such a failure and adds one warning of kind `Container`; a rewrite of a file with a `Container` warning
    is always refused.
17. **Export thumbnails.** An export never carries the source's embedded thumbnail, which shows the uncropped,
    unedited original: under every policy IFD1 and its pointer are removed from the exported EXIF. No thumbnail is
    regenerated (no encode or resize is added to an export, and a JPEG's EXIF stays within its one segment). One
    carve-out: an EXIF block carried as stored under `Preserve` because it did not parse or is incomplete (§7) keeps
    its IFD1. In a TIFF-family file IFD1 is the second page or a reduced image, not a thumbnail, so `SetThumbnail`
    and `RemoveThumbnail` on a `tiff` container throw `NotSupportedException` before any byte is written.
18. **No benchmark rows.** R4 binds codec decode and encode, PDF page render and OCR page times; metadata has no
    native reference row in it. In its place the module promises bounded work (§9): a read touches only metadata
    and structure bytes, and a rewrite's memory does not grow with the file. A throughput comparison with
    MetadataExtractor belongs to epic #9, which replaces it.
19. **An edit never replaces a block that did not parse or is incomplete.** A block is incomplete when a
    `MetadataWarning` removed content from its kind's read model while the rest parsed: a looping or out-of-range
    sub-IFD pointer dropped (§3), an extended XMP set with a bad offset or MD5 (§3). When an edit touches a kind whose
    block is present in the source but did not parse or is incomplete (Ruling 16), `Rewrite` and `Apply` throw `MalformedFileException` naming the block and its
    offset before any byte is written. A typed edit touches every kind that holds one of its property's slots (§5), so
    `SetRating` on a file whose XMP did not parse is refused rather than written into a fresh packet that would replace
    the stored one. Two exceptions: an edit that removes that kind (`Remove(MetadataKinds)`), and
    `MetadataWriteOptions.ReplaceUnreadableBlocks`, which `MetadataWriteResult` records per block. An XMP packet using
    an RDF form the reader does not support (`rdf:parseType="Literal"`, `rdf:datatype`, `rdf:nodeID`, `rdf:ID`,
    `rdf:bagID`, `rdf:aboutEach`) did not parse for this rule: its edit is refused instead of the form being dropped
    on write. `rdf:resource` is supported (§3).

## 1. Scope

In: R34's four blocks — EXIF (IFD0, IFD1 and its thumbnail, the Exif, GPS and Interoperability IFDs, TIFF
`SubIFDs`, the maker note kept raw and valid), XMP (standard packets and JPEG's extended XMP), IPTC-IIM (records 1
and 2, inside a Photoshop image resource block where the container stores it that way) and ICC (the raw profile,
with a summary through `ColorProfile.Parse`) — read and rewritten in place in JPEG, PNG and APNG, WebP, GIF, TIFF and
BigTIFF, DNG and the TIFF-based raws, HEIF/HEIC and AVIF (still images and image sequences), and JPEG XL (container
and bare codestream); CR3 and RAF read only (Ruling 13). Typed accessors for common properties reconciled by the MWG
rules (§5). Embedded thumbnails and previews listed and readable. The engine's export gains two policies and the Export
As dialog offers them (§7).

Out, each a register row: per-vendor maker-note tag decoding; XMP sidecar files; a metadata viewer or editing
panel in the editor; `SetOrientation` on JPEG XL (§5); the IRB's other resources in an opened document (§7); PSD's image resources (the PSD codec keeps its own); WIC's
metadata path (`Darkraise.Win32UI/Imaging/Wic`, unchanged); darkcloud's migration (epic #9). The resampling-colour
register's deferred rows 13 (profiles synthesised from EXIF `ColorSpace`) and 24 (`StripAll` embeds a parsed
profile's original bytes) stay deferred.

## 2. Layering and public API

`Darkraise.Imaging.Metadata` sits above the codec module, beside Resampling and Color. It may reference
`Darkraise.IO` (and its internal `Containers`), `Darkraise.Imaging.Codecs` (public types and internal helpers such as
`ExifOrientation`, unchanged), `Darkraise.IO.Crc32`, `Darkraise.Imaging.Pixels`, `Darkraise.Imaging.Color` (`ColorProfile` for
the ICC summary only), `Darkraise.Imaging.Primitives` and the `FileFormatException` family; it references nothing of
the document model (`Documents`, `Formats`, `History`, `Develop`, `Rendering`). The codec module, Resampling and Color
reference nothing of it. The engine's export (`Formats/Export`) references it. `Metadata/.editorconfig` makes CS1591 an
error, which makes it a module for `ModuleGuardTests`.

Public surface (names final in the plan; shapes binding):

- `MetadataReader.Read(IByteSource source, MetadataReadOptions? options = null, CancellationToken ct = default)` →
  `MetadataSet`; `MetadataReader.Parse(ImageMetadata blocks, …)` parses the raw blocks a codec's `ImageInfo` or an
  encode's `EncoderOptions.Metadata` holds; its `ContainerId` is null.
- `MetadataSet`: `ContainerId` (one of `jpeg`, `png`, `webp`, `gif`, `tiff`, `heif`, `avif`, `jxl`, `cr3`, `raf`:
  APNG reads as `png`; BigTIFF, DNG and every TIFF raw, ORF and RW2 included, as `tiff`), `Exif` (`ExifData?`), `Xmp`
  (`XmpPacket?`), `Iptc` (`IptcData?`), `Icc` (`IccBlock?`: bytes, and `TryGetProfile`), `Thumbnails`
  (`IReadOnlyList<EmbeddedThumbnail>`: source, format id, size when known, `ReadBytes`), `Properties` (§5),
  `Warnings`, and `ToBlocks()` → `ImageMetadata`. `ToBlocks()` returns: (a) where the container stores each block
  whole (JPEG, PNG, WebP, GIF, HEIF/AVIF, JPEG XL, RAF's JPEG), the stored bytes, a block that did not parse or is
  incomplete included, so §7's "carried as stored" has bytes to carry; only JPEG extended XMP is re-serialised
  (joined into one packet), and IPTC is the bare IIM of resource 0x0404; (b) for a TIFF-family source, an EXIF block
  the module lays out from IFD0 without the image-structure tags, the block tags (700, 33723, 34377, 34675) and
  SubIFDs, plus the Exif, GPS and Interop IFDs and never IFD1; a deferred value is left out with a warning, and the
  maker note follows §3's base-change rule; (c) for CR3, an EXIF block built from `CMT1`, `CMT2` and `CMT4` the same
  way.
- `ExifData`: byte order, `Ifd0`, `Ifd1`, `ExifIfd`, `Gps`, `Interop`, `SubIfds`, `MakerNote` (raw bytes, vendor
  kind, offset base); `ExifDirectory` with `Entries` and `Find(tag)`; `ExifEntry` (tag, type, count, raw value bytes
  when loaded, else `IsDeferred` and its location with `ReadValue(IByteSource)` (§3), typed `TryGet…` readers for
  every TIFF type); `ExifTags` constants for the EXIF 3.0, TIFF 6, GPS and DNG 1.7 tags;
  `ToBytes()`, which takes the source when the block holds deferred values. An entry of a type with no known size
  (`TiffEntry.TypeSize` 0) is kept as its type, count and value field verbatim.
- `XmpPacket`: namespaces and properties (simple, struct, bag, seq, alt and language alternatives, qualifiers);
  `Get`, `Set`, `Remove`; `ToBytes(int padding)`.
- `IptcData`: datasets (record, number, value bytes) in file order, string values decoded through dataset 1:90;
  `ToBytes()` writes UTF-8 with 1:90 set.
- `MetadataEdit`: typed setters for §5's properties (`SetDescription`, `SetKeywords`, `SetCreators`, `SetCopyright`,
  `SetCaptureDate`, `SetLocation`, `SetGps`, `RemoveGps`, `SetRating`, `SetOrientation`, …) applied by the MWG write
  rules, and raw edits (`SetExifEntry`, `RemoveExifEntry`, `SetXmpProperty`, `RemoveXmpProperty`, `SetIptc`,
  `RemoveIptc`, `SetXmpPacket(bytes)`, `SetIccProfile`, `Remove(MetadataKinds)`, `RemoveThumbnail`, `SetThumbnail(jpegBytes)`).
- `MetadataWriter.Rewrite(IByteSource source, Stream output, MetadataEdit edit, MetadataWriteOptions? options = null,
  CancellationToken ct = default)` → `MetadataWriteResult` (blocks written, blocks mapped elsewhere, the maker
  note's outcome, warnings). `Rewrite` never writes to its source; after a failure or cancellation past the first
  byte the output is incomplete and the caller discards it; replacing a file is the caller's temporary file and
  rename (`AtomicFile` is in `Formats`, which the module may not reference; register row for an atomic
  `RewriteFile`, decided by epic #9);
  `MetadataWriter.Apply(ImageMetadata blocks, MetadataEdit edit, string targetFormatId)` → `ImageMetadata` for a
  caller about to encode.
- `MetadataLimits` (its own type, Ruling 12): `MaxBlockBytes` 16 MiB, `MaxTotalBytes` 64 MiB, `MaxIfds` 256,
  `MaxEntriesPerIfd` 4,096, `MaxNestingDepth` 8, `MaxXmpElements` 100,000, `MaxXmpDepth` 64, `MaxIptcDataSets`
  10,000, `MaxBoxes` 100,000, `MaxItems` 10,000, `MaxLoadedValueBytes` 1 MiB (§3); `MetadataReadOptions` and
  `MetadataWriteOptions` carry it. Ruling 16 says which caps are lenient.
- `MetadataFilter.Apply(ImageMetadata blocks, MetadataScope scope)` → `ImageMetadata` (§7). `MetadataScope` (`All`,
  `NoLocation`, `RightsOnly`, `None`) is the module's own enum; the engine maps `Formats.MetadataPolicy` onto it, so the
  module references nothing of `Formats`.

## 3. Blocks

**EXIF.** Parsed with `TiffReader` (offsets relative to the TIFF header, `ContainerLimits` built from
`MetadataLimits`), every entry kept, unknown tags and types included. `TiffReader` reads entries without their
values, and so does the model: a value is loaded only when it is at most `MaxLoadedValueBytes` and is not one of the
image-structure tags (`StripOffsets`, `StripByteCounts`, `TileOffsets`, `TileByteCounts`, `FreeOffsets`,
`FreeByteCounts`). Any other value stays deferred (its type, count and offset kept, `ExifEntry.IsDeferred`), so a
DNG's `OriginalRawFileData` or a BigTIFF's tile tables neither fail the read nor count toward `MaxTotalBytes`. The
block tags of a TIFF IFD (700 XMP, 33723 IPTC, 34377 IRB, 34675 ICC) are blocks, loaded up to `MaxBlockBytes`; a
larger one (a tag-700 XMP bloated by `photoshop:DocumentAncestors`) is a per-block warning (Ruling 16) and the rest
of the file is read. A rewrite copies a deferred value by reference where the container keeps offsets (TIFF, §4) and
streams it from the source into the new block otherwise. Pointers followed:
ExifIFD (0x8769), GPS (0x8825), Interop (0xA005), SubIFDs (0x014A), IFD1 through IFD0's next pointer; a loop or a
pointer outside the block is a warning and the pointer dropped from the read model (the block then incomplete,
Ruling 19). In a TIFF-family file the adapter reads IFD0 and the IFD its next pointer names with `TiffReader.ReadIfd`,
never `ReadChain`: later IFDs of a multi-page file are not read, not counted toward `MaxIfds`, and keep their
offsets in a rewrite (register row). `ToBytes()` lays out a new TIFF structure (IFDs, then values, word-aligned) in
the source byte order, keeping every entry it did not change; gaps in the layout are zeros.
**Maker notes (Decision 5).** The note's vendor is recognised from its header and `Make` (Canon, Nikon types 1-3,
Sony, Fujifilm, Olympus/OM, Panasonic, Pentax, Apple, Samsung, Leica, Sigma, DJI, Google, and "unknown"). A note
whose offsets are relative to itself (Nikon type 3, Fujifilm, Olympus/OM new style, Apple, Pentax `AOC`, Leica types
with their own header) is moved freely. A note with absolute offsets (relative to the TIFF header: Canon, Sony,
Panasonic, Samsung and every unknown vendor) is handled by whether the block keeps its base:

- **The base is kept** (every in-container rewrite, and export): IFD0 may be placed anywhere after the header, as
  `TiffIfdWriter`'s `Pin` layout and `ExifOrientation.Stamp` already do, so an absolute-offset note always keeps its
  offset, the layout placing every other value around it. No shift and no failure.
- **The base changes** (`ToBlocks()` of a TIFF-family or CR3 source, and `Apply` on such blocks): a self-relative
  note is copied; an absolute note that parses as an IFD has its value offsets shifted by the move; any other
  absolute note is left out with a `MetadataWarning`, never an exception on a read path.
- In a block with an absolute-offset or unknown note, every source byte range that no parsed IFD entry references
  also keeps its offset, because such a note may reference data outside its declared range; ranges the edit itself
  frees are still zeroed (§4).

`MetadataWriteResult` records what the maker note got: moved, kept at its offset, shifted, or left out. The plan's
first task proves the rule against ExifTool (Riskiest assumption).

**XMP.** `XmlReader` with `DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersInDocument` from
`MaxBlockBytes` and a depth cap; any XML error is `MalformedFileException`. RDF/XML forms read: element and attribute
properties, `rdf:parseType="Resource"`, `rdf:Bag`/`Seq`/`Alt`, `xml:lang`, qualifiers, several `rdf:Description`
elements, and `rdf:resource` (a simple property flagged as a URI, written back in the same form, the XMP
specification's form for `cc:license` or `xmpRights:WebStatement`); the source's `rdf:about` value is kept. Ruling 19
lists the forms that make a packet unparsed for edits. Written as canonical RDF/XML in one `rdf:Description`, UTF-8, with an `<?xpacket?>` wrapper and padding (2
KiB default). JPEG extended XMP (Adobe XMP Specification Part 3): read by GUID with every chunk's offset checked and
the MD5 of the whole compared (a mismatch makes the XMP block incomplete, Ruling 19); written when the packet exceeds 65,502 bytes, the main packet carrying
`xmpNote:HasExtendedXMP`.

**IPTC-IIM.** Datasets read in file order (standard and extended-length forms), the 1:90 coded character set
honoured (ISO 2022 escape for UTF-8, else Latin-1). In JPEG APP13 and TIFF tag 34377 the Photoshop image resource
block is parsed; resource 0x0404 holds IPTC and 0x0425 its MD5 digest; every other resource is kept byte for byte.
TIFF tag 33723 holds bare IIM.

**ICC.** The raw profile; `IccBlock.TryGetProfile` calls `ColorProfile.Parse` with `ColorProfileLimits` and
returns false on failure. Reassembly per container: JPEG APP2 chunks by sequence, PNG `iCCP` (inflated), WebP
`ICCP`, GIF `ICCRGBG1012`, TIFF tag 34675, the JPEG XL codestream's ICC stream (Ruling 14), HEIF/AVIF `colr` of type `prof` or `rICC` associated with the primary
item.

## 4. Containers

Every adapter locates the blocks (`MetadataSet` plus internal offsets) and rewrites them. The module's sniffer
(Ruling 12) takes `KnownSignatures.Match`'s answer when it names a container of §2's list, then adds what that file
does not name: ORF (`IIRO`, `IIRS`, `MMOR`) and RW2 (`IIU\0`) as `tiff`; an `ftyp` is always judged by its major
and compatible brands, even when `KnownSignatures.Match` answered `heif` for the major brand `mif1`, so an AVIF with
that major brand reads as `avif` (compatible brands (`heic`, `heix`, `hevc`, `heim`, `heis`, `hevs`, `msf1`, `mif1` → `heif`; `avif`, `avis` → `avif`,
`avif` winning when both appear); the `crx ` brand → `cr3`; RAF by its `FUJIFILMCCD-RAW` magic. Any other answer
(`bmp`, `psd`, none) is `UnsupportedFormatException`.

| Container | Read | Rewrite |
|---|---|---|
| JPEG | the first APP1 `Exif\0\0` and the first standard XMP APP1 (as `JpegMetadataCollector` does), extended XMP, APP2 ICC chunks, every APP13 `Photoshop 3.0` segment joined into one IRB, an APP2 MPF segment; stops at the first SOS | new segments replace every old segment of their kind, in place of the first of each kind, after SOI and any APP0; everything from the first SOS on is copied; the IRB is written across as many APP13 segments as it needs, each starting `Photoshop 3.0\0` with at most 65,519 bytes, and only `MaxBlockBytes` refuses it; when the file has an MPF segment, its first MP entry's size changes by the change of the primary image's length and every later entry's offset by the change in bytes after the MP header; an EXIF block over 65,527 bytes or an ICC profile needing more than 255 chunks is refused with `ImageLimitExceededException` naming the block before any byte is written |
| PNG, APNG | `eXIf`, `iTXt` `XML:com.adobe.xmp`, `iCCP`; ImageMagick's `zTXt`/`tEXt` "Raw profile type exif/iptc/xmp/icc" as fallbacks | `iCCP` before `PLTE`, `eXIf` and `iTXt` before the first `IDAT`, CRCs computed; legacy raw-profile chunks of a rewritten kind removed; `SetIccProfile` removes `sRGB` and is refused with `NotSupportedException` when `cICP` is present, because the profile would change nothing a viewer shows; IPTC has no PNG chunk, so typed edits go to XMP (§5) and a raw IPTC edit is refused |
| WebP | `VP8X` flags, `ICCP`, `EXIF` (with or without `Exif\0\0`), `XMP ` | a simple `VP8`/`VP8L` file gains a `VP8X` (canvas from the bitstream header, alpha flag from `ALPH` or the `VP8L` header); chunk order per the container spec; flags, padding and RIFF size updated |
| GIF | application extensions `XMP DataXMP` and `ICCRGBG1012` | both rewritten after the logical screen and global table, before the first image; EXIF and IPTC typed edits go to XMP |
| TIFF, BigTIFF, DNG, TIFF raws | IFD0 tags as EXIF's IFD0, ExifIFD, GPS, SubIFDs, XMP tag 700, IPTC 33723, IRB 34377, ICC 34675; CR2's, ORF's (`IIRO`/`IIRS`/`MMOR`) and RW2's (`IIU`) headers; IFD0 and the IFD after it only (§3) | append-only: the source is copied, changed IFDs and values are written after its end and the header's (or the parent's) pointer is repointed; strips, tiles, maker notes and raw data keep their offsets; every byte range the rewrite unreferences (an old IFD table, the old values of changed or removed entries, a removed sub-IFD and its values) is overwritten with zeros in the copy unless another remaining entry still references it, so a removal leaves no old value in the file; each rewrite grows the file by what it writes, and zeroed ranges are not reused (README); a classic TIFF that would pass 4 GiB is refused |
| HEIF, HEIC, AVIF | `Exif` item (its 4-byte TIFF-header offset honoured), `mime` item `application/rdf+xml`, `colr` `prof`/`rICC`, `thmb` references | the `meta` box is rebuilt with the new items (`iinf`, `iloc`, `iref cdsc` to the primary item, `ipco`/`ipma` for `colr`), their data in a new `mdat` at the end; every construction-method-0 offset pointing past the old `meta` and every `stco`/`co64` entry of a `moov` is shifted by the size change, widening `iloc` offset fields when needed; before the append, every construction-method-0 extent of length 0 (data to the end of the file) is rewritten with its explicit length, widening `iloc` length fields when needed; a last top-level box of size 0 gets its explicit size; only `iloc` and `stco`/`co64` entries pointing past the old `meta` are shifted; the old extents of replaced or removed metadata items are overwritten with zeros in the copy unless another remaining item references them; each rewrite grows the file by what it writes (README); `SetIccProfile` replaces the primary item's `prof` or `rICC` association and keeps `nclx`; a fragmented file (`moof`), a file whose `moov` holds absolute offsets the rewrite does not shift (`saio`, or an `iloc` inside `moov` or `trak`), and a file where the shift would push an `stco` entry past 4 GiB are refused with `UnsupportedFormatException` before any byte is written |
| JPEG XL | `Exif` (starting with the same 4-byte TIFF-header offset as a HEIF `Exif` item), `xml ` and `brob`-wrapped (Brotli, `System.IO.Compression`) boxes; the codestream header (`SizeHeader`, `ImageMetadata`, the ICC stream; Ruling 14), joined across `jxlp` boxes, never a frame | boxes replaced or added before the codestream; a bare codestream is wrapped in a container (signature, `ftyp`, `jxlc`); a file with `jbrd` (JPEG reconstruction) is refused when the edit changes EXIF, XMP or ICC; `SetIccProfile` re-encodes `ImageMetadata` and the ICC stream, copies every byte from the first frame on and updates the size of the box that holds them, and is refused with `NotSupportedException` before any byte is written for a file with `jxli` (a frame index) or whose headers span more than one `jxlp` box; `Remove(Icc)` is refused when the codestream stores a profile, because a codestream must describe its colour space (with none stored it changes nothing) |
| CR3, RAF | CR3 `CMT1`-`CMT4` TIFF structures and `XMP ` uuid box; RAF's embedded JPEG preview and its EXIF | refused (Ruling 13) |

A raw edit of a block the container cannot hold is refused with `NotSupportedException` before any byte is written;
`MetadataSupport`'s meaning for the codecs is unchanged.

## 5. Typed properties and the MWG rules (Decision 4)

`MetadataSet.Properties` returns one reconciled value per property; `MetadataEdit`'s typed setters write it.

| Property | EXIF | IPTC | XMP |
|---|---|---|---|
| Description | ImageDescription | 2:120 | dc:description |
| Title | – | 2:05 | dc:title |
| Creators | Artist | 2:80 | dc:creator |
| Copyright | Copyright | 2:116 | dc:rights |
| Keywords | – | 2:25 | dc:subject |
| Capture date | DateTimeOriginal + SubSecTimeOriginal + OffsetTimeOriginal | 2:55 + 2:60 | photoshop:DateCreated |
| Create / modify date | DateTimeDigitized / DateTime (with their SubSec and Offset tags) | 2:62 + 2:63 / – | xmp:CreateDate / xmp:ModifyDate |
| Location shown | – | 2:90, 2:92, 2:95, 2:101 | photoshop:City/State/Country, Iptc4xmpCore:Location |
| GPS | GPS IFD | – | exif:GPSLatitude/Longitude/Altitude |
| Orientation | Orientation | – | tiff:Orientation |
| Rating | – | – | xmp:Rating |
| Camera | Make, Model, LensModel, BodySerialNumber, ExposureTime, FNumber, ISO, FocalLength, Software, PixelX/YDimension | – | exifEX and aux equivalents |

Reading: EXIF wins for a property it holds (its ASCII read as UTF-8 when valid, else Latin-1). Between IPTC and XMP,
when the IRB's 0x0425 digest matches the MD5 of the stored IPTC (IPTC unchanged since the last MWG-aware write) or
IPTC is absent, XMP wins; when the digest does not match, or no digest exists and no XMP exists, IPTC wins. When IPTC and XMP both exist and no
digest does (every file the existing JPEG encoder writes, and every PNG, TIFF tag-33723 or `Parse(ImageMetadata)`
input), XMP wins for a property it holds and IPTC supplies a property XMP lacks (inference from the MWG guidelines;
the corpus has a case for it, and ExifTool's reading settles it as below). Orientation is not taken from EXIF in
two containers: in HEIF and AVIF it is the primary item's `irot` and `imir` properties, which decoders apply, mapped to
the EXIF value 1-8 (1 when the primary item has neither), and an EXIF `Orientation` that disagrees is a warning; in
JPEG XL it is `ImageMetadata`'s orientation (Ruling 14), and an EXIF `Orientation` that disagrees is a warning. The README says the property is the
transform from the stored image to the displayed one, which HEIF and AVIF decoders apply themselves. Writing:
EXIF is written when the container holds EXIF; the writer never stamps the current time or a tool name
(`xmp:MetadataDate`, `xmp:ModifyDate` and IPTC dates are the caller's edits), so a rewrite is deterministic; IPTC only when the file already has IPTC (then 1:90 is set to UTF-8 and
the digest updated); XMP always where the container holds it; a property with no slot in any block the container
holds is reported in `MetadataWriteResult` and not written. `SetOrientation` on HEIF, AVIF or JPEG XL throws
`NotSupportedException` before any byte is written, because the EXIF tag there changes nothing a viewer shows (writing
JPEG XL's header orientation is a register row).
ExifTool's MWG module (`-use MWG`) is the reference: a corpus case where it and this table disagree, the no-digest case
included, is recorded by the plan's corpus task and goes to the owner before §10 step 5.

## 6. Untrusted input (R2, R3, gate 7)

Every reader honours `MetadataLimits` before allocating (through `AllocationBudget` for container structures and
directly for blocks), checks its token once per IFD, box, segment, chunk, dataset or 4,096 XML nodes, and fails only
with `FileFormatException` subclasses (`MalformedFileException`, `ImageLimitExceededException`,
`UnsupportedFormatException`) in strict mode, or with a warning in lenient mode (Ruling 16). The writer validates the
whole edit and the source's structure before writing its first byte. Fuzz targets (gate 4), each with
`FuzzBudgets`, seeds from the corpus and a 61-minute campaign: `metadata-read` (sniff, read every block, the
properties and the thumbnails' listing of any container), `metadata-rewrite` (read, apply a fixed edit set, rewrite,
read the output back: the output must parse and hold the edit), `xmp` (parse, serialise, parse again: equal
models) and `jxl-header` (decode the header and ICC stream of any bytes; encode each decoded profile and decode it
again: equal bytes). Their `SourcePaths` are `Imaging/Metadata` and the unchanged shared files they reach.

## 7. The engine and the editor (Decision 7)

**Open.** For a source the module reads (§2's containers), the engine's open runs `MetadataReader.Read` on the
source and fills `DocumentMetadata`'s `ExifBlock`, `XmpBlock` and `IptcBlock` from `MetadataSet.ToBlocks()` in place of
the codec's `ImageInfo` blocks: JPEG's extended XMP is joined into the one packet, PNG's ImageMagick raw-profile
fallbacks are read, and the EXIF is the module's full read. Open and `MetadataReader.Read` therefore give the same
blocks for one file. `DocumentMetadata` and the `.dfp` format keep their three blocks: the IRB's resources other than
0x0404 are not carried into a document (register row), and since `JpegMarkerWriter.WriteIptc` writes one 0x0404
resource and no digest, exported files are §5's "IPTC and XMP, no digest" case. A module failure at open, or a
source the module does not read (PSD, BMP, `.dfp`), keeps today's codec blocks. Each `MetadataWarning` at open becomes
an `ImportWarning` of a new kind `ImportWarningKind.MetadataUnreadable` in `OpenResult.Warnings`, message
`<kind> at <offset>: <cause>`. The document's `ExifOrientation` stays the codec's `decoded.ExifOrientation`; A36 holds
it equal to the module's `Properties.Orientation`.

**Export.** `MetadataPolicy` gains `StripLocation` and `CopyrightOnly` after the existing two (stored by name, so
presets and the editor's lenient setting keep loading). `ExportService` replaces its own EXIF/XMP/IPTC selection with
`MetadataFilter.Apply`, then keeps its support warnings, `DropOversizeMetadata` and its measuring of the block with the
encoders' orientation stamp (`ExifOrientation.Stamp` in the PNG and WebP encoders). Under every
policy IFD1 and its thumbnail are removed (Ruling 17). An XMP packet over one JPEG segment (a joined extended
XMP, §7 Open) is not dropped for a JPEG target (Decision 21): the export encodes without XMP into a pooled buffer, then
runs `MetadataWriter.Rewrite` with a `SetXmpPacket` edit over it, which writes extended XMP; PNG, WebP and GIF hold the
packet in one chunk or extension as today:

- `Preserve`: every block.
- `StripLocation`: as `Preserve` without the GPS IFD, XMP `exif:GPS*` and every XMP property whose local name starts
  with `GPS` or `Gps` in any namespace (DJI's `drone-dji:GpsLatitude`), the location properties of §5 in IPTC and XMP
  with IPTC 2:26, 2:27 and 2:100 and `Iptc4xmpCore:CountryCode` (`Iptc4xmpExt:LocationCreated`/`LocationShown` too)
  and the maker note, since some vendors (DJI, for one) store
  position data there and the policy is a privacy promise.
- `CopyrightOnly`: only Creators, Copyright, `xmpRights:*`, `photoshop:Credit`, `Iptc4xmpCore:CreatorContactInfo`
  and their IPTC and EXIF slots; no maker note.
- `StripAll`: unchanged.

The ICC profile follows `ExportColorMode` under every policy, as today. A metadata failure never fails an export:
under `Preserve` a block that did not parse or is incomplete (Ruling 19) is carried as stored, with an `OperationWarning`
`export.metadata-unreadable` naming its kind and cause (its thumbnail, if it is EXIF, then stays); under
`StripLocation` and `CopyrightOnly` such a block is dropped with `export.metadata-not-carried`, because filtering it is
impossible and keeping it could leak what the policy removes.

## UI/UX contract

**UI/UX depth:** feature — the Export As dialog's metadata choice grows from two policies to four

### UI

- **UI-1** — Export As dialog, field "Metadata": the existing `Field` and combo box, four items in this order:
  "Preserve metadata", "Remove location", "Copyright and creator only", "Strip all metadata"; sentence case; no
  other control on the dialog moves.

### UX

- **UX-1** — Choosing an item sets `ExportAsViewModel.Metadata` to `Preserve`, `StripLocation`, `CopyrightOnly`
  or `StripAll`, and `BuildSettings()` carries it into the export.
- **UX-2** — State matrix, metadata field:

  | State | Shows |
  |---|---|
  | opened with the editor's default policy (each of the four) | that item selected |
  | a preset applied | the preset's policy selected (`SyncMetadataAndColor`) |
  | a preset or editor setting naming an unknown policy | the setting falls back as today (`LenientEnumConverter`, preset store) |
  | a format that cannot hold a block (GIF: no EXIF or IPTC; PNG and WebP: no IPTC) | the choice stays and the export reports `export.metadata-not-carried`, as today |

- **UX-3** — Keyboard: the combo box is reached by Tab in its current order, and the arrow keys move through the
  four items.

### Output promise

| ID | Promise |
|---|---|
| OP-1 | Proven in dark and light themes with the default preset; behaviour by view-model tests in the editor suite on the `windows=true` dispatch; the rendering of UI-1 stays `unverifiable` on the Linux host until the owner accepts it after a Windows capture (`tools/capture.sh --mode dark,light --state dialog-ExportAs "Image Editor: Surfaces"`; Decision 10). |
| OP-2 | No state boards (Decision 11). |

## 8. Verification (R5)

ExifTool, `heif-dec`, `avifdec` and `djxl` run only when a corpus is generated, never in a test run: the tests run on three
operating systems without Perl or libheif. The reference is ExifTool from its pinned release tarball (version and
SHA-256 fixed by the plan's first task, run with the host's Perl, never shipped), with libjpeg-turbo, libpng and
libwebp from the existing recipes, and `heif-enc`/`heif-dec`, `avifenc`/`avifdec`, `cjxl`/`djxl` (`djxl`'s ICC
output is the JPEG XL profile reference) and libtiff's tools (pinned
like the other references; an unpinnable tool stops for the owner). Generator `tools/conformance/metadata_generate.py`.
The `references` job regenerates byte for byte, so the HEIC, AVIF, JPEG XL and TIFF base images are encoded once and
committed under the corpus as generator inputs pinned in `source.json` by SHA-256: a regeneration needs ExifTool, Perl,
`heif-dec`, `avifdec` and `djxl` only. The JPEG XL inputs hold lossless and XYB files with embedded profiles, bare and
in a container, a profile whose stream uses LZ77, and a header spanning `jxlp` boxes. `-n` prints rationals as decimals, so the plan's first task fixes the ExifTool options
that report rationals as stored. Three directories:

- **`conformance/metadata`** (kind `values`, `cases.json`, register asset `conformance.metadata`, gate `commit`, LFS,
  at most 8 MiB in all): `read` cases, expected ExifTool's `-j -G1 -n -struct` values for a fixed tag list plus its
  MWG composites. Inputs: generated base images of each writable container, given metadata by ExifTool from fixed tag
  sets (every MWG property, extended XMP, IPTC with matching, mismatching and absent digests and with XMP but no
  digest, conflicts between blocks, non-ASCII text, an iPhone-shaped HEIC with `irot` and a disagreeing EXIF
  orientation, a HEIF with a zero-length extent, a two-image MPF JPEG, a PNG with `cICP`, a DNG with
  `OriginalRawFileData`, a BigTIFF with large tile tables and a TIFF with a tag-700 XMP over its cap, the last three
  synthetic); limit cases near and over each cap, each carrying its own small `MetadataLimits` in `cases.json` so no
  committed file approaches a default cap; small JPEGs given the maker notes of the raw files below by ExifTool;
  trimmed copies of those raws, which the generator makes (strip, tile and `mdat` data cut to a fixed short length
  with their offset and count entries patched, each preview IFD kept with a tiny replacement JPEG), ExifTool's reading
  of the trimmed file being the reference; and a hand-written malformed list (truncations, loops, offsets past the
  end, oversized counts, bad XML, DTDs, unsupported RDF forms, bad IRBs, bad `iloc`) naming, per file, a warning or
  an exception for each of the two modes.
- **`conformance/metadata-raw`** (storage `generated`, gate `nightly`): the real camera files under CC0 from
  raw.pixls.us, one per raw format of §1 (DNG, CR2, CR3, NEF, ARW, RAF, ORF, RW2, PEF), and the camera-original Canon
  and Sony JPEGs of §10 step 1, named in `source.json` by URL, SHA-256 and licence (a source without a clear licence
  stops for the owner). `source.json`, `cases.json` and ExifTool's reference values (small text) are committed; only
  `cases/` is fetched by URL and SHA-256. `generate.py --materialize` refuses a `values` corpus today, so the plan adds
  materialize support for this corpus to it and to the "Generate the nightly corpora" step, and a `corpus=true` run
  needs no Perl. `read` cases as above, and rewrite cases of the two camera JPEGs, run by `corpus=true`, so the
  riskiest assumption stays tested after step 1.
- **`conformance/metadata-rewrite`** (kind `encode`, gate `commit`, LFS), the pattern of `png-encode`: the generator
  builds `tools/conformance/metadata-rewrite-host`, which runs `MetadataWriter.Rewrite` with each case's edit object
  over inputs of `conformance/metadata` (the trimmed raws included, so no test needs the nightly files), and the
  generation fails unless, for every output, ExifTool reads the
  edited tags with the edit's values and every other tag of the case's list with the source's values,
  `exiftool -validate` reports no warning the source did not have, the image data is unchanged (equal decoded pixels
  through `heif-dec`/`avifdec` for HEIC and AVIF, equal bytes of every strip, tile, item extent and codestream
  otherwise), and no value the edit removed occurs anywhere in the output bytes. The case records the output's
  SHA-256, or, when the output holds a deflate stream the rewrite wrote (PNG `iCCP` after `SetIccProfile`), a hash of
  the inflated data (`png-encode`'s `hashMode: inflated`). The plan adds `metadata-rewrite` to the `references` job's
  `setup-dotnet` condition and keeps its generation within that job's 15-minute limit and generate-twice
  comparison. The portable test runs the same rewrite and compares that hash, reads the output back through
  `MetadataReader` and compares the edited and untouched values, and decodes JPEG, PNG, WebP and GIF outputs through
  the codecs to the source's pixels. A change under `Imaging/Metadata` that changes output bytes regenerates the
  corpus, so ExifTool and libheif judge every writer change before it lands.

Comparison: exact for text, integers and rationals as fractions; 1e-9 for GPS degrees.

## 9. Bounded work, NativeAOT, documentation

- **Bounded work (Ruling 18).** Reading a JPEG reads no byte at or after its first SOS; a TIFF, no strip or tile
  byte; a HEIF, AVIF or CR3, no byte of an image item or of `mdat` except the metadata items; a PNG, no `IDAT` byte.
  A JPEG XL read reads no byte from its first frame on.
  A rewrite rents at most the structure of the read (bounded by `MaxTotalBytes`) plus twice the metadata it writes
  plus 1 MiB, never in proportion to image data; `stco` and `co64` tables are shifted in a streamed pass.
- **NativeAOT (R58).** `ModuleGuard.Covers` gives no folder's check to its subfolders, so `Darkraise.AotTests`
  gains one check per folder that holds a `.cs` file (`Imaging/Metadata`, `/Exif`, `/Xmp`, `/Iptc`, `/Jxl`, `/Containers`),
  and the four `--minimum-expected-checks` values rise by that number. Together they read and rewrite an in-memory
  JPEG, PNG, WebP, GIF, TIFF, HEIF and JPEG XL, XMP included; `ModuleGuardTests` passes.
- **Documentation (R7, gate 8).** README section "Metadata" with samples equal to the test bodies marked
  `// README:metadata`; `CHANGELOG.md`; `CLAUDE.md`'s 1a and Imaging lines name the module.

## 10. Plan shape

1. The riskiest-assumption slice: the pinned ExifTool, one Canon and one Sony JPEG with real maker notes, an EXIF
   rewrite that grows the block, and a HEIC and an AVIF `meta` rewrite with the offset shift, each read back by
   ExifTool with the same maker-note values and by `heif-dec`/`avifdec` to the same pixels; and one RW2, whose EXIF
   layout ExifTool shows (the inference is that Panasonic keeps its camera EXIF in the `JpgFromRaw` JPEG, tag 0x002E;
   if it holds, RW2 gets its own §4 row, read and rewritten through that JPEG's APP1); and a JPEG XL header slice: the
   ICC stream of a `cjxl` lossless and an XYB file decoded to `djxl`'s profile, a replaced profile encoded, and the
   output read back by `djxl` with the new profile and every byte from the first frame on equal to the source's. A
   miss stops for the owner.
2. Blocks: EXIF model, reader and writer with the maker-note rule; IPTC and IRB; XMP; ICC summary; the JPEG XL header
   and ICC stream decoder and encoder (Ruling 14).
3. Container reads, all nine rows of §4, and the thumbnail listing.
4. Rewrites, in §4's order.
5. The MWG properties and edits.
6. The engine's policies and the dialog; then the early CI run if the spec review asks for one.
7. Corpus, fuzz targets, NativeAOT check, documentation.
8. CI evidence: merge `master`, push, `references=metadata:verify`, `references=metadata-rewrite:verify`,
   `corpus=true`, `windows=true`, `macos=true`,
   `aot=true`, the four campaigns.

## Acceptance

A1. [test, high] `MetadataReader.Read` returns, for every `read` case of `conformance/metadata`, the EXIF, XMP and IPTC values and ICC bytes ExifTool reports for the case's tag list, exact for text, integers and rationals and within 1e-9 for GPS degrees, for JPEG, PNG, APNG, WebP, GIF, TIFF, BigTIFF, DNG, CR2, NEF, ARW, ORF, RW2, PEF, HEIC, AVIF, JPEG XL, CR3 and RAF (the trimmed raws in `conformance/metadata` on every run, the full raw files in `conformance/metadata-raw` under `corpus=true`).
A2. [test, high] Every IFD of an EXIF block is read: IFD0, IFD1, ExifIFD, GPS, Interop and TIFF SubIFDs, with unknown tags kept with their raw value bytes and entries of unknown types kept as their type, count and value field verbatim, and `ExifData.ToBytes()` of an unedited block parses back to the same entries.
A3. [test, high] `references=metadata-rewrite:verify` passes at the epic's head: for every case of `conformance/metadata-rewrite`, ExifTool reads the edited tags of `MetadataWriter.Rewrite`'s output with the edit's values and every other tag of the case's list with the source's values, and `exiftool -validate` reports no warning the source did not have; the portable test produces the recorded SHA-256 for every case and reads the same values back through `MetadataReader`.
A4. [test, neg, high] A rewrite never changes image data: JPEG, PNG, APNG, WebP and GIF outputs decode through `CodecRegistry` to the source's pixels, and in TIFF, DNG, the TIFF raws, HEIC, AVIF and JPEG XL outputs every strip, tile, image item extent and JPEG XL byte from the first frame on equals the source's.
A5. [test, high] In `conformance/metadata-rewrite`, after a rewrite that grows the EXIF block of a JPEG carrying a Canon, Nikon, Sony, Fujifilm, Olympus, Panasonic or Pentax maker note, ExifTool reads the same maker-note tag values as from the source; the camera-original Canon and Sony JPEGs of `conformance/metadata-raw` pass the same check under `corpus=true`; and a JPEG built from the `ToBlocks()` EXIF of a TIFF whose absolute-offset maker note parses as an IFD (the shift of §3) reads back in ExifTool with the source's maker-note values.
A6. [test, high] A rewrite whose IFD0 grows past a Canon maker note keeps the note at its offset (`MetadataWriteResult` says kept), and `ToBlocks()` of a TIFF with an absolute-offset maker note that does not parse as an IFD leaves the note out with a `MetadataWarning` and throws nothing.
A7. [test, high] A JPEG XMP packet over 65,502 bytes is written as extended XMP with `xmpNote:HasExtendedXMP` and reads back whole through `MetadataReader` and, in `conformance/metadata-rewrite`, ExifTool; an extended chunk set with a wrong offset or MD5 is a warning and the extended part absent.
A8. [test, high] A Photoshop IRB keeps every resource other than 0x0404 and 0x0425 byte for byte through an IPTC edit, 0x0425 holds the MD5 of the written IPTC, an IRB spread over two APP13 segments is read whole, and an IRB over 65,519 bytes is written across consecutive APP13 segments each starting `Photoshop 3.0\0`.
A9. [test, high] `MetadataSet.Properties` equals ExifTool's MWG composites for every MWG case of the corpus, the no-digest case included.
A10. [test, high] A typed edit (description, title, creators, copyright, keywords, capture date with offset, location, GPS, rating, and orientation outside HEIF, AVIF and JPEG XL) writes every block of §5 that the container holds, writes IPTC only when the source had IPTC, sets 1:90 to UTF-8 and updates the digest, and reports each property it could not place.
A11. [test, high] Adding metadata to a simple `VP8` and a simple `VP8L` WebP writes a `VP8X` with the bitstream's canvas size and alpha flag, and the output decodes to the source's pixels.
A12. [test, high] A TIFF rewrite is append-only: the output starts with the source's bytes except the repointed pointers and the zeroed ranges, and a classic TIFF that would pass 4 GiB is refused before any byte is written.
A13. [test, high] In `conformance/metadata-rewrite`, a HEIC and an AVIF still image, an AVIF sequence with a `moov` and a HEIF whose item has a zero-length extent, rewritten with new EXIF, XMP and ICC, decode with `heif-dec` or `avifdec` to the source's pixels, every image item's bytes equal the source's, and ExifTool reads the new values; a fragmented file is refused.
A14. [test, high] A bare JPEG XL codestream given EXIF and XMP becomes a container whose `jxlc` holds the codestream byte for byte; `brob`-wrapped boxes are read; a file with `jbrd` is refused when the edit changes EXIF or XMP.
A15. [test, neg, high] A rewrite of CR3 or RAF, and a raw edit of a block the container cannot hold (IPTC in PNG, EXIF in GIF), `SetThumbnail` or `RemoveThumbnail` on a `tiff` container, `SetOrientation` on HEIF, AVIF or JPEG XL, and `SetIccProfile` on a PNG holding `cICP`, throws `NotSupportedException` before any byte is written.
A16. [test, high] The thumbnail listing returns IFD1's JPEG thumbnail, the JPEG previews of raw files' IFDs and HEIF `thmb` items with their format ids, and `ReadBytes` returns their bytes.
A17. [test, neg, high] Every file of the malformed list gives, in each mode, the warning or exception the list names for that mode: in lenient mode a failure of a block gives its warning with the other blocks read, a failure inside a JPEG, PNG, GIF, WebP or JPEG XL sequence keeps the blocks before it with a `Container` warning, and a failure of the locating structure (signature, a TIFF-family IFD0, the HEIF `meta` model) throws in both modes; no other exception type; a rewrite of a file with a `Container` warning is refused.
A18. [test, neg, high] An IFD count, structure size (`MaxTotalBytes`), nesting depth, box count or item count over the case's `MetadataLimits` value fails the read with `ImageLimitExceededException` before any allocation sized from it, in lenient mode too; a block size, entry count, XMP element count or depth or IPTC dataset count over the case's value fails in strict mode (a TIFF-family IFD0 over `MaxEntriesPerIfd` fails in both modes) and in lenient mode drops that block with a warning, the other blocks read, both before any allocation sized from it; an XMP packet with a DTD fails with `MalformedFileException` and resolves nothing.
A19. [test, neg, high] For one file per container of at most 8 KiB, every truncation and every single-byte corruption, and for every other corpus file of at most 64 KiB, a truncation at each block boundary and at 64 evenly spaced offsets, read and rewritten, yield a result or a `FileFormatException` subclass: no other exception, no call over 10 s, no allocation over four times the input plus 1 MiB.
A20. [test, high] A token cancelled inside a read or a rewrite stops it with `OperationCanceledException`, checked per IFD, box, segment, chunk, dataset, 4,096 XML nodes and copied buffer.
A21. [test, high] Reading the metadata of a JPEG, TIFF, PNG, HEIC, AVIF and CR3 through a counting `IByteSource` reads none of the image-data bytes §9 names, and rewriting a 200 MB synthetic TIFF the test builds at run time rents at most the read's structure plus twice the written metadata plus 1 MiB.
A22. [test, high] Export under `StripLocation` writes no GPS IFD, no XMP `exif:GPS*` and no XMP property whose local name starts with `GPS` or `Gps`, none of §5's location properties nor IPTC 2:26, 2:27, 2:100 or `Iptc4xmpCore:CountryCode`, and no maker note, and keeps every other block; under `CopyrightOnly` only §7's rights properties and the ICC profile `ExportColorMode` allows; under every policy the exported EXIF has no IFD1 and no thumbnail, except an EXIF block carried as stored under `Preserve` (Ruling 17).
A23. [test, neg, high] Export under `Preserve` and `StripAll` writes the same bytes as before this epic for every existing export test unless the source's EXIF had an IFD1; where it had one, the bytes differ only in the EXIF block, which parses to the same entries less IFD1; every existing export, preset and editor test passes unchanged or with only that EXIF difference.
A24. [test, high] An export preset and the editor's default setting store `StripLocation` and `CopyrightOnly` by name and load them back; presets written before this epic load unchanged.
A25. [test, high] UX-1: choosing each of the four items in `ExportAsViewModel` sets `Metadata` to the matching policy and `BuildSettings()` carries it; UX-2: opening with each default and applying a preset selects the matching item; the dialog built through `ExportAsDialog.ShowAsync` (`ExportAsDialogTests`) has a Metadata combo holding UI-1's four labels in order whose selected index follows `vm.Metadata` for each policy and after a preset (editor suite, `windows=true`).
A26. [demo, high] UI-1, UX-3: the Export As dialog's Metadata field renders in dark and light themes, is reached by Tab and moved through by the arrow keys (Windows capture; `unverifiable` on the Linux host until the owner accepts it).
A27. [test, neg, high] No type in `Darkraise.Imaging.Metadata` references the document model, and no type of the codec module, `Darkraise.Imaging.Resampling` or `Darkraise.Imaging.Color` references `Darkraise.Imaging.Metadata` (architecture test); no file under `Imaging/Codecs`, `Imaging/Pixels` or `IO/Containers` changed.
A28. [test, neg, high] At the epic's head, before its campaigns are recorded, `python3 tools/gates/fuzz_floor.py` names only `metadata-read`, `metadata-rewrite`, `xmp` and `jxl-header` below their floor.
A29. [test, high] The four fuzz targets are registered with their stores and seeds, each with a campaign of at least 3,660 seconds and no finding; `fuzz_floor.py` prints `fuzz floor: met`.
A30. [test, high] The NativeAOT check app holds the `Imaging/Metadata` check and passes on linux-x64 at both instruction-set builds and in the `aot=true` legs; every public member of `Imaging/Metadata` is documented with CS1591 an error; the README "Metadata" samples equal the test bodies marked `// README:metadata`; `CorePortabilityTests` passes and core builds with zero warnings.
A31. [test, high] Decision 20: for every JPEG XL case `MetadataSet.Icc` equals the profile `djxl` writes and `Properties.Orientation` the header's; the module's ICC encoder output decodes through its decoder to the same bytes for every corpus profile; in `conformance/metadata-rewrite`, `SetIccProfile` on a lossless and an XYB JPEG XL file, bare and in a container, gives a file whose profile `djxl` reports as the new one, which `djxl` decodes without error, whose bytes from the first frame on equal the source's, and whose lossless output decodes to the source's samples; `Remove(Icc)` of a file that stores a profile, and an ICC edit of a file with `jbrd`, with `jxli` or with headers over several `jxlp` boxes, throw `NotSupportedException` before any byte is written.
A32. [test, neg, high] After `RemoveGps` on a TIFF, a DNG, a HEIC and a JPEG, and after `Remove(MetadataKinds.Xmp)` on a TIFF and a HEIC, the source's removed value bytes (the GPS IFD's rational values, the XMP packet) occur nowhere in the output; in the TIFF and HEIF outputs every range this rewrite unreferenced (old IFD tables, old values of changed or removed entries, removed sub-IFDs, old extents of replaced or removed items) is zeros, and every other source byte outside the repointed pointers is unchanged.
A33. [test, neg, high] Ruling 19: `SetRating` on a JPEG whose XMP does not parse, `SetDescription` on a JPEG whose EXIF IFD0 does not parse, `SetDescription` on a JPEG whose EXIF has a looping GPS pointer and `SetRating` on a JPEG whose extended XMP fails its MD5 (incomplete blocks), throw `MalformedFileException` naming the block and offset, and the output stream receives no byte; the same edit with `ReplaceUnreadableBlocks` writes and `MetadataWriteResult` records the replaced block; `Remove(MetadataKinds.Xmp)` on the first file succeeds; export of each under `Preserve` carries the block as stored with `export.metadata-unreadable`, and under `StripLocation` drops it with `export.metadata-not-carried`.
A34. [test, high] An iPhone-shaped HEIC with `irot` and a disagreeing EXIF `Orientation` reports the `irot`/`imir` orientation and a warning; a JPEG XL file reports `ImageMetadata`'s orientation, with a warning when its EXIF disagrees; `SetOrientation` on HEIF, AVIF and JPEG XL throws `NotSupportedException` before any byte is written.
A35. [test, high] Opening a JPEG with extended XMP and a PNG with ImageMagick raw-profile fallbacks gives `DocumentMetadata` blocks equal to `MetadataReader.Read(...).ToBlocks()` for EXIF, XMP and IPTC; a DNG with `OriginalRawFileData`, a BigTIFF with large tile tables and a TIFF with a tag-700 XMP over the case's cap read their EXIF (the last with an XMP warning); a TIFF and a trimmed raw give a `ToBlocks()` EXIF of IFD0 without image-structure and block tags, with the Exif, GPS and Interop IFDs and no IFD1, and the Windows suite opens a TIFF through `WicTiffCodec` with the same blocks; an ORF, an RW2, an HEIF whose major brand is `msf1` and an AVIF whose major brand is `mif1` sniff as `tiff`, `tiff`, `heif` and `avif`; a two-image MPF JPEG keeps its second image readable by ExifTool after an EXIF, XMP and ICC edit; a JPEG edit that would make EXIF exceed 65,527 bytes throws `ImageLimitExceededException` before any byte is written.
A36. [test, high] For every corpus file a codec decodes that holds one plain block of a kind (no extended XMP, no raw-profile fallback), the codec's `ImageInfo` EXIF, XMP and ICC bytes equal `MetadataReader.Read(...).ToBlocks()` for that kind, and the codec's EXIF orientation equals `Properties.Orientation`.
A37. [test, high] Decision 21: exporting to JPEG under `Preserve` a document opened from a JPEG with extended XMP writes extended XMP that `MetadataReader` reads back equal to the document's `XmpBlock`, with no oversize warning, and the output's segments from the first SOS on equal those of the same export without XMP.

## Riskiest assumption

That in-place rewriting keeps files valid where offsets are absolute: EXIF blocks whose maker notes use offsets
relative to the TIFF header (Canon, Sony, Panasonic), and HEIF/AVIF files whose `iloc` and `stco` offsets must move
with the `meta` box; and, for JPEG XL, that the first frame starts at a byte boundary after the headers (inference
from the format, unverified), so re-encoding the header and ICC stream leaves every frame byte in place, and that
libjxl reads the module's ICC encoding. If any of these rules breaks files, "read and write all" with "raw, kept valid" (Decisions 3 and 5)
fails for the formats darkcloud's phone photos and camera JPEGs use. Evidence: unverified — the plan's first task
verifies it (§10 step 1), with ExifTool, libheif/libavif and libjxl as the judges, before any other task.

## Critic findings

Architecture critic, 2026-12-10 (`dforge:judge-opus`): 1 Blocker, 7 High, 12 Medium, 5 Nit. Every Blocker and High is
fixed in the design.

- [Blocker, fixed] A typed or raw edit replaced a block that failed to parse: Ruling 19 refuses the edit, A33.
- [High, fixed] Limits failed the whole read on valid files: values load lazily and per-block caps are lenient
  (Ruling 16, §3), A18 and A35.
- [High, fixed] Removals left the old bytes in TIFF and HEIF outputs: unreferenced ranges are zeroed (§4), A32, and the
  rewrite corpus checks every removed value is absent.
- [High, fixed] Zero-length HEIF extents grew with the appended `mdat`: made explicit before the append (§4), A13.
- [High, fixed] ExifTool and libheif at test time: they judge only at generation, in `conformance/metadata-rewrite`
  on the `png-encode` pattern (§8), A3.
- [High, fixed] Decision 7's "open carries parsed metadata" was unmet: open reads through the module (§7), A35; the
  IRB's other resources stay out of documents (register row).
- [High, fixed] Orientation ignored `irot`/`imir` and JPEG XL's codestream: §5, A34.
- [High, fixed] Real raws in a commit-gate LFS corpus: moved to `conformance/metadata-raw`, gate `nightly`, storage
  `generated`; the commit-gate corpus is capped at 8 MiB (§8).
- [Medium, fixed] Export outcome on a module failure or an unparsed block: §7, A33.
- [Medium, fixed] Thumbnail regeneration contradicted A23: Ruling 17 now drops the thumbnail under every policy;
  A22 and A23 rewritten.
- [Medium, fixed] MWG rule for IPTC and XMP with no digest: §5 (inference, settled by the corpus case).
- [Medium, fixed] Two sets of JPEG, PNG and GIF walkers with no parity check: A36 (Fable).
- [Medium, fixed] The sniffer missed ORF, RW2 and HEIF sequence brands: Ruling 12, §2, §4, A35.
- [Medium, fixed] JPEG blocks over one segment's capacity: refused (§4), A35.
- [Medium, fixed] Unlisted XMP RDF forms dropped on write: the packet counts as unparsed for edits (Ruling 19).
- [Medium, fixed in part] `StripLocation` kept maker notes: dropped now (§7, A22); an older build reading a new policy
  as `Preserve` through `LenientEnumConverter`'s fallback is not changed.
- [Medium, fixed] `Rewrite` after a failure past the first byte, and in-place use: §2 (Fable); an atomic
  `RewriteFile` is a register row for epic #9.
- [Medium, fixed] `MetadataWarning`'s content and its mapping into export warnings: Ruling 16, §7.
- [Medium, in the plan's first task] RW2 keeps its camera EXIF in the embedded JPEG (inference): §10 step 1.
- [Medium, fixed] An ICC write ignored PNG `cICP`/`sRGB` and HEIF `nclx`: §4, A15 (Fable).
- [Nit, fixed] Ruling 12 undersold `TiffIfdWriter`.
- [Nit, fixed] BMP V5 in the ICC list: removed.
- [Nit] Wrapping a bare JPEG XL codestream adds no `jxll` level box: register row.
- [Nit, fixed] The rewrite memory bound did not count a shifted `moov`'s `stco`/`co64`: §9.
- [Nit] No throughput figure for darkcloud's bulk indexing: epic #9 owns it (Ruling 18).

## Review rulings

Fable spec review, round 1 (2026-12-11, `dforge:judge-fable`): 40 rulings, 2 undecided, 0 Blocker and 0 High left
open, so no second round. Every ruling is applied above.

- Decisions 1-11 — honoured; no change.
- Ruling 12 — upheld; parity row A36; §4 names the first EXIF and first XMP APP1 of a JPEG.
- Ruling 13 — upheld; README says TIFF-raw rewrites are judged by ExifTool only.
- Ruling 15 — upheld; binds export byte for byte when EXIF has no IFD1; A23 tightened.
- Ruling 16 — upheld; a TIFF-family IFD0 over its cap fails in both modes; loads past `MaxTotalBytes` defer.
- [Medium] Container failures in lenient mode — locating structure throws; segment containers keep earlier blocks with
  a `Container` warning; A17 reworded.
- Ruling 17 — upheld; carve-out for EXIF carried as stored; thumbnail edits on `tiff` refused (A15).
- Ruling 18 — upheld; throughput comparison goes to epic #9.
- [High] Ruling 19 covered whole blocks only — incomplete blocks follow it too; A33 gains two cases.
- [Medium] `rdf:resource` is supported; only `parseType="Literal"`, `datatype`, `nodeID`, `ID`, `bagID`, `aboutEach`
  make a packet unparsed for edits.
- [High] `ToBlocks()` was undefined — defined in §2 for whole-block, TIFF-family and CR3 sources; A35 gains TIFF,
  trimmed-raw and Windows TIFF-open cases.
- [Medium] Maker-note branches — a kept base never shifts or fails; a changed base shifts IFD notes and leaves others
  out with a warning; unreferenced ranges keep their offsets beside an absolute note; A5 and A6 rewritten.
- [Medium] A5's inputs — camera-original Canon and Sony JPEGs in `metadata-raw`; Apple dropped from A5.
- [Critic High, limits] Multi-page TIFF: IFD0 and the next IFD only; register row.
- [Medium] Limit cases carry their own small `MetadataLimits`; A18 and A35 say "the case's cap"; A21 builds its TIFF.
- [Critic High, removed bytes] A12 and A32 reworded; HEIF zeroing skips extents still referenced; re-laid gaps are
  zeros; HEIF grows per rewrite (README).
- [Critic High, zero-length extents] Size-0 last box, unshifted absolute offsets (`saio`, nested `iloc`) and `stco`
  overflow refused; only offsets past the old `meta` shift.
- [Critic High, reference tools] No time or tool stamps; inflated hash for written deflate; `setup-dotnet` condition
  and job limits in the plan.
- [Medium] Base images for the encoders are committed inputs pinned by SHA-256.
- [Critic High, open] Open warnings are `ImportWarning` of kind `MetadataUnreadable`; the digest-on-export clause is
  struck.
- [Critic High, orientation] No `irot`/`imir` means 1; README defines the property.
- [Critic High, raws in LFS] `metadata-raw` commits its text and fetches `cases/`; the plan adds materialize support.
- [Medium] Raws are trimmed by the generator, previews kept as tiny JPEGs.
- [Medium] JPEG IRB spans several APP13 segments of 65,519 bytes; A8 and A35.
- [Medium] MPF entries are updated by a rewrite; corpus case in A35.
- [Medium] ICC write against `cICP`/`sRGB` and `nclx`: §4, A15.
- [Medium] `StripLocation` adds country codes and every `GPS`/`Gps` XMP property; A22.
- [Medium] One NativeAOT check per module folder; minimum counts rise by that number.
- [Medium] UX-2's fourth state replaced with formats that cannot hold a block.
- [Low] A25 asserts the dialog's combo labels and selection; A26 keeps rendering and keyboard.
- [Medium] A19 bounded to small files in full and boundary truncations otherwise.
- [Medium] `Rewrite` failure semantics in §2; atomic `RewriteFile` a register row.
- [Low] A9 reworded to ExifTool's composites; the first task fixes the rational output options.
- [Low] §9's bound restated; A20 checks per copied buffer.
- [Low] Unknown TIFF types kept verbatim; A2 reworded.
- [Low] Stale `tiff:Orientation` in exports — register row.
- [Low] Register gaps — rows added; A21 and A31 mapped.
- [Nit] `Darkraise.IO.Crc32`; the orientation stamp is the encoders'.
- [Nit] Sniffer: ORF `IIRS`, compatible brands always consulted; JPEG XL `Exif` offset prefix; `Parse` has no
  `ContainerId`.
- [Nit] Execution strategy — kept as written: `sequential — inline execution` is the dforge plan form every spec of
  this repository uses (dforge 5.9 runs every plan inline).
