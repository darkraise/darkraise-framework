# AVIF decode

**Written 2026-12-16.** M8 epic #1 of the portable media stack, requirement R24 of
`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`; wave A, lane 1 of four (with HEIC decode, JPEG XL decode
and text shaping) in `docs/dforge/plans/2026-12-16-portable-media-stack.md`. Waits for nothing.
**Asked:** 1. Decode AV1 intra frames at 8, 10 and 12 bits, with film grain applied by default and a request option to
skip it 2. Alpha 3. Grids 4. Image sequences, delivered as frames 5. Untrusted input is safe: caps checked before
allocation, cancellation per row or block, only the documented failure types (R2) 6. A fuzz target (R3) 7. Output
matches the reference decoder on a public corpus, bit-exact for the AV1 planes (R5) 8. Origin headers and notices for
ported code (R6) 9. XML documentation and a README section with a runnable sample (R7) 10. NativeAOT checks, and every
SIMD kernel with a scalar and an Arm path beside x86 (R58) 11. Cancellation checks in HeifMeta's `iloc`, `ipma` and
item-data loops and IsoTrack's `stts`, `stsc` and `ctts` loops (the carried M1 finding,
`docs/dforge/registers/2026-11-24-m8-modern-formats.md` row 7, moved here from the HEIC lane) 12. The shared HEIF image
layer the HEIC lane builds on, with its contract tested (session rulings 2026-12-16) — under the owner's
2026-12-14 rescope (vector tests, fuzz campaigns batched in the nightly, an Opus review in Verify)
**Panel:** requirements, design, feasibility, verification, risk (dforge:judge-fable); judge dforge:judge-opus; 22
confirmed and fixed (F2 in part), 0 refuted; round 2 design, verification: 12 confirmed and fixed; final round (design,
feasibility): 10 findings applied, not judged
**Rulings:** `docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md` (the shared HEIF layer's contract, settled by the session during the panel; "ruling N" below cites it)
**Approved:** 2026-12-16 by the owner, every decision for the owner as recommended (accepted risks included)
**Amended:** 2026-12-16 by the owner: built in sequence with the other wave A epics on `feat/imaging-wave-a` by one dforge auto run (`docs/dforge/plans/2026-12-16-imaging-wave-a.md`); the run never pushes or merges, so where this plan says a session pushes its branch, the owner pushes the wave branch for CI instead. The early merge is dropped: the shared HEIF layer stays on the wave branch after phase 3, and the HEIC plan is built after this one on the same branch.
**Closed:** 2026-12-19 — landed with imaging wave A, merged into local master on the owner's word; open report rows stay with their owners

## What reading the code found

- **The codec only encodes.** `Codecs/Avif/AvifCodec.cs` sniffs `avif`/`avis`, throws `NotSupportedException` from
  `Identify` and `Decode`, and is in `CodecRegistry.CreateDefault()`; `AvifCodecTests`, acceptance A18 and A32,
  `ServeRobustnessTests` and `CodecRegistryOperationTests` pin that. - **Normative AV1 parts are ported** from libaom
  3.14.1 for the encoder's reconstruction (`InverseTransform`, `Av1/Intra/`, `Deblock`, `Cdef`, `DefaultCdfs`,
  `Av1Picture` with 16-bit planes via `AllocationHook.Allocate<ushort>`); their SIMD kernels use only
  `Vector128`/`Vector256`, so the 128-bit path is the Arm path `SimdGuardTests` accepts. They are shaped for the
  encoder's subset (key frames, one tile group, no superres, screen content, segmentation, delta q or restoration;
  `Deblock` at one level per plane with 64x64 superblocks; `EnableIntraEdgeFilter` a constant), so decoding changes
  kernels the encoder's bit-exactness rests on (D3).
- **Containers:** `HeifItem.cs` keeps `auxC` as `HeifAuxC(string AuxType)` (no subtype bytes) and `av1C`, `hvcC`,
  `a1op`, `lsel` as `HeifOtherProperty(IsoBox)`, a position only, with `HeifMeta`'s reader private. The `iinf` and
  `iref` loops already cancel (`ReadPayload` reaches `IsoBmffReader.ReadExactly`); `iloc`, `ipma`, `ReadItemData` and
  IsoTrack's `stts`, `stsc`, `ctts` loops do not. Item counts are weighed against a chain length the codecs fill from
  `MaxFrames`. Tests: `tests/Darkraise.Core.Tests/IO/Containers/`.
- **Contracts:** `DecodeRequest` has no codec option; `ImageInfo` has no CICP; `CodecBuffers` rents `byte[]` only;
  `WebPCheckpoints` is the cancellation pattern.
- **Tooling:** `avif_tools.json` pins libavif 1.4.2, libaom 3.14.1 (with screen-content tools edited off) and dav1d
  1.5.3; `avif_build.py` builds one libaom.
- **Sizes and licences:** libavif's 54 `tests/data` files are 50.1 MB as RGBA16; its README gives
  `arc_triomphe_extent1000_nullbyte_extent1310.avif` CC BY-NC 2.5 and `seine_sdr_gainmap_big_srgb.avif` no licence.
- **Serving and AOT:** `ServingDecoderTable` has no `avif` row and `ServingTarget` serves 4096x4096, 64 frames; the AOT
  check count is pinned at 159 in four workflow lines (`AotWorkflowTests`).

## Design decisions

- **D1 Module.** The decoder stays in `Darkraise.Imaging.Codecs.Avif`, beside the encoder: `Av1/Bitstream/` gains the
  readers (`BitReader`, `ObuReader`, `SequenceHeaderReader`, `FrameHeaderReader`), `Av1/Entropy/RangeDecoder.cs`, a new
  `Av1/Decoding/` (`Av1Decoder`, `TileDecoder`, `ModeInfoReader`, `CoefficientReader`, `Dequantizer`, `Palette`,
  `IntraBlockCopy`, `Av1ItemDecoder`), `Av1/Filters/` gains `LoopRestoration`, `SuperResolution`, `FilmGrain`, and
  `Container/` gains `AvifReader` (`av1C`, `a1op`) and `AvifTrackReader`. The shared layer of D6 is `Codecs/Heif`
  (internal, `Darkraise.Imaging.Codecs.Heif`). Tests: `tests/Darkraise.Tests/Imaging/Codecs/Avif` and `.../Heif`, in the
  CI shards with `DARKRAISE_CONFORMANCE_GATES=commit`.
- **D2 Port origin (R6).** The AV1 decoder from libaom 3.14.1's decoder (`av1/decoder/decodeframe.c`, `decodemv.c`,
  `decodetxb.c`, `obu.c`, `aom_dsp/entdec.c`, `aom_dsp/grain_synthesis.c`, `av1/common/restoration.c`, `resize.c`,
  `quant_common.c`, `cfl.c`, `reconintra.c`, `av1_loopfilter.c`, `cdef.c`), the release the reused kernels came from, so
  shared code keeps one origin (dav1d is faster, but its C is shaped around its assembly). Container semantics,
  conversion and alpha from libavif 1.4.2 (`src/read.c`, `reformat.c`, `alpha.c`, `avif.c`). Both licences are in the
  notices; each phase extends their file lists and adds `PortedFileHeaderTests` rows for its ported files.
  `AvifPortOriginTests` lists every `.cs` file under `Codecs/Avif` and `Codecs/Heif`: each opens with the origin header
  or stands in its `Original` table with a one-line reason, so a new file without either fails the push run.
- **D3 What the AV1 decoder decodes.** Key frames and intra-only frames with every tool AV1 allows there: all
  partitions, 64x64 and 128x128 superblocks, every intra mode, chroma from luma, filter intra, palette, intra block
  copy, segmentation, delta q and delta loop filter, quantizer matrices, lossless, every transform, tiles and tile
  groups, deblocking with per-block levels, CDEF, loop restoration, superres, film grain; profiles 0-2 at 8, 10 and 12
  bits in 4:0:0, 4:2:0, 4:2:2 and 4:4:4. Eight reference slots hold intra frames, so hidden intra-only frames and
  `show_existing_frame` work. An inter frame, a large-scale tile list and an operating point with more than one spatial
  layer are `UnsupportedFormatException`. OBUs outside the operating point (`a1op`, else 0) are dropped. Malformed
  verdicts follow libaom; where dav1d differs the case is excluded with its reason. The reused `Deblock`, `Cdef`, intra
  edge and transform code is generalised in place (per-block levels from segmentation and delta loop filter, non-default
  deltas, 128x128 superblocks, the sequence's intra-edge flag, chroma sizes from decoded mode info); every phase that
  touches it runs the encoder's own tests in its check, so the encoder stays bit-exact.
- **D4 Film grain.** Applied by default after reconstruction, as libavif does. `DecodeRequest` gains `public bool
  ApplyFilmGrain { get; init; } = true;`, documented generally so JPEG XL's noise can use it. Grain is bit-exact; the
  generator stops if libaom and dav1d ever differ.
- **D5 Pixels to the sink.** 8-bit images go out as `Rgb8`, `Rgba8`, `Gray8` or `GrayAlpha8`; 10 and 12-bit images as
  the 16-bit formats, scaled to the full range as libavif's 16-bit RGB output does, with `BitsPerSample` 10 or 12;
  monochrome as gray; alpha straight (a premultiplied image is unpremultiplied as libavif does). RGB stays in the file's
  own colour space (decision 2 covers how CICP is reported). Orientation comes from `irot`/`imir` only; EXIF orientation
  is ignored, as libavif, browsers and the HEIF specification do (decision 4 covers our encoder, which writes
  orientation only in EXIF).
- **D6 The shared HEIF image layer** (session rulings 1-19 of 2026-12-16; the HEIC plan cites this and does not
  restate it). Its points are numbered C1-C14; `HeifLayerContractTests` holds one test per point, each with
  `[Trait("Contract", "C<n>")]`, and `HeifLayerContractGuardTests` fails when a point of the table
  `HeifLayerContract.Points` (C1-C14, one line each, copied from this list) has no test or a test names a point the
  table lacks. Tests drive synthetic items through a fake `IHeifCodedImageDecoder`.
  - C1 Types, all internal in `Codecs/Heif`:
    ```csharp
    static class HeifImageReader {
        static HeifImageDescription Read(IByteSource source, HeifDecodeBudget budget,
            IReadOnlySet<string> understoodProperties, CancellationToken ct); }
    sealed class HeifDecodeBudget(DecodeLimits limits) {                 // one per call (C14)
        DecodeLimits Limits { get; }
        T[] Allocate<T>(long count, string what); void Release<T>(T[] buffer); }
    sealed record HeifImageDescription(HeifMeta Meta, HeifImageNode Primary, HeifAuxiliaryItem? Alpha,
        IReadOnlyList<HeifAuxiliaryItem> Auxiliaries, HeifTransforms Transforms, CicpColour? Nclx, byte[]? IccProfile,
        byte[]? Exif, byte[]? Xmp, IReadOnlyList<DecodeWarning> Warnings);
    abstract record HeifImageNode(uint ItemId, SizeI Size);
    // HeifCodedNode(HeifItem Item, IReadOnlyList<HeifPropertyAssociation> Properties, byte[] Configuration),
    // HeifGridNode(HeifGrid Grid, IReadOnlyList<HeifImageNode> Tiles), HeifIdentityNode(HeifImageNode Source)
    sealed record HeifTransforms(RectI? CleanAperture, int Orientation);
    sealed record HeifAuxiliaryItem(uint ItemId, string Urn, byte[] Subtype, SizeI Size, HeifTransforms Transforms,
        uint BelongsTo, HeifImageNode Image, bool Premultiplied);
    interface IHeifCodedImageDecoder {
        YuvHeader ReadHeader(HeifItem item, ReadOnlyMemory<byte> data, ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties, HeifDecodeBudget budget, CancellationToken ct);
        YuvPlanes Decode(HeifItem item, ReadOnlyMemory<byte> data, ReadOnlyMemory<byte> configuration,
            IReadOnlyList<HeifPropertyAssociation> properties, HeifDecodeBudget budget, CancellationToken ct); }
    sealed record YuvHeader(int Width, int Height, YuvLayout Layout, int LumaDepth, int ChromaDepth,
        CicpColour? BitstreamColour, bool FullRange);                    // without decoding samples
    sealed record YuvPlanes(int Width, int Height, YuvLayout Layout, int LumaDepth, int ChromaDepth,
        ushort[] Y, ushort[]? U, ushort[]? V, CicpColour? BitstreamColour, bool FullRange);
    enum YuvLayout { Mono, Y420, Y422, Y444 }
    sealed class HeifImageComposer(HeifImageDescription description, IHeifCodedImageDecoder decoder,
            HeifDecodeBudget budget) {
        ImageInfo Identify(CancellationToken ct);                       // what Compose reports, without decoding
        ImageInfo Compose(DecodeRequest request, IPixelSink sink, CancellationToken ct);          // primary, alpha joined
        AuxiliaryInfo ComposeAuxiliary(HeifAuxiliaryItem item, IPixelSink graySink, CancellationToken ct);
        ComposedPlanes ComposePlanes(HeifImageNode node, RectI? region, CancellationToken ct); }
    sealed record AuxiliaryInfo(SizeI StoredSize, RectI? CleanAperture, SizeI DeliveredSize, int Depth,
        bool FullRange, int Orientation, PixelFormat Format);
    sealed record ComposedPlanes(YuvPlanes Planes, PointI Origin);       // Origin: the planes' top-left in the node
    static class YuvToRgb { static void Convert(YuvPlanes planes, YuvPlanes? alpha, bool premultiplied,
        CicpColour colourDescription, HeifTransforms transforms, RectI? region, IPixelSink sink, CancellationToken ct); }
    ```
  - C2 Decoder input: the layer reads each coded item's data and its configuration property's payload (`av1C`,
    `hvcC`) through the reader's budget and limits, and the decoder receives both with the item's property
    associations; `HeifItem`/`HeifMeta` keep the payload bytes of `av1C`, `hvcC` and `auxC`. No codec re-reads the
    source.
  - C3 Planes: `YuvPlanes` carries a depth per plane, any of the four layouts, and the bitstream's colour description,
    which may be absent (`BitstreamColour` null).
  - C4 Mixed depths: when luma and chroma depths differ, chroma is brought to the luma depth before the matrix, by a
    left shift when shallower and by `(c + (1 << (d - 1))) >> d` when deeper by `d` bits; conversion then proceeds at
    the luma depth as libavif's does. The generator computes these vectors by applying that formula and then libavif's
    reformat at equal depths, since libavif cannot take unequal ones.
  - C5 Auxiliary items: every one is listed with id, `auxC` URN, subtype bytes, `ispe`, its own transforms and the item
    it belongs to. Alpha is recognised by `urn:mpeg:mpegB:cicp:systems:auxiliary:alpha` and
    `urn:mpeg:hevc:2015:auxid:1`. When each colour tile has its own alpha and no alpha grid exists, the layer assembles
    an alpha grid in the colour grid's layout, as libavif does (`color_grid_alpha_nogrid.avif`).
  - C6 `ComposeAuxiliary` composes one auxiliary, coded or derived, alone: at its stored size, then cropped by its own
    `clap` (gray samples need no conversion, so the crop is direct), into a gray sink; samples unscaled and unrescaled
    (`Gray8` up to 8 bits, else `Gray16` holding the native values); `AuxiliaryInfo` reports stored and delivered size,
    depth, range and its own orientation, so a depth representation applies to the delivered samples. Only alpha is
    rescaled (C10). `ComposePlanes` returns the region's planes with their origin in the node, the region rounded
    outward to the chroma grid.
  - C7 Colour: the `colr` nclx box, else the bitstream's description, else matrix BT.601 with the bitstream's range
    flag, primaries and transfer reported unspecified, and warning `heif.colour-unspecified`.
  - C8 Derivation: `grid` and `iden` resolve recursively with a cycle check (`MalformedFileException`) and a depth cap
    of `MaxNestingDepth` (`ImageLimitExceededException`); tiles share size and layout, and MIAF's rule that they
    overhang the output by less than one tile bounds the work; a region decodes only the tiles it touches; `iovl` is
    `UnsupportedFormatException`; a grid naming one tile twice in `dimg` is `MalformedFileException` and a tile shared
    by two grids `UnsupportedFormatException`, as libavif rules them.
  - C9 Transforms: `clap` is applied after conversion, on the RGB image (libavif's `avif.h`: a crop of subsampled chroma
    needs the upsampled image); a `clap` that `avifCropRectFromCleanApertureBox` refuses is `MalformedFileException`;
    `irot`/`imir` are reported as `ImageInfo.Orientation`, never applied; transformative properties associated in an
    order other than MIAF's (`clap`, `irot`, `imir`) are `UnsupportedFormatException`, and so are transforms on a grid
    tile or an `iden` source; a region request is in the cropped image's coordinates.
  - C10 Alpha: alpha without transform properties of its own while its colour item has `clap`/`irot`/`imir` takes
    the colour item's transforms, as libavif does for files libavif up to 1.3.0 wrote; alpha with different transforms
    of its own, of a different size (HEIF 6.9.1 says resize; an accepted risk, decision 5) or of a different bit depth
    is `UnsupportedFormatException`; limited-range alpha is rescaled to full range as `avifImageLimitedToFullAlpha`
    does, after the planes reference comparisons use; a premultiplied image is unpremultiplied.
  - C11 Limits: `DecodeLimits` gains `MaxItems` (10,000, as `MetadataLimits.MaxItems`), `MaxAuxiliaryItems` (64) and
    `MaxItemBytes` (one item's data or one kept property payload, 268,435,456); all item data read in one call is
    capped by `MaxInputBytes`, overlapping extents counting each time they are read; the layer's `ContainerLimits` come
    from these and `MaxNestingDepth`, never from `MaxFrames`, which counts only frames shown to the caller (ruling 12,
    both codecs).
  - C12 Oracles: reference decoders are oracles for planes only, compared exactly; `YuvToRgb` is proven by the
    `yuv-to-rgb` vectors (libavif's reformat, and C4's formula); RGB(A) is checked through the conversion, never
    against a second library's RGB; transform cases' references are this rule applied to the reference's planes. A
    case where the reference library decodes otherwise than a point here rules is listed in `source.json` with the
    difference, and the test holds the ruling's verdict.
  - C13 Essential properties: an item with an `essential` property neither the layer nor its codec understands is
    `UnsupportedFormatException` (libheif's rule); `Read` takes the codec's set of understood property types. Transform
    properties not marked essential are accepted, as libheif accepts them, not refused as libavif's strict mode does.
  - C14 One budget per call: each decode call carries one `HeifDecodeBudget` through the layer and the codec; every
    plane, canvas, reference slot and auxiliary canvas is charged to it against `MaxDecompressedBytes` once per
    allocation, and released buffers of the same size (grid tiles, sequence frames) are reused rather than charged
    again. `Identify` reads headers only (`ReadHeader`), and gives the pixel format and resolved colour `Compose`
    will, by the same code. Serving's decoder row for a HEIF codec counts the canvases.
- **D7 Ownership of the shared layer** (settled by the session 2026-12-16; amended by the owner 2026-12-16: no early
  merge). Phases 1-3 build the layer on `feat/imaging-wave-a`. Phase 3 writes the branch commit that contains the layer
  into this plan's Log and into a Log line of `docs/dforge/plans/2026-12-16-portable-media-stack.md`; the HEIC
  precondition tests it with `git merge-base --is-ancestor`. After phase 3, any change to `Codecs/Heif`, `HeifMeta.cs`,
  `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`, `HeifLayerContractTests.cs` (with its guard and table) or
  the new `DecodeLimits` members, by either epic, is a commit of its own whose message starts `heif-layer:`, with
  `HeifLayerContractTests` and gates 1-3 and 12 run before it; no other commit edits those files. Defects phase 10
  finds go that way.
- **D8 Container cancellation (asked 11).** `HeifMeta`'s `iloc` and `ipma` loops and `ReadItemData`'s extent loop, and
  `IsoTrack`'s `stts`, `stsc` and `ctts` loops, check the reader's token every 4,096 entries (every extent), through a
  new `ContainerCheckpoints.Check(name, index, token)` with a thread-static test hook, as `CodecCheckpoints` has. Each
  test feeds a table of three strides and asserts the hook fired inside that loop at the expected indexes and that a
  token cancelled at the second firing stops the read there, so it fails without the change.
- **D9 AVIF items, grids, alpha, sequences.** `Av1ItemDecoder` implements `IHeifCodedImageDecoder` for `av01` items,
  reading `av1C` from the configuration bytes; grid tiles must also share `av1C`, as libavif requires. The source
  follows libavif 1.4.2's automatic choice (`src/read.c`): major brand `avis` with a track decodes the track, `avif` the
  primary item, and any other major brand the track when one exists, else the primary item. Frames come from the
  samples, alpha from the `auxl` track, delays from `stts`, the loop count from `edts`/`elst` as libavif reads it.
  `Sniff` declines a file whose major brand is HEIC's (`heic`, `heix`, `heim`, `heis`, `hevc`, `hevx`), so a file with
  both brands reaches the codec its major brand names; a primary item that is not `av01` is
  `UnsupportedFormatException`. `Identify` goes through `HeifImageComposer.Identify` (`av1C` and the sequence header, no
  decoding) and reports a track as an animation only when every sample is a sync sample (`IsoSample.IsSync`); otherwise
  decision 1 applies, and `Identify` and `DecodeFrames` always agree on the frame count. The codec gains `Decode |
  MultiFrameDecode`; `TargetSize` is ignored.
- **D10 Untrusted input (R2, gate 7).** Each cap is checked before the allocation it sizes: `ispe`, the sequence
  header's maximum frame size, each frame and superres width (`CheckImage`); grid output, C11's caps, shown frames
  (`MaxFrames`), `MaxInputBytes`, nesting. Each frame's planes, reference slots, mode-info grid and filter buffers are
  charged to the call's `HeifDecodeBudget` first (C14); byte buffers come from `CodecBuffers`, 16-bit planes from
  `AllocationHook.Allocate<ushort>` as `Av1Picture` does, both seen by the fuzz oracle. Work budget: an item or sample
  may hold at most eight frame headers (one temporal unit; eight is the number of reference slots, so an intra decoder
  has no use for more hidden frames); with `MaxFrames` on shown frames and `MaxItems` on tiles and auxiliaries, decode
  work is bounded by those caps times eight frames of `MaxPixels`. AV1's own bounds (4,096 tiles, OBU and tile sizes
  within the bytes left, 32 operating points) are checked as read; offsets are `long`. Failures:
  `MalformedFileException`, `UnsupportedFormatException`, `ImageLimitExceededException`, nothing else. Cancellation
  (`AvifCheckpoints`): per superblock row in each tile and in each loop filter, CDEF, restoration and superres pass, per
  32-row film-grain band, per converted band, per grid tile, per frame.
- **D11 SIMD (R58).** New kernels where decode time goes beyond the reused ones: Wiener and self-guided filters, film
  grain blending, YUV-to-RGB rows. Each has a scalar path and portable `Vector128`/`Vector256` paths (the 128-bit path
  is AdvSimd on Arm) and a `simd <Type>.<Method>` check in `SimdChecks.Avif.cs` or `SimdChecks.Heif.cs`.
- **D12 Fidelity (R5) as vectors.** Four directories with `source.json` and `cases.json` (no `manifest.json`, as
  `fonts`): references are hashes, never images, so the commit set holds only the coded files.
  - `avif-decode` (gate `commit`, LFS, under 25 MB): libavif 1.4.2's `tests/data` AVIF files and the AOMedia `av1-avif`
    `testFiles` at a pinned commit, each placed by its licence (D13), and generated cases: each tool forced at 8, 10 and
    12 bits and each layout, alpha (full and limited range, premultiplied), grids (with alpha, overhang, `iden`),
    `clap`/`irot`/`imir` (a wrong order, transforms on a tile, alpha with other transforms), libavif's
    `sofa_grid1x5_420_reversed_dimg_order.avif`, `color_grid_alpha_nogrid.avif`, `abc_color_irot_alpha_NOirot.avif`,
    `clap_irot_imir_non_essential.avif`, `clop_irot_imor.avif`, generated `grid-repeated-dimg`, `grid-shared-tile` and
    `alpha-depth-mismatch`, major brands `avis`, `avif` and `mif1` each with a track, all-intra sequences with alpha and
    loops, an inter sequence, malformed and unsupported files. Palette and intra block copy come from a second libaom
    3.14.1 build without the screen-content edit (`avif_tools.json` build key `libaom-screen`, driven by a new
    `tools/conformance/avif_decode_encode.c`), so the `avif-encode` corpus's pinned build is unchanged.
  - `av1-streams` (gate `commit`, LFS): the libaom 3.14.1 test vectors' small 8 and 10-bit streams with the per-frame
    MD5s of their `.md5` files (the generator confirms that layout before using it), up to each stream's first inter
    frame; and composed streams in which `av1_headers.py --compose` turns key-frame OBUs into hidden intra-only frames
    refreshing slots, `show_existing_frame` of them, a key frame after hidden frames, a sample over the eight-frame
    cap, non-default loop filter deltas and segment features that change no parsing (`ALT_Q`, `ALT_LF`; segment skip
    is left to Argon, since no intra encoder writes it and a header rewrite cannot add it); and, as rows of their own,
    the OBU payloads of every `avif-decode` item and sample (`cases/items/`), so phases 7-9 meet superres, 12 bits,
    4:2:2, 4:4:4 and every forced tool before the codec exists.
  - `avif-decode-full` and `av1-streams-full` (gate `nightly`, `generated`): larger files, every test vector, and
    Argon's profile 0-2 streams if their licence permits use in tests.
  - Each reference holds, per item or frame, the plane MD5s (alpha before rescaling) with grain on and off from dav1d,
    cross-checked against libaom's decoder (any difference stops the generator); for each grid and `iden`, the MD5s of
    its assembled planes from libavif before alpha rescaling (ruling 14), so tile order and overhang have an oracle of
    their own; the container facts libavif parses (grid, alpha, crop, orientation, CICP, frame count, delays, loop
    count); the expected exception for a refusal; and each tool's use count. Block counts (palette, intra block copy,
    chroma from luma, filter intra, delta q and loop filter, each transform type including skipped blocks, each
    restoration type) come from libaom's inspection API in a third build of the same release (`avif_tools.json` key
    `libaom-inspect`: `CONFIG_INSPECTION=1`, examples on, and a pinned edit to `av1/decoder/inspection.c` adding filter
    intra, delta loop filter, restoration type, quantizer-matrix level and every block's transform type), whose
    `examples/inspect.c` reads IVF files the generator writes from the payloads; frame-level features (segment
    features, quantizer matrices, superres, restoration enables, filter deltas) come from `av1_headers.py`.
    `generate.py --materialize` learns `cases.json` directories.
  - Theories: `Av1StreamConformanceTests` (planes per frame), `AvifConformanceTests` (planes and facts through
    `AvifCodec`, and the sink's RGBA equal to `YuvToRgb` over those planes, so wiring between planes and sink is held),
    `AvifRoundTripDecodeTests` (each `avif-encode` case decodes to the encoder's reconstruction), `AvifCorpusFloorTests`
    (each case class listed here has a case, and each tool a commit-gate case whose use count is above zero), and the
    `yuv-to-rgb` vector tests (exact; a vector that needs one step, from libavif's floating point, is listed with its
    reason).
- **D13 Corpus licences.** `source.json` names each file's licence; a file is committed only if its licence allows
  redistribution and commercial use, so a non-commercial, missing or unknown licence (the three libavif files above
  included) goes to a `generated` directory or is left out with its reason. `AvifCorpusLicenceTests` fails on a
  committed file without a licence entry, on a licence outside the allowlist in `source.json`, and on a licence
  `THIRD-PARTY-NOTICES.md`'s "AVIF conformance corpus" section does not name.
- **D14 Fuzz (R3).** `fuzz.avif-decode` (through `AvifCodec.DecodeFrames`; limits `MaxPixels` 1,048,576, `MaxFrames`
  4, `MaxItems` 64, `MaxItemBytes` 1 MiB, `MaxInputBytes` 1 MiB, `MaxDecompressedBytes` 64 MiB) and `fuzz.av1-frame` (a
  sequence header and frame OBUs straight into `Av1Decoder`, the target rewriting each OBU size to its real length so a
  mutation reaches the frame decoder). Each store follows the fuzz README (`seeds/fuzz-worst.<ext>` with its peak-input
  test, small corpus cases as seeds, a starting `corpus/`), and `ci.yml` gets a seed line and an LFS include line per
  target. `ServingTarget` serves an AVIF source under the same limits, so its runs stay inside the deadline.
- **D15 Documentation and NativeAOT (R7, R58).** XML docs on every public member; the `avif` section of
  `src/Darkraise/Imaging/README.md` gains decoding, held by a new `ReadmeAvifDecodeTests` (not
  `CodecDocumentationTests`, which other lanes edit). `AvifChecks` gains decode checks over embedded files of a few KB;
  `HeifChecks` covers `Codecs/Heif`; the four pinned counts rise in each phase that adds checks.
- **Serving.** AVIF becomes a source: phase 10 adds an `avif` variant to `MemoryProbeTests`' `Variants` (encoded by
  `AvifCodec`, 1024x768 RGB, speed 9), measures its `serving-memory.json` row with that probe, copies it into
  `ServingDecoderTable`, and drops AVIF from the tests that expect it unsupported.
- **Shared with the other lanes:** phase 3 carries every shared public change (`DecodeLimits.cs`,
  `DecodeRequest.cs`, `CicpColour.cs`, `ImageInfo.cs`), voiding the codec targets' campaigns once; D7's files follow D7;
  `KnownSignatures.cs` is untouched; `CodecRegistry.cs` changes one doc line; `ci.yml` lines go before `png-decode`'s;
  pinned AOT counts take `CheckRegistry.All.Count` after any merge; notices change inside the libaom and libavif
  sections plus a corpus section after libavif; registers and tables take entries in path order; CLAUDE.md last.
- **Out of scope:** inter frames (R60); layered AVIF (`a1lx`, `lsel` other than the default); large-scale tile; gain
  maps; `sato`; `iovl`; depth decoding (the HEIC lane's); `clli`/`mdcv`; colour management; multithreading; scaled
  decode; encoder changes other than decision 4.
- **Rules:** CLAUDE.md, R2's failure types, `docs/dforge/gates.md`, the conformance and fuzz READMEs,
  `tests/Darkraise.AotTests/README.md`, the session rulings of 2026-12-16 on the shared layer.

## Decisions for the owner

1. **Inter-coded sequences.** Most animated AVIF files code every frame after the first as an inter frame, which R24's
   "intra frames" does not cover. Recommended: intra only now; such a file is reported and decoded as a still (its
   primary item, else the track's first sample) with warning `avif.inter-sequence`, so `Identify` and `DecodeFrames`
   agree and Serving falls back to a still; R60 adds inter prediction to this decoder in M11. Building it here would
   add about half again to the epic.
2. **How CICP colour is reported.** Recommended: a public `CicpColour(Primaries, Transfer, Matrix, FullRange)` and
   `ImageInfo.Cicp`, reported and never applied, added in phase 2 and reused by the HEIC and JPEG XL lanes; otherwise
   `CicpColour` stays internal and a file without ICC whose nclx is not sRGB gets warning `avif.colour-unmanaged`.
3. **Benchmark row.** R4 names dav1d, but it is not asked. Recommended: one row, `avif.decode` against libavif with
   dav1d on one thread, measured and not gated (M13 judges R4), as asked item 13 in phase 11, to learn whether more
   SIMD is needed before R60; expect a miss against dav1d's assembly.
4. **Our encoder's orientation** (new, from the panel). `AvifPushSession` stamps orientation into EXIF only, while
   libavif writes `irot`/`imir` from it; under D5 our own rotated files lose their orientation on decode. Recommended:
   fix the encoder in phase 10 to write `irot`/`imir` as libavif's `src/exif.c` does (the `avif-encode` file hashes
   change, the reconstructions do not), because every AVIF reader ignores EXIF orientation.
5. **Accepted risks** (from the final panel round, which was not judged). Recommended: accept each.
   - Alpha of a different size from its colour item is refused, where HEIF 6.9.1 says to resize it (libheif does); no
     file in the corpora needs it, and resizing would put a resampler inside the shared layer.
   - `clap`, `irot` or `imir` on a grid tile or an `iden` source is refused, stricter than libavif and libheif; such
     cases are listed in `source.json` with the difference (C12).
   - A file whose major brand is neither codec's (`mif1`) but whose primary item is `hvc1` while `avif` is among its
     brands reaches `AvifCodec` and fails with `UnsupportedFormatException` instead of decoding through HEIC.
   - Segment skip has no commit-gate case (only Argon, nightly, if its licence allows), and the libaom vectors'
     per-frame `.md5` layout and Argon's licence are confirmed only in phase 1.

## Phases

Checks run with the commit corpora fetched from LFS and `<f>` = `DARKRAISE_CONFORMANCE_GATES=commit tools/test.sh
--project core`, so a pointer file fails instead of skipping. Theories gain rows by feature tag as tools land.

### Phase 1: Corpus and references (done)
Delivers: asked 7, 8 and the evidence for 1-4 · Changes: `tools/conformance/avif_build.py` (three libaom builds),
`tools/conformance/avif_decode_generate.py`,
`tools/conformance/av1_headers.py`, `tools/conformance/avif_decode_encode.c`, `tools/conformance/avif_reference.c`
(decode mode with plane MD5s), `tools/conformance/avif_tools.json`, `tools/conformance/generate.py`, a test under
`tools/tests/`, the four corpus directories, `register.json`, `tolerances.json`, the conformance README,
`THIRD-PARTY-NOTICES.md`, `AvifCorpusFloorTests.cs`, `AvifCorpusLicenceTests.cs`
- May split at a handoff: 1a the builds, the encode driver, the decode mode and `av1_headers.py` with its tool test;
  1b the corpora, licences, `--materialize` and the two test classes.
- Check: `<f> "FullyQualifiedName~Codecs.Avif.AvifCorpus"` and the new tool test.

### Phase 2: Container changes, shared public members, colour conversion (done)
Delivers: asked 5, 10, 11, 12 · Changes: `IO/Containers/HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, a new
`IO/Containers/ContainerCheckpoints.cs`, `tests/Darkraise.Core.Tests/IO/Containers/HeifMetaTests.cs`,
`IsoTrackTests.cs`, `Codecs/DecodeLimits.cs`, `Codecs/DecodeRequest.cs`, `Codecs/CicpColour.cs` (and `ImageInfo.cs` with
decision 2), `Codecs/Heif/YuvPlanes.cs`, `YuvToRgb.cs`, `YuvToRgb.Vector.cs`, `tools/conformance/av1_vectors.c`
(`yuv-to-rgb`), `tests/assets/verification/av1-vectors/`, `SimdChecks.Heif.cs`, the pinned counts, tests
- The `av1C`, `hvcC` and `auxC` payload bytes kept under `MaxItemBytes`, item-data reads capped by `MaxInputBytes`,
  D8's checks, `MaxItems`, `MaxAuxiliaryItems`, `MaxItemBytes`, `ApplyFilmGrain`, the conversion at every matrix,
  range, layout and depth pair (C4's formula for unequal depths) with alpha.
- Check: `<f> "FullyQualifiedName~IO.Containers.HeifMeta|FullyQualifiedName~IO.Containers.IsoTrack|FullyQualifiedName~Codecs.Heif.YuvToRgb|FullyQualifiedName~Aot"`

### Phase 3: The shared layer and its contract (done)
Delivers: asked 2, 3, 12 · Changes: `Codecs/Heif/` (reader, description, nodes, auxiliary items, composer),
`HeifLayerContractTests.cs`, `HeifLayerContract.cs` (the C1-C14 table), `HeifLayerContractGuardTests.cs`,
`HeifReaderCorpusTests.cs` (descriptions against `avif-decode`'s container facts),
`tests/Darkraise.AotTests/Modules/HeifChecks.cs`, the pinned counts, this plan's Log,
`docs/dforge/plans/2026-12-16-portable-media-stack.md` (Log line)
- Then the session writes the branch commit that holds the layer into both Logs (D7).
- Check: `<f> "FullyQualifiedName~Codecs.Heif|FullyQualifiedName~Aot"`

### Phase 4: OBUs, headers and the symbol decoder (done)
Delivers: asked 1 · Changes: `Av1/Bitstream/` readers, `Av1/Entropy/RangeDecoder.cs`, tests (a test-only IVF reader)
- Check: `<f> "FullyQualifiedName~Codecs.Avif.Av1Header|FullyQualifiedName~Codecs.Avif.RangeDecoder"` — every case's
  headers equal `av1_headers.py`'s record; every `entenc` vector decodes back to its symbols.

### Phase 5: Partition and mode info (done)
Delivers: asked 1 · Changes: `Av1/Decoding/` (`TileDecoder`, `ModeInfoReader`, `CoefficientReader`), tests
- Partitions, intra modes, chroma from luma, filter intra, transform sizes, the reading of segmentation and delta q
  and loop filter (checked against streams in phase 7, since the encoder writes neither), and the coefficient symbols,
  which share each block's symbol stream with the mode info.
- Check: `<f> "FullyQualifiedName~Codecs.Avif.ModeInfoRoundTrip"` — mode info and coefficient levels read from the
  encoder's files equal what `ModeInfoWriter` and `CoefficientWriter` wrote, across the encoder's settings matrix.

### Phase 6: Coefficients and reconstruction (done)
Delivers: asked 1 · Changes: `Av1/Decoding/` (`Dequantizer`, `Av1Decoder`), tests
- The encoder's subset decodes end to end with `Deblock` and `Cdef` as they are; quantizer matrices, lossless.
- Check: `<f> "FullyQualifiedName~Codecs.Avif.AvifRoundTripDecode|FullyQualifiedName~Codecs.Avif.Av1StreamConformance"`

### Phase 7: Filters generalised, restoration, superres (done)
Delivers: asked 1, 10 · Changes: `Av1/Filters/Deblock.cs`, `Cdef.cs`, `Av1/Intra/IntraEdge.cs`,
`Av1/Bitstream/Av1SequenceHeader.cs`, `Av1/Filters/LoopRestoration.cs`, `SuperResolution.cs`,
`Av1/Simd/RestorationSimd.cs`, `SimdChecks.Avif.cs`, the pinned counts, tests
- D3's generalisation (per-block levels, segmentation features, delta q and loop filter, deltas, 128x128 superblocks,
  the intra-edge flag), Wiener and self-guided restoration, superres.
- Check: `<f> "FullyQualifiedName~Codecs.Avif.Av1StreamConformance|FullyQualifiedName~Codecs.Avif.Deblock|FullyQualifiedName~Codecs.Avif.Cdef|FullyQualifiedName~Codecs.Avif.IntraPredictor|FullyQualifiedName~Codecs.Avif.AvifSimd|FullyQualifiedName~AvifEncodeConformance"`
  — the stream rows of these tools pass and the encoder's tests and corpus stay green.

### Phase 8: Screen content, layouts, frame structure (done)
Delivers: asked 1, 5 · Changes: `Av1/Decoding/` (`Palette`, `IntraBlockCopy`, slots), tests
- Palette, intra block copy, 4:2:2, 4:4:4, 4:0:0, 12 bits, tiles and tile groups, hidden intra-only frames,
  `show_existing_frame`, the eight-frame cap, D3's refusals.
- Check: `<f> "FullyQualifiedName~Codecs.Avif.Av1StreamConformance|FullyQualifiedName~Codecs.Avif.AvifRoundTripDecode"`
  — every grain-free stream row passes.

### Phase 9: Film grain (done)
Delivers: asked 1, 10 · Changes: `Av1/Filters/FilmGrain.cs`, `Av1/Simd/FilmGrainSimd.cs`, `SimdChecks.Avif.cs`, the
pinned counts, tests
- Check: `<f> "FullyQualifiedName~Codecs.Avif.Av1StreamConformance|FullyQualifiedName~Codecs.Avif.FilmGrain"` — grain
  rows match with grain on, and the pre-grain planes with it off.

### Phase 10: The AVIF codec (done)
Delivers: asked 1-4 · Changes: `Container/AvifReader.cs`, `AvifTrackReader.cs`, `Av1/Decoding/Av1ItemDecoder.cs`,
`AvifCodec.cs`, `AvifCheckpoints.cs`, `CodecRegistry.cs`, `AvifCodecTests.cs`, `CodecRegistryOperationTests.cs`,
`ServeRobustnessTests.cs`, `serving-pipeline.acceptance.cs` (A18 keeps TIFF; A32 becomes encode and decode),
`ServingDecoderTable.cs`, `tests/assets/verification/serving-memory.json`,
`tests/Darkraise.Tests/Imaging/Serving/MemoryProbeTests.cs` (the `avif` variant); with decision 4, `AvifPushSession.cs`,
`Container/AvifStillWriter.cs`, `AvifSequenceWriter.cs` and the `avif-encode` references
- Check: `<f> "FullyQualifiedName~Codecs.Avif|FullyQualifiedName~ServeRobustness|FullyQualifiedName~ServeBudget|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~ServingPipelineAcceptance"`
  (the last alternative contains "acceptance", so `tools/test.sh` runs the acceptance process and A18 and A32 with
  it); the `avif` probe row is measured once by hand under the memory cap, `MemoryProbeTests` running in the push
  run's `serving-memory` job.

### Phase 11: Untrusted input, fuzz, notices, documentation (done)
Delivers: asked 5, 6, 8, 9, 10 (13 with decision 3) · Changes: `tests/Darkraise.Imaging.Testing/Fuzzing/`
(`AvifDecodeTarget.cs`, `Av1FrameTarget.cs`, `FuzzTargets.cs`, `ServingTarget.cs`), `tests/assets/verification/fuzz/
avif-decode/`, `fuzz/av1-frame/`, `register.json`, `ci.yml`, tests (`AvifMalformedTests`, `AvifLimitsTests`,
`AvifCancellationTests`, `AvifThreadingTests`, peak-input tests, `ReadmeAvifDecodeTests`, `AvifPortOriginTests`),
`PortedFileHeaderTests.cs`, `THIRD-PARTY-NOTICES.md`, `Imaging/README.md`, `AvifChecks.cs`, CLAUDE.md; with decision 3,
`tests/Darkraise.Benchmarks/Rows/AvifRows.cs`, `rows.json`, `tools/benchmarks/avif_bench.c`
- Check: `<f> "FullyQualifiedName~Codecs.Avif|FullyQualifiedName~Fuzz|FullyQualifiedName~PortedFileHeader" -c Release`

## Sessions

One phase per session, sessions 1 to 11 in phase order; the run does not push (the owner pushes the wave branch for
CI) · Session 12: Verify — each ends with a handoff note (dforge:handoff). Phases 1, 7 and 8
may each take two sessions, split at the handoff.

## Acceptance

- A1 (asked 1): every `av1-streams` frame and `avif-decode` item's planes equal dav1d's at 8, 10 and 12 bits in every
  layout, grain on and, with `ApplyFilmGrain = false`, off; hidden and `show_existing_frame` streams included; the floor
  sees every D3 tool used by blocks of a commit-gate case; each `avif-encode` case decodes to the encoder's
  reconstruction — `Av1StreamConformanceTests`, `AvifConformanceTests`, `AvifCorpusFloorTests`,
  `AvifRoundTripDecodeTests`
- A2 (asked 2): the alpha cases' planes equal dav1d's before rescaling, and the RGBA equals `YuvToRgb` over them with
  rescaling and unpremultiplication — `AvifConformanceTests`, `HeifLayerContractTests`
- A3 (asked 3): each grid's and `iden`'s assembled planes equal libavif's (the reversed-`dimg` file included), with
  their facts; a region decode reads only the tiles it touches —
  `AvifConformanceTests`, `AvifGridTests`
- A4 (asked 4): each sequence gives libavif's frame count, delays and loop count, `Identify` and `DecodeFrames` agree,
  and the inter sequence behaves as decision 1 rules — `AvifConformanceTests`, `AvifSequenceDecodeTests`
- A5 (asked 5): every malformed case fails with its expected type; each cap of D10 refuses an input one past it before
  the buffer is requested; the eight-frame cap holds; a cancelled token stops the decode at each `AvifCheckpoints`
  site; eight threads give the single-thread result — `AvifMalformedTests`, `AvifLimitsTests`,
  `AvifCancellationTests`, `AvifThreadingTests`; gate 7
- A6 (asked 6): both targets have committed seeds, their replay rows and peak-input tests pass, and each 61-minute
  campaign is clean with its ledger line committed — gates 5 and 4
- A7 (asked 7): `AvifCorpusFloorTests` and the `yuv-to-rgb` vector tests pass; the commit rows pass on every push, the
  full sets in the nightly corpus leg — gates 5 and 6
- A8 (asked 8): `PortedFileHeaderTests`, `AvifPortOriginTests` and `AvifCorpusLicenceTests` pass, and the Verify
  reviewer compares ten ported files, chosen across phases, with their libaom or libavif origin — gate 5, review
- A9 (asked 9): `ReadmeAvifDecodeTests` holds the sample and the build has no CS1591 — gates 5 and 8
- A10 (asked 10): the AOT app passes the `Imaging/Codecs/Avif` and `Imaging/Codecs/Heif` checks at every width on
  linux-x64 (push run) and on four platforms at the M8 close; `SimdGuardTests` and `ModuleGuardTests` pass — gates 5, 10
- A11 (asked 11): each of the six loops fires `ContainerCheckpoints` at its stride and stops at a cancelled token there
  — `HeifMetaTests`, `IsoTrackTests`; gate 7
- A12 (asked 12): on the wave branch after phase 3, `HeifLayerContractTests` passes with one test per point C1-C14
  of D6 and `HeifLayerContractGuardTests` passes, so no point lacks a test — `<f> "FullyQualifiedName~HeifLayerContract"`
- A13 (Serving): `MemoryProbeTests.Decode_peaks_fit_the_share` passes for the `avif` variant in the `serving-memory`
  job, and `ServeBudgetTests.Decoder_table_matches_measurements` holds `ServingDecoderTable`'s `avif` row to it — gate 5
- A14 (decision 3, if approved): `avif.decode` runs in a `bench=true` dispatch and its result is kept in
  `tests/Darkraise.Benchmarks/results.jsonl` — demo

## Gates

- Branch contains master, no new project, conformance pending, ratchet held (gates 1, 2, 3, 12) — 1 s each
- Push run green (gate 5, with 15 and 16 on CI): `tools/ci-wait.sh --event push` — 900 s
- Scene budgets (gate 13, because `ci.yml` and files under `src/Darkraise/IO` change): `python3
  tools/gates/scene_budgets.py` — 720 s
- Untrusted input and documentation (gates 7, 8): judged by a `dforge:judge-opus` reviewer that did not build the epic
  — no command; the same reviewer does A8's comparison
- Fuzz floor (gate 4): 61-minute nightly campaigns, taken with `tools/fuzz/run.py take` and committed, then `python3
  tools/gates/fuzz_floor.py` — 4,500 s. Phases 2-3 void `avif-encode`, `bmp-decode`, `gif-decode`, `ico-decode`,
  `jpeg-decode`, `png-decode`, `pnm-decode`, `qoi-decode`, `tga-decode`, `webp-decode`, `icc-profile`, `riff`,
  `tiff-ifd`, `isobmff`, `metadata-read`, `metadata-rewrite`, `xmp`, `jxl-header` and `serving`; the epic merge voids
  `avif-encode` and `serving` again and adds `avif-decode` and `av1-frame`.
- Full corpus and sweep green (gates 6, 14): a `nightly.yml` run dispatched on the branch at its head — 5,400 s; gate
  14's check 5 s
- NativeAOT: a local `darkraise-aot` publish run with `--module Imaging/Codecs/Avif --module Imaging/Codecs/Heif` in
  Verify — 900 s; the four-platform matrix (gate 10) at the M8 close
- A `heif-layer:` commit after phase 3 (D7) runs gates 1-3 and 12 and `HeifLayerContractTests` before it is made.
- On CI: the core suite (gate 15) and the tool tests (gate 16) run only in the push run
- Review: one Opus review in Verify; Fable once at the M8 close (rescope 2026-12-14)
- Known: none. `master` takes no push runs since the push run moved to `feat/**`; the newest push run whose commit is
  in `master` (49708504339, `feat/font-parsing` at `2d939436`, 2026-12-16) is green (read 2026-12-16)

## Log

- 2026-12-16, panel: 22 findings confirmed (F2 in part) and fixed; the shared-layer rulings made D6 the HEIF contract
  (phases 2-3); phases re-cut to 11; owner decision 4 added.
- 2026-12-16, round 2 (A30-A41, confirmed and fixed): D6 as numbered points with a guard, rulings 10-16, grid oracles,
  use counts, the early merge's commit in both Logs, acceptance in phase 10's check, the `avif` probe and A13.
- 2026-12-16, final round (ten findings applied, not judged): rulings 17-19 as C10, C13 and C14; libavif's grid and
  alpha cases ruled as commit cases; `Sniff` declines HEIC's brands; `AuxiliaryInfo`, `ComposedPlanes`, `YuvHeader` and
  the identify path; coefficient symbols in phase 5; item payloads as `av1-streams` rows; inspection edit for use
  counts; phase 1 may split; decision 5 lists accepted risks.
- 2026-12-16 · phase 1 · Split at the handoff: 1a (builds, encode driver, decode modes, `av1_headers.py` and its tool
  test) built; 1b (corpora, licences, `--materialize`, the two test classes) next.
- 2026-12-16 · phase 1 · Plane MD5s come from dav1d and libaom run directly on each AV1 payload (`avif_reference
  planes`, IVF or one temporal unit), so items, samples and composed streams share one oracle; container facts and
  assembled planes from libavif (`avif_reference facts`), whose limited-to-full alpha rescale a pinned edit skips when
  `DARKRAISE_AVIF_KEEP_ALPHA_RANGE` is set (ruling 14). libavif's API does not expose grid layout, so 1b's generator
  reads `grid` from the container itself.
- 2026-12-16 · phase 1 · A header rewrite cannot add `segment_id` symbols to the tiles, so `--compose` changes segment
  features only on frames already segmented (libaom `aq-mode=1` in a sequence uses all eight segments) and refuses a
  change of `LastActiveSegId`, `SegIdPreSkip` or a segment's losslessness; every rewritten header is read back and a
  requested value that did not land (a reduced still-picture header has no hidden frames) is refused. Compose sources
  are all-intra sequences, since libavif writes stills with a reduced still-picture header.
- 2026-12-16 · phase 1 · Tool counts: the pinned `inspection.h`/`.c` edit counts per block in the decoder (an index list
  in `avif_tools.json`) and `inspect.c` prints them as each frame's 40-entry `tools` array, rather than rebuilding
  blocks from inspect's per-4x4 layers. `avif_reference` compiles libaom's public-domain `common/md5_utils.c`.
- 2026-12-16 · phase 1 · The new pins leave the encode corpus's references alone: the rebuilt `libaom.a` and
  `libdav1d.a` are byte-identical to the previous build's, and `libavif.a` differs only by the environment-gated edit.
- 2026-12-16 · phase 1 · Decision 5's open checks settled: the libaom vectors' `.md5` lines are whole-frame MD5s (Y, U,
  V; two bytes little-endian above 8 bits) and equal `avif_reference planes`' `frame` in both decoders (allintra,
  intra block copy, film grain, 10-bit); a 4:0:0 frame hashes Y plus two mid-grey 4:2:0 chroma planes, printed as
  `frame_aom_md5`. Argon Streams AV1 v2.1.1 (7 GB zip) has a copyright notice and no licence anywhere (AOM page,
  GitLab README, no licence file), so it stays out of `av1-streams-full` with that reason.
- 2026-12-16 · phase 1 · Owner choice 1 (libaom vectors nightly, not commit): D12 puts the libaom test vectors' small
  streams in the commit set, but no licence is stated for libaom's test data (bucket, README, test-data.sha1), and D13
  with the `webp-suite` precedent keeps unlicensed test data out of the repository — because D13 is the stricter,
  approved rule; not committing them anyway; affects asked 7 (A1's stream rows at commit gate come from generated and
  composed streams and the item payloads; the vectors run in the nightly), phase 1.
- 2026-12-16 · phase 1 · Tool forcing found by probing libaom-inspect counts: intra block copy needs a 512x512 repeated
  noise tile (AV1 copies only from 256 px back or rows above); delta q and delta loop filter come from `tune=iq` (with
  `delta-lf-mode=1`), not `deltaq-mode`; 15 of the 16 transform types appear at speed 0 with `tune=iq` on that content
  (FLIPADST_FLIPADST not yet seen). Superres needs libaom's `rc_superres_mode`, which no option reaches:
  `avif_decode_encode --superres D` and a gated libavif edit (`DARKRAISE_AOM_SUPERRES`); the rebuilt `libaom.a` and
  `libdav1d.a` stay byte-identical.
- 2026-12-16 · phase 1 · Generator run to completion: `--corpus all` writes the four corpora in about 6 minutes
  (`avif-decode` 234 cases, `av1-streams` 419, `avif-decode-full` 87, `av1-streams-full` 240; commit set 18.6 MB of
  case files), and two runs are byte-identical once `avif_decode_encode` fixes libavif's `creationTime` and
  `modificationTime` (libavif stamps the current time into `mvhd`, `tkhd` and `mdhd` otherwise). Every D3 tool has
  commit-gate uses, FLIPADST_FLIPADST included (8 blocks).
- 2026-12-16 · phase 1 · Rulings fixed while running it: C9's `clap` check is a port of libavif's
  `avifCropRectFromCleanApertureBox` with its int32 fraction arithmetic (the first `CLAP` constant put the crop edge
  on a half pixel, so it became 160x121 with the -1/2 offset); an `iloc` extent past its data is malformed; the
  generator's own `irot` rewrites mark it essential, as MIAF requires; `av1_headers.avif_payloads` reads only tracks
  with an `av01` sample entry (libavif's `colors-animated-8bpc-audio.avif` has an audio track).
  `compose-key-after-hidden` ends with a fourth key frame, not a `show_existing_frame` of slot 0: a shown key frame
  has `showable_frame` 0, so that stream was not valid AV1.
- 2026-12-16 · phase 1 · D3's exclusion applied: libavif's fuzz file `poc_b_506387278.avif` is the only external file
  dav1d and libaom decode differently (dav1d one frame, libaom "Corrupt frame"), so it sits in `avif-decode`'s
  `source.json` `excluded` with both results; a generated case still stops the generator on any difference. libaom's
  `svc-L2T1` and `svc-L2T2` vectors hold an inter frame in their first unit (spatial layer 1 predicts from layer 0):
  `av1-streams-full` keeps that unit as an `UnsupportedFormatException` row.
- 2026-12-16 · phase 1 · The four corpora register as values corpora in `generate.py` (the two nightly ones with
  `materialize`, which the nightly corpus job runs for every `generated` asset), each register row's
  `passCriteriaRef` is the exact `conformance/avif-decode` tolerance row, and the notices name the photographers of the
  Xiph files (from Wikimedia Commons, read 2026-12-16) and Cosmos Laundromat's Blender Foundation credit.
- 2026-12-16 · phase 2 · `ContainerLimits` gains `MaxItemBytes` and `MaxInputBytes` (unlimited by default): `HeifMeta`
  weighs each kept payload and each item's data against the first and all item data one `HeifMeta` reads against the
  second, so phase 3's layer only fills them from `DecodeLimits`. The kept payloads are `HeifOtherProperty.Payload`
  (`av1C`, `hvcC`) and `HeifAuxC.Subtype` rather than a new property type, so the metadata reader keeps its types.
- 2026-12-16 · phase 2 · `ContainerCheckpoints` runs its hook before the token check (`CodecCheckpoints` checks first),
  so a test that cancels at the second firing sees the read stop at that firing.
- 2026-12-16 · phase 2 · `HeifTransforms` lands here, since `YuvToRgb.Convert` takes it; `Convert` also takes the ICC
  profile, which C1's signature omits and the sink's header needs, and `YuvToRgb.OutputFormat` gives Identify the
  format Convert delivers (C14). Band cancellation is `CodecCheckpoints.HeifConvertBand` (16 rows), because the
  converter is shared and `AvifCheckpoints` is phase 10's.
- 2026-12-16 · phase 2 · The conversion keeps libavif's two routines: the fast one (4:4:4 YUV coefficients, 8-bit
  full-range identity copied) unmultiplies a premultiplied image in integers after quantising, the slow one in floats
  before; the `yuv-to-rgb` vectors (212 cases, 14 of them libavif refusals) are exact only with both, so no vector
  needed a step. Limited-range alpha is widened inside the converter from the alpha planes' range flag.
- 2026-12-16 · phase 2 · YCgCo-Re and YCgCo-Ro (matrices 16, 17) are `UnsupportedFormatException`: libavif converts
  them only to RGB 2 or 1 bits shallower than the samples, never D5's output depths, and refuses them there as well
  (refusal rows).
- 2026-12-16 · phase 2 · C4's rounded shift of the largest deeper chroma sample passes the luma maximum (10-bit 1023 to
  8-bit 256): it is clamped to the luma maximum, as libavif clamps such samples of a 16-bit plane; the generator clamps
  8-bit planes alike instead of wrapping them.
- 2026-12-16 · phase 2 · D11's YUV-to-RGB kernel is the matrix, clamp and quantise step (`YuvToRgb.MatrixRow`, scalar,
  128 and 256-bit); chroma upsampling and the slow routine stay scalar. Its check covers the new module folder
  `Imaging/Codecs/Heif`, so the pinned AOT count goes from 159 to 160.
- 2026-12-16 · phase 3 · `HeifImageComposer` takes the codec's format id as its first constructor argument, because
  `ImageInfo.FormatId` is required and C1's signature gives the layer no other way to fill it (as phase 2 added the ICC
  argument to `Convert`).
- 2026-12-16 · phase 3 · C5's list is the auxiliaries whose `auxl` names the primary item, plus the alpha grid the layer
  assembles from per-tile alpha (under the first unused item id, as libavif does); auxiliaries of thumbnails or tiles are
  not the image's, and an `auxl` item without `auxC` is skipped as libavif skips it.
- 2026-12-16 · phase 3 · The layer maps item types to configurations itself (`av01` to `av1C`, `hvc1` to `hvcC`; any
  other coded type is `UnsupportedFormatException`), requires `ispe` on coded items only (a grid's size is its `grid`
  box, an `iden`'s its source's), and refuses a coded image whose header size differs from its `ispe`
  (`MalformedFileException`): libavif keeps a single item's decoded size, so phase 10's corpus rows show any file that
  differs.
- 2026-12-16 · phase 3 · A grid's header is its first tile's at the grid's size, so `Identify` reads one tile header;
  each tile is checked against it when decoded (size, layout, depths, range, colour: libavif's "mismatched tiles"), and
  libavif's `avifAreGridDimensionsValid` (tiles at least 64x64, even sizes along a subsampled axis) applies once the
  layout is known. A transformative property associated twice is refused as an order other than MIAF's.
- 2026-12-16 · phase 3 · A region compose widens the region by two luma samples along each subsampled axis, rounds it
  outward to the chroma grid, builds those planes only (a grid decodes the tiles they touch) and converts them with the
  sink's header replaced by the image's, so bilinear upsampling at a part's edge reads the same neighbours as the whole
  image's (C8 and C9 tests compare with `Convert` over the whole planes).
- 2026-12-16 · phase 3 · Exif and XMP are the first items describing the primary through `cdsc` (Exif from its TIFF
  header on, a bad header offset `MalformedFileException` as in libavif), weighed against `MaxMetadataBytes` before they
  are read through the new `HeifMeta.DeclaredLength`; `CodecCheckpoints` gains `heif.grid-tile` and
  `heif.auxiliary-band` for the layer's own loops, since `AvifCheckpoints` is phase 10's.
- 2026-12-16 · phase 3 · `HeifChecks` builds its file and fake decoder itself rather than linking the test project's
  (`Darkraise.Tests` sees `darkraise-aot`'s internals, so linked internal types would be declared twice); the pinned AOT
  count goes from 160 to 162.
- 2026-12-16 · phase 3 · Adjacent finding, not changed: `MwgReader.HeifOrientation` (metadata module) maps `imir` axis 0
  to orientation 2, the HEIF 2017 wording; HEIF 2022 and libavif's `avif.h` make axis 0 exchange top and bottom
  (orientation 4). The layer follows libavif; the metadata reader's mapping is for the owner.
- 2026-12-16 · phase 3 · D7: the branch commit that holds the shared HEIF layer is `058cf3c03` on `feat/imaging-wave-a`; the HEIC precondition tests it with `git merge-base --is-ancestor 058cf3c03 HEAD`. From here a change to the D7 files is a `heif-layer:` commit of its own.
- 2026-12-16 · phase 4 · The check's header records are a new `av1-vectors/av1-headers.json`, which
  `av1_vectors.py av1-headers` writes from `av1_headers.py read` over every `av1-streams` case with the case's SHA-256
  (no libaom run; register provenance and the conformance README say so), so `Av1HeaderTests` needs no Python and a
  stale record fails on the hash. The test's record walk (`Av1HeaderRecord`) stops at the first inter frame: the reader
  leaves an inter frame's refresh flags unread, so a later `show_existing_frame` would meet a stale slot and libaom's
  showability check, which `av1_headers.py` does not make (two `colors-animated` tracks).
- 2026-12-16 · phase 4 · Where libaom and `av1_headers.py` differ the readers follow libaom (D2, D3): an OBU without
  `obu_size` is `UnsupportedFormatException` (libaom outside Annex B; the tool and dav1d accept a sizeless last OBU),
  and superres clamps the downscaled width to at least `min(16, UpscaledWidth)`; no corpus case reaches either.
  `FrameHeaderState` keeps the slots' header-level state (frame type, showability, film grain, frame id, order hint)
  for `show_existing_frame` and frame ids; phase 8's decoder keeps the pictures beside it. Tile groups are read by
  `FrameHeaderReader.ReadTileGroup` with each tile's data range (libaom's `get_tile_buffers`). The range decoder uses
  libaom's 32-bit `od_ec_window`. No tool test was added for the `av1-headers` kernel: the committed file and the C#
  theory exercise it.
- 2026-12-16 · phase 5 · `TileDecoder` parses each tile through an `ITileBlockVisitor`: each block's mode info, then
  every transform block in `decode_token_recon_block`'s order (64x64 units, planes, raster) with its quantized levels,
  eob 0 where the block is skipped, so phase 6 reconstructs in libaom's order without holding a frame's coefficients.
  `CoefficientReader` returns levels; dequantizing is phase 6's `Dequantizer`. The shared context helpers
  (`CoefficientWriter.Contexts`, `NzMapContext`, `BrContext`, `ModeInfoWriter`'s size and mode tables) are reused,
  not copied.
- 2026-12-16 · phase 5 · Palette, intra block copy and loop restoration put symbols in the same tile stream, so until
  phases 7 and 8 read them a frame with intra block copy or loop restoration, or a block whose palette flag is set, is
  `UnsupportedFormatException`; the palette flags themselves are read (their context is 0 while no block has a
  palette). Segmentation, delta q and delta loop filter are read as libaom reads them but no encoder file exercises
  them; phase 7's stream rows check them (`NegDeinterleave` has a rule table).
- 2026-12-16 · phase 5 · Test seams: `Av1FrameEncoder.CoefficientHook` beside `BlockHook`; `ModeInfoWriter.ModeContext`
  and `CoefficientWriter.EobGroupStart` became internal and `BlockSizes.Count` was added. `ModeInfoRoundTripTests`
  runs 66 settings cases (speeds 6 and 9, four layouts, three depths, lossless, every forced block of at most 64x64,
  forced transforms to 64x64, forced modes, CfL and filter intra, forced skip, mixed mode info, two tiles); a
  deliberately wrong coefficient sign fails it. The mode info grid reports its reference array to `AllocationHook`
  by pointer size, since `Allocate` takes unmanaged types only.
- 2026-12-16 · phase 6 · `Av1Decoder.Decode(data, offset, length, ct)` takes one temporal unit and returns the
  frames it shows (`Av1DecodedFrame`: the cropped `Av1Picture` and its header). Its `ITileBlockVisitor` reconstructs
  into superblock-aligned planes, since a transform block may reach past the coded size; the planes are cropped to
  the coded size for `Deblock` and `Cdef` (whose `FillInput` takes the plane's size as the frame edge) and then to
  the frame's size, two copies phase 10 may remove.
- 2026-12-16 · phase 6 · `Dequantizer` ports `get_dqv` and `av1_read_coeffs_txb`'s masks at `av1_get_qindex` of the
  block's `QIndex`, so delta q and `ALT_Q` segments dequantise here; `iwt_matrix_ref` is generated from the pinned
  `quant_common.c` into `Dequantizer.Matrices.cs` (100,320 bytes, offsets as `av1_qm_init`).
- 2026-12-16 · phase 6 · `ChromaFromLuma.Store` takes offsets as given, so the decoder applies
  `sub8x8_adjust_offset` and stores the luma of every block that is not a chroma reference (`store_cfl_required`);
  the encoder never codes CfL on a sub-8x8 group, so only the stream rows hold it. A wrong QM rounding and a dropped
  offset, run together, failed 14 stream rows, `gen-qm-d12` and the 4:2:0 and 4:2:2 photographs among them.
  `ModeInfoReader.EdgeFilterType` reads the decoded grid as the writer's does.
- 2026-12-16 · phase 6 · Until phase 7, superres, delta loop filter, segment loop filter features, a lossless segment
  in a filtered frame, and loop filter deltas off or with an intra delta other than 1 are `UnsupportedFormatException`
  (the reused `Deblock` has one level per plane); until phase 8, `show_existing_frame` is, and a hidden frame is
  decoded but not kept.
- 2026-12-16 · phase 6 · `AvifRoundTripDecodeTests` decodes `ModeInfoRoundTripTests`' 66 settings cases and every
  `avif-encode` case (frames caught by a new thread-static `Av1FrameEncoder.FrameHook`) to the encoder's
  reconstruction. `Av1StreamConformanceTests` runs each `av1-streams` decode row whose uses and classes miss its
  `Pending` table (tools by the phase that adds them) against the `noGrain` MD5s: 198 rows, which already include
  128x128 superblocks, quantizer matrices, lossless, delta q, `ALT_Q` segments, every layout, 12 bits, tiles and one
  tile-groups row. Check: 311 passed; every `Codecs.Avif` test with `PortedFileHeader`: 17,436 passed.
- 2026-12-16 · phase 6 · `ModuleGuardTests.Every_module_folder_has_a_check` had failed since phase 5 created
  `Av1/Decoding` (phase 5's check did not run it): the folder is allowlisted until phase 11's decode checks (D15).
- 2026-12-17 · phase 7 · Split at the handoff: 7a (c076366) decodes restoration, superres and per-block deblocking with
  scalar kernels; 7b adds `RestorationSimd`'s vector paths, their `SimdChecks.Avif.cs` checks and the pinned counts.
  Check after 7a: 9,431 passed (stream rows, the encoder's Deblock, Cdef, IntraPredictor, AvifSimd and
  AvifEncodeConformance tests, round trips, PortedFileHeader); the SIMD, module and portability guards pass.
- 2026-12-17 · phase 7 · `DeblockGrid(blockLevels: true)` keeps each mi's six `av1_get_filter_level` values and its
  segment's losslessness (4x4 chroma transforms); the encoder's grid keeps the one intra level per plane and direction.
  Two 4-row units' edges are paired only when length and level agree. CDEF and the intra edge flag needed no change:
  the stream rows with 128x128 superblocks already passed.
- 2026-12-17 · phase 7 · Restoration follows the non-optimised path for every frame (boundaries saved before CDEF),
  which libaom's optimised path equals when there is no CDEF or superres. Each stripe's input is built with its
  context rows (deblocked boundary rows inside the frame, the edge row at its top and bottom, columns clamped), so the
  frame is never overwritten. Wiener and self-guided filter whole units, since libaom's 64-column chunks do not change
  results; the self-guided row parity is per stripe as in libaom. A mistyped `av1_x_by_xplus1` (263 entries) failed
  110 self-guided rows, so the table is generated from the source.
- 2026-12-17 · phase 7 · Superres reads the decoded plane at its 8-aligned width (`aom_yv12_copy_frame` copies the
  aligned width, and the last tile column pads from its edge), clamps reads at both ends, and carries the sampling
  phase across tile columns; the deblocked boundary rows are upscaled the same way.
- 2026-12-17 · phase 7 · 7b: `RestorationSimd`'s vector paths (dispatched on `Av1Simd.Width`) take 8 columns a step
  at 128 bits and 16 at 256, in 32-bit lanes as libaom's C sums are (unsigned where it is, so the self-guided products
  wrap alike), and finish each row's last columns with the scalar sample; the A table is looked up lane by lane, there
  being no portable gather. The projection reads a skipped filter's stale buffer and weighs it by 0. The checks
  `simd RestorationSimd.Wiener` (luma and chroma taps random and at both ends of their coded ranges, widths 1 to 67)
  and `simd RestorationSimd.SelfGuided` (every parameter set, projection ends, widths 1 to 70, a scratch pre-filled
  with noise) run on seeded stripes at depths 8, 10 and 12; their vector helpers are listed in `SimdChecks.Helpers`.
  The pinned AOT count goes from 162 to 164. A wrong rounding bias in the 256-bit Wiener vertical pass and a wrong
  table clamp in the 128-bit coefficients each failed its check; the projection's 16-bit truncation cannot change a
  value in range (the blend stays within about 31.4M, so under 16k after its shift), so a mutant there survives.
- 2026-12-17 · phase 8 · Split at the context budget: 8a decodes palette, keeps decoded frames in the eight slots
  (hidden and intra-only frames, `show_existing_frame`, a shown key frame refreshing every slot) and adds the refusals;
  8b decodes intra block copy, the last `Pending` tool but film grain. 4:2:2, 4:4:4, 4:0:0, 12 bits, tiles and tile
  groups already passed in phase 6.
- 2026-12-17 · phase 8 · Palette: `BlockInfo` keeps the sizes and colors (allocated only for a palette block, since the
  color cache reads the above and left blocks'), and `ModeInfoReader` keeps the current block's two color index maps,
  read after filter intra and before the transform size as `av1_visit_palette` orders them; filter intra now needs no
  luma palette. The reconstruction fills a palette plane's transform blocks from the map instead of predicting.
- 2026-12-17 · phase 8 · `Av1Decoder` counts every frame header of a temporal unit, `show_existing_frame` included, and
  refuses the ninth with `ImageLimitExceededException` (D10); an operating point whose idc names more than one spatial
  layer is refused when its sequence header is read. `Av1StreamConformanceTests.Refusals_throw_the_expected_exception`
  runs all 22 exception rows by type. Check after 8a: the stream rows 412 passed (390 decode rows, every one but the
  4 intra block copy and 3 film grain rows, and the 22 refusals; palette, hidden, intra-only and show-existing rows
  passed at the first run); round trips, mode info round trips and `PortedFileHeader` 201 passed.
- 2026-12-17 · phase 8 · 8b: an intra block copy block is an inter block to the tile decoder. `ModeInfoReader` reads
  `use_intrabc` after delta q; the vector's reference comes from `setup_ref_mv_list` for `INTRA_FRAME` (only intra
  block copy neighbours count; no temporal vectors in an intra frame) or `av1_find_ref_dv`, the difference from the
  `ndvc` CDFs, and `av1_is_dv_valid` failing is `MalformedFileException`. Its transform sizes follow
  `read_tx_size_vartx` (per-unit `InterTxSizes`), a skipped block's transform contexts take its own size, and an intra
  neighbour's transform size context counts it by block size. Transform types use the inter sets (`inter_ext_tx_cdf`);
  chroma takes luma's from a frame-wide `tx_type_map` (stale entries are this frame's, where libaom's may be an earlier
  frame's; no stream reads one). The block is predicted whole before its residuals (`IntraBlockCopy`, the 2-tap
  intrabc filters at chroma half samples, a source read past the buffer clamped) and stores its whole luma for CfL when
  it is not a chroma reference. The inverse transform now applies the FLIPADST flips it already held: the intra block
  copy rows use every inter type, which explains phase 1's FLIPADST_FLIPADST use count. `Pending` holds only
  `film-grain`. Check: the stream rows 416 passed (the 4 intra block copy rows at the first run), with the round trips,
  mode info round trips, `PortedFileHeader` and the transform tests, 4,107 passed; `src/Darkraise` builds with 0
  warnings.
- 2026-12-17 · phase 9 · Film grain is ported from libaom's `av1/decoder/grain_synthesis.c` (D2 names `aom_dsp/`;
  only `grain_params.h` is there). `FilmGrain.Apply` builds the templates as libaom does and lays the 32x32 luma blocks
  out a 32-row band at a time, as the specification's noise stripes, which equals libaom's line and column buffers
  (the corner blends the horizontally blended band above with this one's); chroma reads the luma before its grain, as
  libaom's order within a block gives; the scaling function is a table over every sample value of the depth. Grain
  goes into new planes, so the slots keep the pre-grain frame: `Av1DecodedFrame` carries its sequence header and
  `WithFilmGrain` applies the header's parameters, for phase 10's item decoder to call when `ApplyFilmGrain` is set.
  `FilmGrainSimd.BlendLuma` and `BlendChroma` take 8 or 16 samples a step in 32-bit lanes, the table looked up lane by
  lane; the checks `simd FilmGrainSimd.BlendLuma` and `.BlendChroma` run seeded rows at depths 8 to 12 and the pinned
  AOT count goes from 164 to 166. Every grain frame of every corpus is 4:2:0 at an even size, so a `film-grain` kernel
  in `av1_vectors.c` runs libaom's `av1_add_film_grain` on 240 seeded pictures (every layout, 4:0:0 as libaom decodes
  it, depths 8 to 12 with libaom's 8-bit path at 8, odd sizes, one to four bands, parameters across their coded ranges,
  chroma from luma, clipping and the identity matrix) into `av1-vectors/film-grain.json`; `FilmGrainTests` matches all
  240 at the scalar, 128 and 256-bit widths at the first run. `Pending` is gone: the stream rows check every frame with
  grain and without, `abandoned_filmgrain` (no `uses` entry) included. Check: 662 passed (397 decode rows, 22
  refusals, 243 film grain tests); the SIMD, registry, module and portability guards, `PortedFileHeader`, round trips,
  mode info round trips and transforms, 3,895 passed; `Darkraise.Tests` builds with 0 warnings.
- 2026-12-17 · phase 10 · Split at the context budget: 10a (this session) adds the decoding path and decision 4; 10b
  runs and fixes the corpus rows, updates the tests that pinned an encode-only codec, adds the serving row and the
  `avif` probe, and runs the check.
- 2026-12-17 · phase 10 · `heif-layer:` commit `d88d27725` (D7; `HeifLayerContractTests`, `HeifMetaTests`,
  `HeifReaderCorpusTests` and gates 1-3 and 12 green before it): `HeifDecodeBudget.Charge`/`Refund` for memory a codec
  allocates itself, and `HeifMeta` keeps the `a1op` payload (C2 gives the decoder no other way to read it).
- 2026-12-17 · phase 10 · C14 for the AV1 decoder: `Av1Decoder.Charge` is called before each frame with
  `FrameBytes`, an upper estimate (the aligned reconstruction, the two coded-size copies, the frame-size and restored
  planes, 256 bytes per 4x4 unit for mode info and maps), since its buffers come from `AllocationHook` and not the
  budget. `Av1StreamDecoder` refunds a temporal unit's charge once the unit's first shown frame is copied into budget
  planes, keeping the reference slots' pictures (`HeldBytes`) charged; film grain's new planes are charged too.
  `Av1Decoder.Limits` checks the sequence header's maximum frame size and each frame's size (D10).
- 2026-12-17 · phase 10 · `ReadHeader` (Identify) walks the frame headers without decoding tiles
  (`Av1Decoder.ReadFirstShown`, hidden frames' sizes kept per slot), so the composer's `ispe` check meets the first
  shown frame's upscaled size. An item shows its first shown frame, as libavif's aom codec takes the first frame.
- 2026-12-17 · phase 10 · Source choice lives in a new internal `AvifImage` (`Codecs/Avif/AvifImage.cs`, not in the
  Changes list): major brand `avif` the item, any other the first AV1 track that is no track's auxiliary when there is
  one, else the item (a major brand `avis` without an AV1 track falls back to the item rather than failing as libavif
  does). Track facts follow libavif: alpha is the first `auxl` track whose `auxi`, when present, names alpha;
  premultiplied when the colour track's `prem` names it; delays are sample durations over the media timescale, rounded
  to the nearest tick; libavif's repetition count maps to `LoopCount` (infinite 0, unknown, i.e. no `edts`, plays once,
  n repetitions n + 1). A track's own `clap`/`irot`/`imir` (sample entry) are not read (no corpus case has them); its
  `colr` is. Exif and XMP of a track's own `meta` are not read.
- 2026-12-17 · phase 10 · `AvifCheckpoints` covers the decoder's sites (tile rows, deblocking, CDEF, restoration,
  superres every 64 rows, film-grain bands, frames); grid tiles and converted bands keep the layer's
  `CodecCheckpoints`. The encoder's `Deblock` now reports through it too (it shares the filter).
- 2026-12-17 · phase 10 · Decision 4: `AvifStillWriter` writes `irot`/`imir` (essential) from the frame's orientation
  by libavif's `exif.c` table on the colour item and its alpha, after their other properties, and `AvifSequenceWriter`
  in the colour track's sample entry after `colr`; EXIF keeps its stamped orientation. No `avif-encode` case has an
  orientation other than 1, so no committed hash changes.
- 2026-12-17 · phase 10 · 10b: `AvifImage.Items` reads the primary item's type before the shared layer and refuses any
  type but `av01`, `grid` and `iden` as `UnsupportedFormatException` (D9), because the layer reports an `hvc1` item
  without `hvcC` as malformed first (`gen-primary-hvc1`); a codec change, not D7's.
- 2026-12-17 · phase 10 · `av1avif-Xiph-quebec_3layer_op2` stays red: its sequence header has three operating points
  (idc 0x701, 0x301, 0x101: three, two and one spatial layers) and its `a1op` selects op 2, so D3 (`a1op`, else 0)
  decodes one spatial layer, as libavif did for the case's 360x182 facts. The generator's `rule_stream` ruled on op 0
  only and never read `a1op`, so the row's refusal was the corpus's error. The `av1-streams` copy (`--item-1`, no
  `a1op`) is rightly refused at op 0.
- 2026-12-17 · phase 10 · Owner approved the corpus fix: `rule_stream` takes the item's `a1op` and checks only the
  frames inside that operating point; one the sequence lacks selects op 0, as libaom's `read_sequence_header_obu`
  does. `Av1Decoder` did not: it read such an operating point as idc 0 (every layer), now op 0's idc. The regenerated
  `avif-decode` differs only in quebec's row (a one-frame decode) and its entry in `source.json`'s differences; every
  case file is byte-identical. `Av1StreamConformanceTests.The_operating_point_selects_the_layers` and the tool test
  `test_the_operating_point_selects_the_layers` hold the rule.
- 2026-12-17 · phase 10 · Tests for a decoding codec: `AvifCodecTests.Registered_for_decode_and_encode` and
  `Orientation_round_trips_through_irot_and_imir` (decision 4, orientations 1-8, `Identify` and `Decode`);
  `CodecRegistryOperationTests` and `ServeRobustnessTests.Unsupported_sources` drop their `avif` rows; A18 keeps TIFF,
  A32 decodes and serves an AVIF; A29 lists `AvifCheckpoints.cs` as first-party; A31 allows `Codecs.Heif` (D6). New
  `AvifGridTests` (A3: tiles decoded per region through `CodecCheckpoints.HeifGridTile`, pixels equal to the whole
  decode's; the composer widens a region by two pixels for 4:2:0 chroma, so a region flush with a tile edge reads the
  next tiles) and `AvifSequenceDecodeTests` (A4: every decodable case of more than one frame, `Identify` and
  `DecodeFrames` agree, a later start gives the same frames, an inter sequence is a still with
  `avif.inter-sequence`). `AnimatedServeTests.AvifTiming`'s comment no longer says the registry decodes no AVIF.
- 2026-12-17 · phase 10 · `AvifConformanceTests` compares an item's grain-free planes with its `av1-streams` payload
  only at operating point 0, because the bare OBU stream carries no `a1op` and its references are dav1d's at op 0
  (quebec's payload decodes to 1436x730, the item at op 2 to 360x182).
- 2026-12-17 · phase 11 · Split at the context budget: 11a (this session) adds the fuzz targets, their stores, seeds,
  peak inputs, register entries and `ci.yml` lines, and `ServingTarget`'s AVIF limits; 11b adds `AvifMalformedTests`,
  `AvifLimitsTests`, `AvifCancellationTests`, `AvifThreadingTests` (drafts, not yet compiled, in the git-ignored
  `2026-12-16-avif-decode.11b-drafts/`), notices, `PortedFileHeaderTests`, `AvifPortOriginTests`, the README,
  `ReadmeAvifDecodeTests`, the AOT decode checks, CLAUDE.md and the benchmark row, then runs the phase's check.
- 2026-12-17 · phase 11 · `avif-decode` follows `png-decode`'s selector (`% 3` mode, `/ 3 % 2` film grain on, so the
  campaign's seed selectors 3, 4 and 5 apply grain, `/ 6` every frame or `/ 12` one); `run.py` lists it among the
  selector targets. `av1-frame`'s input is a selector byte (`% 2` grain off, `/ 2 % 4` operating point) and OBUs without
  `obu_size`, separated by `AV1|`; the target writes each size from the record's length (D14's rewrite) and decodes one
  temporal unit through `Av1Decoder` with a `HeifDecodeBudget` and no refund. Its seeds are every `av1-streams` case of
  at most 16 KB in that form (first eight units, selector 0), committed in its store, so its campaign fetches no LFS
  object and `ci.yml` gives it a seed line only.
- 2026-12-17 · phase 11 · Peak inputs, found by measurement in Release: `fuzz-worst.avif` is four 1024x1024 12-bit
  4:2:2 key frames with alpha and restoration (584,424 bytes, 1.3 s, 119 MB requested); 4:4:4 (48 MB of working
  memory a frame) and two-frame samples are refused by the 64 MiB charge sooner. `fuzz-worst.av1` is eight 512x512
  12-bit 4:2:0 key frames with grain parameters behind selector 1 (0.45 s), since eight frames fill the charge and
  grain on is refused at the first grain picture. Budgets from those figures are in each target's remarks.
- 2026-12-17 · phase 11 · Not a decoder bug: libaom 3.14.1's release encoder, asked for film grain on alpha, writes a
  monochrome frame header whose grain fields its own decoder (and libavif) refuse, since the writer drops the chroma
  fields only through an `assert`; our `MalformedFileException` agrees with libavif ("Decoding of alpha plane failed").
  The peak input's grain is on the colour item only (`--aom color:denoise-noise-level`).
- 2026-12-17 · phase 11 · The 11b drafts compiled as written; four rows were wrong and were fixed in the tests: the
  ninth-frame row decodes `compose-frame-cap`'s units in order through one decoder (alone, the over-cap unit has no
  sequence header); the CDEF cancellation row uses `gen-delta-d10` (`gen-intra-d10` codes no CDEF); the
  `MaxDecompressedBytes` row holds the largest single request under the cap, not the sum, since `HeifDecodeBudget`
  refunds a codec's working memory by design (C14), so a grid's tile requests add up past the cap; the bisection's
  `high > 1` guard went, as `MaxAuxiliaryItems = 0` is a valid refusal to test.
- 2026-12-17 · phase 11 · Found, not changed: `Av1Decoder` skips frame and tile-group OBUs that come before any
  sequence header, where libaom's `read_uncompressed_header` refuses them ("No sequence header"). Files still fail with
  `MalformedFileException` ("shows no frame"), so only the bare decoder (`av1-frame`, the stream corpus) differs from
  libaom; reported to the owner for a ruling.
- 2026-12-17 · phase 11 · AOT (D15): `AvifChecks` decodes five embedded generated `avif-decode` cases (film grain;
  delta q and lf, CDEF and both restoration filters; superres; a grid with an alpha grid; an alpha sequence) through
  `DecodeFrames` with the AV1 kernels forced to each width, module `Imaging/Codecs/Avif/Av1/Decoding`, so its allowlist
  entry went; `AvifSampleTests` holds the embedded bytes to the corpus. Counts 166 to 171. A local NativeAOT publish
  (no warning) passed all 35 `Imaging/Codecs/Avif` and `Imaging/Codecs/Heif` checks at `--expect v128`.
- 2026-12-17 · phase 11 · Decision 3's `avif.decode`: the plan lists no corpus, so each side encodes the first eight
  `benchmark.png` photographs at quality 60, speed 6 with its own encoder before the timing and times decoding them to
  RGBA 8-bit (libavif with dav1d 1.5.3 on one thread, built with its assembly through the pinned meson and ninja).
  The dev host has no cmake or nasm, so the native build runs only in the bench job: `avif_bench.c` was compiled
  against the reference build and run (decode and encode.s9), the recipe's unpack and dav1d meson steps run with
  assembly off, and the managed row ran under the JIT. A14's dispatch is the owner's.
- 2026-12-17 · phase 11 · `AvifPortOriginTests` keeps ten files in `Original` with a reason each (the codec's entry
  points, options, records, checkpoints and the budget); the libavif notice names the decoder's `AvifReader.cs`,
  `AvifTrackReader.cs`, `AvifImage.cs` and `Av1ItemDecoder.cs`, and `PortedFileHeaderTests` gains nine rows.
- 2026-12-17 · phase 11 · Check in Release (`Codecs.Avif|Fuzz|PortedFileHeader`, conformance gate `commit`): 39,654
  passed and the framework host's 11, 0 failed; tool tests for the bench rows, workflows, AOT matrix, register sweep 3
  and fuzz runs passed; gates 3 and 12 held.
- 2026-12-17 · phase 12 · The two nightly `avif-decode-full` failures were the generator's rulings, not the decoder:
  `rule()` never applied C7. `rule_colour` now follows C7's order (the item's or sample entry's nclx, else the
  sequence header's description, else BT.601 with `heif.colour-unspecified` first in the warnings) and rules
  `UnsupportedFormatException` where `YuvToRgb` refuses (matrices 3, 10, 11, 13, 14, 18 and up; YCgCo in limited
  range; YCgCo-R; identity with subsampled chroma), as libavif's reformat does. Only two rows changed: the HDR
  Chimera file (nclx 9/16/10, BT.2020 constant luminance) is refused, its libavif difference recorded, and
  Summer_Nature_4k (no colr, no colour description) warns.
- 2026-12-17 · phase 12 · The CDEF fix's failing case: libaom left CDEF off (`enable_cdef` 0) in every generated sb128
  case, so none could show it. Two rows add `--aom enable-cdef=1`; `gen-sb128-smooth-cdef-d8` (four 128x128 blocks)
  fails with `ModeInfoReader.cs` at `1cb0ab30f` (Y differs, in av1-streams and avif-decode) and passes with the fix.
  `min-partition-size=128` was not needed.
- 2026-12-17 · phase 12 · A3 and D12 departure for `iden`: libavif decodes no `iden` (read.c's derived items are
  `grid`, `tmap` and `sato`), so it cannot be the oracle A3 names. `An_iden_composes_its_source_items_reference_planes`
  holds `gen-iden` and `gen-iden-irot` to dav1d's planes of the source item, with film grain and without, and the
  third `iden` row is an expected refusal (C8).
- 2026-12-17 · Verify · Owner rulings on two review Lows, as recommended: a track's `MaxMetadataBytes` charge covers
  only the first `prof`/`rICC` of a track that is no other track's auxiliary (`e0a625f26`), and `ConsistentWith`
  compares the colour values, not `color_description_present_flag`, as libaom does (`e099adc12`). Report:
  `2026-12-16-avif-decode.verify.md`.
