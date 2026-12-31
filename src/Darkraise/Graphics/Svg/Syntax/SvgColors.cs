// Origin: https://github.com/linebender/svgtypes/blob/v0.15.3/src/color.rs
// Version: svgtypes 0.15.3, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Css.Values;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Syntax;

/// <summary>Reads colours: names, <c>#</c> notations, <c>rgb()</c> and <c>hsl()</c>.</summary>
internal static class SvgColors
{
    internal static readonly ColorRgba Black = new(0, 0, 0, 255);

    internal static ColorRgba? Parse(ReadOnlySpan<char> text)
    {
        var reader = new SvgReader(text);
        return TryRead(ref reader, out ColorRgba color) && reader.IsDone() ? color : null;
    }

    internal static bool TryRead(ref SvgReader reader, out ColorRgba color)
    {
        color = Black;
        reader.SkipSpaces();
        if (reader.TryTake('#'))
            return TryReadHex(ref reader, out color);
        string name = reader.TakeName().ToString().ToLowerInvariant();
        switch (name)
        {
            case "rgb" or "rgba":
                return reader.TryTake('(') && TryReadRgb(ref reader, out color);
            case "hsl" or "hsla":
                return reader.TryTake('(') && TryReadHsl(ref reader, out color);
            case "transparent":
                color = new ColorRgba(0, 0, 0, 0);
                return true;
            default:
                if (!CssNamedColors.TryGet(name, out CssColor named))
                    return false;
                (byte r, byte g, byte b, byte a) = named.ToBytes();
                color = new ColorRgba(r, g, b, a);
                return true;
        }
    }

    private static bool TryReadHex(ref SvgReader reader, out ColorRgba color)
    {
        color = Black;
        int start = reader.Position;
        while (char.IsAsciiHexDigit(reader.Current))
            reader.Position++;
        ReadOnlySpan<char> digits = reader.Since(start);
        switch (digits.Length)
        {
            case 3 or 4:
                color = new ColorRgba(
                    Short(digits[0]),
                    Short(digits[1]),
                    Short(digits[2]),
                    digits.Length == 4 ? Short(digits[3]) : (byte)255
                );
                return true;
            case 6 or 8:
                color = new ColorRgba(
                    Pair(digits, 0),
                    Pair(digits, 2),
                    Pair(digits, 4),
                    digits.Length == 8 ? Pair(digits, 6) : (byte)255
                );
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadRgb(ref SvgReader reader, out ColorRgba color)
    {
        color = Black;
        if (!reader.TryReadNumber(out double red))
            return false;
        bool isShare = reader.TryTake('%');
        reader.SkipSeparator();
        double green,
            blue;
        if (isShare)
        {
            if (!reader.TryReadListShare(out green) || !reader.TryReadListShare(out blue))
                return false;
            (red, green, blue) = (red / 100 * 255, green * 255, blue * 255);
        }
        else if (!reader.TryReadListNumber(out green) || !reader.TryReadListNumber(out blue))
        {
            return false;
        }

        if (!TryReadAlpha(ref reader, out byte alpha))
            return false;
        color = new ColorRgba(Round(red), Round(green), Round(blue), alpha);
        return true;
    }

    private static bool TryReadHsl(ref SvgReader reader, out ColorRgba color)
    {
        color = Black;
        if (
            !reader.TryReadListNumber(out double hue)
            || !reader.TryReadListShare(out double saturation)
            || !reader.TryReadListShare(out double lightness)
            || !TryReadAlpha(ref reader, out byte alpha)
        )
            return false;
        hue = ((hue % 360) + 360) % 360 / 60;
        saturation = Math.Clamp(saturation, 0, 1);
        lightness = Math.Clamp(lightness, 0, 1);
        double high = lightness <= 0.5 ? lightness * (saturation + 1) : lightness + saturation - (lightness * saturation),
            low = (lightness * 2) - high;
        color = new ColorRgba(
            Round(Channel(low, high, hue + 2) * 255),
            Round(Channel(low, high, hue) * 255),
            Round(Channel(low, high, hue - 2) * 255),
            alpha
        );
        return true;
    }

    // The alpha of either notation, a number from 0 to 1, and the bracket that ends it.
    private static bool TryReadAlpha(ref SvgReader reader, out byte alpha)
    {
        alpha = 255;
        reader.SkipSpaces();
        if (reader.TryTake(')'))
            return true;
        if (!reader.TryReadListNumber(out double value))
            return false;
        alpha = Round(value * 255);
        return reader.TryTakeAfterSpaces(')');
    }

    private static double Channel(double low, double high, double hue)
    {
        hue =
            hue < 0 ? hue + 6
            : hue >= 6 ? hue - 6
            : hue;
        return hue switch
        {
            < 1 => ((high - low) * hue) + low,
            < 3 => high,
            < 4 => ((high - low) * (4 - hue)) + low,
            _ => low,
        };
    }

    private static byte Round(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);

    private static byte Short(char digit) => (byte)(Convert.ToInt32(digit.ToString(), 16) * 17);

    private static byte Pair(ReadOnlySpan<char> digits, int at) => Convert.ToByte(digits.Slice(at, 2).ToString(), 16);
}
