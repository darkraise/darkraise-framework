using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// Attention. Query rows that follow each other and look at the same number of keys are a block, which reads the keys once. The
/// work is cut by block and by the heads that share no keys.
/// </summary>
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
    private const int MostBlockRows = 4;
    private const int ChunksPerThread = 8;
    private const long LeastWork = 32 * 1024;

    /// <summary>For each thread the scores of a block with as many keys as a query can have, and the first row of each block.</summary>
    internal static long ScratchBytes(Attention node, int threads) =>
        threads * ScoreNumbers(node) * sizeof(float) + (node.Q.Rows + 1L) * sizeof(int);

    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(q.Value);
        if (rows == 0)
            return;
        float* scores = (float*)plan.At(new ValuePlace(q.Value, scratch, IsScratch: true, 0));
        int* blocks = (int*)(scores + plan.Threads * ScoreNumbers(node));
        int* rangeRows = (int*)plan.At(ranges);
        int count = FindBlocks(rangeRows, rows, blocks, out long keyCount);

        // The blocks are uneven, so chunks are cut by what an average group of heads costs.
        double all = 2.0 * keyCount * node.Heads * node.HeadWidth;
        double work = Math.Max(all / ((long)plan.Threads * ChunksPerThread), LeastWork);
        int groups = node.KeyValueHeads;
        long allGroups = (long)count * groups;
        long perChunk = (long)Math.Clamp(work / (all / allGroups), 1, allGroups);
        perChunk = perChunk >= groups ? perChunk / groups * groups : (groups + groups / perChunk - 1) / (groups / perChunk);

        bool isHalf = keys.Value.Type == TensorType.F16;
        Arguments a = new()
        {
            All = new AttentionRows
            {
                Queries = (float*)plan.At(q),
                QueryStride = q.Stride,
                Keys = plan.At(keys),
                Values = plan.At(values),
                KeyStride = keys.Stride,
                ValueStride = values.Stride,
                Ranges = rangeRows,
                Table = table is { } numbers ? (int*)plan.At(numbers) : null,
                HeadsPerKey = node.Heads / groups,
                Width = node.HeadWidth,
                Scale = node.Scale,
                Scores = scores,
                Result = (float*)plan.At(result),
                ResultStride = result.Stride,
            },
            NumberBytes = isHalf ? sizeof(Half) : sizeof(float),
            ScoreNumbers = ScoreNumbers(node),
            Blocks = blocks,
            Groups = groups,
            AllGroups = allGroups,
            GroupsPerChunk = perChunk,
            Kernel = isHalf ? plan.Kernels.AttendHalves : plan.Kernels.Attend,
        };
        plan.Team.Run(checked((int)((allGroups + perChunk - 1) / perChunk)), plan.Threads, &Attend, &a);
    }

    private static long ScoreNumbers(Attention node) =>
        AttentionRows.ScoreNumbers(MostBlockRows, node.Heads, (node.Table ?? node.Keys).Rows);

    // Writes the first row of each block, and behind them the number of rows.
    private static int FindBlocks(int* ranges, int rows, int* blocks, out long keyCount)
    {
        int count = 0;
        keyCount = 0;
        for (int row = 0; row < rows; row++)
        {
            int keys = ranges[2 * row + 1];
            keyCount += keys;
            if (row == 0 || row - blocks[count - 1] == MostBlockRows || keys != ranges[2 * row - 1])
                blocks[count++] = row;
        }

        blocks[count] = rows;
        return count;
    }

    private static void Attend(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        long end = Math.Min((chunk + 1) * a.GroupsPerChunk, a.AllGroups);
        for (long i = chunk * a.GroupsPerChunk; i < end; )
        {
            int block = (int)(i / a.Groups),
                group = (int)(i % a.Groups),
                groups = (int)Math.Min(a.Groups - group, end - i),
                row = a.Blocks[block];
            AttentionRows part = a.All;
            int column = group * part.Width,
                query = column * part.HeadsPerKey;
            part.Rows = a.Blocks[block + 1] - row;
            part.Heads = groups * part.HeadsPerKey;
            part.Ranges += 2L * row;
            part.Queries += (long)row * part.QueryStride + query;
            part.Keys = (byte*)part.Keys + (long)column * a.NumberBytes;
            part.Values = (byte*)part.Values + (long)column * a.NumberBytes;
            part.Scores += thread * a.ScoreNumbers;
            part.Result += (long)row * part.ResultStride + query;
            a.Kernel(&part);
            i += groups;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        /// <summary>What all blocks have in common, at the first row and head.</summary>
        internal AttentionRows All;
        internal int NumberBytes;
        internal long ScoreNumbers;
        internal int* Blocks;
        internal int Groups;
        internal long AllGroups;
        internal long GroupsPerChunk;
        internal delegate* managed<AttentionRows*, void> Kernel;
    }
}
