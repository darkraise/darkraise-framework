using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>The block of a file's corrections, in its own byte order; offsets count from its start.</summary>
/// <param name="Bytes">The block.</param>
/// <param name="LittleEndian">Its byte order.</param>
internal readonly record struct PhaseOneBlock(byte[] Bytes, bool LittleEndian)
{
    public long Length => Bytes.Length;

    public static PhaseOneBlock Read(IByteSource source, long offset, long length)
    {
        byte[] bytes = AllocationHook.Allocate<byte>(length);
        if (source.ReadAt(offset, bytes) < bytes.Length)
            throw new MalformedFileException("The Phase One file ends inside its corrections.");
        return new PhaseOneBlock(bytes, bytes.AsSpan().StartsWith("II"u8));
    }

    public ushort U16(long at) =>
        LittleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(Part(at, sizeof(ushort)))
            : BinaryPrimitives.ReadUInt16BigEndian(Part(at, sizeof(ushort)));

    public uint U32(long at) =>
        LittleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(Part(at, sizeof(uint)))
            : BinaryPrimitives.ReadUInt32BigEndian(Part(at, sizeof(uint)));

    public float F32(long at) => BitConverter.UInt32BitsToSingle(U32(at));

    public float[] Floats(long at, int count)
    {
        float[] values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = F32(at + i * sizeof(float));
        return values;
    }

    /// <summary>The bytes of an entry.</summary>
    /// <exception cref="MalformedFileException">They are not in the block.</exception>
    public ReadOnlySpan<byte> Part(long at, long length) =>
        at >= 0 && length <= Bytes.Length - at
            ? Bytes.AsSpan((int)at, (int)length)
            : throw new MalformedFileException("A correction of the Phase One file lies outside its block of corrections.");
}
