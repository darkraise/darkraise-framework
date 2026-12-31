using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>Attention, cut by query row and head.</summary>
/// <param name="node">The node.</param>
/// <param name="q">The queries.</param>
/// <param name="keys">The key rows.</param>
/// <param name="values">The value rows, of the same type.</param>
/// <param name="ranges">The first key and the number of keys of each query row.</param>
/// <param name="table">The numbers of key rows; null for none.</param>
/// <param name="scratch">Where in the scratch memory <see cref="ScratchBytes"/> are reserved.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class AttentionStep(
    Attention node,
    ValuePlace q,
    ValuePlace keys,
    ValuePlace values,
    ValuePlace ranges,
    ValuePlace? table,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    private const int ChunksPerThread = 8;
    private const long LeastWork = 32 * 1024;
    private const long MostWork = 256 * 1024;

    /// <summary>For each thread a score for as many keys as a query can have.</summary>
    internal static long ScratchBytes(Attention node, int threads) => threads * ScoreBytes(node);

    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(q.Value);
        int* rangeRows = (int*)plan.At(ranges);
        long keyCount = 0;
        for (int i = 0; i < rows; i++)
            keyCount += rangeRows[2 * i + 1];
        if (rows == 0)
            return;

        // The rows are uneven, so chunks are cut by what an average head costs.
        double all = 2.0 * keyCount * node.Heads * node.HeadWidth;
        double work = Math.Clamp(all / ((long)plan.Threads * ChunksPerThread), LeastWork, MostWork);
        long heads = (long)rows * node.Heads;
        long perChunk = (long)Math.Clamp(work / (all / heads), 1, heads);

        bool isHalf = keys.Value.Type == TensorType.F16;
        Arguments a = new()
        {
            Queries = (float*)plan.At(q),
            QueryStride = q.Stride,
            Keys = (byte*)plan.At(keys),
            KeyStride = keys.Stride,
            Values = (byte*)plan.At(values),
            ValueStride = values.Stride,
            NumberBytes = isHalf ? sizeof(Half) : sizeof(float),
            Ranges = rangeRows,
            Table = table is { } numbers ? (int*)plan.At(numbers) : null,
            Heads = node.Heads,
            HeadsPerKey = node.Heads / node.KeyValueHeads,
            Width = node.HeadWidth,
            Scale = node.Scale,
            Scores = (byte*)plan.At(new ValuePlace(q.Value, scratch, IsScratch: true, 0)),
            ScoreBytes = ScoreBytes(node),
            Result = (float*)plan.At(result),
            AllHeads = heads,
            HeadsPerChunk = perChunk,
            Kernel = isHalf ? plan.Kernels.AttendHalves : plan.Kernels.Attend,
        };
        plan.Team.Run(checked((int)((heads + perChunk - 1) / perChunk)), plan.Threads, &Attend, &a);
    }

    // Kernels write whole vectors, and threads do not share a cache line.
    private static long ScoreBytes(Attention node) => (((long)(node.Table ?? node.Keys).Rows + 15) & -16) * sizeof(float);

    private static void Attend(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        float* scores = (float*)(a.Scores + thread * a.ScoreBytes);
        long end = Math.Min((chunk + 1) * a.HeadsPerChunk, a.AllHeads);
        for (long i = chunk * a.HeadsPerChunk; i < end; i++)
        {
            long row = i / a.Heads;
            int head = (int)(i % a.Heads),
                first = a.Ranges[2 * row],
                count = a.Ranges[2 * row + 1];
            long column = (long)(head / a.HeadsPerKey) * a.Width,
                firstRow = a.Table is null ? first : 0,
                place = row * a.Heads * a.Width + (long)head * a.Width;
            a.Kernel(
                a.Queries + row * a.QueryStride + (long)head * a.Width,
                a.Keys + (firstRow * a.KeyStride + column) * a.NumberBytes,
                a.Values + (firstRow * a.ValueStride + column) * a.NumberBytes,
                a.KeyStride,
                a.ValueStride,
                a.Table is null ? null : a.Table + first,
                count,
                a.Width,
                a.Scale,
                scores,
                a.Result + place
            );
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal float* Queries;
        internal int QueryStride;
        internal byte* Keys;
        internal int KeyStride;
        internal byte* Values;
        internal int ValueStride;
        internal int NumberBytes;
        internal int* Ranges;
        internal int* Table;
        internal int Heads;
        internal int HeadsPerKey;
        internal int Width;
        internal float Scale;
        internal byte* Scores;
        internal long ScoreBytes;
        internal float* Result;
        internal long AllHeads;
        internal long HeadsPerChunk;
        internal delegate* managed<float*, void*, void*, int, int, int*, int, int, float, float*, float*, void> Kernel;
    }
}
