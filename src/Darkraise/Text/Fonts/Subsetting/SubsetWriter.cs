using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Subsetting;

// Big-endian bytes, no more than a font may unpack to.
internal sealed class SubsetWriter
{
    private static readonly int MaxBytes = FontLimits.Default.MaxDecompressedBytes;

    private readonly List<byte> _bytes = [];

    public int Length => _bytes.Count;

    public ReadOnlySpan<byte> Written => CollectionsMarshal.AsSpan(_bytes);

    public void WriteByte(int value) => Reserve(1)[0] = (byte)value;

    public void WriteUInt16(int value) => BinaryPrimitives.WriteUInt16BigEndian(Reserve(2), (ushort)value);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32BigEndian(Reserve(4), value);

    public void Write(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Reserve(bytes.Length));

    public void Align(int size) => Reserve((size - (Length % size)) % size).Clear();

    public void Truncate(int length) => CollectionsMarshal.SetCount(_bytes, length);

    public byte[] ToArray() => [.. _bytes];

    private Span<byte> Reserve(int count)
    {
        int start = Length;
        if (count > MaxBytes - start)
            throw new ImageLimitExceededException($"The font subset takes more than {MaxBytes} bytes.");
        CollectionsMarshal.SetCount(_bytes, start + count);
        return CollectionsMarshal.AsSpan(_bytes)[start..];
    }
}
