using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>Unpacks the text of a book, after foliate-js (MIT; John Factotum).</summary>
internal static class MobiText
{
    /// <summary>The whole text: the markup, and in version 8 the styles and drawings behind it.</summary>
    /// <param name="database">The file.</param>
    /// <param name="start">The record in which the book begins.</param>
    /// <param name="header">What that record says.</param>
    /// <param name="options">The limits.</param>
    internal static byte[] Read(PalmDatabase database, int start, MobiHeader header, KindleOptions options)
    {
        var text = new TextBuffer(Math.Min(options.MaxTextBytes, Array.MaxLength), database.Opening);
        HuffmanPhrases? phrases = header.Compression switch
        {
            1 or 2 => null,
            0x4448 => new HuffmanPhrases(database, start, header),
            _ => throw new UnsupportedFormatException($"The text of the book is packed with method {header.Compression}."),
        };
        for (int i = 1; i <= header.TextRecords; i++)
        {
            byte[] record = database.Record(start + i);
            ReadOnlySpan<byte> packed = WithoutExtras(record, header.Extras);
            if (phrases is not null)
                phrases.Unpack(packed, text);
            else if (header.Compression == 2)
                Unpack(packed, text);
            else
                text.Add(packed);
        }

        return text.Written.ToArray();
    }

    /// <summary>Text without markup as HTML, with a paragraph for each line.</summary>
    internal static byte[] WithParagraphs(byte[] text)
    {
        if (text.AsSpan().IndexOf("</"u8) >= 0)
            return text;
        var html = new MemoryStream(text.Length + 1024);
        foreach (Range line in text.AsSpan().Split((byte)'\n'))
        {
            ReadOnlySpan<byte> left = text.AsSpan(line).Trim(" \t\r\0"u8);
            if (left.IsEmpty)
                continue;
            html.Write("<p>"u8);
            for (int special; (special = left.IndexOfAny((byte)'<', (byte)'&')) >= 0; left = left[(special + 1)..])
            {
                html.Write(left[..special]);
                html.Write(left[special] == '<' ? "&lt;"u8 : "&amp;"u8);
            }

            html.Write(left);
            html.Write("</p>\n"u8);
        }

        return html.ToArray();
    }

    private static void Unpack(ReadOnlySpan<byte> packed, TextBuffer text)
    {
        int start = text.Length;
        for (int i = 0; i < packed.Length; i++)
        {
            byte code = packed[i];
            switch (code)
            {
                case >= 1 and <= 8:
                    int count = Math.Min(code, packed.Length - i - 1);
                    text.Add(packed.Slice(i + 1, count));
                    i += count;
                    break;
                case < 0x80:
                    text.Add(code);
                    break;
                case >= 0xC0:
                    text.Add((byte)' ');
                    text.Add((byte)(code ^ 0x80));
                    break;
                default:
                    if (++i == packed.Length)
                        return;
                    int pair = ((code << 8) | packed[i]) & 0x3FFF,
                        distance = pair >> 3;
                    if (distance == 0 || distance > text.Length - start)
                        throw PalmDatabase.Damaged("its text refers to what is not there");
                    text.Repeat(distance, (pair & 7) + 3);
                    break;
            }
        }
    }

    // Behind the text of a record stand entries that end with their own length, and the rest of a letter that was cut.
    private static ReadOnlySpan<byte> WithoutExtras(ReadOnlySpan<byte> record, uint extras)
    {
        for (int i = BitOperations.PopCount(extras >> 1); i > 0 && !record.IsEmpty; i--)
        {
            int length = 0;
            foreach (byte part in record[^Math.Min(4, record.Length)..])
                length = ((part & 0x80) != 0 ? 0 : length << 7) | (part & 0x7F);
            record = record[..^Math.Min(length, record.Length)];
        }

        if ((extras & 1) != 0 && !record.IsEmpty)
            record = record[..^Math.Min((record[^1] & 3) + 1, record.Length)];
        return record;
    }
}
