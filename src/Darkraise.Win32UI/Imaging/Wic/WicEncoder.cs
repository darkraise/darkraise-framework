using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Win32UI.Imaging;

// Encodes a packed pixel buffer to a container format through WIC (doc 10 §WIC encode): CreateEncoder ->
// Initialize(stream) -> CreateNewFrame -> property-bag options -> Initialize(options) -> SetSize ->
// SetPixelFormat -> [orientation tag / metadata block copy] -> WritePixels -> Commit frame -> Commit encoder
// (the classic two-commit), then the committed bytes are read back from the growable in-memory stream.
// JPEG quality (ImageQuality, 1-100 mapped linearly to 0.01-1.0) and chroma subsampling, and TIFF
// compression (None/LZW/ZIP) are written through IPropertyBag2 before frame initialization. WIC HRESULT
// failures are translated to FileFormatException so a raw COMException never escapes the encode contract.
internal sealed class WicEncoder(WicFactory factory)
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    public byte[] EncodeJpeg(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        int quality,
        ChromaSubsampling subsampling,
        ReadOnlySpan<byte> metadataSource = default,
        MetadataPolicy policy = MetadataPolicy.StripAll,
        MetadataBlocks storedBlocks = default
    ) =>
        Encode(
            pixels,
            size,
            TileFormat.Bgra8,
            Wic.ContainerFormatJpeg,
            // Carried blocks hold the SOURCE's orientation; the surface is upright, so stamp 1 over it.
            // Without carried blocks no orientation tag exists at all, which already means upright.
            metadataSource.IsEmpty && storedBlocks.IsEmpty
                ? 0
                : 1,
            new EncoderProps(
                Math.Clamp(quality / 100f, 0.01f, 1.0f),
                subsampling switch
                {
                    ChromaSubsampling.Y444 => Wic.JpegSubsampling444,
                    ChromaSubsampling.Y422 => Wic.JpegSubsampling422,
                    _ => Wic.JpegSubsampling420,
                },
                null
            ),
            metadataSource,
            policy,
            default,
            storedBlocks
        );

    public byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        TiffCompression compression,
        ReadOnlySpan<byte> metadataSource = default,
        MetadataPolicy policy = MetadataPolicy.StripAll,
        MetadataBlocks storedBlocks = default
    ) =>
        Encode(
            pixels,
            size,
            fmt,
            Wic.ContainerFormatTiff,
            metadataSource.IsEmpty && storedBlocks.IsEmpty ? 0 : 1, // see EncodeJpeg
            new EncoderProps(
                null,
                null,
                compression switch
                {
                    TiffCompression.Lzw => Wic.TiffCompressionLzw,
                    TiffCompression.Zip => Wic.TiffCompressionZip,
                    _ => Wic.TiffCompressionNone,
                }
            ),
            metadataSource,
            policy,
            default,
            storedBlocks
        );

    // The codec path: pixels plus the caller's raw blocks. The EXIF block arrives starting at its byte-order mark and
    // gets a JPEG's App1 "Exif\0\0" framing back here; the orientation tag is written after the blocks whenever an
    // EXIF block is written or the orientation is not 1, so it always replaces what the block carried.
    internal byte[] EncodeWithBlocks(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        int orientation,
        float? jpegQuality,
        ChromaSubsampling? jpegSubsampling,
        TiffCompression? tiffCompression,
        byte[]? exif,
        byte[]? xmp,
        byte[]? iptc
    )
    {
        byte[]? framedExif = exif is not null && container == Wic.ContainerFormatJpeg ? [.. "Exif\0\0"u8, .. exif] : exif;
        var props = new EncoderProps(
            jpegQuality,
            jpegSubsampling switch
            {
                null => null,
                ChromaSubsampling.Y444 => Wic.JpegSubsampling444,
                ChromaSubsampling.Y422 => Wic.JpegSubsampling422,
                _ => Wic.JpegSubsampling420,
            },
            tiffCompression switch
            {
                null => null,
                TiffCompression.Lzw => Wic.TiffCompressionLzw,
                TiffCompression.Zip => Wic.TiffCompressionZip,
                _ => Wic.TiffCompressionNone,
            }
        );
        return Encode(
            pixels,
            size,
            fmt,
            container,
            exif is not null || orientation != 1 ? orientation : 0,
            props,
            default,
            MetadataPolicy.Preserve,
            default,
            new MetadataBlocks(framedExif, xmp),
            iptc
        );
    }

    // Stamps the EXIF orientation tag while encoding (doc 10 §Metadata: export rewrites orientation). Used to
    // build oriented fixtures for the decode-side bake; container must be JPEG or TIFF to carry the tag.
    internal byte[] EncodeWithOrientation(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        int exifOrientation
    ) => Encode(pixels, size, fmt, container, exifOrientation, default, default, default);

    // Re-encode carrying the metadata of an existing file (doc 10 §Metadata, FR-FILE-12): the source bytes
    // are decoded for their frame-0 metadata store only and its EXIF/GPS/IPTC/XMP blocks are copied opaquely
    // onto the new frame when the policy is Preserve; StripAll writes no blocks. The export pipeline's
    // dimension/orientation/DPI tag rewrite layers on top of this seam when ExportService lands.
    // Extracts a source's metadata blocks into a standalone carrier: a 1x1 image in the SOURCE's own
    // container whose only content is that metadata (~670 bytes for a JPEG, ~250 for a TIFF, measured).
    // The document holds this instead of the source path or the whole source file, so a later export is
    // immune to the original being moved, edited or deleted (owner decision, 2026-08-09). The container
    // must be one with a block grammar; callers check that first.
    internal byte[] ExtractMetadataCarrier(ReadOnlySpan<byte> source, Guid container)
    {
        Span<byte> onePixel = stackalloc byte[4];
        return Encode(onePixel, new SizeI(1, 1), TileFormat.Bgra8, container, 0, default, source, MetadataPolicy.Preserve);
    }

    internal byte[] ReencodeWithMetadata(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        ReadOnlySpan<byte> metadataSource,
        MetadataPolicy policy
    ) => Encode(pixels, size, fmt, container, 0, default, metadataSource, policy);

    private readonly record struct EncoderProps(float? ImageQuality, byte? JpegSubsampling, byte? TiffCompression)
    {
        public bool Any => ImageQuality is not null || JpegSubsampling is not null || TiffCompression is not null;
    }

    private byte[] Encode(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        int exifOrientation,
        EncoderProps props,
        ReadOnlySpan<byte> metadataSource,
        MetadataPolicy policy,
        ReadOnlySpan<(ushort Tag, ushort Value)> extraExifTags = default,
        MetadataBlocks storedBlocks = default,
        byte[]? storedIptc = null
    )
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new FileFormatException($"Invalid encode dimensions {size.Width}x{size.Height}.");
        }
        long needed = (long)size.Width * size.Height * fmt.BytesPerPixel;
        if (pixels.Length < needed)
        {
            throw new FileFormatException($"Pixel buffer too small for {size.Width}x{size.Height}: {pixels.Length} < {needed}.");
        }

        var (buffer, pixelFormat, stride) = PrepareBuffer(pixels, size, fmt, container);

        nint streamPtr = Core.NativeMethods.SHCreateMemStream(0, 0);
        if (streamPtr == 0)
        {
            throw new FileFormatException("Failed to allocate an encode stream.");
        }
        nint metaStreamPtr = 0;
        IWICBitmapDecoder? metaDecoder = null;
        IWICBitmapFrameDecode? metaFrame = null;
        IWICBitmapEncoder? encoder = null;
        IWICBitmapFrameEncode? frame = null;
        nint optionsPtr = 0;
        try
        {
            if (!metadataSource.IsEmpty)
            {
                metaStreamPtr = CreateSourceStream(metadataSource);
                ThrowIfFailed(
                    factory.Factory.CreateDecoderFromStream(
                        metaStreamPtr,
                        0,
                        Wic.WicDecodeMetadataCacheOnDemand,
                        out metaDecoder
                    ),
                    "open metadata source"
                );
                ThrowIfFailed(metaDecoder.GetFrame(0, out metaFrame), "get metadata frame");
            }

            ThrowIfFailed(factory.Factory.CreateEncoder(container, 0, out encoder), "create encoder");
            ThrowIfFailed(encoder.Initialize(streamPtr, Wic.WicBitmapEncoderNoCache), "initialize encoder");
            ThrowIfFailed(encoder.CreateNewFrame(out frame, out optionsPtr), "create frame");
            if (props.Any && optionsPtr != 0)
            {
                WriteProperties(optionsPtr, props);
            }
            ThrowIfFailed(frame.Initialize(optionsPtr), "initialize frame");
            ThrowIfFailed(frame.SetSize((uint)size.Width, (uint)size.Height), "set size");

            var pf = pixelFormat;
            ThrowIfFailed(frame.SetPixelFormat(ref pf), "set pixel format");

            // ⚠ ORDER IS LOAD-BEARING: the blocks go on FIRST and the explicit orientation tag second.
            // A carried EXIF block contains the SOURCE's orientation, and the engine's pixels are
            // already baked upright, so a tag written before the copy is overwritten by the stale one
            // and the exported photo is rotated a second time by every viewer. Doc 10 says the export
            // pipeline's orientation rewrite layers ON TOP of this seam; this is that layering.
            if (metaFrame is not null)
            {
                WicMetadata.CopyBlocks(metaFrame, frame, container, policy);
            }
            // Stored blocks are the path a document takes once it has been through a .dfp round trip:
            // the source file is long gone and there is no frame to copy from, only bytes.
            if (policy == MetadataPolicy.Preserve && !storedBlocks.IsEmpty)
            {
                WicMetadataBlocks.Write(factory, frame, storedBlocks, container);
            }
            if (storedIptc is not null)
            {
                WicMetadataBlocks.WriteIptc(factory, frame, storedIptc, container);
            }
            if (exifOrientation != 0)
            {
                WriteOrientationTag(frame, container, (ushort)exifOrientation);
            }
            foreach (var (tag, value) in extraExifTags)
            {
                WriteUShortTag(frame, container, tag, value);
            }

            WriteAllPixels(frame, size.Height, stride, buffer);

            ThrowIfFailed(frame.Commit(), "commit frame");
            ThrowIfFailed(encoder.Commit(), "commit encoder");

            return ReadStreamBytes(streamPtr);
        }
        catch (COMException ex)
        {
            throw new FileFormatException($"WIC encode failed (HRESULT 0x{ex.HResult:X8}).", ex);
        }
        finally
        {
            if (optionsPtr != 0)
            {
                Marshal.Release(optionsPtr);
            }
            if (frame is not null)
            {
                Release(frame);
            }
            if (encoder is not null)
            {
                Release(encoder);
            }
            if (metaFrame is not null)
            {
                Release(metaFrame);
            }
            if (metaDecoder is not null)
            {
                Release(metaDecoder);
            }
            if (metaStreamPtr != 0)
            {
                Marshal.Release(metaStreamPtr);
            }
            Marshal.Release(streamPtr);
        }
    }

    // Produces the WIC-order byte buffer, WIC pixel-format GUID, and row stride for the target container.
    // JPEG has no alpha channel and its WIC frame rejects 32bppBGRA, so BGRA8 drops its alpha into 24bppBGR;
    // 16-bit sources swizzle B<->R into 64bppRGBA (the format WIC's default converter round-trips); other
    // 8-bit output writes 32bppBGRA straight.
    private static (byte[] Buffer, Guid PixelFormat, int Stride) PrepareBuffer(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container
    )
    {
        int w = size.Width;
        int h = size.Height;

        if (container == Wic.ContainerFormatJpeg)
        {
            int stride = w * 3;
            var buffer = new byte[h * stride];
            int di = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int si = (y * w + x) * 4;
                    buffer[di + 0] = pixels[si + 0]; // B
                    buffer[di + 1] = pixels[si + 1]; // G
                    buffer[di + 2] = pixels[si + 2]; // R
                    di += 3;
                }
            }
            return (buffer, Wic.PixelFormat24bppBGR, stride);
        }

        if (fmt == TileFormat.Bgra16)
        {
            int stride = w * 8;
            var buffer = new byte[h * stride];
            pixels[..(h * stride)].CopyTo(buffer);
            WicMetadata.SwapRedBlue16(buffer);
            return (buffer, Wic.PixelFormat64bppRGBA, stride);
        }

        {
            int stride = w * 4;
            var buffer = new byte[h * stride];
            pixels[..(h * stride)].CopyTo(buffer);
            return (buffer, Wic.PixelFormat32bppBGRA, stride);
        }
    }

    private static void WriteProperties(nint optionsPtr, in EncoderProps props)
    {
        var bag = (IPropertyBag2)ComWrappers.GetOrCreateObjectForComInstance(optionsPtr, CreateObjectFlags.UniqueInstance);
        try
        {
            if (props.ImageQuality is { } quality)
            {
                WriteProperty(bag, "ImageQuality", Wic.VtR4, BitConverter.SingleToUInt32Bits(quality));
            }
            if (props.JpegSubsampling is { } subsampling)
            {
                WriteProperty(bag, "JpegYCrCbSubsampling", Wic.VtUi1, subsampling);
            }
            if (props.TiffCompression is { } compression)
            {
                WriteProperty(bag, "TiffCompressionMethod", Wic.VtUi1, compression);
            }
        }
        finally
        {
            Release(bag);
        }
    }

    private static unsafe void WriteProperty(IPropertyBag2 bag, string name, ushort vt, ulong value)
    {
        nint namePtr = Marshal.StringToCoTaskMemUni(name);
        try
        {
            var propBag = new PropBag2
            {
                DwType = Wic.PropBag2TypeData,
                Vt = vt,
                Name = namePtr,
            };
            var variant = new PropVariant { Vt = vt, ValueLow = value };
            ThrowIfFailed(bag.Write(1, (nint)(&propBag), (nint)(&variant)), $"set {name}");
        }
        finally
        {
            Marshal.FreeCoTaskMem(namePtr);
        }
    }

    // Stamps arbitrary EXIF ushort tags while encoding. Used to build fixtures that carry something
    // OTHER than orientation, which the export deliberately normalises — a test that used orientation
    // as its "the blocks were carried" marker would be measuring the very thing being rewritten.
    internal byte[] EncodeWithExifTags(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        ReadOnlySpan<(ushort Tag, ushort Value)> tags
    ) => Encode(pixels, size, fmt, container, 0, default, default, default, tags);

    private static void WriteOrientationTag(IWICBitmapFrameEncode frame, Guid container, ushort orientation) =>
        WriteUShortTag(frame, container, 274, orientation);

    private static void WriteUShortTag(IWICBitmapFrameEncode frame, Guid container, ushort tag, ushort orientation)
    {
        string? path =
            container == Wic.ContainerFormatJpeg ? $"/app1/ifd/{{ushort={tag}}}"
            : container == Wic.ContainerFormatTiff ? $"/ifd/{{ushort={tag}}}"
            : null;
        if (path is null)
        {
            return; // PNG/BMP/GIF do not carry an EXIF orientation tag
        }

        nint writerPtr = 0;
        try
        {
            ThrowIfFailed(frame.GetMetadataQueryWriter(out writerPtr), "get query writer");
            var writer = (IWICMetadataQueryWriter)
                ComWrappers.GetOrCreateObjectForComInstance(writerPtr, CreateObjectFlags.UniqueInstance);
            try
            {
                ThrowIfFailed(WicMetadata.WriteOrientation(writer, orientation, path), "write orientation");
            }
            finally
            {
                Release(writer);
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

    private static unsafe void WriteAllPixels(IWICBitmapFrameEncode frame, int height, int stride, byte[] buffer)
    {
        fixed (byte* p = buffer)
        {
            ThrowIfFailed(frame.WritePixels((uint)height, (uint)stride, (uint)(height * stride), (nint)p), "write pixels");
        }
    }

    private static nint CreateSourceStream(ReadOnlySpan<byte> bytes)
    {
        nint stream;
        unsafe
        {
            fixed (byte* p = bytes)
            {
                stream = Core.NativeMethods.SHCreateMemStream((nint)p, (uint)bytes.Length);
            }
        }
        if (stream == 0)
        {
            throw new FileFormatException("Failed to allocate a metadata-source stream.");
        }
        return stream;
    }

    private static unsafe byte[] ReadStreamBytes(nint streamPtr)
    {
        var stream = (IStream)ComWrappers.GetOrCreateObjectForComInstance(streamPtr, CreateObjectFlags.UniqueInstance);
        try
        {
            ThrowIfFailed(stream.Seek(0, Wic.StreamSeekEnd, out ulong size), "seek end");
            ThrowIfFailed(stream.Seek(0, Wic.StreamSeekSet, out _), "seek start");
            var result = new byte[size];
            if (size == 0)
            {
                return result;
            }
            int total = 0;
            int length = (int)size;
            fixed (byte* p = result)
            {
                while (total < length)
                {
                    ThrowIfFailed(stream.Read((nint)(p + total), (uint)(length - total), out uint read), "read stream");
                    if (read == 0)
                    {
                        break;
                    }
                    total += (int)read;
                }
            }
            if (total != length)
            {
                throw new FileFormatException($"Short read from encode stream: {total} of {length} bytes.");
            }
            return result;
        }
        finally
        {
            Release(stream);
        }
    }

    private static void ThrowIfFailed(int hr, string what)
    {
        if (hr < 0)
        {
            throw new FileFormatException($"WIC {what} failed (HRESULT 0x{hr:X8}).");
        }
    }

    private static void Release(object comObject) => ((ComObject)comObject).FinalRelease();
}
