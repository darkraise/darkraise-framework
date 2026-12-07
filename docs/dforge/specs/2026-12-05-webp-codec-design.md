# WebP codec — design

**Written 2026-12-05.** M2 epic #4 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R19 WebP decode and encode — lossy VP8 with alpha,
lossless VP8L, animation; R2 untrusted input, R3 fuzz, R4 speed, R5 conformance, R6 ported code, R7 documentation; M2
register #14). darkraise-framework at `a9f07b16d` (`master`, the GIF epic merged).

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-05).

1. **Process.** "Full dforge flow (Recommended)".
2. **The GIF branch first.** Asked whether to merge the finished `auto/gif-codec` before WebP work is cut. Answer:
   **"Merge it for me now (Recommended)"**: merged into local `master` as `a9f07b16d` (no push), with the GIF and PNG
   rows of the M2 register closed; this epic starts from that commit.
3. **Oracle.** Asked which reference the decoder is checked against and how exactly. Answer: **"libwebp, bit-exact RGBA
   (Recommended)"**: libwebp (BSD-3) built from a pinned release; stills, alpha and composited animation frames equal
   libwebp's default RGBA output byte for byte, by porting its fancy upsampler and YUV-to-RGB arithmetic; corpus: the
   public libwebp-test-data files plus files generated with libwebp's own tools.
4. **Lossy encoder.** Answer: **"libwebp-class, effort levels (Recommended)"**: four segments with per-segment
   quantizers, rate-distortion choice of intra 16×16, 4×4 and chroma modes, token probabilities adapted per image,
   loop-filter strength per segment, an `Effort` 0-6 option like cwebp's `-m`; target: at each quality the file is at
   most 10% larger than cwebp's at equal or better SSIM.
5. **Lossless encoder.** Answer: **"All four transforms, effort levels (Recommended)"**: predictor (14 modes per tile),
   cross-colour, subtract-green and colour indexing with pixel bundling; LZ77 backward references with a colour cache;
   the entropy image (meta Huffman codes); the same `Effort` mapped to libwebp's search; target: at most 5% larger than
   `cwebp -lossless` at the matching effort.
6. **Damaged input.** Answer: **"Browser-like recovery (Recommended)"**: a still cut off mid-bitstream keeps what was
   decoded, the rest transparent; an animation keeps its complete frames; each case adds one `webp.*` warning the
   editor maps to `RecoveredCorruptData`; corrupt data inside a complete still is refused with `MalformedFileException`.
   Ruling 18 settles how a corrupt frame inside a complete animation chunk is reported.
7. **Animation encoding.** Answer: **"Frame optimisation, like GIF (Recommended)"**: frame 0 is the canvas, later
   frames are cropped to what changed with blend and dispose chosen per frame, keyframes bound seek cost, and every frame
   of one encode is lossy or every frame lossless as the options say (no per-frame mixing).
8. **Metadata.** Answer: **"ICC, EXIF, XMP read and write (Recommended)"**: decode reports all three, charged against
   `MaxMetadataBytes`; encode writes them, so an export with `MetadataPolicy.Preserve` keeps them; IPTC gets the
   existing not-carried warning.
9. **Export dialog.** Answer: **"API only, dialog later (Recommended)"**: the editor's WebP pane keeps Lossless and
   Quality; the new options become a deferred register row. The epic has no UI part (§7 notes the one state change an
   existing row shows).
10. **Approach.** Asked how the codec is built. Answer: **"Port libwebp, pinned release (Recommended)"**: decoder and
    encoder ported file by file from one pinned libwebp release, each file with an origin header, libwebp in
    `THIRD-PARTY-NOTICES.md`, SIMD paths rewritten with `System.Runtime.Intrinsics` where R4 needs them. The do-less
    alternative (keep WebP a host codec) does not meet R19 or R1, and a clean-room encoder risks both size targets.

Answers at the spec review (2026-12-05), each the recommended option:

24. **A corrupt later frame (A6, Ruling 18).** **"Count it, draw nothing (Recommended)"**: delivered as the canvas
    after the previous frame's disposal, one `webp.corrupt-frame-data`, later frames decode.
25. **The old public types (A34, Ruling 19).** **"Remove now (Recommended)"**.
26. **The encoders' bar (A15, A16, Ruling 12).** **"Byte-identical (Recommended)"**.
27. **ICC on export (Decision 8).** **"EXIF+XMP, ICC row (Recommended)"**: the export carries EXIF and XMP as every
    format's does; ICC on export is a deferred register row; `WebPCodec.Encode` still writes an ICC profile it is given.
28. **Exact.** **"Add Exact now (Recommended)"**: `WebPEncoderOptions.Exact` (§2).
29. **Keyframe default.** **"0, libwebp's default (Recommended)"**.

Early CI: none

Finish: keep

Worktree: in-place

The `Finish:` line follows `CLAUDE.md`'s standing rule (commit locally and keep the branch at the end of a plan), not
a question.

Rulings made while writing, not asked (the critic and Fable check them):

11. **libwebp 1.6.0.** The newest release tag (`git ls-remote --tags https://github.com/webmproject/libwebp.git`,
    2026-12-05: v1.3.2, v1.4.0, v1.5.0, v1.6.0). Pinned by its release tarball
    (`storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0.tar.gz`, SHA-256 recorded by the first
    task) with the git tag as `mirror`. The reference build is `-O2 -ffp-contract=off` for baseline x86-64 (no
    `-march`, so the compiler fuses no multiply-add) with libwebp's SIMD off (`WEBP_ENABLE_SIMD=OFF`), as the JPEG
    reference is built (`register.json`), and every reference tool also switches libwebp's CPU dispatch off at run time,
    as `cwebp -noasm` does (inference; the first task quotes the mechanism), so a build-flag slip cannot turn SIMD back
    on and the output cannot depend on the runner's CPU. The benchmark's `natives.webp` is a separate SIMD-on build,
    used only for timing (§8 and Ruling 13 say what its encode rows compare).
12. **The encoders are byte-identical to libwebp.** A port has the reference's structure, so its output can equal the
    reference's, as the JPEG encoder's equals libjpeg-turbo's (`tests/Darkraise.Benchmarks/README.md`, JPEG rows). A
    one-frame encode equals libwebp 1.6.0's `WebPEncode` with `WebPConfigInit`'s defaults except `quality = Quality`,
    `method = Effort`, `lossless = Lossless` and `exact = Exact`, followed by libwebpmux's assembly when metadata is written; an encode of
    two or more frames equals `WebPAnimEncoder` with `WebPAnimEncoderOptionsInit`'s defaults except `loop_count`,
    `kmin`/`kmax` (§2) and that `config`, `allow_mixed` 0 and `minimize_size` 0. The configuration includes the picture
    set-up: frames are imported with `WebPPictureImportRGBA` or `WebPPictureImportBGRA` into a picture with
    `use_argb = 1`. "When metadata is written" includes the minimal EXIF block `ExifOrientation.Stamp` builds for an
    orientation other than 1 with no EXIF (`ExifOrientation.cs:66-67`). The expected bytes of `conformance/webp-encode`
    come from libwebp, generated in the sixth task before any encoder C# exists (§6, §10). Byte identity makes the encode corpus
    and the encode benchmark rows `exact` and meets Decisions 4 and 5's size targets with a ratio of 1.0; the targets
    keep their own acceptance statement (A18) so a deviation the owner later accepts still has a bar. The owner
    confirmed it as the bar (Decision 26).
13. **Deterministic floating point** (changed by Fable's review). The reference tools (`webp_reference`, the encode
    reference `webp-encode-host`, and `webp_bench`) compile one pinned ARM optimized-routines release (MIT; `math/exp.c`,
    `log.c`, `pow.c` and their data files; tag and SHA-256 in `source.json`, recorded by the sixth task) into the
    executable, built without `-mfma` and with `-ffp-contract=off`, so libwebp's `exp`, `log` and `pow` resolve to that
    code on every host, CPU and glibc version; no glibc tunable and no two-runner record is needed. Every C library
    maths call the ported code makes (`pow`, `log`, `exp` and any other the sixth task lists; `sqrt` is exact in
    IEEE 754) goes through a C# port of the same pinned files in their non-FMA form (`__FP_FAST_FMA` undefined), so the
    sixth task's bit-for-bit probe compares the port with its own source. That task also lists every `qsort` and
    `bsearch` call on the encode path and records that each comparator is a total order (glibc changed its `qsort`
    algorithm in 2.37, so a comparator with ties would make the reference depend on the host; inference). So the
    managed encoder gives one output on every CI leg and SIMD width, and it equals the reference. No early CI run is
    needed: the first and sixth tasks run on the dev host, and the end-of-epic `references=webp-encode:verify` on a
    hosted runner is the second-host check. No file under `Codecs/WebP/` calls a transcendental member of `Math`,
    `MathF`, `double` or `float` (A27), and no ported expression is rewritten into a fused multiply-add.
14. **Loop count.** WebP's ANIM loop count is the number of plays, 0 meaning forever, so it maps to
    `AnimationInfo.LoopCount` unchanged in both directions; `AnimationInfo.LoopCount` already means the number of plays
    (`AnimationInfo.cs:13`). Evidence: libwebp's `examples/gif2webp.c` adds 1 to a GIF repeat count when it writes WebP
    (inference); the first task quotes the lines, and if they disagree it stops for the owner. The GIF review ruled its
    A33 the same way. A GIF read with a stored count of 65,535 reports 65,536 plays, which WebP cannot store:
    `WebPEncoderOptions` refuses it (A20), and its XML doc tells a caller converting a GIF to pass 65,535.
15. **Delays are reported as stored:** the ANMF duration in milliseconds (24 bits), no floor; the encoder writes
    `EncodeFrame.Delay` truncated to whole milliseconds, 0 to 16,777,215.
16. **Canvas format.** Every frame is delivered as `Rgba8` with straight alpha at the canvas size (VP8X's, or the
    bitstream's for a simple-format still); an animation's canvas starts transparent black, and the ANIM background
    colour is ignored, as `WebPAnimDecoder` does and RFC 9649 permits. A lossy still without alpha has alpha 255.
    `ImageInfo.PixelFormat` is `Rgba8`, `BitsPerSample` 8. The decoder offers an `IFormatChoosingSink` `Bgra8` beside
    `Rgba8`, as PNG and GIF do. A file with no ANIM flag is a still: `FrameCount` 1, `Animation` null, delay zero. A
    file with the animation flag reports `Animation` whatever its frame count, as an APNG with `num_frames` 1 does (PNG
    spec §2), so an animation cut inside frame 0 (§3 Errors) reports `FrameCount` 1 with `Animation` set (A7, A35).
17. **libwebp decides the edge cases.** The decoder follows libwebp on every row of this closed list, and the plan's
    first task records libwebp 1.6.0's behaviour for each in the corpus README, from its source and from probes, before
    any decoder C# is written; each row has an expected answer, and a row where libwebp differs stops the first task for
    the owner (§10):
    (a) the RIFF size odd, larger than the file (truncation, §3), or smaller than the file (bytes past it ignored);
    (b) a chunk's odd size and its pad byte, including a missing final pad byte;
    (c) unknown chunks at the top level and inside ANMF after the frame's bitstream: skipped; an unknown chunk inside
    ANMF before the frame's bitstream: the file is refused with `MalformedFileException`, as libwebp's demuxer refuses
    it (owner ruling 2026-12-06; RFC 9649 places unknown chunks after the frame data);
    (d) VP8X flags that disagree with the chunks present (alpha flag without ALPH and the reverse, animation flag
    without ANIM or ANMF, ANMF without the animation flag, ICC flag without ICCP): libwebp's demuxer's verdict;
    (e) a still whose VP8X canvas differs from its bitstream's size: refused, as libwebp refuses it;
    (f) an ANMF frame partly or wholly outside the canvas, or with a zero side: libwebp's verdict;
    (g) ALPH with a VP8L image: ignored; ALPH with an unknown compression or filter value: libwebp's verdict;
    (h) a VP8 chunk that is not a key frame, or of version above 3: `UnsupportedFormatException`;
    a VP8L header of version other than 0: `UnsupportedFormatException`;
    (i) duplicate ICCP, EXIF, XMP or ANIM chunks: the first kept;
    (j) an EXIF chunk that starts with `Exif\0\0`: those six bytes removed, so `ImageInfo.Exif` starts at the TIFF
    byte-order mark;
    (k) the first frame's blend and dispose flags, and a frame duration of 0;
    (l) where the input can end: inside the RIFF header, inside VP8X, inside a metadata chunk, between frames, inside an
    ANMF header, inside ALPH, inside VP8 or VP8L data; for a still, the rows libwebp's incremental decoder
    (`WebPIDecode`, `WebPIDecGetRGB`'s `last_y`) reports decoded at the cut;
    (m) a VP8 or VP8L bitstream that ends before its image is complete inside a complete chunk, and an invalid code or
    mode inside one, including a VP8 partition whose last boolean needs its final byte (libwebp's `VP8BitReader` sets
    `eof_` one byte later than RFC 6386's reader, which `BoolDecoder` follows: Ruling 21);
    (n) in a complete file, a malformed or overrunning chunk, or 1-7 stray bytes, after the image: for a still, after
    its image chunk: expected, the pixels decode, that chunk and everything after it to the end of the file are
    dropped silently, and metadata kept before it stays (`WebPDecode` never reads past the image chunk). For an
    animation: an ANMF chunk that overruns the RIFF size is a cut frame (earlier frames kept, one `webp.truncated`); an
    overrunning or stray non-frame chunk after the last frame is dropped silently with everything after it. libwebp's
    demuxer probably refuses both animation cases (inference); if it does, they are `excluded` with hand-computed tests;
    (o) a later frame whose complete ANMF chunk is structurally invalid (payload under 16 bytes, a sub-chunk
    overrunning the ANMF, a bitstream header that does not parse): the file is refused with `MalformedFileException`,
    as libwebp's demuxer refuses it. An ANMF holding no `VP8 ` or `VP8L` sub-chunk is dropped silently: it adds no
    frame and the other frames decode, so `FrameCount` counts only the frames kept. An ANMF whose sides differ from its
    bitstream's: the frame takes the bitstream's size, which row (f)'s canvas bounds then check. These two follow
    libwebp 1.6.0 (`StoreFrame`, `SetFrameInfo`) by owner ruling 2026-12-06. `Identify` sees all these defects, so
    Ruling 18 does not apply to them;
    (p) size limits: a VP8L image with a side of 16,384 (its header holds 14 bits plus 1) and a VP8X animation canvas
    with a side above 16,383: libwebp's verdict, recorded before §4's per-side limit is written as a rule.
    A case where the decoder deliberately differs from libwebp (by an owner ruling, or because libwebp refuses a file
    Decision 6 recovers: every damaged animation) goes in `source.json` `excluded` with its reason, gets a
    hand-computed test and a register row, as the GIF epic's exclusions do.
18. **A corrupt frame inside a complete ANMF chunk is counted.** `Identify` reads no bitstream past its header, so it
    cannot know that frame 2's VP8L data holds an invalid code; to keep `Identify`'s `FrameCount` equal to every
    decode's (the shared contract, `docs/dforge/specs/2026-12-02-png-apng-design.md` §2.2), such a frame is delivered,
    drawing nothing (the canvas after frame 1's disposal), with one `webp.corrupt-frame-data`, and later frames
    decode. A frame cut off by the end of the input is a structural truncation that `Identify` sees, so it and every
    later frame are dropped (Decision 6). This narrows Decision 6's "drops a cut-off or corrupt later frame" to the
    cut-off case; the owner confirmed it (Decision 24).
19. **The old WebP API is replaced.** `WebPContainer`, `WebPContainerInfo`, `WebPFrame` and `WebPAnimationWriter` (all
    public in `Imaging/Formats/WebP/`) leave the public API: the codec's own chunk walk replaces the container reader,
    and `WebPCodec.Encode` of several frames replaces the writer. No released tag holds them (`v1.0.0` and `v1.0.1` have
    no WebP file, checked 2026-12-05), nothing in `src/` calls them, and a search of `darkcloud` and `doment` found no
    caller; the modder and darkfoto checkouts are not on this host, so their use is unverified (the plan's inventory
    notes it). `CHANGELOG.md` announced `WebPAnimationWriter`'s last signature change to darkfoto and darkraise-modder,
    so a caller there is likely (inference). The owner chose removal now (Decision 25), so `WebPContainer`'s uncapped
    reader leaves the public API in this epic; `CHANGELOG.md` gets a `Removed` line naming `WebPCodec.Encode` as the
    replacement. The comment in `DecodeLimitsExtensions.cs` that names `WebPContainer` stays: every `jpeg-decode`
    ledger line lists that file, so its correction goes to a register row, as the GIF epic did for `ImageInfo.cs`.
20. **M2 register #14 is met by the codec's walk.** It asks that `WebPContainer` take caller caps on chunk and frame
    count, check a token in `Read` and the frame loop, and get a fuzz target. The walk (§3) stores frames (at most
    `MaxFrames`), the first chunk of each metadata kind, and nothing else beyond `RiffReader`'s per-chunk ranges, which
    the chunk cap bounds: `limits.ToContainerLimits() with { MaxEntries = (int)Math.Min(4L × MaxFrames + 1,024,
    int.MaxValue) }`, both levels together, over which `RiffReader` throws `ImageLimitExceededException`
    (`RiffReader.cs:193-198`); the other fields are the caller's, so the nesting cap is its `MaxNestingDepth` (gate 7;
    WebP nests one level). So the caller's `MaxFrames` sets both caps; the walk checks the token (§4), and the
    `webp-decode` fuzz target (§4) covers it. `ContainerLimits`' `AllocationBudget` never releases
    (`ContainerLimits.cs:16-49`), so chunk payloads read through `ReadData` accumulate against `MaxDecompressedBytes`;
    §4 counts them.
21. **Shared primitives, R12** (changed by Fable's review). Decoding uses `BoolDecoder` for VP8 and
    `HuffmanDecodeTable` for VP8L, and the walk uses `RiffReader`. `BoolDecoder` exposes only `Overrun` today and is a
    `ref struct` over one span, while a VP8 frame keeps its first partition and up to eight token partitions alive
    across macroblock rows; so `BoolDecoder.cs` gains a count of bits shifted so far, from which the VP8 decoder derives
    libwebp's end-of-data verdict (Ruling 17 (m)), and a plain state value (position, range, value, bit count) from
    which a decoder is resumed over its partition's span. `Overrun` keeps its rule. If R4's decode bar needs a faster
    normalisation in `BoolDecoder`, that change is made in the file too. Encoding uses `BoolEncoder` and
    `HuffmanCodeBuilder`; what byte identity needs (libwebp's bit-writer finish; a port of
    `utils/huffman_encode_utils.c`, libwebp's length-limited code construction, a different algorithm from the
    package-merge in `HuffmanCodeBuilder.cs`) goes into partial files of the same types, `BoolEncoder.LibWebP.cs` and
    `HuffmanCodeBuilder.LibWebP.cs`, each with its own libwebp origin header, as `JpegIdct.Vector.cs` does, not into the
    existing files and not as second copies. No `campaigns.jsonl` line lists `BoolDecoder.cs`, `BoolEncoder.cs`,
    `HuffmanCodeBuilder.cs`, `HuffmanDecodeTable.cs` or `LsbBitReader.cs` (checked by Fable), so these edits cost no
    campaign today; the plan checks again before each change. A change to a shared file is made in that file and costs a 61-minute campaign for every fuzz target whose
    ledger line lists it (`tools/gates/fuzz_floor.py`); the plan counts them before the change. `RiffReader.cs` and
    `ContainerLimits.cs` (listed by `riff`), `DecodeLimits.cs`, `IImageCodec.cs`, `ImageInfo.cs` and the shared fuzz
    files stay unchanged.
22. **The engine ships WebP.** `WebPCodec` joins `CodecRegistry.CreateDefault()`; `webp` leaves `KnownButUnclaimed`.
    `EngineOptions.WebPUnavailableNote` and `ExportService.NoWebPEncoderNote` stay for a host whose registry has no WebP
    encoder; the comments and XML docs that say the engine ships no WebP codec (`ExportSettings.cs:33-34`,
    `ExportOptionsViewModels.cs:77-78`, `FixtureWebPCodec`'s summary) are corrected. A host codec registered above
    `CodecPriority.Default` still wins; one added after `CreateDefault()` at `CodecPriority.Default`, as the editor
    README's example does (`src/Darkraise.Imaging.Editor/README.md:362-368`), now loses to `WebPCodec`, because equal
    priorities resolve by add order (`CodecRegistry.cs:22-23`). The registry's rule is not changed (it is every
    format's); the editor README's paragraph and `src/Darkraise/Imaging/README.md` say that a host WebP codec must be
    added above `CodecPriority.Default`. `CHANGELOG.md` records it as a **Breaking** entry under `Changed`, with the
    consumer line "darkfoto and darkraise-modder add their WebP codec above `CodecPriority.Default` or drop it": both
    register a host WebP codec today (`CHANGELOG.md` records it), so the displaced host is the owner's own two
    applications. The epic register keeps a row for the release notes.
23. **Ported code.** Every file ported from libwebp carries an origin header naming its libwebp 1.6.0 source file(s),
    the BSD-3 licence and the owner's attestation (the form of `BoolDecoder.cs:1-5`); the optimized-routines port
    likewise, from its pinned release (Ruling 13). Origin lines use the GitHub form
    (`https://github.com/webmproject/libwebp/blob/v1.6.0/src/...`,
    `https://github.com/ARM-software/optimized-routines/blob/<tag>/math/...`), because the notices check reduces only
    GitHub links to their repository (`PortedFileHeaderTests.cs:224-250`); each ported file joins that test's `Ported`
    table. `THIRD-PARTY-NOTICES.md` gains libwebp's licence and its additional IP rights grant, and
    optimized-routines' MIT licence. libwebp's tools and libwebp-test-data are reference tools and test data, which the
    notices file does not list.

## 1. Scope

In:

- **Decode (R19):** simple-format lossy (VP8) and lossless (VP8L) stills; extended format (VP8X) with ALPH (both
  compression methods, every filter) and with VP8L; animation (ANIM, ANMF) composited with blend and dispose; loop count
  and delays; recovery from damage (Decision 6, Ruling 18); ICC, EXIF, XMP and the EXIF orientation.
- **Identify:** size, format, frame count, loop count and delays, ICC, EXIF, XMP, orientation and the structural
  warnings, from the chunk walk and each bitstream's header only.
- **Encode (R19):** lossy and lossless stills, lossy with alpha, animation with frame optimisation, ICC, EXIF and XMP
  (Decisions 4, 5, 7, 8); `Rgba8` and `Bgra8` input.
- **Untrusted input:** M2 register #14 (Ruling 20, §4).
- **Programme duties:** the `conformance/webp`, `conformance/webp-suite` and `conformance/webp-encode` corpora (R5), a
  `webp-decode` fuzz target (R3), benchmark rows (R4), NativeAOT checks, documentation and notices (R6, R7).

Out:

- The export dialog's new options (Decision 9); `DecodeRequest.TargetSize` (ignored, as PNG and GIF do; libwebp's
  scaled decode is not ported); incremental decoding as an API; region decode that reads less than the whole image (no
  `RegionDecode` capability: the decode crops); multi-threaded decode or encode; per-frame lossy/lossless mixing
  (Decision 7); the encoder knobs cwebp has beyond quality and method (near-lossless, sharp YUV, target size, alpha
  quality, preprocessing); decode dithering; VP8 inter frames (refused, Ruling 17 (h)).

## 2. Public API

`Darkraise.Imaging.Codecs.WebP.WebPCodec`, stateless and safe to call concurrently:

- `Capabilities`: `Decode | Encode | MultiFrameDecode | MultiFrameEncode`. `MetadataSupport`:
  `IccProfile | Exif | Xmp`. `EncodeFormats`: `Bgra8`, `Rgba8`. `Sniff`: `RIFF`, four bytes, `WEBP` (12 bytes).
- `Identify`, `Decode` and `DecodeFrames` implement the shared contract of the PNG epic (§2.2 there): `Decode` with
  `Frame` = N returns composited frame N; `DecodeFrames` delivers frames `request.Frame` onwards, each composited and
  cropped to `Region`; a frame index at or past `FrameCount` is `ArgumentOutOfRangeException`. `Identify` always
  reports `FrameCount`.
- `WebPEncoderOptions` (a record, `init` properties) keeps `Lossless` (default false) and `Quality` (0-100, default 75)
  and gains:
  - `Effort` (`int`, 0-6, default 4): libwebp's `method`, for lossy and lossless alike;
  - `LoopCount` (`int`, 0-65,535, default 0 = forever; Ruling 14), written only for two or more frames;
  - `Exact` (`bool`, default false, libwebp's default; Decision 28): libwebp's `exact`, which keeps the colour of
    fully transparent pixels;
  - `MaxKeyframeDistance` (`int`, at least 0, default 0, libwebp's default; Decision 29): 0 keeps
    `WebPAnimEncoder`'s default, no forced keyframe; 1 makes every frame a keyframe; `n` of 2 or more sets
    `kmax = n` and `kmin = n - 1`, so consecutive keyframes are at most `n` output frames apart, counted after
    identical frames are merged (libwebp's option sanitizer leaves `kmin` at `n - 1` for every such `n`; inference,
    the sixth task quotes it).
  An out-of-range value throws `ArgumentOutOfRangeException` from the `init` accessor. The XML docs state the cost of
  buffering (§5), the merge of identical frames and its consequences (§5), and the `LoopCount` rule for a GIF's
  65,536 (Ruling 14).
- Warning codes (Decision 6, Ruling 18): `webp.truncated` (the input ends before the RIFF size or inside a chunk: a
  still keeps the rows decoded, an animation its complete frames; the message names the byte offset of the cut chunk),
  `webp.corrupt-frame-data` (an animation frame's bitstream is invalid inside a complete chunk; the message names the
  frame index and its ANMF chunk's offset). `webp.truncated` is structural, so `Identify` and every decode report it;
  `webp.corrupt-frame-data` only a decode that decoded the frame. Every other recovery of Ruling 17 (bytes past the RIFF
  size, skipped chunks, a dropped duplicate) is silent, as browsers show it silently.

## 3. Decoder

**Chunk walk.** `WebPChunkWalker` (internal, over `RiffReader` with limits of Ruling 20) checks `RIFF`/`WEBP`, then
reads VP8X, ICCP, ANIM, ANMF (its 16-byte header and its ALPH, VP8 and VP8L sub-chunks), ALPH, VP8, VP8L, EXIF and XMP,
skipping unknown chunks (inside an ANMF only after its bitstream, Ruling 17 (c)). For each frame it records its rectangle, duration, blend and dispose flags, the offsets and
sizes of its ALPH and image chunks, and the size in the bitstream header (VP8's 10-byte frame header, VP8L's 5-byte
header), which becomes the frame's size where it differs from the ANMF's; an ANMF with no bitstream adds no frame
(both Ruling 17 (o)). It keeps the first ICCP, EXIF and XMP (Ruling 17 (i), (j)). The walk is
the one source of frame count, animation and structural warnings for `Identify` and every decode.
`RiffReader` throws `MalformedFileException` before it yields a chunk that runs past the region's end or a header with
fewer than 8 bytes left (`RiffReader.cs:157-175`), and stays unchanged (Ruling 21), so the walker recovers around it:
when enumeration throws and `reader.IsTruncated` is true, the walker reads the chunk header at the end of the last
chunk yielded (or inside the last ANMF's sub-chunks) itself, and takes that chunk's bytes up to the end of the input as
the cut chunk for §3 Errors; when it throws on a complete file after a still's image chunk or after the last complete
frame, the walk ends there as Ruling 17 (n) records; any other throw propagates.

**VP8 (lossy).** A port of libwebp's `src/dec/vp8_dec.c`, `tree_dec.c`, `quant_dec.c`, `frame_dec.c` and the DSP
functions they call (`dsp/dec.c`: inverse transforms, intra predictors, simple and complex loop filters), over
`BoolDecoder` for the first partition and the token partitions. Macroblock rows are reconstructed and filtered with
libwebp's filter delay, then converted to RGBA by libwebp's fancy upsampler (`dsp/upsampling.c`) and fixed-point
YUV-to-RGB (`dsp/yuv.h`). Vectorised kernels (`Vector128`, and `Vector256` where it pays) are bit-exact with their scalar
twins.

**VP8L (lossless).** A port of `src/dec/vp8l_dec.c` and `dsp/lossless.c`: the transforms (predictor, cross-colour,
subtract-green, colour indexing with pixel bundling) inverted in libwebp's order, LZ77 backward references, the colour
cache, the entropy image and its Huffman groups built with `HuffmanDecodeTable` (Ruling 21).

**ALPH.** A port of `src/dec/alpha_dec.c`: method 0 (raw) and 1 (VP8L green channel), filters none, horizontal,
vertical and gradient undone, pre-processing (level reduction) needing no decode step.

**Compositing.** As libwebp's `anim_decode.c`: the canvas starts transparent; before frame `i` is drawn, frame `i - 1`'s
dispose-to-background clears its rectangle to transparent; frame `i` is blended over the canvas (alpha-blending as
`BlendPixelNonPremult`) or written over it (no blend).

**Output.** `Decode(Frame = N)` composites frames 0..N and delivers frame N. `DecodeFrames` composites every frame once
and delivers each from `request.Frame` on.

**Metadata.** ICCP, EXIF (Ruling 17 (j)) and XMP are their chunks' payloads. The orientation is tag 0x0112 of the EXIF
block's first IFD, or 1 without one, read as `PngCodec` reads it.

**Errors.** `MalformedFileException` for: not `RIFF`/`WEBP`; a header or VP8X cut off; a walk that ends with no image;
a still or frame 0 whose input ends before its bitstream header is complete; a still whose complete chunk holds an
invalid or short bitstream (Ruling 17 (m)); a size mismatch Ruling 17 (e) refuses; a later frame whose complete ANMF
chunk is structurally invalid (Ruling 17 (o)); an unknown chunk before a frame's bitstream (Ruling 17 (c)). `UnsupportedFormatException` for Ruling 17 (h). Everything else is
recovered: a still cut off inside its image data keeps the rows libwebp's incremental
decoder reports (Ruling 17 (l)), the rest of the canvas transparent black, with one `webp.truncated`; an animation cut
off anywhere after frame 0's bitstream header keeps its complete frames, with one `webp.truncated`, and a cut-off frame
does not exist, except that an animation cut inside frame 0's image data keeps frame 0 as a cut still does (the rows
decoded, the rest transparent; `FrameCount` 1); a corrupt frame inside a complete ANMF chunk follows Ruling 18, except
that a corrupt frame 0 is `MalformedFileException`, as the equivalent still is. Each point of Ruling 17 (l) is recorded
from libwebp and matched before the decoder is written.

## 4. Untrusted input (R2, gate 7, M2 register #14)

- **Caps before allocation:** the canvas (`CheckImage`) before any canvas or frame buffer; each frame's size
  (`CheckImage`, and the per-side limit libwebp applies, recorded by Ruling 17 (p): 16,383 for VP8) before it is
  decoded; `MaxFrames`, the walk refusing frame `MaxFrames + 1`, its frame list grown as frames are met; the chunk count
  (Ruling 20); per decode call, against `MaxDecompressedBytes`: the canvas before it is allocated; the chunk payloads
  read through `RiffReader.ReadData` (Ruling 20: its budget never releases; each is bounded by the source length and
  `Array.MaxLength`); a frame's working buffers as each is sized, before it is allocated (VP8: the macroblock-row
  caches, intra and filter contexts, YUV planes, known from the frame header; VP8L: the ARGB buffer, entropy image and
  transform data, known only inside the bitstream; ALPH: its plane), their charge ending with the frame, so the peak
  working set is what counts and not their sum over frames; each decoded frame's rectangle (its width × height × 4),
  cumulatively, before that frame is decoded; and for VP8L, before any table of a Huffman group is built, an upper bound
  for every group the file declares, derived from `HuffmanDecodeTable`'s own layout (its 10-bit primary table, not
  libwebp's `kTableSize`, which assumes an 8-bit root), with the colour cache; a buffer past `Array.MaxLength` bytes is
  `ImageLimitExceededException` whatever the limits say; ICCP, EXIF and XMP together against `MaxMetadataBytes`,
  charged by their chunk sizes before their buffers exist (a later duplicate is skipped and costs nothing); the input
  through the registry (`MaxInputBytes`).
- **Cancellation:** the walk checks the token whenever it has covered 1 MiB of input since the last check and at least
  every 4,096 chunks; VP8 every macroblock row; VP8L every 256 Huffman groups read, and every 16 pixel rows of decoding
  and of each inverse transform;
  ALPH every 256 rows of unfiltering; compositing once per frame and every 256 rows of a blend or clear. The encoders
  check it every macroblock row of each lossy pass (analysis, the coding passes), every 16 rows and every 1 Mi pixels of
  each lossless pass (transform search, backward references, entropy coding), and once per frame and per candidate in
  the animation encoder.
- **Typed failures:** malformed input fails only with `MalformedFileException`, `UnsupportedFormatException` or
  `ImageLimitExceededException`.
- **Fuzz target** `webp-decode` (asset `fuzz.webp-decode`, `tests/Darkraise.Imaging.Testing/Fuzzing/WebPDecodeTarget.cs`,
  registered in `FuzzTargets.cs`): `Identify`, then, by a selector byte, `DecodeFrames` over every frame or `Decode` of
  one frame, under the `gif-decode` target's limits as a start; seeds are the `conformance/webp` cases and the
  measured worst-case seed only (fuzz assets are in git, and libwebp-test-data is never committed, §6). Its oracle fails an input whose decode reports a `FrameCount`, `Animation`
  or `PixelFormat` different from `Identify`'s, or whose sink sees a contract violation. The plan finds the slowest input
  the limits admit by measurement, adds it as a seed, and lowers the target's limits until its instrumented run takes
  under 2 seconds. Gate 4 then needs one 61-minute `webp-decode` campaign on the final code, plus one per target whose
  listed file Ruling 21 changes.

## 5. Encoder

**Stills.** A port of libwebp's `src/enc/` for one picture: `picture_csp_enc.c` (RGBA to YUVA, no sharp YUV),
`analysis_enc.c` (segments), `quant_enc.c` (mode decision and rate-distortion at each `method`), `frame_enc.c`,
`token_enc.c`, `tree_enc.c`, `filter_enc.c`, `syntax_enc.c`, `cost_enc.c`, `iterator_enc.c`, `alpha_enc.c` (ALPH,
VP8L-compressed, filter chosen as cwebp's default), and `vp8l_enc.c`, `backward_references_enc.c`,
`backward_references_cost_enc.c`, `histogram_enc.c`, `predictor_enc.c`, `near_lossless_enc.c` only as far as the
default path reaches, with the DSP functions they call (`dsp/enc.c`, `dsp/lossless_enc.c`, `dsp/cost.c`), and
`webp_enc.c`'s driver. This list is illustrative: the default path also reaches files such as `config_enc.c`,
`picture_tools_enc.c`, `utils/huffman_encode_utils.c`, `utils/palette.c`, `utils/color_cache_utils.c`,
`utils/filters_utils.c`, `utils/bit_writer_utils.c`, `dsp/alpha_processing.c`, `dsp/filters.c`, `dsp/yuv.c` and
`mux/muxread.c` (inference), and the sixth task writes the closed list from the reference's link map. With `Exact`
false, libwebp's default, the colour of fully transparent pixels may change in a lossless encode and is cleared in a
lossy one, as libwebp does; with `Exact` true it is kept; the XML docs say so. A frame whose alpha is 255
everywhere writes no ALPH.

**Animation.** Two or more frames go through a port of libwebp's `src/mux/anim_encode.c` (sub-frame rectangles, blend
and dispose candidates, keyframes per `MaxKeyframeDistance`, consecutive identical frames merged into one with their
durations added, as libwebp does) and `muxedit.c`/`muxinternal.c` for assembly. libwebp assembles at the end, so the
encoder holds every frame's encoded candidate and the canvases libwebp's animation encoder keeps (three: the current
frame's copy, the previous frame, the previous frame disposed; inference, the XML doc states the port's actual cost)
until the sequence ends; the caller's buffer is copied when pulled and never kept, and nothing is written until every
frame is encoded. Two libwebp behaviours the XML docs state, each with an encode corpus case: an animation whose frames
are all identical is merged to one frame and may then be written as a still, losing its loop count and delay; and
frame 0 may be cropped to its non-transparent rectangle (both inference, recorded by the sixth task).

**Metadata.** ICC, EXIF and XMP of `EncoderOptions.Metadata` are written by the mux port into ICCP, EXIF and XMP chunks
with the VP8X flags, in the order libwebpmux writes them, so the bytes equal libwebpmux's. EXIF has tag 0x0112 set to
frame 0's orientation, as `PngCodec` writes it. IPTC has no WebP chunk and is not written.

**Determinism.** Ruling 13. Arithmetic follows the ported C, integer where libwebp is integer.

**Errors.** Options are checked when set (§2). `Encode` refuses with `ArgumentException`, writing nothing: an empty
sequence; a frame whose size or format differs from frame 0's; a format outside `EncodeFormats`; a side above 16,383; a
negative delay or one over 16,777,215 ms.

## 6. Conformance corpora (R5)

- **`conformance/webp`** (asset `conformance.webp`, gate `commit`, in LFS, at most 4 MiB): cases written by
  `tools/conformance/webp_generate.py` from small synthetic sources through the pinned libwebp's own tools and API, plus
  a deterministic Python RIFF writer for container cases: lossy at qualities 0, 50 and 100 and every method; segment
  counts 1-4; simple and strong filters, sharpness 0-7; 1, 2, 4 and 8 token partitions; alpha with each compression
  method and filter, with level reduction; lossless with each transform present, colour-cache sizes, palettes of 2, 4,
  16 and 256 colours (each pixel-bundling width); widths and heights 1-17; VP8X variants; animations with every blend
  and dispose combination, frames at the canvas edges, keyframes and identical frames; metadata chunks; one case per row
  of Ruling 17's list and per warning of §2 that libwebp decodes (so the warnings' cases are truncated stills; the
  damaged animations libwebp refuses are `excluded` and tested by hand, Ruling 17). A manifest guard fails unless each
  group has a case. References: libwebp's
  RGBA output as one canonical `rgba16` PAM per frame (`references/<id>-<frame>.pam`, each sample `v × 257`):
  `WebPDecodeRGBA` for stills, `WebPAnimDecoder` for animations, `WebPIDecode` for truncated stills (rows up to
  `last_y`, the rest zero), written by `tools/conformance/webp_reference.c`. A case of several frames carries `frames`,
  `loopCount` and `delayTicks` (milliseconds × 10,000; `ConformanceManifestCheck.cs:67-68`); a damaged case carries
  `warnings`; the 4 MiB cap is checked by the generator.
- **`conformance/webp-suite`** (asset `conformance.webp-suite`, gate `nightly`, storage `generated`, `byteCap`
  536,870,912 bytes until the first task measures it and sets it to the measured size plus a quarter): the 131 `.webp`
  files of libwebp-test-data at commit `06ddd96e276c2c638a72d39d3c0f340afd61978c` (2025-08-26; 19 MB, checked
  2026-12-05), fetched from `chromium.googlesource.com/webm/libwebp-test-data` by that commit, each file's SHA-256 in the
  manifest, with libwebp 1.6.0's references. The repository has no licence file, so its files are never committed here
  (storage `generated`); the first task records their provenance in `source.json`. `generate.py --materialize`
  refuses a case with frame references today (`generate.py:329-333`), so the first task lists the suite's animated
  files and its largest images: animated files get per-frame hashes in the manifest, which `materialize` learns to
  read, or go to `excluded` with a register row; a file whose frames together hold more than 16 Mi pixels (128 MiB of
  `rgba16` references) is `excluded` with a register row. The generator stops unless `dwebp` of each file listed in
  the repository's `libwebp_tests.md5` matches that sum, in the output format each sum was made from (`-pam` or
  `-ppm`, which the first task records), which checks the reference build independently. A fetch or hash failure fails the generator with the URL and the expected SHA-256 in its
  message, distinct from a conformance failure; CI caches the fetched files as an artifact keyed by the commit.
- **`conformance/webp-encode`** (asset `conformance.webp-encode`, gate `commit`, `encode.json`, at most 600 cases and
  8 MiB): sources (1×1, 7×3, 33×65, a photograph crop, a 2-colour and a 256-colour image, an image with alpha, a sprite
  animation, a pan, an animation that clears to transparent, one with identical consecutive frames, a source with ICC,
  EXIF and XMP), a selection of quality (0, 25, 50, 75, 90, 100) × effort (0-6) × lossless × `Exact` × `MaxKeyframeDistance`
  (0, 1, 3) with a guard test per group, plus a case of an animation whose frames are all identical and one whose frame 0
  has a transparent border (§5). The sixth task generates it from libwebp before any encoder C# exists, in the layout
  of `jpeg-encode` (`cases/`, `references/<id>.webp`, each case's `sha256` the SHA-256 of libwebp 1.6.0's encode of
  that source and configuration, Ruling 12), through a `webp-encode-host` (as for PNG and GIF) that hands libwebpmux
  the EXIF block after §5's orientation rewrite; tasks seven to nine turn its cases green. The encode theory encodes
  each case and compares the hash on every leg that runs it; on a mismatch the theory and the dispatch write the
  managed output beside the expected file as artifacts and report the first differing byte offset, the chunk holding
  it (from the walker's structure listing) and, inside a VP8 partition, the approximate macroblock from the bool
  encoder's position. `references=webp-encode` regenerates the corpus and fails unless every case's SHA-256 is
  unchanged, libwebp decodes every managed output, and its frames equal the managed decoder's.
- `generate.py` gains the `webp` entries (`webp`, `webp-suite`, `webp-encode`) with the libwebp and optimized-routines
  build recipe, so `references=webp`, `webp:verify` and the others work as for GIF. `conformance_pending.py` maps
  `webp` and `webp-suite` to `Codecs/WebP/` (`webp-encode` has `encode.json` and no `manifest.json`, so the gate does
  not read it, `gates.md`). `tolerances.json` gains `conformance/webp` at zero.

## 7. Registry, engine and existing tests

- `WebPCodec` in `CodecRegistry.CreateDefault()` (Ruling 22). No WIC WebP codec exists, so Windows routing is
  unchanged.
- `DocumentManager` opens frame 0 of a WebP with the existing `FirstFrameOnly` warning for an animation and one
  `RecoveredCorruptData` warning per `webp.*` warning; `ExportService` maps `WebPOptions(Lossless, Quality)` onto
  `WebPEncoderOptions` as today, and with `MetadataPolicy.Preserve` carries EXIF and XMP, warning for IPTC, as every
  format's export does: `ExportService` passes no ICC profile to any codec (`ExportService.cs:221-225`). ICC on
  export is a deferred register row (Decision 27).
- The editor's WebP row is listed as supported by default, because `ExportFormats.For` asks the registry for a WebP
  encoder; the pane and its two controls are unchanged. The editor tests that assert the unsupported row change to
  build a registry without WebP.
- Ruling 19's removals, and the tests that change with them: `WebPContainerTests` and `WebPRiffMappingTests` move to
  the walker; `WebPAnimationWriterTests` moves to `WebPCodec` multi-frame encodes; `ExportServiceGifWebPTests`,
  `WebPOpenTests`, `FixtureWebPCodecTests`, `RegistryOpenPortableTests`, `PlacedSourceLoaderTests`,
  `RawDecoderSeamTests`, `CodecArchitectureAcceptanceTests` (portable and Windows), `shared-codec-primitives.acceptance.cs`,
  `CodecRegistryOperationTests`, the editor's `ExportAsViewModelTests` and `ExportPortTests`, and Win32UI's
  `RegistryExportTests` and `DocumentMetadataTests` are checked. `ExportServiceTests.ExportAsync_WebP_ThrowsCodecUnavailable`
  and the editor's `AnimExport.acceptance.cs` A27 (the unsupported row on the default host) change to build a registry
  without WebP. `FixtureWebP` and `FixtureWebPCodec` stay as test stand-ins for host-codec routing.
- Edits of this epic outside the imaging folders, named here so the inventory rule does not forbid them:
  `tests/Darkraise.Tests/Aot/ModuleGuardTests.cs` and `tests/Darkraise.Tests/Aot/aot-matrix.acceptance.cs` drop their
  `Imaging/Codecs/WebP` options-only allowlist entries ("the codec's epic removes the entry"), since the guard fails
  once a check covers the folder.
- The sixth task opens with an inventory of every test that mentions WebP in the seven test projects
  (`Darkraise.Tests`, `Darkraise.Core.Tests`, `Darkraise.Win32UI.Tests`, `Darkraise.Imaging.Editor.Tests`,
  `Darkraise.Imaging.Testing`, `Darkraise.Imaging.Editor.Testing`, `Darkraise.AotTests`); any test beyond these lists
  is added to it, and any other one outside the imaging folders is a finding for the owner, not an edit of a foreign
  test.

## 8. Benchmarks, NativeAOT, documentation

- **Rows** (bar 2.0, not gated, `compare` `exact`): `webp.decode.lossy`, `webp.decode.lossless`, `webp.decode.alpha`,
  `webp.decode.anim` (libwebp's `WebPDecodeRGBA` and `WebPAnimDecoder`), `webp.encode.lossy` and `webp.encode.lossless`
  (quality 75, effort 4; `WebPEncode` with Ruling 12's configuration), with `natives.webp` built from the pinned
  libwebp with SIMD on and linked with the pinned optimized-routines (Ruling 13). The encode rows are `exact` only if
  the SIMD-on build's outputs equal the SIMD-off reference's: the sixth task records, on the dev host, that they do over
  the encode corpus; if they differ, the two encode rows time the SIMD-off build and
  `tests/Darkraise.Benchmarks/README.md` says so. The corpus `benchmark.webp`
  (register asset `benchmark.webp`, `pathGlob` `benchmark/webp/**`, storage `lfs`, gate `milestone`): the 24
  `benchmark.png` photographs encoded by libwebp at quality 75, effort 4, lossy and lossless, a lossy-with-alpha set
  (the photographs under a generated alpha mask), and four animations (three 8-frame pans across one photograph, one
  60-frame sprite animation), each with its `derivedFrom`.
- **NativeAOT:** the `Darkraise.AotTests` codec module checks a lossy, a lossy-with-alpha, a lossless and an animated
  decode, and a lossy, a lossless and an animated encode of an in-app source, each compared with a pinned SHA-256 that
  is the same on every leg and then round-tripped, under `--expect v128` and `--expect v128,v256`; every new SIMD
  kernel gets its scalar, 128-bit and 256-bit check (`SimdGuardTests`); `ModuleGuardTests` passes.
- **Documentation:** XML docs on every new public member (CS1591 is an error in `Codecs/`), with the loop and delay
  rules, the transparent-colour rule, the identical-frame merge and the buffering of §5; a `## WebP` section in
  `src/Darkraise/Imaging/README.md` whose sample (decode every frame, encode a lossless still and a lossy animation) is
  held by `CodecDocumentationTests` (gate 8); every statement a search for WebP finds that calls it a host codec or
  says the engine ships none is corrected (the README's codec table, `CodecRegistry.cs`'s XML doc of `CreateDefault`,
  `CHANGELOG.md`'s current section, and `CLAUDE.md`'s principle 1a and `Imaging/` lines among them); Ruling 23's
  notices; Ruling 19's and Ruling 22's `CHANGELOG.md` entries.

## 9. Testing

Unit tests on hand-built RIFF streams (a `WebPStreamBuilder` helper in `tests/Darkraise.Tests/Imaging/Codecs/WebP/`) and
on small bitstreams libwebp writes: every row of Ruling 17 not covered by a corpus case; every blend and dispose pair on
hand-computed pixels; each ALPH filter undone on hand-computed values; every warning with its frame and offset; every
limit; cancellation at each check point. The three corpus theories. Encoder tests: options and their errors, Effort
0-6, lossless round trips, metadata, frame cropping and identical-frame merging read through a structure listing of the
walker (frame rectangles, blend and dispose flags, keyframes), and a buffer rewritten between frames. Vector kernels
against their scalar twins on random inputs. Concurrency: one `WebPCodec` decoding 8 files on parallel threads equals
serial decodes. A guard test: every `.cs` file under `Codecs/WebP/` opens with a libwebp or optimized-routines origin
line unless it is on a short allowlist of files written here (`WebPCodec.cs`, `WebPEncoderOptions.cs`, the walker).

## 10. Plan shape

Suggested cut for dforge:writing-plans: (1) the first task: libwebp 1.6.0 built from its pin, the record of Ruling 17's
list and Ruling 14's evidence from libwebp, the decode generator, `conformance/webp` and `conformance/webp-suite` with
the md5 cross-check (its output formats recorded), the suite's animated and largest files listed and handled as §6
says, before any C#; it runs `generate.py` on the dev host under the memory cap. Exit rule: a row of Ruling 17 where
libwebp differs from its expected answer, or gif2webp's lines that disagree with Ruling 14, stop the task for the
owner; (2) the walk, limits, cancellation, `Identify`; (3) VP8L decode, with the rows a cut lossless still keeps;
(4) ALPH and VP8 decode with upsampling and colour conversion, the rows a cut lossy still keeps, the `BoolDecoder`
additions of Ruling 21, then their vector kernels; (5) compositing, animation recovery, metadata,
`Decode`/`DecodeFrames`, registry and engine wiring; (6) the test inventory of §7; the closed list of ported encoder
files from the reference's link map; the pinned optimized-routines release built into the reference tools and its C#
port; the list of every C library maths call site in the ported encoder sources and of every `qsort` and `bsearch`
comparator (each a total order); `conformance/webp-encode` generated from libwebp (§6); the record that the SIMD-on
`natives.webp` gives the reference's bytes over that corpus (§8); and a probe that runs the reference over the
corpus's sources with the maths call sites logging their arguments and results, then checks the C# port returns the
same bits for every logged call: a mismatch stops the task for the owner; (7) the VP8L encoder, ending with byte
identity on a lossless encode of the photograph crop large enough to reach every VP8L call site; (8) the VP8 encoder
and ALPH encoding, ending with byte identity on a lossy encode of the photograph crop at effort 4 (each of (7) and (8)
stops for the owner if it cannot reach byte identity); (9) the animation encoder, mux and metadata writing, Ruling
19's removals, the export mapping, every `webp-encode` case green; (10) bench rows, fuzz target, NativeAOT checks,
documentation, notices, the `windows=true`, `macos=true` and `aot=true` dispatches and the `references=webp-encode`
dispatch, gates. The branch merges `master` before its gates (gate 1).

## Acceptance

A statement that names no entry point is tested on `WebPCodec`'s own members.

A1. [test, high] Every case of `conformance/webp` decodes through `CodecRegistry.DecodeFrames` to frames equal to libwebp 1.6.0's RGBA at zero tolerance, with libwebp's frame count, loop count, delays and the case's warnings; `CodecRegistry.Decode` with `Frame` = N returns the same pixels as frame N of `DecodeFrames`; the manifest guard of §6 passes and the manifest has no `pending` mark.
A2. [test, high] Every case of `conformance/webp-suite` not listed in `excluded` decodes equal to libwebp 1.6.0 at zero tolerance in a `corpus=true` dispatch, and the generator's `libwebp_tests.md5` cross-check passes.
A3. [test, high] On every case of `conformance/webp`, `Identify`'s `FrameCount`, `Animation`, `PixelFormat`, ICC, EXIF, XMP, orientation and structural warnings equal those of `Decode` and `DecodeFrames`, and `Identify` decodes no bitstream past its header (a decoder-construction counter, or an equivalent seam, stays at zero).
A4. [test, high] Each ALPH filter (none, horizontal, vertical, gradient) undone on a hand-built plane gives hand-computed values, and each blend and dispose pair on hand-built frames gives hand-computed canvases, including a frame at the canvas edge; the ANIM background colour never reaches a pixel.
A5. [test, high] A lossy still cut inside its VP8 data decodes to the rows libwebp's incremental decoder reports, the rest transparent black, with one `webp.truncated`; a four-frame animation cut inside frame 3 decodes to frames 0-2 with one `webp.truncated`, from `Identify` and every decode alike.
A6. [test, high] A four-frame animation whose frame 2 holds an invalid VP8L code inside a complete ANMF chunk decodes to four frames, frame 2 equal to the canvas after frame 1's disposal and frame 3 decoded, with one `webp.corrupt-frame-data` naming frame 2 and its ANMF offset (Ruling 18, Decision 24).
A7. [test, neg, high] A still whose complete chunk holds an invalid or short bitstream, input not starting `RIFF`…`WEBP`, a cut-off VP8X, a walk with no image, frame 0 cut before its bitstream header is complete, an animation whose frame 0 is corrupt inside a complete ANMF chunk, an animation whose later frame's complete ANMF chunk is structurally invalid (Ruling 17 (o)), and an unknown chunk inside an ANMF before its bitstream (Ruling 17 (c)) fail with `MalformedFileException`; a later ANMF with no bitstream is dropped with no warning (`FrameCount` 2 of 3 ANMF chunks), and a later ANMF whose sides differ from its bitstream's decodes at the bitstream's size (Ruling 17 (o)); an animation cut inside frame 0's image data decodes to one partial frame with `webp.truncated`, `FrameCount` 1 and `Animation` set; a still followed by an overrunning EXIF chunk in a complete file decodes with its pixels and no warning (Ruling 17 (n)); a VP8 inter frame, a VP8 version above 3 and a VP8L version other than 0 fail with `UnsupportedFormatException`.
A8. [test, neg, high] A frame count past `MaxFrames`, more chunks than Ruling 20's cap, a canvas or frame past `MaxWidth`, `MaxHeight` or `MaxPixels`, a decode whose buffers (§4, a VP8L file declaring many Huffman groups included) pass `MaxDecompressedBytes`, a buffer past `Array.MaxLength` under raised limits, and ICC, EXIF and XMP past `MaxMetadataBytes` each throw `ImageLimitExceededException` before any allocation sized by the offending value (`AllocationHook`); a duplicate XMP chunk is skipped with no allocation over 1 KiB; `Decode(Frame = 0)` of a 500-frame file whose frames together pass `MaxDecompressedBytes` but whose frame 0 does not succeeds, as does a 100-frame 1920×1080 lossless animation of full-canvas frames under the default limits; `MaxFrames` = `int.MaxValue` opens every corpus case.
A9. [test, neg, high] A token cancelled during the walk, inside VP8 macroblock rows, inside VP8L rows and transforms, during ALPH unfiltering, during compositing, and in each encoder pass ends the operation with `OperationCanceledException` before the next check point of §4.
A10. [test, neg, high] Every fuzz seed and every damaged case of `conformance/webp` fails, if it fails, only with `MalformedFileException`, `UnsupportedFormatException` or `ImageLimitExceededException`.
A11. [test, high] `DecodeFrames` with `Frame` = 2 delivers frames 2.. only; a frame sink returning null from `BeginFrame(3, …)` ends the decode with only frame 2 written; `Region` crops every delivered frame; a still reports `FrameCount` 1, `Animation` null and is delivered with delay zero; a `Bgra8` choice through `IFormatChoosingSink` receives the `Rgba8` rows with red and blue swapped.
A12. [test, neg, high] `CodecRegistry.Decode`, `DecodeToBuffer`, `DecodeRegion` and `DecodeFrames` with a `Frame` at or past a WebP's `FrameCount` throw `ArgumentOutOfRangeException`, as does `WebPCodec.Decode`.
A13. [test, high] An ANIM loop count `n` reads back as `LoopCount` `n` (0 forever) and is written back as `n`; delays read back as the stored milliseconds, 0 included, with no floor.
A14. [test, high] ICCP, EXIF and XMP chunks are reported byte-exact (EXIF without an `Exif\0\0` prefix), the orientation is EXIF tag 0x0112; encoding with ICC, EXIF and XMP and decoding returns them, EXIF with tag 0x0112 set to frame 0's orientation; a document holding EXIF, XMP and IPTC exported to WebP with `MetadataPolicy.Preserve` writes EXIF and XMP and warns `export.metadata-not-carried` for IPTC.
A15. [test, high] Every lossy, lossy-with-alpha and lossless still of `conformance/webp-encode` encodes to the same bytes as libwebp 1.6.0's `WebPEncode` (plus libwebpmux when metadata is written) with Ruling 12's configuration, at every quality and effort of the corpus, `Exact` true and false (Decision 26).
A16. [test, high] Every animation of `conformance/webp-encode` encodes to the same bytes as libwebp 1.6.0's `WebPAnimEncoder` with Ruling 12's options (Decision 26).
A17. [test, high] A lossless encode at every effort decodes to the input exactly, except the colour of pixels whose alpha is 0 when `Exact` is false, and with no exception when `Exact` is true; corpus outputs, listed by the walker and the VP8L header, together use each of the four transforms, the colour cache and an entropy image of more than one group.
A18. [test, high] On `benchmark.webp`'s 24 photographs, at quality 75 and effort 4, the managed lossy encode's total size is at most 1.10 times the total of the corpus's libwebp lossy files at equal or better mean SSIM, and the lossless encode's at most 1.05 times the corpus's libwebp lossless files'; SSIM is computed on luma (BT.601) over 8×8 windows with the standard constants (K1 0.01, K2 0.03, L 255), both sides decoded by the managed decoder and compared with the source PNG, and averaged over the 24 images; the check carries `Category=Corpus` and runs in gate 6's `corpus=true` dispatch.
A19. [test, high] An animation of a 10×10 sprite moving on a static background encodes frames 1.. as ANMF rectangles smaller than the canvas and decodes back to the input frames (lossless); two identical consecutive frames come back as one frame whose delay is their sum; `MaxKeyframeDistance` 3 leaves no run of more than 2 frames between full-canvas frames written without blending.
A20. [test, neg, high] `WebPEncoderOptions` refuses `Quality` outside 0-100, `Effort` outside 0-6, `LoopCount` outside 0-65,535 and a negative `MaxKeyframeDistance` with `ArgumentOutOfRangeException`; `WebPCodec.Encode` refuses an empty sequence, a frame of another size or format, a format outside `EncodeFormats`, a side above 16,383 and a delay that is negative or over 16,777,215 ms with `ArgumentException`, writing nothing.
A21. [test, neg, high] An animation encoded from one buffer that the caller rewrites between frames decodes back to the frames as they were when each was pulled.
A22. [test, high] Every case of `conformance/webp-encode` encodes to its recorded SHA-256 under the JIT on the Linux push job and the `windows=true` and `macos=true` dispatches; the NativeAOT checks' lossy, lossless and animated encodes (§8) give their pinned SHA-256 on the Linux job's `v128` and `x86-64-v3` legs and on each `aot=true` leg (win-x64 at both widths, linux-arm64, osx-arm64); and the `references=webp-encode` dispatch passes the checks of §6.
A23. [test, high] One `WebPCodec` decoding 8 different corpus files (lossy, alpha, lossless, animated) on parallel threads returns the same pixels as decoding them one by one.
A24. [test, high] Fuzz target `webp-decode` runs by its selector byte with the limits §4 settles, seeded as §4 says plus the measured worst-case seed, whose instrumented run takes under 2 seconds; its oracle fails an input whose decode disagrees with `Identify`; the ledger holds a clean campaign of at least 61 minutes on the epic's final code for it and for each target Ruling 21's changes touch, and `tools/gates/fuzz_floor.py` prints `fuzz floor: met`.
A25. [test, high] The six bench rows of §8 run in a `bench=true` dispatch against libwebp with `compare` `exact`, and the existing rows still run.
A26. [test, high] `darkraise-aot` runs the WebP decode and encode checks of §8 under `--expect v128` and `--expect v128,v256`, each new SIMD kernel's scalar, 128-bit and 256-bit outputs agree, and `ModuleGuardTests` and `SimdGuardTests` pass.
A27. [test, neg, high] The change adds no project (gate 2) and no native import (`CorePortabilityTests`), the core builds with zero warnings at `latest-recommended`, and no file under `Codecs/WebP/` (where the optimized-routines port lives) calls a transcendental or fused member of `Math`, `MathF`, `double` or `float` (`Pow`, `Log`, `Log2`, `Log10`, `Exp`, `Cbrt`, the trigonometric members, `FusedMultiplyAdd`, `MultiplyAddEstimate` and the like); `Sqrt`, `Abs`, `Floor`, `Ceiling`, `Min` and `Max` are allowed (Ruling 13).
A28. [test, high] Every new public type and member is XML-documented with CS1591 an error, and the `## WebP` section of `src/Darkraise/Imaging/README.md` holds a sample equal to a test's body (gate 8).
A29. [test, high] On Linux, `DocumentManager` opens a three-frame WebP as its composited frame 0 with one `FirstFrameOnly` warning, and a truncated lossy still as its decoded rows with a `RecoveredCorruptData` warning whose text contains `webp.truncated`, instead of failing.
A30. [test, high] `CodecRegistry.CreateDefault()` decodes and encodes WebP with no host codec, an editor-free `ExportService` exports a document to WebP lossy and lossless, `KnownButUnclaimed` no longer lists `webp`, a `FixtureWebPCodec` registered above `CodecPriority.Default` still takes WebP, and one added after `CreateDefault()` at `CodecPriority.Default` does not (Ruling 22).
A31. [test, high] On a `windows=true` dispatch the editor's `ExportFormats.For` over the default registry lists WebP as supported, and the Win32UI and editor suites pass with only the tests of §7's inventory changed.
A32. [test, high] Every `.cs` file under `Codecs/WebP/` outside the guard's allowlist (§9), and `BoolEncoder.LibWebP.cs` and `HuffmanCodeBuilder.LibWebP.cs`, opens with an origin header in GitHub form naming its libwebp 1.6.0 or pinned optimized-routines source file, version, licence and the owner's attestation and is in `PortedFileHeaderTests`' `Ported` table; `THIRD-PARTY-NOTICES.md` lists both (libwebp with its additional IP rights grant); and `PortedFileHeaderTests` and the guard pass.
A33. [test, high] An `Rgba8` frame encodes to the same bytes as its `Bgra8` twin.
A34. [test, neg, high] `WebPContainer`, `WebPContainerInfo`, `WebPFrame` and `WebPAnimationWriter` are not public, and the public types under `Darkraise.Imaging.Codecs.WebP` and `Darkraise.Imaging.Formats.WebP` are exactly `WebPCodec` and `WebPEncoderOptions`, and `CHANGELOG.md` has a `Removed` line naming `WebPCodec.Encode` (Decision 25).
A35. [test, high] Each point of Ruling 17 (l) where the input can end gives the frame count and frames recorded from libwebp with one `webp.truncated`, the same from `Identify` and every decode, `Animation` set whenever the file has the animation flag (Ruling 16), and keeps no partial metadata chunk.
A36. [test, high] `WebPEncoderOptions` with `Effort` 0 through 6 each encode the photograph crop lossy and lossless to files that libwebp decodes and the managed decoder decodes to libwebp's pixels; the libwebp half runs in the `references=webp-encode` dispatch, the managed half in the encode theory.

## Riskiest assumption

That a C# port of libwebp 1.6.0's encoders gives byte-identical output to libwebp on every CI leg (Rulings 12 and 13).
If the ported floating-point calls round differently from the pinned optimized-routines code compiled into the
reference, a `qsort` comparator has ties, or the bit-writer finish and code-length construction of the partial files
(Ruling 21) cannot match libwebp's, the encode corpus and the encode bench rows cannot be `exact`, and A15, A16 and A22
fall back to A18's size targets. Evidence: the JPEG encoder is byte-identical to libjpeg-turbo
(`tests/Darkraise.Benchmarks/README.md`, JPEG rows), and with the maths library compiled into the reference the port
compares against its own source (Ruling 13). Unverified for WebP: the plan's sixth task verifies the maths calls bit
for bit on every call the reference makes over the encode corpus, before any encoder is ported, and tasks seven and
eight end with byte identity on a lossless and a lossy encode; each stops for the owner if it cannot be reached.

## Critic findings

Architecture critic (`dforge:judge-opus`, 2026-12-05): 0 Blocker, 3 High, 7 Medium, 3 Nit.

- [High] The reference encode depended on the runner's CPU (libwebp SIMD dispatch, glibc's FMA libm variants) — fixed: libwebp built with SIMD off and its run-time dispatch off; the pinned non-FMA optimized-routines compiled into every reference tool and ported to C# (Rulings 11, 13; the glibc tunable and two-runner check of the first fix were replaced by Fable's Ruling 13).
- [High] `RiffReader` throws before yielding a cut chunk, so recovery had no stated mechanism — fixed: the walker's recovery contract around `IsTruncated`, with `RiffReader` unchanged (§3 Chunk walk).
- [High] A host WebP codec added at `CodecPriority.Default` silently loses to the built-in one — fixed by documentation and a test, not by changing the registry's every-format rule (Ruling 22, A30).
- [Medium] The byte-identity probe on a small VP8L still missed the lossy path's maths calls — fixed: task 6 checks every logged maths call bit for bit before any encoder, tasks 7 and 8 end with byte identity (§10, Riskiest assumption).
- [Medium] An animation cut or corrupt in frame 0 had no defined outcome — fixed: cut keeps a partial frame 0; corrupt frame 0 is `MalformedFileException` (§3 Errors, A7).
- [Medium] A malformed chunk after a complete still's image would be refused where libwebp decodes — fixed: Ruling 17 (n), A7.
- [Medium] `BoolDecoder`'s end-of-data rule differs from libwebp's by one byte — fixed: `BoolDecoder` gains a shifted-bit count from which the VP8 decoder derives libwebp's verdict (as Fable amended Ruling 21); a boundary case joins row (m) (Rulings 17, 21).
- [Medium] Cumulative charging of working buffers refused ordinary animations; Huffman tables had no pre-allocation bound — fixed: peak working set charged once, frame rectangles cumulatively, a per-group table bound before building (§4, A8).
- [Medium] `4 × MaxFrames + 1,024` overflowed under raised limits — fixed: saturating, `int.MaxValue` case in A8 (Ruling 20).
- [Medium] Removing the old public types with darkfoto and the modder unchecked — answered: the owner chose removal now at the spec review (Decision 25).
- [Medium] Hash-only mismatch reports — fixed: both outputs kept, first differing offset, chunk and macroblock reported (§6).
- [Nit] Ruling 20's conditional rethrow — fixed: cites `RiffReader.cs:193-198`.
- [Nit] The suite fetch's failure mode — fixed: distinct generator failure, CI cache (§6).
- [Nit] libwebpmux must get the rewritten EXIF — fixed (§6).

## Review rulings

Fable spec review round 1 (`dforge:judge-fable`, 2026-12-05): 11 rulings, 6 undecided, open 0 Blocker 0 High; 18
Medium and 14 Nit findings, each applied in the text above. No second round (none open).

- Ruling 11 — upheld; `-ffp-contract=off` added and libwebp's CPU dispatch switched off at run time in every reference tool.
- Ruling 12 — upheld; picture set-up (`use_argb = 1`, ImportRGBA/BGRA), the minimal orientation EXIF and libwebp-generated expected bytes added to the configuration.
- Ruling 13 — changed; pinned optimized-routines compiled into the reference tools replaces the glibc tunable and the two-runner record; `qsort`/`bsearch` comparators recorded as total orders; no early CI run needed.
- Ruling 14 — upheld; A13 rated high without a question; task 1 stops for the owner if gif2webp's lines disagree.
- Ruling 15 — upheld, no change.
- Ruling 16 — upheld; a file with the animation flag reports `Animation` whatever its frame count (A7, A35).
- Ruling 17 — changed; row (n) split into still and animation cases, row (o) structurally invalid later ANMF refused, row (p) size limits recorded from libwebp.
- Ruling 17 — owner ruling 2026-12-06, after the plan's Task 2 recorded libwebp 1.6.0: rows (c) and (o) follow libwebp (an unknown chunk before a frame's bitstream refuses the file; an ANMF with no bitstream is dropped silently; an ANMF whose sides differ decodes at its bitstream's size).
- Ruling 20 — upheld; the remaining `ContainerLimits` fields and the never-releasing allocation budget stated.
- Ruling 21 — changed; libwebp-derived encoder code goes into `BoolEncoder.LibWebP.cs` and `HuffmanCodeBuilder.LibWebP.cs`; `BoolDecoder.cs` gains a shifted-bit count and a resumable state value.
- Ruling 22 — upheld; a Breaking `CHANGELOG.md` entry naming darkfoto and darkraise-modder.
- Ruling 23 — upheld; GitHub-form origin lines, the `Ported` table, the pinned optimized-routines release.
- Undecided, answered by the owner at the spec review (Decisions 24-29): A6 (Ruling 18), A34 (Ruling 19), A15/A16 (byte identity as the bar), ICC on export (Decision 8), an `Exact` option, the `MaxKeyframeDistance` default.
