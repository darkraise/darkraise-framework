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

    // The sums of so many blocks still fit into the memory that the groups of a shader have on every card.
    private const int MostGroupedColumns = 1024 * 256;

    private readonly Lock _gate;
    private readonly SharedRegion _rows;
    private readonly SharedRegion? _scales;

    private VulkanWeight(WeightRequest request, Lock gate, SharedRegion rows, SharedRegion? scales)
    {
        Request = request;
        _gate = gate;
        _rows = rows;
        _scales = scales;
    }

    public WeightRequest Request { get; }

    /// <summary>Whether nobody may use the weight any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    internal ulong Rows => _rows.Region.Address;

    /// <summary>
    /// One number for each row: the scale of the file, or for other types a power of two that makes the row's numbers at most 1,
    /// so that they can be multiplied in 16 bits. A block type has its scales in the rows, and this is 0.
    /// </summary>
    internal ulong Scales => _scales?.Region.Address ?? 0;

    internal IEnumerable<SharedRegion> Regions => _scales is null ? [_rows] : [_rows, _scales];

    internal static Int128 BytesOf(WeightRequest request) =>
        VulkanRows.BytesOf(request.Type, request.Rows, request.Columns)
        + (VulkanRows.IsGrouped(request.Type) ? 0 : (Int128)request.Rows * sizeof(float));

    internal static string PurposeOf(WeightRequest request) => $"the weight '{request.Name}'";

    /// <summary>Why the backend has no form for a weight; null when it has one.</summary>
    internal static string? WhyUnsupported(WeightRequest request) =>
        request.Type == TensorType.I32
            ? $"The graphics card's backend has no product for the weight '{request.Name}' of {request.Type}."
        : request.Columns % request.Type.BlockColumns() != 0
            ? $"The weight '{request.Name}' has {request.Columns} columns, which are no whole blocks of {request.Type}."
        : RowBytesOf(request) > VulkanMemory.StagingBytes
        || (VulkanRows.IsGrouped(request.Type) && request.Columns > MostGroupedColumns)
            ? $"The weight '{request.Name}' has {request.Columns} columns, which are too many for the graphics card's backend."
        : null;

    internal static VulkanWeight Load(VulkanMemory memory, WeightRequest request, IWeightSource source)
    {
        if (WhyUnsupported(request) is { } reason)
            throw new NotSupportedException(reason);
        long rowBytes = RowBytesOf(request);
        string purpose = PurposeOf(request);
        VulkanRegion? rows = null,
            scales = null;
        try
        {
            bool isGrouped = VulkanRows.IsGrouped(request.Type);
            float[] factors = new float[isGrouped ? 0 : request.Rows];
            rows = memory.Allocate((Int128)request.Rows * rowBytes, purpose);
            memory.Upload(rows, (int)rowBytes, (piece, offset) =>
                ReadRows(request, source, piece, (int)(offset / rowBytes), (int)rowBytes, factors)
            );
            if (isGrouped)
                return new VulkanWeight(request, memory.Gate, new SharedRegion(rows), null);
            if (request.Type == TensorType.I8Row)
                ReadScales(request, source, factors);
            scales = memory.Allocate((Int128)request.Rows * sizeof(float), purpose);
            memory.Upload(scales, sizeof(float), (piece, offset) =>
                MemoryMarshal.AsBytes(factors.AsSpan((int)(offset / sizeof(float)), piece.Length / sizeof(float))).CopyTo(piece)
            );
            return new VulkanWeight(request, memory.Gate, new SharedRegion(rows), new SharedRegion(scales));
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
        // A plan that is being made must not take memory that is given up at the same time.
        lock (_gate)
        {
            if (IsDisposed)
                return;
            IsDisposed = true;
            foreach (SharedRegion region in Regions)
                region.Release();
        }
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
                    int number = first + i + row;
                    if (!VulkanRows.Arrange(request.Type, numbers, target))
                        throw new MalformedFileException(
                            $"Row {number} of the weight '{request.Name}' has a scale that is not finite."
                        );
                    // The processor's backend cannot multiply it, and a file is damaged on every device or on none.
                    if (request.Type == TensorType.I8Row && numbers.Contains((byte)0x80))
                        throw new MalformedFileException($"Row {number} of the weight '{request.Name}' has the value -128.");
                    if (request.Type is TensorType.F32 or TensorType.F16 or TensorType.BF16)
                        factors[number] = FactorOf(request.Type, numbers)
                            ?? throw new MalformedFileException(
                                $"Row {number} of the weight '{request.Name}' has a number that is not finite."
                            );
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(read);
        }
    }

    // A row of zeros stays as it is. Null for one with a number that is not finite.
    private static float? FactorOf(TensorType type, ReadOnlySpan<byte> row)
    {
        float largest = 0;
        if (type == TensorType.F32)
        {
            foreach (float number in MemoryMarshal.Cast<byte, float>(row))
                largest = Math.Max(largest, Math.Abs(number));
        }
        else
        {
            // Without their signs these numbers have the order of their bits.
            int bits = 0;
            foreach (ushort number in MemoryMarshal.Cast<byte, ushort>(row))
                bits = Math.Max(bits, number & 0x7FFF);
            largest =
                type == TensorType.F16
                    ? (float)BitConverter.Int16BitsToHalf((short)bits)
                    : BitConverter.Int32BitsToSingle(bits << 16);
        }

        return !float.IsFinite(largest) ? null
            : largest == 0 ? 1
            : MathF.ScaleB(1, Math.Clamp(-1 - MathF.ILogB(largest), -126, 126));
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
/// <param name="request">What was asked for.</param>
/// <param name="region">Their memory.</param>
/// <param name="gate">The lock of the card, under which plans take the memory.</param>
internal sealed class VulkanState(StateRequest request, VulkanRegion region, Lock gate) : IComputeState
{
    public StateRequest Request { get; } = request;

    internal SharedRegion Rows { get; } = new(region);

    /// <summary>The bytes from one row to the next.</summary>
    internal long RowBytes { get; } = VulkanRows.WordsOf(request.Type, request.Columns) * (long)VulkanRows.WordBytes;

    /// <summary>Whether nobody may use the state any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    public void Dispose()
    {
        lock (gate)
        {
            if (IsDisposed)
                return;
            IsDisposed = true;
            Rows.Release();
        }
    }
}
