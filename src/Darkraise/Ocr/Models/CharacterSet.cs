using System.Globalization;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Ocr.Models;

/// <summary>A character, or several that belong together, that a model knows.</summary>
/// <param name="Text">What is written.</param>
/// <param name="IsDigit">Whether it is a digit.</param>
/// <param name="IsSpaceDelimited">Whether words of its script have spaces between them.</param>
/// <param name="Direction">Its direction, as ICU numbers them.</param>
internal readonly record struct ModelCharacter(string Text, bool IsDigit, bool IsSpaceDelimited, int Direction);

/// <summary>The characters of a model, after <c>UNICHARSET</c> of Tesseract 5.5.0.</summary>
internal sealed class CharacterSet
{
    internal const int Space = 0;

    private const int DigitFlag = 8;
    private const int MaxCharacters = 1 << 17;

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
        string[] lines = Encoding.UTF8.GetString(part).Split('\n');
        if (
            !int.TryParse(lines[0].AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count is <= 0 or > MaxCharacters
            || count > lines.Length - 1
        )
            throw new MalformedFileException("The OCR model is damaged: its characters cannot be read.");
        _characters = new ModelCharacter[count];
        IsSpaceDelimited = true;
        for (int i = 0; i < count; i++)
        {
            string[] fields = lines[i + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (
                fields.Length < 2
                || !int.TryParse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int properties)
            )
                throw new MalformedFileException("The OCR model is damaged: a character cannot be read.");
            // The sizes, which old models do not have, stand before the script.
            int script = fields.Length > 2 && fields[2].Contains(',', StringComparison.Ordinal) ? 3 : 2;
            string name = script < fields.Length ? fields[script] : "NULL";
            int direction = 0;
            if (script + 2 < fields.Length)
                _ = int.TryParse(fields[script + 2], NumberStyles.None, CultureInfo.InvariantCulture, out direction);
            _characters[i] = new ModelCharacter(
                fields[0] == "NULL" ? " " : fields[0],
                (properties & DigitFlag) != 0,
                !s_unspaced.Contains(name),
                direction
            );
            if (name is "Han" or "Katakana" or "Thai")
                IsSpaceDelimited = false;
        }
    }

    internal int Count => _characters.Length;

    internal ModelCharacter this[int character] => _characters[character];

    /// <summary>Whether words of the language have spaces between them.</summary>
    internal bool IsSpaceDelimited { get; }
}
