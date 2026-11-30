# Shared codec primitives — design

**Written 2026-11-28.** M1 epic #6 of the portable media stack
(`docs/dforge/specs/2026-11-24-portable-media-stack-design.md`, R12; R2 defines how every parser fails, R6 how ported
code is credited). darkraise-framework at `37aa3b2d`.

**Execution strategy:** sequential — inline execution; two plans on `feat/shared-codec-primitives` in the worktree
`../darkraise-framework-shared-codec-primitives`, each task verified by a push (programme constraint 3).

**Depth:** full — new-subsystem

## Decisions

Every clarifying question and approach choice, with the owner's answer (2026-11-28).

1. **Process.** "Full dforge flow (Recommended)".
2. **How much of R12 to build before a codec consumes it (the approach).** Asked: shared variants now, everything in
   R12 now, or build nothing ahead (the do-less option, each codec epic writes what it needs and the second consumer
   extracts it). Answer: **"Shared variants now (Recommended)"**: every R12 family is built now, but only the
   variants that two or more named epics share or that an M2 epic needs first; variants used by one codec stay in that
   codec's epic. Existing duplicates in the repository move onto the primitives as their first consumers.
3. **Visibility.** Asked: internal, public, or the container readers public only. Answer: **"Internal
   (Recommended)"**: no new public type; R7's documentation and stability rules do not apply to the primitives. The
   existing public `PixelConverter` keeps its signature and gains supported pairs.
4. **Container writers.** Asked: the IFD writer only, all three writers, or parsers only. Answer: **"IFD writer only
   (Recommended)"**: shared by M2's EXIF write-back (R34) and M5's TIFF encode (R21). The RIFF and ISOBMFF writers
   belong to the first epic that writes them.
5. **Fidelity of the JPEG-family transforms and colour kernels.** Asked: bit-exact libjpeg-turbo, own float kernels
   within a tolerance, or both selectable. Answer: **"Bit-exact libjpeg-turbo (Recommended)"**: libjpeg-turbo's
   accurate integer IDCT and FDCT, scaled IDCTs, quantizer, colour constants and fancy upsampling are ported
   (constraint 2), and every SIMD path equals the scalar path bit for bit, so M2's JPEG epic can state a zero tolerance.
6. **Fuzz targets.** Asked: the three container parsers with a 1-hour campaign each, those plus one target per
   entropy decoder family, or registration only. Answer: **"Containers, 1 h each (Recommended)"**: `tiff-ifd`, `riff`
   and `isobmff`, each proven by one `fuzz_minutes=60` dispatch. Entropy decoders and transforms are fuzzed through
   their codecs' targets from M2 on; here their R2 behaviour is proven by unit tests on malformed streams.
7. **SIMD widths.** Asked: 128 and 256 bits with the bench published at x86-64-v3, 128 bits only (the do-less
   option), or both widths with the bench unchanged. Answer: **"128 + 256, bench at v3 (Recommended)"**: scalar,
   `Vector128` and `Vector256` paths, all bit-identical; `darkraise-bench` publishes with `IlcInstructionSet=x86-64-v3`
   on x64; the README tells NativeAOT consumers to do the same. Context given with the question: under NativeAOT an
   ISA check folds to the build's instruction-set baseline (darkmem fact, verified in darkfoto 2026-07-06), and every
   bench report so far shows `"simd":{"vector128":true,"vector256":false}` on an AVX2-capable AMD EPYC-Milan pool host
   (`tests/Darkraise.Benchmarks/results.jsonl`, runs 46003742767, 46006949465, 46008843439).

Rulings made while writing, not asked (the critic and Fable check them):

8. **Namespaces.** The primitives join the portable codec module that `CodecModuleBoundaryTests` polices:
   `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers` (PDF, fonts and media reuse them, so they
   sit under `Darkraise.IO` rather than `Darkraise.Imaging`), `Darkraise.Imaging.Codecs.Dct`, and the colour kernels in
   `Darkraise.Imaging.Pixels` beside `PixelConverter` (§3.1).
9. **Which variants are shared** (decision 2 applied, §2). In: MSB- and LSB-first bit I/O with JPEG byte stuffing and
   exp-Golomb; canonical Huffman decode in both bit orders and a length-limited code builder; the QM decoder (JPEG
   arithmetic, needed first by M2) and the VP8 boolean coder (WebP, VP8 and VP9 video); LZW in every GIF, TIFF and PDF flavour; the JPEG transforms; JPEG colour and resampling kernels; the
   YCbCr matrix kernel shared by AVIF, HEIC and video; the IFD reader and writer, the RIFF reader (flat chunk lists, as
   WebP uses them), the ISOBMFF reader
   with the HEIF item model and classic track sample tables (AVIF sequences and media containers share them). Out:
   the MQ decoder and encoder (JBIG2 and JPEG 2000 are one M4 epic, so neither clause admits it; Fable, spec R6),
   RIFF `LIST` trees (no AVI or WAV requirement exists; R7), the QM encoder, JPEG XL ANS, HEVC CABAC and AV1's range coder (each lives inside the one decoder that uses
   it), VP8/HEVC/AV1 transforms, chroma upsampling with non-JPEG siting, CCITT and JBIG2 tables (R23's epic), PackBits
   (PSD keeps its own; the TIFF epic decides), Deflate (the BCL's `ZLibStream`), fragmented MP4, BigTIFF writing.
   Decision 2's two clauses are alternatives: `QmDecoder` is in because M2's JPEG epic needs it first, although JPEG
   is its only user.
10. **Proof of bit-exactness in this epic.** No managed JPEG decoder exists yet, so this epic proves SIMD equals
    scalar, the scalar ports against double-precision references and recorded vectors, and the standards' published
    test sequences; the end-to-end zero-tolerance proof against `djpeg` is M2's JPEG conformance run, and a mismatch it
    finds is fixed in these kernels (§3.15).
11. **Which libjpeg-turbo the kernels equal.** libjpeg-turbo's C code and its SIMD code agree on every conformant
    stream but not on crafted ones: the SIMD dequantization multiplies in 16-bit lanes and its packs saturate, where
    the C code multiplies in 32 bits and range-limits through a `RANGE_MASK` table that wraps far outside the sample
    range. The C code itself computes in `JLONG`, 64 bits on Linux and macOS and 32 on Windows. Every path here
    (scalar, `V128`, `V256`) computes in fixed widths (§3.6), so its output is defined for every input and identical
    on every path and platform, and it equals libjpeg-turbo's C code built for LP64 whenever no intermediate leaves
    32 bits; the plan's first task derives the largest dequantized-coefficient magnitude B for which that holds. M2's
    zero tolerance is stated for streams whose dequantized coefficients are within B (Fable, spec R5).
12. **IFD loop behaviour (A18).** Asked at the spec review: end the chain, fail the file, or a per-caller switch.
    Answer: **"End the chain (Recommended)"**: libtiff's behaviour; the IFDs already read are kept and
    `LoopDetected` reports the loop.
13. **Early CI.** Asked at the spec review (macOS and Windows run only on dispatch). Answer: **"No early run
    (Recommended)"**.

Early CI: none

From the project's standing rules (CLAUDE.md: "End of a plan or phase: commit locally, keep the branch, no merge and
no push unless told. Do not ask."; the primary checkout stays on `master`), not asked:

Finish: keep

Worktree: worktree

## 1. Goal and scope

After this epic each R12 primitive exists once in core, with a tested contract, and the M2-M11 codec epics build on
it instead of writing their own. The repository's existing duplicates (GIF's LZW and bit packer; the IFD walks in
`DcpReader`, `CameraProfileStore.ReadHeaderTags` and `DocumentFormatSniffer`; `WebPContainer`'s RIFF walk and its
`RiffChunk`) are gone, and `PixelConverter` supports the conversions the codec architecture
spec deferred to this epic.

In: §2's components, their SIMD paths, three fuzz targets and their proving campaigns, the bench's x86-64-v3 publish,
the README note, the migrations of §3.13, notices for ported files.

Out: every format codec (M2 on), metadata parsing (R34), ICC application and Lab (R32), the variants ruled out in
Decision 9, benchmark rows for the primitives (no native reference does the same work; their speed is measured
through the codec rows from M2 on).

## 2. Components

All internal, in `src/Darkraise`, referencing only the BCL.

| Namespace | Holds |
|---|---|
| `Darkraise.IO` | `AllocationHook` (new, internal): the typed `Allocate<T>(count)` and the request hook `CodecBuffers` and the readers report to |
| `Darkraise.IO.Bits` | `MsbBitReader`, `LsbBitReader` (ref structs over a span), `MsbBitWriter`, `LsbBitWriter` |
| `Darkraise.IO.Compression` | `HuffmanDecodeTable`, `HuffmanCodeBuilder`, `QmDecoder`, `BoolDecoder`, `BoolEncoder`, `LzwDecoder`, `LzwEncoder`, `LzwOptions` |
| `Darkraise.IO.Containers` | `ContainerLimits`; `TiffReader`, `TiffHeaderRules`, `TiffIfd`, `TiffEntry`, `TiffIfdWriter`; `RiffReader`, `RiffChunk`; `IsoBmffReader`, `IsoBox`, `HeifMeta`, `HeifItem`, `IsoTrack` |
| `Darkraise.Imaging.Codecs.Dct` | `JpegIdct` (8x8 accurate integer, 8- and 12-bit; scaled 4x4, 2x2, 1x1), `JpegFdct` (accurate integer with quantization) |
| `Darkraise.Imaging.Pixels` | `JpegColor` (YCbCr, YCCK, gray, RGB conversions), `JpegResample` (up- and downsampling), `YCbCrMatrix`, `SimdSupport`; `PixelConverter` widened |

Names are the design's; the plan may adjust a name, never a contract.

## 3. Design

### 3.1 Module boundary and visibility

`CodecModuleBoundaryTests.InModule` grows from `Darkraise.IO` to `Darkraise.IO` and every `Darkraise.IO.*` namespace;
`Darkraise.Imaging.Codecs.Dct` is inside it already by prefix. The allowlist is unchanged: the primitives use nothing
in core outside the module except `SizeI`, `RectI` and `FileFormatException` subclasses. A new architecture test fails
when any type in `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers`,
`Darkraise.Imaging.Codecs.Dct`, or one of the new `Pixels` kernel types is public. `Darkraise.Imaging.Formats` (DCP,
the sniffer) may use the primitives: the module boundary limits what the module references, not who references it.

### 3.2 Bit I/O

Readers are ref structs over a `ReadOnlySpan<byte>` (the codec owns buffering: a JPEG scan, a TIFF strip or a VP8L
stream is in memory when it is entropy-decoded), with a 64-bit accumulator.

- `Read(n)` and `Peek(n)` for `n` in 0-32, `Skip(n)`, `AlignToByte()`, `BytePosition` (the next unread byte after
  alignment), `BitsRemaining`.
- Past the end, the reader supplies zero bits and counts them in `OverrunBits`; it never throws (exp-Golomb reads excepted:
  32 zero bits past the end are a prefix over 31 zeros, malformed as A2 says) and never reads outside
  the span. A codec decides whether an overrun is a truncation warning (JPEG, R15) or an error.
- `MsbBitReader` takes a stuffing mode, `None` or `Jpeg`. In `Jpeg` mode `FF 00` yields `FF`; `FF` followed by `FF`
  fill bytes and then a non-zero byte is a marker: the reader stops consuming, exposes `Marker` (the byte after the
  fill) and `MarkerPosition` (the offset of the `FF` immediately before the marker code, after any fill bytes), and
  supplies zero bits from then on (counted as overrun only when consumed). A lone `FF` as the span's last byte is not
  data: the reader stops there and supplies zero bits.
- `MsbBitReader.ReadUe()` and `ReadSe()` read exp-Golomb codes of up to 32 significant bits; a prefix of more than
  31 zeros is a `MalformedFileException`.
- Writers append to an `IBufferWriter<byte>`: `Write(value, n)` for `n` in 0-32, `PadToByte(bool ones)` (JPEG pads
  with ones), `Flush()`. `MsbBitWriter` in `Jpeg` mode writes `00` after every `FF` it emits. GIF's 255-byte sub-block
  framing stays in the GIF codec.

### 3.3 Huffman

`HuffmanDecodeTable` is built either from JPEG's `BITS` and `HUFFVAL` (symbols in the order given) or from one code
length per symbol (canonical codes in symbol order, VP8L/Deflate style), for a bit order (MSB: codes read high bit
first, JPEG; LSB: codes read low bit first, VP8L and JPEG XL prefix codes) and a maximum length up to 16. Decoding is
a primary lookup of up to 10 bits plus secondary tables, one symbol per call from the matching reader.

- More codes than the lengths allow (over-subscribed) is a `MalformedFileException` at build.
- An incomplete code set is accepted only when the caller allows it (JPEG does; VP8L does not, except its single-symbol
  zero-length case, which decodes that symbol consuming no bits). Reading an unassigned code is a
  `MalformedFileException`.
- `HuffmanCodeBuilder.BuildLengths(frequencies, maxLength)` returns optimal lengths of at most `maxLength` (1-16) for
  the symbols with a non-zero frequency (package-merge), complete for two or more symbols, deterministic (ties broken by
  symbol index); `CanonicalCodes(lengths, bitOrder)` returns each symbol's code as the writer emits it. A JPEG encoder
  that reserves the all-ones code (T.81 K.2) passes one extra pseudo-symbol.

### 3.4 Arithmetic coders

- `QmDecoder`: T.81 Annex D's adaptive binary decoder as libjpeg-turbo's `jdarith.c` implements it (its `arith_decode`
  and the `jaricom.c` probability table), with per-context state owned by the caller. Byte input skips `FF 00`
  stuffing and stops at a marker, then supplies zeros, as libjpeg-turbo does.
- `BoolDecoder` and `BoolEncoder`: RFC 6386 §7's boolean entropy coder (8-bit probabilities), ported from the RFC's
  reference code; `ReadLiteral(n)` and `WriteLiteral(n)`. Past the end the decoder supplies zeros, as libvpx does.

None throws on exhausted input; a codec that needs to know asks `Overrun`.

### 3.5 LZW

`LzwOptions`: bit order (LSB for GIF and pre-6.0 TIFF; MSB for TIFF 6.0 and PDF), early change (0 for GIF and PDF's
`/EarlyChange 0`, 1 for TIFF and PDF's default), minimum code size (1-8 for GIF decode, 2-8 for GIF encode; 8 otherwise); the maximum code size is 12 for every
flavour.

- `LzwDecoder.Decode(input, output)` returns the bytes written and a status: `End` (end-of-information code read),
  `OutputFull` (the output span is full: the caller sized it to what the strip or frame needs, which is R2's
  decompressed-size cap), `InputExhausted` (no end code; the bytes written are kept, as GIF and TIFF readers
  tolerate) or `Corrupt` (a code above the next free code; the bytes before it are kept and the codec decides whether
  that is fatal, throwing a `MalformedFileException` if so). It handles the KwKwK case; a full table without a Clear
  keeps decoding at 12 bits without adding entries. The decoder keeps its state between calls, so a
  GIF decoder can feed sub-blocks as it reads them.
- `LzwEncoder` emits Clear first, then codes, a Clear when the table is full (4,096 codes with early change 0, as
  today's GIF encoder does; 4,094 with early change 1, as libtiff writes), and the end code.
  With GIF's options its output is byte-identical to today's `GifLzw` (§3.13), except where a decoder widens on the
  last code: there `GifLzw` wrote the end code one bit narrow and `LzwEncoder` writes it at the widened width, as
  libtiff's `LZWPostEncode` does (FR1). The GIF codec passes it an
  `IBufferWriter<byte>` that frames 255-byte sub-blocks and writes each to the stream as it fills, so a frame's
  compressed data is not buffered whole, as today.

### 3.6 DCT

Ported from libjpeg-turbo's C code (`jidctint.c`, `jidctred.c`, `jfdctint.c`, `jcdctmgr.c`), bit-exact with it over
its 32-bit dequantization and `RANGE_MASK` range limiting included (Decision 11). The kernels with vector paths
(`Islow8x8` 8-bit, `JpegFdct.Islow8x8`, `Quantize`) compute in 32-bit two's-complement wrapping arithmetic on every
path (unchecked `int`, 32-bit lanes) with libjpeg-turbo's storage types (coefficients and 8-bit multipliers as
`short`); the scalar-only kernels (12-bit, reduced-size) use 64-bit intermediates wherever the C code uses `JLONG` and
32 bits where it stores to its `int` workspace:

- `JpegIdct.Islow8x8`: 64 coefficients in natural order, the component's dequantization multipliers, and an output of
  8 rows at a stride; 8-bit samples with libjpeg-turbo's range limiting, and a 12-bit variant (`PASS1_BITS` 1,
  12-bit range limit) for extended JPEG.
- `JpegIdct.Islow4x4`, `Islow2x2`, `Islow1x1`: the reduced-size IDCTs for DCT-domain scaled decode at 1/2, 1/4 and 1/8
  (R15, R33), 8- and 12-bit.
- `JpegFdct.Islow8x8` plus `Quantize`: forward DCT of 8-bit samples and libjpeg-turbo's reciprocal-based
  quantization (`compute_reciprocal`), so an encoder's coefficients equal `cjpeg`'s.

`Islow8x8` (8-bit), `JpegFdct.Islow8x8` and `Quantize` have scalar, `Vector128` and `Vector256` paths (§3.8); the
12-bit and reduced-size IDCTs are scalar only.

### 3.7 Colour kernels and PixelConverter

**JPEG colour and resampling** (`JpegColor`, `JpegResample`), ported from libjpeg-turbo (`jdcolor.c`, `jccolor.c`,
`jdsample.c`, `jcsample.c`), bit-exact, row-oriented over plane spans:

- YCbCr to RGB (and to RGBA/BGRA with opaque alpha), YCbCr to gray (the Y plane), gray to RGB, YCCK to CMYK; RGB to
  YCbCr and RGB to gray for encode.
- Fancy upsampling h2v1, h1v2 and h2v2 (libjpeg-turbo's triangle filters with their alternating rounding bias, taking
  the context rows above and below), box upsampling for every integer ratio (2:1 included, which libjpeg-turbo uses
  when fancy upsampling is off or the scaled output is too small for it), and downsampling h2v1, h2v2 and box
  (smoothing off).
- Every kernel in this list exists at 8 bits and, scalar, at the 12 and 16 bits libjpeg-turbo 3.x builds its colour
  and sampling code for (extended 12-bit and lossless 2-16-bit JPEG, R15); the plan's first task confirms that set
  against libjpeg-turbo's build files.
- `Vector128`/`Vector256` paths for YCbCr↔RGB and the h2v1/h2v2 up- and downsampling; the rest scalar.

**`YCbCrMatrix`** converts 4:4:4 planes of 8-16-bit samples to interleaved RGB(A) 8 or 16 bit for BT.601, BT.709 and
BT.2020 non-constant-luminance coefficients, full or limited range, in fixed point (within ±1 of a double-precision
reference). It serves AVIF, HEIC and video; their chroma upsampling, which depends on signalled chroma siting, stays in
their epics. Scalar, `Vector128` and `Vector256` paths.

**`PixelConverter`** keeps its signature and behaviour for today's pairs and supports every pair of interleaved
formats whose source is any `Gray`, `GrayAlpha` or RGB-model format (any channel order, alpha first or last), or
`Cmyk8`/`Cmyk16` (plain or `Inverted`), and whose target is any `Gray`, `GrayAlpha` or RGB-model format; samples
`UInt8`, `UInt16`, `Float16` or `Float32`; alpha `None`, `Straight` or `Premultiplied`:

- Order: alpha and colour-model arithmetic run at the wider of the source and target sample types (float is the
  widest), so a value is widened before them and narrowed after; when both formats are premultiplied no alpha step
  runs; CMYK to gray goes through RGB.
- Depth: today's integer formulas; integer to float divides by the maximum; float to integer clamps to [0, 1],
  maps NaN to 0, multiplies by the maximum and rounds half to even; float to float keeps values outside [0, 1].
- Alpha: a missing alpha becomes the maximum; straight to premultiplied `c' = (c·a + max/2) / max`; premultiplied to
  straight `c = a == 0 ? 0 : min(max, (c'·max + a/2) / a)`; in float, `c·a` and `a == 0 ? 0 : c / a`; a target without alpha receives the straight colour.
- Colour to gray uses BT.601 weights, as libjpeg-turbo's `rgb_gray_convert` does: for 8 bit
  `(19595 R + 38470 G + 7471 B + 32768) >> 16`, the same fixed-point weights in 64-bit arithmetic for 16 bit, and
  0.299, 0.587, 0.114 for float.
- CMYK to RGB: plain samples are ink amounts, `R = (max − C)(max − K) / max` rounded (likewise G from M, B from Y);
  `Inverted` samples (Adobe) store `max − ink`, so `R = C·K / max` rounded.
- Planar, `YCbCr` and `Lab` sources, `Cmyk`, `YCbCr` and `Lab` targets still throw `NotSupportedException` naming both
  formats: planar JPEG data goes through `JpegColor`, Lab is R32's.
- `Vector128`/`Vector256` paths for the 8-bit channel permutations (RGB, RGBA, BGRA and their alpha-first orders),
  gray expansion and 8/16-bit depth changes; the rest scalar.

### 3.8 SIMD paths and the AOT baseline

Each kernel with SIMD has three internal entry points, `Scalar`, `V128` and `V256`, and one dispatching entry point
that picks once per process: `V256` when `Vector256.IsHardwareAccelerated` (x64 with AVX2), else `V128` when
`Vector128.IsHardwareAccelerated` (SSE4.2 at the default x86-64-v2 AOT baseline, AdvSimd on arm64), else `Scalar`.
The detection lives in `SimdSupport` inside the module, which exposes its own internal level; the public
`KernelDispatch.DetectedLevel` (outside the module) maps that level to `SimdLevel`, so detection exists once and the
module never references `Darkraise.Imaging.Kernels`. The paths are written with the cross-platform `Vector128`/`Vector256`
operations. Where those have no equivalent operation (a 16x16-to-32-bit multiply-add of pairs, a byte shuffle), the
operation lives in one internal helper that takes the ISA-specific intrinsic (`Sse2`, `Ssse3`, `Avx2`, `AdvSimd`)
under its `IsSupported` check and otherwise a cross-platform fallback; both branches are internal entry points the
tests call directly. Integer arithmetic only, so a path's output does not depend on the ISA.

Under NativeAOT the checks fold to the build's `IlcInstructionSet`. `tests/Darkraise.Benchmarks/Darkraise.Benchmarks.csproj`
sets `IlcInstructionSet` to `x86-64-v3` when its `RuntimeIdentifier` is `linux-x64` or `win-x64`, so R4's rows
measure the 256-bit paths. `tools/benchmarks/run.py`'s `run()` checks, before it starts `darkraise-bench list` and only
when `platform.machine()` is x86-64 (an arm64 host's `/proc/cpuinfo` has no `flags` line), that a Linux host's
`/proc/cpuinfo` flags include every x86-64-v3 requirement .NET checks at start-up (`avx2`, `bmi1`,
`bmi2`, `fma`, `abm` for LZCNT, `movbe`); a missing flag is a report error naming each one, so the job fails with
`::error::` rather than an unexplained exit code. The bench ledger's PNG baselines were measured at the default
baseline; the first bench dispatch after the change keeps a ledger line as the new baseline. The benchmark harness
spec chose the default baseline as "what a NuGet consumer's AOT app gets"
(`docs/dforge/specs/2026-11-27-portable-benchmark-harness-design.md`); its README and that spec get a dated note that
R4 rows measure x86-64-v3 from this epic on (Decision 7). `src/Darkraise/Imaging/README.md` tells NativeAOT consumers
on x64 to set `<IlcInstructionSet>x86-64-v3</IlcInstructionSet>` to reach the 256-bit paths, and that without it the
128-bit paths run.

### 3.9 Container limits and failures

`ContainerLimits` (internal record struct, plain constructor) holds `MaxNestingDepth` (sub-IFD depth, box nesting),
`MaxChainLength` (IFDs in a chain, HEIF items), `MaxValueBytes` (bytes allocated for any single value, box payload or
table), `MaxTotalBytes` (the running sum of every byte one reader allocates: a `TiffReader`, a `RiffReader`, or an
`IsoBmffReader` together with the `HeifMeta` and `IsoTrack` built on it, counting entry tables, values, payloads, item
data and sample tables; reads into a caller's span do not count) and `MaxEntries` (65,535 by default). Image codecs
build it with `DecodeLimits.ToContainerLimits()` (internal, in `Darkraise.Imaging.Codecs`: `MaxNestingDepth`,
`MaxFrames` to `MaxChainLength`, `MaxDecompressedBytes` to both `MaxValueBytes` and `MaxTotalBytes`), so PDF and media
callers never build image limits. Track samples have no count cap of their own (§3.12). The readers read from an
`IByteSource`.

`MaxTotalBytes` exists because TIFF IFDs and HEIF extents may alias the same bytes: without it a sub-1 MiB file can
declare gigabytes of tables that each pass their own per-structure cap.

- Every declared count and size is checked, in 64-bit checked arithmetic, against the bytes the source holds from that
  offset before anything is allocated for it: one that runs past them is a `MalformedFileException`; one over a cap is
  an `ImageLimitExceededException`. A cap applies to the bytes the reader would allocate, not to the stored size: a
  widening read of N BYTE values allocates 8N bytes, and a read whose allocation would exceed `MaxValueBytes`,
  `Array.MaxLength` elements or what remains of `MaxTotalBytes` is refused with `ImageLimitExceededException` before
  allocating.
- Every array a reader allocates from a declared count comes from `AllocationHook.Allocate<T>(count)`, a new internal
  type in `Darkraise.IO` (the module's rule is that `Darkraise.IO` never references `Darkraise.Imaging.Codecs`).
  It reports each request in bytes to one internal hook of type `Action<long>` (8N bytes for a widening read does not
  fit an `int`). `CodecBuffers.Rent` and `Allocate` report to the same hook, and `CodecBuffers.AcquiredForTests`
  keeps its `Action<int>?` type and forwards to it: setting it sets the hook to a wrapper that passes each request
  clamped to `int.MaxValue` (still over every budget), so the fuzz oracle's request budgets and today's tests see
  every request unchanged (R8).
- A feature the reader recognises but does not support is an `UnsupportedFormatException`.
- Every message names the structure (tag, chunk FourCC or box type), its offset and the declared size against the
  available or allowed one, as DCP's do today; §3.10 fixes the wording of the value-range message.
- Each reader checks its `CancellationToken` once per IFD, chunk, box, item and every 4,096 entries or samples.
- No reader throws `IndexOutOfRangeException`, `OverflowException`, `OutOfMemoryException` or recurses without the
  depth cap; the fuzz targets (§3.14) check it.
- Tolerated damage is reported, never silent: `TiffReader.LoopDetected`, `TiffIfd.NextOffsetMissing`,
  `RiffReader.IsTruncated` and the bit and
  arithmetic readers' overrun counts are exposed, and each codec epic turns them into the decode warning M2's JPEG
  epic adds to the codec contract for R15's truncation warning (none exists today), with a message naming the offset.

### 3.10 TIFF IFD reader and writer

`TiffReader.Open(source, baseOffset, limits, rules)` reads the header at `baseOffset` (all offsets are relative to it,
so EXIF inside a JPEG APP1 segment reads the same way as a file). `TiffHeaderRules` says what the caller accepts: the
byte orders (`II`, `MM` or both), classic (42), BigTIFF (43, with its offset size 8 and reserved 0 checked) and any
extra magics (DCP's `0x4352`; the vendor raw epic adds ORF's and RW2's). `TiffHeaderRules.Tiff` accepts both orders,
42 and 43; DCP accepts `II` with `0x4352` only. A header outside the rules is a `MalformedFileException` whose message
names what was found and where (`magic 0x002A at 2 is not 0x4352`); `ByteOrder`, `Magic` and `IsBigTiff` are exposed.

- `ReadIfd(offset)` returns the entries in file order (tag, type, count, inline value or offset; duplicates kept,
  `Find` returns the first) and the next-IFD offset. It checks only that the offset lies past the header and the entry
  table fits the source and `MaxEntries`; value ranges are checked when a value is read, so a probe that never reads a
  value never fails on one. A next-IFD field that lies past the end of the source reads as 0 and sets
  `TiffIfd.NextOffsetMissing`, as libtiff reads it (inference), so a file or front buffer that ends right after the
  entry table stays accepted, as today's three IFD walks accept it. `TiffIfd.ValidateValueRanges()` checks every entry's value range up front (or only the types a filter names), for readers
  such as DCP that refuse a file with any out-of-range value; its failure reads
  `tag 0x<TAG> points at <offset>+<size>, past its <length>-byte input`, the wording DCP's corpus pins.
- Every TIFF 6.0 and BigTIFF type is decoded (BYTE through DOUBLE, IFD, LONG8, SLONG8, IFD8); an entry of an unknown
  type is kept with no readable value, as TIFF 6.0 tells readers.
- Typed value reads into a new array or a caller's span, with §3.9's checks: `ReadUInt64s` accepts BYTE, SHORT, LONG,
  LONG8, IFD and IFD8; `ReadInt64s` those plus SBYTE, SSHORT, SLONG and SLONG8; `ReadRationals` RATIONAL and
  SRATIONAL as numerator/denominator pairs, with no division; `ReadDoubles` every numeric type (a zero denominator
  gives infinity or NaN, and the caller decides); `ReadBytes` the raw bytes of any known type; `ReadAscii` ASCII only,
  up to the first NUL. Any other entry type is a `MalformedFileException` naming the tag, its type and the read.
- `ReadChain()` follows next-IFD offsets until 0, `MaxChainLength`, or an offset already visited: a loop ends the chain
  there without an exception, as libtiff does, and `LoopDetected` reports it (Decision 12).
- `ReadSubIfds(entry)` follows a SubIFDs (330), EXIF (34665), GPS (34853) or Interoperability (40965) pointer, or any
  LONG/IFD-typed pointer the caller names, under `MaxNestingDepth`, skipping an offset already visited.

`TiffIfdWriter` builds classic TIFF IFDs in either byte order: entries are added with a type and typed values; a
duplicate tag or values that do not fit the type throw `ArgumentException`. Sub-IFDs hang off pointer tags and a next
IFD off each IFD. Entries are sorted by tag, and values of up to 4 bytes are inline. A value added with `Pin(offset)`
is placed at exactly that offset, even an odd one, which is how EXIF write-back keeps a maker note whose internal
pointers are relative to the TIFF header where it was (R34).

`Layout(startOffset)` reserves every pinned range first, then places each IFD and each unpinned out-of-line value, in
order, at the first word-aligned offset at or after `startOffset` where it fits without touching a reserved range (an
IFD is never split). It fails with `InvalidOperationException` only when a pin overlaps the header, lies below
`startOffset` or overlaps another pin, or when the layout passes 4 GiB. It returns the total size, each IFD's offset,
the offset of each IFD's next-IFD field and the offset assigned to each out-of-line value, so a TIFF encoder can place
image data before or after the IFDs, link a page it writes later, and call `SetValues(tag, values)` for its strip or
tile offsets; `SetValues` with a different count or type throws `InvalidOperationException`. `WriteTo(span)` writes
exactly the laid-out bytes, optionally preceded by the 8-byte header, filling gaps with zeros.

### 3.11 RIFF reader

`RiffReader.Open(source, limits)` reads `RIFF`, the declared size and the form type (`RIFX` and `RF64` are an
`UnsupportedFormatException`). `Chunks()` yields each chunk's FourCC, data offset and size inside the RIFF region;
`ChunksIn(offset, length)` reads a chunk list that sits inside a payload after a fixed header (WebP's `ANMF` after its
16 bytes), under `MaxNestingDepth`. `LIST` trees are not read (Decision 9: no AVI or WAV requirement exists).
Odd-sized chunks skip their pad byte; a missing pad byte at the very end of the source is tolerated. The region ends at
the declared size or the source's end, whichever comes first, and `IsTruncated` says when the source ended first; a
chunk whose header or data runs past its parent's region is a `MalformedFileException` when it is reached, after the
chunks before it were yielded. Data beyond the declared size is ignored.

### 3.12 ISOBMFF reader, HEIF items and track tables

`IsoBmffReader` reads box headers inside a range: 32-bit size, 64-bit `largesize` when the size is 1, "to the end of
the range" when it is 0 (only for the last box of a range), and the 16-byte user type of a `uuid` box.
`ReadFullBoxHeader` reads version and flags. `Children(box)` reads a container box's children under `MaxNestingDepth`;
a size below its header, or a box past its range, is a `MalformedFileException`. `ReadPayload(box)` reads a payload
under `MaxValueBytes`.

`HeifMeta.Read(meta)` reads the HEIF item model of a `meta` box (ISO/IEC 23008-12): `hdlr`, `pitm` (v0, v1),
`iinf` with `infe` v2 and v3 (id, type, name, content type, URI type, hidden flag), `iloc` v0-v2 (offset, length,
base-offset and index sizes; construction methods 0 and 1; method 2 and a non-zero data reference index are an
`UnsupportedFormatException`), `iref` v0 and v1 (every reference type), `iprp` with one `ipco` and any number of `ipma`
v0/v1 (7- or 15-bit indices, the essential bit), and `idat`; the item count is capped by `MaxChainLength`.
`ReadItemData(item)` concatenates its extents (a zero length runs to the end of the file or `idat`) under
`MaxValueBytes`. Typed properties: `ispe`, `pixi`, `colr` (`nclx` fields, or the ICC bytes of `prof`/`rICC`), `irot`,
`imir`, `clap` and `auxC`; any other property, codec configurations (`av1C`, `hvcC`) included, is returned as its box.
`HeifMeta.ReadGrid(item)` parses an image grid payload (rows, columns, output size at 16 or 32 bits).

`IsoTrack.Read(trak)` reads `tkhd` (v0, v1: id), `mdhd` (v0, v1: timescale, duration), `hdlr`, the `stsd` sample
entries as boxes, and keeps `stts`, `ctts` (v0, v1), `stsc`, `stsz` or `stz2` (4-, 8- or 16-bit fields), `stco` or
`co64` and `stss` (absent: every sample is a sync sample) in their stored, run-length form. `SampleCount` (up to
2^32 − 1), `Sample(i)` (offset, size, decode time and duration, composition offset, sync flag) in logarithmic time and
a forward enumerator answer from those tables without expanding them, so memory is at most a fixed multiple of the
tables' stored bytes (the plan states the multiple: logarithmic `Sample(i)` needs cumulative arrays wider than the
stored fields), with `MaxValueBytes` and `MaxTotalBytes` applied to the allocated bytes, whatever the declared sample
count; the tables must agree (the same sample
count from `stts` and `stsz`, every `stsc` chunk index within `stco`), or the read is a `MalformedFileException`. A
codec applies its own frame cap to the samples it decodes. Fragmented files (`moof`) are R59's.

### 3.13 Migrations (first consumers)

Each migration keeps the consumer's accepted inputs, its exception types and the message fragments its tests pin.
Consumers that hold a span today keep their public span signatures: `DcpReader.Read` and
`WebPContainer.Read`/`TopLevelChunks` gain internal `ReadOnlyMemory<byte>` overloads, which `CameraProfileStore` and
`WebPAnimationWriter` call, and the span overloads copy the span into an array once to back the `IByteSource`.

- **GIF:** `GifLzw` and its `BitPacker` are deleted; `GifCodec` encodes through `LzwEncoder` (LSB, early change 0)
  and its sub-block writer (§3.5). Before the deletion, the plan records the bytes today's encoder writes for
  `GifCodecTests`' frames and for `GifLzwTests`' cases as goldens; after it, the output is byte-identical, except the
  `two-frames` golden, whose first frame ends at that edge and is re-recorded from `LzwEncoder` (FR1).
  `GifLzwTests`' cases move to the LZW tests.
- **DCP:** `DcpReader` opens with DCP's rules (`II`, `0x4352`), reads its IFD, calls `ValidateValueRanges()` for the
  types DCP has a size for (the others it skips, as today, FR4) and reads
  its tag values through the typed reads; its own entry loop is gone. Its entry cap stays a `MalformedFileException`
  with today's message: it reads the IFD with the default `MaxEntries` and checks the returned entry count against
  `FormatCaps.DcpIfdEntries` itself, throwing today's message with the count. `CameraProfileStore.ReadHeaderTags`
  reads IFD0's two ASCII tags through `TiffReader` over `ByteSource.FromFile`, reading only those values, makes the
  same entry-count check, and still skips an entry of the wrong type or a count of 0 or over 1,024 by checking the
  `TiffEntry` before the typed read. Both catches in `CameraProfileStore` (in `Index` and `ReadSelection`) widen from
  `MalformedFileException` to `FileFormatException`, so any format failure skips the profile.
  `DcpReaderTests`, `DcpMalformedCorpusTests` (every pinned fragment), `DcpInterpolationTests` and the `dcp` corpus
  pass unchanged.
- **Sniffer:** `DocumentFormatSniffer.ReadIfd0Markers` reads IFD0 through `TiffReader` over `ByteSource.FromMemory` of
  the front buffer it already holds, reading tags only, and returns `(false, false)` on any `FileFormatException`, as
  it returns today for every damaged case; its decisions and tests are unchanged.
- **WebP container:** `WebPContainer`'s `Walk` and its `RiffChunk` are deleted; it reads chunks through `RiffReader`
  (`ChunksIn` for `ANMF`). It keeps its stricter rule, refusing a RIFF size past the file's end, by checking
  `IsTruncated` and throwing its own message, and maps `RiffReader`'s `UnsupportedFormatException` (`RIFX`, `RF64`)
  to its "not a RIFF/WEBP file" `MalformedFileException`, keeping today's type; `WebPContainerTests` and
  `WebPAnimationWriterTests` pass unchanged.
- **PixelConverter:** today's pairs give byte-identical output (§3.7). Two existing assertions are superseded and
  change with it: `PixelConverterTests.UnsupportedPairs_ThrowNamingBothFormats` keeps only its planar case (pair 5;
  pairs 0-4 and 6, colour to gray, premultiplied, CMYK and float targets, become supported conversions with expected
  values), and `ConvertingSinkTests.UnsupportedPair_ThrowsCodecUnavailableFromBegin` moves from `Cmyk8` to a pair
  that stays unsupported, such as a `YCbCr` planar source.

### 3.14 Fuzz targets

Three targets in `tests/Darkraise.Imaging.Testing/Fuzzing`, registered in `FuzzTargets.All` with stores, seeds,
dictionaries and assets under `tests/assets/verification/fuzz/<id>/`, as the fuzz harness README requires. Each builds
its own `ContainerLimits`, as `png-decode` builds its own `DecodeLimits`: `MaxNestingDepth` 16, `MaxChainLength` 256,
`MaxEntries` 4,096, `MaxValueBytes` 8,388,608 (a 1 MiB BYTE value widened to 64 bits) and `MaxTotalBytes` 67,108,864.

- `tiff-ifd`: `TiffReader.Open` at offset 0 with `TiffHeaderRules.Tiff` plus DCP's magic, `ReadChain`, every sub-IFD
  pointer, `ValidateValueRanges()` and every entry's typed read. Seeds: files the IFD writer produces (classic, both
  byte orders, with EXIF/GPS sub-IFDs, a chain and a pinned value), a BigTIFF header case and a DCP-shaped file
  (magic `0x4352`) the writer produces; the `dcp` corpus is in Git LFS, which a campaign does not fetch, so none of it
  is a seed.
- `riff`: `RiffReader` over every chunk and `ANMF` payload, reading every chunk's data. Seeds: hand-built WebP-shaped
  files (`VP8 `, `VP8L`, `VP8X` with `ALPH`/`ANIM`/`ANMF`).
- `isobmff`: the box tree to the depth cap; `HeifMeta` when a `meta` box is present, every item's data and grid;
  `IsoTrack` for every `trak`, enumerating at most its first 4,096 samples and calling `Sample(i)` on the last index
  and on 16 evenly spaced ones (§3.12 allows 2^32 − 1 samples from a few hundred bytes, so enumerating all of them
  would be a hang finding). Seeds: hand-built HEIF files (primary item, grid, alpha `auxl`, thumbnail, `idat` item)
  and a two-sample track.

Budgets follow from those limits by arithmetic: `MaxRequest` 8,388,608; `IdentifyBudget` and `BufferBudget`
67,108,864 (the targets have no identify phase and never call `MarkIdentifyDone`); `HeapCeiling` 268,435,456. A figure
changes only with its derivation written in the target's source. Each target has the peak-input test the fuzz README's
step 5 requires: `tiff-ifd` the overlapping-IFD file of A19, `isobmff` one item whose extents alias the whole file and
A22's 2^32 − 1-sample track, `riff` a 1 MiB file of 8-byte chunks.

Each target's `SourcePaths` name its reader's own files one by one (the three readers share a namespace),
`ContainerLimits`, `AllocationHook`, `IO`'s byte-source files, `src/Darkraise/Imaging/Codecs/DecodeLimits.cs`,
`CodecBuffers.cs`, `FileFormatException.cs` and `ImagingException.cs`, as `png-decode` names its shared files.
`png-decode`'s `src/Darkraise/IO` and `src/Darkraise/Imaging/Pixels` directory entries narrow to the files it uses, in
the commit that first adds a file to either directory, so a primitive's edit does not change PNG's code hash (fuzz
harness Decision 7).

The workflow is wired for PNG today and changes with these targets. `ci.yml`'s `fuzz` job passes `--seeds` and
fetches `conformance.png` only for `png-decode`; since `run.py`'s `write_seeds` prepends selector bytes only to
`--seeds` directories, the new targets' inputs carry no selector byte and `run.py` is unchanged. The fuzz README's
"Adding a target" step 2 says a selector is optional, and its "Running a campaign" step 2 says the PngSuite is fetched
for `png-decode` only; `tools/tests/test_workflows.py` pins the changed strings. Each new target seeds from its
committed `corpus/`, written once by a manual generator (no `[Fact]`, as `DcpTestFixtures` is) before its first
dispatch and later replaced by `run.py take`.

Each target gets one `fuzz=<id> fuzz_minutes=60` dispatch; `run.py take` commits its ledger line and minimised corpus.
A real parser bug a campaign finds is fixed in this branch with its repro committed, and the target gets a second
dispatch.

### 3.15 Testing

All primitive tests are portable, in `tests/Darkraise.Tests` (`IO/Bits`, `IO/Compression`, `IO/Containers`,
`Imaging/Codecs/Dct`, `Imaging/Pixels`), with fixed random seeds.

- Readers against a bit-by-bit reference; writer/reader round trips; Huffman and LZW round trips over every option;
  the QM decoder against T.81 Annex K.4's test sequence, the boolean coder by round trip and against a vector from
  RFC 6386's reference decoder.
- Every SIMD path against the scalar path over at least 100,000 random inputs per kernel plus edge inputs (DC-only
  blocks, coefficients at ±(1023·q) and ±(2047·q) and products that overflow 16 bits, saturating samples, odd widths,
  row ends that are not a multiple of the vector width). `Scalar`, `V128` and `V256` all run on every host, since the
  cross-platform vector operations run in software where a width is not accelerated. Both branches of every
  ISA-specific helper run, and the helper-branch tests assert the ISA rather than assume it: on x64 they fail when
  `Ssse3.IsSupported` or `Avx2.IsSupported` is false, on arm64 when `AdvSimd.IsSupported` is false; nothing is
  skipped. The push suite covers x64 on the pool; one `macos=true` dispatch covers arm64.
- Scalar ports: each transform within ±1 of a double-precision reference on inputs whose result is in the sample
  range (for the reduced-size IDCTs, `jidctred.c`'s own formulas evaluated in doubles, since they are not a plain
  N-point IDCT), plus golden vectors recorded from the port itself, `RANGE_MASK` wrap included. The goldens are
  regression pins, not evidence of equality with libjpeg-turbo. A test-only scalar reference with 64-bit
  intermediates equals the shipped 8-bit `Islow8x8` on random blocks within the bound B (Decision 11). The 12- and
  16-bit kernels (the set the plan's first task records from libjpeg-turbo's build) and the reduced-size kernels are
  tested the same way. Bit-exactness with libjpeg-turbo end to end is proven by M2's JPEG conformance run
  (Decisions 10 and 11).
- Containers against hand-built fixtures, files the IFD writer writes, the `dcp` corpus (under `Category=Corpus`),
  and one malformed case per §3.9 rule.

### 3.16 Ported code

libjpeg-turbo (§3.4's QM decoder, §3.6, §3.7's JPEG kernels) and RFC 6386's reference code (§3.4's boolean coder) are
ported; everything else is written from its standard (T.81, TIFF 6.0, BigTIFF, the RIFF specification,
ISO/IEC 14496-12, ISO/IEC 23008-12). Each ported file carries the header constraint 2 requires: the origin, the
release tag ported from (libjpeg-turbo's latest 3.1 release at port time; RFC 6386 itself) and the owner's attestation
of 2026-11-24. `THIRD-PARTY-NOTICES.md` carries libjpeg-turbo's IJG, BSD-3-Clause and zlib notices and the RFC
6386 code's licence.

### 3.17 Delivery

Two plans on the one branch, in order:

1. **Coding and transforms:** §3.1-§3.8, §3.13's GIF and PixelConverter items, §3.16 for its files. After it the
   owner may merge, so the JPEG, PNG and GIF tracks can start.
2. **Containers:** §3.9-§3.12, §3.13's DCP, camera-profile store, sniffer and WebP container items, §3.14's targets
   and campaigns.

## Acceptance

A1. [test, high] `MsbBitReader` and `LsbBitReader` return, for every width 0-32 and over random streams, the values a bit-by-bit reference reads; `Peek` does not advance; `AlignToByte`, `BytePosition` and `BitsRemaining` match the reference; `ReadUe`/`ReadSe` read every value of a list spanning 0 to 2^32 − 2.
A2. [test, neg, high] Reading past the end of a reader's span yields zero bits counted in `OverrunBits` and never throws; in `Jpeg` mode `FF 00` reads as `FF`, `FF FF … FF D0` stops at the marker with `Marker` 0xD0 and `MarkerPosition` at its `FF`, and later bits are zeros; an exp-Golomb prefix over 31 zeros is a `MalformedFileException`.
A3. [test, high] Writers round-trip with the readers in both bit orders for random widths and values; `MsbBitWriter` in `Jpeg` mode writes `00` after each emitted `FF`, and `PadToByte(true)` pads with one bits.
A4. [test, high] Tables built from JPEG `BITS`/`HUFFVAL` and from per-symbol lengths, MSB and LSB, maximum lengths 1-16, decode random messages encoded with `CanonicalCodes`; a VP8L single-symbol table decodes its symbol consuming no bits.
A5. [test, neg, high] Over-subscribed lengths fail the build with a `MalformedFileException`; an incomplete table fails the build unless allowed, and an allowed one throws `MalformedFileException` on an unassigned code.
A6. [test, high] `BuildLengths` gives lengths at most `maxLength`, complete for two or more used symbols, with total encoded bits equal to an exhaustive search's optimum on alphabets of up to 8 symbols, identically on repeated runs.
A7. [test, high] `QmDecoder` decodes T.81 Annex K.4's test sequence to its published bits; `BoolEncoder`/`BoolDecoder` round-trip random bits at random probabilities, and `BoolDecoder` reads a recorded RFC 6386 reference-decoder vector exactly.
A8. [test, neg, high] `QmDecoder` and `BoolDecoder`, given truncated input, keep decoding with their standard's fill, report `Overrun`, and never throw; `QmDecoder`, given input ending at a marker, keeps decoding with zero fill, reports the `Marker` and never throws (FR2).
A9. [test, high] `LzwEncoder`/`LzwDecoder` round-trip random data for every option combination (both bit orders, early change 0 and 1, minimum code sizes 2-8), including runs that fill the table and the KwKwK case; a decode fed in sub-block-sized pieces gives the same bytes.
A10. [test, neg, high] `LzwDecoder` returns `Corrupt` with the bytes before it on a code above the next free code, `OutputFull` without writing past a full output, `InputExhausted` with the bytes decoded so far when no end code arrives, and keeps decoding at 12 bits on a full table without a Clear; it decodes a GIF stream of minimum code size 1.
A11. [test, neg, high] After `GifLzw` is deleted, GIF encode writes bytes identical to the goldens recorded from today's encoder for `GifCodecTests`' frames and `GifLzwTests`' cases (the `two-frames` golden as re-recorded, FR1), through a sub-block writer that holds at most one partial 255-byte block between calls in a buffer bounded by the largest span asked for, never by the frame (FR3), and no type named `GifLzw` or `BitPacker` remains.
A12. [test, high] The `Scalar`, `V128` and `V256` paths of every kernel §3.6-§3.7 give a vector path (`JpegIdct.Islow8x8`, `JpegFdct.Islow8x8`, `Quantize`, YCbCr↔RGB with its RGBA/BGRA outputs, h2v1/h2v2 up- and downsampling, `YCbCrMatrix`, and `PixelConverter`'s 8-bit permutations, gray expansion and 8/16-bit depth changes) all run on every host and produce identical output over at least 100,000 random inputs each plus §3.15's edge inputs; both branches of every ISA-specific helper give identical results, and those tests fail on x64 when `Ssse3` or `Avx2` is unsupported and on arm64 when `AdvSimd` is; on the pool (x64) and on one `macos=true` dispatch (arm64), with no test skipped.
A13. [test, high] Each scalar transform and colour kernel is within ±1 of its double-precision reference on random inputs whose result is in range (the reduced-size IDCTs against `jidctred.c`'s formulas in doubles) and equals the golden vectors recorded from the port as regression pins, `RANGE_MASK` wrap and 32-bit dequantization of 16-bit-overflowing products included; a test-only scalar reference with 64-bit intermediates equals the shipped 8-bit `Islow8x8` on random blocks within the bound B the plan's first task records; the 12- and 16-bit colour and sampling kernels (the set that task records from libjpeg-turbo's build) and the 8- and 12-bit reduced-size IDCTs included.
A14. [test, high] `YCbCrMatrix` is within ±1 of a double-precision reference for BT.601, BT.709 and BT.2020 at full and limited range and 8, 10, 12 and 16 bits, exact at black and white, and gives R = G = B for every input with Cb = Cr at the centre.
A15. [test, high] `PixelConverter.CanConvert` is true for every pair §3.7 lists and false otherwise; conversions follow §3.7's order and its depth, alpha, gray and CMYK formulas on enumerated samples; today's pairs give byte-identical output to the recorded current behaviour; `UnsupportedPairs_ThrowNamingBothFormats` and `UnsupportedPair_ThrowsCodecUnavailableFromBegin` are rewritten as §3.13 says.
A16. [test, neg, high] `PixelConverter` throws `NotSupportedException` naming both formats for planar, `YCbCr` and `Lab` sources and `Cmyk`, `YCbCr` and `Lab` targets.
A17. [test, high] `TiffReader` reads classic and BigTIFF files in both byte orders, every field type inline and by offset, a chain, SubIFD/EXIF/GPS/Interoperability pointers and a header at a non-zero base offset; an IFD whose next-IFD field lies past the source's end reads with a next offset of 0 and `NextOffsetMissing` set; `TiffHeaderRules` accepts exactly the byte orders and magics given (DCP's rules refuse `MM`, 42 and 43 with a message naming the magic and its offset); from fixtures and from `TiffIfdWriter` output.
A18. [test, confirmed] A next-IFD offset already visited ends `ReadChain` there without an exception, keeping the IFDs already read, and sets `LoopDetected`; a revisited sub-IFD offset is skipped.
A19. [test, neg, high] Every container reader throws `MalformedFileException` for a count or size that runs past the source, `ImageLimitExceededException` for one over a `ContainerLimits` cap (entries, chain length, items, nesting, allocated value bytes, a widening read whose 64-bit array would pass `MaxValueBytes` or `Array.MaxLength`, and `MaxTotalBytes`, including a file under 1 MiB whose 4-byte-stride overlapping IFDs each declare 65,535 entries, read under a `MaxTotalBytes` the test sets well below the default 2 GiB so the test never allocates gigabytes), `UnsupportedFormatException` for `RIFX`, `RF64`, `iloc` construction method 2 and a non-zero data reference index, and `OperationCanceledException` once its token is cancelled; a typed TIFF read on an entry of a type it does not accept is a `MalformedFileException` naming the tag, its type and the read; each message names the structure, its offset and the declared against the available or allowed size; nothing is allocated for a refused value, and every count-derived array is reported through `AllocationHook`.
A20. [test, high] `TiffIfdWriter` output reads back through `TiffReader` with the same entries, values and links in both byte orders; entries are sorted, values of up to 4 bytes are inline and larger ones word-aligned; `Layout` returns exactly the bytes `WriteTo` writes, each IFD's offset, each next-IFD field's offset and each value's assigned offset; a pinned maker-note value is written at its pinned offset, odd ones included, and an IFD0 grown until it no longer fits before the pin is laid out after it and reads back; a pin overlapping the header, below `startOffset` or over another pin fails `Layout`; `SetValues` with a new count or type, a duplicate tag or mistyped values throw.
A21. [test, high] `RiffReader` yields every chunk of hand-built WebP-shaped files, odd sizes and pad bytes and `ANMF` sub-chunks through `ChunksIn` included, tolerates a missing final pad byte, ignores data past the declared size, and sets `IsTruncated` when the source ends first, failing only on reaching the cut chunk.
A22. [test, high] `IsoBmffReader` reads 32-bit, 64-bit and to-end box sizes and `uuid` boxes; `HeifMeta` resolves the primary item, `infe` v2/v3 items, `iloc` v0-v2 extents for methods 0 and 1, `iref` v0/v1, `ipma` v0/v1 with both index sizes and the essential bit, the typed properties and a grid; `IsoTrack` returns each sample's offset, size, decode time, duration, composition offset and sync flag for `stsz` and `stz2`, `stco` and `co64`, and a track whose run-length tables declare 2^32 − 1 samples in a few hundred bytes answers `Sample(i)` while allocating under 65,536 bytes; tables that disagree are a `MalformedFileException`.
A23. [test, high] `DcpReader`, `CameraProfileStore.ReadHeaderTags`, `DocumentFormatSniffer` and `WebPContainer` read through `TiffReader` and `RiffReader`; `DcpReaderTests`, `DcpMalformedCorpusTests` with every pinned fragment, `DcpInterpolationTests`, the `dcp` corpus, the sniffer's tests, `WebPContainerTests` and `WebPAnimationWriterTests` pass unchanged; a profile declaring more than `FormatCaps.DcpIfdEntries` entries is still a `MalformedFileException` from `DcpReader` and is skipped by `CameraProfileStore`.
A24. [test, neg, high] No type in `Darkraise.IO.Bits`, `Darkraise.IO.Compression`, `Darkraise.IO.Containers` or `Darkraise.Imaging.Codecs.Dct`, and none of the new `Pixels` kernel types, is public; `CodecModuleBoundaryTests` passes with `Darkraise.IO.*` in the module.
A25. [test, high] `FuzzTargets.All` holds `tiff-ifd`, `riff` and `isobmff`, each with its own `ContainerLimits` and budgets as §3.14 states them, its store, its committed seed corpus, dictionary, asset, existing `SourcePaths` and its peak-input test; every committed seed and corpus file replays as `pass` on every push; the `fuzz` job passes `--seeds` only for `png-decode`, and `tools/tests/test_workflows.py` pins it.
A26. [demo, high] One `fuzz_minutes=60` dispatch per target fuzzes at least 55 minutes on the pool with no finding and `featuresFinal` above `featuresInit`; `run.py take` commits its ledger line and minimised corpus; a real bug found is fixed in this branch with its repro, followed by a clean second dispatch.
A27. [test, high] `Darkraise.Benchmarks.csproj` sets `IlcInstructionSet` to `x86-64-v3` for `linux-x64` and `win-x64` only, and `run.py`'s `run()`, before `darkraise-bench list` and only when `platform.machine()` is x86-64, fails with a report error naming each missing flag on a host whose CPU flags lack any of `avx2`, `bmi1`, `bmi2`, `fma`, `abm` or `movbe`; on an arm64 host it runs no flag check.
A28. [demo, high] A `bench=true` dispatch of the branch reports `"vector256": true`, its PNG rows pass the same-work check, and its ledger line is kept as the x86-64-v3 baseline.
A29. [demo, high] `src/Darkraise/Imaging/README.md` tells NativeAOT consumers on x64 how to reach the 256-bit paths and what runs without it.
A30. [test, neg, high] Core gains no package reference and no native import (`CorePortabilityTests`), and builds with zero warnings at `latest-recommended` on every CI platform.
A31. [test, high] A test holding the plan's list of ported files checks that each carries an origin header naming its origin, its release tag and the 2026-11-24 attestation, and `THIRD-PARTY-NOTICES.md` names libjpeg-turbo and the RFC 6386 code.
A32. [test, high] `KernelDispatch.DetectedLevel` is `SimdSupport`'s internal level mapped to `SimdLevel`, and no type in the module references `Darkraise.Imaging.Kernels`.

## Riskiest assumption

That bit-exact managed ports of libjpeg-turbo's C integer kernels, with `Vector128`/`Vector256` paths that keep the C
semantics (Decision 11: 32-bit dequantization, the `RANGE_MASK` wrap), are fast enough for M2's JPEG decode row to
meet R4's 2x bar against a SIMD-built libjpeg-turbo. If they are not, Decision 5 and the shared kernel layer are
re-opened for JPEG, the programme's most-served format.

Evidence (2026-11-28): managed PNG decode already runs at 1.50x libpng on the pool with only the 128-bit paths
reachable (`tests/Darkraise.Benchmarks/results.jsonl`, run 46003742767); the 16x16-to-32-bit multiply-add that
libjpeg-turbo's SIMD IDCT is built on is exposed by .NET as `Sse2.MultiplyAddAdjacent`, `Avx2.MultiplyAddAdjacent`
and `AdvSimd.MultiplyWideningLower`
(https://learn.microsoft.com/dotnet/api/system.runtime.intrinsics.x86.sse2.multiplyaddadjacent), and the 32-bit
dequantization costs one widening multiply per coefficient pair, a small share of a block's work.

Evidence that libjpeg-turbo's C and SIMD islow outputs agree on conformant streams and differ only where Decision 11
says (2026-11-28, libjpeg-turbo 3.1.4.1 read, not built): the SSE2, AVX2 and NEON islow IDCTs
(`simd/x86_64/jidctint-sse2.asm`, `jidctint-avx2.asm`, `simd/arm/jidctint-neon.c`) form the same products as
`src/jidctint.c` with the constants regrouped into `pmaddwd`/`vmlal_lane` pairs (for example
`tmp3 = z2 * (F_0_541 + F_0_765) + z3 * F_0_541`), which is exact in integer arithmetic, so they differ from the C code
only in widths. The dequantization keeps the low 16 bits of `coef * quant` (`pmullw`, `vmul_s16`); `in0 ± in4`, `z3`
and `z4` are 16-bit adds in both passes (`paddw`/`psubw`, `vadd_s16`); pass 1 narrows to 16 bits with saturation on
x86 (`packssdw`) and with wrap on NEON (`vrshrn_n_s32`); and the output saturates (`packsswb` then `+128`,
`vqrshrn_n_s16`) where the C code reads `range_limit[x & RANGE_MASK]`, which clamps a descaled `x` in [-512, 511] and
wraps outside it (`src/jdmaster.c` `prepare_range_limit_table`). Within B every dequantized value (at most 1,173) and
every sum of two (at most 2,346) fits 16 bits, so on a block within B the SIMD output equals the C output exactly when
every pass-1 value and every pass-2 sum of two pass-1 values fits 16 bits and every descaled output lies in
[-512, 511]. Crafted blocks within B break the first condition (pass-1 values reach ±35,061), which is Decision 11's
saturating-pack case; nothing else differs. Conformant streams meet both conditions: libjpeg-turbo's CMake test suite
checks the C and SIMD builds against one set of integer checksums, and only the floating-point rows depend on the
build (`FLOATTEST8`, `CMakeLists.txt` lines 1002-1040). The 8-bit rows include `MD5_JPEG_RGB_ISLOW`
`1d44a406f61da743b5fd31c0a9abdca3`, `MD5_PPM_RGB_ISLOW` `00a257f5393fef8821f2b88ac7421291`, `MD5_JPEG_420_ISLOW_ARI`
`e986fb0a637a8d833d96e8a6d6d84ea1` and `MD5_PPM_420M_ISLOW_2_1` `9f9de8c0612f8d06869b960b05abf9c9`. An inference
beyond the test images: a pass-1 value of an image of 8-bit samples is at most about 8,200 in magnitude (the
half-inverted orthonormal transform of samples within ±128, plus at most q/2 of rounding error per coefficient, times
the code's scale of 4·√8), so pass-1 values and their pairwise sums fit 16 bits.

Evidence that the 256-bit paths ship (2026-11-28): with `darkraise-bench` published at `IlcInstructionSet`
`x86-64-v3`, bench dispatches on both pool hosts reported `vector256: true`: host `secondary-25-10-2028` in run
46100372661 and host `primary` in run 46101414503, each an AMD EPYC-Milan KVM guest, with both PNG rows' same-work
checks passing (run 46100372661 is kept in `tests/Darkraise.Benchmarks/results.jsonl` as the x86-64-v3 baseline).
The speed itself is **unverified until M2's JPEG decode row**, the first work a native reference can repeat; a miss there comes back to these kernels, which sit
behind fixed entry points so a faster path replaces one kernel without touching its callers.

### Port facts

Read from libjpeg-turbo 3.1.4.1 on 2026-11-28; later tasks take these values from here.

- B = 1173: the largest dequantized-coefficient magnitude for which every intermediate of the 8-bit
  `jpeg_idct_islow` (`CONST_BITS` 13, `PASS1_BITS` 2) stays in `int32`. Pass 1 is linear in a column's eight
  dequantized values; the largest coefficient sum of any pass-1 intermediate is 61,214, so with every value at ±B and
  the signs chosen per intermediate it reaches 61,214·B + 2^10 = 71,805,046 at B = 1173. A pass-1 output is
  `(L·x + 2^10) >> 11`, at most 35,061 in magnitude at B = 1173 (rows 2 and 5) and 35,090 at B = 1174. Pass 2 is linear
  in a row's eight pass-1 outputs, which come from eight independent columns, so each reaches its own extreme; its
  worst intermediate (row 2, the output `tmp12 + tmp1` before the descale, coefficient sum 61,214) reaches
  61,214 × 35,061 + 2^17 = 2,146,355,126 ≤ 2^31 − 1 = 2,147,483,647 at B = 1173 and
  61,214 × 35,090 + 2^17 = 2,148,130,332 > 2^31 − 1 at B = 1174. An exact simulation of the C function over the
  constructed worst block (64-bit integers) gives the same two maxima, so the bound is attained.
- Release tag: `3.1.4.1` (commit `9217719d3a58633923b096af4c1d50d304768a64`), the newest 3.1.x release on 2026-11-28
  (`3.1.90` is a 3.2 pre-release). The Origin header names
  `https://github.com/libjpeg-turbo/libjpeg-turbo/tree/3.1.4.1`.
- Kernel set per bit depth (`CMakeLists.txt` `JPEG_SOURCES`, `cmakescripts/GenerateWrappers.cmake`): `jdcolor`,
  `jccolor`, `jdsample` and `jcsample` are compiled at 8, 12 and 16 bits (the 8-, 12- and 16-bit units serve data
  precisions 2-8, 9-12 and 13-16, the lower ones lossless only); `jidctint` and `jidctred` at 8 and 12 bits only. At
  16 bits every YCbCr and YCCK conversion and RGB to gray, in both directions, fails with `JERR_CONVERSION_NOTIMPL`
  (`#if BITS_IN_JSAMPLE != 16` around `build_ycc_rgb_table`, `build_rgb_y_table`, `ycck_cmyk_convert`, `rgb_ycc_start`
  and `cmyk_ycck_convert`), so the 16-bit colour set is the null, grayscale, gray to RGB and RGB to RGB conversions; and
  fancy upsampling never runs at 16 bits (lossless sets `_min_DCT_scaled_size` to 1), so 16-bit upsampling is box only
  (`h2v1_upsample`, `h2v2_upsample`, `int_upsample`) and downsampling `h2v1`, `h2v2` and box. 12 bits has every 8-bit
  kernel.
- 12-bit storage types: `J12SAMPLE` is `short`; `DCTELEM` is `JLONG`; the 12-bit islow uses `PASS1_BITS` 1 and a plain
  `JLONG` multiply, with an `int` workspace; `ISLOW_MULT_TYPE` is `MULTIPLIER`, which is `int` in a `WITH_SIMD=0` build
  and `short` in a SIMD build. The SIMD build's 12-bit units get `short` because `jconfig.h` has no include guard:
  `jpeglib.h` includes it again after `jconfigint.h` has undefined `WITH_SIMD` for non-8-bit units, so `jmorecfg.h`
  sees it defined (read from the include chain, not compiled). The two agree for every quantization value up to 32,767.
  The port takes `int` 12-bit multipliers (the `WITH_SIMD=0` build), as the `Islow8x8Bits12` contract already says.
- 8-bit inverse-DCT multipliers: `ISLOW_MULT_TYPE` is `int` in a `WITH_SIMD=0` build and `short` in a SIMD build
  (`jdct.h`, `jmorecfg.h`); the two agree for every quantization value up to 32,767, which includes every conformant
  8-bit stream (T.81 B.2.4.1: `Pq` is 0 when the sample precision is 8). The port keeps `short` (§3.6).
- 8-bit forward-DCT types: the `WITH_SIMD=0` build has `DCTELEM` `int`, `UDCTELEM` `unsigned int` and `UDCTELEM2`
  `unsigned long long`; the SIMD build has `short`, `unsigned short` and `unsigned int` (`jdct.h`). `compute_reciprocal`
  (`jcdctmgr.c`) fills four 64-entry `DCTELEM` tables (reciprocal, correction, scale, shift) for the divisor
  `d = (UINT16)(quantval << 3)` with `r = 8·sizeof(DCTELEM) + floor(log2 d)`; the scale is 1 in the `WITH_SIMD=0` build and
  `1 << (32 − r)` in the SIMD build. The two builds' tables differ, but not their quantized coefficients: each computes
  `sign(x)·floor((|x| + floor(d/2)) / d)` exactly whenever `|x| + floor(d/2) + 1` fits its word, and an emulation of
  both builds' `compute_reciprocal` and C `quantize` matched that formula and each other in every case: all 8,355,585
  pairs of an 8-bit-table divisor (`d = q << 3`, q 1-255) and |x| ≤ 16,383, plus 200,000 random 16-bit-table divisors
  with |x| ≤ 8,192. The port therefore follows the `WITH_SIMD=0` build: `DCTELEM` `int`, divisor elements `int`,
  products in 64-bit unsigned, so `JpegFdct.Islow8x8(Span<int> block)`,
  `ComputeDivisors(ReadOnlySpan<ushort> quantTable, Span<int> divisors)` and
  `Quantize(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, Span<short> output)` (and its `Scalar`/`V128`/`V256`).

## Critic findings

Architecture critic, 2026-11-28: 0 Blocker, 3 High, 9 Medium, 8 Nit; every one fixed; the A18 question went to the owner
(Decision 12).

- [High, fixed] The DCP and sniffer migrations changed accepted headers, exception types and pinned messages, and a
  new exception type escaped `CameraProfileStore`'s catch: `TiffHeaderRules`, `ValidateValueRanges()` with DCP's
  wording, value ranges checked on read, DCP's cap mapped to its message, the catch widened, the sniffer's
  `FileFormatException` fallback (§3.10, §3.13, A17, A23).
- [High, fixed] `IsoTrack` expanded every sample under a 10,000 cap: compact tables, `Sample(i)` and an enumerator,
  memory bounded by stored bytes, no sample-count cap (§3.9, §3.12, A22).
- [High, fixed] `TiffIfdWriter` moved maker notes: `Pin(offset)`, assigned-offset map, `SetValues` (§3.10, A20).
- [Medium, fixed] Two duplicates were missed (`CameraProfileStore.ReadHeaderTags`, `WebPContainer.Walk`) and RIFF
  could not walk `ANMF`: both migrated, `ChunksIn`, WebP's strict rule kept through `IsTruncated` (§1, §3.11, §3.13).
- [Medium, fixed] "Bit-exact with libjpeg-turbo" was undefined on crafted coefficients: Decision 11, C semantics on
  every path; the check joins the plan's first task (§3.6, Riskiest assumption).
- [Medium, fixed] 12- and 16-bit kernels and 12-bit reduced IDCTs that M2 needs were missing (§3.6, §3.7, A13).
- [Medium, fixed] Untested fallbacks and skippable widths: every path runs on every host, ISA helpers expose both
  branches (§3.8, §3.15, A12).
- [Medium, fixed] Caps measured stored rather than allocated bytes (§3.9, A19).
- [Medium, fixed] Fuzz budgets saw no requests and `SourcePaths` missed the caps' file: `CodecBuffers` allocation,
  `DecodeLimits.cs` and the exception files listed (§3.9, §3.14).
- [Medium, partly fixed] Tolerance flags reported nowhere: they feed M2's decode warning (§3.9). A18's question stays
  open by design: it is the owner's call, asked at the spec review (Decision 12).
- [Medium, fixed] The v3 preflight checked only `avx2` and had no home: full flag set, in `run()` before `list`, as a
  report error (§3.8, A27).
- [Medium, fixed] Messages unspecified: the message rule (§3.9, A19).
- [Nit, fixed] `SimdSupport` duplicated `KernelDispatch`: one detection (§3.8, A32).
- [Nit, fixed] `ContainerLimits.From` tied `Darkraise.IO` to image limits: plain constructor, mapping in `Codecs` (§3.9).
- [Nit, fixed] GIF buffered a whole frame: streaming sub-block writer (§3.5, A11).
- [Nit, fixed] LZW lost bytes on a bad code: `Corrupt` status (§3.5, A10).
- [Nit, fixed] The bench baseline reversal was unrecorded in the harness spec: dated note in its README and spec (§3.8).
- [Nit, fixed] The offset-patching step was unnamed: `SetValues` (§3.10).
- [Nit, fixed] `QmDecoder` against decision 2's wording: the two clauses are alternatives (Decision 9).
- [Nit, fixed] Box upsampling seemed to exclude 2:1 (§3.7).

## Review rulings

Fable round 1 (2026-11-28), report `.dforge/spec-review-2026-11-28-shared-codec-primitives-design-1-report.md`:
28 rulings, 1 undecided (A18, for the owner; Fable recommends ending the chain at the loop), open 0 Blocker, 0 High,
so no second round. Every ruling is folded into §3 and the acceptance statements above; the list records them.

- R1 §3.9: add `ContainerLimits.MaxTotalBytes`, the running sum of bytes one reader (with its `HeifMeta`/`IsoTrack`) allocates; the passing allocation is refused with `ImageLimitExceededException`; span reads do not count; `ToContainerLimits()` maps `MaxDecompressedBytes` to it; A19 adds a sub-1 MiB file of 4-byte-stride overlapping IFDs of 65,535 entries refused at it.
- R2 §3.14: each target builds its own limits (nesting 16, chain 256, entries 4,096, value 8,388,608, total 67,108,864); budgets `MaxRequest` 8,388,608, `IdentifyBudget` and `BufferBudget` 67,108,864, `HeapCeiling` 268,435,456; a peak-input test per target (overlapping IFDs; an item whose extents alias the file plus A22's track; 1 MiB of 8-byte chunks); figures change only with their derivation in source.
- R3 §3.14: `isobmff` enumerates at most the first 4,096 samples per track and calls `Sample(i)` on the last index and 16 evenly spaced ones.
- R4 §3.10: `Layout` reserves pinned ranges first, then places each IFD and unpinned value at the first word-aligned offset at or after `startOffset` that touches no reserved range (an IFD is never split); it fails only for a pin over the header, below `startOffset`, over another pin, or past 4 GiB; a pin keeps an odd offset; A20 tests an IFD0 grown past a pinned maker note.
- R5 Decision 11, §3.6: fixed integer widths and the bound B (folded).
- R6 ruling 9: `MqDecoder` removed to M4's PDF image filters epic (folded; A7 and A8 lose their MQ clauses).
- R7 ruling 9: RIFF `LIST` (`Children`, AVI seeds, A21's nested-`LIST` clause) removed; `Chunks()` and `ChunksIn` stay.
- R8 §3.9: the request hook and typed `Allocate<T>` live in an internal `Darkraise.IO` type (`AllocationHook`); `CodecBuffers.Rent`/`Allocate` report to it and `CodecBuffers.AcquiredForTests` forwards to it; the hook takes `long`.
- R9 §3.10-§3.13: the readers take an `IByteSource`; `DcpReader.Read` and `WebPContainer.Read`/`TopLevelChunks` keep their span signatures and gain internal `ReadOnlyMemory<byte>` overloads used by `CameraProfileStore` and `WebPAnimationWriter`; the span overloads copy once.
- R10 §3.10: a next-IFD field past the source end reads as 0 and sets `TiffIfd.NextOffsetMissing`, reported like `LoopDetected`; A17 adds the case.
- R11 §3.10: typed-read conversions — `ReadUInt64s`: BYTE, SHORT, LONG, LONG8, IFD, IFD8; `ReadInt64s`: those plus SBYTE, SSHORT, SLONG, SLONG8; `ReadRationals`: RATIONAL, SRATIONAL as pairs; `ReadDoubles`: every numeric type (zero denominator gives infinity or NaN); `ReadBytes`: any known type; `ReadAscii`: ASCII to the first NUL; any other is a `MalformedFileException` naming tag, type and read; A19 adds a mismatch case.
- R12 §3.13: `DcpReader` and `ReadHeaderTags` use the default `MaxEntries` and check `FormatCaps.DcpIfdEntries` themselves with today's message (no exception mapping); both `CameraProfileStore` catches (`Index`, `ReadSelection`) widen to `FileFormatException`; `ReadHeaderTags` still skips wrong-type, zero or over-1,024 counts by checking the `TiffEntry` first.
- R13 §3.14: the `fuzz` job passes `--seeds` and `conformance.png` only for `png-decode`; the new targets seed from their committed `corpus/`, written once by a manual generator (no `[Fact]`) before the first dispatch; no selector byte; the fuzz README's step 2 says a selector is optional; `tools/tests/test_workflows.py` pins the changed strings.
- R14 §3.7: conversion order and float alpha (folded).
- R15 A14: "exact at black and white, and R = G = B for every input with Cb = Cr at the centre"; primaries fall under ±1.
- R16 §3.12, A22: memory at most a fixed multiple of the tables' stored bytes (the plan states it), caps on allocated bytes; A22's 2^32 − 1-sample track allocates under 65,536 bytes.
- R17 A12, §3.15: helper-branch tests fail on x64 when `Ssse3` or `Avx2` is unsupported and on arm64 when `AdvSimd` is; A12 also lists gray expansion, the 8/16-bit depth changes and the RGBA/BGRA outputs of YCbCr to RGB.
- R18 ruling 10, A13: golden vectors are regression pins recorded from the port, not evidence of equality with libjpeg-turbo; the reduced IDCTs' reference is `jidctred.c`'s formulas in doubles; the 12/16-bit set is the one the plan's first task records from libjpeg-turbo's build.
- R19 §3.2: `MarkerPosition` and a trailing lone `FF` (folded).
- R20 §3.5: GIF decode code sizes 1-8 (folded); A10 adds a size-1 decode.
- R21 §3.10: `Layout` also returns each IFD's offset and the offset of its next-IFD field.
- R22 §3.14: `SourcePaths` name each reader's own files one by one; `png-decode`'s `src/Darkraise/IO` and `src/Darkraise/Imaging/Pixels` entries narrow to the files it uses in the commit that first adds a file to either directory.
- R23 §3.8: `SimdSupport` exposes its own internal level and `KernelDispatch` maps it to `SimdLevel`.
- R24 §3.13: name the existing assertions that change — the codec architecture's A16 rows expecting `NotSupportedException` for colour to gray and premultiplied pairs, and any `ConvertingSink` test expecting `CodecUnavailableException` for a now-supported pair.
- R25 A31: the test holds the plan's list of ported files and checks each header.
- R26 §3.13: `WebPContainer` maps `RiffReader`'s `UnsupportedFormatException` (`RIFX`, `RF64`) to its "not a RIFF/WEBP file" `MalformedFileException`.
- R27 §3.8, A27: the flag preflight runs only when `platform.machine()` is x86-64.
- R28: author rulings 8 (amended by R8), 9 (R6, R7), 10 (R18) and 11 (R5) stand; 12 goes to the owner.

Final review (2026-11-29), recorded where the text had fallen behind the build:

- FR1 §3.5, §3.13, A11: the end-code width at the widening edge, ruled at Task 13 (amendment A12); the `two-frames` golden's old hash is kept in `GifEncodeGoldenTests`.
- FR2 A8: a QM stream always reads ahead into the marker that ends a normal scan, so a marker is reported through `Marker`, not `Overrun`.
- FR3 A11: a bit writer drains its whole stage into one span, so the sub-block writer's buffer exceeds one block; what it holds between calls does not.
- FR4 §3.13: `DcpReader` range-checks only the types it has a size for, so an IFD- or BigTIFF-typed entry stays skipped.
