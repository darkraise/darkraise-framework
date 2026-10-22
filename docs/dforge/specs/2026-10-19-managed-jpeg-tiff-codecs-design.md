# Managed JPEG and TIFF codecs

**Status:** draft for owner review (2026-10-19)

**Source:** framework closeout spec `docs/superpowers/specs/2026-10-18-framework-closeout-design.md` section 11 (follow-on spec XP-10), closeout register row 9, cross-platform register row 10 ("Optional: managed JPEG/TIFF codecs"), and the triage note's "Big items: Row 10" facts (`docs/superpowers/notes/2026-10-18-framework-closeout-triage.md`). Drafted without the owner: every open question is decided in the text with its alternatives, and section 17 lists each decision.

**Execution strategy:** sequential. `tools/test.sh` kills every darkraise process started since its run began and shuts the shared build servers down, so two plans running at once would kill each other's runs (the closeout spec found the same). The plans also form one chain: the encoder builds the fixture writer the progressive decoder is tested with, and the performance plan tunes the decoder the earlier plans built. Only plan 6 (TIFF decode) depends on nothing but plan 1, and it may move earlier if the owner wants TIFF first.

**Size:** XL. About 6,000 to 8,000 lines of production code in 25 to 35 files, and a similar amount of test and fixture code, over seven plans (section 14).

## 1. Goals and non-goals

Goals:

1. A host on any operating system can open and export JPEG and TIFF through the engine with no native code. The codecs live in core (`src/Darkraise/Imaging/Formats/Jpeg`, `.../Tiff`, `.../Exif`), reference only the .NET BCL, and keep `CorePortabilityTests` green.
2. They plug in behind the existing seam, `IImageCodecBackend`, so `DocumentManager`, `CodecRegistry` and `ExportService` do not change their routing.
3. On Windows the WIC backend stays the default. A host can opt into the managed codecs, either alone or managed-first with WIC as the fallback, through public composition and no new Win32UI API (section 3).
4. The managed decoders match WIC's pixels within a measured tolerance for JPEG and exactly for TIFF, and the differences that are intended are written down as rules and tested (section 10).
5. Every hostile file in a new malformed JPEG and TIFF corpus is refused with a typed `FileFormatException`, never another exception, a hang or an unbounded allocation (section 11).
6. A new gated benchmark row, `open.jpeg24.portable`, opens the same 6000 by 4000 fixture as `open.jpeg24` through the managed decoder within 1,000 ms on the reference machine (section 9).

Non-goals:

- GIF. On a non-Windows host GIF stays unavailable (the registry lists it as neither decode nor encode). A frame-0 GIF decoder is about 300 lines and can be its own small spec when a consumer asks.
- Multi-page TIFF import and animated anything. Like WIC today, the decoders import frame 0 and report the frame count, so the existing `FirstFrameOnly` warning keeps working.
- Arithmetic-coded, lossless, hierarchical and 12-bit JPEG; BigTIFF; JPEG-in-TIFF; CCITT fax compression; floating-point and signed TIFF samples; CIELab, YCbCr and LogLuv TIFF. Each is refused with `UnsupportedFormatException`, which lets the chain fall back to WIC on Windows (section 3.3).
- Progressive JPEG encode, optimised Huffman tables and restart markers on encode.
- ICC-managed CMYK conversion. The colour engine has no CMYK transform (`ColorEngine.Build` handles matrix-shaper RGB only), so CMYK converts with the same device formula WIC uses (section 4.2).
- Embedding an ICC profile on export. No encoder in the engine embeds one today (WIC's JPEG and TIFF, the managed PNG); changing that is a separate decision for every format (section 15, adjacent findings).
- Changing the Windows default to the managed codecs. Section 3.2 says why, and what evidence would justify a later flip.
- Work in darkfoto or the modder. Both keep working unchanged because nothing they call changes.

## 2. What exists today

- **The seam.** `src/Darkraise/Imaging/Formats/IImageCodecBackend.cs`: `DecodeFormats`, `EncodeFormats`, `Decode(file, format, sink, ct)` returning `SystemDecodeResult(FrameCount, IccProfile, Blocks, MetadataCarrier)`, `EncodeJpeg(pixels, size, quality, subsampling, metadata)`, `EncodeTiff(pixels, size, format, compression, metadata)` and `IsHeifDecoderInstalled()`. Every member must be thread-safe.
- **Selection.** `EngineOptions.SystemCodecs`; `WindowsImaging.UseWindowsImaging()` fills it with the WIC backend only when it is null. `TestEngines` leaves it null by default, so portable suites see JPEG and TIFF as unavailable.
- **Routing.** `DocumentManager.DecodeToSurfaceAsync` keeps PNG and BMP built-in and sends any format the backend lists to `system.Decode`, wrapping a foreign exception into `FileFormatException`. `CodecRegistry.SystemRow` reads the backend's two sets for the JPEG, TIFF and GIF rows, labelled `CodecSource.WicInbox` whatever the backend is. `ExportService.RequireSystem` checks `EncodeFormats`.
- **The sink.** `IRasterSink.Begin(size, Bgra8 or Bgra16, exifOrientation)` once, then rows strictly top-down. `TileRasterSink` checks `DocumentLimits` in `Begin` and takes whole 256-row bands at the image's own stride without a copy.
- **What WIC does** (`WicDecoder`, `WicEncoder`, `WicMetadata*`): frame 0 only; every source converted to 32bpp BGRA except 48 and 64bpp sources, which become Bgra16; CMYK through WIC's converter with no colour management; JPEG quality 1 to 100 with Y420, Y422 or Y444; TIFF compression None, LZW or Zip; EXIF and XMP blocks lifted per block (`WicMetadataBlocks`), with a JPEG's EXIF in its App1 form and a TIFF's as the bare IFD.
- **The metadata carrier.** `DocumentMetadata.MetadataBlocks` holds "a tiny 1×1 image in the source's own container" whose only content is the source's metadata (about 670 bytes for JPEG, 250 for TIFF). It lives in memory only; a `.dfp` persists the raw blocks as `metadata/exif.bin` and `metadata/xmp.xml` (`DfpWriter.WriteProfilesAndMetadata`). On export WIC copies the carrier's blocks, then the stored raw blocks, then stamps orientation 1 (`WicEncoder.Encode`, "ORDER IS LOAD-BEARING").
- **Tests to mirror.** `PngWicParityTests` and `BmpWicParityTests` (WIC as the oracle), `SystemCodecOpenTests`, `WicDecodeTests`, `WicDecodeToSinkTests`, `WicEncodeTests`, `ExportServiceJpegTests`, `MetadataPreserveTests`, `CodecRegistrySystemRowsTests`, `MalformedCorpusTests` and `DcpMalformedCorpusTests` (procedural generators, committed fixtures, a non-vacuity check), `KernelDispatchTests.ScalarV128V256_AreBitIdentical` (the SIMD-equals-scalar pattern) and `ExportGoldenTests` (WIC bytes pinned per Windows build).
- **The benchmark.** `OpenJpeg24BenchRow` encodes 6000 by 4000 random noise at quality 90, 4:2:0 through WIC and times a full `OpenAsync` (median of three cold runs) through an engine built by `BenchEngines.Create`, which calls `UseWindowsImaging()`. Target 1,000 ms, gated on the reference machine (`imaging-benchmarks.json`).
- **Hardening.** `SafeBinaryReader` (bounds-checked, overflow-safe), `FormatCaps` (ICC 16 MiB, XMP 16 MiB, EXIF 16 MiB, DCP IFD entries 4,096), `DocumentLimits` (32,768 per axis, 200 million pixels). The malformed corpus (`tests/assets/verification/corpus/malformed`) is stored in git, not LFS (`.gitattributes`), and has only `.dfp` and `.dcp` files today.
- **SIMD precedent.** `Kernels/KernelDispatch.cs` detects `Scalar`, `V128` or `V256` once; kernels carry three entry points and a test proves them bit-identical.

## 3. Approach and coexistence with WIC

Three approaches were weighed.

| | Approach | For | Against |
|---|---|---|---|
| A | A portable `IImageCodecBackend` in core, selected by the host; WIC stays the Windows default; a core chain type composes managed-first with WIC fallback | No behaviour change for any existing host; fallback for the variants the managed codecs refuse; matches the brief ("plug in behind `IImageCodecBackend`") | Two JPEG paths on Windows to keep in step |
| B | JPEG and TIFF become built-in like PNG and BMP; WIC keeps only GIF and the HEIF probe | One path everywhere; simplest routing | Changes every Windows host's pixels and export bytes at once (the `ExportGoldenTests` hashes, darkfoto's and the modder's outputs); no fallback for refused variants; a regression reaches every user |
| C | Managed-first chain as the new `UseWindowsImaging()` default | Same pixels on all operating systems | Same blast radius as B on the day it lands, before any real-world evidence exists |

**Recommended: A.** It delivers the goal, portability, without spending Windows users' trust on it. C stays possible later as a one-line change to `UseWindowsImaging()` once the evidence in section 3.2 exists.

### 3.1 The portable backend

```csharp
namespace Darkraise.Imaging.Formats;

public sealed class PortableImageCodecs : IImageCodecBackend   // stateless, thread-safe
{
    public static PortableImageCodecs Instance { get; }
    // DecodeFormats = { Jpeg, Tiff }, EncodeFormats = { Jpeg, Tiff }
    // IsHeifDecoderInstalled() => false
}

public sealed class CodecBackendChain(IImageCodecBackend primary, IImageCodecBackend fallback) : IImageCodecBackend;

namespace Darkraise.Imaging;

public static class PortableImaging
{
    // Fills SystemCodecs with PortableImageCodecs.Instance only when it is null, like UseWindowsImaging.
    public static EngineOptions UsePortableImaging(this EngineOptions options);
}
```

The three types stay `internal` until plan 7, so a package published from `master` mid-programme (`publish.yml`) never ships a backend that decodes only part of what its sets claim. Plans 1 to 6 test through `InternalsVisibleTo`, which core already grants to `Darkraise.Tests`, `Darkraise.Win32UI.Tests` and `Darkraise.Imaging.Testing`.

### 3.2 Selection

- **Non-Windows host:** `new EngineOptions().UsePortableImaging()`.
- **Windows host, default:** `UseWindowsImaging()`, unchanged: WIC for JPEG, TIFF and GIF.
- **Windows host, managed-first:** `new EngineOptions { SystemCodecs = new CodecBackendChain(PortableImageCodecs.Instance, WindowsImaging.Codecs) }.UseWindowsImaging()`. `UseWindowsImaging` keeps a non-null `SystemCodecs`, so no Win32UI change is needed, and GIF still decodes through the fallback.

Evidence that would justify flipping the Windows default later (a separate owner call, not part of this spec): the parity suite green on the real-photo corpus as well as the synthetic one (section 13.3), `open.jpeg24.portable` within 10 percent of `open.jpeg24` on the reference machine, and one release cycle of a host (the Win32UI Demo or darkfoto) running managed-first without a refused file.

### 3.3 The chain and fallback

- `DecodeFormats` and `EncodeFormats` are the unions of the two backends' sets; `IsHeifDecoderInstalled` is either backend's answer.
- **Decode:** the primary decodes when it lists the format. It falls back only when the primary throws `UnsupportedFormatException` before calling `sink.Begin`, because the sink cannot be restarted. The chain wraps the sink in a guard that records whether `Begin` ran. A refusal after `Begin` is rethrown. To make the rule work, both managed decoders read every header and feature decision before `Begin` (sections 4 and 6).
- **`MalformedFileException` never falls back.** A file the managed reader calls hostile does not get a second parser, and a valid file the managed reader wrongly calls malformed is a bug the parity suite must catch, not something fallback should hide. Alternative rejected: falling back on any `FileFormatException`. It would let more files open on Windows, but it would mask managed-decoder bugs and give every hostile file two attack surfaces.
- **Encode:** the primary encodes when it lists the format, else the fallback.
- **Carrier:** passed through untouched. Section 3.4 makes both backends' carriers readable by either.

### 3.4 The metadata carrier

The interface says the carrier "is opaque and only meaningful to the backend that produced it". With a chain, a document decoded by WIC (fallback) can be exported by the managed encoder (primary), so opacity is not enough. Decision: the managed carrier keeps WIC's contract, "a 1×1 image in the source's own container whose only content is its metadata", and is a fully valid file (a real 1×1 baseline JPEG with its APPn segments, or a 1×1 uncompressed TIFF with its metadata tags). WIC can then open a managed carrier as an ordinary file, and the managed encoder reads a WIC carrier with the same segment and IFD readers it uses for a source file. Plan 1 tests the cross-read both ways on Windows. The interface's remark is reworded to say the carrier is a 1×1 file in the source's container, which both backends now honour. The alternative, tagging each carrier with its producer and refusing a foreign one, would silently drop metadata in exactly the chain case.

## 4. JPEG decode

References: ITU-T T.81 (the JPEG standard) and T.871 (JFIF); see section 19.

### 4.1 Processes

| Process | Marker | Decision |
|---|---|---|
| Baseline sequential, Huffman | SOF0 | Decode |
| Extended sequential, Huffman, 8-bit | SOF1 | Decode (four tables of each kind instead of two) |
| Progressive, Huffman, 8-bit | SOF2 | Decode: spectral selection and successive approximation, DC and AC, first and refinement scans, EOB runs |
| 12-bit precision (SOF1 or SOF2 with P = 12) | | `UnsupportedFormatException` |
| Lossless, hierarchical, arithmetic | SOF3, SOF5 to SOF7, SOF9 to SOF15, DAC | `UnsupportedFormatException` |
| DNL marker (height defined after the first scan) | DNL | `UnsupportedFormatException` |

Every frame and scan parameter is validated against T.81 before the first allocation: 1 to 4 components with unique ids, sampling factors 1 to 4, at most 10 blocks per MCU, quantisation and Huffman table ids in range, tables defined before the scan that uses them, a Huffman table whose code lengths do not over-subscribe the code space, and progressive Ss, Se, Ah and Al within the rules of T.81 annex G.1.1.1.

Restart intervals (DRI and RST0 to RST7) are decoded in baseline, extended and progressive scans, and the decoder checks the RST sequence (modulo 8). Every chroma sampling arrangement the limits allow is decoded, not only 4:4:4, 4:2:2 and 4:2:0: 4:4:0, 4:1:1 and unusual factors such as a luma of 1×2 occur in real camera files.

### 4.2 Components and colour

| Components | Interpretation | Output |
|---|---|---|
| 1 | Greyscale | Bgra8, grey replicated, alpha 255 |
| 3, no Adobe marker, ids not R, G, B | YCbCr (JFIF) | Bgra8 |
| 3, Adobe APP14 transform 1 | YCbCr | Bgra8 |
| 3, Adobe transform 0, or ids R, G, B | RGB, no transform | Bgra8 |
| 4, Adobe transform 2 | YCCK to CMYK, then the device formula | Bgra8 |
| 4, Adobe transform 0 or no Adobe marker | CMYK, then the device formula | Bgra8 |

- **The device formula** and the inverted-CMYK convention follow WIC, measured by plan 4's characterisation (section 10.2). Photoshop writes inverted CMYK data under an Adobe marker, and libjpeg leaves the inversion to the application; the decoder applies whichever convention WIC applies, and the parity test pins it.
- **ICC on a CMYK source.** The decoder does not return a CMYK or YCCK source's ICC profile as `IccProfile`, because the pixels it hands over are no longer in that space, and `ProfileCommands` rules that a CMYK profile is never a document's profile. `IccProfileReader` accepts a CMYK profile today (it classifies it as `Cmyk` with an sRGB matrix), so returning it would tag an RGB document with a CMYK profile. Whether WIC's path does exactly that today is Unknown; plan 4 checks it, and section 15 lists it.
- **YCbCr to RGB** uses fixed-point arithmetic, with the constants and rounding chosen in plan 2 to match WIC.
- **Chroma upsampling** uses the filter WIC uses, chosen in plan 2 from three candidates: nearest (box), libjpeg's "fancy" triangle filter, and libjpeg's merged upsampling. Go's decoder shows that this choice alone moves pixels by up to 8 of 256 against libjpeg, so it decides most of the parity budget.

### 4.3 Truncated and damaged files

A file whose entropy data ends before the last MCU, or whose RST sequence breaks, is refused with `MalformedFileException`. Many decoders show a partial picture filled with grey, but the backend seam has no warning channel, so a partial picture would arrive with no sign that it is incomplete. If plan 2's characterisation finds that WIC opens truncated files as partial pictures, the difference is recorded as an intended rule and the chain's no-fallback-on-malformed rule means a managed-first Windows host refuses them; the owner can revisit with that evidence. A missing EOI after a complete final MCU is accepted, since it is common and harmless. Fill bytes (`0xFF` runs) and byte stuffing (`0xFF00`) are handled as T.81 requires.

### 4.4 Metadata read

- **EXIF:** the first APP1 that starts `Exif\0\0`. The block is checked to start with a valid TIFF header and is capped at `FormatCaps.ExifBlockBytes`; an unreadable block is dropped, never fatal ("metadata must never fail an open").
- **Orientation:** tag 274 in the EXIF IFD0, values 1 to 8, else 1, passed to `sink.Begin`.
- **XMP:** the APP1 that starts `http://ns.adobe.com/xap/1.0/\0`, plus extended XMP (`http://ns.adobe.com/xmp/extension/\0`, chunks reassembled by offset, the total length checked, and the MD5 GUID checked against the reassembled bytes), capped at `FormatCaps.XmpPacketBytes`. Only the standard packet goes into `Blocks.Xmp` unless plan 1 finds that WIC returns the merged packet, in which case the managed decoder matches it.
- **ICC:** APP2 `ICC_PROFILE\0` chunks reassembled by sequence number (ICC.1 annex B.4), with a consistent total count, no duplicate or missing sequence numbers, and a cap of `FormatCaps.IccBytes`. A broken chunk set returns no profile.
- **Adobe APP14** (the transform byte; the identifier is not NUL-terminated, a known parser pitfall) and **JFIF APP0** (density only, ignored).
- **Block shape:** `Blocks.Exif` must hold the same bytes WIC's `WicMetadataBlocks.Serialize` produces for the same file, because a `.dfp` persists them as `exif.bin` and a document can be saved under one backend and reopened under the other. Plan 1 records WIC's App1 and IFD serialisations byte for byte on fixtures and pins the managed shape to them. If WIC's IFD form for TIFF turns out to be something no other tool can read, the managed TIFF reader still writes the App1 payload form (`Exif\0\0` plus a self-contained TIFF structure), which is what doc 10 intends `exif.bin` to be, and the managed encoder accepts both forms.

### 4.5 Streaming

Sequential JPEG streams: the decoder entropy-decodes one MCU row at a time, converts it into a pooled 256-row BGRA band and hands whole bands to the sink at the image's stride, so `TileRasterSink` takes its no-copy path. Peak transient memory is about one band (width × 4 × 256 bytes) plus one MCU row of component samples. Progressive JPEG holds every coefficient until the last scan (section 12).

## 5. JPEG encode

- Baseline sequential (SOF0), 8-bit, Huffman, three components YCbCr, sampling Y444, Y422 (2×1) or Y420 (2×2) from `ChromaSubsampling`; the alpha channel is dropped, as the interface says.
- Forward DCT: the integer "islow" algorithm, the same family as the decoder's inverse (section 9), so encode is deterministic on every platform and its output bytes can be hashed in portable goldens.
- Quantisation: the T.81 annex K example tables scaled by the IJG quality curve, from quality 1 to 100. WIC's own mapping of quality to tables is undocumented; plan 3 compares the two at equal quality settings (section 10.4) and records the result rather than trying to reproduce WIC's tables.
- Huffman: the annex K.3 standard tables. Optimised tables would shrink files by a few percent and are left out (YAGNI).
- Chroma downsampling: box average; partial MCUs are padded by edge replication.
- Segment order: SOI, JFIF APP0, EXIF APP1, XMP APP1 (extended XMP when the packet exceeds one segment), DQT, SOF0, DHT, SOS, data, EOI.
- Metadata, in WIC's order: the carrier's blocks, then the stored blocks for kinds the carrier lacked, then orientation. A carried EXIF block's orientation entry is rewritten in place to 1, because the pixels are already upright; an EXIF block with no orientation entry is left without one (absent means upright). WIC adds the tag instead; both give the same result in every reader, and the in-place rewrite lets a JPEG-to-JPEG export copy the APP1 payload verbatim, MakerNote offsets intact.
- No ICC profile is written, matching every encoder in the engine today (section 1, non-goals).
- The 1×1 carrier (section 3.4) is written by this encoder.

## 6. TIFF decode

Reference: TIFF 6.0 (section 19).

| Area | Supported | Refused (`UnsupportedFormatException`) |
|---|---|---|
| Byte order | II and MM, classic TIFF (42) | BigTIFF (43); the probe does not match it today either |
| Photometric | WhiteIsZero, BlackIsZero (1, 2, 4, 8, 16 bits), RGB (8, 16), Palette (1, 2, 4, 8), Separated CMYK with InkSet 1 (8, 16) | YCbCr, CIELab, ICCLab, LogLuv, anything else |
| Samples | Unsigned integers, equal bits in every channel | Signed and floating-point (SampleFormat 2 and 3), mixed bit depths, FillOrder 2 |
| Alpha | ExtraSamples 2 (unassociated) straight; 1 (associated) un-premultiplied with rounding; 0 (unspecified) per WIC's behaviour, measured in plan 6; only the first extra sample is read, later ones are skipped | - |
| Compression | None (1), LZW (5), Deflate (8 and the old 32946), PackBits (32773) | CCITT (2, 3, 4), JPEG (6, 7), old-style LZW, anything else |
| Predictor | 1 (none), 2 (horizontal, 8 and 16 bit) | 3 (floating point) |
| Layout | Strips and tiles; PlanarConfiguration 1 (chunky) and 2 (planar) | |
| Pages | Frame 0 is IFD0; the frame count is the IFD chain's length, walked with a cap and cycle detection | Import of later pages (non-goal) |
| Orientation | Tag 274 in IFD0 | |

- **Output depth:** 8-bit and sub-byte sources become Bgra8; 16-bit RGB, RGBA and CMYK become Bgra16, as WIC does. A 16-bit greyscale TIFF stays 16-bit (Bgra16), which is an intended difference from WIC (it reduces 16-bit grey to 8) and follows the managed PNG decoder's precedent, asserted as a rule in the parity test. Plan 6 confirms WIC's behaviour first; if WIC already keeps 16-bit grey, there is no difference to declare.
- **CMYK** uses the JPEG decoder's device formula, without the Adobe inversion, which is a JPEG convention.
- **Streaming:** strips decode one at a time into the band; tiles decode one tile row at a time, so the band is the tile height (at most the image height). Planar files read the same row range from each plane's strips or tiles, which costs nothing extra because the whole file is already a span.
- **Missing StripByteCounts:** derived for uncompressed data, otherwise `MalformedFileException`.
- **Metadata:** EXIF from the EXIF IFD (34665) together with GPS (34853) and the descriptive IFD0 tags, returned in the shape plan 1 fixes (section 4.4); XMP from tag 700; ICC from tag 34675 (not returned for a CMYK source, as for JPEG).
- **Deflate** uses `System.IO.Compression.ZLibStream`, as `DeflateTileCodec` does.

## 7. TIFF encode

- Classic little-endian TIFF, RGB with alpha, 8 or 16 bits per channel from the `TileFormat`, ExtraSamples 2 (unassociated), PlanarConfiguration 1, strips sized so that each holds at most 1 MiB of uncompressed data (at least one row).
- Compression None, LZW or Deflate (`TiffCompression.Zip`) from the existing enum. LZW and Deflate use Predictor 2, which every reader supports and which compresses photographic data markedly better. PackBits stays decode-only, because adding it to the public enum is a surface change no consumer asked for.
- Metadata: XMP as tag 700; the EXIF IFD and the GPS IFD written as sub-IFDs with every offset relocated; descriptive IFD0 tags from the source EXIF (Make, Model, DateTime, Artist, Copyright, Software, ImageDescription and the like) copied through an allowlist, so no structural tag (dimensions, strips, compression, photometric) can come from the source; orientation 274 written as 1 when carried blocks exist, matching WIC. A MakerNote is copied as opaque bytes, and vendor MakerNotes with absolute offsets can break when relocated; that is an industry-wide limit, and a JPEG-to-JPEG export, which copies the APP1 payload verbatim, does not suffer it.
- No ICC profile, as for JPEG.

## 8. Shared metadata layer

`Formats/Exif` holds one IFD reader and writer used by both codecs: entry parsing through `SafeBinaryReader`, either byte order, a cap of `FormatCaps.TiffIfdEntries` entries per IFD, offset checks against the block, cycle detection for IFD chains and sub-IFD pointers, and an offset-relocating writer. It does not replace `DcpReader`'s or `CodecRegistry.ReadIfd0Markers`' small readers, which work and are out of scope. The JPEG segment reader (markers, APPn payloads, ICC chunks, extended XMP) lives in `Formats/Jpeg`.

## 9. Performance

### 9.1 What the gated fixture stresses

`open.jpeg24`'s fixture is random noise at quality 90, so almost every coefficient of every block is non-zero. That makes Huffman decoding, not the IDCT, the likely largest cost, which matters for where effort goes. At 4:2:0 a 6000 by 4000 image has 375,000 luma and 187,500 chroma blocks, 562,500 in all. The following budget is an estimate, not a measurement; this session could not run code, and plan 5 measures before it optimises:

| Stage | Rough scalar cost | With SIMD |
|---|---|---|
| Huffman decode (about 40 to 60 symbols per block) | 200 to 350 ms | Not vectorisable; a lookahead table helps |
| Dequantise and IDCT | 60 to 120 ms | 15 to 35 ms |
| Upsampling and YCbCr to BGRA (24 million pixels) | 70 to 120 ms | 15 to 30 ms |
| Sink ingest into tiles | Same as the WIC path today | Unchanged |

### 9.2 The work

1. **Measure first.** Plan 5 opens with a scalar profile of the plan 2 and 4 decoder on the gated fixture, per stage.
2. **Huffman:** a 9-bit lookahead table that resolves most codes and their magnitude bits in one lookup, a 64-bit bit buffer refilled eight bytes at a time with a fast path when the next bytes hold no `0xFF`, and the slow path only for long codes and markers.
3. **IDCT:** the integer "islow" algorithm (Loeffler, Ligtenberg and Moschytz, as in libjpeg's `jidctint.c`), with dequantisation fused, an all-zero AC shortcut, and `Vector128` and `Vector256` versions written with the cross-platform `System.Runtime.Intrinsics` helpers (so Arm64 gets the 128-bit path through AdvSimd). Integer arithmetic makes the scalar and vector results bit-identical, and a test in the `KernelDispatchTests` pattern proves it on every level the machine supports. A floating-point AAN IDCT would be faster, but fused multiply-add and compiler choices change its rounding between platforms, which would break cross-platform identity and the portable goldens; it is rejected.
4. **Upsampling and colour conversion:** vectorised over a row, in fixed point, bit-identical to scalar.
5. **Selection** through `KernelDispatch.DetectedLevel`, so a test can call each level directly.
6. **If 1,000 ms is still missed:** a two-stage pipeline, entropy decoding of MCU row n + 1 on the calling thread while one helper thread runs IDCT and colour conversion on row n, with rows still reaching the sink top-down from one thread. It is not built unless the measurement says so. Restart-interval parallelism would help only files that carry restart markers, and the WIC-made fixture probably has none (Unknown).

### 9.3 The benchmark rows

| Row | Target | Gated | What it measures |
|---|---|---|---|
| `open.jpeg24` | 1,000 ms | yes, unchanged | WIC, through `BenchEngines` |
| `open.jpeg24.portable` (new) | 1,000 ms | yes | The same WIC-encoded fixture through an engine whose `SystemCodecs` is `PortableImageCodecs.Instance` |
| `open.tiff24.lzw` (new) | 1,000 ms | no | A 24 MP 8-bit RGB LZW TIFF written by the managed encoder, through the managed decoder |

`BenchmarkHarnessRowsTests` gains the two ids in its gated map, and darkfoto's `dfverify bench` picks the new rows up through the shared harness. Acceptance is the reference machine's median; on any other machine the plan records both JPEG rows side by side, and a managed median above 1.5 times WIC's on the same machine is a warning to investigate before the reference run, not a failure.

## 10. Parity with WIC and how it is measured

### 10.1 The harness

`JpegWicParityTests` and `TiffWicParityTests` in `Darkraise.Win32UI.Tests` follow `PngWicParityTests`: the same bytes go through `WicDecoder` and the managed decoder into `MemoryRasterSink`, and the result compares format, size, pixels, ICC bytes, the EXIF and XMP blocks, orientation and frame count. JPEG compares pixels through `ImageCompare` against two new rows in `tests/assets/verification/tolerances.json`, `parity/jpeg-wic` and `parity/tiff-wic`, with a new `ReferenceBasis.Wic` member in `ToleranceTable.cs`. TIFF is lossless, so its row is exact (`maxPerChannelDelta` 0). An intended difference is asserted as a rule in its own test, as PNG's 16-bit grey is.

### 10.2 Characterisation before matching

WIC's JPEG internals are undocumented. Each plan that decodes something first measures what WIC does, on fixtures it controls, and writes the finding into the plan's notes file and a Windows test that pins it (so a Windows update that changes WIC is noticed):

| Plan | Question |
|---|---|
| 1 | The exact bytes `WicMetadataBlocks.Serialize` returns for a JPEG App1 EXIF, a TIFF IFD and an XMP packet; whether extended XMP is merged |
| 2 | The IDCT's rounding (single-coefficient blocks), the upsampling filter (a chroma step edge at 4:2:0 and 4:2:2), the YCbCr constants and rounding (flat blocks over the gamut), and what WIC does with a truncated file and a broken RST sequence |
| 4 | The CMYK and YCCK formula, the Adobe inversion with and without an APP14 marker, and whether WIC returns a CMYK source's ICC profile |
| 6 | ExtraSamples 0, 16-bit grey, 16-bit CMYK output depth, and WIC's frame count for chained IFDs |

### 10.3 Tolerance target

The target for `parity/jpeg-wic` is a maximum per-channel difference of 2 and a mean of at most 0.25 at 8 bits over the parity fixtures. If characterisation finds that WIC is exactly libjpeg's islow IDCT with a known upsampler, the row tightens to exact. If no candidate gets within 2, plan 2 stops and brings the measured numbers to the owner rather than widening the row on its own.

### 10.4 Encode parity

- WIC decodes every managed-encoded file. TIFF must come back byte-identical in pixels.
- JPEG: at quality 50, 75, 90 and 100 and each subsampling, the managed file's mean absolute error against the source, decoded by WIC, is at most WIC's own encode's error plus 0.5 levels, and its size is between 0.8 and 1.25 times WIC's. The numbers are recorded in the test's summary.
- Portable goldens (`PortableExportGoldenTests` in `Darkraise.Tests`): the managed JPEG bytes and the managed TIFF bytes for None and LZW are hashed, stable on all three operating systems. TIFF Deflate is pinned by round trip, not by hash, because its bytes depend on the runtime's zlib (the XP-50-1 ruling for PNG).
- The existing `ExportGoldenTests` keep pinning WIC's bytes, unchanged, since WIC stays the Windows default.

### 10.5 Self-consistency checks, independent of WIC

- A progressive file and a baseline file carrying the same coefficients decode bit-identically.
- A file with restart intervals and the same file without them decode bit-identically.
- Every SIMD level equals scalar.
- Managed encode then managed decode is lossless for TIFF and stable (decode, re-encode at the same settings, decode) for JPEG.

## 11. Hostile-file hardening

### 11.1 Rules

- Every read goes through `SafeBinaryReader` or bounds-checked span slicing; offset plus length is checked in 64-bit arithmetic before any slice, as `SafeBinaryReader.Take` does.
- `DocumentLimits.CheckDimensions` runs before any allocation whose size comes from the header, not only in `sink.Begin`.
- Every decompressor stops at the expected output size and treats overshoot as malformed (the `tile-inflate-overshoot.dfp` precedent); LZW checks every code against the table size; PackBits checks every run against the remaining input and output.
- Loops driven by file values are bounded: IFD entries, IFD chains (cycle detection plus `FormatCaps.TiffPages`), JPEG scans (`FormatCaps.JpegScans`), ICC chunks (255 by format), extended XMP chunks (bounded by `FormatCaps.XmpPacketBytes`).
- The decoders check the `CancellationToken` at every MCU row and every strip or tile row.
- **Plausibility before a large allocation:** a progressive JPEG must contain at least one bit of entropy data per block of its first scan before the coefficient store is allocated, so a tiny file declaring 200 million pixels cannot make the decoder allocate 1.6 GB (the CVE-2019-13960 class, where libjpeg-turbo allocated heavily for a progressive file with false dimensions). This follows the PNG decoder's IDAT plausibility check.

### 11.2 New caps in `FormatCaps`

| Cap | Value | Why |
|---|---|---|
| `JpegScans` | 256 | Real progressive files carry about 10 scans; each scan walks the whole coefficient store, so the cap bounds CPU time for a file of many tiny scans |
| `TiffIfdEntries` | 4,096 | Matches `DcpIfdEntries`; real IFDs hold fewer than 100 |
| `TiffPages` | 65,536 | Bounds the frame-count walk; far above any real multi-page TIFF |

Strip and tile counts are not capped by a constant: they must equal the count derived from the dimensions and the strip or tile size, which `DocumentLimits` already bounds.

### 11.3 The malformed corpus

New fixtures in `tests/assets/verification/corpus/malformed`, built by procedural generators in the test files (the `MalformedCorpusTests` pattern: committed, never generated as a side effect of a run, with a non-vacuity check naming the exact set), registered in `register.json` as `corpus.malformed-jpeg` (`corpus/malformed/*.jpg`) and `corpus.malformed-tiff` (`corpus/malformed/*.tif`) with storage `git` and gate `commit`, and marked `-text` in `.gitattributes` beside the existing `*.dfp` and `*.dcp` lines. Because they are in git rather than LFS, their tests are **not** `Category=Corpus`: they run on Windows, Ubuntu and macOS.

- **JPEG (expected `MalformedFileException` unless marked U for `UnsupportedFormatException`):** truncated in a header, truncated mid-scan, zero width, absurd dimensions, five components, sampling factor 0 and 5, eleven blocks per MCU, duplicate component ids, missing quantisation table, missing Huffman table, over-subscribed Huffman table, SOS before SOF, a scan naming a component the frame lacks, progressive Ss greater than Se, Se above 63, a DC scan with Se not 0, successive-approximation mismatch, 257 scans, RST out of order, ICC chunk-count mismatch, ICC chunks over the cap, extended XMP offset past its length, EXIF IFD loop, EXIF offset past the block, a tiny progressive file declaring 200 million pixels, arithmetic coding (U), lossless (U), 12-bit (U), DNL (U).
- **TIFF:** a bad byte-order mark, IFD0 past the end, an IFD loop, an absurd entry count, zero and absurd dimensions, a strip offset past the end, a strip count that does not match the dimensions, offset plus count wrapping 32 bits, an LZW code past the table, LZW and Deflate output overshoot, a PackBits overrun, a short palette, mismatched BitsPerSample, a zero and an absurd tile size, a planar file missing a plane, 65,537 chained pages, CIELab (U), floating-point samples (U), Predictor 3 (U), JPEG compression (U).

Each fixture is opened through `DocumentManager.OpenAsync` on an engine whose `SystemCodecs` is `PortableImageCodecs.Instance`, the full probe-and-open path a real caller uses, and must fail with the exception the test's table names, within a time bound.

### 11.4 Mutation fuzzing

`JpegMutationTests` and `TiffMutationTests` (portable) take small valid fixtures of every supported kind and apply deterministic, seeded mutations: bit flips, byte runs, truncations, segment and IFD-entry duplication and deletion, and length fields set to 0, 1 and maximum. Each decode must succeed or throw a `FileFormatException` subclass, finish within a per-input time bound, and allocate no more in total (`GC.GetAllocatedBytesForCurrentThread`, a total and therefore an upper bound on the peak) than a fixed multiple of the declared pixel count plus a constant. The default run is 1,000 mutations per format, a few seconds; `DARKRAISE_FUZZ_ITERATIONS` raises it for a soak run. A failing seed is printed so it can become a committed corpus file. Third-party fuzzers are not used: SharpFuzz needs AFL's native tooling, and test projects follow the same no-native-dependency rule here.

## 12. Memory

- **Sequential JPEG and stripped TIFF** stream: about one 256-row band of BGRA plus one MCU row or strip of samples, a few megabytes at 24 MP.
- **Tiled TIFF** holds one tile row: at worst the whole image for a single-tile file, at most 8 bytes per pixel (16-bit RGBA).
- **Progressive JPEG** holds every coefficient: 2 bytes × 64 per block per component, which is 3 bytes per pixel at 4:2:0, 6 at 4:4:4 and 8 for 4:4:4:4 CMYK. At 24 MP that is 72 MB, 144 MB and 192 MB; at the 200 MP limit, 600 MB to 1.6 GB, which `DocumentLimits` already bounds. The store is a list of pooled chunks, one per component block row, rather than one array, so it never needs an array over 2 GB and returns to `ArrayPool` when the decode ends or fails.
- All of these stay inside the 20 bytes per pixel of transient memory the modder reserves for a decode (measured for the PNG decoder on 2026-10-17), on top of the tile store the sink fills either way.
- **Testable bound:** the decoders rent through one internal pooled-buffer helper that records its largest request; a test asserts that the largest single request is at most one output band (width × bytes per pixel × 256) for sequential JPEG and stripped TIFF, at most one tile row for tiled TIFF, and at most one coefficient chunk (one component block row) for progressive JPEG. Peak memory is measured this way, not by `GC.GetAllocatedBytesForCurrentThread`, which counts a total (the Part G finding).

## 13. Tests, fixtures and CI

### 13.1 Portable (`Darkraise.Tests`, three operating systems)

Unit tests for every decoder and encoder path; managed round trips; the fixture writers' self-tests; the malformed corpus and mutation tests; SIMD equals scalar (Arm64 macOS exercises the 128-bit AdvSimd path in CI); opening through an engine on `PortableImageCodecs`; `CodecBackendChain` against stub backends (fallback only on a pre-`Begin` `UnsupportedFormatException`, never on `MalformedFileException`, unions of the sets, carrier passthrough); `UsePortableImaging` fills only a null `SystemCodecs`; portable export goldens. The existing tests that expect JPEG to be unavailable without a backend (`SystemCodecExportTests`, `CodecRegistrySystemRowsTests`) stay valid, because `TestEngines` still defaults to no backend.

### 13.2 Windows (`Darkraise.Win32UI.Tests`)

The parity and characterisation tests (section 10), carrier cross-reads both ways, a managed-first chain over the real WIC backend (a GIF still opens; a floating-point TIFF falls back and opens), and the benchmark harness rows.

### 13.3 Fixtures

- **`JpegFixtureWriter`** in `Darkraise.Imaging.Testing` (portable, core-only, reaching the encoder's internals through the existing `InternalsVisibleTo`): it writes a JPEG from coefficient planes or pixels with any sampling factors, 1, 3 or 4 components, any Adobe transform, extended or progressive scan scripts (spectral selection and successive approximation), restart intervals, and segment-level mutations for the hostile corpus. It transcodes losslessly, which is what makes the progressive-equals-baseline check possible, and WIC remains the oracle because it decodes the writer's files too. This is chosen over third-party sample files because it covers every variant on demand with no licence question.
- **`TiffFixtureWriter`** likewise: every photometric, bit depth, compression, predictor, byte order, strip and tile layout, planar configuration, ExtraSamples value and IFD chain, plus mutations.
- **A real-photo corpus** (camera JPEGs, a Photoshop CMYK JPEG, scanner TIFFs) would catch quirks synthetic fixtures miss. It is optional: files are added to LFS under `corpus/jpeg` and `corpus/tiff` as `Category=Corpus` only once their redistribution terms are confirmed (the cross-platform row 20 caveat), and the programme does not wait for them. They are the evidence section 3.2 asks for before any default flip.

## 14. Phased decomposition

Each row is one plan, reviewed to convergence and executed subagent-driven (the repository's standing rules), ending with a local commit on its branch.

| Plan | Contents | Depends on | Size |
|---|---|---|---|
| 1. Foundation and metadata | Internal `PortableImageCodecs` (empty format sets), `CodecBackendChain`, `PortableImaging`; `FormatCaps` additions; the JPEG segment reader; EXIF, XMP (with extended), ICC-chunk, Adobe and JFIF readers; the shared IFD reader and writer (`Formats/Exif`); the 1×1 JPEG carrier reader (the writer comes with plan 3); `ReferenceBasis.Wic`; characterisation of WIC's metadata block shapes; chain tests on stubs | - | M |
| 2. Sequential JPEG decode | SOF0 and SOF1, all sampling factors, restart markers, grey, YCbCr and RGB, scalar; WIC characterisation of IDCT, upsampling and colour; the `parity/jpeg-wic` row; the JPEG half of the malformed corpus and its mutation tests; `Jpeg` joins `DecodeFormats` | 1 | L |
| 3. JPEG encode and fixture writer | The baseline encoder, the managed 1×1 JPEG carrier (the JPEG decoder returns an empty carrier until this plan, which is harmless while the types are internal), `JpegFixtureWriter`, encode parity, portable JPEG goldens; `Jpeg` joins `EncodeFormats` | 2 | M |
| 4. Progressive and CMYK | SOF2 with every scan kind and EOB runs, the coefficient store, the plausibility check and scan cap, CMYK and YCCK with WIC characterisation, the progressive-equals-baseline and restart checks, the rest of the JPEG corpus | 3 | L |
| 5. JPEG performance | Scalar profile first; Huffman lookahead, SIMD IDCT, SIMD upsampling and colour, bit-identity tests; the `open.jpeg24.portable` row; the pipeline only if measurement requires it | 4 | M |
| 6. TIFF decode | Everything in section 6, `TiffFixtureWriter`, WIC characterisation, `parity/tiff-wic`, the TIFF corpus and mutation tests; `Tiff` joins `DecodeFormats` | 1 | L |
| 7. TIFF encode and release | Section 7 with EXIF relocation, the managed 1×1 TIFF carrier (the TIFF decoder returns an empty carrier until this plan), TIFF encode parity and goldens, `open.tiff24.lzw`; the three types become public; the `IImageCodecBackend` and `CodecSource` documentation, `CHANGELOG.md`, `CLAUDE.md` principle 1a and the engine overview updated; register rows closed | 3, 6 | M |

## 15. Risks the spec could not retire, and adjacent findings

Risks:

1. **WIC parity may not reach the target.** WIC's IDCT and upsampler are undocumented; characterisation may find a filter none of the three candidates reproduces. Mitigation: measure in plan 2 before writing the colour path; a stop rule rather than a quietly widened tolerance.
2. **The 1,000 ms gate is unproven.** The section 9 budget is an estimate made without running code, the noise fixture is the worst case for Huffman decoding, and this machine is not the reference machine. Mitigation: plan 5 measures first and has one named fallback lever.
3. **WIC behaviours that could not be observed** in this session: truncated JPEG handling, the CMYK formula and Adobe inversion, the exact App1 and IFD block bytes, ExtraSamples 0, and the frame count. Each is a characterisation task with a pinned test (section 10.2).
4. **Reference-machine access.** The gated rows only gate there. If no session can run on it, acceptance item 6 stays open with a recorded local measurement.
5. **The long tail of real files.** Synthetic fixtures cannot cover every camera and scanner quirk until a licensed real-photo corpus exists, which is why the Windows default does not change (section 3.2).
6. **MakerNote relocation** into TIFF can break vendor offsets (section 7).

Adjacent findings, outside this spec, which the owner may want as register rows:

- **Exports never embed an ICC profile.** WIC's JPEG and TIFF encoders and the managed PNG encoder write none, so a document in Adobe RGB exported with `ExportColorMode.KeepWorkingProfile` loses its profile and shows wrong colours in colour-managed viewers. This is existing behaviour in every format; the managed encoders keep it so parity holds.
- **A CMYK JPEG opened through WIC may become a document tagged with a CMYK profile.** `WicColorProfile.TryRead` returns the frame's colour context and `IccProfileReader` accepts CMYK profiles, so `ResolveEmbeddedProfile` would register it, against `ProfileCommands`' rule. This is Unknown until plan 4 checks it.
- **`CodecSource.WicInbox`** labels every system row whatever backend fills it. No code outside the tests reads `CodecSource` (searched across the framework, darkfoto and the modder), so plan 7 changes only its documentation to "through `EngineOptions.SystemCodecs`" rather than adding an enum member.

## 16. Acceptance

1. `PortableImageCodecs`, `CodecBackendChain` and `PortableImaging.UsePortableImaging` are public, in core, and `CorePortabilityTests` passes.
2. On Windows, Ubuntu and macOS, the portable suite opens and exports JPEG and TIFF through `PortableImageCodecs` (`tools/test.sh --project core` here, `portable-tests.yml` in CI).
3. `JpegWicParityTests` and `TiffWicParityTests` pass: JPEG within `parity/jpeg-wic` (target: maximum 2, mean 0.25 at 8 bits, or exact), TIFF exact, and every intended difference asserted as a rule.
4. Every file in the new malformed JPEG and TIFF corpus fails with the exception its table names, and the mutation tests pass at their default iteration count on all three operating systems.
5. Progressive-equals-baseline, restart-equals-none and SIMD-equals-scalar hold bit for bit.
6. `open.jpeg24.portable` has a median of at most 1,000 ms on the reference machine (`tools/bench-imaging.sh open.jpeg24.portable`), and `open.jpeg24` still passes.
7. A managed-first chain over WIC opens GIF and a floating-point TIFF through the fallback, and refuses a malformed JPEG without falling back.
8. Carriers cross-read: a WIC carrier exported by the managed encoder and a managed carrier exported by WIC both keep EXIF and XMP.
9. The largest pooled request stays within section 12's bounds in its tests.
10. `tools/test.sh --project all` passes in Release, `tools/warnings.sh core` and `tools/warnings.sh win32ui` show no new warning, and the existing `ExportGoldenTests`, `SystemCodecOpenTests` and WIC tests are unchanged and green.
11. No darkraise process started by the programme is left running (`tools/orphans.ps1`).

## 17. Decisions taken for the owner

1. **Coexistence: approach A.** A portable backend in core, opted into by the host; WIC stays the Windows default. Rejected: built-in codecs (B) and a managed-first Windows default (C), both for their blast radius.
2. **No Win32UI API for managed-first.** The host composes `CodecBackendChain` itself; rejected: a new `UseWindowsImaging` overload.
3. **Fallback only on `UnsupportedFormatException` before `sink.Begin`, never on `MalformedFileException`.** Rejected: fall back on any format error.
4. **The managed carrier is a valid 1×1 file in the source container,** readable by both backends. Rejected: producer-tagged carriers.
5. **The public types stay internal until plan 7.** Rejected: public from plan 1, which a mid-programme package would ship half-working.
6. **Decoded variants:** baseline, extended 8-bit and progressive JPEG with restart markers and every sampling factor; refused: 12-bit, arithmetic, lossless, hierarchical, DNL.
7. **Truncated or RST-broken JPEG is refused,** not shown as a grey-filled partial picture, because the seam has no warning channel.
8. **CMYK and YCCK convert with WIC's device formula and inversion convention,** and a CMYK source's ICC profile is not returned. Rejected: ICC-managed CMYK, which the colour engine cannot do.
9. **Chroma upsampling, IDCT rounding and colour constants follow WIC,** chosen by measurement.
10. **Encode is in scope** (baseline JPEG, TIFF None, LZW and Deflate), because a portable host must be able to export; no progressive encode, optimised tables or restart markers.
11. **JPEG quality uses the IJG curve over the annex K tables,** compared against WIC rather than reverse-engineered.
12. **Orientation on JPEG export is rewritten in place to 1, and not added when absent.** Rejected: rebuilding the EXIF block to add the tag, which would move MakerNote offsets.
13. **TIFF encode uses Predictor 2 for LZW and Deflate, always writes unassociated alpha, and keeps PackBits decode-only.** Rejected: a public `TiffCompression.PackBits`.
14. **TIFF decode scope** as section 6's table; 16-bit greyscale stays 16-bit, an intended difference from WIC, following the PNG precedent.
15. **Frame 0 only, with the frame count reported.** Multi-page import is a non-goal.
16. **No embedded ICC on export,** matching every current encoder; flagged as an adjacent finding.
17. **Integer islow IDCT and FDCT with `Vector128` and `Vector256` and a bit-identical scalar fallback.** Rejected: a floating-point AAN transform, whose rounding varies across platforms.
18. **A new gated row `open.jpeg24.portable` at 1,000 ms** beside the unchanged `open.jpeg24`, plus a non-gated `open.tiff24.lzw`.
19. **New caps:** `JpegScans` 256, `TiffIfdEntries` 4,096, `TiffPages` 65,536, and a plausibility check before the progressive coefficient store is allocated.
20. **The hostile corpus is procedural and committed in git,** so it runs on all three operating systems and is not `Category=Corpus`; the fuzzing is in-house and seeded.
21. **Synthetic fixture writers over third-party sample files;** a real-photo LFS corpus is optional and waits for confirmed licences.
22. **`CodecSource.WicInbox` gets a documentation fix only,** no new enum member.
23. **Plan order** 1 to 7 as section 14, with TIFF decode (plan 6) free to move up after plan 1.

## 18. Registers on approval

When the owner approves this spec, closeout register row 9 is assigned to it, the spec opens its own register with one row per plan in section 14 and one per adjacent finding the owner wants tracked, and cross-platform row 10 points at that register. This draft changes no register.

## 19. References

- ITU-T T.81, JPEG: https://www.w3.org/Graphics/JPEG/itu-t81.pdf
- ITU-T T.871 and T.872 (JFIF; the Adobe APP14 transform values are summarised from T.872 in the libjpeg-derived sources below)
- TIFF 6.0 specification (1992): https://www.itu.int/itudoc/itu-t/com16/tiff-fx/docs/tiff6.pdf
- libjpeg's APP14 writer and its note on the transform flag: https://accserv.lepp.cornell.edu/svn/packages/root/graf2d/asimage/src/libAfterImage/libjpeg/jcmarker.c
- The inverted-CMYK convention, quoting libjpeg's documentation: https://wiki.mozilla.org/PDF.js/EMBED
- The APP14 identifier is not NUL-terminated: https://gitlab.freedesktop.org/gstreamer/gstreamer/-/merge_requests/7356
- libjpeg-turbo's islow IDCT: https://fuchsia.googlesource.com/third_party/libjpeg-turbo/+/refs/tags/3.0.2/jidctint.c
- Go's decoder against libjpeg (IDCT differences of 1, upsampling differences of up to 8 of 256): https://golang.org/cl/164056
- ICC profiles in JPEG APP2 (ICC.1:2010 annex B.4), as implemented by libjpeg-turbo: https://skia.googlesource.com/external/github.com/libjpeg-turbo/libjpeg-turbo/+/HEAD/jcicc.c
- Extended XMP in JPEG (XMP Specification Part 3, section 1.1.3.1), as implemented by Skia: https://skia.googlesource.com/skia/+/HEAD/src/codec/SkJpegXmp.cpp
- EXIF (CIPA DC-008, version 2.31 translation): https://people.cs.umass.edu/~liberato/courses/2017-spring-compsci365/files/DC-008-Translation-2016-E.pdf
- CVE-2019-13960, memory use from a progressive JPEG with false dimensions: https://nvd.nist.gov/vuln/detail/CVE-2019-13960
- .NET cross-platform vector intrinsics: https://learn.microsoft.com/en-us/dotnet/api/system.runtime.intrinsics.vector128
