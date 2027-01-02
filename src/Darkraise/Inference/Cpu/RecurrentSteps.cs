using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>What a text of a run is about, as the host writes it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct TextRun
{
    internal readonly int First;
    internal readonly int Count;
    internal readonly int Source;
    internal readonly int Target;
}

/// <summary>A convolution over the rows of each text. Every row is made alone, from the rows before it or those in its cell.</summary>
/// <param name="node">The node.</param>
/// <param name="x">The rows.</param>
/// <param name="panels">The panels of the weight.</param>
/// <param name="state">The cells.</param>
/// <param name="runs">The texts.</param>
/// <param name="scratch">Where in the scratch memory there is room for a row of zeros.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class ConvolveStep(
    Convolve node,
    ValuePlace x,
    float* panels,
    ValuePlace state,
    ValuePlace runs,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        int columns = result.Value.Columns;
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Panels = panels,
            Taps = node.Weight.Columns,
            Cells = (float*)plan.At(state),
            CellNumbers = state.Stride,
            Runs = (TextRun*)plan.At(runs),
            Zeros = (float*)plan.At(new ValuePlace(x.Value, scratch, IsScratch: true, columns)),
            Result = (float*)plan.At(result),
            Columns = columns,
            Kernel = plan.Kernels.Convolve,
        };
        new Span<float>(a.Zeros, columns).Clear();
        RunRows(plan, plan.Count(result.Value), columns, &Convolve, &a, &a.Chunks);

        int kept = a.Taps - 1;
        for (TextRun* run = a.Runs; run < a.Runs + plan.Count(runs.Value); run++)
        {
            float* cell = a.Cells + run->Target * a.CellNumbers;
            for (int i = 0; i < kept; i++)
                new ReadOnlySpan<float>(a.RowAt(*run, run->Count - kept + i), columns).CopyTo(
                    new Span<float>(cell + (long)i * columns, columns)
                );
        }
    }

    private static void Convolve(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        float** taps = stackalloc float*[a.Taps];
        int end = a.Chunks.End(chunk);
        TextRun* run = a.Runs;
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            while (i >= run->First + run->Count)
                run++;
            for (int j = 0; j < a.Taps; j++)
                taps[j] = a.RowAt(*run, i - run->First - a.Taps + 1 + j);
            a.Kernel(taps, a.Panels, a.Taps, a.Result + (long)i * a.Columns, a.Columns);
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int Stride;
        internal float* Panels;
        internal int Taps;
        internal float* Cells;
        internal long CellNumbers;
        internal TextRun* Runs;
        internal float* Zeros;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float**, float*, int, float*, int, void> Kernel;

        /// <summary>A row of a text, counted from the first one of its run; those before it are in the cell.</summary>
        internal readonly float* RowAt(TextRun run, int row) =>
            row >= 0 ? X + (run.First + (long)row) * Stride
            : run.Source >= 0 ? Cells + run.Source * CellNumbers + (long)(Taps - 1 + row) * Columns
            : Zeros;
    }
}

/// <summary>
/// The gated delta rule. Nothing of a column of values depends on another one, so the work is cut by text, head and blocks of
/// columns, and each block goes through the rows of its text alone. A cell holds the blocks one after the other.
/// </summary>
/// <param name="node">The node.</param>
/// <param name="q">The queries.</param>
/// <param name="k">The keys.</param>
/// <param name="v">The values.</param>
/// <param name="write">How much is learned.</param>
/// <param name="decay">How much is forgotten.</param>
/// <param name="rates">A number for each head.</param>
/// <param name="state">The cells.</param>
/// <param name="runs">The texts.</param>
/// <param name="scratch">Where in the scratch memory there is room for a number for each row and value head.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class DeltaRuleStep(
    DeltaRule node,
    ValuePlace q,
    ValuePlace k,
    ValuePlace v,
    ValuePlace write,
    ValuePlace decay,
    ValuePlace rates,
    ValuePlace state,
    ValuePlace runs,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    private const int ChunksPerThread = 8;
    private const long LeastWork = 32 * 1024;

    // What one factor costs, in numbers that other steps work through in the same time.
    private const int FactorCost = 32;

    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(result.Value),
            width = node.Width,
            perHead = (width + DeltaRows.MostColumns - 1) / DeltaRows.MostColumns;
        if (rows == 0)
            return;
        Arguments a = new()
        {
            All = new DeltaRows
            {
                Width = width,
                Queries = (float*)plan.At(q),
                QueryStride = q.Stride,
                Keys = (float*)plan.At(k),
                KeyStride = k.Stride,
                Values = (float*)plan.At(v),
                ValueStride = v.Stride,
                Writes = (float*)plan.At(write),
                WriteStride = write.Stride,
                Factors = (float*)plan.At(new ValuePlace(result.Value, scratch, IsScratch: true, node.ValueHeads)),
                FactorStride = node.ValueHeads,
                Result = (float*)plan.At(result),
                ResultStride = result.Stride,
            },
            Decay = (float*)plan.At(decay),
            DecayStride = decay.Stride,
            Rates = (float*)plan.At(rates),
            Cells = (float*)plan.At(state),
            CellNumbers = state.Stride,
            Runs = (TextRun*)plan.At(runs),
            Texts = plan.Count(runs.Value),
            Heads = node.ValueHeads,
            HeadsPerKey = node.Sharing == HeadSharing.Neighbours ? node.ValueHeads / node.KeyHeads : 0,
            KeyHeads = node.KeyHeads,
            BlocksPerHead = perHead,
            Kernel = plan.Kernels.LearnDeltas,
        };
        RunRows(plan, rows, node.ValueHeads * FactorCost, &MakeFactors, &a, &a.Chunks);

        // A unit is a row of a block. A chunk gets the blocks whose first unit it has, so a long text is cut into many and
        // short ones share one.
        long units = (long)rows * node.ValueHeads * perHead,
            leastUnits = LeastWork / ((long)width * DeltaRows.MostColumns * 4) + 1;
        a.UnitsPerChunk = Math.Max(units / ((long)plan.Threads * ChunksPerThread) + 1, leastUnits);
        plan.Team.Run(checked((int)((units + a.UnitsPerChunk - 1) / a.UnitsPerChunk)), plan.Threads, &Learn, &a);
    }

    // exp(rate * softplus(decay)), where the softplus keeps its digits far below zero and cannot pass the numbers above.
    private static void MakeFactors(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* from = a.Decay + (long)i * a.DecayStride,
                to = a.All.Factors + (long)i * a.Heads;
            for (int h = 0; h < a.Heads; h++)
            {
                double x = from[h];
                double softplus = Math.Max(x, 0) + Math.Log(1 + Math.Exp(-Math.Abs(x)));
                to[h] = (float)Math.Exp(a.Rates[h] * softplus);
            }
        }
    }

    private static void Learn(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        long firstUnit = chunk * a.UnitsPerChunk,
            endUnit = firstUnit + a.UnitsPerChunk;
        int blocks = a.Heads * a.BlocksPerHead;
        for (TextRun* run = a.Runs; run < a.Runs + a.Texts; run++)
        {
            long start = (long)run->First * blocks;
            int end = BlockAt(endUnit - start, run->Count, blocks);
            for (int i = BlockAt(firstUnit - start, run->Count, blocks); i < end; i++)
                Learn(in a, *run, i / a.BlocksPerHead, i % a.BlocksPerHead * DeltaRows.MostColumns);
        }

        // The first block of a text that does not begin before a unit.
        static int BlockAt(long unit, int rows, int blocks) => (int)Math.Clamp((unit + rows - 1) / rows, 0, blocks);
    }

    private static void Learn(in Arguments a, TextRun run, int head, int column)
    {
        DeltaRows part = a.All;
        int width = part.Width,
            keyColumn = (a.HeadsPerKey > 0 ? head / a.HeadsPerKey : head % a.KeyHeads) * width,
            valueColumn = head * width + column;
        part.Rows = run.Count;
        part.Columns = Math.Min(DeltaRows.MostColumns, width - column);
        part.Queries += (long)run.First * part.QueryStride + keyColumn;
        part.Keys += (long)run.First * part.KeyStride + keyColumn;
        part.Values += (long)run.First * part.ValueStride + valueColumn;
        part.Writes += (long)run.First * part.WriteStride + head;
        part.Factors += (long)run.First * part.FactorStride + head;
        part.Result += (long)run.First * part.ResultStride + valueColumn;

        long place = (long)valueColumn * width;
        part.Target = a.Cells + run.Target * a.CellNumbers + place;
        part.Source = a.Cells + run.Source * a.CellNumbers + place;
        if (run.Source < 0)
        {
            part.Source = part.Target;
            new Span<float>(part.Target, width * part.Columns).Clear();
        }

        a.Kernel(&part);
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        /// <summary>What all blocks have in common, at the first row and column.</summary>
        internal DeltaRows All;
        internal RowChunks Chunks;
        internal float* Decay;
        internal int DecayStride;
        internal float* Rates;
        internal float* Cells;
        internal long CellNumbers;
        internal TextRun* Runs;
        internal int Texts;
        internal int Heads;

        /// <summary>The value heads side by side with the same key head; 0 when those come again and again.</summary>
        internal int HeadsPerKey;
        internal int KeyHeads;
        internal int BlocksPerHead;
        internal long UnitsPerChunk;
        internal delegate* managed<DeltaRows*, void> Kernel;
    }
}
