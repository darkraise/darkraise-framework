# Serving pipeline and AVIF encode — design

**Written 2026-12-11.** M2 epic #8 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`: R33 a serving pipeline — decode → orient → resize →
colour → encode under a memory budget and cancellation, refusing decompression bombs by declared header size, using
scaled decode where the format allows, producing first-frame or animated output in WebP, JPEG, PNG or AVIF), with M8
epic #2 (R25 AVIF encode via an AV1 intra encoder) pulled into it by the owner (Decisions 6 and 7); R1 core only, R2
untrusted input, R3 fuzz, R4 speed, R5 conformance, R6 ported code, R7 documentation, R58 NativeAOT. Designed against
local `master` after the merge of `auto/image-metadata-2` (Decision 2). darkcloud's move off ImageSharp is M2 epic #9
(R51), which this epic serves and does not do.

**Execution strategy:** sequential — inline execution

**Depth:** full — risk,new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-12-11).

1. **Process.** Asked: the full dforge flow or fast mode. Answer: **"Full dforge flow (Recommended)"**.
2. **Where the epic starts.** Asked because `auto/image-metadata-2` (81 commits) was finished — final review clean, CI
   at `ef5926ead` red only on failures that also fail at its base — and Serving reads orientation from it. Options:
   Claude merges it locally, the owner merges it, or stack on its head. Answer: **"Claude merges it locally
   (Recommended)"**: `master` merged into it, then it merged into local `master` in the primary checkout (no push);
   this epic branches from that commit.
3. **Memory budget.** Asked how Serving enforces R33's budget, given that every codec already charges its large
   working buffers against `DecodeLimits.MaxDecompressedBytes` and that a `DecodeLimits.cs` change costs every fuzz
   target a new hour. Options: through existing limits, an accounting allocator threaded through every codec, or a
   shared process-wide budget. Answer: **"Through existing limits (Recommended)"**: Serving reserves its own buffers
   exactly from the target sizes and gives the decoder the rest as `MaxDecompressedBytes`; it refuses before decoding
   from the header; no codec and no `DecodeLimits` change.
4. **Outputs per call.** Asked whether one call produces several outputs (darkcloud renders three tiers per file from
   one decode). Answer: **"Several per decode (Recommended)"**: decoded rows fan out to one streaming resize chain per
   output, so the tiers cost one decode and no full-size buffer.
5. **Resize modes.** Options: fit only, fit and cover, or fit, cover and exact. Answer: **"Fit, Cover and exact"**.
6. **AVIF output.** Asked how to treat AVIF, which R33 names but whose encoder is M8 epic #2. Options: defer to M8, or
   build an AVIF encoder here. Answer: **"Build an AVIF encoder here"**.
7. **AVIF shape.** Asked whether the encoder is its own epic pulled into M2 or part of this one. Answer: **"Inside this
   epic"**: one spec and one plan cover the pipeline and the encoder; nothing merges until both are done.
8. **AVIF scope.** Options: stills with alpha, stills and sequences, or full R25. Answer: **"Full R25"**: stills and
   image sequences at 8, 10 and 12 bit, every chroma layout (4:0:0, 4:2:0, 4:2:2, 4:4:4), alpha.
9. **Colour.** Options: convert to sRGB untagged, keep the source profile, or convert to sRGB and tag it. Answer:
   **"Convert to sRGB, untagged (Recommended)"**: the embedded profile is applied and the output is sRGB with no ICC;
   a caller naming another target profile gets it applied and embedded.
10. **Output metadata.** Options: strip by default, or keep by default. Answer: **"Strip by default (Recommended)"**:
    outputs carry no EXIF, XMP or IPTC unless the caller widens the output's `MetadataScope`; kept EXIF has
    orientation 1.
11. **AV1 source.** Options: port from libaom, port from rav1e, or write from the AV1 specification. Answer: **"Port
    from libaom (Recommended)"**: libaom's encoder (BSD-2-Clause and the AOMedia Patent License 1.0) and its default
    CDF tables; the AVIF box layout follows libavif.
12. **Speed.** Options: record and gate later, or gate at 2x now. Answer: **"Record, gate later (Recommended)"**: new
    benchmark rows record their ratios; the 2x gate is judged at M13's "Performance budget met".
13. **Correctness reference.** Options: composition plus dav1d/libavif, or also libvips. Answer: **"Composition +
    dav1d/libavif (Recommended)"**: Serving's output equals composing the modules by hand, byte for byte; every AVIF
    the encoder writes decodes with libavif (dav1d) bit-exactly to the encoder's own reconstruction and meets a
    quality floor. Unlike the JPEG and WebP encoders, the AV1 encoder is not compared to libaom byte for byte.
14. **Encoder push paths** (Fable round 1, undecided). Asked whether Decision 3's "no codec change" also forbids the
    frame-by-frame push encode paths in the WebP, PNG and GIF encoders. Answer: **"Permitted (Recommended)"**:
    Decision 3 is about decoders and their limit accounting; the push paths are added as section 3 step 7 states.
15. **A8's measure** (Fable round 1, undecided). Asked whether A8 may add hooks in `Codecs/CodecBuffers.cs` or
    `IO/AllocationHook.cs`. Answer: **"No hook edits (Recommended)"**: neither file changes; the test process watches
    pool rentals through `ArrayPoolEventSource` and live managed bytes, as section 4 states.

Early CI: none

Finish: keep

Worktree: in-place

## 1. Scope

In scope:

- `Darkraise.Imaging.Serving`: one call decodes a source once and writes one or more outputs, each resized (fit, cover
  or exact), oriented upright, colour-converted and encoded to WebP, JPEG, PNG, GIF or AVIF (any format whose codec in
  the registry has `Encode`), first frame or animated, under a memory budget and a cancellation token.
- `Darkraise.Imaging.Codecs.Avif`: an encode-only `AvifCodec` (still images and image sequences, 8/10/12-bit, 4:0:0,
  4:2:0, 4:2:2 and 4:4:4, alpha, lossless, ICC or CICP colour, EXIF and XMP items), in the default registry; an AV1
  intra encoder ported from libaom under it, internal.
- An internal orientation sink in the codec module that writes rows upright into a buffer.
- Conformance corpora (`serving`, `avif-encode`), benchmark rows, fuzz targets, the NativeAOT check, the README
  sections, the origin headers and `THIRD-PARTY-NOTICES.md` entries.

Out of scope (register rows of `docs/dforge/registers/2026-12-11-serving-pipeline.md`):

- AVIF decode (M8 #1, R24). `AvifCodec` has no `Decode` capability, so `CodecRegistry.Identify`/`Decode` of an AVIF
  file keeps raising `CodecUnavailableException`, and Serving treats an AVIF source as unsupported.
- A process-wide budget shared by concurrent serves (Decision 3).
- Using an embedded EXIF thumbnail instead of decoding.
- AV1 inter frames (R25 is intra; a sequence is all key frames), screen-content tools (palette, intra block copy),
  superres, film grain, libaom speeds 0-5, 7 and 8, multithreaded encoding, AVIF grid items, `clli`/`mdcv` HDR boxes.
- darkcloud's migration (M2 #9).

## 2. Layering and public API

`Darkraise.Imaging.Serving` references the codec module, `Pixels`, `Primitives`, `Resampling`, `Color` and
`Metadata`; nothing in the engine references it, and it does not use the document model. `Darkraise.Imaging.Codecs.Avif`
references only `Darkraise.IO`, `Pixels` and `Primitives`, like every codec. Every public type is in core (R1), has no
native import and is XML-documented (R7).

```csharp
namespace Darkraise.Imaging.Serving;

public static class ImageServer
{
    public static ServeResult Serve(IByteSource source, ServeRequest request, CodecRegistry? codecs = null,
        CancellationToken cancellationToken = default);
}

public sealed record ServeRequest
{
    public required IReadOnlyList<ServeOutput> Outputs { get; init; }   // 1 to 16
    public long MemoryBudget { get; init; } = 268_435_456;              // 256 MiB, at least 1 MiB
    public DecodeLimits Limits { get; init; } = DecodeLimits.Default;   // header caps (R2)
    public int MaxOutputFrames { get; init; } = 300;                    // animated outputs keep frames 0..n-1
    public string? ExtensionHint { get; init; }
}

public sealed record ServeOutput
{
    public required Stream Destination { get; init; }
    public required string FormatId { get; init; }                     // "webp", "jpeg", "png", "gif", "avif", ...
    public required SizeI Size { get; init; }                           // the box (Fit, Cover) or the size (Exact)
    public ResizeMode Mode { get; init; } = ResizeMode.Fit;
    public bool AllowUpscale { get; init; }                             // Fit and Cover; Exact always reaches Size
    public ResampleFilter Filter { get; init; } = ResampleFilter.Lanczos3;
    public bool LinearLight { get; init; }
    public bool Animate { get; init; }                                  // needs MultiFrameEncode; not ICO or CUR
    public ColorProfile? Profile { get; init; }                         // null: sRGB, no ICC; set: converted and embedded
    public MetadataScope Metadata { get; init; } = MetadataScope.None;
    public ColorRgba Background { get; init; } = new(255, 255, 255, 255); // alpha flattened over it; its own A ignored
    public EncoderOptions? Encoder { get; init; }                       // the format's options; null: its defaults
    public int? LoopCount { get; init; }                                // animated output; null: the source's
}

public enum ResizeMode { Fit, Cover, Exact }

public sealed record ServeResult(ImageInfo Source, SizeI DecodedSize, IReadOnlyList<ServedImage> Outputs);
// Source: the decode's, with its warnings; DecodedSize: the size the codec decoded at (its scale)
public sealed record ServedImage(
    SizeI Size, string FormatId, int FrameCount, long BytesWritten,
    int? DroppedFrames,                      // null when the source's frame count is unknown
    ColorConversionOutcome ColorOutcome, string? IgnoredProfileReason,
    bool LinearLightApplied,
    IReadOnlyList<MetadataWarning> MetadataWarnings);
```

`ColorRgba` is the existing `Darkraise.Imaging.Primitives` record. Request validation throws `ArgumentException` (no output, more than 16, a size below 1, a budget below
1 MiB, `Animate` for a format whose codec lacks `MultiFrameEncode`, a format with no encoding codec, an `Encoder` record
of another format's type, an `Encoder` whose `Metadata` is set, since Serving writes the metadata, a `Profile` that is
not an RGB display profile, `Animate` to ICO or CUR, `Animate` to PNG with `PngEncoderOptions.ColorType` or
`BitDepth` set, since the push path cannot check a form over every frame) before the source is read.

```csharp
namespace Darkraise.Imaging.Codecs.Avif;

public sealed class AvifCodec : IImageCodec { /* Encode | MultiFrameEncode; Sniff recognises avif/avis brands */ }

public sealed record AvifEncoderOptions : EncoderOptions
{
    public int Quality { get; init; } = 60;                        // 0-100; 100 with Lossless false is near-lossless
    public int? AlphaQuality { get; init; }                        // null: Quality
    public bool Lossless { get; init; }                            // qindex 0, 4:4:4, identity matrix for RGB
    public int Speed { get; init; } = 6;                           // 6 or 9 (libaom all-intra cpu-used); else ArgumentException
    public int? BitDepth { get; init; }                            // 8, 10 or 12; null: 8 from 8-bit, 10 from 16-bit
    public ChromaSubsampling Subsampling { get; init; } = ChromaSubsampling.Y420;  // ignored for gray input
    public AvifMatrix Matrix { get; init; } = AvifMatrix.Bt601;    // CICP matrix coefficients
    public bool FullRange { get; init; } = true;
    public int LoopCount { get; init; }                            // sequences: 0 loops forever
}
```

Quality maps to `base_q_idx` as the pinned libavif release maps its quality to a quantizer and then to libaom's
`qindex` (indicatively `(100 - quality) * 63 / 100` on the 0-63 scale; the port cites the function and file in its
origin header). `ChromaSubsampling` (Y420, Y422, Y444) gains no member: a gray input buffer
encodes 4:0:0 whatever `Subsampling` says, and `Lossless` forces 4:4:4 for colour input.

## 3. The pipeline

One `Serve` call runs these steps on the calling thread; no step starts a thread.

1. **Validate** the request (section 2).
2. **Identify.** `codecs.Identify(source, request.Limits, hint)`: the caller's `DecodeLimits` refuse a declared width,
   height, pixel count, frame count or input size above their caps with `ImageLimitExceededException` before any pixel
   buffer exists (R2, the decompression-bomb refusal). `UnsupportedFormatException` and `CodecUnavailableException`
   pass through (an AVIF or TIFF source on a portable registry is the latter). A source whose `ImageInfo.Animation` is
   null (a still, or an ICO/CUR with several sizes) is a still for every output: `Animate` gives one frame.
3. **Plan** each output from the oriented size (width and height swapped for EXIF orientations 5-8):
   - `Fit`: the largest size with the source's aspect ratio inside `Size` (each side rounded to nearest, at least 1);
     without `AllowUpscale` never larger than the source.
   - `Cover`: exactly `Size`, from the centred crop of the source whose aspect ratio is `Size`'s; without
     `AllowUpscale`, a side where the source is smaller than `Size` keeps the source's extent (the output is smaller
     there).
   - `Exact`: exactly `Size`, aspect ratio not kept.
   A planned side above the output format's maximum (a first-party table: WebP 16,383) throws
   `ImageLimitExceededException` here.
4. **Budget** (section 4): the reservation is computed; when it exceeds `MemoryBudget` the call throws
   `ImageLimitExceededException` naming the reservation and the budget, before decoding. Otherwise the decoder's
   limits are `request.Limits` with `MaxDecompressedBytes` and `MaxInputBytes` each lowered to the decoder's share.
5. **Scaled decode.** The request's `TargetSize` is the smallest stored-coordinate size that every output's source
   region still covers at its target size, so a scaling codec (JPEG today: 1/2, 1/4, 1/8) decodes at the largest scale
   that loses no output pixel: per output and axis `ceil(target side × stored side / region side)` in stored
   coordinates, then the largest per axis. A non-scaling codec ignores it.
6. **Decode** once through a fan-out sink. The chains are built in the fan-out's `Begin`, from the header's decoded
   `Size`, so every geometry below is in decoded coordinates (the scale a codec chose is known only there). Each
   output's chain is `ResamplingSink → ColorConvertingSink → OrientingSink` into its own target buffer, so no buffer
   holds the decoded image. Cover's source region, for decoded size `W×H` and pre-orientation target `w×h`: when
   `W·h > H·w`, width `round(H·w / h)` and height `H`, else width `W` and height `round(W·h / w)`; its origin is
   `floor((W − width) / 2)`, `floor((H − height) / 2)`; each side is at least 1. The colour step applies the source's profile, parsed once per
   serve (sRGB when none; a CMYK source without one as `ColorConvertingSink` handles it under default
   `ColorConversionOptions`), and converts to `Profile ?? ColorProfile.SRgb` after the resize, on the target pixels;
   a gray source with no profile and a null `Profile` skips the colour sink and stays gray, so its outputs are gray
   files and AVIF encodes them 4:0:0; a gray source with a gray ICC profile, or with an RGB `Profile` set, follows the
   RGB path. `LinearLight` resizes in linear light with the sRGB curve and applies to
   gray and RGB sources only, with the sRGB curve whatever the RGB profile (README); for a CMYK or Lab source it is not
   applied, which the output's result reports. Still
   outputs take frame 0. When some output animates, the decode is `DecodeFrames`: each output keeps one chain, begun
   again per frame (weight tables and the colour transform built once), frame 0 also feeds the still outputs, and after
   `MaxOutputFrames` frames `BeginFrame` returns null and the frames left are reported as `DroppedFrames`.
7. **Encode** each output into its capped in-memory stream (section 4). The working format is the decode's native
   format after the colour step; the encode format is the first of the codec's `EncodeFormats` with the working
   format's colour model and sample type, else the first with its colour model, else the first listed; a first-party
   table names the formats whose files carry no alpha (JPEG, BMP 24-bit, PNM P5/P6), for which alpha is flattened over
   `Background` before conversion. Still outputs encode
   after the decode through `codecs.Encode`. Animated outputs encode during the decode, one frame at a time, through an
   internal push interface (`begin`, `add frame`, `finish`) that the first-party animated encoders (WebP, PNG, GIF,
   AVIF) implement, so each frame's target buffer is released as soon as it is encoded; an animated output to a
   third-party codec with no push interface, or to GIF in `GifPaletteMode.Global`, buffers its frames and reserves
   them. Per format: WebP pushes each frame as its pull path writes it; PNG writes the buffer's own format with no
   reduction across frames, keeps a copy of the previous frame (reserved, section 4) so that each later frame is
   written as its changed region exactly as `codecs.Encode` crops it, and patches the `acTL` frame count at finish;
   GIF pushes in `Local` mode; AVIF decides its alpha track from the pixel format, not the content. Serving begins a
   push encoder when frame 1 begins, adding frame 0 from the target buffer before frame 1 is written into it; an
   animated output that ends with one kept frame (a one-frame source, or `MaxOutputFrames` 1) is encoded as a still
   through `codecs.Encode`. `add frame` reports the encoded bytes the encoder retains (WebP and AVIF hold their
   encoded frames until finish, since their containers put the frame index first; PNG and GIF write as they go);
   Serving checks the running sum of retained and written bytes against the output's cap after each frame, and finish
   releases each held frame as it writes it, so an output's peak is its cap plus one encoded frame. A push encoder's fault is wrapped as `CodecFaultException`
   with its format id, as `CodecRegistry.Encode` wraps a pull encoder's. The encoder options are the
   caller's `Encoder` (or the format's defaults) with, through `with`, the output's metadata and loop count
   (`ServeOutput.LoopCount ?? the source's`), and the source's loop count and frame delays are clamped to the output
   format's range (WebP loop count 65,535 and delay 16,777,215 ms; GIF delay 65,535 centiseconds). The metadata is `MetadataFilter.Apply(source blocks, output.Metadata)`,
   then orientation 1 written into every kept block that carries the orientation slot (EXIF IFD0 tag 0x0112 and XMP
   `tiff:Orientation`); a kept EXIF or XMP block that cannot be rewritten is dropped with a warning, under any scope.
   A kept block the output format cannot hold (IPTC to WebP, anything but XMP to GIF) is dropped with a metadata
   warning; kept EXIF keeps its stored dimension tags (README). The ICC is none unless `Profile` is set, then its
   bytes.
8. **Write.** Only after every output has encoded are the buffers copied, in order, to the destinations. Any failure
   before this step writes no destination. A destination's own failure during the copy propagates with earlier
   destinations written.

**Errors** are the codec layer's: `ImageLimitExceededException` (a header cap or the budget), `UnsupportedFormatException`
and `CodecUnavailableException` (unsupported), another `FileFormatException` (malformed), `OperationCanceledException`,
`ArgumentException` (the request), and an `IOException` from the source or a destination unwrapped. darkcloud maps them to `too_large`, `unsupported`, `decode_failed` and
`decode_canceled`. Serving's own sinks record any exception they raise and Serving rethrows it unwrapped after the
codec returns, so a Serving fault never reads as the codec's `CodecFaultException`. When a codec refuses against a
limit Serving lowered, Serving rethrows `ImageLimitExceededException` with a message naming the budget, the reservation
and the decoder's share.

**Cancellation** is checked by the codec per row, block or object (R2), by `ResamplingSink` per row, by the
`OrientingSink` per call, by each first-party encoder per row (so every step observes a cancellation within one row or superblock; AVIF: per superblock and inside every filter search's
loop over units or strengths), and by Serving between steps.

## 4. Memory budget (Decision 3)

The budget bounds the bytes a serve holds live: everything Serving, the codecs and the encoders allocate, the codec's
copy of the source included; only the caller's own `IByteSource` and arrays the shared pools keep idle after their
return are outside it (the README says so). Every count is the size actually allocated: a buffer rented from a shared
`ArrayPool` counts its rented length (the next power of two); the target buffers are allocated exactly, through the
existing `PixelBuffer.Wrap` over `CodecBuffers.Allocate`. Serving computes its reservation before decoding:

- per output: the target buffer (target width × height × the working format's bytes per pixel, section 3 step 7);
  for an animated output to a push encoder one frame buffer (PNG two: the previous frame's copy), else `min(FrameCount ?? MaxOutputFrames,
  MaxOutputFrames)` buffers; the conversion copy for the encode format (and the flattened copy when alpha is dropped);
  `ResamplingSink`'s bound (a new internal static `ResamplingSink.MemoryBound`); `ColorConvertingSink`'s bands and
  the colour transform's tables (a new internal bound); the encoder's working bytes; and the encoded output's cap;
- per output, one copy of each kept metadata block; once, the blocks `Identify` and `Decode` each return;
- the source's length, once, since a codec may copy it whole (JPEG does); `MaxInputBytes` stays the caller's;
- a decoder allowance per codec (fixed bytes plus a multiple of one decoded row's byte length, stored width × bytes
  per pixel) and a fixed Serving term, each measured by the plan's first task and kept in an internal table.

The encoder figures come from an internal table keyed by format and by the encoder options that move the bound
(WebP and AVIF lossless, or lossy by quality band; JPEG by quality band and chroma subsampling; PNG and GIF per
format), each row giving working bytes and encoded bytes per target pixel and pinned by a test that measures it at
its own options on the serving corpus, on a noise image and, for the push encoders, on an animated case (A13). Each
output encodes into a capped in-memory stream whose cap is its encoded-bytes reservation (the row's bytes per pixel
× target pixels × frames kept), growing in fixed chunks up to the cap so that a growth never holds two copies; an
animated WebP or AVIF output's retained frames count against the same cap from each `add frame` (section 3 step 7);
passing the cap throws `ImageLimitExceededException` naming the output. A codec the table does not know gets 16 bytes
per pixel for each figure, a stated guess (README). The AVIF encoder allocates its frame-sized buffers through
`CodecBuffers` or `AllocationHook.Allocate<T>`. The PNG encoder's native zlib state is outside the budget (README).

**Animated sources.** Decision 3 leaves the decoders as they are, and they charge kept frames cumulatively against
the share for the whole decode: animated WebP the canvas plus every frame rectangle at 4 bytes per pixel, APNG each
frame's inflated bytes, GIF one byte per frame-rectangle pixel. Their sum must fit the decoder's share, and a stop at
`MaxOutputFrames` lowers it only where the decoder stops there, which the plan's first task records per decoder. A
300-frame animated WebP or APNG of full 1024×576 frames charges about 710,000,000 bytes and is refused at the default
256 MiB budget, whatever the reservation. The plan's first task records here and in the README the largest
full-canvas animated case the default budget admits (source format, canvas, frame count, tier in pixels), from its
measured figures; A12 serves that case.

The decoder's share, `budget − reservation`, lowers `MaxDecompressedBytes`, so a source whose decoder needs more is
refused by that codec before it allocates (R2). `Identify` runs before the budget exists, under the caller's limits
with `MaxMetadataBytes` lowered to the budget. Where a codec holds at once k whole-image buffers that it checks each
against the whole limit instead of a running total, Serving divides that codec's share by k, from the same internal
table; a size a codec checks but does not allocate counts for nothing, and no codec changes. JPEG's k is 1: it checks
its stored decoded size, which a streaming decode never allocates, and holds at most one checked whole-image buffer
(the coefficient store of a multi-scan file, or a lossless file's sample store). That check is still a floor, stated
in the README: a JPEG decoded at 1/8 needs its full decoded size to fit the share. If the plan's first task shows
that a divisor cannot hold a codec within its share, or that a divisor above 1 refuses A1's or A9's case under the
default budget, the session stops and asks the owner.

**The measure** (A8), kept in a child test process that runs the serve and the measure together, with no product
change. At a sample, N is the managed bytes live after a forced full collection, less the bytes of arrays the pools
own (allocated by a pool and neither trimmed nor dropped, whether rented or idle), less the baseline taken before
`Serve`. At any moment the measure is the last N plus the bytes rented and not yet returned, at rented length in
elements × element size, over every pool the serve uses (`ArrayPool<byte>`, `ArrayPool<uint>`, `ArrayPool<bool>`
and any other, read through the runtime's `ArrayPoolEventSource` with a pool-id to element-size map; an unknown pool
id fails the test). Its peak over the serve is at most `MemoryBudget`. Samples are taken at every pool event that
raises the running peak, at every `AllocationHook.Requested` call (the existing hook, set by the test), and at least
once per 1/32 of the budget allocated, by a mechanism the plan's first task proves with a calibration test: a pooled
rental held and returned is counted once and not after its return; a `uint` rental is counted in bytes; a plain
array held across 1/32 of the budget of further allocation with no pool or hook call, then dropped, is reported
within 1/32 of the budget. If a GC allocation-tick listener fails the calibration, the trigger is a sampler thread
polling `GC.GetTotalAllocatedBytes`. Arrays idle in the pools and native zlib state are outside the measure, as they
are outside the budget.

**Measured** (the plan's first task, 2026-12-11, `tests/assets/verification/serving-memory.json`, Debug build, each
decode streamed into a `ResamplingSink` to a 512-pixel box at the smallest limit it accepts plus 4 MiB). JPEG
(progressive and baseline): divisor 1, allowance 64 KiB plus 64 decoded rows; its whole-image check is the floor and
a progressive file's coefficient store is the one checked buffer it holds. PNG (plain and interlaced): divisor 1,
allowance 40 KiB; an APNG stops decoding and charging at a null frame. WebP (lossy and lossless): divisor 1, no
allowance beyond the share; an animated WebP stops at a null frame. GIF: divisor 1, no allowance beyond the share;
it charges 0.95 bytes per frame-rectangle pixel and stops at a null frame. ICO and CUR: divisor 1, allowance 910 rows
(the resampler's bands dominate at icon sizes). BMP, TGA, PNM and QOI: divisor 1, no allowance beyond the share. The
largest full-canvas animated case the default budget admits is a 1024×576 GIF of 87 frames served to animated WebP
at the 1024-pixel tier (from Serving's reservation, the encoded cap counted per kept frame, and the GIF decoder's
charge measured at 1024×576; A12 serves it).

## 5. The orienting sink

`OrientingSink` (internal, codec module) receives rows in stored orientation and writes them into a `PixelBuffer`
allocated at the oriented size, using the same exact integer permutation as `SurfaceIngest.OrientationTransform`
(transpose, flip X, flip Y for EXIF 1-8; values outside 1-8 are the identity). The buffer's `Orientation` is 1. The
transform is shared, not copied: the plan moves it where both callers can reach it.

## 6. AVIF encoder (Decisions 6-8, 11)

### 6.1 Container

`AvifCodec.Encode` writes ISOBMFF following libavif 1.x's `avifEncoderFinish` layout, with the libavif release pinned in
the plan's first AVIF task:

- **Still:** `ftyp` (major `avif`; compatible `mif1`, `miaf` and `MA1B` when the stream is profile 0 at level 5.1 or
  below, `MA1A` when profile 1 at level 6.0 or below), `meta` (`hdlr` `pict`, `pitm`, `iloc`, `iinf` with an `av01`
  colour item, an `av01` alpha item when the image has alpha, an `Exif` item and a `mime` XMP item when present, `iref`
  `auxl` alpha → colour and `cdsc` metadata → colour, `iprp` with `ispe`, `pixi`, `av1C`, `colr` (`nclx`, plus `prof`
  when an ICC profile is given), `auxC` `urn:mpeg:mpegB:cicp:systems:auxiliary:alpha` on the alpha item, `ipma`),
  `mdat`.
- **Sequence** (more than one frame): `ftyp` (major `avis`; `avif`, `msf1`, `iso8`, `mif1`, `miaf`), the still's
  `meta` for frame 0, and `moov` with `mvhd` and one `trak` (`tkhd`, `edts`/`elst` carrying the loop count as libavif
  writes it, `mdia` with `mdhd`, `hdlr` `pict`, `minf` with `vmhd`, `dinf`, `stbl` holding `stsd` `av01` + `av1C` +
  `ccst`, `stts` from the frame delays at a timescale of 1000 per second unless a delay needs more precision, `stsc`,
  `stsz`, `stco` or `co64`, no `stss` since every sample is a sync sample), plus an alpha `trak` (`hdlr` `auxv`,
  `tref` `auxl`) when any frame has alpha.
- The writer is self-contained in `Codecs/Avif`; it does not reference the metadata module (`HeifMetaWriter` lives
  there, and the metadata module references the codec module), and nothing moves into `Darkraise.IO.Containers`
  (which would bring gate 13).
- Sequence timing: timescale 1000, each delay rounded to the millisecond.

### 6.2 AV1 bitstream

- **Profiles:** 0 for 8/10-bit 4:0:0 and 4:2:0; 1 for 8/10-bit 4:4:4; 2 for 12-bit (any layout) and 8/10-bit 4:2:2.
  `seq_level_idx` is the smallest level whose picture size and rate limits the stream meets, else 31.
- **Stills:** `still_picture` 1 and `reduced_still_picture_header` 1, one `OBU_SEQUENCE_HEADER` and one `OBU_FRAME`.
  **Sequences:** full sequence header, every frame a shown `KEY_FRAME`, one temporal unit per sample with no temporal
  delimiter in the sample (AV1-ISOBMFF).
- **Colour input:** 8-bit buffers encode at 8 bits; 16-bit buffers at 10 bits unless `BitDepth` says 12 (or 8). RGB is
  converted to Y'CbCr by the CICP matrix (BT.601 default; BT.709, BT.2020 non-constant and identity also offered), full
  or limited range, chroma downsampled by averaging with the chroma sample position libavif uses; gray input is 4:0:0;
  `Lossless` uses the identity matrix with 4:4:4 for RGB and `base_q_idx` 0 (the 4×4 Walsh-Hadamard path). Alpha is a
  separate 4:0:0 stream at `AlphaQuality`, straight (not premultiplied), full range.

### 6.3 Encoder tools, ported from libaom

Fixed settings: PSNR tune, no delta-q, no quantisation matrices, screen-content detection and its tools off; `nclx`
primaries 1 and transfer 13 with the chosen matrix when no ICC is given, primaries 2 and transfer 2 (unspecified)
beside an ICC profile.

The port follows libaom's all-intra usage (`AOM_USAGE_ALL_INTRA`, as libavif drives it) at `cpu-used` 6 (libavif's default)
and 9 (its fastest), from the libaom release pinned in the plan's first AVIF task, keeping each speed's search decisions as that speed's
speed features set them. Ported: the range coder and symbol adaptation with every default CDF table; superblocks
(64×64 as libaom picks them for intra), the partition search that speed allows (square, rectangular, 4-way and AB
shapes); the luma intra modes (DC, V, H, the six directional modes with angle deltas, SMOOTH, SMOOTH_V, SMOOTH_H,
PAETH), filter intra and intra edge filtering and upsampling, chroma-from-luma; the transform sizes 4×4 to 64×64
square and rectangular, every transform type of the intra sets with the transform-size and type search that speed
allows; quantisation with libaom's trellis (`optimize_b`) where that speed enables it; the coefficient coding; the
deblocking filter level search, CDEF strength search and loop restoration (Wiener and self-guided) search as that speed
runs them; 8-bit and high-bitdepth (10/12-bit) paths. Every ported file carries an origin header (R6).

The encoder keeps its reconstruction (the frame after every in-loop filter, as a decoder outputs it); tests read it
through an internal seam.

### 6.4 Bounded work and determinism

The encoder runs on the calling thread, checks its token once per superblock and inside every frame-level filter
search's loop over units or strengths, and allocates in proportion to the
frame (source planes, reconstruction, per-superblock-row coefficient and context buffers); its bytes per pixel enter
Serving's encoder table. Output bytes are a function of the input pixels and the options only: the same input encodes
to the same bytes on every system and at every SIMD width. libaom's rate-distortion code uses `double` arithmetic and
`log`/`exp`/`pow`, whose results differ between platforms' math libraries; the port keeps the basic IEEE operations
(which .NET does not contract into fused multiply-adds) and replaces every transcendental call with a deterministic
table or fixed-point form, each pinned by a test against libaom's value within the tolerance the search tolerates.

### 6.5 SIMD (R58)

The kernels that dominate the encoder (forward and inverse transforms, intra predictors, SSE/SAD and variance, CDEF,
the loop filters) have scalar, 128-bit and 256-bit paths that give identical results, x86 and Arm (AdvSimd) through
`Vector128`/`Vector256`, each with its check in `Darkraise.AotTests`.

## 7. Untrusted input (R2, R3, gate 7)

Serving parses nothing itself: it reads a source only through codecs, which already meet R2. Its own guarantees: the
header caps and the budget refuse before any pixel buffer; only the exceptions of section 3 escape (a codec's
`CodecFaultException` included, never an `IndexOutOfRangeException` or `NullReferenceException` of Serving's own);
cancellation is honoured within one row. `AvifCodec.Sniff` reads only the `ftyp` box within `SniffLength` bytes. New
fuzz targets (registered assets, one clean hour each under gate 4): `serving` (random bytes through `Serve` with three
outputs, one animated, under a 16 MiB budget and small header caps; the oracle fails on an exception outside section
3's list, a run over 10 s, or any allocation request above the budget) and `avif-encode` (random sizes, depths, layouts,
options and pixels through `AvifCodec.Encode`; the oracle fails on any exception other than `ArgumentException` for
an invalid option, a run over 10 s, or an allocation above the encoder's bytes-per-pixel bound).

## 8. Verification (R5, R4)

- **Serving corpus** `tests/assets/verification/conformance/serving` (gate `commit`, LFS): sources in every decodable
  format (JPEG baseline, progressive and CMYK with and without ICC, PNG and APNG, GIF animated, WebP lossy, lossless
  and animated, BMP, TGA, PNM, QOI, ICO), all eight orientations, a wide-gamut (Display P3) photo, cases naming outputs.
  The reference is the composition, in the pipeline's order: the same codec decode (at the same scale), then
  `Resampler.Resize` in stored orientation (Cover's region by section 3's formula), then `ColorTransform`, then the
  orientation transform, applied to whole buffers by hand, then the same encoder and options. Sources include a gray
  JPEG and PNG, a CMYK JPEG, and an animated WebP whose 1024-pixel tier passes under the default budget. Serving's bytes equal the
  composition's bytes.
- **AVIF corpus** `tests/assets/verification/conformance/avif-encode` (gate `commit`, LFS; `references=avif-encode`
  dispatch, `:verify` fails on any difference; the dispatch also checks a seeded batch of random cases): sources (photographs, graphics, gray, alpha, 16-bit, a 3-frame
  animation; sizes 1×1, one row, sides not multiples of 8 or 64, one above a level boundary) and cases (quality, speed 6 and 9, depth, layout, matrix, range, lossless, alpha). `tools/conformance/
  avif_reference.c` builds libavif with dav1d and libaom from pinned releases; for every case it decodes our file with
  dav1d and with libaom's decoder, records both decodes' hashes, and runs avifenc on the same source and settings to
  record libaom's file size and PSNR. The corpus also records the SHA-256 of our file. The core suite compares our
  file's hash and the encoder's reconstruction with the recorded hashes and checks the quality floor against the
  recorded libaom numbers.
- **Benchmark rows** (Decision 12, recorded, not gated): `serve.jpeg.tiers` (a 24-megapixel JPEG to three WebP tiers)
  against a native composition of libjpeg-turbo's scaled decode, stb-resize, lcms2 and libwebp; `avif.encode.s6` and
  `avif.encode.s9` against avifenc with libaom at the same speed, single-threaded.

## 9. NativeAOT, documentation, notices

`Darkraise.AotTests` gains a Serving module check and an AVIF module check, and every new SIMD kernel's checks
(`ModuleGuardTests`, `SimdGuardTests`). `src/Darkraise/Imaging/README.md` gains a Serving section and an AVIF section,
each with a runnable sample kept by a test. CS1591 is an error in both namespaces. `THIRD-PARTY-NOTICES.md` gains
libaom (BSD-2-Clause and the AOMedia Patent License 1.0) and libavif (BSD-2-Clause) entries.

## 10. Plan shape

The plan builds the pipeline first, on the existing encoders, then the AVIF encoder from the bitstream up:

1. Riskiest assumption check (below), then the orienting sink, the plan step, the budget, the fan-out decode and the
   encode step, the serving corpus and its tests, the `serving` fuzz target.
2. AVIF foundations: the range coder and CDF tables, OBU and header writing, a minimal key frame (DC prediction, DCT,
   fixed quantiser, no filters) wrapped in the still container, decoded by dav1d to the encoder's reconstruction —
   the first end-to-end round trip, before any search is ported.
3. The ported tools speed by speed (9 first, then 6), the in-loop filters and their searches, high bit depth,
   every chroma layout, lossless, alpha, sequences, metadata items.
4. SIMD kernels, the `avif-encode` corpus and dispatch, the benchmark rows, the fuzz campaigns, AOT checks, README,
   notices, then the gates of `docs/dforge/gates.md`.

## Acceptance

A1. [test, high] Serving a JPEG to three outputs (WebP 256, WebP 512 and WebP 1024 boxes, `Fit`) writes three WebP files whose sizes fit their boxes with the source's aspect ratio, from one decode (the codec's `Decode` is called once).
A2. [test, high] For every case of the `serving` corpus, each output's bytes equal the composition's bytes (the same decode at the same scale, `Resampler.Resize`, the colour transform and the orientation applied by hand, the same encoder and options).
A3. [test, high] A source with each EXIF orientation 1-8 (JPEG, PNG with eXIf, WebP with EXIF) is served upright: the output's corner pixels match the upright source's corners and its aspect ratio is the oriented one.
A4. [test, high] `Cover` produces exactly the box size, the centred crop of the scaled source, except that without `AllowUpscale` a side where the source is smaller than the box keeps the source's extent; `Exact` produces exactly the size; `Fit` and `Cover` without `AllowUpscale` never produce a side larger than the source's; a 1000×10 source served `Cover` with `AllowUpscale` to 1×1000 succeeds.
A5. [test, high] A JPEG served to a box at most 1/8 of its size is decoded at scale 1/8 (the header the sink receives is the 1/8 size), and the output still equals A2's composition.
A6. [test, neg, high] A source declaring dimensions or a pixel count above `ServeRequest.Limits` (the 54-byte BMP declaring 60000×40000, and a PNG, GIF and WebP header likewise) throws `ImageLimitExceededException` within 1 second, and no pixel buffer is allocated (no `AllocationHook` request above 1 MiB).
A7. [test, neg, high] A request whose outputs' reservation exceeds `MemoryBudget` throws `ImageLimitExceededException` naming the reservation and the budget, without calling the codec's `Decode`.
A8. [test, neg, high] (Platform scope, owner 2026-12-15: held on linux-x64 Release at M2; osx-arm64 and win-x64 owed by M13 hardening register row 15.) For every case of the `serving` corpus served under the smallest budget that does not refuse it, the peak of section 4's measure (the last sample's live managed bytes less pool-owned arrays and the baseline, plus pool bytes rented and not returned, in a child process that runs the serve and the measure together) is at most `MemoryBudget`; the measure's calibration test passes (a pooled rental counted once and not after its return, a `uint` rental counted in bytes, a dropped plain array held across 1/32 of the budget reported within 1/32 of the budget).
A9. [test, high] Three outputs of an 8000×6000 baseline JPEG, served under the default 256 MiB budget, succeed and make no single allocation or rental of 48,000,000 bytes or more (seen through `AllocationHook`, the pool events and the GC allocation-tick listener).
A10. [test, neg, high] A cancellation requested during decoding, resizing or encoding ends `Serve` with `OperationCanceledException` after at most one further row (one superblock for AVIF) of the step that observed it, every target and encode buffer is disposed, and no destination is written; and, as a `Category=Timing` test run on the programme's reference machine through `tools/test.sh`, within 100 ms of the request for outputs up to 2048 pixels a side (AVIF at speed 6).
A11. [test, neg, high] A malformed source makes `Serve` throw only a `FileFormatException` subclass (or `OperationCanceledException`), and when any step before the write step fails, decode or encode, no destination stream has been written.
A12. [test, high] An animated GIF, APNG or animated WebP served with `Animate` to WebP, PNG, GIF or AVIF keeps every frame's delay to the output format's precision (WebP and AVIF milliseconds, PNG as its encoder writes delays, GIF centiseconds) and the source's loop count, both clamped to the format's range, also when `Encoder` is a non-null options record; `LoopCount` overrides it; with `MaxOutputFrames` 2 it writes two frames and reports the rest in `DroppedFrames` (null when the source's frame count is unknown); a still output of the same call gets frame 0; an animated output that ends with one kept frame (a one-frame source, or `MaxOutputFrames` 1) is written as a still, byte-equal to `codecs.Encode` of that frame; the largest full-canvas animated case section 4 records (source format, canvas, frame count, tier in pixels) passes under the default 256 MiB budget, and a 300-frame animated WebP of full 1024×576 frames is refused with `ImageLimitExceededException`.
A13. [test, high] (Platform scope, owner 2026-12-15: held on linux-x64 Release at M2; osx-arm64 and win-x64 owed by M13 hardening register row 15.) For each row of Serving's encoder table (format and options), the working and encoded bytes per target pixel measured at that row's options on the serving corpus, on a noise image and, for the push encoders, on an animated case are at most the row's entries; an output whose encoded bytes would pass its cap throws `ImageLimitExceededException` naming the output, and for an animated WebP or AVIF output the retained bytes are checked after each frame, before finish.
A14. [test, high] A source with a Display P3 profile served with the default `Profile` gives sRGB pixels equal to `ColorTransform` from that profile to `ColorProfile.SRgb` and writes no ICC; served with `Profile = DisplayP3` it embeds that profile's bytes.
A15. [test, neg, high] With the default `Metadata` (`None`) no output carries EXIF, XMP or IPTC (`MetadataReader` finds none), GPS included; with `All`, the kept EXIF and XMP read orientation 1 (`tiff:Orientation` included), and a source whose EXIF block cannot be rewritten gets an output with no EXIF and a metadata warning.
A16. [test, high] A source with alpha served to JPEG is flattened over `Background`; served to WebP, PNG or AVIF it keeps its alpha; a gray JPEG or PNG with no profile is served as a gray file (an AVIF output is 4:0:0).
A17. [test, neg, high] Invalid requests (no output, 17 outputs, a size below 1, a budget below 1 MiB, `Animate` to JPEG, `Animate` to PNG with `ColorType` set, an unknown format id, a `JpegEncoderOptions` on a WebP output) throw `ArgumentException` before the source is read.
A18. [test, high] An AVIF source, and a TIFF source on the portable registry, make `Serve` throw `CodecUnavailableException`; bytes no codec recognises throw `UnsupportedFormatException`.
A19. [test, high] For every case of the `avif-encode` corpus, libavif with dav1d and libavif with libaom's decoder both decode our file without error, and both decodes equal the encoder's reconstruction bit for bit.
A20. [test, high] `AvifCodec` encodes 8, 10 and 12-bit images in 4:0:0, 4:2:0, 4:2:2 and 4:4:4 with the profile section 6.2 names; `Lossless` round-trips 8-bit RGB and RGBA sources exactly (dav1d's decode converted back to RGB with the identity matrix equals the source).
A21. [test, high] Alpha is written as an `auxl` 4:0:0 item (stills) or `auxv` track (sequences) and decodes exactly to the source alpha at `AlphaQuality` 100, which codes alpha at `qindex` 0 (lossless).
A22. [test, high] A multi-frame encode writes an `avis` file whose every sample is a key frame, whose `stts` durations equal the frame delays to the millisecond and whose loop count libavif reads back as written.
A23. [test, high] On the lossy still cases of the `avif-encode` corpus at speeds 6 and 9, against avifenc with libaom on one thread at the same speed, depth, layout, matrix and range, with `tune=psnr` and palette, intra block copy and screen-content detection off, at quality points 30, 50, 70 and 90, the BD-rate of our files in PSNR weighted 6:1:1 over Y, Cb and Cr is at most +5% as the mean over sources and at most +10% for any source; a measured value above the floor goes to the owner, not to the plan.
A24. [test, high] The same input and options encode to the same bytes on linux-x64, linux-arm64, win-x64 and osx-arm64 (the `aot=true` dispatch at the epic's end, green) and at the scalar, 128-bit and 256-bit SIMD widths.
A25. [test, high] EXIF and XMP given in `EncoderOptions.Metadata` are written as `Exif` and `mime` items linked by `cdsc`, and `MetadataReader` reads them back unchanged; an ICC profile is written as `colr` `prof`.
A26. [test, high] The `serving` and `avif-encode` fuzz targets are registered and each has one clean hour in the ledger (gate 4).
A27. [test, high] The NativeAOT check app runs the Serving and AVIF module checks and every new SIMD kernel at scalar, 128-bit and 256-bit widths, green on linux-x64 (both instruction sets) in the push run and on win-x64, linux-arm64 and osx-arm64 in the `aot=true` dispatch.
A28. [test, high] The benchmark rows `serve.jpeg.tiers`, `avif.encode.s6` and `avif.encode.s9` run in a `bench=true` dispatch and record their ratios against their native references; no ratio gates the merge.
A29. [test, high] Every ported file carries an origin header naming libaom or libavif and its release, and `THIRD-PARTY-NOTICES.md` lists both with their licences (the origin-header scan passes).
A30. [test, high] The README's Serving and AVIF samples compile and run in a test; CS1591 is an error under `Imaging/Serving` and `Imaging/Codecs/Avif`; the core build has zero warnings.
A31. [test, neg, high] Nothing in the engine outside `Imaging/Serving` references `Darkraise.Imaging.Serving`, and `Codecs/Avif` references nothing in the engine beyond `Darkraise.IO`, the codec module root, `Pixels`, `Primitives` and `Darkraise.Imaging`'s exception types (layering guard); `CorePortabilityTests` passes.
A32. [test, high] `AvifCodec` is in `CodecRegistry.CreateDefault()` with `Encode | MultiFrameEncode` only, so `CodecRegistry.Detect` of an AVIF file does not name it and `Decode` of one still throws `CodecUnavailableException`.
A33. [test, neg, high] An exception raised by Serving's own sinks during a decode reaches the caller as itself, never as `CodecFaultException`; a codec's refusal against the share Serving lowered throws `ImageLimitExceededException` whose message names the budget, the reservation and the share.
A34. [test, high] Each `ServedImage` reports the decoded size (the JPEG scale chosen), the colour outcome and any ignored-profile reason, whether linear light was applied (false for a CMYK source with `LinearLight`), and the metadata warnings; `ServeResult.Source` carries the decode's warnings.
A35. [test, high] On sequences of two or more frames, a file written through the push path is byte-equal to `codecs.Encode`'s file from the same frames and options for WebP, GIF in `Local` mode and AVIF (whose pull path is the push path in a loop), and for PNG decodes to the same frames, delays and loop count; A2's reference for an animated output is the push path fed the whole composed frames.
A36. [test, neg, high] A source whose loop count or frame delay exceeds the output format's range is served with the value clamped, not refused, and a planned side above the format's maximum (WebP 16,383) throws `ImageLimitExceededException` before decoding.

## Riskiest assumption

That a serve's memory stays within `MemoryBudget` when the decoder's only bound is `MaxDecompressedBytes = budget −
reservation`: that every codec charges each buffer that grows with the image to that limit before allocating it, and
that what it allocates beyond those charges is small. Evidence so far, read 2026-12-11: JPEG charges its coefficient
store (`Codecs/Jpeg/JpegCoefficientStore.cs:102`), PNG its inflated size (`Codecs/Png/PngCodec.cs:198`), APNG its
canvas (`Codecs/Png/PngAnimationDecoder.cs:115`), WebP its canvas, planes, caches and lossless buffers
(`Codecs/WebP/WebPCodec.cs:145`, `Vp8Decoder.cs:246`, `Vp8LDecoder.cs:262`), GIF, BMP, PNM and QOI their buffers
(`Codecs/Gif/GifCodec.cs:133`, `Bmp/BmpCodec.cs:81`, `Pnm/PnmCodec.cs:119`, `Qoi/QoiCodec.cs:129`), TGA and ICO/CUR theirs
(`Codecs/Tga/TgaCodec.cs:121`, `Codecs/Ico/IconFile.cs:248`). Encoders charge nothing (TGA's allocates a full index
plane, `Codecs/Tga/TgaEncoder.cs:138`), which is why section 4 reserves each encoder's working bytes. Not every charge
is a running total: JPEG checks its stored decoded size (`Codecs/Jpeg/JpegDecoder.cs:34`), which it never allocates
when streaming, and its coefficient store each against the whole limit, so a share bounds each buffer, not their sum;
JPEG holds one such buffer at most (section 4). Whether each codec's peak stays within
its share, and whether its uncharged remainder stays small, is unverified — the plan's first task verifies it, measuring
A8's peak (section 4's measure) for a progressive 24-megapixel JPEG, an interlaced PNG, a lossless WebP, an animated GIF
and one file of every other decodable format streamed into `ResamplingSink` under a computed share, before the pipeline
is built on the assumption; a codec over its share gets a divisor, and when no divisor holds it the session stops
and asks the owner (section 4).

## Critic findings

`dforge:judge-opus`, 2026-12-11 (`.dforge/critic-2026-12-11-serving-pipeline-design-report.md`): 0 Blocker, 4 High,
11 Medium, 5 Nit.

- High: the reservation missed pool rounding, the encode-format copy, the colour bands, the encoders' output and the
  source copy, and codec charges are per buffer — fixed: section 4 counts allocated lengths and every listed buffer,
  lowers `MaxInputBytes` too, states the per-buffer case and how the first task resolves it.
- High: animated outputs held every frame until the decode ended — fixed: animated outputs encode frame by frame
  through an internal push interface into a counted buffer (section 3 step 7); A12 requires a 300-frame 1024-pixel
  tier under the default budget.
- High: orientation survived in kept XMP or unrewritable EXIF — fixed: orientation 1 is written into EXIF and XMP, and
  a block that cannot be rewritten is dropped with a warning (section 3 step 7, A15).
- High: four libaom speed presets were unneeded scope — fixed: speeds 6 and 9 only; 7 and 8 deferred (register).
- Medium: reusing `HeifMetaWriter` breaks layering — fixed: the AVIF writer is self-contained (section 6.1).
- Medium: gray sources became RGB — fixed: gray stays gray (section 3 step 6, A16).
- Medium: `LinearLight` depended on the source — fixed: sRGB-curve linear light for gray and RGB only, reported (A34).
- Medium: Cover's crop in stored coordinates — fixed: chains built at `Begin`, the region formula in decoded
  coordinates, used by the composition too.
- Medium: the result hid warnings, colour outcome and scale — fixed: `ServeResult` and `ServedImage` (section 2, A34).
- Medium: partial destinations, Serving faults wrapped as codec faults, indistinct budget refusals — fixed: all
  outputs encode to counted buffers before any destination is written (step 8, A11); own exceptions rethrown
  unwrapped and share refusals renamed (A33).
- Medium: fresh chains per frame — fixed: one chain per output, begun per frame.
- Medium: loop count lost with a non-null `Encoder`, metadata precedence unstated — fixed: `with` on the caller's
  options, `ServeOutput.LoopCount`, an `Encoder.Metadata` refused (section 2, A12, A17).
- Medium: AVIF cancellation per superblock row too coarse — fixed: per superblock and inside the filter searches; A10
  bounds the AVIF case.
- Medium: A8 measure open and rated medium — fixed: the measure is defined (section 4) and A8 is high.
- Medium: Arm SIMD paths unverified — fixed: A24 and A27 require the `aot=true` dispatch.
- Nit: null `FrameCount` — reserve `MaxOutputFrames` (section 4).
- Nit: ICO/CUR frames under `Animate` — a source without `Animation` is a still (section 3 step 2).
- Nit: composition order — stated (section 8).
- Nit: libavif's quality-to-quantizer formula quoted from memory — the plan's first AVIF task cites the pinned
  release's function and file in the origin header; the formula in section 2 is indicative.
- Nit: 16 bytes per pixel for unknown encoders is a guess — named as one in section 4 and the README.

## Review rulings

`dforge:judge-fable`, round 1, 2026-12-11 (`.dforge/spec-review-2026-12-11-serving-pipeline-design-1-report.md`):
11 rulings, 2 undecided, 4 High open; every ruling applied.

- Critic High 1 — partly fixed; completed: encoded output is a capped stream with a frame factor, decoder allowance
  and a fixed Serving term are reserved and measured (section 4, A13).
- Critic High 2 — mechanism stands; completed: per-format push behaviour, A2's animated reference, A35.
- Critic High 3 — the answer stands.
- Critic High 4 — the answer stands; any other `Speed` throws `ArgumentException`.
- A8 — high stands; the measure is redefined as a live one over pools and managed bytes (section 4).
- A23 — +5% BD-rate stands under stated conditions (lossy stills, avifenc pinned, weighted PSNR, +10% per source);
  rated high.
- Section 4's codec fallback contradicted Decision 3 — replaced by a Serving-side divisor and a stop for the owner.
- Gray stays gray — the stated mechanism threw; replaced (skip the colour sink; other gray cases follow RGB).
- The source is charged once — reserved, `MaxInputBytes` left as the caller's.
- Resize before orient — the answer stands.
- A10 — split into a CI check (one row or superblock) and a `Category=Timing` check.
- Undecided, answered by the owner on 2026-12-11: (1) the encoder push paths are permitted (Decision 14); (2) A8's
  measure edits neither `CodecBuffers.cs` nor `AllocationHook.cs` (Decision 15).
- Mediums and Nits applied: working format and encode-format rule, clamped loop counts and delays and a per-format
  size maximum (A36), push faults wrapped as `CodecFaultException`, metadata blocks counted per holder, `Identify`
  under a lowered `MaxMetadataBytes`, Cover region sides at least 1 (A4), our AVIF file's hash and size classes and a
  seeded random batch (section 8), the `serving` fuzz oracle, fixed AVIF settings (section 6.3), A9 in bytes,
  `TargetSize` formula, unholdable blocks dropped with a warning, `IOException` listed, ICO/CUR `Animate` refused,
  explicit `Profile` embedded, timescale 1000, layering rule widened, `DecodedSize` on `ServeResult`, `LinearLight`
  README note, no move into `IO.Containers`.

`dforge:judge-fable`, round 2, 2026-12-11 (`.dforge/spec-review-2026-12-11-serving-pipeline-design-2-report.md`),
checking only round 1's four open Highs: 4 rulings, 0 undecided, 2 High open; every change applied, which closes both.

- High 1 (encoded cap, decoder allowance) — completed: `add frame` reports retained bytes and the cap is checked per
  frame (WebP and AVIF hold frames until finish); the encoder table is keyed by format and options and measured per
  row, animated cases included (A13); decoders' cumulative frame charges stated, A12's 300-frame clause replaced by
  the largest admitted full-canvas case the first task records, and the 1024×576 300-frame WebP refused.
- Push encoders, A2's reference, A35 — the answer stands; tightened: PNG keeps the previous frame (reserved) and
  writes changed regions, `Animate` to PNG with `ColorType` or `BitDepth` refused; one kept frame encodes as a still
  (A12); A35 is byte equality for WebP, GIF `Local` and AVIF on two or more frames.
- High 3 (A8 measure) — completed: N after a forced collection less pool-owned arrays and the baseline, plus rented
  bytes in elements × element size; samples at pool events, `AllocationHook.Requested` and every 1/32 of the budget,
  proven by a calibration test (A8); child process; native zlib state outside the budget.
- High 4 (divisor) — the answer stands; k counts allocated whole-image buffers (JPEG 1), the decoded-size floor in
  the README, the stop extended to a divisor that refuses A1's or A9's case, A9 under the default budget, and the
  Riskiest assumption's last sentence corrected.
- Nit: the capped stream grows in fixed chunks up to its cap.
