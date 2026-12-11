namespace Darkraise.Games.DontStarve.Anim;

using System.Buffers;
using System.Buffers.Binary;
using System.Text;

/// <summary>Raised by every DST format reader on malformed input, and by nothing else.</summary>
public sealed class DstFormatException(long offset, string reason)
    : Darkraise.Imaging.FileFormatException($"{reason} (offset {offset})")
{
    public long Offset { get; } = offset;
    public string Reason { get; } = reason;
}

internal sealed class KleiReader(byte[] data)
{
    private static readonly UTF8Encoding Strict = new(false, true);

    public int Offset { get; private set; }
    public int Remaining => data.Length - Offset;

    private void Need(int count, string what)
    {
        if (count < 0 || count > Remaining)
            throw new DstFormatException(Offset, $"truncated {what}: {count} bytes needed, {Remaining} left");
    }

    public void Magic(string fourCc)
    {
        Need(4, "magic");
        if (Encoding.ASCII.GetString(data, Offset, 4) != fourCc)
            throw new DstFormatException(Offset, $"bad magic, expected {fourCc}");
        Offset += 4;
    }

    public byte U8(string what)
    {
        Need(1, what);
        return data[Offset++];
    }

    public ushort U16(string what)
    {
        Need(2, what);
        ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(Offset));
        Offset += 2;
        return v;
    }

    public uint U32(string what)
    {
        Need(4, what);
        uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(Offset));
        Offset += 4;
        return v;
    }

    public byte[] Bytes(int count, string what)
    {
        Need(count, what);
        byte[] bytes = data.AsSpan(Offset, count).ToArray();
        Offset += count;
        return bytes;
    }

    public float F32(string what) => BitConverter.Int32BitsToSingle((int)U32(what));

    public string Str(string what)
    {
        int start = Offset;
        int length = (int)U32(what + " length");
        if (length < 0)
            throw new DstFormatException(start, $"negative {what} length {length}");
        Need(length, what);
        try
        {
            string s = Strict.GetString(data, Offset, length);
            Offset += length;
            return s;
        }
        catch (DecoderFallbackException)
        {
            throw new DstFormatException(Offset, $"{what} is not valid UTF-8");
        }
    }

    public int Count(string what, int minBytesEach)
    {
        int start = Offset;
        uint count = U32(what + " count");
        if (count > (uint)(Remaining / minBytesEach))
            throw new DstFormatException(start, $"{what} count {count} exceeds the {Remaining} bytes left");
        return (int)count;
    }

    public void End()
    {
        if (Remaining > 0)
            throw new DstFormatException(Offset, $"{Remaining} trailing bytes");
    }
}

internal sealed class KleiWriter
{
    private readonly ArrayBufferWriter<byte> buffer = new();

    public void Raw(ReadOnlySpan<byte> bytes) => buffer.Write(bytes);

    public void U8(byte value) => buffer.Write([value]);

    public void U16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.GetSpan(2), value);
        buffer.Advance(2);
    }

    public void U32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.GetSpan(4), value);
        buffer.Advance(4);
    }

    public void F32(float value) => U32((uint)BitConverter.SingleToInt32Bits(value));

    public void Str(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        U32((uint)bytes.Length);
        buffer.Write(bytes);
    }

    public byte[] ToArray() => buffer.WrittenSpan.ToArray();
}
