using System.Globalization;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Ocr.Models;

/// <summary>A character, or several that belong together, that a model knows.</summary>
/// <param name="Text">What is written.</param>
/// <param name="IsDigit">Whether it is a digit.</param>
/// <param name="IsSpaceDelimited">Whether words of its script have spaces between them.</param>
internal readonly record struct ModelCharacter(string Text, bool IsDigit, bool IsSpaceDelimited);

/// <summary>The characters of a model, after <c>UNICHARSET</c> of Tesseract 5.5.0.</summary>
internal sealed class CharacterSet
{
    internal const int Space = 0;

    private const int DigitFlag = 8;
    private const int MaxCharacters = 1 << 17;
    private const int MaxLine = 1 << 12;

    // Scripts that are written without spaces.
    private static readonly HashSet<string> s_unspaced = new(StringComparer.Ordinal)
    {
        "Han",
        "Thai",
        "Hangul",
        "Hiragana",
        "Katakana",
    };

    private readonly ModelCharacter[] _characters;

    internal CharacterSet(ReadOnlySpan<byte> part)
    {
        if (
            !int.TryParse(TakeLine(ref part).Trim((byte)'\r'), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count is <= 0 or > MaxCharacters
            || count > part.Count((byte)'\n') + 1
        )
            throw new MalformedFileException("The OCR model is damaged: its characters cannot be read.");
        _characters = new ModelCharacter[count];
        IsSpaceDelimited = true;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> line = TakeLine(ref part);
            // Its text, properties, sizes and script, and what is not needed.
            string[] fields = Encoding
                .UTF8.GetString(line[..Math.Min(line.Length, MaxLine)])
                .Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
            if (
                fields.Length < 2
                || !int.TryParse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int properties)
            )
                throw new MalformedFileException("The OCR model is damaged: a character cannot be read.");
            // The sizes, which old models do not have, stand before the script.
            int script = fields.Length > 2 && fields[2].Contains(',', StringComparison.Ordinal) ? 3 : 2;
            string name = script < fields.Length ? fields[script] : "NULL";
            _characters[i] = new ModelCharacter(
                fields[0] == "NULL" ? " " : fields[0],
                (properties & DigitFlag) != 0,
                !s_unspaced.Contains(name)
            );
            HasFromRight |= name is "Arabic" or "Hebrew" or "Syriac" or "Thaana";
            if (name is "Han" or "Katakana" or "Thai")
                IsSpaceDelimited = false;
        }
    }

    private static ReadOnlySpan<byte> TakeLine(ref ReadOnlySpan<byte> rest)
    {
        int end = rest.IndexOf((byte)'\n');
        ReadOnlySpan<byte> line = end < 0 ? rest : rest[..end];
        rest = end < 0 ? [] : rest[(end + 1)..];
        return line;
    }

    internal int Count => _characters.Length;

    internal ModelCharacter this[int character] => _characters[character];

    /// <summary>Whether some of the characters are written from right to left.</summary>
    internal bool HasFromRight { get; }

    /// <summary>Whether words of the language have spaces between them.</summary>
    internal bool IsSpaceDelimited { get; }
}
