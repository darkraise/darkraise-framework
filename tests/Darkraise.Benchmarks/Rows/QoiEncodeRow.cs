using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Qoi;

namespace Darkraise.Benchmarks;

// The pixels of benchmark.simple's QOIs written as 3-channel sRGB QOIs, the corpus's own setting, against qoi.h's
// qoi_encode. rows.json gives the row {"checksum": "bytes"}: both sides then checksum the encoded bytes, which the
// managed encoder must reproduce exactly, where {} checksums what the files decode to.
internal static class QoiEncodeRow
{
    public const string Id = "qoi.encode";

    internal static readonly QoiEncoderOptions Options = new();

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, string options, int warmup, int passes) =>
        SimpleInputs.Encode(registry, inputs, SimpleFormat.Qoi, Options, ChecksumsBytes(options), warmup, passes);

    internal static bool ChecksumsBytes(string options)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            JsonProperty[] properties = [.. root.EnumerateObject()];
            if (properties.Length == 0)
            {
                return false;
            }

            if (
                properties.Length == 1
                && properties[0].NameEquals("checksum")
                && properties[0].Value.ValueKind == JsonValueKind.String
                && properties[0].Value.ValueEquals("bytes")
            )
            {
                return true;
            }
        }

        throw new BenchUsageException("qoi.encode takes the options {} or {\"checksum\": \"bytes\"}");
    }
}
