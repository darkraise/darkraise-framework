using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Inference.Quantization;

namespace Darkraise.Inference.Architectures;

/// <summary>The rows of some stored weights, one under the other. All have the same type and columns.</summary>
internal sealed class StoredRows(IWeightContainer container, WeightEntry[] parts, TensorType type, int columns) : IWeightSource
{
    private readonly int _rowBytes = checked((int)type.RowBytes(columns));

    public void ReadRows(int firstRow, Span<byte> rows)
    {
        while (!rows.IsEmpty)
        {
            (WeightEntry part, int row) = Find(ref firstRow, rows.Length / _rowBytes, out int count);
            int bytes = count * _rowBytes;
            if (!part.IsTransposed)
                container.Slice(part, (long)row * _rowBytes, bytes).CopyTo(rows);
            else if (type == TensorType.F32)
                Gather<uint>(part, row, rows[..bytes]);
            else
                Gather<ushort>(part, row, rows[..bytes]);
            rows = rows[bytes..];
        }
    }

    public void ReadScales(int firstRow, Span<float> scales)
    {
        while (!scales.IsEmpty)
        {
            (WeightEntry part, int row) = Find(ref firstRow, scales.Length, out int count);
            ReadOnlySpan<byte> stored = container.Slice(part.Scales!, (long)row * sizeof(float), count * sizeof(float));
            FloatRows.Read(TensorType.F32, stored, scales[..count]);
            scales = scales[count..];
        }
    }

    // The numbers of a column lie side by side in the file, so those of the wanted rows are read together.
    private void Gather<T>(WeightEntry part, int row, Span<byte> rows)
        where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>(),
            stride = part.Shape[0] * size,
            count = rows.Length / _rowBytes;
        ReadOnlySpan<byte> stored = container.Slice(part, 0, checked((int)part.Length));
        for (int column = 0; column < columns; column++)
        {
            ReadOnlySpan<byte> numbers = stored.Slice(column * stride + row * size, count * size);
            for (int i = 0; i < count; i++)
                MemoryMarshal.Write(rows[(i * _rowBytes + column * size)..], MemoryMarshal.Read<T>(numbers[(i * size)..]));
        }
    }

    // The part that has a row, the row's place there, and how many of the wanted rows follow it. Moves on behind them.
    private (WeightEntry Part, int Row) Find(ref int row, int wanted, out int count)
    {
        int start = 0;
        foreach (WeightEntry part in parts)
        {
            // A vector is one row.
            int rows = part.Shape.Count == 2 ? part.Shape[0] : 1;
            if (row - start < rows)
            {
                int place = row - start;
                count = Math.Min(wanted, rows - place);
                row += count;
                return (part, place);
            }

            start += rows;
        }

        throw new ArgumentOutOfRangeException(nameof(row), row, "The weight has fewer rows.");
    }
}

/// <summary>Some rows of a weight, in the given order.</summary>
internal sealed class ChosenRows(IWeightSource source, IReadOnlyList<int> chosen, int rowBytes) : IWeightSource
{
    public void ReadRows(int firstRow, Span<byte> rows)
    {
        for (int i = 0; i < rows.Length / rowBytes; i++)
            source.ReadRows(chosen[firstRow + i], rows.Slice(i * rowBytes, rowBytes));
    }

    public void ReadScales(int firstRow, Span<float> scales)
    {
        for (int i = 0; i < scales.Length; i++)
            source.ReadScales(chosen[firstRow + i], scales.Slice(i, 1));
    }
}

/// <summary>Rows of 8 or 16 bits as F32.</summary>
internal sealed class WideRows(IWeightSource source, TensorType type, int columns) : IWeightSource
{
    private readonly int _rowBytes = checked((int)type.RowBytes(columns));

    public void ReadRows(int firstRow, Span<byte> rows)
    {
        byte[] stored = ArrayPool<byte>.Shared.Rent(_rowBytes);
        float[] numbers = ArrayPool<float>.Shared.Rent(columns);
        Span<float> row = numbers.AsSpan(0, columns);
        int wideBytes = columns * sizeof(float);
        for (int i = 0; i < rows.Length / wideBytes; i++)
        {
            Span<byte> bytes = stored.AsSpan(0, _rowBytes);
            source.ReadRows(firstRow + i, bytes);
            if (type == TensorType.I8Row)
            {
                float scale = 0;
                source.ReadScales(firstRow + i, new Span<float>(ref scale));
                for (int c = 0; c < row.Length; c++)
                    row[c] = (sbyte)bytes[c] / scale;
            }
            else
                FloatRows.Read(type, bytes, row);
            NumberRows.Write(row, rows.Slice(i * wideBytes, wideBytes));
        }

        ArrayPool<byte>.Shared.Return(stored);
        ArrayPool<float>.Shared.Return(numbers);
    }

    public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException("F32 rows have no scales.");
}

/// <summary>Rows of F32 that no file has as they are.</summary>
internal sealed class NumberRows(float[] numbers, int columns) : IWeightSource
{
    public void ReadRows(int firstRow, Span<byte> rows) =>
        Write(numbers.AsSpan(firstRow * columns, rows.Length / sizeof(float)), rows);

    public void ReadScales(int firstRow, Span<float> scales) => throw new NotSupportedException("F32 rows have no scales.");

    internal static void Write(ReadOnlySpan<float> numbers, Span<byte> target)
    {
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(numbers).CopyTo(target);
            return;
        }

        for (int i = 0; i < numbers.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(target[(i * sizeof(float))..], numbers[i]);
    }

    /// <summary>
    /// The position table of a model that stores none: the sines of a place's angles, then their cosines.
    /// </summary>
    internal static NumberRows Positions(int positions, int columns)
    {
        float[] table = new float[positions * columns];
        int sines = (columns + 1) / 2;
        for (int position = 0; position < positions; position++)
        {
            Span<float> row = table.AsSpan(position * columns, columns);
            for (int c = 0; c < columns; c++)
            {
                double angle = position / Math.Pow(10_000, 2 * (c % sines) / (double)columns);
                row[c] = (float)(c < sines ? Math.Sin(angle) : Math.Cos(angle));
            }
        }

        return new NumberRows(table, columns);
    }
}
