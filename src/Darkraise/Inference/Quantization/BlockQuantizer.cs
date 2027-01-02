using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Quantization;

/// <summary>
/// Gives a weight of 16 or 32 bits as <see cref="TensorType.Q8_0"/>: 32 neighbouring columns share a scale of 16 bits, which is
/// their largest absolute value over 127. A product with it rounds the other side by 256 columns, so a few large numbers in a row
/// cost the others less than in <see cref="RowQuantizer"/>.
/// </summary>
internal sealed class BlockQuantizer : IWeightSource
{
    private const int ScaleBytes = 2;

    private static readonly int BlockColumns = TensorType.Q8_0.BlockColumns();

    private readonly IWeightSource _source;
    private readonly TensorType _type;
    private readonly int _columns;

    /// <param name="stored">The weight as its file has it, for which <see cref="CanQuantize"/> is true.</param>
    /// <param name="source">Its numbers.</param>
    internal BlockQuantizer(WeightRequest stored, IWeightSource source)
    {
        if (!CanQuantize(stored))
            throw new ArgumentException(
                $"The weight '{stored.Name}' is {stored.Type} with {stored.Columns} columns, which is not made into blocks."
            );
        _source = source;
        _type = stored.Type;
        _columns = stored.Columns;
        Request = stored with { Type = TensorType.Q8_0 };
    }

    /// <summary>What a backend is asked to load from this source.</summary>
    internal WeightRequest Request { get; }

    /// <summary>Whether a weight has numbers of 16 or 32 bits and only whole blocks in a row.</summary>
    internal static bool CanQuantize(WeightRequest weight) =>
        FloatRows.CanRead(weight.Type) && weight.Columns % BlockColumns == 0;

    public void ReadRows(int firstRow, Span<byte> rows)
    {
        int storedBytes = checked((int)_type.RowBytes(_columns));
        byte[] stored = ArrayPool<byte>.Shared.Rent(storedBytes);
        float[] numbers = ArrayPool<float>.Shared.Rent(_columns);
        try
        {
            for (int row = firstRow; !rows.IsEmpty; row++)
            {
                _source.ReadRows(row, stored.AsSpan(0, storedBytes));
                FloatRows.Read(_type, stored.AsSpan(0, storedBytes), numbers.AsSpan(0, _columns));
                for (int column = 0; column < _columns; column += BlockColumns)
                {
                    WriteBlock(numbers.AsSpan(column, BlockColumns), rows);
                    rows = rows[(ScaleBytes + BlockColumns)..];
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(stored);
            ArrayPool<float>.Shared.Return(numbers);
        }
    }

    public void ReadScales(int firstRow, Span<float> scales) =>
        throw new NotSupportedException("The scales of blocks are in their rows.");

    // A number that is not finite makes the scale so too, which the backend refuses.
    private static void WriteBlock(ReadOnlySpan<float> numbers, Span<byte> block)
    {
        float largest = 0;
        foreach (float number in numbers)
            largest = MathF.Max(largest, MathF.Abs(number));
        Half scale = (Half)(largest / 127);
        BinaryPrimitives.WriteHalfLittleEndian(block, scale);
        // The numbers are rounded for the scale that is stored, which is not quite the exact one.
        float factor = scale == Half.Zero ? 0 : 1 / (float)scale;
        for (int i = 0; i < numbers.Length; i++)
            block[ScaleBytes + i] = (byte)(sbyte)Math.Clamp(MathF.Round(numbers[i] * factor, MidpointRounding.ToEven), -127, 127);
    }
}
