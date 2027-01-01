using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// The rows and panels of a product, cut into tiles that threads work through. Within a tile the panels stay in the cache while
/// the rows pass, four at a time.
/// </summary>
internal readonly struct ProductTiles
{
    /// <summary>The sums of a tile that a thread holds at once are those of four rows with so many panels.</summary>
    internal const int MaxPanels = 64;

    private const int MaxRows = 32;
    private const int TilesPerThread = 8;
    private const long LeastWork = 256 * 1024;
    private const long MostWork = 2 * 1024 * 1024;

    private readonly int _rows;
    private readonly int _outputs;
    private readonly int _rowsPerTile;
    private readonly int _panelsPerTile;
    private readonly int _panelTiles;

    /// <param name="rows">The rows of the left side, at least one.</param>
    /// <param name="inputs">The columns of the left side.</param>
    /// <param name="outputs">The columns of the result.</param>
    /// <param name="threads">The threads that share the tiles.</param>
    internal ProductTiles(int rows, int inputs, int outputs, int threads)
    {
        long panels = ((long)outputs + CpuWeight.PanelRows - 1) / CpuWeight.PanelRows,
            panelWork = (long)inputs * CpuWeight.PanelRows;
        double all = (double)panelWork * panels * rows;
        double work = Math.Clamp(all / ((long)threads * TilesPerThread), LeastWork, MostWork);
        _rows = rows;
        _outputs = outputs;
        _rowsPerTile = Math.Min(rows, MaxRows);
        _panelsPerTile = (int)Math.Clamp(work / ((double)panelWork * _rowsPerTile), 1, Math.Min(MaxPanels, panels));
        _panelTiles = (int)((panels + _panelsPerTile - 1) / _panelsPerTile);
        Count = checked((int)(((long)rows + _rowsPerTile - 1) / _rowsPerTile * _panelTiles));
    }

    internal int Count { get; }

    internal ProductTile this[int index]
    {
        get
        {
            int firstRow = index / _panelTiles * _rowsPerTile,
                firstPanel = index % _panelTiles * _panelsPerTile,
                firstOutput = firstPanel * CpuWeight.PanelRows,
                outputs = Math.Min(_panelsPerTile * CpuWeight.PanelRows, _outputs - firstOutput);
            return new ProductTile(
                firstRow,
                (int)Math.Min((long)firstRow + _rowsPerTile, _rows),
                firstPanel,
                (outputs + CpuWeight.PanelRows - 1) / CpuWeight.PanelRows,
                firstOutput,
                outputs
            );
        }
    }
}

/// <summary>Some rows by some neighbouring panels.</summary>
/// <param name="FirstRow">The first row of the left side.</param>
/// <param name="EndRow">The row behind the last one.</param>
/// <param name="FirstPanel">The first panel.</param>
/// <param name="Panels">The number of panels.</param>
/// <param name="FirstOutput">The first column of the result.</param>
/// <param name="Outputs">The columns of the result, fewer than the panels have when the last one is not full.</param>
internal readonly record struct ProductTile(int FirstRow, int EndRow, int FirstPanel, int Panels, int FirstOutput, int Outputs);

/// <summary>
/// A product with 8-bit rows: each row of the left side becomes bytes, the products are integers, and their sums are divided by
/// both scales.
/// </summary>
/// <param name="node">The node.</param>
/// <param name="x">The left side.</param>
/// <param name="weight">The weight.</param>
/// <param name="bias">What is added; null for nothing.</param>
/// <param name="scratch">Where in the scratch memory <see cref="ScratchBytes"/> are reserved.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class ByteProductStep(
    Product node,
    ValuePlace x,
    BytePanels weight,
    ValuePlace? bias,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    /// <summary>The magnitudes, the signs and the scales of all rows.</summary>
    internal static long ScratchBytes(int rows, int columns) => rows * (2 * Stride(columns) + sizeof(float));

    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(x.Value);
        if (rows == 0)
            return;
        int stride = checked((int)Stride(x.Value.Columns));
        byte* quantized = (byte*)plan.At(new ValuePlace(x.Value, scratch, IsScratch: true, stride));
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            XStride = x.Stride,
            Columns = x.Value.Columns,
            Magnitudes = quantized,
            Signs = (sbyte*)quantized + (long)rows * stride,
            Inverses = (float*)(quantized + 2L * rows * stride),
            Stride = stride,
            Panels = weight.Panels,
            PanelBytes = weight.PanelBytes,
            Lines = weight.LinesPerPanel,
            Scales = weight.Scales,
            Bias = bias is { } vector ? (float*)plan.At(vector) : null,
            Activation = node.Activation,
            Result = (float*)plan.At(result),
            ResultColumns = result.Value.Columns,
            Tiles = new ProductTiles(rows, x.Value.Columns, result.Value.Columns, plan.Threads),
            QuantizeKernel = plan.Kernels.Quantize,
            MultiplyFourRows = plan.Kernels.MultiplyFourRows,
            MultiplyRow = plan.Kernels.MultiplyRow,
            Finish = plan.Kernels.FinishSums,
            AreFinite = plan.Kernels.AreFinite,
        };
        RunRows(plan, rows, a.Columns, &Quantize, &a, &a.Chunks);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' was given a value that is not finite.");
        plan.Team.Run(a.Tiles.Count, plan.Threads, &Multiply, &a);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' gave a value that is not finite.");
    }

    private static long Stride(int columns) => ((long)columns + 63) & -64;

    private static void Quantize(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            long place = (long)i * a.Stride;
            float inverse = a.QuantizeKernel(a.X + (long)i * a.XStride, a.Columns, a.Magnitudes + place, a.Signs + place);
            a.Inverses[i] = inverse;
            if (float.IsNaN(inverse))
                a.IsNotFinite = true;
        }
    }

    [SkipLocalsInit]
    private static void Multiply(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        const int sumStride = ProductTiles.MaxPanels * CpuWeight.PanelRows;
        byte* room = stackalloc byte[4 * sumStride * sizeof(int) + 63];
        int* sums = (int*)(((nint)room + 63) & -64);
        ProductTile tile = a.Tiles[chunk];
        sbyte* panels = a.Panels + tile.FirstPanel * a.PanelBytes;
        int row = tile.FirstRow;
        while (row < tile.EndRow)
        {
            long place = (long)row * a.Stride;
            int rows = tile.EndRow - row >= 4 ? 4 : 1;
            if (rows == 4)
                a.MultiplyFourRows(
                    a.Magnitudes + place,
                    a.Signs + place,
                    a.Stride,
                    panels,
                    a.Lines,
                    tile.Panels,
                    sums,
                    sumStride
                );
            else
                a.MultiplyRow(a.Magnitudes + place, a.Signs + place, panels, a.Lines, tile.Panels, sums);
            for (int i = 0; i < rows; i++, row++)
            {
                float* target = a.Result + (long)row * a.ResultColumns + tile.FirstOutput;
                a.Finish(
                    sums + i * sumStride,
                    a.Inverses[row],
                    a.Scales + tile.FirstOutput,
                    a.Bias is null ? null : a.Bias + tile.FirstOutput,
                    a.Activation,
                    target,
                    tile.Outputs
                );
                if (!a.AreFinite(target, tile.Outputs))
                    a.IsNotFinite = true;
            }
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal ProductTiles Tiles;
        internal float* X;
        internal int XStride;
        internal int Columns;
        internal byte* Magnitudes;
        internal sbyte* Signs;
        internal float* Inverses;
        internal int Stride;
        internal bool IsNotFinite;
        internal sbyte* Panels;
        internal long PanelBytes;
        internal int Lines;
        internal float* Scales;
        internal float* Bias;
        internal Activation Activation;
        internal float* Result;
        internal int ResultColumns;
        internal delegate* managed<float*, int, byte*, sbyte*, float> QuantizeKernel;
        internal delegate* managed<byte*, sbyte*, int, sbyte*, int, int, int*, int, void> MultiplyFourRows;
        internal delegate* managed<byte*, sbyte*, sbyte*, int, int, int*, void> MultiplyRow;
        internal delegate* managed<int*, float, float*, float*, Activation, float*, int, void> Finish;
        internal delegate* managed<float*, int, bool> AreFinite;
    }
}

/// <summary>
/// A product with a block type: 256 columns of a row at a time become bytes, and the products of whole blocks are added up as F32.
/// </summary>
/// <param name="node">The node.</param>
/// <param name="x">The left side.</param>
/// <param name="weight">The weight.</param>
/// <param name="bias">What is added; null for nothing.</param>
/// <param name="scratch">Where in the scratch memory <see cref="ScratchBytes"/> are reserved.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class BlockProductStep(
    Product node,
    ValuePlace x,
    BlockPanels weight,
    ValuePlace? bias,
    nint scratch,
    ValuePlace result
) : CpuStep
{
    /// <summary>The blocks of all rows.</summary>
    internal static long ScratchBytes(int rows, int blocks) => (long)rows * blocks * sizeof(QuantizedBlock);

    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(x.Value);
        if (rows == 0)
            return;
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            XStride = x.Stride,
            Columns = x.Value.Columns,
            Rows = (QuantizedBlock*)plan.At(new ValuePlace(x.Value, scratch, IsScratch: true, x.Stride)),
            Panels = weight.Panels,
            PanelBytes = weight.PanelBytes,
            Blocks = weight.BlocksPerPanel,
            Bias = bias is { } vector ? (float*)plan.At(vector) : null,
            Activation = node.Activation,
            Result = (float*)plan.At(result),
            ResultColumns = result.Value.Columns,
            Tiles = new ProductTiles(rows, x.Value.Columns, result.Value.Columns, plan.Threads),
            QuantizeKernel = plan.Kernels.QuantizeBlock,
            Product = weight.Layout switch
            {
                BlockLayout.K4 => plan.Kernels.MultiplyK4,
                BlockLayout.K6 => plan.Kernels.MultiplyK6,
                _ => plan.Kernels.MultiplyG8,
            },
            Finish = plan.Kernels.FinishFloatSums,
            AreFinite = plan.Kernels.AreFinite,
        };
        RunRows(plan, rows, a.Columns, &Quantize, &a, &a.Chunks);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' was given a value that is not finite.");
        plan.Team.Run(a.Tiles.Count, plan.Threads, &Multiply, &a);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' gave a value that is not finite.");
    }

    [SkipLocalsInit]
    private static void Quantize(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        float* room = stackalloc float[QuantizedBlock.Columns];
        int end = a.Chunks.End(chunk),
            whole = a.Columns / QuantizedBlock.Columns;
        bool areFinite = true;
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            float* row = a.X + (long)i * a.XStride;
            QuantizedBlock* target = a.Rows + (long)i * a.Blocks;
            for (int b = 0; b < whole; b++, row += QuantizedBlock.Columns)
                areFinite &= a.QuantizeKernel(row, target + b);
            if (whole < a.Blocks)
            {
                Span<float> last = new(room, QuantizedBlock.Columns);
                last.Clear();
                new ReadOnlySpan<float>(row, a.Columns - whole * QuantizedBlock.Columns).CopyTo(last);
                areFinite &= a.QuantizeKernel(room, target + whole);
            }
        }

        if (!areFinite)
            a.IsNotFinite = true;
    }

    [SkipLocalsInit]
    private static void Multiply(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        const int sumStride = ProductTiles.MaxPanels * CpuWeight.PanelRows;
        byte* room = stackalloc byte[4 * sumStride * sizeof(float) + 63];
        float* sums = (float*)(((nint)room + 63) & -64);
        ProductTile tile = a.Tiles[chunk];
        byte* panels = a.Panels + tile.FirstPanel * a.PanelBytes;
        int row = tile.FirstRow;
        while (row < tile.EndRow)
        {
            QuantizedBlock* first = a.Rows + (long)row * a.Blocks;
            int rows = tile.EndRow - row >= 4 ? 4 : 1;
            if (rows == 4)
                a.Product.FourRows(first, a.Blocks, panels, a.Blocks, tile.Panels, sums, sumStride);
            else
                a.Product.Row(first, panels, a.Blocks, tile.Panels, sums);
            for (int i = 0; i < rows; i++, row++)
            {
                float* target = a.Result + (long)row * a.ResultColumns + tile.FirstOutput;
                a.Finish(
                    sums + i * sumStride,
                    a.Bias is null ? null : a.Bias + tile.FirstOutput,
                    a.Activation,
                    target,
                    tile.Outputs
                );
                if (!a.AreFinite(target, tile.Outputs))
                    a.IsNotFinite = true;
            }
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal ProductTiles Tiles;
        internal float* X;
        internal int XStride;
        internal int Columns;
        internal QuantizedBlock* Rows;
        internal int Blocks;
        internal bool IsNotFinite;
        internal byte* Panels;
        internal long PanelBytes;
        internal float* Bias;
        internal Activation Activation;
        internal float* Result;
        internal int ResultColumns;
        internal delegate* managed<float*, QuantizedBlock*, bool> QuantizeKernel;
        internal BlockProduct Product;
        internal delegate* managed<float*, float*, Activation, float*, int, void> Finish;
        internal delegate* managed<float*, int, bool> AreFinite;
    }
}

/// <summary>A product with F32 panels.</summary>
/// <param name="node">The node.</param>
/// <param name="x">The left side.</param>
/// <param name="panels">The weight.</param>
/// <param name="bias">What is added; null for nothing.</param>
/// <param name="result">Where the result goes.</param>
internal sealed unsafe class FloatProductStep(Product node, ValuePlace x, float* panels, ValuePlace? bias, ValuePlace result)
    : CpuStep
{
    internal override void Run(CpuPlan plan)
    {
        int rows = plan.Count(x.Value);
        if (rows == 0)
            return;
        Arguments a = new()
        {
            X = (float*)plan.At(x),
            Stride = x.Stride,
            Columns = x.Value.Columns,
            Panels = panels,
            Bias = bias is { } vector ? (float*)plan.At(vector) : null,
            Activation = node.Activation,
            Result = (float*)plan.At(result),
            ResultColumns = result.Value.Columns,
            Tiles = new ProductTiles(rows, x.Value.Columns, result.Value.Columns, plan.Threads),
            AreFinite = plan.Kernels.AreFinite,
            MultiplyFourRows = plan.Kernels.MultiplyFourFloatRows,
            MultiplyRow = plan.Kernels.MultiplyFloatRow,
            Finish = plan.Kernels.FinishFloatSums,
        };
        RunRows(plan, rows, a.Columns, &Check, &a, &a.Chunks);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' was given a value that is not finite.");
        plan.Team.Run(a.Tiles.Count, plan.Threads, &Multiply, &a);
        if (a.IsNotFinite)
            throw new NotFiniteNumberException($"Product '{node.Name}' gave a value that is not finite.");
    }

    private static void Check(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        int end = a.Chunks.End(chunk);
        for (int i = a.Chunks.First(chunk); i < end; i++)
        {
            if (!a.AreFinite(a.X + (long)i * a.Stride, a.Columns))
                a.IsNotFinite = true;
        }
    }

    [SkipLocalsInit]
    private static void Multiply(void* arguments, int chunk, int thread)
    {
        ref Arguments a = ref *(Arguments*)arguments;
        const int sumStride = ProductTiles.MaxPanels * CpuWeight.PanelRows;
        byte* room = stackalloc byte[4 * sumStride * sizeof(float) + 63];
        float* sums = (float*)(((nint)room + 63) & -64);
        ProductTile tile = a.Tiles[chunk];
        float* first = a.Panels + (long)tile.FirstOutput * a.Columns;
        int row = tile.FirstRow;
        while (row < tile.EndRow)
        {
            float* x = a.X + (long)row * a.Stride;
            int rows = tile.EndRow - row >= 4 ? 4 : 1;
            if (rows == 4)
                a.MultiplyFourRows(x, a.Stride, first, a.Columns, tile.Panels, sums, sumStride);
            else
                a.MultiplyRow(x, first, a.Columns, tile.Panels, sums);
            for (int i = 0; i < rows; i++, row++)
            {
                float* target = a.Result + (long)row * a.ResultColumns + tile.FirstOutput;
                a.Finish(
                    sums + i * sumStride,
                    a.Bias is null ? null : a.Bias + tile.FirstOutput,
                    a.Activation,
                    target,
                    tile.Outputs
                );
                if (!a.AreFinite(target, tile.Outputs))
                    a.IsNotFinite = true;
            }
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private struct Arguments
    {
        internal RowChunks Chunks;
        internal ProductTiles Tiles;
        internal float* X;
        internal int Stride;
        internal int Columns;
        internal bool IsNotFinite;
        internal float* Panels;
        internal float* Bias;
        internal Activation Activation;
        internal float* Result;
        internal int ResultColumns;
        internal delegate* managed<float*, int, bool> AreFinite;
        internal delegate* managed<float*, int, float*, int, int, float*, int, void> MultiplyFourRows;
        internal delegate* managed<float*, float*, int, int, float*, void> MultiplyRow;
        internal delegate* managed<float*, float*, Activation, float*, int, void> Finish;
    }
}
