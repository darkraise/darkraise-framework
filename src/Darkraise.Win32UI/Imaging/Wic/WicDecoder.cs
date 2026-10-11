using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Win32UI.Imaging;

// Decodes JPEG/PNG/TIFF/BMP/GIF through WIC (doc 10 §WIC codec layer): decoder -> frame 0 ->
// IWICFormatConverter to canonical 32bpp BGRA (or 64bpp RGBA for >8bpc sources) -> 256-row band
// CopyPixels into a pooled buffer -> IRasterSink in source order. The sink checks DocumentLimits in Begin
// (NFR-10) before any pixel allocation and bakes the EXIF orientation it is handed (values 2-8), so
// DecodedImage.ExifOrientation reports the original tag that was baked (bake-and-report, doc 10 §Metadata).
// The returned TileDeltaSet carries the sink's fresh tile references; the caller owns it and must never
// discard it. WIC HRESULT failures on corrupt input are translated to MalformedFileException so a raw
// COMException never escapes the decode contract.
internal sealed class WicDecoder(WicFactory factory)
{
    // Opens frame 0 for metadata inspection only — no pixel decode, no tile allocation. Exists so a
    // caller can ask what a file's EXIF says without paying for its image.
    internal T ReadFrameMetadata<T>(ReadOnlySpan<byte> bytes, Func<IWICBitmapFrameDecode, T> read)
    {
        nint streamPtr = CreateStream(bytes);
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        try
        {
            ThrowIfFailed(
                factory.Factory.CreateDecoderFromStream(streamPtr, 0, Wic.WicDecodeMetadataCacheOnDemand, out decoder),
                "create decoder"
            );
            ThrowIfFailed(decoder.GetFrame(0, out frame), "get frame");
            return read(frame);
        }
        finally
        {
            if (frame is not null)
                ((ComObject)(object)frame).FinalRelease();
            if (decoder is not null)
                ((ComObject)(object)decoder).FinalRelease();
            if (streamPtr != 0)
                Marshal.Release(streamPtr);
        }
    }

    internal DecodedImage Decode(ReadOnlySpan<byte> bytes, TileStore store, out int frameCount, out TileDeltaSet delta)
    {
        using var sink = new TileRasterSink(store);
        frameCount = DecodeToSink(bytes, sink, CancellationToken.None, out byte[]? icc);
        var image = sink.Complete(out delta);
        return image with { IccProfile = icc };
    }

    // Frame 0 into the sink in source order: the sink checks DocumentLimits in Begin, before any band is
    // rented, and bakes the EXIF orientation it is handed. Returns the container's frame count (FR-FILE-14).
    internal int DecodeToSink(ReadOnlySpan<byte> bytes, IRasterSink sink, CancellationToken ct, out byte[]? iccProfile)
    {
        nint streamPtr = CreateStream(bytes);
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        IWICFormatConverter? converter = null;
        try
        {
            ThrowIfFailed(
                factory.Factory.CreateDecoderFromStream(streamPtr, 0, Wic.WicDecodeMetadataCacheOnDemand, out decoder),
                "create decoder"
            );
            ThrowIfFailed(decoder.GetFrameCount(out uint frames), "get frame count");
            ThrowIfFailed(decoder.GetFrame(0, out frame), "get frame");
            ThrowIfFailed(frame.GetSize(out uint width, out uint height), "get size");
            if (width > int.MaxValue || height > int.MaxValue)
            {
                throw new MalformedFileException($"Declared dimensions {width}x{height} out of range.");
            }

            int orientation = WicMetadata.ReadOrientation(frame);
            iccProfile = WicColorProfile.TryRead(frame, factory);

            ThrowIfFailed(frame.GetPixelFormat(out Guid sourceFormat), "get pixel format");
            bool deep = WicMetadata.IsDeep(sourceFormat);
            TileFormat fmt = deep ? TileFormat.Bgra16 : TileFormat.Bgra8;
            Guid dstFormat = deep ? Wic.PixelFormat64bppRGBA : Wic.PixelFormat32bppBGRA;

            ThrowIfFailed(factory.Factory.CreateFormatConverter(out converter), "create converter");
            ThrowIfFailed(converter.Initialize(frame, dstFormat, 0, 0, 0.0, 0), "initialize converter");

            sink.Begin(new SizeI((int)width, (int)height), fmt, orientation);
            WriteBands((int)width, (int)height, fmt, deep, converter, sink, ct);
            return (int)frames;
        }
        catch (COMException ex)
        {
            throw new MalformedFileException($"WIC decode failed (HRESULT 0x{ex.HResult:X8}).", ex);
        }
        finally
        {
            if (converter is not null)
            {
                Release(converter);
            }
            if (frame is not null)
            {
                Release(frame);
            }
            if (decoder is not null)
            {
                Release(decoder);
            }
            Marshal.Release(streamPtr); // held alive for the whole decode; decoder kept its own reference
        }
    }

    private static void WriteBands(
        int width,
        int height,
        TileFormat fmt,
        bool deep,
        IWICFormatConverter converter,
        IRasterSink sink,
        CancellationToken ct
    )
    {
        int stride = width * fmt.BytesPerPixel;
        const int bandRows = TileFormat.TileSize; // 256; bands align with tile rows
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                ct.ThrowIfCancellationRequested();
                int rows = Math.Min(bandRows, height - y);
                int bandBytes = rows * stride;
                CopyBand(converter, y, width, rows, stride, band, bandBytes);
                if (deep)
                {
                    WicMetadata.SwapRedBlue16(band.AsSpan(0, bandBytes));
                }
                sink.WriteRows(y, rows, band.AsSpan(0, bandBytes), stride);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    private static unsafe void CopyBand(
        IWICFormatConverter converter,
        int y,
        int width,
        int rows,
        int stride,
        byte[] band,
        int bandBytes
    )
    {
        var rect = new WicRect
        {
            X = 0,
            Y = y,
            Width = width,
            Height = rows,
        };
        fixed (byte* pBand = band)
        {
            ThrowIfFailed(converter.CopyPixels((nint)(&rect), (uint)stride, (uint)bandBytes, (nint)pBand), "copy pixels");
        }
    }

    private static nint CreateStream(ReadOnlySpan<byte> bytes)
    {
        nint stream;
        unsafe
        {
            fixed (byte* p = bytes)
            {
                stream = Wic.SHCreateMemStream((nint)p, (uint)bytes.Length);
            }
        }
        if (stream == 0)
        {
            throw new MalformedFileException("Failed to allocate a decode stream.");
        }
        return stream;
    }

    private static void ThrowIfFailed(int hr, string what)
    {
        if (hr < 0)
        {
            throw new MalformedFileException($"WIC {what} failed (HRESULT 0x{hr:X8}).");
        }
    }

    private static void Release(object comObject) => ((ComObject)comObject).FinalRelease();
}
