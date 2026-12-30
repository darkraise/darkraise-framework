using System.Globalization;
using System.Numerics;

namespace Darkraise.Layout.Painting;

/// <summary>
/// Reads the numbers, lists and functions of SVG's geometry attributes (SVG 2 §4.2, §8.3.7 and §9.3): white space and one
/// comma stand between numbers, or nothing where the next number's start ends the one before.
/// </summary>
internal ref struct SvgReader(ReadOnlySpan<char> text)
{
    private ReadOnlySpan<char> _rest = text;

    internal bool IsAtEnd
    {
        get
        {
            SkipSpace();
            return _rest.IsEmpty;
        }
    }

    // The next character that is neither white space nor a comma, which stays; '\0' at the end.
    internal char Peek()
    {
        SkipSeparator();
        return _rest.IsEmpty ? '\0' : _rest[0];
    }

    internal char Take()
    {
        char next = Peek();
        if (next != '\0')
            _rest = _rest[1..];
        return next;
    }

    internal bool TryNumber(out float value)
    {
        SkipSeparator();
        value = 0;
        int end = NumberLength(_rest);
        if (end == 0 || !float.TryParse(_rest[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return false;
        _rest = _rest[end..];
        return float.IsFinite(value);
    }

    // As many numbers as asked for; false when one is missing.
    internal bool TryNumbers(scoped Span<float> values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (!TryNumber(out float value))
                return false;
            values[i] = value;
        }
        return true;
    }

    // An arc's flag is one digit, which the next number may follow at once.
    internal bool TryFlag(out bool flag)
    {
        flag = Peek() == '1';
        if (Peek() is not ('0' or '1'))
            return false;
        _rest = _rest[1..];
        return true;
    }

    private bool TryName(out ReadOnlySpan<char> name)
    {
        SkipSeparator();
        int end = 0;
        while (end < _rest.Length && char.IsAsciiLetter(_rest[end]))
            end++;
        name = _rest[..end];
        _rest = _rest[end..];
        return end > 0;
    }

    private void SkipSpace() => _rest = _rest.TrimStart(" \t\n\r\f");

    private void SkipSeparator()
    {
        SkipSpace();
        if (_rest is [',', ..])
        {
            _rest = _rest[1..];
            SkipSpace();
        }
    }

    private static int Digits(ReadOnlySpan<char> text, int from)
    {
        while (from < text.Length && char.IsAsciiDigit(text[from]))
            from++;
        return from;
    }

    private static int NumberLength(ReadOnlySpan<char> text)
    {
        int start = text is ['+' or '-', ..] ? 1 : 0;
        int whole = Digits(text, start);
        int end = whole < text.Length && text[whole] == '.' ? Digits(text, whole + 1) : whole;
        if (end - start < (end > whole ? 2 : 1))
            return 0;
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            int sign = end + 1 < text.Length && text[end + 1] is '+' or '-' ? 2 : 1;
            int exponent = Digits(text, end + sign);
            if (exponent > end + sign)
                return exponent;
        }
        return end;
    }

    private static readonly System.Buffers.SearchValues<char> Separators = System.Buffers.SearchValues.Create(" \t\n\r\f,");

    // The lengths of a list, at most as many as asked for; it ends at one that does not read.
    internal static List<float> Lengths(string? text, float basis, double fontSize, int most)
    {
        var lengths = new List<float>();
        ReadOnlySpan<char> rest = text;
        while (lengths.Count < most)
        {
            rest = rest.TrimStart(" \t\n\r\f,");
            int end = rest.IndexOfAny(Separators);
            ReadOnlySpan<char> item = end < 0 ? rest : rest[..end];
            if (item.IsEmpty || Length(item.ToString(), basis, fontSize) is not { } length)
                break;
            lengths.Add(length);
            rest = rest[item.Length..];
        }
        return lengths;
    }

    /// <summary>A length in user units; percentages are of <paramref name="basis"/>. Null when it is no length.</summary>
    internal static float? Length(string? text, float basis, double fontSize)
    {
        if (text is null)
            return null;
        var reader = new SvgReader(text);
        if (!reader.TryNumber(out float value))
            return null;
        ReadOnlySpan<char> unit = reader._rest.Trim(" \t\n\r\f");
        double? factor =
            unit.IsEmpty || Is(unit, "px") ? 1
            : unit is "%" ? basis / 100.0
            : Is(unit, "em") ? fontSize
            : Is(unit, "ex") ? fontSize / 2
            : Is(unit, "in") ? 96
            : Is(unit, "cm") ? 96 / 2.54
            : Is(unit, "mm") ? 96 / 25.4
            : Is(unit, "pt") ? 96 / 72.0
            : Is(unit, "pc") ? 16
            : null;
        float length = (float)(value * (factor ?? double.NaN));
        return float.IsFinite(length) ? length : null;

        static bool Is(ReadOnlySpan<char> unit, string name) => unit.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What a <c>transform</c> attribute makes of a point; the identity when it is not valid.</summary>
    internal static Matrix3x2 Transform(string? text)
    {
        Matrix3x2 whole = Matrix3x2.Identity;
        if (text is null)
            return whole;
        var reader = new SvgReader(text);
        Span<float> v = stackalloc float[6];
        while (!reader.IsAtEnd)
        {
            if (!reader.TryName(out ReadOnlySpan<char> name) || reader.Take() != '(')
                return Matrix3x2.Identity;
            int count = 0;
            while (count < v.Length && reader.TryNumber(out float value))
                v[count++] = value;
            if (reader.Take() != ')')
                return Matrix3x2.Identity;
            Matrix3x2? one = (name.ToString(), count) switch
            {
                ("matrix", 6) => new Matrix3x2(v[0], v[1], v[2], v[3], v[4], v[5]),
                ("translate", 1) => Matrix3x2.CreateTranslation(v[0], 0),
                ("translate", 2) => Matrix3x2.CreateTranslation(v[0], v[1]),
                ("scale", 1) => Matrix3x2.CreateScale(v[0]),
                ("scale", 2) => Matrix3x2.CreateScale(v[0], v[1]),
                ("rotate", 1) => Matrix3x2.CreateRotation(Radians(v[0])),
                ("rotate", 3) => Matrix3x2.CreateRotation(Radians(v[0]), new Vector2(v[1], v[2])),
                ("skewX", 1) => Matrix3x2.CreateSkew(Radians(v[0]), 0),
                ("skewY", 1) => Matrix3x2.CreateSkew(0, Radians(v[0])),
                _ => null,
            };
            if (one is not { } matrix)
                return Matrix3x2.Identity;
            whole = matrix * whole;
        }
        return whole;
    }

    internal static float Radians(float degrees) => degrees * (MathF.PI / 180);

    /// <summary>
    /// How a viewport of a size shows its content (SVG 2 §8.2): the matrix from its user units, and the size percentages
    /// are of. Null when the viewBox has no area, which draws nothing.
    /// </summary>
    internal static (Matrix3x2 Matrix, Vector2 Size)? View(string? viewBox, string? aspect, float width, float height)
    {
        Span<float> box = stackalloc float[4];
        if (viewBox is null || !new SvgReader(viewBox).TryNumbers(box))
            return (Matrix3x2.Identity, new Vector2(width, height));
        if (box[2] <= 0 || box[3] <= 0)
            return null;
        float x = width / box[2];
        float y = height / box[3];
        string align = "xMidYMid";
        if (aspect is not null)
        {
            string[] words = aspect.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0)
                align = words[0];
            if (align != "none")
                x = y = words is [_, "slice", ..] ? Math.Max(x, y) : Math.Min(x, y);
        }
        else
            x = y = Math.Min(x, y);
        float Placed(float room, string start, string end) =>
            align == "none" || align.Contains(start, StringComparison.Ordinal) ? 0
            : align.Contains(end, StringComparison.Ordinal) ? room
            : room / 2;
        return (
            new Matrix3x2(
                x,
                0,
                0,
                y,
                Placed(width - box[2] * x, "xMin", "xMax") - box[0] * x,
                Placed(height - box[3] * y, "YMin", "YMax") - box[1] * y
            ),
            new Vector2(box[2], box[3])
        );
    }
}
