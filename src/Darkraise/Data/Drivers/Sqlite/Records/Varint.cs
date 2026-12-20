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
}
