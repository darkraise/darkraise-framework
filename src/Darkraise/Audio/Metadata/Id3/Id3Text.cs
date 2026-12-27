using System.Text;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The texts in the frames of an ID3 tag. Their first byte says how they are written.</summary>
internal static class Id3Text
{
    /// <summary>Reads all texts that stand in a row, without empty ones at the end.</summary>
    internal static List<string> ReadAll(TagSource source, byte kind, ReadOnlySpan<byte> data)
    {
        var texts = new List<string>();
        while (data.Length > 0)
        {
            source.CountItem();
            texts.Add(Read(kind, ref data));
        }

        while (texts.Count > 0 && texts[^1].Length == 0)
            texts.RemoveAt(texts.Count - 1);
        return texts;
    }

    /// <summary>Reads the first text.</summary>
    internal static string ReadFirst(byte kind, ReadOnlySpan<byte> data) => Read(kind, ref data);

    /// <summary>Reads a text up to the 0 that ends it, or to the end.</summary>
    internal static string Read(byte kind, ref ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> text = data;
        if (kind is 1 or 2)
        {
            int end = 0;
            while (end + 1 < data.Length && (data[end] | data[end + 1]) != 0)
                end += 2;
            bool hasEnd = end + 1 < data.Length;
            text = data[..(hasEnd ? end : data.Length & ~1)];
            data = hasEnd ? data[(end + 2)..] : [];
            // Some programs leave the order out; it is that of Windows then.
            bool isBig = kind == 2;
            if (text.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            {
                isBig = false;
                text = text[2..];
            }
            else if (text.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            {
                isBig = true;
                text = text[2..];
            }
            return (isBig ? Encoding.BigEndianUnicode : Encoding.Unicode).GetString(text);
        }

        int zero = data.IndexOf((byte)0);
        if (zero >= 0)
            text = data[..zero];
        data = zero >= 0 ? data[(zero + 1)..] : [];
        return (kind == 3 ? Encoding.UTF8 : Encoding.Latin1).GetString(text);
    }

    /// <summary>Writes texts with a 0 between them, in UTF-8.</summary>
    internal static byte[] Write(params IEnumerable<string> texts) => [3, .. Encoding.UTF8.GetBytes(string.Join('\0', texts))];
}
