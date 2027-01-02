using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Architectures;

internal sealed partial class TransformerBuilder
{
    /// <summary>For the layers of a language model that make vectors. The rows look at the keys and values of the same run.</summary>
    /// <param name="weights">The weights of the network, by its names.</param>
    /// <param name="capacity">The most tokens of a run.</param>
    /// <param name="chosen">The most rows that go to the head.</param>
    private ReaderGraph Pooled(IReadOnlyDictionary<string, WeightRequest> weights, int capacity, int chosen)
    {
        var graph = new Building(spec, new GraphBuilder(), weights);
        GraphBuilder builder = graph.Builder;
        GraphAxis rows = builder.Axis("tokens", capacity),
            chosenRows = builder.Axis("chosen", chosen);
        GraphValue ids = builder.Input("ids", TensorType.I32, rows, 1),
            positions = builder.Input("positions", TensorType.I32, rows, 1),
            ranges = builder.Input("ranges", TensorType.I32, rows, 2),
            choice = builder.Input("choice", TensorType.I32, chosenRows, 1);
        (GraphValue x, IReadOnlyList<LanguageWindow> windows, GraphValue? origins) = ReadLanguage(
            graph,
            ids,
            positions,
            ranges,
            (_, _, made) => made
        );
        x = graph.Normalize("dec.output_norm", builder.SelectRows("chosen", x, choice), spec.Width);
        builder.Output(x);
        return new ReaderGraph(builder.Build(), rows, chosenRows, ids, Types: null, positions, ranges, choice, [x])
        {
            Windows = windows,
            Origins = origins,
            SeesBothSides = LanguagePart.SeesBothSides,
        };
    }
}
