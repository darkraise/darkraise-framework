using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// SQLite's variable-length integer (fileformat2 §1.6): one to nine bytes, big-endian, seven bits a byte except the
// ninth, which gives all eight.
[Experimental("DRDATA001")]
internal static class Varint
{
    public const int MaxLength = 9;

    // The bytes read, or 0 when the span ends first.
    public static int Read(ReadOnlySpan<byte> source, out long value)
    {
        if (source.Length > 0 && source[0] < 0x80)
        {
            value = source[0];
            return 1;
        }
        ulong result = 0;
        for (int i = 0; i < MaxLength - 1; i++)
        {
            if (i >= source.Length)
            {
                value = 0;
                return 0;
            }
            byte b = source[i];
            result = (result << 7) | (uint)(b & 0x7F);
            if (b < 0x80)
            {
                value = (long)result;
                return i + 1;
            }
        }
        if (source.Length < MaxLength)
        {
            value = 0;
            return 0;
        }
        value = (long)((result << 8) | source[MaxLength - 1]);
        return MaxLength;
    }

    public static int Length(long value)
    {
        ulong v = (ulong)value;
        if ((v & 0xFF00_0000_0000_0000UL) != 0)
            return MaxLength;
        int length = 1;
        while ((v >>= 7) != 0)
            length++;
        return length;
    }

    // Writes the value in Length(value) bytes and returns that count.
    public static int Write(Span<byte> destination, long value)
    {
        ulong v = (ulong)value;
        if ((v & 0xFF00_0000_0000_0000UL) != 0)
        {
            destination[MaxLength - 1] = (byte)v;
            v >>= 8;
            for (int i = MaxLength - 2; i >= 0; i--)
            {
                destination[i] = (byte)((v & 0x7F) | 0x80);
                v >>= 7;
            }
            return MaxLength;
        }
        int length = Length(value);
        for (int i = length - 1; i >= 0; i--)
        {
            destination[i] = (byte)((v & 0x7F) | (i == length - 1 ? 0u : 0x80u));
            v >>= 7;
        }
        return length;
    }
}
