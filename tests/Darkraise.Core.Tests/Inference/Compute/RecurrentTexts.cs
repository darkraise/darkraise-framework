using Darkraise.Inference.Compute;
using Darkraise.Tests.Inference.Cpu;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Compute;

/// <summary>Some rows of a text in a step: the cell with what was before them, or -1, and the cell for what is behind them.</summary>
internal readonly record struct RecurrentPiece(int Text, int First, int Count, int Source, int Target);

/// <summary>The sizes of a recurrent layer.</summary>
internal readonly record struct RecurrentShape(int KeyHeads, int ValueHeads, int Width, int Taps, HeadSharing Sharing)
{
    internal int KeyColumns => KeyHeads * Width;

    internal int ValueColumns => ValueHeads * Width;

    internal int Channels => 2 * KeyColumns + ValueColumns;

    public override string ToString() => $"{KeyHeads} and {ValueHeads} heads of {Width}, {Taps} taps, {Sharing}";
}

/// <summary>
/// A layer that keeps something of each text, run by a backend and by <see cref="PlainMachine"/>: a convolution, then a delta rule
/// over its parts.
/// </summary>
internal sealed class RecurrentTexts : IDisposable
{
    internal const int Length = 64;
    private const int Texts = 4;
    private const int Cells = 9;
    private const int MostRows = 130;

    private readonly RecurrentShape _shape;
    private readonly float _tolerance;
    private readonly Func<IComputeState, float[]> _read;
    private readonly float[][] _texts;
    private readonly PlainMachine _plain = new();
    private readonly ComputeGraph _graph;
    private readonly Dictionary<string, IComputeState> _states = [];
    private readonly GraphAxis _rows;
    private readonly GraphAxis _runCount;
    private readonly GraphValue _x;
    private readonly GraphValue _runs;

    /// <param name="backend">What is tested.</param>
    /// <param name="shape">The sizes.</param>
    /// <param name="tolerance">How far a number may be off, in parts of the largest one of its row.</param>
    /// <param name="read">Gives all numbers of a state.</param>
    internal RecurrentTexts(IComputeBackend backend, RecurrentShape shape, float tolerance, Func<IComputeState, float[]> read)
    {
        Random random = new(11);
        (_shape, _tolerance, _read) = (shape, tolerance, read);
        int channels = shape.Channels,
            heads = shape.ValueHeads,
            width = shape.Width,
            columns = channels + 2 * (heads + 3 & -4);
        // The softplus of some of the last columns is nearly zero.
        int decayed = columns - (heads + 3 & -4);
        _texts =
        [
            .. Enumerable
                .Range(0, Texts)
                .Select(_ => Numbers(Length * columns, 2).Select((x, i) => i % columns < decayed ? x : 8 * x).ToArray()),
        ];

        GraphBuilder builder = new();
        _rows = builder.Axis("rows", MostRows);
        _runCount = builder.Axis("texts", 6);
        _x = builder.Input("x", TensorType.F32, _rows, columns);
        _runs = builder.Input("runs", TensorType.I32, _runCount, 4);
        var weight = TestWeight.Random("taps", TensorType.F32, channels, shape.Taps, random);
        _plain.Weights.Add("taps", weight);
        GraphValue convolved = builder.Convolve(
            "convolved",
            builder.Slice("mixed", _x, 0, channels),
            builder.Weight(weight.Request),
            State("inputs", (shape.Taps - 1) * channels),
            _runs
        );
        builder.Output(convolved);
        GraphValue bent = builder.Unary("bent", convolved, UnaryKind.Swish);
        // The norms of a head's length, the one of queries divided by the root of its width too.
        GraphValue q = Normalized("q", 0, 1f / width),
            k = Normalized("k", shape.KeyColumns, 1 / MathF.Sqrt(width)),
            write = builder.Unary("write", builder.Slice("write", _x, channels, heads), UnaryKind.Sigmoid);
        // What is forgotten in a row reaches from nearly nothing to nearly all.
        GraphValue rates = builder.Constant(
            "rates",
            heads,
            Enumerable.Range(0, heads).Select(i => -MathF.Exp(i % 5 - 3f)).ToArray()
        );
        builder.Output(
            builder.DeltaRule(
                "learned",
                q,
                k,
                builder.Slice("v", bent, 2 * shape.KeyColumns, shape.ValueColumns),
                write,
                builder.Slice("decay", _x, decayed, heads),
                rates,
                State("matrices", heads * width * width),
                _runs,
                shape.KeyHeads,
                heads,
                width,
                shape.Sharing
            )
        );
        _graph = builder.Build();
        Plan = backend.Compile(
            _graph,
            new Dictionary<string, IComputeWeight> { ["taps"] = backend.LoadWeight(weight.Request, weight) },
            _states
        );

        float[] Numbers(int count, float range) =>
            [.. Enumerable.Range(0, count).Select(_ => (random.NextSingle() * 2 - 1) * range)];

        GraphValue State(string name, int numbers)
        {
            StateRequest request = new(name, TensorType.F32, Cells, numbers);
            _plain.States.Add(name, new float[Cells * numbers]);
            _states.Add(name, backend.CreateState(request));
            return builder.State(request);
        }

        GraphValue Normalized(string name, int start, float scale) =>
            builder.Normalize(
                name,
                builder.Slice(name, bent, start, shape.KeyColumns),
                builder.Constant(name, width, Enumerable.Repeat(scale, width).ToArray()),
                1e-6f / width,
                width
            );
    }

    internal IComputePlan Plan { get; }

    /// <summary>Runs the pieces in one step.</summary>
    /// <param name="comparesWithPlain">Whether the plain loops run too, which are slow. They then have to know the cells.</param>
    /// <param name="pieces">The pieces.</param>
    /// <returns>For each piece the numbers of all its results.</returns>
    internal float[][] Run(bool comparesWithPlain, params RecurrentPiece[] pieces)
    {
        float[] x = [.. pieces.SelectMany(piece => RowsOf(_texts[piece.Text], piece.First, piece.Count))];
        int[] runs = Runs(pieces);
        x.CopyTo(Plan.Floats(_x));
        runs.CopyTo(Plan.Integers(_runs));
        int rows = pieces.Sum(piece => piece.Count);
        Plan.Run([new AxisCount(_rows, rows), new AxisCount(_runCount, pieces.Length)], TestContext.Current.CancellationToken);
        if (comparesWithPlain)
        {
            _plain.Set(_x, x);
            _plain.Set(_runs, runs);
            _plain.Run(_graph);
            foreach (GraphValue output in _graph.Outputs)
            {
                float off = EncoderCorpus.Distance(Plan.Read(output), _plain.Read(output), output.Columns);
                Assert.True(off <= _tolerance, $"{output.Name} of {_shape} is {off} off");
            }
        }

        List<float[]> results = [];
        int first = 0;
        foreach (RecurrentPiece piece in pieces)
        {
            results.Add([
                .. _graph.Outputs.SelectMany(output => RowsOf(Plan.Read(output).ToArray(), first, piece.Count, output.Columns)),
            ]);
            first += piece.Count;
        }

        return [.. results];
    }

    /// <summary>Requires that a text has the same bits however its rows are cut, and whatever stands beside them.</summary>
    internal void RequireSameBits()
    {
        float[] whole = Run(comparesWithPlain: true, new RecurrentPiece(0, 0, Length, -1, 0))[0];
        float[][] end = Cell(0);
        Assert.True(whole.Distinct().Count() > whole.Length * 0.9);
        for (int cut = 1; cut < Length; cut++)
        {
            float[] before = Run(false, new RecurrentPiece(0, 0, cut, -1, 1))[0];
            float[][] kept = Cell(1);
            float[] behind = Run(false, new RecurrentPiece(0, cut, Length - cut, 1, 2))[0];
            RequireWhole([before, behind], cut, $"cut at {cut}");
            RequireEqual(kept, Cell(1), $"the cell that was read, cut at {cut}");
            RequireEqual(end, Cell(2), $"the last cell, cut at {cut}");
        }

        // Row after row, in two cells that take turns.
        List<float[]> rows = [];
        for (int row = 0; row < Length; row++)
            rows.Add(Run(false, new RecurrentPiece(0, row, 1, row == 0 ? -1 : 3 + row % 2, 4 - row % 2))[0]);
        RequireWhole([.. rows], 1, "row after row");
        RequireEqual(end, Cell(4 - (Length - 1) % 2), "the last cell, row after row");

        // The others begin, go on, or are forked from the same cell. The plain loops have seen no cell but those of this step.
        float[] first = Run(true, new(1, 0, 23, -1, 5), new(0, 0, 10, -1, 6), new(2, 0, 1, -1, 7))[1];
        float[][] readCells = [.. Cell(5), .. Cell(6)];
        float[] second = Run(true, new(2, 1, 2, 7, 8), new(1, 23, 41, 5, 0), new(0, 10, 54, 6, 1), new(3, 9, 30, 6, 2))[2];
        RequireWhole([first, second], 10, "among three others");
        RequireEqual(end, Cell(1), "the last cell, among three others");
        RequireEqual(readCells, [.. Cell(5), .. Cell(6)], "the cells that were read by others");

        // A cut text comes as the pieces of all its results, each with some of their rows.
        void RequireWhole(float[][] pieces, int firstCount, string what)
        {
            List<float> joined = [];
            int start = 0;
            foreach (GraphValue output in _graph.Outputs)
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    int count =
                        pieces.Length > 2 ? 1
                        : i == 0 ? firstCount
                        : Length - firstCount;
                    joined.AddRange(pieces[i].AsSpan(start * count, count * output.Columns));
                }

                start += output.Columns;
            }

            Assert.True(whole.AsSpan().SequenceEqual(joined.ToArray()), $"{_shape}, {what}");
        }

        void RequireEqual(float[][] expected, float[][] actual, string what)
        {
            for (int i = 0; i < expected.Length; i++)
                Assert.True(expected[i].AsSpan().SequenceEqual(actual[i]), $"{_shape}, {what}");
        }
    }

    /// <summary>Requires that wrong runs are refused and leave every cell as it was.</summary>
    internal void RequireRefusals()
    {
        Run(false, new RecurrentPiece(0, 0, 5, -1, 0), new RecurrentPiece(1, 0, 4, -1, 1));
        float[][] before = [.. _states.Values.Select(_read)];
        // With 10 rows each.
        (string Reason, int[] Runs)[] wrong =
        [
            ("Run 0 of 'runs' has 9 rows from 1 on", [1, 9, -1, 2]),
            ("Run 1 of 'runs' has 6 rows from 4 on", [0, 5, -1, 2, 4, 6, -1, 3]),
            ("Run 1 of 'runs' has 4 rows from 6 on", [0, 5, -1, 2, 6, 4, -1, 3]),
            ("Run 1 of 'runs' has 0 rows", [0, 10, -1, 2, 10, 0, -1, 3]),
            ("Run 0 of 'runs' has -1 rows", [0, -1, -1, 2]),
            ("Run 0 of 'runs' has 11 rows", [0, 11, -1, 2]),
            ("Run 0 of 'runs' has 2147483647 rows", [0, int.MaxValue, -1, 2]),
            ("The runs of 'runs' end at row 9, but there are 10", [0, 9, -1, 2]),
            ("Run 0 of 'runs' reads cell -2", [0, 10, -2, 2]),
            ($"Run 0 of 'runs' reads cell {Cells}", [0, 10, Cells, 2]),
            ("writes cell -1", [0, 10, 0, -1]),
            ($"writes cell {Cells}", [0, 10, 0, Cells]),
            ("Run 0 of 'runs' writes cell 0, which run 0 uses too", [0, 10, 0, 0]),
            ("Run 0 of 'runs' writes cell 1, which run 1 uses too", [0, 5, 0, 1, 5, 5, 1, 2]),
            ("Run 1 of 'runs' writes cell 0, which run 0 uses too", [0, 5, 0, 2, 5, 5, -1, 0]),
            ("Run 1 of 'runs' writes cell 2, which run 0 uses too", [0, 5, -1, 2, 5, 5, -1, 2]),
        ];
        foreach ((string reason, int[] runs) in wrong)
        {
            runs.CopyTo(Plan.Integers(_runs));
            AxisCount[] counts = [new(_rows, 10), new(_runCount, runs.Length / 4)];
            ArgumentException e = Assert.Throws<ArgumentException>(() => Plan.Run(counts, default));
            Assert.Contains(reason, e.Message, StringComparison.Ordinal);
        }

        Assert.Throws<ArgumentException>(() => Plan.Run([new(_rows, 10), new(_runCount, 0)], default));
        Plan.Run([new(_rows, 0), new(_runCount, 0)], default);
        foreach ((float[] expected, IComputeState state) in before.Zip(_states.Values))
            Assert.True(expected.AsSpan().SequenceEqual(_read(state)), state.Request.Name);
    }

    /// <summary>Requires that a run like an earlier one allocates nothing.</summary>
    internal void RequireNoAllocation()
    {
        Run(false, new RecurrentPiece(0, 0, 40, -1, 0), new RecurrentPiece(1, 0, 1, -1, 1));
        long before = 0;
        for (int i = 0; i < 4; i++)
        {
            // In a native program the runtime makes an object of its own at the first call from here.
            if (i == 1)
                before = GC.GetAllocatedBytesForCurrentThread();
            Plan.Run([new(_rows, 41), new(_runCount, 2)], default);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    public void Dispose()
    {
        Plan.Dispose();
        foreach (IComputeState state in _states.Values)
            state.Dispose();
    }

    private static int[] Runs(RecurrentPiece[] pieces)
    {
        List<int> runs = [];
        int first = 0;
        foreach (RecurrentPiece piece in pieces)
        {
            runs.AddRange([first, piece.Count, piece.Source, piece.Target]);
            first += piece.Count;
        }

        return [.. runs];
    }

    // What both states have in a cell.
    private float[][] Cell(int cell) =>
        [.. _states.Values.Select(state => RowsOf(_read(state), cell, 1, state.Request.Columns).ToArray())];

    private ArraySegment<float> RowsOf(float[] numbers, int first, int count, int? columns = null)
    {
        int row = columns ?? _x.Columns;
        return new(numbers, first * row, count * row);
    }
}
