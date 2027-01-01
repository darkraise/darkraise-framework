using Darkraise.Inference.Compute;
using Darkraise.Tests.Inference.Cpu;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Compute;

/// <summary>Some rows of a text that lies in a slot.</summary>
internal readonly record struct WindowedPiece(int Text, int Slot, int First, int Count);

/// <summary>
/// Attention through a window that moves through texts, run by a backend and by <see cref="PlainMachine"/>. Each text has the same
/// keys, values and queries in every slot. The rows of text 1 also see what lies behind them.
/// </summary>
internal sealed class WindowedTexts : IDisposable
{
    internal const int Heads = 4;
    private const int KeyValueHeads = 2;
    private const int Texts = 4;
    private const int Length = 150;

    // The slots begin at other remainders by 16.
    private const int SlotRows = 211;
    private const int MostRows = 64;

    private readonly int _slots;
    private readonly int _window;
    private readonly int _columns;
    private readonly float[][] _queries;
    private readonly PlainMachine _plain = new();
    private readonly ComputeGraph _graph;
    private readonly Dictionary<string, IComputeState> _states = [];
    private readonly GraphAxis _rows;
    private readonly GraphValue _q;
    private readonly GraphValue _ranges;
    private readonly GraphValue _origins;
    private readonly GraphValue _seen;

    internal WindowedTexts(IComputeBackend backend, TensorType type, int width, int window = 37, int slots = 24)
    {
        Random random = new(7);
        _slots = slots;
        _window = window;
        _columns = KeyValueHeads * width;
        _queries = [.. Enumerable.Range(0, Texts).Select(_ => Numbers(Length * Heads * width))];

        GraphBuilder builder = new();
        _rows = builder.Axis("rows", MostRows);
        _q = builder.Input("q", TensorType.F32, _rows, Heads * width);
        _ranges = builder.Input("ranges", TensorType.I32, _rows, 2);
        _origins = builder.Input("origins", TensorType.I32, _rows, 1);
        GraphValue keys = State("k"),
            values = State("v");
        float scale = 1 / MathF.Sqrt(width);
        _seen = builder.Attention("a", _q, keys, values, _ranges, null, Heads, KeyValueHeads, width, scale, _origins);
        builder.Output(_seen);
        _graph = builder.Build();
        Store("k");
        Store("v");
        Plan = backend.Compile(_graph, new Dictionary<string, IComputeWeight>(), _states);

        float[] Numbers(int count) => [.. Enumerable.Range(0, count).Select(_ => random.NextSingle() * 4 - 2)];

        GraphValue State(string name)
        {
            StateRequest request = new(name, type, slots * SlotRows, _columns);
            _plain.States.Add(name, new float[request.Rows * _columns]);
            _states.Add(name, backend.CreateState(request));
            return builder.State(request);
        }

        // Text 2 is in slot 2, 6, 10 and so on.
        void Store(string name)
        {
            float[][] texts = [.. Enumerable.Range(0, Texts).Select(_ => Numbers(SlotRows * _columns))];
            GraphBuilder storing = new();
            GraphAxis rows = storing.Axis("rows", SlotRows);
            GraphValue x = storing.Input("x", TensorType.F32, rows, _columns),
                targets = storing.Input("targets", TensorType.I32, rows, 1);
            storing.StoreRows(name, storing.State(_states[name].Request), x, targets);
            ComputeGraph graph = storing.Build();
            using IComputePlan plan = backend.Compile(graph, new Dictionary<string, IComputeWeight>(), _states);
            for (int slot = 0; slot < slots; slot++)
            {
                float[] numbers = texts[slot % Texts];
                int[] places = [.. Enumerable.Range(slot * SlotRows, SlotRows)];
                _plain.Set(x, numbers);
                _plain.Set(targets, places);
                _plain.Run(graph);
                numbers.CopyTo(plan.Floats(x));
                places.CopyTo(plan.Integers(targets));
                plan.Run([new AxisCount(rows, SlotRows)], TestContext.Current.CancellationToken);
            }
        }
    }

    internal IComputePlan Plan { get; }

    internal int Columns => _q.Columns;

    /// <summary>Runs the pieces in one step.</summary>
    /// <returns>The rows that the backend gave, which are near to those of the plain loops.</returns>
    internal float[] Run(params WindowedPiece[] pieces)
    {
        List<float> queries = [];
        List<int> ranges = [],
            origins = [];
        foreach ((int text, int slot, int first, int count) in pieces)
        {
            Assert.Equal(text, slot % Texts);
            Assert.InRange(slot, 0, _slots - 1);
            queries.AddRange(_queries[text].AsSpan(first * Columns, count * Columns));
            for (int row = first; row < first + count; row++)
            {
                int start = Math.Max(0, row + 1 - _window),
                    end = text == 1 ? Math.Min(Length, row + _window) : row + 1;
                ranges.AddRange([slot * SlotRows + start, end - start]);
                origins.Add(slot * SlotRows);
            }
        }

        _plain.Set(_q, [.. queries]);
        _plain.Set(_ranges, [.. ranges]);
        _plain.Set(_origins, [.. origins]);
        queries.CopyTo(Plan.Floats(_q));
        ranges.CopyTo(Plan.Integers(_ranges));
        origins.CopyTo(Plan.Integers(_origins));
        _plain.Run(_graph);
        Plan.Run([new AxisCount(_rows, origins.Count)], TestContext.Current.CancellationToken);
        float[] actual = Plan.Read(_seen).ToArray();
        Assert.InRange(EncoderCorpus.Distance(actual, _plain.Read(_seen), Columns), 0, 1e-3f);
        return actual;
    }

    /// <summary>
    /// Runs a step of long pieces and single rows, and requires that each row has the same bits alone, and in another slot.
    /// </summary>
    /// <param name="afterStep">What is checked behind the step, with its number of rows.</param>
    internal void RequireSameBits(Action<int>? afterStep = null)
    {
        WindowedPiece[] near = [new(0, 0, 61, 33), new(3, 3, 149, 1), new(2, 2, 12, 1), new(1, 1, 0, 26)];
        WindowedPiece[] far = [.. near.Select((piece, i) => piece with { Slot = piece.Slot + _slots - 4 * (i + 1) })];
        float[] together = Run(near);
        Assert.True(together.Distinct().Count() > together.Length * 0.9);
        afterStep?.Invoke(near.Sum(piece => piece.Count));
        Assert.True(together.AsSpan().SequenceEqual(Run(far)), "a step in far slots");
        afterStep?.Invoke(near.Sum(piece => piece.Count));
        int place = 0;
        for (int i = 0; i < near.Length; i++)
        {
            Assert.True(Rows(place, near[i].Count).SequenceEqual(Run(far[i])), $"piece {i} alone");
            for (int row = 0; row < near[i].Count; row++, place++)
            {
                foreach (WindowedPiece piece in new[] { near[i], far[i] })
                    Assert.True(
                        Rows(place, 1).SequenceEqual(Run(piece with { First = piece.First + row, Count = 1 })),
                        $"row {row} of piece {i} alone in slot {piece.Slot}"
                    );
            }
        }

        ReadOnlySpan<float> Rows(int first, int count) => together.AsSpan(first * Columns, count * Columns);
    }

    public void Dispose()
    {
        Plan.Dispose();
        foreach (IComputeState state in _states.Values)
            state.Dispose();
    }
}
