using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Pdf.Objects;

/// <summary>Reads the texts of a file that are outside of pages, such as titles (ISO 32000-2, 7.9.2.2).</summary>
internal static class TextString
{
    private const char LanguageMark = '\u001B';

    /// <summary>The text of a string; what has no character is left out, and so are the marks of languages.</summary>
    /// <remarks>Its size is counted each time, since a file may name one string any number of times.</remarks>
    internal static string Read(ReadOnlySpan<byte> bytes, PdfWork work)
    {
        work.Charge(2L * bytes.Length);
        switch (bytes)
        {
            case [0xFE, 0xFF, ..]:
                return RemoveLanguages(ReadUnits(bytes[2..], isBigEndian: true));
            case [0xFF, 0xFE, ..]:
                return RemoveLanguages(ReadUnits(bytes[2..], isBigEndian: false));
            case [0xEF, 0xBB, 0xBF, ..]:
                return RemoveLanguages(Encoding.UTF8.GetString(bytes[3..]));
        }

        var text = new StringBuilder(bytes.Length);
        foreach (byte value in bytes)
        {
            if (PdfDocEncoding.GetCharacter(value) is not '\0' and char character)
                text.Append(character);
        }

        return text.ToString();
    }

    private static string ReadUnits(ReadOnlySpan<byte> bytes, bool isBigEndian)
    {
        var text = new StringBuilder(bytes.Length / 2);
        for (; bytes.Length >= 2; bytes = bytes[2..])
        {
            text.Append(
                (char)(isBigEndian ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : BinaryPrimitives.ReadUInt16LittleEndian(bytes))
            );
        }

        return text.ToString();
    }

    // A language is named between two marks.
    private static string RemoveLanguages(string text)
    {
        if (!text.Contains(LanguageMark))
            return text;
        string[] parts = text.Split(LanguageMark);
        return string.Concat(parts.Where((_, index) => index % 2 == 0));
    }
}
