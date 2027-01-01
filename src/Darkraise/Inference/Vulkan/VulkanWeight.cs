using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Vulkan.Device;

namespace Darkraise.Inference.Vulkan;

/// <summary>A weight on the card, in the rows of its file.</summary>
internal sealed class VulkanWeight : IComputeWeight
{
    private const int ReadBytes = 1 << 20;

    private readonly SharedRegion _rows;
    private readonly SharedRegion _scales;

    private VulkanWeight(WeightRequest request, SharedRegion rows, SharedRegion scales)
    {
        Request = request;
        _rows = rows;
        _scales = scales;
    }

    public WeightRequest Request { get; }

    /// <summary>Whether nobody may use the weight any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    internal ulong Rows => _rows.Region.Address;

    /// <summary>
    /// One number for each row: the scale of the file, or for other types a power of two that makes the row's numbers at most 1,
    /// so that they can be multiplied in 16 bits.
    /// </summary>
    internal ulong Scales => _scales.Region.Address;

    internal IEnumerable<SharedRegion> Regions => [_rows, _scales];

    internal static Int128 BytesOf(WeightRequest request) =>
        VulkanRows.BytesOf(request.Type, request.Rows, request.Columns) + (Int128)request.Rows * sizeof(float);

    /// <summary>Why the backend has no form for a weight; null when it has one.</summary>
    internal static string? WhyUnsupported(WeightRequest request) =>
        request.Type is not (TensorType.I8Row or TensorType.F32 or TensorType.F16)
            ? $"The graphics card's backend has no product for the weight '{request.Name}' of {request.Type}."
        : RowBytesOf(request) > VulkanMemory.StagingBytes
            ? $"The weight '{request.Name}' has {request.Columns} columns, which are too many for the graphics card's backend."
        : null;

    internal static VulkanWeight Load(VulkanMemory memory, WeightRequest request, IWeightSource source)
    {
        if (WhyUnsupported(request) is { } reason)
            throw new NotSupportedException(reason);
        long rowBytes = RowBytesOf(request);
        string purpose = $"the weight '{request.Name}'";
        VulkanRegion? rows = null,
            scales = null;
        try
        {
            float[] factors = new float[request.Rows];
            rows = memory.Allocate((Int128)request.Rows * rowBytes, purpose);
            memory.Upload(rows, (int)rowBytes, (piece, offset) =>
                ReadRows(request, source, piece, (int)(offset / rowBytes), (int)rowBytes, factors)
            );
            if (request.Type == TensorType.I8Row)
                ReadScales(request, source, factors);
            scales = memory.Allocate((Int128)request.Rows * sizeof(float), purpose);
            memory.Upload(scales, sizeof(float), (piece, offset) =>
                MemoryMarshal.AsBytes(factors.AsSpan((int)(offset / sizeof(float)), piece.Length / sizeof(float))).CopyTo(piece)
            );
            return new VulkanWeight(request, new SharedRegion(rows), new SharedRegion(scales));
        }
        catch
        {
            rows?.Dispose();
            scales?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        foreach (SharedRegion region in Regions)
            region.Release();
    }

    private static long RowBytesOf(WeightRequest request) =>
        VulkanRows.WordsOf(request.Type, request.Columns) * (long)VulkanRows.WordBytes;

    private static void ReadRows(
        WeightRequest request,
        IWeightSource source,
        Span<byte> piece,
        int first,
        int rowBytes,
        float[] factors
    )
    {
        int stored = (int)request.Type.RowBytes(request.Columns),
            count = piece.Length / rowBytes;
        if (stored == rowBytes && request.Type == TensorType.I8Row)
        {
            source.ReadRows(first, piece);
            return;
        }

        // Where the pieces lie, the host reads slowly.
        int most = Math.Clamp(ReadBytes / stored, 1, count);
        byte[] read = ArrayPool<byte>.Shared.Rent(most * stored);
        try
        {
            for (int i = 0; i < count; i += most)
            {
                Span<byte> part = read.AsSpan(0, Math.Min(most, count - i) * stored);
                source.ReadRows(first + i, part);
                for (int row = 0; row < part.Length / stored; row++)
                {
                    ReadOnlySpan<byte> numbers = part.Slice(row * stored, stored);
                    Span<byte> target = piece.Slice((i + row) * rowBytes, rowBytes);
                    numbers.CopyTo(target);
                    target[stored..].Clear();
                    if (request.Type != TensorType.I8Row)
                        factors[first + i + row] = FactorOf(request.Type, numbers);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(read);
        }
    }

    // A row of zeros, or with a number that is not finite, stays as it is.
    private static float FactorOf(TensorType type, ReadOnlySpan<byte> row)
    {
        float largest = 0;
        if (type == TensorType.F16)
        {
            foreach (Half number in MemoryMarshal.Cast<byte, Half>(row))
                largest = Math.Max(largest, Math.Abs((float)number));
        }
        else
        {
            foreach (float number in MemoryMarshal.Cast<byte, float>(row))
                largest = Math.Max(largest, Math.Abs(number));
        }

        return largest == 0 || !float.IsFinite(largest) ? 1 : MathF.ScaleB(1, Math.Clamp(-1 - MathF.ILogB(largest), -126, 126));
    }

    private static void ReadScales(WeightRequest request, IWeightSource source, float[] scales)
    {
        source.ReadScales(0, scales);
        for (int i = 0; i < scales.Length; i++)
        {
            if (!float.IsFinite(scales[i]) || scales[i] <= 0)
                throw new MalformedFileException($"Row {i} of the weight '{request.Name}' has the scale {scales[i]}.");
        }
    }
}

/// <summary>Rows that live between runs. They are zeros at first.</summary>
internal sealed class VulkanState(StateRequest request, VulkanRegion region) : IComputeState
{
    public StateRequest Request { get; } = request;

    internal SharedRegion Rows { get; } = new(region);

    /// <summary>The bytes from one row to the next.</summary>
    internal long RowBytes { get; } = VulkanRows.WordsOf(request.Type, request.Columns) * (long)VulkanRows.WordBytes;

    /// <summary>Whether nobody may use the state any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        Rows.Release();
    }
}
