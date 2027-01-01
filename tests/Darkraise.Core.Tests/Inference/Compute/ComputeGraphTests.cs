using Darkraise.Inference.Compute;

namespace Darkraise.Tests.Inference.Compute;

public sealed class ComputeGraphTests : IDisposable
{
    private static readonly WeightRequest Embedding = new("token_embd", TensorType.F32, 10, 4);
    private static readonly StateRequest Keys = new("k", TensorType.F32, 20, 4);

    private readonly GraphAxis _tokens;
    private readonly GraphAxis _cached;
    private readonly GraphValue _ids;
    private readonly GraphValue _targets;
    private readonly GraphValue _ranges;
    private readonly GraphValue _table;
    private readonly GraphValue _origins;
    private readonly ComputeGraph _graph;
    private readonly FakePlan _plan;

    // Four tokens at most, over a cache of 20 rows that a table of up to 6 rows names.
    public ComputeGraphTests()
    {
        GraphBuilder builder = new();
        _tokens = builder.Axis("tokens", 4);
        _cached = builder.Axis("cached", 6);
        _ids = builder.Input("ids", TensorType.I32, _tokens, 1);
        _targets = builder.Input("targets", TensorType.I32, _tokens, 1);
        _ranges = builder.Input("ranges", TensorType.I32, _tokens, 2);
        _table = builder.Input("table", TensorType.I32, _cached, 1);
        _origins = builder.Input("origins", TensorType.I32, _tokens, 1);
        GraphValue x = builder.GetRows("token_embd", builder.Weight(Embedding), _ids);
        GraphValue keys = builder.State(Keys);
        builder.StoreRows("k", keys, x, _targets);
        builder.Output(builder.Attention("attn", x, keys, keys, _ranges, _table, 1, 1, 4, 0.5f));
        GraphValue windows = builder.Input("windows", TensorType.I32, _tokens, 2);
        builder.Output(builder.Attention("windowed", x, keys, keys, windows, null, 1, 1, 4, 0.5f, _origins));
        _graph = builder.Build();
        _plan = new FakePlan(_graph);
    }

    public void Dispose() => _plan.Dispose();

    [Fact]
    public void CountRows_OrdersTheRowsOfEveryAxis()
    {
        int[] counts = new int[2];
        _graph.CountRows([new(_cached, 6), new(_tokens, 0)], counts);

        Assert.Equal([0, 6], counts);
        Assert.Equal(6, _table.RowsIn(counts));
        Assert.Equal(20, _graph.Values.Single(v => v.Kind == GraphValueKind.State).RowsIn(counts));
    }

    [Fact]
    public void CountRows_RefusesWhatIsNotOneCountForEachAxis()
    {
        GraphAxis foreign = new GraphBuilder().Axis("foreign", 4);
        (string Reason, AxisCount[] Rows)[] wrong =
        [
            ("'cached' are missing", [new(_tokens, 1)]),
            ("'tokens' is there twice", [new(_tokens, 1), new(_tokens, 1)]),
            ("'tokens' has 5 rows, of 4", [new(_tokens, 5), new(_cached, 1)]),
            ("'cached' has ", [new(_tokens, 1), new(_cached, -1)]),
            ("'foreign' is not of this graph", [new(foreign, 1), new(_cached, 1)]),
        ];

        foreach ((string reason, AxisCount[] rows) in wrong)
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => _graph.CountRows(rows, new int[2]));
            Assert.Contains(reason, e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CheckIndexes_TakesEveryRowThatExists()
    {
        // The rows after the counted ones are left over from an earlier run.
        new[] { -1, 9, 99, 99 }.CopyTo(_plan.Integers(_ids));
        new[] { 0, 19, 99, 99 }.CopyTo(_plan.Integers(_targets));
        new[] { 0, 3, 2, 1, 99, 99 }.CopyTo(_plan.Integers(_ranges));
        new[] { 19, 0, 7, 99 }.CopyTo(_plan.Integers(_table));
        new[] { 17, 3, 9, 1, 99, 99 }.CopyTo(_plan.Integers(Input("windows")));
        new[] { 17, 0, 99, 99 }.CopyTo(_plan.Integers(_origins));

        _graph.CheckIndexes(_plan, [2, 3]);
    }

    [Theory]
    [InlineData("ids", 1, 10)]
    [InlineData("ids", 1, -2)]
    [InlineData("targets", 1, 20)]
    [InlineData("targets", 0, -1)]
    [InlineData("table", 2, 20)]
    [InlineData("table", 0, -1)]
    [InlineData("ranges", 0, -1)]
    [InlineData("ranges", 1, 0)]
    [InlineData("ranges", 1, 4)]
    [InlineData("ranges", 2, 3)]
    [InlineData("ranges", 3, int.MaxValue)]
    [InlineData("ranges", 3, int.MinValue)]
    [InlineData("windows", 2, 20)]
    [InlineData("origins", 0, 6)]
    [InlineData("origins", 1, -1)]
    public void CheckIndexes_NamesTheInputOfARowThatIsNotThere(string input, int place, int number)
    {
        new[] { 0, 1, 1, 1 }.CopyTo(_plan.Integers(_ranges));
        new[] { 5, 1, 1, 1 }.CopyTo(_plan.Integers(Input("windows")));
        _plan.Integers(Input(input))[place] = number;

        ArgumentException e = Assert.Throws<ArgumentException>(() => _graph.CheckIndexes(_plan, [2, 3]));

        Assert.Contains($"'{input}'", e.Message, StringComparison.Ordinal);
    }

    private GraphValue Input(string name) => _graph.Values.Single(v => v.Name == name && v.Kind == GraphValueKind.Input);

    [Fact]
    public void RequireBound_NamesWhatIsMissingOrDifferent()
    {
        Dictionary<string, IComputeWeight> weights = new() { ["token_embd"] = new FakeWeight(Embedding) },
            wrongWeights = new() { ["token_embd"] = new FakeWeight(Embedding with { Type = TensorType.F16 }) };
        Dictionary<string, IComputeState> states = new() { ["k"] = new FakeState(Keys) },
            wrongStates = new() { ["k"] = new FakeState(Keys with { Rows = 21 }) };

        _graph.RequireBound(weights, states);
        foreach (var (w, s) in new[] { ([], states), (wrongWeights, states), (weights, []), (weights, wrongStates) })
        {
            ArgumentException e = Assert.Throws<ArgumentException>(() => _graph.RequireBound(w, s));
            Assert.Contains(s == states ? "'token_embd'" : "'k'", e.Message, StringComparison.Ordinal);
        }
    }
}
