using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>Reads big-endian numbers from an opcode list; every read past the end is a <see cref="MalformedFileException"/>.</summary>
internal ref struct OpcodeReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _rest = data;

    /// <summary>The bytes not read yet.</summary>
    public readonly int Left => _rest.Length;

    public uint UInt32() => BinaryPrimitives.ReadUInt32BigEndian(Take(sizeof(uint)));

    /// <summary>A number that may be neither infinite nor undefined.</summary>
    public double Double() => Finite(BinaryPrimitives.ReadDoubleBigEndian(Take(sizeof(double))));

    public double[] Doubles(int count)
    {
        ReadOnlySpan<byte> bytes = Take((long)count * sizeof(double));
        double[] values = AllocationHook.Allocate<double>(count);
        for (int i = 0; i < values.Length; i++)
            values[i] = Finite(BinaryPrimitives.ReadDoubleBigEndian(bytes[(i * sizeof(double))..]));
        return values;
    }

    public float[] Singles(long count)
    {
        ReadOnlySpan<byte> bytes = Take(count * sizeof(float));
        float[] values = AllocationHook.Allocate<float>(count);
        for (int i = 0; i < values.Length; i++)
            values[i] = (float)Finite(BinaryPrimitives.ReadSingleBigEndian(bytes[(i * sizeof(float))..]));
        return values;
    }

    public uint[] UInt32s(long count)
    {
        ReadOnlySpan<byte> bytes = Take(count * sizeof(uint));
        uint[] values = AllocationHook.Allocate<uint>(count);
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadUInt32BigEndian(bytes[(i * sizeof(uint))..]);
        return values;
    }

    public ushort[] UInt16s(int count)
    {
        ReadOnlySpan<byte> bytes = Take((long)count * sizeof(ushort));
        ushort[] values = AllocationHook.Allocate<ushort>(count);
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i * sizeof(ushort))..]);
        return values;
    }

    /// <summary>The next bytes; <paramref name="count"/> is checked before anything is allocated for it.</summary>
    public ReadOnlySpan<byte> Take(long count)
    {
        if (count > _rest.Length)
            throw new MalformedFileException($"An opcode list needs {count} bytes where {_rest.Length} are left.");

        ReadOnlySpan<byte> taken = _rest[..(int)count];
        _rest = _rest[(int)count..];
        return taken;
    }

    private static double Finite(double value) =>
        double.IsFinite(value) ? value : throw new MalformedFileException("A number of an opcode list is infinite or undefined.");
}
