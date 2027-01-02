using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Quantization;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>The tiny language models of the corpus, and what transformers makes of them.</summary>
internal static class DecoderCorpus
{
    private static readonly string Family = RepositoryFiles.Path(
        "tests/assets/verification/conformance/inference/cases/decoders"
    );

    private static readonly JsonDocument Expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Family, "expected.json")));
    private static readonly byte[] Floats = File.ReadAllBytes(Path.Combine(Family, "expected.f32"));

    internal static string PathOf(string id, bool isGguf) => Path.Combine(Family, isGguf ? id + ".gguf" : id);

    internal static StoredModel Open(string path) =>
        StoredModel.Open(path, InferenceLimits.Default, TestContext.Current.CancellationToken);

    internal static JsonElement Model(string id) => Expected.RootElement.List("models").Single(model => model.Text("id") == id);

    internal static (float[] Numbers, int Columns) Matrix(JsonElement place)
    {
        int columns = place.GetProperty("columns").GetInt32(),
            bytes = place.GetProperty("rows").GetInt32() * columns * sizeof(float);
        ReadOnlySpan<byte> rows = Floats.AsSpan(place.GetProperty("offset").GetInt32(), bytes);
        return (MemoryMarshal.Cast<byte, float>(rows).ToArray(), columns);
    }
}

/// <summary>A piece of a sequence, which lies in the cache behind the pieces that were read before it.</summary>
/// <param name="Slot">The sequence.</param>
/// <param name="Start">The place of its first token in the sequence.</param>
/// <param name="Tokens">Its tokens.</param>
internal sealed record DecoderPiece(int Slot, int Start, int[] Tokens);

/// <summary>A language model whose rows after each layer can be read too.</summary>
internal sealed class DecoderRunner : IDisposable
{
    private const int Slots = 3;
    private const int SlotRows = 96;
    private const int Capacity = 64;

    private readonly IComputeBackend _backend;
    private readonly LanguageGraph _graph;
    private readonly IComputePlan _plan;
    private readonly GraphValue[] _hidden;

    /// <param name="path">The file or the folder of the model.</param>
    /// <param name="form">How its weights are loaded.</param>
    /// <param name="cacheType">The numbers of its cache.</param>
    /// <param name="backend">What it runs on, which is disposed with it; null for the processor.</param>
    /// <param name="expandsBlocks">Whether weights in blocks are loaded as F32, for comparisons without 8-bit rows.</param>
    internal DecoderRunner(
        string path,
        WeightForm form = WeightForm.AsStored,
        TensorType cacheType = TensorType.F32,
        IComputeBackend? backend = null,
        bool expandsBlocks = false
    )
    {
        _backend = backend ?? new CpuBackend(threads: 3);
        using StoredModel stored = DecoderCorpus.Open(path);
        WeightSet weights = stored.Weights(form, outputTokens: null);
        (WeightRequest Request, IWeightSource Source)[] sources =
        [
            .. weights.Sources.Select(weight =>
                expandsBlocks && weight.Request.Type.BlockColumns() > 1
                    ? (weight.Request with { Type = TensorType.F32 }, new ExpandedBlocks(weight.Request, weight.Source))
                    : (weight.Request, weight.Source)
            ),
        ];
        Dictionary<string, WeightRequest> byName = sources.ToDictionary(weight => weight.Request.Name, weight => weight.Request);
        // Two names may mean one weight.
        Dictionary<string, WeightRequest> requests = weights.Requests.ToDictionary(
            request => request.Key,
            request => byName[request.Value.Name]
        );
        _graph = stored.Graphs.Language(requests, Capacity, Capacity, Slots * SlotRows, cacheType);
        string[] names =
        [
            "dec.token_embd",
            .. Enumerable.Range(0, stored.Spec.Decoder!.Layers).Select(layer => $"dec.blk.{layer}.ffn_added"),
            "dec.output_norm",
        ];
        ComputeGraph graph = _graph.Graph;
        _hidden = [.. names.Select(name => graph.Nodes.Single(node => node.Name == name).Result!)];
        _plan = _backend.Compile(
            new ComputeGraph(graph.Axes, graph.Values, graph.Nodes, [.. graph.Outputs, .. _hidden]),
            sources.ToDictionary(weight => weight.Request.Name, weight => _backend.LoadWeight(weight.Request, weight.Source)),
            stored.Graphs.LanguageStates(Slots * SlotRows, cacheType).ToDictionary(state => state.Name, _backend.CreateState)
        );
    }

    /// <summary>Reads pieces together.</summary>
    /// <returns>For each its rows after the embedding, each layer and the last norm, and its logits.</returns>
    internal (float[][] Hidden, float[] Logits)[] Run(params DecoderPiece[] pieces)
    {
        int row = 0;
        foreach (DecoderPiece piece in pieces)
        {
            for (int i = 0; i < piece.Tokens.Length; i++, row++)
            {
                int position = piece.Start + i,
                    first = piece.Slot * SlotRows;
                _plan.Integers(_graph.Ids)[row] = piece.Tokens[i];
                _plan.Integers(_graph.Positions)[row] = position;
                _plan.Integers(_graph.Targets)[row] = first + position;
                _plan.Integers(_graph.Ranges)[2 * row] = first;
                _plan.Integers(_graph.Ranges)[2 * row + 1] = position + 1;
                _plan.Integers(_graph.Choice)[row] = row;
            }
        }

        _graph.FillWindows(_plan, row);
        _plan.Run([new AxisCount(_graph.Rows, row), new AxisCount(_graph.Chosen, row)], TestContext.Current.CancellationToken);
        row = 0;
        var results = new (float[][], float[])[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            int first = row,
                count = pieces[i].Tokens.Length;
            results[i] = ([.. _hidden.Select(value => Read(value, first, count))], Read(_graph.Logits, first, count));
            row += count;
        }

        return results;
    }

    public void Dispose() => _backend.Dispose();

    private float[] Read(GraphValue value, int first, int count) =>
        _plan.Read(value).Slice(first * value.Columns, count * value.Columns).ToArray();

    private sealed class ExpandedBlocks(WeightRequest request, IWeightSource blocks) : IWeightSource
    {
        public void ReadRows(int firstRow, Span<byte> rows)
        {
            Span<float> numbers = MemoryMarshal.Cast<byte, float>(rows);
            byte[] stored = new byte[numbers.Length / request.Columns * request.Type.RowBytes(request.Columns)];
            blocks.ReadRows(firstRow, stored);
            BlockCodec.Read(request.Type, stored, numbers);
        }

        public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException();
    }
}
