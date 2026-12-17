using System.Collections.Concurrent;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The kernel vectors tools/conformance/av1_vectors.py writes from the pinned libaom: av1-vectors/<kernel>.json, whose
// cases each hold "in" and "out", and whose "sites", where the kernel has them, give each site's tolerance.
internal static class Av1Vectors
{
    private static readonly ConcurrentDictionary<string, IReadOnlyList<JsonElement>> s_cases = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, JsonElement> s_sites = new(StringComparer.Ordinal);

    internal static IReadOnlyList<JsonElement> Load(string kernel) => s_cases.GetOrAdd(kernel, Read);

    // The tolerance the generator's site table states for one site, in units in the last place of the result.
    internal static int Tolerance(string kernel, string site)
    {
        JsonElement sites = s_sites.GetOrAdd(kernel, k => ReadRoot(k).GetProperty("sites").Clone());
        return sites.GetProperty(site).GetProperty("tolerance").GetInt32();
    }

    internal static TheoryData<int> Indexes(string kernel)
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Load(kernel).Count; i++)
            data.Add(i);
        return data;
    }

    private static IReadOnlyList<JsonElement> Read(string kernel) => [.. ReadRoot(kernel).GetProperty("cases").EnumerateArray()];

    private static JsonElement ReadRoot(string kernel)
    {
        string path = VerificationAssets.Path(Path.Combine("av1-vectors", kernel + ".json"));
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement.Clone();
        string? named = root.GetProperty("kernel").GetString();
        if (named != kernel)
            throw new InvalidDataException($"{path} holds the vectors of kernel '{named}'.");
        return root;
    }
}
