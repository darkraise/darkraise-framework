using System.Buffers.Binary;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Filters;

/// <summary>The filters that write bytes as text, and runs of equal bytes.</summary>
internal static class TextFilters
{
    internal static void DecodeHex(ReadOnlySpan<byte> data, FilterOutput output)
    {
        Span<byte> one = stackalloc byte[1];
        int high = -1;
        foreach (byte value in data)
        {
            if (value == '>')
                break;
            int digit = PdfReader.HexValue(value);
            if (digit < 0)
                continue;
            if (high < 0)
            {
                high = digit;
                continue;
            }

            one[0] = (byte)((high << 4) | digit);
            output.Write(one);
            high = -1;
        }

        if (high < 0)
            return;
        one[0] = (byte)(high << 4);
        output.Write(one);
    }

    internal static void DecodeBase85(ReadOnlySpan<byte> data, FilterOutput output)
    {
        Span<byte> four = stackalloc byte[4];
        uint group = 0;
        int count = 0;
        data = data.TrimStart(" \t\r\n\f\0"u8);
        if (data.StartsWith("<~"u8))
            data = data[2..];
        foreach (byte value in data)
        {
            if (value == '~')
                break;
            if (value == 'z' && count == 0)
            {
                four.Clear();
                output.Write(four);
                continue;
            }

            if (value is < (byte)'!' or > (byte)'u')
                continue;
            group = unchecked((group * 85) + value - '!');
            if (++count < 5)
                continue;
            BinaryPrimitives.WriteUInt32BigEndian(four, group);
            output.Write(four);
            group = 0;
            count = 0;
        }

        // A last group of n digits holds n - 1 bytes.
        if (count < 2)
            return;
        for (int i = count; i < 5; i++)
            group = unchecked((group * 85) + 84);
        BinaryPrimitives.WriteUInt32BigEndian(four, group);
        output.Write(four[..(count - 1)]);
    }

    internal static void DecodeRunLength(ReadOnlySpan<byte> data, FilterOutput output)
    {
        const int End = 128;
        while (data.Length > 0 && data[0] != End)
        {
            int length = data[0];
            data = data[1..];
            if (length < End)
            {
                int copied = Math.Min(length + 1, data.Length);
                output.Write(data[..copied]);
                data = data[copied..];
            }
            else if (data.Length > 0)
            {
                int repeated = 257 - length;
                output.GetSpan(repeated).Fill(data[0]);
                output.Advance(repeated);
                data = data[1..];
            }
        }
    }
}
