using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Wic;

public readonly record struct DecodedImage(
    TileSurface Surface,
    TileFormat Format,
    int ExifOrientation,
    byte[]? IccProfile = null
);

// Decodes JPEG/PNG/TIFF/BMP/GIF through WIC into a document tile surface (doc 10 §WIC codec layer):
// decoder -> frame 0 -> declared-size check against DocumentLimits BEFORE any pixel allocation (NFR-10)
// -> IWICFormatConverter to canonical 32bpp BGRA (or 64bpp RGBA for >8bpc sources) -> 256-row band
// CopyPixels into a pooled buffer -> SurfaceIngest through one image-wide SurfaceWriter. EXIF orientation
// (values 2-8) is baked into pixels during that ingest, so the returned surface is always orientation 1 and
// its dimensions are swapped for the transposed values (5-8); DecodedImage.ExifOrientation reports the
// original tag that was baked (bake-and-report, doc 10 §Metadata). The returned TileDeltaSet carries the
// writer's fresh tile references; the caller (Task 6 OpenAsync) owns it and must never discard it. WIC
// HRESULT failures on corrupt input are translated to MalformedFileException so a raw COMException never
// escapes the decode contract.
public sealed class WicDecoder(WicFactory factory)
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
                factory.Factory.CreateDecoderFromStream(
                    streamPtr,
                    0,
                    Wic.WicDecodeMetadataCacheOnDemand,
                    out decoder
                ),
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

    internal DecodedImage Decode(
        ReadOnlySpan<byte> bytes,
        TileStore store,
        out int frameCount,
        out TileDeltaSet delta
    )
    {
        nint streamPtr = CreateStream(bytes);
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        IWICFormatConverter? converter = null;
        try
        {
            ThrowIfFailed(
                factory.Factory.CreateDecoderFromStream(
                    streamPtr,
                    0,
                    Wic.WicDecodeMetadataCacheOnDemand,
                    out decoder
                ),
                "create decoder"
            );

            ThrowIfFailed(decoder.GetFrameCount(out uint frames), "get frame count");
            frameCount = (int)frames; // FR-FILE-14: count surfaced; only frame 0 is decoded

            ThrowIfFailed(decoder.GetFrame(0, out frame), "get frame");

            ThrowIfFailed(frame.GetSize(out uint width, out uint height), "get size");
            if (width > int.MaxValue || height > int.MaxValue)
            {
                throw new MalformedFileException(
                    $"Declared dimensions {width}x{height} out of range."
                );
            }
            DocumentLimits.CheckDimensions((int)width, (int)height); // NFR-10: before any allocation

            int orientation = WicMetadata.ReadOrientation(frame);
            byte[]? icc = WicColorProfile.TryRead(frame, factory);
            var (transpose, flipX, flipY) = WicMetadata.OrientationTransform(orientation);

            ThrowIfFailed(frame.GetPixelFormat(out Guid sourceFormat), "get pixel format");
            bool deep = WicMetadata.IsDeep(sourceFormat);
            TileFormat fmt = deep ? TileFormat.Bgra16 : TileFormat.Bgra8;
            Guid dstFormat = deep ? Wic.PixelFormat64bppRGBA : Wic.PixelFormat32bppBGRA;

            ThrowIfFailed(factory.Factory.CreateFormatConverter(out converter), "create converter");
            ThrowIfFailed(
                converter.Initialize(frame, dstFormat, 0, 0, 0.0, 0),
                "initialize converter"
            );

            var surface = Ingest(
                (int)width,
                (int)height,
                fmt,
                deep,
                converter,
                store,
                transpose,
                flipX,
                flipY,
                out delta
            );
            return new DecodedImage(surface, fmt, orientation, icc);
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

    private static TileSurface Ingest(
        int width,
        int height,
        TileFormat fmt,
        bool deep,
        IWICFormatConverter converter,
        TileStore store,
        bool transpose,
        bool flipX,
        bool flipY,
        out TileDeltaSet delta
    )
    {
        bool oriented = transpose || flipX || flipY;
        var destSize = transpose ? new SizeI(height, width) : new SizeI(width, height);
        var surface = TileSurface.CreateUniform(destSize, fmt, 0ul, store);
        var writer = new SurfaceWriter(surface, store);
        int stride = width * fmt.BytesPerPixel; // source stride; the band is decoded in source order
        const int bandRows = TileFormat.TileSize; // 256; bands align with tile rows
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                int rows = Math.Min(bandRows, height - y);
                int bandBytes = rows * stride;
                CopyBand(converter, y, width, rows, stride, band, bandBytes);
                if (deep)
                {
                    WicMetadata.SwapRedBlue16(band.AsSpan(0, bandBytes));
                }
                if (oriented)
                {
                    SurfaceIngest.WriteBandOriented(
                        writer,
                        band.AsSpan(0, bandBytes),
                        y,
                        rows,
                        stride,
                        fmt,
                        destSize,
                        transpose,
                        flipX,
                        flipY
                    );
                }
                else
                {
                    SurfaceIngest.WriteBands(
                        writer,
                        band.AsSpan(0, bandBytes),
                        y,
                        rows,
                        stride,
                        fmt
                    );
                }
            }
            return writer.Complete(out delta);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(band);
            writer.Dispose(); // no-op after Complete; releases un-published clones on an ingest failure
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
            ThrowIfFailed(
                converter.CopyPixels((nint)(&rect), (uint)stride, (uint)bandBytes, (nint)pBand),
                "copy pixels"
            );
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
