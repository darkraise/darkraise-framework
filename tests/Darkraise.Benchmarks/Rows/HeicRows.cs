using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;

namespace Darkraise.Benchmarks;

// Encodes the pixels of the first `photos` of benchmark.png's photographs with HeicCodec at the row's quality, one call
// per photograph, against heic_bench's Kvazaar with its vector kernels at the same QP and search on one thread. Both
// sides write the same slices, so the row compares time alone. x265, which HEIC files are commonly written with, is not
// the reference: it is GPL.
internal static class HeicRows
{
    public const string SlowId = "heic.encode.slow";
    public const string FastId = "heic.encode.fast";

    public static RowResult Run(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool fast,
        int warmup,
        int passes
    )
    {
        (HeicEncoderOptions encoderOptions, int photos) = Options(options, fast);
        return CodecRowHelpers.EncodePhotographs(
            registry,
            inputs,
            photos,
            "a HEIC row",
            new HeicCodec(),
            encoderOptions,
            warmup,
            passes
        );
    }

    // rows.json gives each row {"quality": q, "photos": n}, which heic_bench reads too.
    internal static (HeicEncoderOptions Options, int Photos) Options(string options, bool fast)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 2
            || !root.TryGetProperty("quality", out JsonElement quality)
            || !quality.TryGetInt32(out int q)
            || q is < 0 or > 100
            || !root.TryGetProperty("photos", out JsonElement photos)
            || !photos.TryGetInt32(out int n)
            || n < 1
        )
        {
            throw new BenchUsageException("a HEIC row takes the options {\"quality\": 0-100, \"photos\": 1 or more}");
        }

        return (new HeicEncoderOptions { Quality = q, Fast = fast }, n);
    }
}
