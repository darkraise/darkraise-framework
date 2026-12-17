using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Serves benchmark.serve's one 24-megapixel JPEG to the row's WebP tiers in one ImageServer.Serve per pass: one decode
// (scaled when every tier allows it), a Fit resize per tier with the default Lanczos3, the embedded profile converted
// to sRGB and a lossy encode at the row's quality and effort, against serve_bench's composition of libjpeg-turbo,
// stb-resize, Little CMS and libwebp. The checksum covers the last timed pass's files.
internal static class ServeRows
{
    public const string TiersId = "serve.jpeg.tiers";

    // Above the default budget, which admits one WebP output near 2048: the row times the work, not the refusal.
    internal const long MemoryBudget = 1L << 30;

    public static RowResult Run(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        (int[] tiers, WebPEncoderOptions encoder) = Options(options);
        if (inputs.Count != 1)
        {
            throw new BenchUsageException($"{TiersId} takes one JPEG input, not {inputs.Count}");
        }

        var registry = CodecRegistry.CreateDefault();
        var streams = new MemoryStream[tiers.Length];
        using IByteSource source = ByteSource.FromMemory(inputs[0]);
        try
        {
            var outputs = new ServeOutput[tiers.Length];
            for (int i = 0; i < tiers.Length; i++)
            {
                streams[i] = new MemoryStream();
                outputs[i] = new ServeOutput
                {
                    Destination = streams[i],
                    FormatId = "webp",
                    Size = new SizeI(tiers[i], tiers[i]),
                    Encoder = encoder,
                };
            }

            var request = new ServeRequest { Outputs = outputs, MemoryBudget = MemoryBudget };
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    foreach (MemoryStream stream in streams)
                    {
                        stream.Position = 0;
                        stream.SetLength(0);
                    }

                    ImageServer.Serve(source, request, registry);
                }
            );

            List<ReadOnlyMemory<byte>> files =
            [
                .. streams.Select(s => new ReadOnlyMemory<byte>(s.GetBuffer(), 0, (int)s.Length)),
            ];
            return new RowResult(times, Checksum.OfBytes(files), null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(streams);
        }
    }

    // rows.json gives the row {"tiers": [box sides], "quality": q, "effort": e}, which serve_bench reads too.
    internal static (int[] Tiers, WebPEncoderOptions Encoder) Options(string options)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 3
            || !root.TryGetProperty("tiers", out JsonElement tiers)
            || tiers.ValueKind != JsonValueKind.Array
            || tiers.GetArrayLength() is < 1 or > 16
            || tiers.EnumerateArray().Any(t => !t.TryGetInt32(out int side) || side < 1)
            || !root.TryGetProperty("quality", out JsonElement quality)
            || !quality.TryGetInt32(out int q)
            || q is < 0 or > 100
            || !root.TryGetProperty("effort", out JsonElement effort)
            || !effort.TryGetInt32(out int e)
            || e is < 0 or > 6
        )
        {
            throw new BenchUsageException(
                "a serve row takes the options {\"tiers\": [1 to 16 box sides], \"quality\": 0-100, \"effort\": 0-6}"
            );
        }

        return ([.. tiers.EnumerateArray().Select(t => t.GetInt32())], new WebPEncoderOptions { Quality = q, Effort = e });
    }
}
