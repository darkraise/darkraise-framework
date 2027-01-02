using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>The tiny Marian models of the corpus and what CTranslate2 makes of them.</summary>
internal static class MarianCorpus
{
    private static readonly string Family = RepositoryFiles.Path("tests/assets/verification/conformance/inference/cases/marian");

    private static readonly JsonDocument Expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Family, "expected.json")));
    private static readonly byte[] Floats = File.ReadAllBytes(Path.Combine(Family, "expected.f32"));

    internal static JsonElement Model(string id) =>
        Expected.RootElement.GetProperty("models").EnumerateArray().Single(model => model.GetProperty("id").GetString() == id);

    internal static JsonElement Form(string id, string form) =>
        Model(id).GetProperty("forms").EnumerateArray().Single(entry => entry.GetProperty("form").GetString() == form);

    internal static int[] Integers(this JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray().Select(number => number.GetInt32())];

    internal static float[] Matrix(this JsonElement element, string name)
    {
        JsonElement matrix = element.GetProperty(name);
        int count = matrix.GetProperty("rows").GetInt32() * matrix.GetProperty("columns").GetInt32();
        return MemoryMarshal
            .Cast<byte, float>(Floats.AsSpan(matrix.GetProperty("offset").GetInt32(), count * sizeof(float)))
            .ToArray();
    }

    /// <param name="id">The model.</param>
    /// <param name="form">The folder of a form of CTranslate2, or nothing for that of transformers.</param>
    internal static string Folder(string id, string form) => Path.Combine(Family, id, form);

    /// <summary>Puts a form of a model and its tokenizer into one folder, as published models are.</summary>
    internal static void CopyWhole(string id, string form, string target)
    {
        foreach (string folder in new[] { Path.Combine(Family, "tokenizer"), Folder(id, ""), Folder(id, form) })
        {
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (form.Length == 0 || Path.GetFileName(file) != "pytorch_model.bin")
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            }
        }
    }

    /// <summary>Makes the numbers of a token in a file of CTranslate2 so large that no layer can work with them.</summary>
    internal static void Enlarge(string folder, int token, float factor = 1e30f)
    {
        byte[] row;
        using (StoredModel stored = Open(folder))
        {
            (WeightRequest request, IWeightSource source) = stored
                .Weights(WeightForm.AsStored, outputTokens: null)
                .Sources.First(weight => weight.Request.Rows == stored.Spec.TokenRows && weight.Request.Columns > 1);
            row = new byte[request.Columns * sizeof(float)];
            source.ReadRows(token, row);
        }

        string file = Path.Combine(folder, "model.bin");
        byte[] content = File.ReadAllBytes(file);
        Span<float> numbers = MemoryMarshal.Cast<byte, float>(content.AsSpan(content.AsSpan().IndexOf(row), row.Length));
        foreach (ref float number in numbers)
            number *= factor;
        File.WriteAllBytes(file, content);
    }

    internal static StoredModel Open(string folder) =>
        StoredModel.Open(folder, InferenceLimits.Default, TestContext.Current.CancellationToken);

    /// <summary>Every token of a model but the two that no translation has.</summary>
    internal static int[] WholeVocabulary(string id)
    {
        JsonElement model = Model(id);
        int unknown = model.GetProperty("unknown").GetInt32(),
            pad = model.GetProperty("pad").GetInt32();
        return [.. Enumerable.Range(0, model.GetProperty("outputSize").GetInt32()).Where(i => i != unknown && i != pad)];
    }

    internal static SequenceModel Load(
        string id,
        string form,
        IReadOnlyList<int> outputTokens,
        int beams = 4,
        bool? quantizes = null,
        bool expandsRows = false
    ) =>
        Load(
            id,
            form,
            outputTokens,
            keptTokens: 0,
            beams,
            new ModelLoadOptions { Threads = 3, QuantizeWeights = quantizes },
            expandsRows
        );

    internal static SequenceModel Load(
        string id,
        string form,
        IReadOnlyList<int> outputTokens,
        int keptTokens,
        int beams,
        ModelLoadOptions options,
        bool expandsRows = false
    )
    {
        using StoredModel stored = Open(Folder(id, form));
        return SequenceModel.Load(
            stored,
            outputTokens,
            beams,
            options,
            TestContext.Current.CancellationToken,
            keptTokens,
            expandsRows
        );
    }
}
