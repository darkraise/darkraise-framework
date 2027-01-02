using Darkraise.Inference.Compute;

namespace Darkraise.Tests.Inference.Compute;

public sealed class GraphBuilderTests
{
    private readonly GraphBuilder _builder = new();
    private readonly GraphAxis _rows;
    private readonly GraphAxis _others;
    private readonly GraphValue _x;

    public GraphBuilderTests()
    {
        _rows = _builder.Axis("rows", 4);
        _others = _builder.Axis("others", 6);
        _x = _builder.Input("x", TensorType.F32, _rows, 8);
    }

    [Fact]
    public void Build_KeepsNodesValuesAndRequestsInTheirOrder()
    {
        GraphValue ids = _builder.Input("ids", TensorType.I32, _rows, 1);
        GraphValue ranges = _builder.Input("ranges", TensorType.I32, _rows, 2);
        GraphValue table = _builder.Input("table", TensorType.I32, _others, 1);
        WeightRequest embedding = new("token_embd", TensorType.I8Row, 100, 8),
            fused = new("qkv", TensorType.F32, 24, 8),
            one = new("one", TensorType.F32, 1, 8);
        StateRequest keys = new("k", TensorType.F32, 50, 8),
            values = new("v", TensorType.F16, 50, 8);

        GraphValue x = _builder.GetRows("token_embd", _builder.Weight(embedding), ids, 2);
        x = _builder.Add("positions", x, _builder.GetRows("position", _builder.Constant("sin", 8, new float[80]), ids));
        GraphValue qkv = _builder.Product("qkv", x, _builder.Weight(fused));
        _builder.StoreRows("k", _builder.State(keys), _builder.Slice("k", qkv, 8, 8), ids);
        _builder.StoreRows("v", _builder.State(values), _builder.Slice("v", qkv, 16, 8), ids);
        GraphValue q = _builder.Slice("q", qkv, 0, 8);
        GraphValue attended = _builder.Attention(
            "attn",
            q,
            _builder.State(keys),
            _builder.State(values),
            ranges,
            table,
            4,
            4,
            2,
            0.5f
        );
        GraphValue normal = _builder.AddNormalize("norm", x, attended, _builder.Weight(one), _builder.Weight(one), 1e-5f);
        GraphValue last = _builder.SelectRows("last", normal, table);
        GraphValue logits = _builder.Product("output", last, _builder.Weight(embedding), null, Activation.Gelu);
        _builder.Output(logits);
        _builder.Output(logits);
        ComputeGraph graph = _builder.Build();

        Assert.Equal([embedding, fused, one], graph.Weights);
        Assert.Equal([keys, values], graph.States);
        Assert.Equal(
            ["GetRows", "GetRows", "Add", "Product", "Slice", "StoreRows", "Slice", "StoreRows", "Slice", "Attention"],
            graph.Nodes.Take(10).Select(n => n.GetType().Name)
        );
        Assert.Equal(["norm", "last", "output"], graph.Nodes.Skip(10).Select(n => n.Name));
        Assert.Equal([logits], graph.Outputs);
        Assert.Equal((_others, 6, 100, TensorType.F32), (logits.Axis, logits.Rows, logits.Columns, logits.Type));
        for (int i = 0; i < graph.Values.Count; i++)
            Assert.Equal(i, graph.Values[i].Index);
        foreach (GraphNode node in graph.Nodes)
            Assert.All(node.Operands, operand => Assert.Same(operand, graph.Values[operand.Index]));

        Assert.Equal(100 * 12, embedding.Bytes);
        Assert.Equal(50 * 16, values.Bytes);
        Assert.Equal(144L * 3 * 2, new WeightRequest("w", TensorType.Q4_K, 3, 512).Bytes);
        Assert.Equal(62_779L * 65_536 * 4, new WeightRequest("w", TensorType.F32, 62_779, 65_536).Bytes);
    }

    [Fact]
    public void Attention_TakesKeysOfTheSameRunAndSharedHeads()
    {
        GraphValue ranges = _builder.Input("ranges", TensorType.I32, _rows, 2);
        GraphValue keys = _builder.Product("k", _x, _builder.Weight(new("k", TensorType.F32, 4, 8)));

        GraphValue result = _builder.Attention("attn", _x, keys, keys, ranges, null, 4, 2, 2, 1);

        Assert.Equal((_rows, 8), (result.Axis, result.Columns));
    }

    [Fact]
    public void WrongShapesAndTypes_AreRefusedWithTheNodesName()
    {
        GraphValue ids = _builder.Input("ids", TensorType.I32, _rows, 1),
            otherIds = _builder.Input("other ids", TensorType.I32, _others, 1),
            ranges = _builder.Input("ranges", TensorType.I32, _rows, 2),
            otherRanges = _builder.Input("other ranges", TensorType.I32, _others, 2),
            narrow = _builder.Input("narrow", TensorType.F32, _rows, 7),
            other = _builder.Input("other", TensorType.F32, _others, 8),
            inputs = _builder.Input("inputs", TensorType.F32, _rows, 24);
        GraphValue square = _builder.Weight(new("square", TensorType.F32, 8, 8)),
            wide = _builder.Weight(new("wide", TensorType.F32, 8, 9)),
            row = _builder.Weight(new("row", TensorType.F32, 1, 8)),
            half = _builder.Weight(new("half", TensorType.F16, 1, 8));
        GraphValue state = _builder.State(new("k", TensorType.F32, 50, 8)),
            shorter = _builder.State(new("v", TensorType.F32, 49, 8)),
            narrowState = _builder.State(new("n", TensorType.F32, 50, 7));
        GraphValue constant = _builder.Constant("c", 8, new float[8]);
        GraphValue y = _builder.Add("y", _x, _x);
        GraphBuilder foreign = new();
        GraphValue stranger = foreign.Input("stranger", TensorType.F32, foreign.Axis("rows", 4), 8);

        GraphValue taps = _builder.Weight(new("taps", TensorType.F32, 8, 4)),
            one = _builder.Weight(new("one tap", TensorType.F32, 8, 1)),
            halfTaps = _builder.Weight(new("half taps", TensorType.F16, 8, 4)),
            cells = _builder.State(new("cells", TensorType.F32, 5, 24)),
            halfCells = _builder.State(new("half cells", TensorType.F16, 5, 24)),
            taken = _builder.State(new("taken", TensorType.F32, 5, 24)),
            matrices = _builder.State(new("matrices", TensorType.F32, 5, 16)),
            runs = _builder.Input("runs", TensorType.I32, _others, 4),
            gates = _builder.Slice("gates", _x, 0, 4);
        _builder.Convolve("first", _x, taps, taken, runs);

        (string Start, string Reason, Action Record)[] wrong =
        [
            ("GetRows 'n'", "I32 input with 1 columns", () => _builder.GetRows("n", square, _x)),
            ("GetRows 'n'", "I32 input with 1 columns", () => _builder.GetRows("n", square, ranges)),
            ("GetRows 'n'", "a weight or a constant", () => _builder.GetRows("n", state, ids)),
            ("GetRows 'n'", "scale is", () => _builder.GetRows("n", square, ids, float.NaN)),
            ("Product 'n'", "x has 8 columns, but the weight wide has 9", () => _builder.Product("n", _x, wide)),
            ("Product 'n'", "x must be an F32 input or a result", () => _builder.Product("n", ids, square)),
            ("Product 'n'", "x must be an F32 input or a result", () => _builder.Product("n", state, square)),
            ("Product 'n'", "weight must be a weight", () => _builder.Product("n", _x, constant)),
            ("Product 'n'", "bias must be one F32 row of 8", () => _builder.Product("n", _x, square, half)),
            ("Product 'n'", "bias must be one F32 row of 1", () => _builder.Product("n", _x, row, row)),
            ("Product 'n'", "activation 9", () => _builder.Product("n", _x, square, null, (Activation)9)),
            ("Product 'n'", "x is of another graph", () => _builder.Product("n", stranger, square)),
            ("AddNormalize 'n'", "8 and 7 columns", () => _builder.AddNormalize("n", _x, narrow, row, row, 1)),
            ("AddNormalize 'n'", "others", () => _builder.AddNormalize("n", _x, other, row, row, 1)),
            ("AddNormalize 'n'", "gamma", () => _builder.AddNormalize("n", _x, y, square, row, 1)),
            ("AddNormalize 'n'", "beta", () => _builder.AddNormalize("n", _x, y, row, half, 1)),
            ("AddNormalize 'n'", "epsilon", () => _builder.AddNormalize("n", _x, y, row, row, 0)),
            ("Normalize 'n'", "no multiple of 3", () => _builder.Normalize("n", _x, row, 1, 3)),
            ("Normalize 'n'", "no multiple of 0", () => _builder.Normalize("n", _x, row, 1, 0)),
            ("Normalize 'n'", "weight must be one F32 row of 4", () => _builder.Normalize("n", _x, row, 1, 4)),
            ("Normalize 'n'", "weight must be one F32 row of 8", () => _builder.Normalize("n", _x, half, 1, 8)),
            ("Normalize 'n'", "epsilon", () => _builder.Normalize("n", _x, row, float.NaN, 8)),
            ("Multiply 'n'", "8 and 7 columns", () => _builder.Multiply("n", _x, narrow)),
            ("Multiply 'n'", "others[6]", () => _builder.Multiply("n", _x, other)),
            ("Unary 'n'", "x must be an F32 input or a result", () => _builder.Unary("n", ids, UnaryKind.Tanh)),
            ("Unary 'n'", "function 9", () => _builder.Unary("n", _x, (UnaryKind)9)),
            ("Rotate 'n'", "positions has the rows others[6]", () => _builder.Rotate("n", _x, otherIds, constant, 8)),
            ("Rotate 'n'", "positions must be", () => _builder.Rotate("n", _x, ranges, constant, 8)),
            ("Rotate 'n'", "no heads of 3", () => _builder.Rotate("n", _x, ids, constant, 3)),
            ("Rotate 'n'", "no heads of 1", () => _builder.Rotate("n", _x, ids, constant, 1)),
            ("Rotate 'n'", "no heads of 6", () => _builder.Rotate("n", _x, ids, constant, 6)),
            ("Rotate 'n'", "no heads of 0", () => _builder.Rotate("n", _x, ids, constant, 0)),
            ("Rotate 'n'", "frequencies must be one F32 row of 4", () => _builder.Rotate("n", _x, ids, constant, 8)),
            ("Rotate 'n'", "magnitude", () => _builder.Rotate("n", _x, ids, _builder.Constant("f", 4, new float[4]), 8, 0)),
            ("Rotate 'n'", "3 columns of a head of 8", () => Turn(3, 1)),
            ("Rotate 'n'", "0 columns of a head of 8", () => Turn(0, 1)),
            ("Rotate 'n'", "10 columns of a head of 8", () => Turn(10, 5)),
            ("Rotate 'n'", "frequencies must be one F32 row of 2", () => Turn(4, 4)),
            ("Convolve 'n'", "weight must be F32 with 8 rows", () => Convolve(weight: row)),
            ("Convolve 'n'", "weight must be F32 with 8 rows", () => Convolve(weight: one)),
            ("Convolve 'n'", "weight must be F32 with 8 rows", () => Convolve(weight: halfTaps)),
            ("Convolve 'n'", "weight must be a weight", () => Convolve(weight: constant)),
            ("Convolve 'n'", "F32 state of 24 columns", () => Convolve(state: state)),
            ("Convolve 'n'", "F32 state of 24 columns", () => Convolve(state: halfCells)),
            ("Convolve 'n'", "F32 state of 24 columns", () => Convolve(state: _x)),
            ("Convolve 'n'", "runs must be an I32 input with 4", () => Convolve(runs: ranges)),
            ("Convolve 'n'", "cells of taken are written by 'first' already", () => Convolve(state: taken)),
            ("DeltaRule 'n'", "3 heads of values with 2 columns cannot share 2", () => Learn(keyHeads: 2, valueHeads: 3)),
            ("DeltaRule 'n'", "cannot share 0", () => Learn(keyHeads: 0)),
            ("DeltaRule 'n'", "with 0 columns", () => Learn(width: 0)),
            ("DeltaRule 'n'", "sharing 2", () => Learn(sharing: (HeadSharing)2)),
            ("DeltaRule 'n'", "q has 8 columns, not 4294967296", () => Learn(keyHeads: 65536, valueHeads: 65536, width: 65536)),
            ("DeltaRule 'n'", "q has 7 columns, not 8", () => Learn(q: narrow)),
            ("DeltaRule 'n'", "k has the rows others[6]", () => Learn(k: other)),
            ("DeltaRule 'n'", "v has 7 columns, not 8", () => Learn(v: narrow)),
            ("DeltaRule 'n'", "write has 8 columns, not 4", () => Learn(write: _x)),
            ("DeltaRule 'n'", "decay must be an F32 input or a result", () => Learn(decay: ids)),
            ("DeltaRule 'n'", "rates must be one F32 row of 4", () => Learn(rates: constant)),
            ("DeltaRule 'n'", "F32 state of 16 columns", () => Learn(state: state)),
            ("DeltaRule 'n'", "runs must be an I32 input with 4", () => Learn(runs: ids)),
            ("Add 'n'", "8 and 7 columns", () => _builder.Add("n", _x, narrow)),
            ("Add 'n'", "others[6]", () => _builder.Add("n", _x, other)),
            ("Slice 'n'", "8 columns from 1 on", () => _builder.Slice("n", _x, 1, 8)),
            ("Slice 'n'", "2147483647 columns from 1 on", () => _builder.Slice("n", _x, 1, int.MaxValue)),
            ("Slice 'n'", "0 columns", () => _builder.Slice("n", _x, 0, 0)),
            ("SelectRows 'n'", "indexes must be", () => _builder.SelectRows("n", _x, ranges)),
            ("SelectLargest 'n'", "x must be an F32 input or a result", () => _builder.SelectLargest("n", ids, 0, 1)),
            ("SelectLargest 'n'", "6 numbers behind the first 3", () => _builder.SelectLargest("n", _x, 3, 6)),
            ("SelectLargest 'n'", "2147483647 numbers", () => _builder.SelectLargest("n", _x, 1, int.MaxValue)),
            ("SelectLargest 'n'", "0 numbers", () => _builder.SelectLargest("n", _x, 0, 0)),
            ("SelectLargest 'n'", "the first -1", () => _builder.SelectLargest("n", _x, -1, 2)),
            ("StoreRows 'n'", "only a state", () => _builder.StoreRows("n", square, _x, ids)),
            ("StoreRows 'n'", "the state n has 7", () => _builder.StoreRows("n", narrowState, _x, ids)),
            ("StoreRows 'n'", "cells of taken are written by 'first' already", () => _builder.StoreRows("n", taken, inputs, ids)),
            ("StoreRows 'n'", "targets has the rows others[6]", () => _builder.StoreRows("n", state, _x, otherIds)),
            ("Attention 'n'", "ranges has the rows others[6]", () => Attend(ranges: otherRanges)),
            ("Attention 'n'", "ranges must be an I32 input with 2", () => Attend(ranges: ids)),
            ("Attention 'n'", "table must be", () => Attend(table: ranges)),
            ("Attention 'n'", "origins must be an I32 input with 1", () => Attend(origins: ranges)),
            ("Attention 'n'", "origins has the rows others[6]", () => Attend(origins: otherIds)),
            ("Attention 'n'", "origins beside a table", () => Attend(table: otherIds, origins: ids)),
            ("Attention 'n'", "keys must be a state or a result", () => Attend(keys: square)),
            ("Attention 'n'", "keys must be a state or a result", () => Attend(keys: _x)),
            ("Attention 'n'", "the keys have 7 columns", () => Attend(keys: narrowState)),
            ("Attention 'n'", "but the keys are", () => Attend(values: shorter)),
            ("Attention 'n'", "but the keys are", () => Attend(values: y)),
            ("Attention 'n'", "cannot share", () => Attend(heads: 4, keyValueHeads: 3)),
            ("Attention 'n'", "cannot share", () => Attend(heads: 0)),
            ("Attention 'n'", "q has 8 columns", () => Attend(heads: 2, keyValueHeads: 2)),
            ("Attention 'n'", "q has 8 columns", () => Attend(heads: 65536, keyValueHeads: 65536, headWidth: 65536)),
            ("Attention 'n'", "scale", () => Attend(scale: float.PositiveInfinity)),
        ];

        foreach ((string start, string reason, Action record) in wrong)
        {
            ArgumentException e = Assert.Throws<ArgumentException>(record);
            Assert.StartsWith(start, e.Message, StringComparison.Ordinal);
            Assert.Contains(reason, e.Message, StringComparison.Ordinal);
        }

        _builder.Output(y);
        Assert.Equal(["y", "gates", "first"], _builder.Build().Nodes.Select(n => n.Name));

        void Turn(int columns, int pairs) =>
            _builder.Rotate("n", _x, ids, _builder.Constant("f", pairs, new float[pairs]), 8, turnedWidth: columns);

        void Convolve(GraphValue? weight = null, GraphValue? state = null, GraphValue? runs = null) =>
            _builder.Convolve("n", _x, weight ?? taps, state ?? cells, runs ?? Runs());

        void Learn(
            GraphValue? q = null,
            GraphValue? k = null,
            GraphValue? v = null,
            GraphValue? write = null,
            GraphValue? decay = null,
            GraphValue? rates = null,
            GraphValue? state = null,
            GraphValue? runs = null,
            int keyHeads = 4,
            int valueHeads = 4,
            int width = 2,
            HeadSharing sharing = HeadSharing.Neighbours
        ) =>
            _builder.DeltaRule(
                "n",
                q ?? _x,
                k ?? _x,
                v ?? _x,
                write ?? gates,
                decay ?? gates,
                rates ?? _builder.Constant("rates", 4, new float[4]),
                state ?? matrices,
                runs ?? Runs(),
                keyHeads,
                valueHeads,
                width,
                sharing
            );

        GraphValue Runs() => _builder.Input("runs", TensorType.I32, _others, 4);

        void Attend(
            GraphValue? keys = null,
            GraphValue? values = null,
            GraphValue? ranges = null,
            GraphValue? table = null,
            int heads = 4,
            int keyValueHeads = 4,
            int headWidth = 2,
            float scale = 1,
            GraphValue? origins = null
        ) =>
            _builder.Attention(
                "n",
                _x,
                keys ?? state,
                values ?? state,
                ranges ?? Ranges(),
                table,
                heads,
                keyValueHeads,
                headWidth,
                scale,
                origins
            );

        GraphValue Ranges() => _builder.Input("ranges", TensorType.I32, _rows, 2);
    }

    [Fact]
    public void WrongValues_AreRefusedWithTheirName()
    {
        GraphAxis foreign = new GraphBuilder().Axis("foreign", 4);
        _builder.Weight(new("w", TensorType.F32, 8, 8));
        Action[] wrong =
        [
            () => _builder.Axis("w", 0),
            () => _builder.Input("w", TensorType.F16, _rows, 8),
            () => _builder.Input("w", TensorType.F32, _rows, 0),
            () => _builder.Input("w", TensorType.F32, foreign, 8),
            () => _builder.Input("w", TensorType.F32, _rows, int.MaxValue),
            () => _builder.Constant("w", 8, new float[12]),
            () => _builder.Constant("w", 8, default),
            () => _builder.Weight(new("w", TensorType.I32, 8, 8)),
            () => _builder.Weight(new("w", TensorType.F16, 8, 8)),
            () => _builder.Weight(new("w", TensorType.F32, 8, 9)),
            () => _builder.Weight(new("w", TensorType.Q4_K, 8, 300)),
            () => _builder.Weight(new("w", TensorType.F32, -1, 8)),
            () => _builder.State(new("w", TensorType.I8Row, 8, 8)),
            () => _builder.Output(_builder.Weight(new("w", TensorType.F32, 8, 8))),
        ];

        Assert.All(wrong, make => Assert.Contains("w", Assert.Throws<ArgumentException>(make).Message, StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => _builder.Build());
    }
}
