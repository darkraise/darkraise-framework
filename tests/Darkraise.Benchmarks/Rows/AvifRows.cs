using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Encodes the pixels of the first `photos` of benchmark.png's photographs (RGB 8-bit, in the order run.py passes them)
// with AvifCodec at the row's quality and speed and the other AvifEncoderOptions defaults (4:2:0, BT.601, full range),
// one call per photograph, against avif_bench's libavif with libaom at the same settings on one thread; the checksum
// covers the last timed pass's files themselves. avif.decode encodes the same photographs at speed 6 before the timing
// and times decoding those files to RGBA 8-bit, against avif_bench decoding the files libaom wrote with
// libavif and dav1d on one thread: each side decodes its own encoder's files, so the checksum covers the last pass's
// pixels.
internal static class AvifRows
{
    public const string Speed6Id = "avif.encode.s6";
    public const string Speed9Id = "avif.encode.s9";
    public const string DecodeId = "avif.decode";
    public const int DecodeSpeed = 6;

    public static RowResult Run(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        int speed,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        var codec = new AvifCodec();
        (AvifEncoderOptions encoderOptions, int photos) = Options(options, speed);
        if (inputs.Count < photos)
        {
            throw new BenchUsageException($"an AVIF row encodes {photos} photographs and was given {inputs.Count} inputs");
        }

        List<IByteSource> sources = CodecRowHelpers.Sources([.. inputs.Take(photos)]);
        var buffers = new List<PixelBuffer>(sources.Count);
        var streams = new List<MemoryStream>(sources.Count);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                CodecRowHelpers.RequireEightBit(registry, sources[i], i);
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
                        codec.Encode([new EncodeFrame(buffers[i])], streams[i], encoderOptions, CancellationToken.None);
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
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(buffers);
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    public static RowResult RunDecode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        var codec = new AvifCodec();
        (AvifEncoderOptions encoderOptions, int photos) = Options(options, DecodeSpeed);
        if (inputs.Count < photos)
        {
            throw new BenchUsageException($"an AVIF row encodes {photos} photographs and was given {inputs.Count} inputs");
        }

        List<IByteSource> sources = CodecRowHelpers.Sources([.. inputs.Take(photos)]);
        var files = new List<IByteSource>(sources.Count);
        var decoded = new List<PixelBuffer>(sources.Count);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                CodecRowHelpers.RequireEightBit(registry, sources[i], i);
                using PixelBuffer pixels = registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgb8);
                using var stream = new MemoryStream();
                codec.Encode([new EncodeFrame(pixels)], stream, encoderOptions, CancellationToken.None);
                files.Add(ByteSource.FromMemory(stream.ToArray()));
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    CodecRowHelpers.DisposeAll(decoded);
                    decoded.Clear();
                    foreach (IByteSource file in files)
                        decoded.Add(registry.DecodeToBuffer(file, target: PixelFormat.Rgba8));
                }
            );

            return new RowResult(times, Checksum.Of(decoded), null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(decoded);
            CodecRowHelpers.DisposeAll(files);
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // rows.json gives each row {"quality": q, "speed": s, "photos": n} with the row's own speed (avif.decode's files
    // are encoded at speed 6), which avif_bench reads too.
    internal static (AvifEncoderOptions Options, int Photos) Options(string options, int speed)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 3
            || !root.TryGetProperty("quality", out JsonElement quality)
            || !quality.TryGetInt32(out int q)
            || q is < 0 or > 100
            || !root.TryGetProperty("speed", out JsonElement given)
            || !given.TryGetInt32(out int s)
            || s != speed
            || !root.TryGetProperty("photos", out JsonElement photos)
            || !photos.TryGetInt32(out int n)
            || n < 1
        )
        {
            throw new BenchUsageException(
                $"an AVIF row takes the options {{\"quality\": 0-100, \"speed\": {speed}, \"photos\": 1 or more}}"
            );
        }

        return (new AvifEncoderOptions { Quality = q, Speed = speed }, n);
    }
}
