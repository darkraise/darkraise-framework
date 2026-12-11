using System.Collections.Concurrent;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The kernel vectors tools/conformance/av1_vectors.py writes from the pinned libaom: av1-vectors/<kernel>.json, whose
// cases each hold "in" and "out".
internal static class Av1Vectors
{
    private static readonly ConcurrentDictionary<string, IReadOnlyList<JsonElement>> s_cases = new(StringComparer.Ordinal);

    internal static IReadOnlyList<JsonElement> Load(string kernel) => s_cases.GetOrAdd(kernel, Read);

    internal static TheoryData<int> Indexes(string kernel)
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Load(kernel).Count; i++)
            data.Add(i);
        return data;
    }

    private static IReadOnlyList<JsonElement> Read(string kernel)
    {
        string path = VerificationAssets.Path(Path.Combine("av1-vectors", kernel + ".json"));
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        string? named = root.GetProperty("kernel").GetString();
        if (named != kernel)
            throw new InvalidDataException($"{path} holds the vectors of kernel '{named}'.");
        return [.. root.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }
}
