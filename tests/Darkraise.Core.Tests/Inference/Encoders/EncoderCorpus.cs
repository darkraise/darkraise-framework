using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Encoders;

/// <summary>The tiny models of the corpus that only read, and what transformers and onnxruntime make of them.</summary>
internal static class EncoderCorpus
{
    private static readonly string Family = RepositoryFiles.Path(
        "tests/assets/verification/conformance/inference/cases/encoders"
    );

    private static readonly JsonDocument Expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Family, "expected.json")));
    private static readonly byte[] Floats = File.ReadAllBytes(Path.Combine(Family, "expected.f32"));

    internal static string Folder(string id) => Path.Combine(Family, id);

    internal static JsonElement Model(string id) =>
        Expected.RootElement.GetProperty("models").EnumerateArray().Single(model => model.GetProperty("id").GetString() == id);

    internal static JsonElement.ArrayEnumerator List(this JsonElement element, string name) =>
        element.GetProperty(name).EnumerateArray();

    internal static string Text(this JsonElement element, string name) => element.GetProperty(name).GetString()!;

    internal static int[] Tokens(this JsonElement element) => [.. element.List("tokens").Select(number => number.GetInt32())];

    internal static (float[] Numbers, int Columns) Rows(this JsonElement element, string name)
    {
        JsonElement matrix = element.GetProperty(name);
        int columns = matrix.GetProperty("columns").GetInt32(),
            count = matrix.GetProperty("rows").GetInt32() * columns;
        int offset = matrix.GetProperty("offset").GetInt32();
        return (MemoryMarshal.Cast<byte, float>(Floats.AsSpan(offset, count * sizeof(float))).ToArray(), columns);
    }

    /// <summary>Loads a model with the numbers of its file, or as 8-bit rows.</summary>
    internal static EncoderModel Load(string folder, bool quantizes = false)
    {
        using StoredModel stored = StoredModel.Open(folder, InferenceLimits.Default, TestContext.Current.CancellationToken);
        return EncoderModel.Load(
            stored,
            new ModelLoadOptions { Threads = 3, QuantizeWeights = quantizes },
            TestContext.Current.CancellationToken
        );
    }

    /// <summary>The largest difference of a row, relative to the largest value of the row.</summary>
    internal static float Distance(ReadOnlySpan<float> actual, ReadOnlySpan<float> expected, int columns)
    {
        Assert.Equal(expected.Length, actual.Length);
        float worst = 0;
        for (int row = 0; row < expected.Length; row += columns)
        {
            float difference = 0,
                largest = 0;
            for (int i = row; i < row + columns; i++)
            {
                difference = MathF.Max(difference, MathF.Abs(actual[i] - expected[i]));
                largest = MathF.Max(largest, MathF.Abs(expected[i]));
            }

            worst = MathF.Max(worst, difference / largest);
        }

        return worst;
    }

    /// <summary>Copies a model and changes a setting of its <c>config.json</c>; a null value takes it out.</summary>
    internal static string CopyWith(string id, string target, params (string Name, string? Value)[] settings)
    {
        foreach (string file in Directory.EnumerateFiles(Folder(id)))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        string config = Path.Combine(target, "config.json");
        System.Text.Json.Nodes.JsonNode root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(config))!;
        foreach ((string name, string? value) in settings)
        {
            root.AsObject().Remove(name);
            if (value is not null)
                root[name] = System.Text.Json.Nodes.JsonNode.Parse(value);
        }

        File.WriteAllText(config, root.ToJsonString());
        return target;
    }
}
