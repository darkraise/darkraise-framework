// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/stream.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;

namespace Darkraise.Graphics.Svg.Syntax;

/// <summary>Reads the values of SVG attributes from left to right. A method that fails leaves the position anywhere.</summary>
internal ref struct SvgReader(ReadOnlySpan<char> text)
{
    private readonly ReadOnlySpan<char> _text = text;

    internal int Position { get; set; }

    internal readonly bool AtEnd => Position >= _text.Length;

    internal readonly char Current => Position < _text.Length ? _text[Position] : '\0';

    internal readonly ReadOnlySpan<char> Rest => _text[Math.Min(Position, _text.Length)..];

    internal static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

    internal readonly ReadOnlySpan<char> Since(int start) => _text[start..Position];

    internal void SkipSpaces()
    {
        while (Position < _text.Length && IsSpace(_text[Position]))
            Position++;
    }

    internal readonly bool StartsWith(string expected) => Rest.StartsWith(expected, StringComparison.Ordinal);

    internal bool TryTake(char expected)
    {
        if (AtEnd || _text[Position] != expected)
            return false;
        Position++;
        return true;
    }

    internal bool TryTake(string expected)
    {
        if (!StartsWith(expected))
            return false;
        Position += expected.Length;
        return true;
    }

    /// <summary>Skips spaces and takes the character if it is next.</summary>
    internal bool TryTakeAfterSpaces(char expected)
    {
        SkipSpaces();
        return TryTake(expected);
    }

    /// <summary>Whether nothing but spaces is left.</summary>
    internal bool IsDone()
    {
        SkipSpaces();
        return AtEnd;
    }

    /// <summary>The run of ASCII letters, digits, hyphens and underscores that comes next, which may be empty.</summary>
    internal ReadOnlySpan<char> TakeName()
    {
        int start = Position;
        while (Position < _text.Length && (char.IsAsciiLetterOrDigit(_text[Position]) || _text[Position] is '-' or '_'))
            Position++;
        return Since(start);
    }

    /// <summary>A CSS identifier, or nothing.</summary>
    internal ReadOnlySpan<char> TakeIdentifier()
    {
        int start = Position;
        TryTake('-');
        if (AtEnd || !IsNameStart(Current))
        {
            Position = start;
            return default;
        }

        while (
            Position < _text.Length
            && (IsNameStart(_text[Position]) || char.IsAsciiDigit(_text[Position]) || _text[Position] == '-')
        )
            Position++;
        return Since(start);
    }

    /// <summary>A string in quotes.</summary>
    internal bool TryReadString(out ReadOnlySpan<char> value)
    {
        value = default;
        char quote = Current;
        if (quote is not ('\'' or '"'))
            return false;
        int start = ++Position;
        for (char before = quote; Position < _text.Length; before = _text[Position++])
        {
            if (_text[Position] != quote || before == '\\')
                continue;
            value = Since(start);
            Position++;
            return true;
        }

        return false;
    }

    internal void SkipSeparator()
    {
        SkipSpaces();
        TryTake(',');
    }

    internal bool TryReadNumber(out double value)
    {
        value = 0;
        SkipSpaces();
        int start = Position;
        if (Current is '+' or '-')
            Position++;
        if (!char.IsAsciiDigit(Current) && Current != '.')
            return false;
        SkipDigits();
        if (TryTake('.'))
            SkipDigits();
        if (Current is 'e' or 'E')
        {
            char next = Position + 1 < _text.Length ? _text[Position + 1] : '\0';
            // The units em and ex begin with an e too.
            if (next is not ('m' or 'x'))
            {
                Position++;
                if (Current is '+' or '-')
                    Position++;
                else if (!char.IsAsciiDigit(Current))
                    return false;
                SkipDigits();
            }
        }

        return double.TryParse(Since(start), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    /// <summary>A number and the comma after it, if there is one.</summary>
    internal bool TryReadListNumber(out double value)
    {
        value = 0;
        if (AtEnd || !TryReadNumber(out value))
            return false;
        SkipSeparator();
        return true;
    }

    /// <summary>A number, or a percentage as its share of one.</summary>
    internal bool TryReadShare(out double value)
    {
        if (!TryReadNumber(out value))
            return false;
        if (TryTake('%'))
            value /= 100;
        return true;
    }

    internal bool TryReadListShare(out double value)
    {
        if (!TryReadShare(out value))
            return false;
        SkipSeparator();
        return true;
    }

    internal bool TryReadLength(out SvgLength length)
    {
        length = default;
        if (!TryReadNumber(out double number))
            return false;
        SvgUnit unit = SvgUnit.None;
        if (TryTake('%'))
        {
            unit = SvgUnit.Percent;
        }
        else if (Rest.Length >= 2)
        {
            unit = Rest[..2] switch
            {
                "em" => SvgUnit.Em,
                "ex" => SvgUnit.Ex,
                "px" => SvgUnit.Px,
                "in" => SvgUnit.In,
                "cm" => SvgUnit.Cm,
                "mm" => SvgUnit.Mm,
                "pt" => SvgUnit.Pt,
                "pc" => SvgUnit.Pc,
                _ => SvgUnit.None,
            };
            Position += unit == SvgUnit.None ? 0 : 2;
        }

        length = new SvgLength(number, unit);
        return true;
    }

    internal bool TryReadListLength(out SvgLength length)
    {
        length = default;
        if (AtEnd || !TryReadLength(out length))
            return false;
        SkipSeparator();
        return true;
    }

    /// <summary>An angle in degrees.</summary>
    /// <param name="degrees">The angle.</param>
    /// <param name="needsUnit">Whether a number other than zero without a unit is refused.</param>
    internal bool TryReadAngle(out double degrees, bool needsUnit = false)
    {
        if (!TryReadNumber(out degrees))
            return false;
        if (TryTake("deg"))
            return true;
        if (TryTake("grad"))
            degrees *= 0.9;
        else if (TryTake("rad"))
            degrees = degrees * 180 / Math.PI;
        else if (TryTake("turn"))
            degrees *= 360;
        else
            return !needsUnit || degrees == 0;
        return true;
    }

    /// <summary>The id in <c>url(#id)</c>.</summary>
    internal bool TryReadUrl(out ReadOnlySpan<char> id)
    {
        id = default;
        SkipSpaces();
        if (!TryTake("url("))
            return false;
        SkipSpaces();
        char quote = Current is '\'' or '"' ? Current : '\0';
        if (quote != '\0')
        {
            Position++;
            SkipSpaces();
        }

        if (!TryTake('#'))
            return false;
        int start = Position;
        while (!AtEnd && (quote != '\0' ? Current != quote : Current is not (' ' or ')')))
            Position++;
        id = Since(start);
        if (quote != '\0')
            id = id.TrimEnd();
        if (id.IsEmpty || id.ContainsAny('\'', '"'))
            return false;
        SkipSpaces();
        if (quote != '\0' && !TryTake(quote))
            return false;
        return TryTakeAfterSpaces(')');
    }

    private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_' || c > 237;

    private void SkipDigits()
    {
        while (Position < _text.Length && char.IsAsciiDigit(_text[Position]))
            Position++;
    }
}
