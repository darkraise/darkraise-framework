using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Imaging.Formats.Wic;

// EXIF orientation and pixel-format helpers shared by the WIC decode and encode paths (doc 10 §Metadata,
// §Orientation bake). Orientation is baked into pixels at ingest so the in-engine surface is always
// orientation 1; the encode path writes the orientation tag back through a metadata query writer.
internal static class WicMetadata
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    // Classic EXIF orientation (1-8) decomposed into an exact integer permutation of destination pixels.
    // Gather semantics (destination -> source), verified against the canonical EXIF Row-0/Column-0 table:
    //   dx' = FlipX ? destW-1-dx : dx;  dy' = FlipY ? destH-1-dy : dy;
    //   (sx, sy) = Transpose ? (dy', dx') : (dx', dy')
    // where destination dimensions swap for the transposed values (5-8). Values outside 1-8 fall back to
    // the identity so an out-of-range tag never rotates a valid image.
    //   2 flip-H, 3 rotate-180, 4 flip-V, 5 transpose, 6 rotate-90-CW, 7 transverse, 8 rotate-90-CCW.
    public static (bool Transpose, bool FlipX, bool FlipY) OrientationTransform(int exif) =>
        exif switch
        {
            1 => (false, false, false),
            2 => (false, true, false),
            3 => (false, true, true),
            4 => (false, false, true),
            5 => (true, false, false),
            6 => (true, true, false),
            7 => (true, true, true),
            8 => (true, false, true),
            _ => (false, false, false),
        };

    // EXIF orientation (FR-FILE-12) surfaced for the ingest bake; absent or unreadable => 1. Entirely
    // best-effort: any COM/marshalling failure falls back to 1 so orientation never breaks a valid decode.
    public static int ReadOrientation(IWICBitmapFrameDecode frame)
    {
        nint readerPtr = 0;
        try
        {
            if (frame.GetMetadataQueryReader(out readerPtr) < 0 || readerPtr == 0)
            {
                return 1;
            }
            var reader = (IWICMetadataQueryReader)
                ComWrappers.GetOrCreateObjectForComInstance(
                    readerPtr,
                    CreateObjectFlags.UniqueInstance
                );
            try
            {
                int value =
                    TryReadOrientation(reader, "/app1/ifd/{ushort=274}") // JPEG EXIF Orientation (0x0112)
                    ?? TryReadOrientation(reader, "/ifd/{ushort=274}") // TIFF EXIF Orientation
                    ?? 1;
                return value is >= 1 and <= 8 ? value : 1;
            }
            finally
            {
                ((ComObject)(object)reader).FinalRelease();
            }
        }
        catch (COMException)
        {
            return 1;
        }
        catch (InvalidCastException)
        {
            return 1;
        }
        finally
        {
            if (readerPtr != 0)
            {
                Marshal.Release(readerPtr);
            }
        }
    }

    // Writes the EXIF orientation tag (0x0112) on an encode frame's metadata query writer. The path is
    // container-specific: JPEG carries the tag inside the APP1/EXIF IFD, TIFF in the top-level IFD.
    public static int WriteOrientation(
        IWICMetadataQueryWriter writer,
        ushort orientation,
        string path
    )
    {
        var value = new PropVariant { Vt = Wic.VtUi2, ValueLow = orientation };
        return writer.SetMetadataByName(path, in value);
    }

    // WIC source pixel formats with 16 bits per channel (16-bit PNG/TIFF); all convert to the converter-
    // supported 64bppRGBA target and swizzle into BGRA16. Any other 16-bit source WIC might report simply
    // falls to the 8bpc path (precision loss, never a crash).
    public static bool IsDeep(Guid sourceFormat)
    {
        foreach (var deep in DeepFormats)
        {
            if (deep == sourceFormat)
            {
                return true;
            }
        }
        return false;
    }

    // Swaps the two-byte R and B channels of packed 64bpp pixels in place (B,G,R,A <-> R,G,B,A). WIC's
    // 64bppRGBA is R,G,B,A little-endian per channel; engine BGRA16 tiles are B,G,R,A. The operation is its
    // own inverse, so decode (RGBA->BGRA) and encode (BGRA->RGBA) share it.
    public static void SwapRedBlue16(Span<byte> pixels)
    {
        for (int i = 0; i + 8 <= pixels.Length; i += 8)
        {
            (pixels[i + 0], pixels[i + 4]) = (pixels[i + 4], pixels[i + 0]);
            (pixels[i + 1], pixels[i + 5]) = (pixels[i + 5], pixels[i + 1]);
        }
    }

    // Block-copies carried metadata from a decoded frame onto an encode frame per MetadataPolicy (doc 10
    // §Metadata, FR-FILE-12): Preserve initializes the encode frame's metadata store from the decode frame's
    // via IWICMetadataBlockWriter.InitializeFromBlockReader — WIC's canonical whole-store re-encode copy.
    // The blocks stream inside WIC, so no packet bytes are ever materialized in-process (the
    // FormatCaps.XmpPacketBytes/IccBytes caps bound the paths that DO materialize bytes: the XMP sidecar
    // module and ICC ingest). StripAll writes no blocks and scrubs any known block path the encoder may have
    // pre-populated. Both directions are best-effort: a container without block interfaces (BMP) or an
    // unsupported copy is skipped, never an error (metadata must not fail an export).
    public static void CopyBlocks(
        IWICBitmapFrameDecode source,
        IWICBitmapFrameEncode destination,
        Guid container,
        MetadataPolicy policy
    )
    {
        if (policy == MetadataPolicy.StripAll)
        {
            string[] paths = BlockPaths(container);
            if (paths.Length != 0)
            {
                WithQueryWriter(destination, writer => StripAll(writer, paths));
            }
            return;
        }
        if (
            SameContainer(source, container)
            && source is IWICMetadataBlockReader blocks
            && destination is IWICMetadataBlockWriter writer
        )
        {
            _ = writer.InitializeFromBlockReader(blocks);
            return;
        }

        // ⚠ InitializeFromBlockReader is SAME-CONTAINER ONLY. Measured: a JPEG's blocks copied onto a
        // TIFF frame that way carry NOTHING and report no error, so Preserve silently dropped every
        // tag on any cross-format export. Owner decision 2026-08-09: rebuild the blocks for the
        // destination container instead. WIC's query grammar is what makes that possible — the same
        // logical block is addressed by a different path per container.
        CopyAcrossContainers(source, destination, container);
    }

    /// <summary>
    /// Whether the frame carries any metadata this build would preserve.
    /// </summary>
    /// <remarks>
    /// ⚠ Needed because the carrier is a 1x1 ENCODED IMAGE: it is several hundred bytes of container
    /// even when the source had no metadata at all, so "is the carrier empty" can never answer "did the
    /// document have anything to lose". Asking the source directly is the only honest form of that
    /// question — otherwise every PNG export from a JPEG source warns about metadata that never existed.
    /// </remarks>
    public static bool HasAnyBlocks(IWICBitmapFrameDecode frame)
    {
        bool any = false;
        WithQueryReader(
            frame,
            reader =>
            {
                string ifd0 =
                    (reader.GetContainerFormat(out var container) >= 0 ? Ifd0Path(container) : null)
                    ?? "/ifd";
                foreach (string block in SubBlocks)
                {
                    any |= Exists(reader, SubBlockPath(ifd0, block));
                }
                foreach (ushort tag in Ifd0Tags)
                {
                    any |= Exists(reader, $"{ifd0}/{{ushort={tag}}}");
                }
            }
        );
        return any;
    }

    private static bool Exists(IWICMetadataQueryReader reader, string path)
    {
        var value = default(PropVariant);
        if (reader.GetMetadataByName(path, ref value) < 0)
        {
            return false;
        }
        Wic.PropVariantClear(ref value);
        return true;
    }

    // Sub-blocks are copied whole: reading one by name yields a VT_UNKNOWN holding a reader for it, and
    // handing that straight to the destination's writer makes WIC re-serialise it into the destination's
    // own encoding. IFD0 is NOT copied whole — it also holds structural tags (strip offsets, dimensions)
    // that belong to the encoder — so its carried tags are named one by one.
    private static readonly string[] SubBlocks = ["exif", "gps", "xmp"];

    // The IFD0 tags carried across a container change.
    //
    // ⚠ THIS IS A NAMED SUBSET, not everything in IFD0, and that is a real limitation of the
    // cross-container path: a loose IFD0 tag outside this list is dropped when the export container
    // differs from the source's. It is narrow rather than arbitrary — the EXIF and GPS SUB-IFDs, where
    // exposure, lens, camera settings and coordinates actually live, are copied WHOLE above, so what
    // this list governs is only the handful of top-level scalars beside them.
    //
    // Resolution tags are deliberately absent: they are the encoder's to write, and a stale pair would
    // contradict the file it lands in.
    private static readonly ushort[] Ifd0Tags =
    [
        270, // ImageDescription
        271, // Make
        272, // Model
        274, // Orientation
        305, // Software
        306, // DateTime
        315, // Artist
        33432, // Copyright
        0x0213, // YCbCrPositioning — describes the source's chroma siting, harmless to carry
    ];

    private static void CopyAcrossContainers(
        IWICBitmapFrameDecode source,
        IWICBitmapFrameEncode destination,
        Guid container
    )
    {
        string? destinationIfd0 = Ifd0Path(container);
        if (destinationIfd0 is null)
        {
            return; // PNG, BMP, WebP: no block grammar to rebuild into (the caller warns)
        }

        WithQueryReader(
            source,
            reader =>
                WithQueryWriter(
                    destination,
                    writer =>
                    {
                        // The source's own container decides how to ADDRESS it, and it is discovered
                        // from the frame rather than assumed: the caller only knows where it is going.
                        string sourceIfd0 =
                            (
                                reader.GetContainerFormat(out var sourceContainer) >= 0
                                    ? Ifd0Path(sourceContainer)
                                    : null
                            ) ?? "/ifd";
                        foreach (string block in SubBlocks)
                        {
                            CopyOne(
                                reader,
                                writer,
                                SubBlockPath(sourceIfd0, block),
                                SubBlockPath(destinationIfd0, block)
                            );
                        }
                        foreach (ushort tag in Ifd0Tags)
                        {
                            CopyOne(
                                reader,
                                writer,
                                $"{sourceIfd0}/{{ushort={tag}}}",
                                $"{destinationIfd0}/{{ushort={tag}}}"
                            );
                        }
                    }
                )
        );
    }

    // XMP hangs off the top-level IFD in TIFF but is a sibling of APP1 in JPEG, so it is the one
    // sub-block whose path is not simply "<ifd0>/<name>".
    private static string SubBlockPath(string ifd0, string block) =>
        block == "xmp" && ifd0 == "/app1/ifd" ? "/xmp" : $"{ifd0}/{block}";

    private static string? Ifd0Path(Guid container)
    {
        if (container == Wic.ContainerFormatJpeg)
            return "/app1/ifd";
        if (container == Wic.ContainerFormatTiff)
            return "/ifd";
        return null;
    }

    // Best-effort by design: an absent block reads as a failure HRESULT and is skipped, which is the
    // normal case for most sources. Metadata must never fail an export.
    private static void CopyOne(
        IWICMetadataQueryReader reader,
        IWICMetadataQueryWriter writer,
        string sourcePath,
        string destinationPath
    )
    {
        var value = default(PropVariant);
        if (reader.GetMetadataByName(sourcePath, ref value) < 0)
        {
            return;
        }
        try
        {
            _ = writer.SetMetadataByName(destinationPath, in value);
        }
        finally
        {
            Wic.PropVariantClear(ref value); // releases the VT_UNKNOWN sub-block reader
        }
    }

    private static bool SameContainer(IWICBitmapFrameDecode source, Guid destination) =>
        SourceContainer(source) == destination;

    private static Guid? SourceContainerOrNull(IWICBitmapFrameDecode source)
    {
        nint readerPtr = 0;
        try
        {
            if (source.GetMetadataQueryReader(out readerPtr) < 0 || readerPtr == 0)
            {
                return null;
            }
            var reader = (IWICMetadataQueryReader)
                ComWrappers.GetOrCreateObjectForComInstance(
                    readerPtr,
                    CreateObjectFlags.UniqueInstance
                );
            try
            {
                return reader.GetContainerFormat(out var format) >= 0 ? format : null;
            }
            finally
            {
                ((ComObject)(object)reader).FinalRelease();
            }
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (readerPtr != 0)
            {
                Marshal.Release(readerPtr);
            }
        }
    }

    private static Guid SourceContainer(IWICBitmapFrameDecode source) =>
        SourceContainerOrNull(source) ?? Guid.Empty;

    private static void WithQueryReader(
        IWICBitmapFrameDecode frame,
        Action<IWICMetadataQueryReader> action
    )
    {
        nint readerPtr = 0;
        try
        {
            if (frame.GetMetadataQueryReader(out readerPtr) < 0 || readerPtr == 0)
            {
                return;
            }
            var reader = (IWICMetadataQueryReader)
                ComWrappers.GetOrCreateObjectForComInstance(
                    readerPtr,
                    CreateObjectFlags.UniqueInstance
                );
            try
            {
                action(reader);
            }
            finally
            {
                ((ComObject)(object)reader).FinalRelease();
            }
        }
        catch (COMException)
        {
            // best-effort: metadata never fails an export
        }
        catch (InvalidCastException) { }
        finally
        {
            if (readerPtr != 0)
            {
                Marshal.Release(readerPtr);
            }
        }
    }

    // Removes the named metadata blocks from an encode frame; absent blocks are skipped. With StripAll the
    // export writes no blocks (doc 10: GPS removal verified externally per AC).
    public static void StripAll(IWICMetadataQueryWriter writer, string[] paths)
    {
        foreach (string path in paths)
        {
            _ = writer.RemoveMetadataByName(path); // failure = block not present; nothing to strip
        }
    }

    internal static string[] BlockPaths(Guid container)
    {
        if (container == Wic.ContainerFormatJpeg)
        {
            return ["/app1", "/app13", "/xmp"]; // EXIF(+GPS inside APP1), IPTC, XMP
        }
        if (container == Wic.ContainerFormatTiff)
        {
            // Sub-blocks only: the top-level IFD also holds structural tags (strip offsets, dimensions)
            // owned by the encoder, so it is never copied wholesale.
            return ["/ifd/exif", "/ifd/gps", "/ifd/iptc", "/ifd/xmp"];
        }
        return [];
    }

    private static void WithQueryWriter(
        IWICBitmapFrameEncode frame,
        Action<IWICMetadataQueryWriter> action
    )
    {
        nint writerPtr = 0;
        try
        {
            if (frame.GetMetadataQueryWriter(out writerPtr) < 0 || writerPtr == 0)
            {
                return; // container has no metadata writer; policy is trivially satisfied
            }
            var writer = (IWICMetadataQueryWriter)
                ComWrappers.GetOrCreateObjectForComInstance(
                    writerPtr,
                    CreateObjectFlags.UniqueInstance
                );
            try
            {
                action(writer);
            }
            finally
            {
                ((ComObject)(object)writer).FinalRelease();
            }
        }
        finally
        {
            if (writerPtr != 0)
            {
                Marshal.Release(writerPtr);
            }
        }
    }

    // Reads an arbitrary EXIF ushort tag from a decoded frame; absent or unreadable => null. Lets a test
    // check that a metadata block survived an export WITHOUT relying on the orientation tag, which the
    // export deliberately rewrites.
    public static int? ReadUShortTag(IWICBitmapFrameDecode frame, ushort tag)
    {
        int? found = null;
        WithQueryReader(
            frame,
            reader =>
                found =
                    TryReadOrientation(reader, $"/app1/ifd/{{ushort={tag}}}")
                    ?? TryReadOrientation(reader, $"/ifd/{{ushort={tag}}}")
        );
        return found;
    }

    private static int? TryReadOrientation(IWICMetadataQueryReader reader, string path)
    {
        var value = default(PropVariant);
        int hr = reader.GetMetadataByName(path, ref value);
        try
        {
            if (hr >= 0 && value.Vt == Wic.VtUi2)
            {
                return value.AsU16;
            }
            return null;
        }
        finally
        {
            Wic.PropVariantClear(ref value);
        }
    }

    // These are the contiguous wincodec 48/64-bit formats; 32bpp (8bpc) formats are below 0x915 in this
    // base, so no 8-bit source false-matches here.
    private static readonly Guid[] DeepFormats =
    [
        new("6fddc324-4e03-4bfe-b185-3d77768dc915"), // 48bppRGB
        new("6fddc324-4e03-4bfe-b185-3d77768dc916"), // 64bppRGBA (WIC's native 16-bit RGBA PNG output)
        new("6fddc324-4e03-4bfe-b185-3d77768dc917"), // 64bppBGRA
        new("6fddc324-4e03-4bfe-b185-3d77768dc918"), // 64bppPRGBA
    ];
}
