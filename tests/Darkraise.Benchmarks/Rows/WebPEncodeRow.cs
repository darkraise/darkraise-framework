using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Encodes the pixels of benchmark.webp's lossless stills (the photographs, exactly) lossy or lossless at the row's
// quality and effort, against webp_bench's WebPEncode of the same pixels; the checksum covers what the last timed
// pass's files decode to.
internal static class WebPEncodeRow
{
    public const string LossyId = "webp.encode.lossy";
    public const string LosslessId = "webp.encode.lossless";

    public static RowResult Run(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool lossless,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        var codec = new WebPCodec();
        WebPEncoderOptions encoderOptions = Options(options, lossless);
        List<IByteSource> sources = CodecRowHelpers.Sources(WebPInputs.Select(inputs, WebPInputKind.Lossless));
        var buffers = new List<PixelBuffer>(sources.Count);
        var streams = new List<MemoryStream>(sources.Count);
        var encoded = new List<IByteSource>(sources.Count);
        try
        {
            foreach (IByteSource source in sources)
            {
                buffers.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8));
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

            long[] bytesOut = new long[streams.Count];
            for (int i = 0; i < streams.Count; i++)
            {
                bytesOut[i] = streams[i].Length;
                encoded.Add(ByteSource.FromMemory(streams[i].ToArray()));
            }

            return new RowResult(times, CodecRowHelpers.DecodedChecksum(registry, encoded), bytesOut);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(encoded);
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(buffers);
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // rows.json gives the encode rows {"quality": q, "effort": e}, which webp_bench reads too.
    internal static WebPEncoderOptions Options(string options, bool lossless)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 2
            || !root.TryGetProperty("quality", out JsonElement quality)
            || !quality.TryGetInt32(out int q)
            || q is < 0 or > 100
            || !root.TryGetProperty("effort", out JsonElement effort)
            || !effort.TryGetInt32(out int e)
            || e is < 0 or > 6
        )
        {
            throw new BenchUsageException("an encode row takes the options {\"quality\": 0-100, \"effort\": 0-6}");
        }

        return new WebPEncoderOptions
        {
            Lossless = lossless,
            Quality = q,
            Effort = e,
        };
    }
}
