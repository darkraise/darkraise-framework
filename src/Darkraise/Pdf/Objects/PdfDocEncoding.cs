namespace Darkraise.Pdf.Objects;

/// <summary>The one-byte encoding of texts outside of pages (ISO 32000-2, annex D.3).</summary>
internal static class PdfDocEncoding
{
    // From 0x18 to 0x1F, and from 0x80 to 0xA0; the other bytes are Latin-1's. 0x9F has no character.
    private const string Low = "\u02D8\u02C7\u02C6\u02D9\u02DD\u02DB\u02DA\u02DC";
    private const string High =
        "\u2022\u2020\u2021\u2026\u2014\u2013\u0192\u2044\u2039\u203A\u2212\u2030\u201E\u201C\u201D\u2018"
        + "\u2019\u201A\u2122\uFB01\uFB02\u0141\u0152\u0160\u0178\u017D\u0131\u0142\u0153\u0161\u017E\uFFFD\u20AC";

    /// <summary>The bytes of a text, a question mark for each character the encoding lacks.</summary>
    internal static byte[] GetBytes(string text) => [.. text.Select(GetByte)];

    /// <summary>The character of a byte; U+0000 when it has none.</summary>
    internal static char GetCharacter(byte value) =>
        value switch
        {
            >= 0x18 and < 0x20 => Low[value - 0x18],
            0x7F or 0x9F or 0xAD => '\0',
            >= 0x80 and <= 0xA0 => High[value - 0x80],
            _ => (char)value,
        };

    private static byte GetByte(char character)
    {
        int low = Low.IndexOf(character),
            high = High.IndexOf(character);
        return low >= 0 ? (byte)(0x18 + low)
            : high >= 0 ? (byte)(0x80 + high)
            : character <= 0xFF ? (byte)character
            : (byte)'?';
    }
}
