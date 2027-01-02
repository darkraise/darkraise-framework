using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Quantization;

/// <summary>
/// Gives a weight of 16 or 32 bits as <see cref="TensorType.I8Row"/>, by the rule of CTranslate2's converter: the scale is 127
/// over the largest absolute value of the row, and a byte is the number times the scale, rounded half to even.
/// </summary>
internal sealed class RowQuantizer : IWeightSource
{
    private readonly IWeightSource _source;
    private readonly TensorType _type;
    private readonly int _columns;
    private readonly int _rowBytes;

    /// <param name="stored">The weight as its file has it: F32, F16 or BF16.</param>
    /// <param name="source">Its numbers.</param>
    internal RowQuantizer(WeightRequest stored, IWeightSource source)
    {
        if (!FloatRows.CanRead(stored.Type))
            throw new ArgumentException($"The weight '{stored.Name}' is {stored.Type}, which is not made into 8-bit rows.");
        _source = source;
        _type = stored.Type;
        _columns = stored.Columns;
        _rowBytes = checked((int)stored.Type.RowBytes(stored.Columns));
        Request = stored with { Type = TensorType.I8Row };
    }

    /// <summary>What a backend is asked to load from this source.</summary>
    internal WeightRequest Request { get; }

    public void ReadRows(int firstRow, Span<byte> rows)
    {
        Span<sbyte> bytes = MemoryMarshal.Cast<byte, sbyte>(rows);
        using var row = new RowReader(this);
        for (int r = 0; r < rows.Length / _columns; r++)
        {
            ReadOnlySpan<float> numbers = row.Read(firstRow + r);
            float scale = Scale(numbers);
            Span<sbyte> target = bytes.Slice(r * _columns, _columns);
            for (int i = 0; i < target.Length; i++)
                target[i] = (sbyte)Math.Clamp(MathF.Round(numbers[i] * scale, MidpointRounding.ToEven), -127, 127);
        }
    }

    public void ReadScales(int firstRow, Span<float> scales)
    {
        using var row = new RowReader(this);
        for (int r = 0; r < scales.Length; r++)
            scales[r] = Scale(row.Read(firstRow + r));
    }

    // A number that is not finite makes the scale so too, which the backend refuses.
    private static float Scale(ReadOnlySpan<float> row)
    {
        float largest = 0;
        foreach (float number in row)
            largest = MathF.Max(largest, MathF.Abs(number));
        if (largest == 0)
            return 1;
        return float.IsFinite(largest) ? MathF.Min(127 / largest, float.MaxValue) : float.NaN;
    }

    private readonly struct RowReader(RowQuantizer owner) : IDisposable
    {
        private readonly byte[] _bytes = ArrayPool<byte>.Shared.Rent(owner._rowBytes);
        private readonly float[] _numbers = ArrayPool<float>.Shared.Rent(owner._columns);

        internal ReadOnlySpan<float> Read(int row)
        {
            Span<byte> bytes = _bytes.AsSpan(0, owner._rowBytes);
            Span<float> numbers = _numbers.AsSpan(0, owner._columns);
            owner._source.ReadRows(row, bytes);
            FloatRows.Read(owner._type, bytes, numbers);
            return numbers;
        }

        public void Dispose()
        {
            ArrayPool<byte>.Shared.Return(_bytes);
            ArrayPool<float>.Shared.Return(_numbers);
        }
    }
}
