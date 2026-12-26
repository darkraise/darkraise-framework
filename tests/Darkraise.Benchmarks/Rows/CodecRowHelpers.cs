using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// What the codec rows share: the corpus as byte sources, the 8-bit check, a slot per input that keeps the last timed
// pass's output, and the checksum of that output.
internal static class CodecRowHelpers
{
    public static List<IByteSource> Sources(IReadOnlyList<byte[]> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var sources = new List<IByteSource>(inputs.Count);
        foreach (byte[] input in inputs)
        {
            sources.Add(ByteSource.FromMemory(input));
        }

        return sources;
    }

    // The first photos of the inputs, for a row that encodes only those.
    public static List<IByteSource> Photographs(IReadOnlyList<byte[]> inputs, int photos, string row)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count < photos)
        {
            throw new BenchUsageException($"{row} encodes {photos} photographs and was given {inputs.Count} inputs");
        }

        return Sources([.. inputs.Take(photos)]);
    }

    // Times encoding the pixels of the first photos, RGB 8-bit, one still each; the checksum covers the last timed pass's
    // files themselves, which no other encoder's equal.
    public static RowResult EncodePhotographs(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        int photos,
        string row,
        IImageCodec codec,
        EncoderOptions options,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        List<IByteSource> sources = Photographs(inputs, photos, row);
        var buffers = new List<PixelBuffer>(sources.Count);
        var streams = new List<MemoryStream>(sources.Count);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                RequireEightBit(registry, sources[i], i);
                buffers.Add(registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgb8));
                streams.Add(new MemoryStream());
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < buffers.Count; i++)
                    {
                        streams[i].SetLength(0);
                        codec.Encode([new EncodeFrame(buffers[i])], streams[i], options, CancellationToken.None);
                    }
                }
            );

            long[] bytesOut = [.. streams.Select(s => s.Length)];
            List<ReadOnlyMemory<byte>> files =
            [
                .. streams.Select(s => new ReadOnlyMemory<byte>(s.GetBuffer(), 0, (int)s.Length)),
            ];
            return new RowResult(times, Checksum.OfBytes(files), bytesOut);
        }
        finally
        {
            DisposeAll(streams);
            DisposeAll(buffers);
            DisposeAll(sources);
        }
    }

    // Writes the first photos (RGB 8-bit) with encode before the timing, then times decoding those files to RGBA 8-bit.
    public static RowResult DecodePhotographs(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        int photos,
        string row,
        Func<PixelBuffer, byte[]> encode,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        List<IByteSource> sources = Photographs(inputs, photos, row);
        var files = new List<IByteSource>(sources.Count);
        var decoded = new PixelBuffer?[sources.Count];
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                RequireEightBit(registry, sources[i], i);
                using PixelBuffer photo = registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgb8);
                files.Add(ByteSource.FromMemory(encode(photo)));
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < files.Count; i++)
                    {
                        Keep(decoded, i, registry.DecodeToBuffer(files[i], target: PixelFormat.Rgba8));
                    }
                }
            );
            return new RowResult(times, ChecksumOf(decoded), null);
        }
        finally
        {
            DisposeAll(decoded);
            DisposeAll(files);
            DisposeAll(sources);
        }
    }

    // rows.json gives a row that takes photographs {"photos": n}, which its native program reads too.
    public static int Photos(string options, string row)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 1
            || !root.TryGetProperty("photos", out JsonElement photos)
            || !photos.TryGetInt32(out int count)
            || count < 1
        )
        {
            throw new BenchUsageException(row + " takes the options {\"photos\": 1 or more}");
        }

        return count;
    }

    public static void RequireEightBit(CodecRegistry registry, IByteSource source, int index)
    {
        using PixelBuffer native = registry.DecodeToBuffer(source, target: null);
        if (native.Format.SampleType != SampleType.UInt8)
        {
            throw new InvalidDataException($"input {index}: only 8-bit samples are supported");
        }
    }

    // Replaces the slot's buffer with this pass's, so after the timed passes each slot holds the last one's output.
    public static void Keep(PixelBuffer?[] slots, int index, PixelBuffer buffer)
    {
        slots[index]?.Dispose();
        slots[index] = buffer;
    }

    // The checksum of the given buffers, each converted to RGBA 8-bit first when it is in another format.
    public static string ChecksumOf(IReadOnlyList<PixelBuffer?> buffers)
    {
        ArgumentNullException.ThrowIfNull(buffers);
        var rgba = new List<PixelBuffer>(buffers.Count);
        var converted = new List<PixelBuffer>();
        try
        {
            for (int i = 0; i < buffers.Count; i++)
            {
                PixelBuffer buffer = buffers[i] ?? throw new InvalidOperationException($"input {i} has no output to checksum");
                if (buffer.Format == PixelFormat.Rgba8)
                {
                    rgba.Add(buffer);
                    continue;
                }

                PixelBuffer copy = ToRgba8(buffer, i);
                converted.Add(copy);
                rgba.Add(copy);
            }

            return Checksum.Of(rgba);
        }
        finally
        {
            foreach (PixelBuffer buffer in converted)
            {
                buffer.Dispose();
            }
        }
    }

    // The checksum of what each encoded input decodes to; the extension is for a format the registry finds only by it.
    public static string DecodedChecksum(CodecRegistry registry, IReadOnlyList<IByteSource> sources, string? extensionHint = null)
    {
        var decoded = new List<PixelBuffer>(sources.Count);
        try
        {
            foreach (IByteSource source in sources)
            {
                decoded.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8, extensionHint: extensionHint));
            }

            return Checksum.Of(decoded);
        }
        finally
        {
            foreach (PixelBuffer buffer in decoded)
            {
                buffer.Dispose();
            }
        }
    }

    public static void DisposeAll<T>(IEnumerable<T?> items)
        where T : class, IDisposable
    {
        foreach (T? item in items)
        {
            item?.Dispose();
        }
    }

    private static PixelBuffer ToRgba8(PixelBuffer buffer, int index)
    {
        if (!PixelConverter.CanConvert(buffer.Format, PixelFormat.Rgba8))
        {
            throw new InvalidDataException($"input {index}: cannot checksum {buffer.Format}");
        }

        var copy = PixelBuffer.Allocate(buffer.Width, buffer.Height, PixelFormat.Rgba8);
        try
        {
            PixelConverter.ConvertRows(
                buffer.Format,
                buffer.GetPlane(0).Span,
                buffer.GetStride(0),
                PixelFormat.Rgba8,
                copy.GetPlane(0).Span,
                copy.GetStride(0),
                buffer.Width,
                buffer.Height
            );
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }
}
