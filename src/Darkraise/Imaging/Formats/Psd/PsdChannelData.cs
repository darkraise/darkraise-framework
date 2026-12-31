using System.Buffers;
using System.IO.Compression;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats.Psd;

/// <summary>
/// Expands one per-layer channel plane (doc 10 §PSD import tier 1). Unlike the merged composite, where
/// one compression method covers every plane, each layer channel declares its own in the first two bytes
/// of its block, and Photoshop mixes them freely within a file: RLE for 8-bit colour, ZIP with prediction
/// for deep-colour channels and masks. The plane is handed back in the file's own big-endian sample
/// order; converting to a tile's little-endian order is the importer's job.
/// </summary>
internal static class PsdChannelData
{
    private const int RawCompression = 0;
    private const int RleCompression = 1;
    private const int ZipCompression = 2;
    private const int ZipPredictedCompression = 3;
    private const byte PresetDictionaryFlag = 0x20;

    private const int InflateBlockBytes = 1 << 20;
    private const int RowsPerCheck = 64;

    internal static void Decode(
        ReadOnlySpan<byte> channel,
        int width,
        int height,
        int depth,
        Span<byte> destination,
        CancellationToken ct = default
    )
    {
        if (channel.Length < 2)
        {
            throw new MalformedFileException("PSD layer channel is too short to declare a compression method.");
        }

        int compression = (channel[0] << 8) | channel[1];
        var payload = channel[2..];
        int sampleBytes = depth / 8;
        int rowBytes = width * sampleBytes;
        switch (compression)
        {
            case RawCompression:
                if (payload.Length < destination.Length)
                {
                    throw new MalformedFileException(
                        $"PSD layer channel holds {payload.Length} of the {destination.Length} "
                            + "bytes its uncompressed plane needs."
                    );
                }
                payload[..destination.Length].CopyTo(destination);
                return;
            case RleCompression:
                DecodeRle(payload, height, rowBytes, destination, ct);
                return;
            case ZipCompression:
            case ZipPredictedCompression:
                Inflate(payload, destination, ct);
                if (compression == ZipPredictedCompression)
                {
                    Unpredict(destination, width, height, sampleBytes, ct);
                }
                return;
            default:
                throw new UnsupportedFormatException(
                    $"PSD layer channel compression method {compression} is not supported; " + "0, 1, 2 and 3 are."
                );
        }
    }

    // Each row is length-prefixed in a table at the head of the channel, so a row is only ever expanded
    // from the bytes its own entry claims — a count that lies short fails inside PsdRle rather than
    // quietly borrowing the next row's bytes.
    private static void DecodeRle(
        ReadOnlySpan<byte> payload,
        int height,
        int rowBytes,
        Span<byte> destination,
        CancellationToken ct
    )
    {
        int table = height * 2;
        if (payload.Length < table)
        {
            throw new MalformedFileException($"PSD layer channel is too short for its {height}-entry scanline table.");
        }

        int cursor = table;
        for (int row = 0; row < height; row++)
        {
            ct.ThrowIfCancellationRequested();
            int count = (payload[row * 2] << 8) | payload[(row * 2) + 1];
            if (cursor + count > payload.Length)
            {
                throw new MalformedFileException($"PSD layer scanline {row} runs past the end of its channel.");
            }
            PsdRle.DecodeScanline(payload.Slice(cursor, count), destination.Slice(row * rowBytes, rowBytes));
            cursor += count;
        }
    }

    // PSD's ZIP methods carry a zlib stream, not a bare deflate one. The plane's exact size is known from
    // the layer's own bounds, so the stream is read into that buffer and anything shorter is malformed —
    // there is no growth path a decompression bomb could exploit (NFR-10).
    private static void Inflate(ReadOnlySpan<byte> payload, Span<byte> destination, CancellationToken ct)
    {
        // A zlib header with FDICT set asks for a preset dictionary, which zlib reports as an error ZLibStream
        // throws as neither InvalidDataException nor end of data.
        if (payload.Length >= 2 && (payload[1] & PresetDictionaryFlag) != 0)
            throw new MalformedFileException("PSD layer channel's zlib stream asks for a preset dictionary.");

        byte[] rented = ArrayPool<byte>.Shared.Rent(payload.Length);
        try
        {
            payload.CopyTo(rented);
            using var input = new MemoryStream(rented, 0, payload.Length, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            int filled = 0;
            while (filled < destination.Length)
            {
                ct.ThrowIfCancellationRequested();
                int read = zlib.Read(destination.Slice(filled, Math.Min(InflateBlockBytes, destination.Length - filled)));
                if (read == 0)
                {
                    throw new MalformedFileException(
                        $"PSD layer channel inflated to {filled} of the {destination.Length} " + "bytes its plane needs."
                    );
                }
                filled += read;
            }
        }
        catch (InvalidDataException ex)
        {
            throw new MalformedFileException("PSD layer channel is not a readable ZIP stream.", ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    // Method 3 stores each sample as its difference from the one to its left, restarting every row. The
    // 16-bit form differences whole big-endian samples rather than bytes, so undoing it per byte would
    // produce a plausible-looking wrong plane instead of a failure.
    private static void Unpredict(Span<byte> plane, int width, int height, int sampleBytes, CancellationToken ct)
    {
        int rowBytes = width * sampleBytes;
        for (int row = 0; row < height; row++)
        {
            if (row % RowsPerCheck == 0)
                ct.ThrowIfCancellationRequested();
            var line = plane.Slice(row * rowBytes, rowBytes);
            if (sampleBytes == 1)
            {
                for (int x = 1; x < width; x++)
                {
                    line[x] += line[x - 1];
                }
                continue;
            }

            for (int x = 1; x < width; x++)
            {
                int at = x * 2;
                int previous = (line[at - 2] << 8) | line[at - 1];
                int current = (line[at] << 8) | line[at + 1];
                int sum = (current + previous) & 0xFFFF;
                line[at] = (byte)(sum >> 8);
                line[at + 1] = (byte)sum;
            }
        }
    }
}
