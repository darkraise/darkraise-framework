using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// Reads what tools/conformance/jpeg2000_generate.py wrote: vectors.json, components.json and encode.json.
internal static class Jpeg2000Assets
{
    private static readonly Lazy<Dictionary<string, JsonElement>> VectorsById = new(() =>
        Load("jpeg2000/vectors.json", "vectors")
    );

    private static readonly Lazy<Dictionary<string, JsonElement>> DecodesById = new(() =>
        Load("jpeg2000/components.json", "decodes")
    );

    private static readonly Lazy<Dictionary<string, JsonElement>> EncodesById = new(() =>
        Load("jpeg2000-encode/encode.json", "cases")
    );

    private static readonly Lazy<Dictionary<string, JsonElement>> DeliveriesById = new(() =>
        Load("jpeg2000/components.json", "deliveries")
    );

    internal static IReadOnlyDictionary<string, JsonElement> Decodes => DecodesById.Value;

    // Reduced decodes as pixels: the SHA-256 of the samples a PAM file of the picture holds, as in the references.
    internal static IReadOnlyDictionary<string, JsonElement> Deliveries => DeliveriesById.Value;

    internal static IReadOnlyDictionary<string, JsonElement> Encodes => EncodesById.Value;

    // The vectors of one kind: decode, ht-decode, encode, inverse53, inverse97, forward53 or forward97.
    internal static IEnumerable<string> VectorIds(string kind) =>
        VectorsById.Value.Where(entry => entry.Value.GetProperty("kind").GetString() == kind).Select(entry => entry.Key);

    internal static JsonElement Vector(string id) => VectorsById.Value[id];

    internal static byte[] Bytes(string relativePath) => File.ReadAllBytes(Full(relativePath));

    // The hash components.json and vectors.json hold for values: SHA-256 of them as little-endian 32-bit integers.
    internal static string Hash(ReadOnlySpan<int> values)
    {
        byte[] bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), values[i]);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    // The 32-bit values of a base64 property; floats are read as their bits.
    internal static int[] Values(JsonElement vector, string name)
    {
        byte[] bytes = vector.GetProperty(name).GetBytesFromBase64();
        int[] values = new int[bytes.Length / 4];
        for (int i = 0; i < values.Length; i++)
            values[i] = BitConverter.ToInt32(bytes, i * 4);
        return values;
    }

    private static string Full(string relativePath) =>
        VerificationAssets.Path(Path.Combine("conformance", Path.Combine(relativePath.Split('/'))));

    private static Dictionary<string, JsonElement> Load(string relativePath, string list)
    {
        using var document = JsonDocument.Parse(Bytes(relativePath));
        return document
            .RootElement.GetProperty(list)
            .EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("id").GetString()!, entry => entry.Clone());
    }
}
