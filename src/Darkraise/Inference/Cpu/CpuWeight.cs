using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Quantization;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// A weight whose rows are interleaved in panels of <see cref="PanelRows"/>, so that one pass over a panel gives that many
/// columns of a product at any vector width. The last panel is filled up with rows of zeros.
/// </summary>
internal abstract class CpuWeight(WeightRequest request, CpuBackend backend) : IComputeWeight
{
    internal const int PanelRows = 16;

    public WeightRequest Request { get; } = request;

    /// <summary>Whether nobody may use the weight any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    /// <summary>Every block of memory that a plan has to keep.</summary>
    internal abstract IEnumerable<NativeBlock> Blocks { get; }

    /// <summary>The bytes in the memory of a weight that is loaded.</summary>
    internal static Int128 BytesOf(WeightRequest request) =>
        request.Type switch
        {
            TensorType.I8Row => BytePanels.BytesOf(request),
            TensorType.F32 or TensorType.F16 or TensorType.BF16 => FloatWeight.BytesOf(request),
            _ when request.Type.BlockColumns() > 1 => BlockPanels.BytesOf(request),
            _ => request.Bytes,
        };

    internal static int PanelsOf(WeightRequest request) => (int)(((long)request.Rows + PanelRows - 1) / PanelRows);

    internal static CpuWeight Load(WeightRequest request, IWeightSource source, CpuBackend backend) =>
        request.Type switch
        {
            TensorType.I8Row => BytePanels.Load(request, source, backend),
            TensorType.F32 or TensorType.F16 or TensorType.BF16 => FloatWeight.Load(request, source, backend),
            _ when request.Type.BlockColumns() > 1 => BlockPanels.Load(request, source, backend),
            _ => throw new NotSupportedException(
                $"The processor's backend has no product for the weight '{request.Name}' of {request.Type}."
            ),
        };

    public void Dispose()
    {
        using (backend.Enter())
        {
            backend.Forget(this);
            Release();
        }
    }

    /// <summary>Gives the memory up; the caller holds the lock of the backend.</summary>
    internal void Release()
    {
        IsDisposed = true;
        foreach (NativeBlock block in Blocks)
            block.Dispose();
    }
}

/// <summary>
/// 8-bit rows: lines of 64 bytes, each with 4 columns of the panel's 16 rows, and one scale for each row. Rows are filled up to
/// a multiple of 4 columns with zeros.
/// </summary>
internal sealed unsafe class BytePanels : CpuWeight
{
    internal const int LineColumns = 4;
    internal const int LineBytes = PanelRows * LineColumns;

    // A sum of more products of 127 by 127 could pass 32 bits.
    private const int MaxColumns = int.MaxValue / (127 * 127);

    private readonly NativeBlock _panels;
    private readonly NativeBlock _scales;

    private BytePanels(WeightRequest request, CpuBackend backend)
        : base(request, backend)
    {
        LinesPerPanel = (int)(((long)request.Columns + LineColumns - 1) / LineColumns);
        _panels = NativeBlock.Allocate((Int128)PanelsOf(request) * PanelBytes, $"the weight '{request.Name}'");
        _scales = NativeBlock.Allocate((Int128)PanelsOf(request) * PanelRows * sizeof(float), $"the weight '{request.Name}'");
    }

    internal int LinesPerPanel { get; }

    internal long PanelBytes => (long)LinesPerPanel * LineBytes;

    internal sbyte* Panels => (sbyte*)_panels.Pointer;

    /// <summary>One for each row; 1 for the rows that fill the last panel.</summary>
    internal float* Scales => (float*)_scales.Pointer;

    internal override IEnumerable<NativeBlock> Blocks => [_panels, _scales];

    internal static new Int128 BytesOf(WeightRequest request) =>
        (Int128)PanelsOf(request)
        * PanelRows
        * (((long)request.Columns + LineColumns - 1) / LineColumns * LineColumns + sizeof(float));

    internal static new BytePanels Load(WeightRequest request, IWeightSource source, CpuBackend backend)
    {
        if (request.Columns > MaxColumns)
            throw new NotSupportedException(
                $"The weight '{request.Name}' has {request.Columns} columns; 8-bit rows have {MaxColumns} at most."
            );
        var weight = new BytePanels(request, backend);
        try
        {
            PanelPacking.Run(request, source, weight.PanelBytes, backend.Team, weight.Pack);
            return weight;
        }
        catch
        {
            weight.Release();
            throw;
        }
    }

    private void Pack(IWeightSource source, int panel, int rows, Span<byte> buffer)
    {
        int first = panel * PanelRows,
            columns = Request.Columns;
        source.ReadRows(first, buffer);
        float* scales = Scales + first;
        new Span<float>(scales, PanelRows).Fill(1);
        source.ReadScales(first, new Span<float>(scales, rows));

        int wholeLines = columns / LineColumns;
        sbyte* start = Panels + panel * PanelBytes;
        for (int r = 0; r < rows; r++)
        {
            if (!float.IsFinite(scales[r]) || scales[r] <= 0)
                throw new MalformedFileException($"Row {first + r} of the weight '{Request.Name}' has the scale {scales[r]}.");
            ReadOnlySpan<byte> row = buffer.Slice(r * columns, columns);
            // The sign trick of the products cannot turn -128 around, and no converter writes it.
            if (row.Contains((byte)0x80))
                throw new MalformedFileException($"Row {first + r} of the weight '{Request.Name}' has the value -128.");

            sbyte* target = start + r * LineColumns;
            ReadOnlySpan<int> groups = MemoryMarshal.Cast<byte, int>(row[..(wholeLines * LineColumns)]);
            for (int line = 0; line < groups.Length; line++)
                *(int*)(target + (long)line * LineBytes) = groups[line];
            for (int c = wholeLines * LineColumns; c < columns; c++)
                target[(long)wholeLines * LineBytes + c % LineColumns] = (sbyte)row[c];
        }
    }
}

/// <summary>
/// A weight of 16 or 32 bits as F32: panels with 16 numbers, one of each row, for each column. A weight of one row, such as a
/// bias, is stored plainly, and gets a panel only when a product asks for it.
/// </summary>
internal sealed unsafe class FloatWeight : CpuWeight
{
    private readonly NativeBlock _rows;
    private NativeBlock? _ownPanel;

    private FloatWeight(WeightRequest request, CpuBackend backend)
        : base(request, backend) => _rows = NativeBlock.Allocate(BytesOf(request), $"the weight '{request.Name}'");

    internal bool IsOneRow => Request.Rows == 1;

    /// <summary>The numbers of a weight of one row.</summary>
    internal float* Row => (float*)_rows.Pointer;

    internal override IEnumerable<NativeBlock> Blocks => _ownPanel is null ? [_rows] : [_rows, _ownPanel];

    internal static new Int128 BytesOf(WeightRequest request) =>
        (Int128)(request.Rows == 1 ? 1 : (long)PanelsOf(request) * PanelRows) * request.Columns * sizeof(float);

    internal static new FloatWeight Load(WeightRequest request, IWeightSource source, CpuBackend backend)
    {
        var weight = new FloatWeight(request, backend);
        try
        {
            PanelPacking.Run(request, source, (long)request.Columns * PanelRows * sizeof(float), backend.Team, weight.Pack);
            return weight;
        }
        catch
        {
            weight.Release();
            throw;
        }
    }

    /// <summary>The panels for a product; the caller holds the lock of the backend.</summary>
    internal float* RequirePanels()
    {
        if (!IsOneRow)
            return (float*)_rows.Pointer;
        if (_ownPanel is null)
        {
            _ownPanel = NativeBlock.Allocate((Int128)Request.Columns * PanelRows * sizeof(float), $"the weight '{Request.Name}'");
            float* panel = (float*)_ownPanel.Pointer;
            for (int c = 0; c < Request.Columns; c++)
                panel[(long)c * PanelRows] = Row[c];
        }

        return (float*)_ownPanel.Pointer;
    }

    private void Pack(IWeightSource source, int panel, int rows, Span<byte> buffer)
    {
        int columns = Request.Columns,
            rowBytes = (int)Request.Type.RowBytes(columns);
        source.ReadRows(panel * PanelRows, buffer);
        if (IsOneRow)
        {
            FloatRows.Read(Request.Type, buffer, new Span<float>(Row, columns));
            RequireFinite(Row, columns, 0);
            return;
        }

        const int step = 256;
        float* numbers = stackalloc float[step];
        float* start = (float*)_rows.Pointer + (long)panel * PanelRows * columns;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c += step)
            {
                Span<float> part = new(numbers, Math.Min(step, columns - c));
                int bytes = (int)Request.Type.RowBytes(1);
                FloatRows.Read(Request.Type, buffer.Slice(r * rowBytes + c * bytes, part.Length * bytes), part);
                RequireFinite(numbers, part.Length, panel * PanelRows + r);
                for (int i = 0; i < part.Length; i++)
                    start[(long)(c + i) * PanelRows + r] = part[i];
            }
        }
    }

    private void RequireFinite(float* numbers, int count, int row)
    {
        if (!CpuKernels.Best.AreFinite(numbers, count))
            throw new MalformedFileException($"Row {row} of the weight '{Request.Name}' has a number that is not finite.");
    }
}

/// <summary>Packs the panels of a weight on all threads.</summary>
internal static unsafe class PanelPacking
{
    private const long ChunkBytes = 256 * 1024;

    /// <param name="source">The weight's numbers.</param>
    /// <param name="panel">The panel to fill.</param>
    /// <param name="rows">Its rows that the weight has.</param>
    /// <param name="buffer">Room for just these rows as the file has them.</param>
    internal delegate void PackPanel(IWeightSource source, int panel, int rows, Span<byte> buffer);

    internal static void Run(WeightRequest request, IWeightSource source, long panelBytes, WorkerTeam team, PackPanel pack)
    {
        int panels = CpuWeight.PanelsOf(request);
        long bufferBytes = Math.Min(request.Rows, CpuWeight.PanelRows) * request.Type.RowBytes(request.Columns);
        if (bufferBytes > Array.MaxLength)
            throw new NotSupportedException($"The rows of the weight '{request.Name}' are too long to be read.");
        int perChunk = (int)Math.Clamp(ChunkBytes / panelBytes, 1, panels),
            chunks = (int)(((long)panels + perChunk - 1) / perChunk);
        using NativeBlock buffers = NativeBlock.Allocate(
            (Int128)bufferBytes * Math.Min(team.Threads, chunks),
            $"the loading of '{request.Name}'"
        );
        var job = new Job(request, source, pack, panels, perChunk, buffers, (int)bufferBytes);
        GCHandle handle = GCHandle.Alloc(job);
        try
        {
            team.Run(chunks, Math.Min(team.Threads, chunks), &Pack, (void*)GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
    }

    private static void Pack(void* arguments, int chunk, int thread)
    {
        var job = (Job)GCHandle.FromIntPtr((nint)arguments).Target!;
        int first = chunk * job.PanelsPerChunk,
            end = (int)Math.Min((long)first + job.PanelsPerChunk, job.Panels);
        byte* buffer = job.Buffers.Pointer + (long)thread * job.BufferBytes;
        for (int panel = first; panel < end; panel++)
        {
            int rows = Math.Min(CpuWeight.PanelRows, job.Request.Rows - panel * CpuWeight.PanelRows);
            int bytes = (int)(rows * job.Request.Type.RowBytes(job.Request.Columns));
            job.PackPanel(job.Source, panel, rows, new Span<byte>(buffer, bytes));
        }
    }

    private sealed record Job(
        WeightRequest Request,
        IWeightSource Source,
        PackPanel PackPanel,
        int Panels,
        int PanelsPerChunk,
        NativeBlock Buffers,
        int BufferBytes
    );
}
