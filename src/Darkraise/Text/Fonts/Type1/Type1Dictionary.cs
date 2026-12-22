using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Type1;

// What the plain text of a Type1 font says: the font dictionary and its FontInfo. Of a name defined twice the last value
// stands, as it would if the text were run.
internal sealed class Type1Dictionary
{
    private const int LongestKey = 32;
    private const int MostNumbers = 6;

    // What the interpreters of Type1 fonts assume.
    private static readonly FontMatrix DefaultMatrix = new(0.001, 0, 0, 0.001, 0, 0);

    private Type1Dictionary() { }

    public required PostScriptDescription Description { get; init; }

    // The glyph name of each of 256 character codes, null for a code without one; null as a whole when the font has no
    // encoding, or names one that PostScript does not define.
    public IReadOnlyList<string?>? Encoding { get; private init; }

    // Where the text after the operator `eexec` starts.
    public int EncryptedStart { get; private init; }

    public static Type1Dictionary Parse(ReadOnlySpan<byte> text, LoadContext context)
    {
        var description = new PostScriptDescription { Matrix = DefaultMatrix };
        IReadOnlyList<string?>? encoding = null;
        var scanner = new PostScriptScanner(text, context);
        while (scanner.Next())
        {
            if (scanner.IsWord("eexec"u8))
            {
                return new Type1Dictionary
                {
                    Description = description,
                    Encoding = encoding,
                    EncryptedStart = scanner.Position,
                };
            }

            if (scanner.Kind != PostScriptToken.Name || scanner.Text.Length > LongestKey)
            {
                scanner.SkipNested();
                continue;
            }

            string key = System.Text.Encoding.Latin1.GetString(scanner.Text);
            switch (key)
            {
                case "WeightVector" or "BlendDesignPositions" or "Blend":
                    throw new UnsupportedFormatException(
                        "The data is a Multiple Master Type1 font, a kind this module does not read."
                    );
                case "CIDFontName" or "CIDFontType":
                    throw new UnsupportedFormatException("The data is a CID-keyed Type1 font, a kind this module does not read.");
                case "FontType":
                    if (ReadNumber(ref scanner) is { } type and not 1)
                    {
                        throw new UnsupportedFormatException($"The data is a PostScript font of type {type}; type 1 is read.");
                    }

                    break;
                case "FontName":
                    description = description with { PostScriptName = ReadText(ref scanner) ?? description.PostScriptName };
                    break;
                case "FamilyName":
                    description = description with { FamilyName = ReadText(ref scanner) ?? description.FamilyName };
                    break;
                case "FullName":
                    description = description with { FullName = ReadText(ref scanner) ?? description.FullName };
                    break;
                case "version":
                    description = description with { Version = ReadText(ref scanner) ?? description.Version };
                    break;
                case "Weight":
                    description = description with { Weight = ReadText(ref scanner) ?? description.Weight };
                    break;
                case "ItalicAngle":
                    description = description with { ItalicAngle = ReadNumber(ref scanner) ?? description.ItalicAngle };
                    break;
                case "isFixedPitch":
                    description = description with { IsFixedPitch = scanner.Next() && scanner.IsWord("true"u8) };
                    break;
                case "UnderlinePosition":
                    description = description with
                    {
                        UnderlinePosition = ReadNumber(ref scanner) ?? description.UnderlinePosition,
                    };
                    break;
                case "UnderlineThickness":
                    description = description with
                    {
                        UnderlineThickness = ReadNumber(ref scanner) ?? description.UnderlineThickness,
                    };
                    break;
                case "FontBBox":
                    description = ReadNumbers(ref scanner, key) switch
                    {
                        null => description,
                        [var xMin, var yMin, var xMax, var yMax] => description with
                        {
                            Bounds = new FontBounds((float)xMin, (float)yMin, (float)xMax, (float)yMax),
                        },
                        _ => throw Damaged(key),
                    };
                    break;
                case "FontMatrix":
                    description = ReadNumbers(ref scanner, key) switch
                    {
                        null => description,
                        [var a, var b, var c, var d, var e, var f] => description with
                        {
                            Matrix = new FontMatrix(a, b, c, d, e, f),
                        },
                        _ => throw Damaged(key),
                    };
                    break;
                case "Encoding":
                    encoding = Type1Encoding.Read(ref scanner) ?? encoding;
                    break;
            }
        }

        throw new MalformedFileException("The Type1 font has no encrypted part.");
    }

    private static string? ReadText(ref PostScriptScanner scanner)
    {
        scanner.Next();
        scanner.SkipNested();
        return scanner.Kind is PostScriptToken.String or PostScriptToken.Name ? scanner.Decode() : null;
    }

    private static double? ReadNumber(ref PostScriptScanner scanner)
    {
        scanner.Next();
        scanner.SkipNested();
        return scanner.TryGetNumber(out double value) ? Checked(value) : null;
    }

    // The numbers of an array or a procedure; null when neither follows.
    private static double[]? ReadNumbers(ref PostScriptScanner scanner, string key)
    {
        scanner.Next();
        if (scanner.Kind is not (PostScriptToken.OpenArray or PostScriptToken.OpenProcedure))
        {
            return null;
        }

        var numbers = new List<double>(MostNumbers);
        while (scanner.Next() && scanner.Kind is not (PostScriptToken.CloseArray or PostScriptToken.CloseProcedure))
        {
            if (numbers.Count == MostNumbers || !scanner.TryGetNumber(out double value))
            {
                throw Damaged(key);
            }

            numbers.Add(Checked(value));
        }

        return [.. numbers];
    }

    // The dictionary's numbers are given out as floats, or scale some.
    private static double Checked(double value) =>
        float.IsFinite((float)value)
            ? value
            : throw new MalformedFileException($"The Type1 font's dictionary holds the number {value}, which is too large.");

    private static MalformedFileException Damaged(string key) => new($"The {key} of the Type1 font is not a list of numbers.");
}
