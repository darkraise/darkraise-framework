using Darkraise.Inference.Compute;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterCompute(List<Check> checks) =>
        checks.Add(new("Inference/Compute", "a graph is recorded, and refused where it does not fit", Graph));

    private static void Graph(CheckContext context)
    {
        GraphBuilder builder = new();
        GraphAxis tokens = builder.Axis("tokens", 8);
        GraphValue ids = builder.Input("ids", TensorType.I32, tokens, 1);
        GraphValue embedding = builder.Weight(new("token_embd", TensorType.I8Row, 100, 16));
        GraphValue x = builder.GetRows("token_embd", embedding, ids, 4);
        builder.Output(builder.Product("output", x, embedding));
        ComputeGraph graph = builder.Build();
        context.Require(
            graph.Weights is [{ Bytes: 100 * (16 + 4) }],
            $"the graph asks for {string.Join(", ", graph.Weights)}, expected one weight of 2,000 bytes"
        );

        int[] counts = new int[1];
        graph.CountRows([new(tokens, 5)], counts);
        context.Require(counts[0] == 5 && graph.Outputs[0].RowsIn(counts) == 5, $"the run has {counts[0]} rows, expected 5");

        string? message = null;
        try
        {
            builder.Product("wrong", x, builder.Weight(new("ffn", TensorType.F32, 4, 17)));
        }
        catch (ArgumentException e)
        {
            message = e.Message;
        }

        context.Require(
            message == "Product 'wrong': x has 16 columns, but the weight ffn has 17.",
            $"a product with the wrong width gave: {message ?? "nothing"}"
        );
    }
}
