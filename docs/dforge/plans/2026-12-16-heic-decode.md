# HEIC decode

**Written 2026-12-16.** M8 epic (frozen register `docs/dforge/registers/2026-11-24-m8-modern-formats.md` row 3),
requirement R26 of `docs/dforge/specs/2026-11-24-portable-media-stack-design.md`; wave A lane of
`docs/dforge/plans/2026-12-16-portable-media-stack.md` beside AVIF decode, JPEG XL decode and Shaping and layout.
**Asked:** 1. Decode HEVC intra frames for the Main, Main 10 and Main Still Picture profiles, the ones phones write
(R26)
2. alpha (R26) 3. grids (R26) 4. depth (R26) 5. untrusted input: caps before allocation, cancellation per row or CTU,
only the documented failure types (R2) 6. a fuzz target (R3) 7. bit-exact against the reference decoder on a public
conformance corpus, HEVC decode being normative (R5), with the reference vectors and expected outputs ported into tests
(rescope 2026-12-14) 8. origin headers and `THIRD-PARTY-NOTICES.md` entries for ported code (R6) 9. XML documentation
and
a README section with a runnable sample (R7) 10. the NativeAOT check app, and a scalar and an Arm path beside every x86
SIMD path (R58)
**Panel:** requirements, design, feasibility, verification, risk (dforge:judge-fable); judge dforge:judge-opus; 26
confirmed and fixed, 0 refuted; round 2 design, verification: 6 confirmed and fixed; final round (design,
feasibility): 3 findings applied, not judged
**Rulings:** `docs/dforge/records/2026-12-16-heif-shared-layer-rulings.md` (the shared HEIF layer's contract, settled by the session during the panel; "ruling N" below cites it)
**Approved:** 2026-12-16 by the owner, every decision for the owner as recommended (accepted risks included)
**Amended:** 2026-12-16 by the owner: built in sequence with the other wave A epics on `feat/imaging-wave-a` by one dforge auto run (`docs/dforge/plans/2026-12-16-imaging-wave-a.md`); the run never pushes or merges, so where this plan says a session pushes its branch, the owner pushes the wave branch for CI instead. The AVIF plan is built first on the same branch, so the shared HEIF layer is already there when this plan starts; there is no early merge into `master`.
**Closed:** 2026-12-19 — landed with imaging wave A, merged into local master on the owner's word; open report rows stay with their owners
**Integration check:** `tools/test.sh --project core --exclude-trait Category=Corpus` · **CI:** `ci.yml`

## What reading the code found

- **No HEVC code exists.** Core has no HEIC or AVIF decoder (`AvifCodec` only encodes). `KnownSignatures.Match`
  names the `heic`, `heix`, `hevc` and `mif1` major brands `heif`, so a HEIF file fails as a known format with no codec;
  `CodecRegistryOperationTests.KnownButUnclaimed` pins exactly that for an `ftypheic` header and breaks once a codec
  claims it. `WindowsCodecStore` only reports whether the Store HEIF codec is installed.
- **The shared HEIF layer and the container fixes belong to the AVIF lane.** Under the session rulings of 2026-12-16
  (`heif-shared-layer-rulings.md`, rulings 1-19), the AVIF plan (`docs/dforge/plans/2026-12-16-avif-decode.md`) builds
  `Codecs/Heif`, the `HeifMeta`/`HeifItem`/`IsoTrack` changes (the carried M1 finding as its asked 11 states it:
  `HeifMeta`'s iloc and ipma loops and item-data extent loop, and `IsoTrack`'s stts, stsc and ctts loops; and the
  `auxC`, `hvcC` and `av1C` payload bytes that `HeifMeta` drops today) and `HeifLayerContractTests` in its phase 3,
  built on `feat/imaging-wave-a` before this plan (its D7, amended). Its D6 is the single statement of that contract; this plan
  cites it and does not restate or extend it.
- **Patterns to follow.** The AV1 encoder stores samples as `ushort` at every depth and writes kernels on the portable
  vector API only; `ModuleGuardTests` allowlists each `Avif/Av1/*` folder. GIF and WebP keep their own
  `*Checkpoints.cs`, leaving `Codecs/CodecCheckpoints.cs` (hashed by five fuzz targets) alone. `Codecs/.editorconfig`
  already makes CS1591 an error. `av1-vectors` is the model for HEVC vectors.
- **Verification infrastructure.** A `manifest.json` conformance directory runs in the generic RGB(A)-against-one-PAM
  theory and is read by gate 3; a `cases.json` one (as `fonts`) is neither. Generated storage reads only `manifest.json`
  directories; storage and gate are per directory. The AOT check count (159) is pinned in four workflow lines.
- **Serving and fuzz hashes.** `ImageServer` decodes through the default registry; `ServingDecoderTable` gives an
  unmeasured codec the row-wise maximum, and its probe (`MemoryProbeTests`) writes inputs with the format's own encoder,
  which HEIC lacks; `ServeBudgetTests` checks the table. `fuzz.serving` hashes `Imaging/Codecs` and `Imaging/Serving`.
- **Constraints.** libde265 and libheif are LGPL 3 (their sample programs MIT), FFmpeg's HEVC decoder LGPL 2.1, HM
  BSD 3-clause and hosted off GitHub (`https://vcgit.hhi.fraunhofer.de/jvet/HM`, not installed here).
  `metadata_tools.json` pins libheif 1.23.7, libde265 1.1.3 and x265 4.1; x265 is GPL 2 and runs only inside the
  generator for `heif-enc`, its output files carry no GPL obligation, and nothing of it is ported. `ci.yml` changes
  bring gate 13 in.

## Design decisions

- **D1 Module.** `HeicCodec` (public, `Darkraise.Imaging.Codecs.Heic`) in `src/Darkraise/Imaging/Codecs/Heic/`; the
  decoder in internal folders under `Heic/Hevc/`: `Bitstream` (NAL units, emulation prevention, VPS, SPS with VUI and
  HRD parsed to skip them, PPS, slice header, SEI), `Entropy` (CABAC), `Syntax` (coding quadtree to residual coding),
  `Intra`, `Transform`, `Filters` and `Simd`, as `Avif/Av1/` is laid out; R61 can reuse it. Each internal folder is
  added to `ModuleGuardTests`' allowlist as an HEVC stage in the phase that creates it (its AOT coverage is the codec's
  and the SIMD checks, D16). Cancellation names live in `Heic/HeicCheckpoints.cs`, not `Codecs/CodecCheckpoints.cs`.
- **D2 Profile scope by tool, not by profile number.** Decoded: 4:2:0 (and 4:0:0, decision 1), luma and chroma depths
  8 to 10 each, and every Main tool: scaling lists, PCM, transform skip, sign data hiding, `cu_transquant_bypass`,
  strong intra smoothing, multiple slices and dependent slice segments, tiles, wavefront entry points, deblocking with
  PPS and slice overrides, SAO, conformance window. Any `sps_range_extension`, multilayer, 3D or SCC flag, 4:2:2,
  4:4:4 or a depth above 10 fails with `UnsupportedFormatException`; a non-intra slice in an image item is malformed.
  Why: encoders mislabel profiles, and libheif writes 8-bit 4:2:0 under other profile numbers.
- **D3 Decoder structure.** One picture at a time: `HevcDecoder.Create(parameter-set NAL units, HevcLimits)` then
  `DecodePicture(ReadOnlySpan<byte> sample, CancellationToken)` returning `HevcPicture` (three `ushort` planes, a
  depth per plane, chroma format, conformance-window crop, the decoded picture hash SEI if present). CTUs are decoded
  in tile scan order; WPP and tiles sequentially, the CABAC state saved after each row's second CTU. Deblocking and SAO
  run per CTU row over the whole picture (one grid tile is a few megapixels). No multithreading.
- **D4 Port origins (R6).** Ported from HM (BSD 3-clause; tag `HM-18.0`, pinned by commit SHA-256 of its archive in
  `conformance/hevc/source.json`): CABAC context tables and binarization, intra prediction, the partial-butterfly
  inverse transforms and DST, scaling-list defaults, deblocking and SAO; the rest is written from ITU-T H.265.
  libde265 is not ported: as LGPL 3, a C# port is a derived work whose MIT redistribution would rest wholly on the
  owner's attestation (spec constraint 2), and HM gives the same algorithms under a permissive licence. libde265 and
  libheif run only as oracles in the generator. Each phase that ports a file adds its five-line origin header, its
  `PortedFileHeaderTests.Ported` row and, the first time, the HM section of `THIRD-PARTY-NOTICES.md` with HM's full URL
  (`NoticesFault` shortens only GitHub origins), so the header guard is green after every phase.
- **D5 Delivery to sinks.** Everything after the coded planes is the shared layer's (AVIF plan D6): conversion, unequal
  luma and chroma depths (ruling 15), alpha (both alpha URNs, limited-range alpha rescaled, ruling 8), the colour
  default (ruling 5), `clap` applied after conversion and `irot`/`imir` reported as orientation (ruling 7), grids,
  `iden` and regions over grids (ruling 6), ICC, EXIF and XMP. This lane fills `YuvPlanes`' colour description from the
  SPS VUI (`colour_primaries`, `transfer_characteristics`, `matrix_coeffs`, `video_full_range_flag`). When the SPS has
  no VUI, H.265 infers `video_full_range_flag` as 0 and no colour description, so the range is limited, the description
  absent, and ruling 5 gives BT.601 with its warning unless a `colr` nclx says otherwise.
- **D6 HEVC over the shared layer.** `HevcCodedImageDecoder` implements `IHeifCodedImageDecoder` for `hvc1` items: it
  parses the `hvcC` payload bytes the layer hands it with the item's property associations (rulings 4, 10; it never
  re-reads the source), checks the parameter-set arrays against D2 and
  D11, decodes the item data as one picture (D3) and returns `YuvPlanes` with a depth per plane and the
  conformance-window crop applied. `HeicCodec` reads with `HeifImageReader.Read` and composes with `HeifImageComposer`;
  what it adds is HEIC's own: D2's refusals, D8's auxiliary API, D10's sniff. `TargetSize` is ignored. Per ruling 18,
  `HeicCodec` passes `HeifImageReader.Read` its understood property set, `hvcC` beside the layer's own (`ispe`, `pixi`,
  `colr`, `auxC`, `clap`, `irot`, `imir`), so an essential `lhvC`, `lsel`, `a1op` or unknown property is refused with
  `UnsupportedFormatException`. Per ruling 19, `Decode` receives the call's one budget: each picture's planes and its
  per-CTU arrays (prediction modes, QP map, deblocking strengths, SAO parameters, saved WPP contexts) are charged to it,
  and same-size tile pictures reuse one set of buffers. Anything this
  lane later finds missing from the layer is a `heif-layer:` commit of its own on the wave branch, with the contract
  tests run (AVIF D7, amended); no other commit of this plan edits ruling 1's
  protected files: `Codecs/Heif`, `HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs`, `ContainerCheckpoints.cs`,
  `HeifLayerContractTests.cs` and the layer's `DecodeLimits` members (ruling 16).
- **D7 Alpha.** Associated, decoded through D6 (4:0:0 under decision 1), rescaled and joined by the layer (rulings 3,
  8, 17: alpha without transforms of its own takes the colour item's; other sizes, transforms or depths are refused);
  this lane adds nothing to it.
- **D8 Depth and other auxiliary images.** Public, in `Darkraise.Imaging.Codecs.Heic`: `HeicAuxiliaryImage` (index, item
  id, the item it belongs to, `HeicAuxiliaryKind` `Alpha`, `Depth` or `Other`, the `auxC` URN, stored width and height,
  bit depth, `CleanAperture` (null without `clap`), `Orientation` from its own `irot`/`imir`, and `DepthRepresentation`
  when known) and `DepthRepresentation` (representation type, `ZNear`, `ZFar`, `DMin`, `DMax` as doubles or null, and
  the nonlinear model when given), read from the depth representation information SEI in the `auxC` subtype bytes the
  layer keeps (ruling 3), as libheif does. `HeicCodec.GetAuxiliaryImages(IByteSource, DecodeLimits, CancellationToken)`
  returns `IReadOnlyList<HeicAuxiliaryImage>`; `DecodeAuxiliary(IByteSource, int index, DecodeRequest, IPixelSink,
  CancellationToken)` goes through the layer's `ComposeAuxiliary` (AVIF C6, ruling 11) and returns `ImageInfo` built
  from its result: the image is delivered at the item's own size, which `ImageInfo.Width`/`Height` report; its own
  `clap` (as a rectangle, `HeicAuxiliaryImage.CleanAperture`) and `irot`/`imir` (`Orientation`) are reported, not
  applied, since C9 crops only the converted colour image. Samples are delivered unscaled at their native depth (`Gray8`
  up to 8 bits, else `Gray16` holding the coded values, `BitsPerSample` giving the depth, the range reported), so
  `DepthRepresentation` applies to them directly. A caller aligns a smaller depth map by cropping it to its
  `CleanAperture`, scaling it to the primary's size and applying each image's orientation. Kinds:
  `urn:mpeg:hevc:2015:auxid:2` and `urn:mpeg:mpegB:cicp:systems:auxiliary:depth` are `Depth`; both alpha URNs are
  `Alpha`; every other URN, Apple's `urn:com:apple:photo:` mattes and HDR gain map included, is `Other` with its URN
  unchanged. An Apple depth or disparity URN is mapped to `Depth` only if a real file in the corpus (D13) carries one,
  with its URN recorded there. The count is capped by the layer's auxiliary-item cap (ruling 3); each `DecodeAuxiliary`
  call is held to the same limits as a decode. Why codec methods, not frames: frames are a sequence of the same image.
- **D9 Metadata and capabilities.** ICC, EXIF and XMP come from `HeifImageDescription`. `MetadataSupport` is ICC,
  EXIF and XMP; `Capabilities` decode only (encode is R27, wave B).
- **D10 Sniffing and registry.** `HeicCodec.Sniff` claims an `ftyp` whose major or compatible brands within the header
  include `heic`, `heix`, `heim` or `heis`; `mif1` alone is not claimed (it is AVIF's too), nor the sequence brands
  `hevc` and `hevx`, and it declines when the major brand is `avif` or `avis`, as `AvifCodec.Sniff` declines a HEIC
  major brand (A65), so a file carrying both brands goes to the codec its major brand names. Format `heic`, MIME
  `image/heic` and `image/heif`, extensions `.heic`, `.heif`, `.hif`. The codec joins `CodecRegistry.CreateDefault`
  after `AvifCodec`; the `heif` row of `CodecRegistryOperationTests` moves to the claimed formats in the same phase.
- **D11 Untrusted input (R2, gate 7).** The layer caps the container, derivation, grids, auxiliary items, item data
  and composition (AVIF plan D6, rulings 12-13); `MaxFrames` counts shown frames only, so a HEIC still is one frame and
  its tiles count against `MaxItems`. This lane adds:
  - `DecodeLimits.CheckImage` on every SPS picture size before its planes are allocated; each picture's planes charged
    against `MaxDecompressedBytes`; every input-sized buffer through `AllocationHook`.
  - Counts checked against the standard's maxima and against the bytes that could hold them before the allocation they
    size: parameter-set ids, short-term reference picture sets, slices, entry points, `num_extra_slice_header_bits`,
    scaling-list deltas, SEI payload sizes.
  - Value ranges checked where they are parsed, before any shift or table index uses them: the log2 coding and transform
    block sizes and their differences (transform size at most 32 and at most the CTB), transform hierarchy depths, PCM
    sizes and depths, `init_qp`, `cb`/`cr` QP offsets (-12 to 12), `slice_qp_delta` and `cu_qp_delta` against the QP
    range of the depth, deblocking offsets (-6 to 6), tile column and row counts and explicit sizes (their sum equal to
    the picture's CTBs), `slice_segment_address` below the picture's CTB count and increasing, entry-point offsets
    inside the slice data, `offset_len_minus1`, scaling-list prediction references, SAO offsets and band positions
    against the depth, `log2_parallel_merge_level`, conformance-window offsets inside the picture.
  - Cancellation checks, named in `HeicCheckpoints`: `heic.nal` per NAL unit, `heic.ctu-row` per CTU row of each tile
    (at most 64 luma rows), `heic.filter-row` per CTU row of deblocking and of SAO; the layer checks per tile and band.
  - Failures only `MalformedFileException`, `UnsupportedFormatException` and `ImageLimitExceededException`; a CABAC read
    past the slice data is malformed, never an index exception.
- **D12 Ordering with the AVIF lane.** Phases 2-6 are pure HEVC and need no shared code. Phase 7 starts with ruling 2's
  precondition: `git merge-base --is-ancestor <commit> HEAD` succeeds for the wave-branch
  commit containing the layer that AVIF phase 3 writes into its Log and into the programme plan's Log (ruling 16), and
  `<f> "FullyQualifiedName~HeifLayerContractTests"` passes. If either fails, the session stops and hands off; it never
  writes a layer of its own.
- **D13 Fidelity (R5): ported vectors, self-checking streams, plane oracles.** Exact throughout (ruling 9: reference
  decoders are oracles for planes only). The commit-gate LFS set of this lane stays under 25 MB.
  - `tests/assets/verification/hevc-vectors/` (`tools/conformance/hevc_vectors.py`, a harness linked against HM's
    common library): inverse DCT per size, DST, dequantization with flat and explicit scaling lists, the 35 intra modes
    per size, the deblocking edge filters, SAO; the CABAC engine (seeded bin strings decoded with seeded context states
    and bypass runs) and each binarization; and syntax traces of the first CTUs of chosen streams, which
    `HevcSyntaxTraceTests` compares element by element.
  - HM patches: HM has no complete trace (`ENC_DEC_TRACE` is off and misses several elements), so
    `tools/conformance/hevc_build.py` applies a pinned edit list, `tools/conformance/hevc_hm_patches/*.patch` (each
    SHA-256 in `source.json`), to `HM-18.0`: (1) turn on `ENC_DEC_TRACE` and add trace lines for `part_mode`,
    `pred_mode_flag`, the intra luma and chroma modes, `cu_qp_delta`, `pcm_flag` and PCM samples,
    `cu_transquant_bypass_flag`, `transform_skip_flag`, the last significant position and the SAO syntax; (2)
    per-picture decision counters in the decoder, the use counts the floor reads (PCM CUs, transform-skip blocks, bypass
    CUs, signs hidden, SAO band and edge CTBs, strong-filtered edges); (3) an encoder option `--MalformedSliceData
    <kind>` that writes one named fault into slice data (an early end of slice, a `cu_qp_delta` out of range, an escape
    prefix past its limit, a last position outside its block); (4) the declarations the vector harness needs made
    reachable.
  - `conformance/hevc/` (gate `commit`, `source.json`, `cases.json`, LFS `cases/`; no `manifest.json`): streams HM's
    encoder writes in intra configurations from the repository's Kodak images, one per D2 tool and per profile (8-bit,
    10-bit, mixed depths, CTB 16/32/64, odd sizes, conformance window, loop filters off), each with the decoded picture
    hash SEI (MD5). Each case records, from HM's trace, its tool use counts (PCM CUs, transform-skip blocks, bypass CUs,
    hidden signs, slices, dependent segments, tiles, entry points, SAO band and edge CTBs, strong-filtered edges,
    scaling lists, depths) and its group (`unfiltered`, `filtered`, `structure`). It also holds malformed streams: HM
    streams the generator rewrites (emulation prevention redone) with each D11 value-range and count violation, each
    with its expected exception type and stage.
  - `conformance/hevc-jctvc/` (its own asset and gate, `cases.json`): the JCT-VC HEVC_v1 conformance bitstreams of
    ITU-T H.265.1 (`https://www.itu.int/wftp3/av-arch/jctvc-site/bitstream_exchange/draft_conformance/HEVC_v1/`), cut
    by the generator to their parameter sets and all-intra access units (for example the `SAO`, `DBLK`, `TSKIP`,
    `IPCM`, `WPP`, `TILES`, `PICSIZE`, `CAINIT`, `SDH`, `CONFWIN` and Main 10 streams). Each picture's expected output
    is its hash SEI (MD5, CRC or checksum); a picture without one gets HM's decode MD5 at generation, checked against
    the zip's whole-file MD5. Committed (gate `commit`) only if ITU's terms permit redistribution; otherwise `storage:
    generated`, gate `nightly`, which needs `generate.py --materialize` to read a `cases.json` directory (phase 1).
  - `conformance/heic/` (gate `commit`, `cases.json`, LFS `cases/` and `references/`): HEIF files the generator's own
    box writer builds around HM streams (single image, grids with partial last tiles, a grid whose `dimg` order is
    reversed, `iden`, alpha coded and as a grid, `prem`, limited-range alpha, depth with and without its SEI in `auxC`,
    an `Other` auxiliary, the MIAF `clap`/`irot`/`imir` combinations, one out-of-order case expecting
    `UnsupportedFormatException`, VUI colour, nclx colour, no VUI and no `colr`, ICC, Exif and XMP), files `heif-enc`
    writes (alpha as 4:0:0), and malformed files with their expected exception.
  - References are plane hashes. For each coded item: the MD5 of each plane (raw little-endian 16-bit samples,
    untransformed, uncropped by `clap`) with its width, height and depth, from libde265's `dec265` (MIT sample program)
    on the item's `hvcC` and data. For each grid and `iden` item: the MD5 of each assembled plane from libheif, before
    alpha rescaling (ruling 14). Raw planes are committed only for cases of at most 256x256 samples per plane, for the
    RGB composition check and for diagnosis. libheif, through `tools/conformance/heic_reference.c`, also records facts:
    the primary, the grid layout, the auxiliary items with URNs and `DepthRepresentation` values, and the resolved
    colour (matrix, primaries, transfer, range, and whether each came from `colr`, the VUI or the default). A case where
    libheif resolves colour otherwise than ruling 5 is listed in `source.json` with the difference, and the test holds
    the ruling's value.
  - Tests: `HeicPlaneTests` hashes each item's decoded planes; `HeicGridTests` hashes the layer's assembled planes of
    each grid and `iden` (tile order and overhang included) against libheif's; `HeicColourTests` checks the resolved
    colour facts; `HeicCompositionTests`, on the raw-plane cases, compares `HeicCodec`'s output with the layer's rule
    (ruling 7) over the reference planes through the shared conversion, which the AVIF lane's `yuv-to-rgb` vectors
    prove. No second library's RGB is compared.
  - Real-device files (decision 4) are committed in `conformance/heic-device/` when their licence permits; public
    samples whose terms do not (Nokia's conformance files, libheif's examples) form a nightly-only generated set. Hashes
    keep a 12-megapixel file at its own size. Pins: libheif, libde265 and x265 from `metadata_tools.json`; HM in
    `conformance/hevc/source.json`. `HevcCorpusFloorTests` (phase 1) needs a commit-gate case with a non-zero use count
    for every D2 tool; `HeicCorpusFloorTests` (phase 7) a case for every D6-D8 class.
- **D14 SIMD (R58).** Kernels in `Heic/Hevc/Simd`: inverse DCT 8-32, intra planar and angular prediction, SAO band and
  edge; each has scalar, 128-bit and 256-bit paths on the portable vector API, so Arm takes the 128-bit path and
  `SimdGuardTests` finds no x86 intrinsic to pair (one that is needed gets an `AdvSimd` path beside it). Deblocking,
  DST and CABAC stay scalar.
- **D15 Fuzz (R3).** `fuzz.heic-decode` (the whole file: identify, decode, decode a region, list the auxiliary images
  and decode at most four) and `fuzz.hevc-stream` (a selector byte for depth and size, then length-prefixed NAL units
  straight into `HevcDecoder`, because a mutated HEIF box breaks the file long before the slice data). Target limits:
  `MaxPixels` 1,048,576, `MaxWidth`/`MaxHeight` 4,096, `MaxDecompressedBytes` 64 MiB; a peak-input test per target
  proves one run fits the oracle's deadline. Seeds: the commit cases of `hevc` (malformed ones included) and `heic`, a
  `seeds/fuzz-worst.*` per target, a starting `corpus/` of the cases under 4 KiB; a `ci.yml` seed line each.
- **D16 Documentation, NativeAOT and serving (R7, R58).** CS1591 is already an error under `Codecs/`; a `heic` section
  in `src/Darkraise/Imaging/README.md` equals `ReadmeHeicTests` between `// README:heic` and `// README:end`;
  `HeicChecks.cs` decodes an embedded 2x2-grid file with alpha and depth (a few KB) and checks plane MD5s;
  `SimdChecks.Hevc.cs` covers each D14 kernel; `HeicCodec` joins `CodecChecks.Codecs`; the four pinned counts rise to
  `CheckRegistry.All.Count`. A `heic` row in `serving-memory.json` and `ServingDecoderTable`: since the probe cannot
  encode HEIC, `MemoryProbeTests` gains file-backed variants that read committed probe inputs (a 4032x3024 grid of
  512x512 tiles at each of the four fit sizes the measure uses, written by `heic_generate.py` from HM streams, together
  under 6 MB in `tests/assets/verification/serving/heic-probe/`), so `Measure_serving_memory` writes the row and the
  probe theory and `ServeBudgetTests` check it. The row counts the layer's canvases as well as the HEVC pictures (ruling
  19).
- **Interfaces.** Internal: `HevcDecoder`, `HevcPicture` (for R27 and R61), `HevcCodedImageDecoder`. Public:
  `HeicCodec` with D8's two methods, `HeicAuxiliaryImage`, `HeicAuxiliaryKind`, `DepthRepresentation`.
- **Parallel lanes.** Files this lane and AVIF decode both touch, and how merges stay light:
  - `IO/Containers/HeifMeta.cs`, `HeifItem.cs`, `IsoTrack.cs` and `Imaging/Codecs/Heif/`: not changed on this branch
    (D6, ruling 1). `KnownSignatures.cs`: unchanged. `ImageInfo.cs` and `CicpColour.cs` (AVIF decision 2): read only.
  - `CodecRegistry.CreateDefault` (one line after `AvifCodec`), `CodecRegistryOperationTests` (each lane moves its own
    row), `serving-memory.json` and `ServingDecoderTable` (one row each), `ci.yml` seed lines, `register.json`,
    `THIRD-PARTY-NOTICES.md` (HM and HEVC corpus sections after the AVIF ones), `PortedFileHeaderTests.Ported`,
    `FuzzTargets.All`, `CodecChecks.Codecs`, `ModuleGuardTests`' allowlist, the Imaging README and CLAUDE.md's codec
    sentence: each lane adds its own lines; a conflict is a union of both sides.
  - The four pinned AOT counts: whichever lane merges second sets them to `CheckRegistry.All.Count` after the merge.
- **Out of scope:** RExt 4:2:2 and 4:4:4 and depths above 10 (owner, later), sequences and inter pictures (R61), the
  shared layer, `iovl`, thumbnails and other top-level images, reduced-size and multithreaded decode, encode (R27), WIC.
- **Rules:** CLAUDE.md, `docs/dforge/gates.md`, rulings 1-19 of 2026-12-16, the conformance, fuzz and AOT READMEs.

## Decisions for the owner

1. **Monochrome (4:0:0).** HEVC carries it only in the range-extension profiles, but libheif and other encoders store
   alpha and depth planes that way. Recommended: decode 4:0:0 with no other range-extension tool now, because without
   it many alpha and depth items fail, and its cost is skipping chroma.
2. **Speed (R4).** The asked items leave R4 out, and the spec names libde265 as HEIC's reference. Recommended: no gated
   benchmark row in this epic; phase 9 measures one 12-megapixel 512x512-grid decode against libde265 once and records
   the ratio in the verification report, so a miss is known before M13.
3. **Colour without ICC.** Recommended: reuse the AVIF plan's decision 2 (`CicpColour` and `ImageInfo.Cicp`, reported
   and never applied) if approved there, filled from `colr` or the SPS VUI; otherwise the layer's warning (ruling 5).
4. **Real-device files.** No public phone HEIC with grid, depth and matte is known to carry a licence that permits
   redistribution. Recommended: the owner supplies three to five HEIC files from their own phones (an iPhone portrait
   with depth and matte, an HDR photo with a gain map, an Android HEIC), released for the repository, committed at the
   commit gate; until then, and for public samples, the nightly-only generated set of D13.

5. **Accepted risks.** What this plan cannot remove, each recommended for acceptance: alpha of another size is refused
   where HEIF 6.9.1 asks for resizing, and transforms on a grid tile or an `iden` source are refused where libheif and
   libavif accept them (rulings 11, 17); whether ITU's terms let the JCT-VC streams be committed is unknown until phase
   1, and without them the commit gate rests on HM-made streams; the syntax trace and use counts cover only what the
   four HM patches add; HEVC decode speed against libde265 stays unmeasured until decision 2's measurement; libheif may
   resolve colour otherwise than ruling 5, and the ruling then wins (D13).

## Phases

Each check runs after `git lfs pull --include "tests/assets/verification/conformance/hevc/**,tests/assets/verification/conformance/heic/**,tests/assets/verification/hevc-vectors/**"`
with `DARKRAISE_CONFORMANCE_GATES=commit`, so a pointer file fails instead of skipping; `<f>` is `tools/test.sh
--project core`. Phases 2-9 depend on phase 1. Phase 7 starts only after the shared layer is in `master` (D12); phases
2-6 do not need it. Each phase that creates a `Heic/Hevc/*` folder adds its `ModuleGuardTests` row, and each that
ports from HM adds its headers, `Ported` rows and notices (D4).

### Phase 1: Corpus, vectors and tools (done)
Delivers: asked 7 and the evidence for 1-4 · Changes: `tools/conformance/hevc_build.py`, `hevc_vectors.py`,
`hevc_vectors.cpp`, `hevc_hm_patches/`, `hevc_generate.py`, `heic_generate.py`, `heic_reference.c`, `generate.py`
(`--materialize` of a
`cases.json` directory), `tools/tests/test_hevc_vectors.py`, `test_hevc_generate.py`, `test_heic_generate.py`,
`tests/assets/verification/hevc-vectors/`, `conformance/hevc/`, `conformance/hevc-jctvc/`, `register.json`,
`conformance/README.md`, `tests/Darkraise.Tests/Imaging/Codecs/Heic/HevcCorpusFloorTests.cs`
- Build `HM-18.0` with the four patches, and libheif and libde265 at `metadata_tools.json`'s pins; write the vectors,
  the HM streams with use counts, the malformed streams and the cut JCT-VC streams, reading each licence.
  `heic_generate.py` is built and tool-tested here; its output is committed in phase 7.
- Check: `<f> "FullyQualifiedName~Codecs.Heic.HevcCorpusFloor"` and `python3 tools/tool-tests.py
  tools/tests/test_hevc_vectors.py tools/tests/test_hevc_generate.py tools/tests/test_heic_generate.py`

### Phase 2: Bitstream and parameter sets (done)
Delivers: asked 1, 5 · Changes: `Codecs/Heic/Hevc/Bitstream/`, `Codecs/Heic/HeicCheckpoints.cs`,
`tests/Darkraise.Tests/Imaging/Codecs/Heic/Hevc/`
- NAL units, RBSP, VPS, SPS with VUI and HRD, PPS, slice header, SEI (hash, depth representation), D2's refusals,
  D11's counts and value ranges.
- Check: `<f> "FullyQualifiedName~Heic.Hevc.ParameterSet|FullyQualifiedName~Heic.Hevc.HevcMalformed"`: every stream's
  parameter sets parse to the values `cases.json` records, out-of-scope tools are refused, and each malformed stream
  whose fault lies in a header fails with its expected type.

### Phase 3: Transforms and intra prediction (done)
Delivers: asked 1 · Changes: `Heic/Hevc/Transform/`, `Heic/Hevc/Intra/`
- Dequantization with scaling lists, inverse DCT 4-32, DST 4x4, transform skip and bypass; reference sample
  substitution and filtering, planar, DC and 33 angular modes, chroma mode derivation.
- Check: `<f> "FullyQualifiedName~Heic.Hevc.TransformVector|FullyQualifiedName~Heic.Hevc.IntraVector"`

### Phase 4a: CABAC engine and binarizations (done)
Delivers: asked 1 · Changes: `Heic/Hevc/Entropy/`
- Context initialization tables and per-slice initialization, the arithmetic engine with bypass and terminate bins,
  every binarization (truncated Rice, exp-Golomb of order k, fixed length, the coefficient escape).
- Check: `<f> "FullyQualifiedName~Heic.Hevc.CabacVector"`

### Phase 4b: Coding-tree syntax and reconstruction (done)
Delivers: asked 1 · Changes: `Heic/Hevc/Syntax/`, `HevcDecoder.cs`, `HevcPicture.cs`
- Every intra syntax element, coding quadtree, transform tree, residual coding with sign data hiding, PCM,
  `cu_transquant_bypass`, QP derivation, reconstruction through phase 3's kernels; single slice, single tile.
- Check: `<f> "FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered"`:
  the traced syntax elements and each `unfiltered` stream's picture MD5s match.

### Phase 5: Deblocking and SAO (done)
Delivers: asked 1 · Changes: `Heic/Hevc/Filters/`
- Boundary strength, luma and chroma filters with PPS and slice overrides, PCM and bypass exemptions; SAO band and edge
  with depth scaling and boundary rules.
- Check: `<f> "FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~Heic.Hevc.HevcConformanceFiltered"`

### Phase 6: Picture structure and the conformance sets (done)
Delivers: asked 1, 5 · Changes: `Heic/Hevc/Syntax/`, `Heic/Hevc/Filters/`
- Multiple slices, dependent slice segments, tiles, wavefront entry points and context storage, filtering across slice
  and tile edges by their flags; Main 10 and mixed depths; the malformed streams whose fault lies in slice data.
- Check: `<f> "FullyQualifiedName~Heic.Hevc.HevcConformance|FullyQualifiedName~Heic.Hevc.HevcMalformed"`: every
  `hevc` and `hevc-jctvc` commit-gate case matches or fails as recorded.

### Phase 7: The HEIC codec (after AVIF phase 3, on the wave branch) (done)
Delivers: asked 1-4 · Changes: `Codecs/Heic/HeicCodec.cs`, `HevcCodedImageDecoder.cs`, the D8 public types,
`CodecRegistry.cs`, `tests/Darkraise.Tests/Imaging/Codecs/CodecRegistryOperationTests.cs`,
`Imaging/Serving/ServingDecoderTable.cs`, `tests/assets/verification/serving-memory.json`,
`tests/Darkraise.Tests/Imaging/Serving/MemoryProbeTests.cs`, `serving/heic-probe/`, `conformance/heic/` (and
`heic-device/` when decision 4's files exist), `register.json`, `tests/Darkraise.Tests/Imaging/Codecs/Heic/`
- First D12's precondition; then `hvcC`, the coded-image decoder with VUI colour, Sniff, Identify, Decode, the
  auxiliary API; run `heic_generate.py` and commit `conformance/heic/` with `HeicCorpusFloorTests`; the serving
  row, written once by `DARKRAISE_SERVING_MEMORY_OUT=tests/assets/verification/serving-memory.json <f> "FullyQualifiedName~Serving.MemoryProbeTests.Measure_serving_memory"`.
- Check: `<f> "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"`:
  the plane, grid, colour, composition, auxiliary and region tests, the registry rows and the budget table pass; the
  probe theory's `heic` rows run in the push run's `serving-memory` job.

### Phase 8: SIMD and NativeAOT (done)
Delivers: asked 10 · Changes: `Heic/Hevc/Simd/`, `tests/Darkraise.AotTests/Modules/HeicChecks.cs`,
`SimdChecks.Hevc.cs`, `CodecChecks.cs`, `.github/workflows/portable-tests.yml`, `ci.yml` (the four counts)
- D14's kernels at three widths; the AOT checks.
- Check: `<f> "FullyQualifiedName~Aot|FullyQualifiedName~Heic.Hevc.TransformVector|FullyQualifiedName~Heic.Hevc.IntraVector|FullyQualifiedName~Heic.Hevc.FilterVector"`;
  a local NativeAOT publish of `darkraise-aot` under the memory cap passes `--module Imaging/Codecs/Heic --expect v128`.

### Phase 9: Untrusted input, fuzz, documentation (done)
Delivers: asked 5, 6, 9 · Changes: `tests/Darkraise.Imaging.Testing/Fuzzing/` (two targets),
`tests/assets/verification/fuzz/heic-decode/` and `hevc-stream/`, `register.json`, `ci.yml` (seed lines),
`tests/Darkraise.Tests/Imaging/Codecs/Heic/` (limits, cancellation, threading, peak-input and README tests),
`Imaging/README.md`, CLAUDE.md's codec sentence and module list
- One test per cap and per checkpoint, eight threads decoding one file; decision 2's measurement if approved.
- Check: `<f> "FullyQualifiedName~Heic|FullyQualifiedName~Fuzz|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard"`

## Sessions

One phase per session in phase order, phase 4 as 4a and 4b; any phase may split at a handoff (session 1 most likely
into 1a: HM, patches, vectors, `hevc`; and 1b: `hevc-jctvc`, the HEIF generator). The AVIF plan is built
before this one on the same branch; session 7 still begins with D12's precondition and hands off if it fails. The run
does not push; the owner pushes the wave branch for CI · last session: Verify — each ends with a handoff note (dforge:handoff)

## Acceptance

- A1 (asked 1): every commit-gate `hevc` and `hevc-jctvc` case decodes to its hash, the floor sees each D2 tool used,
  each out-of-scope tool fails as D2 says — `HevcConformance*Tests`, `HevcCorpusFloorTests`, `HevcScopeTests`; every
  promised HEIF case class exists — `HeicCorpusFloorTests`
- A2 (asked 2): alpha items (coded, grid, 4:0:0 under decision 1, limited range, `prem`) give the oracle's planes
  exactly, and composed output equals the layer's rule over them — `HeicPlaneTests`, `HeicCompositionTests` rows
  `*alpha*`
- A3 (asked 3): the assembled planes of every grid (partial last tiles, reversed `dimg`) and `iden` equal libheif's
  hashes, and a region decodes only the tiles it touches — `HeicGridTests`, `HeicRegionTests`
- A4 (asked 4): auxiliary images are listed with the kind, URN, orientation and `DepthRepresentation` libheif records,
  Apple's URNs come out as `Other` unchanged, and each decodes to the oracle's plane hashes at its native depth —
  `HeicAuxiliaryTests`, `HeicPlaneTests` rows `*depth*`
- A5 (asked 5): each malformed stream and file fails with its expected type and stage; each cap refuses one past it
  before the buffer is requested (seen through `AllocationHook`); a cancelled token stops the decode at each named
  checkpoint — `HevcMalformedTests`, `HeicMalformedTests`, `HeicLimitsTests`, `HeicCancellationTests`; gate 7 in Verify
- A6 (asked 6): both targets registered with seeds, their replay rows and peak-input tests pass, each campaign is clean
  and its ledger line committed — gates 5 and 4
- A7 (asked 7): the vectors (transform, intra, CABAC, syntax trace, filters) and every plane comparison are exact —
  `HevcVectorTests`, `HevcSyntaxTraceTests`, `HeicPlaneTests`; gate 5
- A8 (asked 8): `PortedFileHeaderTests` passes with every HM-ported file in its table and HM in the notices — gate 5
- A9 (asked 9): every public member is documented (CS1591) and `ReadmeHeicTests` holds the README sample — gates 5, 8
- A10 (asked 10): the AOT app passes the HEIC and HEVC SIMD checks on linux-x64 in the push run (both builds), and
  `SimdGuardTests` and `ModuleGuardTests` pass — gate 5; the four-platform matrix at the M8 close — gate 10
- A11 (asked 1, 7, nightly): if ITU's terms keep `hevc-jctvc` out of the commit gate, its generated set decodes to every
  hash in the nightly corpus leg — `HevcConformanceJctvcTests` in step `Conformance tests (every gate)`; gate 6
- A12 (asked 1-4, serving): the `heic` serving row is measured from the probe inputs and holds — `ServeBudgetTests` and
  the `heic` rows of `MemoryProbeTests` in the `serving-memory` job; gate 5

## Gates

- Branch contains master, no new project, conformance pending, ratchet held (gates 1, 2, 3, 12) — budget 1 s each
- Push run green (gate 5, with gates 15 and 16, the `serving-memory` job and gate 13's scene jobs): `tools/ci-wait.sh
  --event push` — 900 s; on CI
- Scene budgets (gate 13, called in by `ci.yml`): its command in `gates.md` — 720 s
- Untrusted input and documentation (gates 7, 8): judged in Verify by an Opus reviewer that did not build the epic —
  no command
- Fuzz floor (gate 4): 61-minute campaigns, batched in the nightly, for every ledger line the branch voids: the new
  `heic-decode` and `hevc-stream`; `serving` (it hashes `Imaging/Codecs` and `Imaging/Serving`); and those voided by the
  shared layer the branch takes from `master` (`isobmff`, `metadata-read` and any other the AVIF plan lists), unless
  `master` already holds their new lines. Each taken with `tools/fuzz/run.py take` and committed, then `python3
  tools/gates/fuzz_floor.py` — 4,500 s
- Full corpus and sweep green (gates 6, 14): a `nightly.yml` run dispatched on the branch at its head — 5,400 s; gate
  14's own check 5 s
- Review: Opus only in Verify; Fable reviews once at the M8 close (rescope 2026-12-14)
- Known: none recorded before the work

## Log

- 2026-12-16, plan: the panel (five lenses) and the Opus judge confirmed 26 findings, all fixed: the shared HEIF layer,
  the container fixes and the carried finding moved to the AVIF lane (rulings 1-9); libheif and libde265 became plane
  oracles; the corpus split into `hevc`, `hevc-jctvc`, `heic` and `heic-device`; CABAC and syntax vectors, malformed
  streams, use counts, the serving row and owner decision 4 were added.
- 2026-12-16, plan, round 2 (design, verification): 6 findings fixed under rulings 10-16 (`hvcC` bytes from the layer,
  unscaled auxiliary samples, shown-frame counting, the precondition commit, plane hashes with libheif's grid planes and
  resolved colour, file-backed serving probe inputs, the nightly JCT-VC acceptance line).
- 2026-12-16, plan, final round (design, feasibility), applied without judging: rulings 17-19 (alpha transforms,
  understood properties, one budget per call, canvases in the serving row); `HM-18.0` with four pinned patches; phase
  4 split into 4a and 4b; D8 aligned with AVIF C6 and C9; the sniff declines an AVIF major brand; decision 5 lists the
  accepted risks.
- 2026-12-17, phase 1 (build): `HM-18.0` is pinned by its GitLab archive (commit `fb4486d5`, SHA-256 `e4ca8288…`, the
  same on two downloads) in `conformance/hevc/source.json`. GCC 14 stops HM's `-Werror` build on four warning classes in
  HM's own code; `source.json` keeps them warnings (`cxxflags`).
- 2026-12-17, phase 1 (build): the syntax trace is patch 1's own uniform line, `@ <name> <x> <y> <values>` at the luma
  position of the CTB, CU or TU, written beside ENC_DEC_TRACE's header lines into the file `DARKRAISE_HM_TRACE` names;
  HM's free-form CABAC trace lines stay off (`g_bEncDecTraceEnable` false), since they print elements without values.
  The trace also carries `cbf`, `split_cu_flag`, `split_transform_flag`, `IntraPredModeY` and each TU's coefficients,
  which `HevcSyntaxTraceTests` needs. Patch 2's counts go to `DARKRAISE_HM_COUNTS` as one JSON line per picture.
- 2026-12-17, phase 1 (build), deviation from D13: "a last position outside its block" cannot be coded, because the
  prefix's truncated-unary maximum and the suffix length bound the position inside the block at every size. Patch 3's
  fourth fault is instead `coeff-range`, a `coeff_abs_level_remaining` raised by 40000 so the level leaves the 16-bit
  range H.265 requires; the other three are as D13 writes them (`early-end`, `qp-delta`, `escape-prefix`). Each was
  checked to change the decoded picture or stop HM's decoder.
- 2026-12-17, phase 1 (build): the vector kernels are `transform`, `dequant`, `intra`, `deblock-luma`,
  `deblock-chroma`, `sao`, `cabac-init`, `cabac` and `binarization` (unary-max, exp-golomb, coeff-remain,
  last-position); each runs HM's own functions, and the CABAC and binarization kernels fail unless HM's decoder reads
  back what its encoder wrote. The deblocking decisions are xEdgeFilterLuma's and xEdgeFilterChroma's lines copied
  unchanged around HM's own edge functions. Intra reference-sample smoothing is inline in
  `TComPattern::initIntraPatternChType` and has no kernel; the conformance streams cover it.
- 2026-12-17, phase 1 (build): libheif is built without PNG, JPEG or TIFF input, so the build takes nothing from the
  host; `heif-enc`'s alpha files (D13) need an alpha source format, decided when `heic_generate.py` is written.
- 2026-12-17, phase 1 (build): the syntax-trace vectors are a tenth kernel of `hevc_vectors.py`, `syntax-trace`, made
  like `av1-headers`: it traces the first N CTUs of each `conformance/hevc` case whose `cases.json` row carries
  `"trace": N` and keys each record by the case's SHA-256, so `hevc_generate.py` chooses the traced streams and
  `syntax-trace.json` is written in the commit that adds the corpus. `hevc-vectors/` is in Git LFS at the commit gate
  (`verification.hevc-vectors`, R5), as this plan's checks pull it; the nine harness kernels are 4.9 MB.
- 2026-12-17, phase 1 (build): `hevc_generate.py` writes `conformance/hevc` (100 streams, 250 KB, 10 s once the
  references are built; byte cap 4 MiB). Decode cases are HM intra streams from Kodak crops converted exactly to
  BT.601 limited range at each depth, one picture each (an image item is one picture); each is kept only when HM
  checks its hash SEI and `dec265`'s output equals HM's. A row records the trace's parameter sets and slice headers
  under HM's element names (HM traces `pcm_loop_filter_disable_flag`), the hash SEI, the MD5s of the cropped output
  planes as 16-bit little-endian samples, and `uses` (patch 2's counts with the header-level tools). Forcing tools:
  PCM wins on seeded noise at QP 4; transform skip on a seeded two-colour glyph pattern; bypass by
  `CUTransquantBypassFlagForce`, and mixed bypass and lossy CUs by `CostMode=mixed_lossless_lossy` at QP 8 with
  deblocking offsets +6 so the filter still runs. Tile cases keep Main's 256x64 minimum tile (HM asserts it).
- 2026-12-17, phase 1 (build): malformed streams rewrite one header element at the bit offset the trace gives (each
  traced element's code length summed, checked against the RBSP), rebuild the trailing bits or the slice header's
  alignment, and escape again; rewriting with the old values must give the base stream back, and HM's trace of every
  rewritten stream reads the new value. `fault` names the element, its old and new value; the expected stage names
  the NAL unit at fault (`nal`, `vps`, `sps`, `pps`, `sei`, `slice-header`, `slice-data`). Deviations from D11's list:
  the SAO offsets and band position, and `num_extra_slice_header_bits`, have no malformed case, since their codes
  cannot leave the range (`num_extra_slice_header_bits` is u(3) and a decoder accepts every value); instead two
  decode cases rewrite HM streams with two extra slice header bits and with a slice header extension. `dec265`
  accepts four malformed streams HM rejects (forbidden bit, SEI size, P slice, entry point past the data); the
  expected outcomes are D11's, never an oracle's.
- 2026-12-17, phase 1 (build): unsupported streams are HM's 4:2:2, 4:4:4, 12-bit and implicit-RDPCM encodes, each
  checked by HM's hash, and Main streams with the multilayer, 3D, SCC or PPS range-extension flag set; HM-18 reads the
  SPS flags after `sps_multilayer_extension_flag` as `sps_extension_6bits`, whose first two bits later editions name
  `sps_3d_extension_flag` and `sps_scc_extension_flag`.
- 2026-12-17, phase 1 (build): ITU's terms keep `hevc-jctvc` out of the commit gate. H.265.1 makes the bitstreams an
  electronic attachment of the Recommendation, whose notice reads "All rights reserved. No part of this publication
  may be reproduced, by any means whatsoever, without the prior written permission of ITU"; the zips carry no other
  licence. So the set is `storage: generated`, gate `nightly` (acceptance A11), as `avif-decode-full`: only
  `source.json` and `cases.json` are committed. `tools/conformance/hevc_jctvc_generate.py` (its own file beside
  `hevc_generate.py`) pins all 147 HEVC_v1 zips by SHA-256 in `tools/conformance/hevc_jctvc.json` (`--pin`), and
  `--materialize` fetches each row's zip (eight at a time: ITU serves about 430 KB/s per connection) and cuts it
  again in Python, with no reference decoder.
- 2026-12-17, phase 1 (build): the cut keeps every VPS, SPS, PPS, end of sequence and end of bitstream NAL unit and
  every access unit whose slice segments are all I (dependent segments take their slice's type), and drops reserved
  VCL types. Generation checks that HM's decode of the whole stream equals the zip's own MD5 of the YUV, that HM checks
  each kept picture's hash SEI in the cut, and that each kept picture's samples equal the whole decode's (by HM's
  output order, or, for a stream of one geometry whose output that order does not model, by matching one of HM's
  frames). A row lists the kept pictures in decoding order with the hash SEI (MD5, CRC or checksum, or null) and the
  output plane MD5s (null for `pic_output_flag` 0). Zips the checks refuse go to `source.json`'s `excluded`: on the
  last trial NUT_A (HM asserts on the cut's leading pictures), BUMPING_A, HRD_A and NoOutPrior_A.
- 2026-12-17, phase 1 (build): `heic_generate.py` builds its files with `avif_decode_generate.Heif` around HM streams,
  plus libheif-written files: `heif-enc` from a Y4M picture, and `heic_reference encode` for alpha, since `heif-enc`
  here reads no input format with alpha (same libheif and x265 encoder, one thread). `heic_reference facts` decodes with
  `output_image_nclx_profile_passthrough`, because otherwise libheif converts the samples to full-range sRGB. An
  auxiliary's own `clap`, `irot` and `imir` are recorded raw (`transforms`) for the tests to put through the layer's
  rule. libheif resolves a stream with neither `colr` nor VUI colour to matrix 2 where ruling 5 gives BT.601, and
  decodes seven files the rulings refuse; each is a `difference` in `source.json`. The serving probe inputs (D16) are
  left to phase 7.
- 2026-12-17, phase 1 (build): the full `hevc_jctvc_generate.py --out` run after the last fixes took 12 minutes with
  the zips cached: 140 rows (129 `main`, 11 `main10`), 413 kept pictures, 15.8 MB of cut streams (not committed), and
  seven zips excluded. Beyond NUT_A, BUMPING_A, HRD_A and NoOutPrior_A, three cuts fail where the whole stream passes:
  RPS_D_ericsson_6 keeps intra TRAIL pictures whose reference picture set names pictures the cut removed, and HM
  inserts a lost picture (POC 80) and outputs it; RPS_E_qualcomm_5's cut trips HM's `checkCRA` assertion on a long-term
  reference the cut removed; RAP_B_Bossen_2's cut keeps two CRAs around an end of sequence and HM decodes three of its
  four pictures. A cut that kept a picture only when its RPS's current entries are all kept would admit the first two;
  that needs the slice header's RPS parsed, and is left undone. `generate.py hevc-jctvc` dispatches `--materialize`
  to the generator, needs HM's tools for a regeneration and reads no committed input.
- 2026-12-17, after phase 1: the HM section of `THIRD-PARTY-NOTICES.md` is added now rather than with the first port
  (D4), because `hevc_hm_patches/` and `hevc_vectors.cpp` already redistribute HM's lines and its BSD licence asks
  that the notice go with them. Its link `https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0` is the origin each
  ported file's header names; a phase that ports adds its files to the section's first paragraph.
- 2026-12-17, phase 2 (build): the header parsers take an optional `HevcSyntaxTrace` that records each element under
  HM's trace name, so `ParameterSetTests` compares every parameter set and slice segment header with `cases.json`
  element by element in order; the 43 reserved bits of `profile_tier_level` are read in HM's groups for that reason
  alone (a decoder ignores them). Annex B splitting lives in the tests: HEIF carries length-prefixed units.
- 2026-12-17, phase 2 (build): a PPS is checked against the SPS it names and keeps it. It is read when it arrives if
  that SPS is there, so a PPS fault fails at the PPS; one sent before its SPS (legal, 7.4.2.4.2; `VPSSPSPPS_A` and
  `RPS_C` of `hevc-jctvc` do it) is read when a slice segment first activates it. So `malformed-pps-sps-missing`,
  whose SPS never comes, fails at the slice segment header: its expected stage moved from `pps` to `slice-header` in
  `hevc_generate.py` and `cases.json` (the stream is unchanged). Slice segments of one picture must name the same PPS
  id. The picture size is capped at 16,888 luma samples per side (A.4.1, level
  6.2) when the SPS is read, which keeps every derived count in `int`; `DecodeLimits.CheckImage` stays with the plane
  allocation (phases 4b and 6).
- 2026-12-17, phase 2 (build): SEI messages are read while `more_rbsp_data()` holds, with no trailing-bits check,
  because the depth SEI libheif reads from an `auxC` (and `heic_generate.py` writes) ends inside its payload; a depth
  element with the reserved exponent 127 is malformed. `HevcScopeTests` (D2's refusals, A1) and `HevcSeiTests` run
  beside the phase check's two classes; `ParameterSetTests` also reads the headers of every `hevc-jctvc` stream
  (nightly, skipped unless materialized), run here on the 140 streams cut from the cached zips.
- 2026-12-17, phase 3 (build): `Hevc/Transform/` holds `HevcInverseTransform` (DCT 4-32, DST, transform skip),
  `HevcDequantizer`, `HevcScalingFactors` and `HevcScan`; `Hevc/Intra/` holds `HevcIntraReferences` and
  `HevcIntraPredictor`. The DCT keeps one 32x32 matrix built from the 31 magnitudes of 8.6.4.2's transMatrix, and one recursive
  even/odd butterfly replaces HM's four unrolled ones: every partial sum stays below 2^27, so the integers are HM's.
  Residuals are `int` clipped to 16 bits (HM's `Pel`); predictions are written as `ushort` at a stride, so phase 4b
  can predict into the picture plane. The dequantizer keeps HM's input clip (the widest level whose 32-bit product
  cannot overflow) rather than 8.6.3's wide arithmetic. `cu_transquant_bypass` is a copy of the levels, done in
  phase 4b's reconstruction; so is the choice HM's `getUseScalingList` makes, that a 4x4 transform-skip block still
  uses its scaling list in Main. `HevcScan` has only the up-right diagonal; phase 4b adds the horizontal and vertical
  scans.
- 2026-12-17, phase 3 (build): the reference samples are one line of 4N+1 (bottom of the left column up to the
  corner, then along the top), the order in which 8.4.4.2.2 substitutes and 8.4.4.2.3 filters. Substitution is
  written from 8.4.4.2.2 per sample, because HM's `fillReferenceSamples` works on its partition units; phase 4b gives
  one availability flag per sample. `intra.json` feeds unfiltered references to the predictors, so substitution,
  the filter decision, the [1 2 1] and strong filters and Table 8-2 are checked by `IntraVectorTests` against values
  worked out from H.265; the `strong-intra-smoothing` conformance streams cover them end to end in phase 4b.
- 2026-12-17, phase 4a (build): `Hevc/Entropy/` holds `HevcCabacDecoder` (HM's `TDecBinCABAC` with its LPS,
  renormalization and state-transition tables; a context is HM's state byte, pStateIdx << 1 | valMps), `HevcContexts`
  (initialization and the context tables) and `HevcBinarization` (truncated unary, k-th order Exp-Golomb,
  `coeff_abs_level_remaining` and the last significant position; a fixed-length code is `DecodeBypassBins`). The
  engine reads a `byte[]` between an offset and an end, so phase 4b starts it per substream at the entry points and
  after PCM samples; a read past the end is malformed, and `Finish` after a terminating bin of 1 refuses a last byte
  without HM's stop-bit pattern (HM asserts it) and gives the position the next data starts at. HM's aligned bypass
  path (`cabac_bypass_alignment`, a range extension) is not ported: at range 256 the general path gives the same bins.
- 2026-12-17, phase 4a (build): `HevcContexts` keeps only each table's I-slice row (D2), laid out as HM's `TDecSbac`
  lays out its context buffers, unused entries included (169 contexts, among them the range extensions' fifth chroma
  cbf and transform-skip significance contexts), so phase 4b uses HM's indexes unchanged. Elements an intra slice never
  sends (skip, merge, prediction mode, motion, `rqt_root_cbf`, the range extensions' RDPCM, cross-component and chroma
  QP adjustment) have no block. The binarization vectors check the `INIT_LAST` row through `HevcContexts.Initialize`;
  the other rows are checked end to end by phase 4b's syntax traces.
- 2026-12-17, phase 4a (build): HM's prefix loops have no bound; here a `coeff_abs_level_remaining` prefix of more than
  17 ones is malformed, since 7.4.9.11 keeps TransCoeffLevel within 16 bits and 18 ones start above 32767 at any Rice
  parameter (`binarization.json` reaches 17), and an Exp-Golomb prefix that would leave 31 bits is malformed. So the
  `escape-prefix` fault (33 ones) fails in the binarization; the `coeff-range` fault (a value raised by 40000) does so
  only at Rice parameter 0, and otherwise reaches phase 4b's 16-bit level check. Check: `DARKRAISE_CONFORMANCE_GATES=commit <f>
  "FullyQualifiedName~Heic.Hevc.CabacVector|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests"`:
  680 of 681 passed, all 256 `cabac-init`, 160 `cabac` and 240 `binarization` cases and their coverage and malformed
  facts; the failure is `Models/Editing`'s missing AOT check from `master` (handoff). `<f> "FullyQualifiedName~Heic"`
  under the commit gate: 2,021 passed, 140 jctvc rows skipped; `tools/warnings.sh core Imaging/Codecs/Heic/`: 0.
- 2026-12-17, phase 4b (build): `Hevc/Syntax/` holds `HevcPictureDecoder` (HM's TDecSlice, TDecCu, TDecEntropy and
  TDecSbac CU layer, with `getIntraDirPredictor`, `getCtxSplitFlag` and the QP prediction of `TComDataCU`),
  `HevcResidualCoding` (`parseCoeffNxN` with its context derivations) and `HevcSao` (`parseSAOBlkParam`; the parameters
  are kept per CTB for phase 5), plus `HevcCtuTrace`, whose lines are patch 1's. Each transform block is predicted and
  reconstructed as soon as it is read, where HM reads a whole CTU first: both run in z-order and intra prediction reads
  only earlier blocks, so the samples are HM's. Per 4x4 luma unit the decoder keeps the coding-tree depth, the luma
  mode (DC for a PCM CU, which 8.4.2 reads as DC), QpY, the PCM and bypass flags and the slice that reconstructed it;
  left and above neighbours (MPM, split context, QP) are checked by CTB slice, reference samples by that marker, so a
  4:2:0 chroma block read at blkIdx 3 never sees a later block. qPY_PREV is a running value reset at each independent
  slice. `HevcScan` gained the horizontal and vertical scans; a CU's PCM samples are read from the byte `Finish` leaves
  and the engine restarts after them. A level outside 16 bits is malformed (the `coeff-range` fault above Rice 0).
- 2026-12-17, phase 4b (build): `HevcDecoder` (`AcceptParameterSets`, `DecodePicture` over NAL units in decoding
  order, `DecodeSample` over a length-prefixed HEIF sample; `Limits`, `Charge` and a `Trace` seam as `Av1Decoder`
  has) and `HevcPicture` (planes at the coded size, depths, the conformance window unapplied, the hash SEI) decode one
  picture of independent slice segments; a dependent segment, tiles or WPP are refused with
  `UnsupportedFormatException` until phase 6 replaces the refusal. `heic.ctu-row` is checked at each CTU row's first
  CTB. Check: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered"`:
  27 passed (the seven traces equal HM's line by line, every traced element kind compared, and all 19 `unfiltered`
  streams equal their hash SEI and output MD5s); with `FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests`:
  2,064 passed, 140 jctvc rows skipped, 1 failed (`Models/Editing`'s missing AOT check from `master`); `tools/warnings.sh
  core Imaging/Codecs/Heic/`: 0. Code: `620c91064`.
- 2026-12-17, after phase 4b (security review): a PPS or SPS sent again between a picture's slice segments made the
  next segment parse against other parameters than the picture's maps, and a slice address past the old CTB count
  threw `IndexOutOfRangeException`. `HevcPictureDecoder.Decode` now refuses a segment whose PPS is not the picture's
  with `MalformedFileException`, an identical re-sent copy included (7.4.2.4.2 allows that copy; if a `hevc-jctvc`
  stream sends one inside a picture, phase 6 compares the sets' contents instead).
  `HevcMalformedTests.Parameter_sets_sent_again_inside_a_picture_are_malformed` builds the stream from two corpus
  cases. Check: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Heic.Hevc.HevcMalformed|FullyQualifiedName~Heic.Hevc.HevcSyntaxTrace|FullyQualifiedName~Heic.Hevc.HevcConformanceUnfiltered"`:
  72 passed. Code: `f6858220d`.
- 2026-12-17, phase 5 (build): `Hevc/Filters/` holds `HevcDeblocking` (HM's `TComLoopFilter`: `Beta`, `Tc`,
  `ChromaQp`, `FilterLuma` with `xEdgeFilterLuma`'s decisions, `FilterChroma`, and `Deblock`, every vertical edge of
  the picture and then every horizontal one) and `HevcSaoFilter` (HM's `offsetBlock` line for line, sign buffers
  included, and `Apply`, which offsets each CTB from a copy of the deblocked planes with
  `deriveLoopFilterBoundaryAvailibility`'s neighbours and then restores PCM-under-`pcm_loop_filter_disabled_flag` and
  bypass samples, as `xPCMRestoration`). The picture is intra, so every filtered edge has bS 2 and no cbf or edge
  strength map is kept: `HevcPictureDecoder` marks a left-edge and a top-edge bit per 4x4 unit at each CU and TU, and
  keeps each CTB's slice header; an edge is filtered on the 8x8 grid (4:2:0 chroma every 16 luma samples) unless q0's
  slice disables deblocking or the edge is a slice boundary q0's slice does not filter across, with q0's slice offsets
  and the PPS chroma QP offsets, as HM does. The SAO copy of the planes is charged with the picture when the SPS
  enables SAO. `heic.filter-row` (`HeicCheckpoint.FilterRow`) is checked per CTU row in each deblocking pass and in
  SAO; tiles stay refused, so phase 6 adds `loop_filter_across_tiles_enabled_flag` to both filters' neighbour tests.
  The commit corpus has no `filtered` stream with several slices or with SAO beside PCM or bypass; a scratch run (not
  kept) of the 140 materialized `hevc-jctvc` streams through `DecodePicture`, access unit by access unit, matched HM's
  output MD5s for every one of the 106 without dependent segments, tiles or WPP (DBLK_A-C, SAO_A and C-H, SAODBLK_A,
  SLICES_A, ipcm_A-E, LS_A-B among them); phase 6's jctvc test makes that a kept check. Check:
  `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~Heic.Hevc.HevcConformanceFiltered"`:
  2,237 passed (the 2,200 kernel vectors, each deblocking one also transposed across a horizontal edge, the table and
  coverage checks, the 12 `filtered` streams' hash SEI and output MD5s, the `filter-row` cadence); with the phase 4b
  and malformed sets added: 2,309 passed; with `FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Notices`:
  4,305 passed, 140 jctvc rows skipped, 1 failed (`Models/Editing`'s missing AOT check from `master`); `tools/warnings.sh
  core Imaging/Codecs/Heic/`: 0. Code: `f4fcdef77`.
- 2026-12-17, phase 6 (build): `HevcPictureDecoder` walks CTBs in tile scan (`CtbAddrTsToRs` and `TileId` built from
  the PPS's boundaries) and reads each tile, and each tile's CTB row under wavefronts, from its own substream: the entry
  points count NAL unit bytes, so `HevcNalUnit.SubstreamStarts` maps them past the removed emulation prevention bytes
  to RBSP offsets, and the engine and the PCM bound stop at the substream's end. A substream beyond the entry points is
  malformed, and so is an `end_of_subset_one_bit` of 0; fewer substreams than entry points are accepted, as HM does.
  Contexts follow HM's `decompressSlice`, not a reading of 9.3.1 alone: a dependent segment restores the contexts the
  previous segment ended with unless it starts a tile, or a tile row under wavefronts in a tile one CTB wide; a row's
  first CTB takes the contexts stored after the second CTB of the row above when that CTB is in the slice and tile.
  qPY_PREV restarts at SliceQpY per slice, tile and wavefront row (HM's `getLastCodedQP`). Availability (6.4.1) is a
  region number per CTB and per reconstructed 4x4 unit, one per slice within a tile, since both take consecutive CTBs in
  tile scan. SAO merges follow 7.3.8.3 (raster address against SliceAddrRs, same tile). `CtbSlice` now holds the
  slice's tile scan address, so SAO's later-slice rule is HM's `deriveLoopFilterBoundaryAvailibility` with tiles; both
  filters skip tile edges when `loop_filter_across_tiles_enabled_flag` is 0, and `HevcSaoFilter`'s origin header names
  `TComPicSym.cpp`. `heic.ctu-row` is checked at each CTU row of each tile. Main 10 and unequal depths needed no change:
  the 10-bit `hevc` rows and the 11 Main 10 `hevc-jctvc` rows, `TSUNEQBD_A_MAIN10` among them, decode. No `hevc-jctvc`
  stream re-sends a parameter set inside a picture, so phase 4b's refusal stands. Tests: `HevcConformanceStructureTests`
  (the 13 `structure` streams), `HevcMalformedTests.A_slice_data_fault_fails_with_its_type` (the four slice-data faults,
  every header read first) and `HevcConformanceJctvcTests` (A11: each `hevc-jctvc` stream split into access units by
  `HevcStreams.AccessUnits` and decoded through one decoder; each kept picture's parsed hash SEI equals the row, its
  samples give that MD5, CRC or checksum (D.3.19, HM's `calcCRC` and `calcChecksum`), and its output planes HM's MD5s).
  Check: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Heic.Hevc.HevcConformance|FullyQualifiedName~Heic.Hevc.HevcMalformed"`:
  94 passed, 140 jctvc rows skipped; with no gate named, `<f> "FullyQualifiedName~Heic.Hevc.HevcConformanceJctvc"` on the
  materialized cases: 140 passed (413 pictures); with `FullyQualifiedName~Heic|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Notices`
  under the commit gate: 4,322 passed, 280 jctvc rows skipped, 1 failed (`Models/Editing`'s missing AOT check from
  `master`); `tools/warnings.sh core Imaging/Codecs/Heic/`: 0. Code: `be2fd2830`.
- 2026-12-18, phase 7 (build): D12's precondition held (`058cf3c03` is an ancestor of HEAD, `HeifLayerContractTests`
  23 passed); no `heif-layer:` commit was needed. `HevcConfiguration` reads the `hvcC` record (a record shorter than its
  23 fixed bytes, an array or NAL unit past its end, or no SPS is malformed: a HEIF image item carries its SPS there).
  `HevcCodedImageDecoder.ReadHeader` reads the parameter sets and the item's slice headers up to the first slice
  segment (`HevcDecoder.ReadActiveSps`), so the header is the active SPS's, cropped to its conformance window, with
  the VUI's colour (D5); `Decode` charges the picture, its maps and the SAO copy through `HevcDecoder.Charge`, copies the
  cropped planes into budget buffers (reused for same-size tiles through `HeifDecodeBudget.Release`) and refunds the
  picture. The decoder's own picture arrays are not reused across tiles: they are refunded per tile, so the budget
  holds one tile's working set at a time. An auxiliary image's depth for `GetAuxiliaryImages` is its `hvcC`'s SPS
  depth (`HevcCodedImageDecoder.LumaDepth`), so the listing reads no item data and the layer's private header cache
  stays untouched. `DecodeAuxiliary` reports the range as `ImageInfo.Cicp` with code points 2 (unspecified); the
  request's region and target size are ignored for an auxiliary. `Encode` throws `NotSupportedException` (D9: decode
  only). `DepthRepresentation` also carries `DisparityReferenceViewId`, which the SEI holds and the corpus records.
- 2026-12-18, phase 7 (build): `heic_generate.py --out` wrote `conformance/heic` (44 cases, 2.09 MB, 32 rows with a
  `difference` from libheif) and two runs gave identical bytes; `generate.py heic` dispatches it. D16's probe inputs
  are `heic_generate.py --probe-out`: one 512x512 HM tile of kodim23 at QP 37 repeated across grids at the measure's
  four quarter sizes of 4032x3024 (388 KB, identical over two runs), committed in `serving/heic-probe/` (asset
  `serving.heic-probe`, LFS, gate `commit`). The `heif` row of `CodecRegistryOperationTests` is dropped, as AVIF dropped
  its row, and `CodecRegistryResolutionTests.CreateDefault_HoldsTheBuiltIns` lists `HeicCodec`.
- 2026-12-18, phase 7 split at the handoff budget: 7a (`50649c89d`) holds the codec, corpus, tests and probe inputs.
  Check: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistry|FullyQualifiedName~Serving.ServeBudgetTests"`:
  4,553 passed, 285 skipped (jctvc rows, Release-only budget rows), 1 failed (`Detect_IsContentOnlyAndAsksOnlyDecoders`,
  the AVIF epic's, handoff 30); `tools/warnings.sh core Imaging/Codecs/Heic/`: 0; tool tests `test_heic_generate.py`
  (23), `test_conformance_generate.py`, `test_conformance_values.py`, `test_lfs_pointers.py`, `test_workflows.py`: 0
  failed. 7b: the `heic` serving row (measure, `serving-memory.json`, `ServingDecoderTable`) and `HeicCodec` in
  `CodecChecks.Codecs`, without which `ModuleGuardTests.Every_codec_in_core_is_checked` fails.
- 2026-12-18, phase 7b (build): the serving measure first failed with `UnknownPool` on the 2016 and 3024 grids:
  `HeifMeta.ReadInfos` lists the `infe` boxes with LINQ, whose builder rents from `ArrayPool<IsoBox>.Shared` past
  eight items (12 and more tiles), a pool the live-bytes meter had not learned. The meter now learns it, as it learns
  the PNG form list's pool; the HEIF layer is unchanged, so no `heif-layer:` commit. The measure then gave `heic`
  fixed 0, row multiple 5, divisor 1 (peaks 4.69, 11.59 and 23.10 MB at widths 1008, 2016 and 3024); only that row was
  copied into `serving-memory.json` (the same run moved `webp` to a row multiple of 24, noise left out) and into
  `ServingDecoderTable`. `HeicCodec` joined `CodecChecks.Codecs` and the registry check's built-ins, and the guard's
  list of codecs without checks of their own; its own AOT checks are phase 8's. Checks:
  `<f> "FullyQualifiedName~Serving.MemoryProbeTests|FullyQualifiedName~Serving.ServeBudgetTests|FullyQualifiedName~Aot.ModuleGuardTests|FullyQualifiedName~Aot.CheckRegistryTests"`:
  220 passed, 6 skipped, 1 failed (`Models/Editing`'s missing AOT check from `master`); `-c Release ServeBudgetTests`:
  15 passed; `ServeRobustnessTests` alone: 24 passed (the wide run's `Cancel_within_100ms` failure was load).
- 2026-12-18, phase 7 done. Check: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"`:
  4,512 passed, 285 skipped, 0 failed. Code: `50649c89d` and the phase's closing commit.
- 2026-12-18, phase 8 (build): D14's kernels are in `Heic/Hevc/Simd`, dispatched on `HevcSimd.Width` (forced per
  thread, as `Av1Simd`): `HevcTransformSimd.Pass` (one inverse DCT pass at 8 to 32; the vector paths sum M_n[i][k] times
  each non-zero input, exact because every partial sum stays below 2^27; the 4-point DCT and the DST stay HM's
  butterflies), `HevcIntraSimd.Planar` and `.Angular` (the interpolated rows; a horizontal mode's rows are written to a
  block and transposed; the boundary filters stay scalar) and `HevcSaoSimd.Band` and `.Edge` (one row each, on 16-bit
  lanes, scalar above 14 bits). `OffsetBlock` now calls one kernel per row over HM's own row and column ranges: each sign
  HM carries from row to row is sign(c - n) of the same two source samples, so a row needs only the source (every caller
  passes separate source and result buffers). 128-bit paths take blocks from 8 samples wide, 256-bit from 16, narrower
  blocks the next narrower path. `TransformVectorTests`, `IntraVectorTests` and `FilterVectorTests`' SAO theory run
  each HM vector at all three widths. AOT: `SimdChecks.Hevc.cs` (five checks, module `Imaging/Codecs/Heic/Hevc/Simd`)
  and `HeicChecks.cs` (three, module `Imaging/Codecs/Heic`); the module guard's `Heic` and `Heic/Hevc` entries are
  gone, the stage folders keep theirs; the pinned counts are 194 in `CheckRegistryTests` and the four workflow lines.
  D16 names one embedded 2x2-grid file with alpha and depth; no corpus case is both, so `HeicSamples` embeds three
  cases instead, byte for byte (`HeicSampleTests`): `alpha-grid` (2x2 grid, alpha grid), `alpha-depth` (alpha and
  depth items) and `single-10bit`, every coded item's planes compared with the MD5s of `cases.json` at each width.
  `ModuleGuardTests.Every_codec_in_core_is_checked` keeps `HeicCodec` in its expected list, as it keeps `AvifCodec`:
  that list is computed against the four codecs with file checks in `CodecChecks`, not against `HeicChecks`.
- 2026-12-18, phase 8 done. Check: `<f> "FullyQualifiedName~Aot|FullyQualifiedName~Heic.Hevc.TransformVector|FullyQualifiedName~Heic.Hevc.IntraVector|FullyQualifiedName~Heic.Hevc.FilterVector|FullyQualifiedName~HeicSample|FullyQualifiedName~PortedFileHeader"`:
  3,722 passed, 1 failed (`Every_module_folder_has_a_check`: `Models/Editing`, from `master`); a NativeAOT publish
  under the memory cap passes `--module Imaging/Codecs/Heic --expect v128` (8 passed) and the whole app with
  `--minimum-expected-checks 194` (194 passed). Also: `DARKRAISE_CONFORMANCE_GATES=commit <f> "FullyQualifiedName~Codecs.Heic|FullyQualifiedName~CodecRegistryOperation|FullyQualifiedName~Serving.ServeBudgetTests"`:
  4,515 passed, 285 skipped, 0 failed; `DARKRAISE_CONFORMANCE_GATES=nightly <f> "FullyQualifiedName~HevcConformanceJctvc"`:
  140 passed (this host decodes at 256 bits); `tools/warnings.sh core Imaging/Codecs/Heic/`: 0; tool tests
  `test_workflows.py`, `test_register_sweep_3_acceptance.py`, `test_testing_framework_acceptance.py`: 107, 0 failed.
- 2026-12-18 · phase 9 · Owner choice 1 (selector: length size and picture count): D15 gives `fuzz.hevc-stream` "a selector byte for depth and size", and the HEVC decoder takes no depth or size setting — because what a run can vary beyond the units is the NAL length's size (hvcC's 1, 2 or 4 bytes) and how many pictures it decodes, so `selector % 3` is the length size (4, 2, 1) and `(selector / 3) % 2` one picture (as an item) or up to four through one decoder; not a bit-depth or picture-size limit per run, which the limits already fix; affects asked 6, phase 9, `HevcStreamTarget.cs`, the fuzz README
- 2026-12-18, phase 9 (build): `heic-decode` reads the whole input as the file (no selector, so `run.py` writes its seeds
  unchanged): Identify, Decode, the top-left quarter, `GetAuxiliaryImages` and `DecodeAuxiliary` of the first four,
  each into its own `ContractSink`; a disagreement with Identify (size, format) or with the listing (size after the
  clean aperture, bit depth) is a contract failure. Its limits are D15's three and the defaults; its seeds are the
  `conformance/heic` cases through `ci.yml` (LFS include `conformance.heic`) and `fuzz-worst.heic`, its `corpus/` every
  `heic` case (all under 4 KiB). `hevc-stream`'s seeds are every `conformance/hevc` case (100, malformed and
  unsupported ones included) as 4-byte-length units behind selector 3, committed in its store so its campaign fetches no
  LFS object; `corpus/` the 90 of at most 4,096 bytes. The peak inputs were written by a scratch script over
  `heic_generate`'s tools (HM, the box writer), not committed; their recipes are in the tests' header comments.
  `fuzz-worst.heic`: a 1024x1024 10-bit 4:2:0 image (seeded noise, QP 36) with four 1024x1024 10-bit 4:0:0 auxiliary
  images (alpha, depth, gain map, unknown URN; QP 42), 930,049 bytes, 1.3 s in Release, 66 MB requested;
  `fuzz-worst.hevc`: one such picture at QP 40 four times, 1,015,284 bytes, 0.74 s, 28 MB. The budgets in each
  target's remarks hold them with room.
- 2026-12-18, phase 9 (build): D11's caps and checkpoints have a test each: `HeicLimitsTests` (each cap one past the
  smallest decoding value on a commit case, the size caps before any plane-sized request, the coded size held when
  every `ispe` understates it, the HEVC decoder's SPS check before any charge, the auxiliary images' caps),
  `HeicCancellationTests` (`heic.nal`, `heic.ctu-row` in a decode and in an auxiliary decode, `heic.filter-row`, the
  layer's grid tile and band; a token cancelled before each of the four entries), `HeicThreadingTests` (eight threads,
  four rounds each, on `alpha-grid` with its auxiliary images). `ReadmeHeicTests` holds the README's `## HEIC` sample.
  The README's Codecs paragraph said `CreateDefault()` holds eleven codecs (stale since AVIF): it now lists thirteen.
- 2026-12-18, phase 9 · decision 2's measurement, once, single-threaded on this host: a 4032x3024 grid of 48 distinct
  512x512 HM tiles (Kodak crops, QP 27, 1.23 MB, scratch) decodes in 426 ms (median of 7, after 3 warm-up runs, RGB
  conversion included) against 407 ms for libheif 1.23.7 with libde265 1.1.3 (`heif-dec --tile-threads 1
  --codec-threads 1 -d libde265`, y4m output, process start included, median of 7): 1.05. The serving probe's grid
  (one tile repeated, QP 37): 269 ms against 255 ms, 1.05. For the verification report.
- 2026-12-18, phase 9 done. Check: `<f> "FullyQualifiedName~Heic|FullyQualifiedName~Fuzz|FullyQualifiedName~PortedFileHeader|FullyQualifiedName~ModuleGuard"`:
  29,054 passed, 25 skipped (Release-only timing bounds), 1 failed (`Every_module_folder_has_a_check`: `Models/Editing`,
  from `master`); in Release, the two targets' tests and `HeicLimits`, `HeicCancellation`, `HeicThreading` and
  `ReadmeHeic`: 189 passed, the timing bounds included; tool tests `test_workflows.py`: 64 passed. Code: `e86408317`,
  `69ef1480a`, `3586faf1e`. The campaigns (gate 4) and the push run are Verify's.
- 2026-12-18 · Verify · Owner choice 2 (defer the public-sample nightly set): D13 and decision 4 promise a nightly-only generated set of public HEIC samples (Nokia's conformance files, libheif's examples) until the owner's device files exist, and the build made none; does Verify build it? — because making it needs third-party files whose licences must be read and pinned, and a ruling-by-ruling triage of where libheif decodes them otherwise (33 of the 45 generated cases already carry such a `difference`), more than a Verify fix; not building it now in Verify; affects asked 1-4 (no file from a real-world writer is checked at any gate), D13, decision 4, the report's gap rows
- 2026-12-18, Verify: D8 says an auxiliary image is "delivered at the item's own size … its own `clap` … reported, not applied", and D8 also routes it through the layer's `ComposeAuxiliary`, which crops by the auxiliary's own `clap` (AVIF C6). The build follows C6: `DecodeAuxiliary` delivers the image cropped by its own clean aperture, its orientation reported and not applied. `HeicAuxiliaryImage` and the README said a caller crops it again; both now say it arrives cropped. Changing the delivery would change the shared layer (a `heif-layer:` commit and an owner ruling).
- 2026-12-18, Verify: the phase 1 line "HM's trace of every rewritten stream reads the new value" is not what `hevc_generate.py` checks on a regeneration: it checks only that rewriting each element with its own value gives the base stream back, and a raw-bit edit (`malformed-window-outside`, `unsupported-multilayer`, `-3d`, `-scc`, `-pps-range-extension`) skips even that. Likewise the slice-data faults are not decoded again on a regeneration. The decoder's malformed tests still hold each committed stream to its expected type and stage.
