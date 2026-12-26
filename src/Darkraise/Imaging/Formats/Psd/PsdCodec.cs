using System.Buffers;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// Decodes a PSD's merged composite into a document tile surface (FR-FILE-06, doc 10 §PSD import),
/// the way every decoder ingests: uniform surface, one image-wide <see cref="SurfaceWriter"/>,
/// 256-row bands. Per-layer rasters are a separate pass. The returned delta carries the writer's fresh
/// tile references and the caller owns it — see OpenAsync's handoff.
/// </summary>
internal static class PsdCodec
{
    private const int RawCompression = 0;
    private const int RleCompression = 1;
    private const int HeaderBytes = 26;

    internal static DecodedImage DecodeToSurface(
        byte[] data,
        TileStore store,
        out TileDeltaSet delta,
        CancellationToken ct,
        FormatReadLimits? limits = null
    )
    {
        limits ??= FormatReadLimits.Default;
        // ReadStructure owns the signature, the PSB refusal and DocumentLimits.CheckDimensions, so
        // every declared size is validated before anything is allocated from it (NFR-10).
        var structure = PsdReader.ReadStructure(data, limits, ct);
        if (structure.ColorMode != PsdColorMode.Rgb)
        {
            throw new UnsupportedFormatException(
                $"PSD colour mode {structure.ColorMode} is not supported; only Rgb composites decode today."
            );
        }
        if (structure.Depth is not (8 or 16))
        {
            throw new UnsupportedFormatException($"PSD bit depth {structure.Depth} is not supported; 8 and 16 are.");
        }
        // A fifth plane is a spot or user channel whose ink no corpus file exercises, so it is refused
        // rather than mapped by code nothing measures. The FOURTH plane's meaning is not a guess: the
        // file states it, and FirstAlphaIsTransparency carries the answer.
        if (structure.Channels is < 3 or > 4)
        {
            throw new UnsupportedFormatException(
                $"A {structure.Channels}-channel Rgb PSD composite is not supported; 3 or 4 are."
            );
        }

        var reader = new SafeBinaryReader(data);
        reader.Skip(HeaderBytes);
        reader.Skip((int)reader.ReadU32BE()); // colour mode data
        reader.Skip((int)reader.ReadU32BE()); // image resources
        reader.Skip((int)reader.ReadU32BE()); // layer and mask information
        ushort compression = reader.ReadU16BE();

        int width = structure.Size.Width;
        int height = structure.Size.Height;
        int channels = structure.Channels;
        // The stored plane count and the ingested one differ when a document saves a user alpha channel
        // but no transparency: the extra plane is then a saved channel, and mapping it into the alpha
        // slot would render an opaque document as a mostly transparent void.
        int planes = structure.Channels == 4 && structure.FirstAlphaIsTransparency ? 4 : 3;
        int sampleBytes = structure.Depth / 8;
        int planeRowBytes = width * sampleBytes;

        int[]? scanlineStarts = null;
        int rawStart = 0;
        switch (compression)
        {
            case RleCompression:
                scanlineStarts = ReadScanlineTable(ref reader, data.Length, channels * height);
                break;
            case RawCompression:
                rawStart = reader.Position;
                if ((long)channels * height * planeRowBytes > data.Length - rawStart)
                {
                    throw new MalformedFileException("PSD composite is shorter than its declared uncompressed size.");
                }
                break;
            default:
                throw new UnsupportedFormatException($"PSD compression method {compression} is not supported; 0 and 1 are.");
        }

        var fmt = structure.Depth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8;
        var surface = TileSurface.CreateUniform(structure.Size, fmt, 0ul, store);
        int stride = width * fmt.BytesPerPixel;
        long decoded = 0;
        limits.Charge(ref decoded, (long)stride * height);
        var writer = new SurfaceWriter(surface, store);
        const int bandRows = TileFormat.TileSize; // 256; bands align with tile rows
        byte[] band = ArrayPool<byte>.Shared.Rent(stride * bandRows);
        byte[] scratch = ArrayPool<byte>.Shared.Rent(planeRowBytes);
        try
        {
            for (int y = 0; y < height; y += bandRows)
            {
                int rows = Math.Min(bandRows, height - y);
                FillBand(
                    data,
                    band.AsSpan(0, rows * stride),
                    scratch.AsSpan(0, planeRowBytes),
                    compression,
                    scanlineStarts,
                    rawStart,
                    planes,
                    height,
                    y,
                    rows,
                    width,
                    sampleBytes,
                    planeRowBytes,
                    ct
                );
                SurfaceIngest.WriteBands(writer, band.AsSpan(0, rows * stride), y, rows, stride, fmt);
            }
            return new DecodedImage(writer.Complete(out delta), fmt, ExifOrientation: 1);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
            ArrayPool<byte>.Shared.Return(band);
            writer.Dispose(); // no-op after Complete; releases un-published clones on an ingest failure
        }
    }

    /// <summary>
    /// The merged composite as straight 8-bit BGRA rows, for a viewer or a thumbnail that needs no layers. Takes the
    /// same checks as <see cref="DecodeToSurface"/>; 16-bit samples keep their high byte.
    /// </summary>
    internal static byte[] DecodeCompositeBgra8(
        byte[] data,
        out int width,
        out int height,
        CancellationToken ct,
        FormatReadLimits? limits = null
    )
    {
        limits ??= FormatReadLimits.Default;
        var structure = PsdReader.ReadStructure(data, limits, ct);
        if (structure.ColorMode != PsdColorMode.Rgb)
        {
            throw new UnsupportedFormatException(
                $"PSD colour mode {structure.ColorMode} is not supported; only Rgb composites decode today."
            );
        }
        if (structure.Depth is not (8 or 16))
        {
            throw new UnsupportedFormatException($"PSD bit depth {structure.Depth} is not supported; 8 and 16 are.");
        }
        if (structure.Channels is < 3 or > 4)
        {
            throw new UnsupportedFormatException(
                $"A {structure.Channels}-channel Rgb PSD composite is not supported; 3 or 4 are."
            );
        }

        var reader = new SafeBinaryReader(data);
        reader.Skip(HeaderBytes);
        reader.Skip((int)reader.ReadU32BE());
        reader.Skip((int)reader.ReadU32BE());
        reader.Skip((int)reader.ReadU32BE());
        ushort compression = reader.ReadU16BE();
        width = structure.Size.Width;
        height = structure.Size.Height;
        int channels = structure.Channels;
        int planes = structure.Channels == 4 && structure.FirstAlphaIsTransparency ? 4 : 3;
        int sampleBytes = structure.Depth / 8;
        int planeRowBytes = width * sampleBytes;
        int[]? scanlineStarts = null;
        int rawStart = 0;
        switch (compression)
        {
            case RleCompression:
                scanlineStarts = ReadScanlineTable(ref reader, data.Length, channels * height);
                break;
            case RawCompression:
                rawStart = reader.Position;
                if ((long)channels * height * planeRowBytes > data.Length - rawStart)
                {
                    throw new MalformedFileException("PSD composite is shorter than its declared uncompressed size.");
                }
                break;
            default:
                throw new UnsupportedFormatException($"PSD compression method {compression} is not supported; 0 and 1 are.");
        }

        int stride = width * 4 * sampleBytes;
        long decoded = 0;
        limits.Charge(ref decoded, (long)stride * height);
        byte[] row = new byte[stride];
        byte[] scratch = new byte[planeRowBytes];
        byte[] result = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            Array.Clear(row);
            FillBand(
                data,
                row,
                scratch,
                compression,
                scanlineStarts,
                rawStart,
                planes,
                height,
                y,
                1,
                width,
                sampleBytes,
                planeRowBytes,
                ct
            );
            for (int x = 0; x < width * 4; x++)
            {
                result[(y * width * 4) + x] = sampleBytes == 1 ? row[x] : row[(x * 2) + 1];
            }
        }

        return result;
    }

    // An RLE composite is preceded by one two-byte compressed length per scanline per channel. Turning
    // them into absolute offsets up front is what lets a band read row y of every channel without
    // walking the rows before it, and it is where a length that overruns the file is caught.
    private static int[] ReadScanlineTable(ref SafeBinaryReader reader, int fileLength, int scanlines)
    {
        var counts = new int[scanlines];
        for (int i = 0; i < scanlines; i++)
        {
            counts[i] = reader.ReadU16BE();
        }

        var starts = new int[scanlines + 1];
        long cursor = reader.Position;
        for (int i = 0; i < scanlines; i++)
        {
            starts[i] = (int)cursor;
            cursor += counts[i];
            if (cursor > fileLength)
            {
                throw new MalformedFileException($"PSD scanline {i} runs {cursor - fileLength} bytes past the end of the file.");
            }
        }
        starts[scanlines] = (int)cursor;
        return starts;
    }

    // PSD is planar: the whole red plane, then the whole green plane, then blue, then alpha. Reading it
    // as interleaved RGBA yields a plausible-looking wrong image, so each plane is gathered separately
    // and scattered into its own BGRA slot.
    private static void FillBand(
        byte[] data,
        Span<byte> band,
        Span<byte> scratch,
        int compression,
        int[]? scanlineStarts,
        int rawStart,
        int planes,
        int height,
        int bandY,
        int rows,
        int width,
        int sampleBytes,
        int planeRowBytes,
        CancellationToken ct
    )
    {
        int bpp = 4 * sampleBytes;
        int stride = width * bpp;
        for (int channel = 0; channel < planes; channel++)
        {
            int slot = SlotForChannel(channel);
            for (int row = 0; row < rows; row++)
            {
                ct.ThrowIfCancellationRequested();
                var source = ChannelRow(
                    data,
                    compression,
                    scanlineStarts,
                    rawStart,
                    channel,
                    height,
                    bandY + row,
                    planeRowBytes,
                    scratch
                );
                var destination = band.Slice(row * stride, stride);
                if (sampleBytes == 1)
                {
                    for (int x = 0; x < width; x++)
                    {
                        destination[(x * bpp) + slot] = source[x];
                    }
                }
                else
                {
                    // Samples are big-endian in the file and little-endian in a tile.
                    for (int x = 0; x < width; x++)
                    {
                        int at = (x * bpp) + (slot * 2);
                        destination[at] = source[(x * 2) + 1];
                        destination[at + 1] = source[x * 2];
                    }
                }
            }
        }

        if (planes < 4)
        {
            FillOpaque(band, width, rows, stride, bpp, sampleBytes);
        }
    }

    // A composite with no transparency plane is fully opaque; the surface's uniform fill is transparent,
    // so the alpha slot has to be written rather than left alone.
    private static void FillOpaque(Span<byte> band, int width, int rows, int stride, int bpp, int sampleBytes)
    {
        for (int row = 0; row < rows; row++)
        {
            var destination = band.Slice(row * stride, stride);
            for (int x = 0; x < width; x++)
            {
                destination.Slice((x * bpp) + (3 * sampleBytes), sampleBytes).Fill(byte.MaxValue);
            }
        }
    }

    private static ReadOnlySpan<byte> ChannelRow(
        byte[] data,
        int compression,
        int[]? scanlineStarts,
        int rawStart,
        int channel,
        int height,
        int y,
        int planeRowBytes,
        Span<byte> scratch
    )
    {
        if (compression == RawCompression)
        {
            return data.AsSpan(rawStart + (((channel * height) + y) * planeRowBytes), planeRowBytes);
        }

        int scanline = (channel * height) + y;
        PsdRle.DecodeScanline(
            data.AsSpan(scanlineStarts![scanline], scanlineStarts[scanline + 1] - scanlineStarts[scanline]),
            scratch
        );
        return scratch;
    }

    // PSD orders its RGB planes red first; a tile is BGRA.
    private static int SlotForChannel(int channel) =>
        channel switch
        {
            0 => 2,
            2 => 0,
            _ => channel,
        };
}
