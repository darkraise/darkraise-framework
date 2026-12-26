using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// The kernel vectors tools/conformance/hevc_vectors.cpp writes from HM-18.0's own functions: hevc-vectors/<kernel>.json,
// whose cases each hold "in" and "out". Sample and coefficient arrays are hex strings of 16-bit two's complement
// values, four digits each, most significant first.
internal static class HevcVectors
{
    private static readonly ConcurrentDictionary<string, IReadOnlyList<JsonElement>> s_cases = new(StringComparer.Ordinal);

    // The widths the kernels of Heic/Hevc/Simd are forced to; each must give HM's samples.
    internal static readonly Darkraise.Imaging.Pixels.SimdWidth[] Widths =
    [
        Darkraise.Imaging.Pixels.SimdWidth.Scalar,
        Darkraise.Imaging.Pixels.SimdWidth.V128,
        Darkraise.Imaging.Pixels.SimdWidth.V256,
    ];

    internal static IReadOnlyList<JsonElement> Load(string kernel) => s_cases.GetOrAdd(kernel, Read);

    internal static TheoryData<int> Indexes(string kernel)
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Load(kernel).Count; i++)
            data.Add(i);
        return data;
    }

    internal static int[] Int16s(JsonElement hex)
    {
        string text = hex.GetString()!;
        Assert.Equal(0, text.Length % 4);
        int[] values = new int[text.Length / 4];
        for (int i = 0; i < values.Length; i++)
            values[i] = (short)ushort.Parse(text.AsSpan(i * 4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return values;
    }

    private static IReadOnlyList<JsonElement> Read(string kernel)
    {
        string path = VerificationAssets.Path(Path.Combine("hevc-vectors", kernel + ".json"));
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement.Clone();
        string? named = root.GetProperty("kernel").GetString();
        if (named != kernel)
            throw new InvalidDataException($"{path} holds the vectors of kernel '{named}'.");
        return [.. root.GetProperty("cases").EnumerateArray()];
    }
}
