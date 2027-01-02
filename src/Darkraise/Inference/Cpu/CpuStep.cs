using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// One node of a plan. It puts what the kernels need into a structure on the stack and lets the worker team run a static method
/// over its chunks, so a run allocates nothing.
/// </summary>
internal abstract unsafe class CpuStep
{
    // Numbers that a chunk works through at least, so that claiming it costs little beside them.
    private const int ChunkNumbers = 16 * 1024;

    internal abstract void Run(CpuPlan plan);

    /// <summary>Runs a body over neighbouring rows, some at a time.</summary>
    /// <param name="plan">The plan that runs.</param>
    /// <param name="rows">How many rows there are.</param>
    /// <param name="columns">The columns of a row.</param>
    /// <param name="body">Gets the arguments, a chunk and a thread; <see cref="RowChunks"/> says which rows a chunk has.</param>
    /// <param name="arguments">The arguments, which hold what this method gives.</param>
    /// <param name="chunks">Where in the arguments the chunks are described.</param>
    private protected static void RunRows(
        CpuPlan plan,
        int rows,
        int columns,
        delegate* <void*, int, int, void> body,
        void* arguments,
        RowChunks* chunks
    )
    {
        int perChunk = Math.Max(1, ChunkNumbers / columns);
        *chunks = new RowChunks(rows, perChunk);
        plan.Team.Run((int)(((long)rows + perChunk - 1) / perChunk), plan.Threads, body, arguments);
    }

    /// <summary>The rows of a job, cut into chunks.</summary>
    private protected readonly struct RowChunks(int rows, int perChunk)
    {
        internal int First(int chunk) => chunk * perChunk;

        internal int End(int chunk) => (int)Math.Min((long)First(chunk) + perChunk, rows);
    }
}

/// <summary>Rows of a weight or of a constant.</summary>
/// <param name="ids">The numbers of the rows.</param>
/// <param name="table">The place of a constant or of a weight of one row.</param>
/// <param name="weight">Null for a constant.</param>
/// <param name="factor">What each number is multiplied with.</param>
/// <param name="result">Where the rows go.</param>
internal sealed unsafe class GetRowsStep(ValuePlace ids, ValuePlace table, CpuWeight? weight, float factor, ValuePlace result)
    : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            Ids = (int*)plan.At(ids),
            Factor = factor,
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            ReadByteRow = plan.Kernels.ReadByteRow,
            ReadFloatRow = plan.Kernels.ReadFloatRow,
        };
        switch (weight)
        {
            case BytePanels bytes:
                a.BytePanels = bytes.Panels;
                a.Scales = bytes.Scales;
                a.PanelBytes = bytes.PanelBytes;
                break;
            case BlockPanels blocks:
                a.BlockPanels = blocks.Panels;
                a.PanelBytes = blocks.PanelBytes;
                a.ReadBlockRow = blocks.ReadRow;
                break;
            case FloatWeight { IsOneRow: false } floats:
                a.FloatPanels = floats.RequirePanels();
                break;
            default:
                a.Rows = (float*)plan.At(table);
                break;
        }

        RunRows(plan, plan.Count(result.Value), a.Columns, &Copy, &a, &a.Chunks);
    }

    private static void Copy(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        const int panelRows = CpuWeight.PanelRows;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            int id = a.Ids[i];
            float* target = a.Result + (long)i * a.Columns;
            if (id < 0)
            {
                new Span<float>(target, a.Columns).Clear();
            }
            else if (a.BytePanels is not null)
            {
                sbyte* first = a.BytePanels + id / panelRows * a.PanelBytes + id % panelRows * BytePanels.LineColumns;
                a.ReadByteRow(first, a.Columns, a.Scales[id], a.Factor, target);
            }
            else if (a.BlockPanels is not null)
            {
                a.ReadBlockRow(a.BlockPanels + id / panelRows * a.PanelBytes, id % panelRows, a.Columns, a.Factor, target);
            }
            else if (a.FloatPanels is not null)
            {
                float* first = a.FloatPanels + (long)(id / panelRows) * panelRows * a.Columns + id % panelRows;
                a.ReadFloatRow(first, a.Columns, a.Factor, target);
            }
            else
            {
                float* row = a.Rows + (long)id * a.Columns;
                for (int c = 0; c < a.Columns; c++)
                    target[c] = row[c] * a.Factor;
            }
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal int* Ids;
        internal sbyte* BytePanels;
        internal float* Scales;
        internal long PanelBytes;
        internal byte* BlockPanels;
        internal float* FloatPanels;
        internal float* Rows;
        internal float Factor;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<sbyte*, int, float, float, float*, void> ReadByteRow;
        internal delegate* managed<byte*, int, int, float, float*, void> ReadBlockRow;
        internal delegate* managed<float*, int, float, float*, void> ReadFloatRow;
    }
}

internal sealed unsafe class AddNormalizeStep(
    ValuePlace x,
    ValuePlace y,
    ValuePlace gamma,
    ValuePlace beta,
    float epsilon,
    ValuePlace result
) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            XStride = x.Stride,
            Y = (float*)plan.At(y),
            YStride = y.Stride,
            Gamma = (float*)plan.At(gamma),
            Beta = (float*)plan.At(beta),
            Epsilon = epsilon,
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            Kernel = plan.Kernels.AddNormalize,
        };
        RunRows(plan, plan.Count(result.Value), a.Columns, &Normalize, &a, &a.Chunks);
    }

    private static void Normalize(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* target = a.Result + (long)i * a.Columns;
            a.Kernel(a.X + (long)i * a.XStride, a.Y + (long)i * a.YStride, a.Gamma, a.Beta, a.Epsilon, target, a.Columns);
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int XStride;
        internal float* Y;
        internal int YStride;
        internal float* Gamma;
        internal float* Beta;
        internal float Epsilon;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float*, float*, float*, float*, float, float*, int, void> Kernel;
    }
}

/// <summary>Sums or products of two values.</summary>
/// <param name="node">An <see cref="Compute.Add"/> or a <see cref="Compute.Multiply"/>.</param>
/// <param name="first">The first value.</param>
/// <param name="second">The second value.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class CombineStep(GraphNode node, ValuePlace first, ValuePlace second, ValuePlace result) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            First = (float*)plan.At(first),
            FirstStride = first.Stride,
            Second = (float*)plan.At(second),
            SecondStride = second.Stride,
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            Kernel = node is Add ? plan.Kernels.Add : plan.Kernels.Multiply,
        };
        RunRows(plan, plan.Count(result.Value), a.Columns, &Combine, &a, &a.Chunks);
    }

    private static void Combine(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* target = a.Result + (long)i * a.Columns;
            a.Kernel(a.First + (long)i * a.FirstStride, a.Second + (long)i * a.SecondStride, target, a.Columns);
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* First;
        internal int FirstStride;
        internal float* Second;
        internal int SecondStride;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float*, float*, float*, int, void> Kernel;
    }
}

internal sealed unsafe class NormalizeStep(Normalize node, ValuePlace x, ValuePlace weight, ValuePlace result) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Weight = (float*)plan.At(weight),
            Epsilon = node.Epsilon,
            Width = node.Width,
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            Kernel = plan.Kernels.Normalize,
        };
        RunRows(plan, plan.Count(result.Value), a.Columns, &Normalize, &a, &a.Chunks);
    }

    private static void Normalize(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* source = a.X + (long)i * a.Stride,
                target = a.Result + (long)i * a.Columns;
            for (int c = 0; c < a.Columns; c += a.Width)
                a.Kernel(source + c, a.Weight, a.Epsilon, target + c, a.Width);
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int Stride;
        internal float* Weight;
        internal float Epsilon;
        internal int Width;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float*, float*, float, float*, int, void> Kernel;
    }
}

internal sealed unsafe class UnaryStep(Unary node, ValuePlace x, ValuePlace result) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Kind = node.Kind,
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            Kernel = plan.Kernels.Apply,
        };
        RunRows(plan, plan.Count(result.Value), a.Columns, &Apply, &a, &a.Chunks);
    }

    private static void Apply(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
            a.Kernel(a.X + (long)i * a.Stride, a.Kind, a.Result + (long)i * a.Columns, a.Columns);
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int Stride;
        internal UnaryKind Kind;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float*, UnaryKind, float*, int, void> Kernel;
    }
}

/// <summary>Turns the pairs of each head and copies what is behind them. The cosines and sines of a row are the same for all its heads and made once.</summary>
internal sealed unsafe class RotateStep(
    Rotate node,
    ValuePlace x,
    ValuePlace positions,
    ValuePlace frequencies,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    /// <summary>Room for the cosines and sines of one row for each thread.</summary>
    internal static long ScratchBytes(int turnedWidth, int threads) => (long)threads * Stride(turnedWidth) * sizeof(float);

    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Positions = (int*)plan.At(positions),
            Frequencies = (float*)plan.At(frequencies),
            HeadWidth = node.HeadWidth,
            TurnedWidth = node.TurnedWidth,
            Magnitude = node.Magnitude,
            Turns = (float*)plan.At(new ValuePlace(x.Value, scratch, IsScratch: true, x.Stride)),
            Result = (float*)plan.At(result),
            Columns = result.Value.Columns,
            Kernel = plan.Kernels.Rotate,
        };
        RunRows(plan, plan.Count(result.Value), a.Columns, &Rotate, &a, &a.Chunks);
    }

    private static int Stride(int turnedWidth) => turnedWidth + 15 & -16;

    private static void Rotate(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int pairs = a.TurnedWidth / 2,
            rest = a.HeadWidth - a.TurnedWidth,
            end = a.Chunks.End(chunk);
        float* cosines = a.Turns + (long)thread * Stride(a.TurnedWidth),
            sines = cosines + pairs;
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            for (int p = 0; p < pairs; p++)
            {
                (float sine, float cosine) = MathF.SinCos(a.Positions[i] * a.Frequencies[p]);
                cosines[p] = cosine * a.Magnitude;
                sines[p] = sine * a.Magnitude;
            }

            float* source = a.X + (long)i * a.Stride,
                target = a.Result + (long)i * a.Columns;
            for (int c = 0; c < a.Columns; c += a.HeadWidth)
            {
                a.Kernel(source + c, cosines, sines, target + c, pairs);
                if (rest > 0)
                    new ReadOnlySpan<float>(source + c + a.TurnedWidth, rest).CopyTo(
                        new Span<float>(target + c + a.TurnedWidth, rest)
                    );
            }
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int Stride;
        internal int* Positions;
        internal float* Frequencies;
        internal int HeadWidth;
        internal int TurnedWidth;
        internal float Magnitude;
        internal float* Turns;
        internal float* Result;
        internal int Columns;
        internal delegate* managed<float*, float*, float*, float*, int, void> Kernel;
    }
}

/// <summary>Copies columns for the host, which reads rows without gaps. Other slices are views and need no step.</summary>
internal sealed unsafe class SliceStep(ValuePlace x, int start, ValuePlace result) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        float* source = (float*)plan.At(x) + start;
        float* target = (float*)plan.At(result);
        int columns = result.Value.Columns;
        for (int i = 0; i < plan.Count(result.Value); i++)
            new ReadOnlySpan<float>(source + (long)i * x.Stride, columns).CopyTo(
                new Span<float>(target + (long)i * columns, columns)
            );
    }
}

internal sealed unsafe class SelectRowsStep(ValuePlace x, ValuePlace indexes, ValuePlace result) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        float* source = (float*)plan.At(x);
        float* target = (float*)plan.At(result);
        int* rows = (int*)plan.At(indexes);
        int columns = result.Value.Columns;
        for (int i = 0; i < plan.Count(result.Value); i++)
            new ReadOnlySpan<float>(source + (long)rows[i] * x.Stride, columns).CopyTo(
                new Span<float>(target + (long)i * columns, columns)
            );
    }
}

internal sealed unsafe class StoreRowsStep(ValuePlace state, ValuePlace x, ValuePlace targets) : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Targets = (int*)plan.At(targets),
            State = (byte*)plan.At(state),
            Columns = x.Value.Columns,
            ToHalves = state.Value.Type == TensorType.F16 ? plan.Kernels.ToHalves : null,
        };
        RunRows(plan, plan.Count(x.Value), a.Columns, &Store, &a, &a.Chunks);
    }

    private static void Store(void* arguments, int chunk, int thread)
    {
        ref readonly Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* row = a.X + (long)i * a.Stride;
            long target = (long)a.Targets[i] * a.Columns;
            if (a.ToHalves is null)
                new ReadOnlySpan<float>(row, a.Columns).CopyTo(new Span<float>((float*)a.State + target, a.Columns));
            else
                a.ToHalves(row, (Half*)a.State + target, a.Columns);
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal float* X;
        internal int Stride;
        internal int* Targets;
        internal byte* State;
        internal int Columns;
        internal delegate* managed<float*, Half*, int, void> ToHalves;
    }
}
