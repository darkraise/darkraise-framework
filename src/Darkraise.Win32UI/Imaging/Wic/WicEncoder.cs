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
        MetadataBlocks storedBlocks = default
    ) =>
        Encode(
            pixels,
            size,
            TileFormat.Bgra8,
            Wic.ContainerFormatJpeg,
            // Carried blocks hold the SOURCE's orientation; the surface is upright, so stamp 1 over it.
            // Without carried blocks no orientation tag exists at all, which already means upright.
            storedBlocks.IsEmpty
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
            default,
            storedBlocks
        );

    public byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        TiffCompression compression,
        MetadataBlocks storedBlocks = default
    ) =>
        Encode(
            pixels,
            size,
            fmt,
            Wic.ContainerFormatTiff,
            storedBlocks.IsEmpty ? 0 : 1, // see EncodeJpeg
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
            default,
            storedBlocks
        );

    // The codec path: pixels plus the caller's raw blocks. The EXIF block arrives starting at its byte-order mark and
    // gets a JPEG's App1 "Exif\0\0" framing back here; the orientation tag is written after the blocks when the caller asks
    // for it or the orientation is not 1, so it always replaces what the block carried. A caller that writes the EXIF
    // itself afterwards passes stampOrientation without a block.
    internal byte[] EncodeWithBlocks(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat fmt,
        Guid container,
        int orientation,
        float? jpegQuality,
        ChromaSubsampling? jpegSubsampling,
        TiffCompression? tiffCompression,
        bool stampOrientation,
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
            stampOrientation || orientation != 1 ? orientation : 0,
            props,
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
    ) => Encode(pixels, size, fmt, container, exifOrientation, default);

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
        IWICBitmapEncoder? encoder = null;
        IWICBitmapFrameEncode? frame = null;
        nint optionsPtr = 0;
        try
        {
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
            if (!storedBlocks.IsEmpty)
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
    ) => Encode(pixels, size, fmt, container, 0, default, tags);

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

    private static unsafe byte[] ReadStreamBytes(nint streamPtr)
    {
        var stream = (IStream)ComWrappers.GetOrCreateObjectForComInstance(streamPtr, CreateObjectFlags.UniqueInstance);
        try
        {
            ulong size;
            ThrowIfFailed(stream.Seek(0, Wic.StreamSeekEnd, (nint)(&size)), "seek end");
            ThrowIfFailed(stream.Seek(0, Wic.StreamSeekSet, 0), "seek start");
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
                    uint read;
                    ThrowIfFailed(stream.Read((nint)(p + total), (uint)(length - total), (nint)(&read)), "read stream");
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
