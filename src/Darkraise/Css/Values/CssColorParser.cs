using System.Globalization;

namespace Darkraise.Css.Values;

/// <summary>
/// CSS Color 4's <c>&lt;color&gt;</c> as D3 takes it: hex, named and system colours, <c>transparent</c>,
/// <c>currentColor</c>, <c>rgb()</c>/<c>rgba()</c> and <c>hsl()</c>/<c>hsla()</c> in both syntaxes, <c>hwb()</c>,
/// <c>lab()</c>, <c>lch()</c>, <c>oklab()</c>, <c>oklch()</c>, <c>color-mix()</c> in a rectangular space and
/// <c>light-dark()</c>. A <c>none</c> component is zero.
/// </summary>
internal static class CssColorParser
{
    internal static CssColorValue? Parse(CssValueReader reader)
    {
        CssColorValue? color = reader.Peek switch
        {
            CssToken { Kind: CssTokenKind.Hash } hash => Hex(hash.Value),
            CssToken { Kind: CssTokenKind.Ident } ident => Named(ident.Value),
            CssFunction function => Function(function),
            _ => null,
        };
        if (color is not null)
            reader.Next();
        return color;
    }

    private static CssAbsoluteColor? Hex(string digits)
    {
        if (digits.Length is not (3 or 4 or 6 or 8))
            return null;
        if (!uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
            return null;
        byte r,
            g,
            b,
            a = 255;
        if (digits.Length <= 4)
        {
            // Each digit is doubled: #f80 is #ff8800.
            int shift = digits.Length == 4 ? 4 : 0;
            if (digits.Length == 4)
                a = (byte)((value & 0xf) * 17);
            r = (byte)(((value >> (8 + shift)) & 0xf) * 17);
            g = (byte)(((value >> (4 + shift)) & 0xf) * 17);
            b = (byte)(((value >> shift) & 0xf) * 17);
        }
        else
        {
            int shift = digits.Length == 8 ? 8 : 0;
            if (digits.Length == 8)
                a = (byte)value;
            r = (byte)(value >> (16 + shift));
            g = (byte)(value >> (8 + shift));
            b = (byte)(value >> shift);
        }
        return new CssAbsoluteColor(CssColor.FromBytes(r, g, b, a));
    }

    private static CssColorValue? Named(string name)
    {
        if (name.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return new CssAbsoluteColor(CssColor.Transparent) { Name = "transparent" };
        if (name.Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
            return CssCurrentColor.Instance;
        if (CssNamedColors.TryGet(name, out CssColor color))
            return new CssAbsoluteColor(color) { Name = CssValueReader.Lower(name) };
        return CssSystemColor.ByName.GetValueOrDefault(name);
    }

    private static CssColorValue? Function(CssFunction function)
    {
        string name = CssValueReader.Lower(function.Name);
        if (name == "color-mix")
            return Mix(function.Arguments);
        if (name == "light-dark")
            return LightDark(function.Arguments);
        bool legacy = function.Arguments.Any(v => v is CssToken { Kind: CssTokenKind.Comma });
        CssColor? color = name switch
        {
            "rgb" or "rgba" => (legacy ? LegacyRgb(function.Arguments) : Rgb(function.Arguments))?.Quantized(),
            "hsl" or "hsla" => (legacy ? LegacyHsl(function.Arguments) : Hsl(function.Arguments))?.Quantized(),
            "hwb" when !legacy => Hwb(function.Arguments)?.Quantized(),
            "lab" when !legacy => Lab(function.Arguments, polar: false),
            "lch" when !legacy => Lab(function.Arguments, polar: true),
            "oklab" when !legacy => Oklab(function.Arguments, polar: false),
            "oklch" when !legacy => Oklab(function.Arguments, polar: true),
            _ => null,
        };
        return color is { } c ? new CssAbsoluteColor(c) : null;
    }

    // A component of the modern syntax: a number, a percentage (scaled so 100% is `percentScale`), `none` (zero), or
    // a math function of either.
    private static double? Component(
        CssValueReader reader,
        double percentScale,
        bool allowNumber = true,
        bool allowPercent = true
    )
    {
        if (reader.TryKeyword("none"))
            return 0;
        CssNumeric? value = CssGrammar.Numeric(
            reader,
            k => (k == CssNumericKind.Number && allowNumber) || (k == CssNumericKind.Percentage && allowPercent)
        );
        return value switch
        {
            CssNumericLiteral { Unit: CssUnit.Percent } percent => percent.Value / 100 * percentScale,
            CssNumericLiteral number => number.Value,
            _ => null,
        };
    }

    private static double? Hue(CssValueReader reader)
    {
        if (reader.TryKeyword("none"))
            return 0;
        CssNumeric? value = CssGrammar.Numeric(reader, k => k is CssNumericKind.Number or CssNumericKind.Angle);
        return value is CssNumericLiteral literal ? literal.Value : null;
    }

    private static double? Alpha(CssValueReader reader)
    {
        if (reader.AtEnd)
            return 1;
        if (!reader.TryDelim('/'))
            return null;
        double? alpha = Component(reader, 1);
        return alpha is { } a && reader.AtEnd ? Math.Clamp(a, 0, 1) : null;
    }

    private static double? LegacyAlpha(CssValueReader reader)
    {
        if (reader.AtEnd)
            return 1;
        if (!reader.TryComma())
            return null;
        CssNumeric? value = CssGrammar.Numeric(reader, k => k is CssNumericKind.Number or CssNumericKind.Percentage);
        if (value is not CssNumericLiteral literal || !reader.AtEnd)
            return null;
        return Math.Clamp(literal.Unit == CssUnit.Percent ? literal.Value / 100 : literal.Value, 0, 1);
    }

    private static CssColor? Rgb(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        double? r = Component(reader, 255);
        double? g = Component(reader, 255);
        double? b = Component(reader, 255);
        double? a = Alpha(reader);
        if (r is null || g is null || b is null || a is null)
            return null;
        return new CssColor(Channel(r.Value), Channel(g.Value), Channel(b.Value), a.Value);
    }

    // rgb(r, g, b[, a]): the three channels all numbers or all percentages.
    private static CssColor? LegacyRgb(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        var channels = new double[3];
        CssUnit? unit = null;
        for (int i = 0; i < 3; i++)
        {
            if (i > 0 && !reader.TryComma())
                return null;
            CssNumeric? value = CssGrammar.Numeric(reader, k => k is CssNumericKind.Number or CssNumericKind.Percentage);
            if (value is not CssNumericLiteral literal || (unit is { } u && u != literal.Unit))
                return null;
            unit = literal.Unit;
            channels[i] = literal.Unit == CssUnit.Percent ? literal.Value / 100 * 255 : literal.Value;
        }
        double? a = LegacyAlpha(reader);
        if (a is null)
            return null;
        return new CssColor(Channel(channels[0]), Channel(channels[1]), Channel(channels[2]), a.Value);
    }

    private static double Channel(double value) => Math.Clamp(double.IsNaN(value) ? 0 : value, 0, 255) / 255;

    private static CssColor? Hsl(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        double? h = Hue(reader);
        double? s = Component(reader, 100);
        double? l = Component(reader, 100);
        double? a = Alpha(reader);
        if (h is null || s is null || l is null || a is null)
            return null;
        return CssColorSpaces.FromHsl(h.Value, s.Value / 100, l.Value / 100, a.Value);
    }

    // hsl(h, s%, l%[, a]): saturation and lightness are percentages.
    private static CssColor? LegacyHsl(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        if (reader.PeekKeyword() == "none")
            return null;
        double? h = Hue(reader);
        if (h is null || !reader.TryComma())
            return null;
        double? s = Component(reader, 100, allowNumber: false);
        if (s is null || !reader.TryComma())
            return null;
        double? l = Component(reader, 100, allowNumber: false);
        double? a = LegacyAlpha(reader);
        if (l is null || a is null || arguments.Any(v => v is CssToken { Kind: CssTokenKind.Ident }))
            return null;
        return CssColorSpaces.FromHsl(h.Value, s.Value / 100, l.Value / 100, a.Value);
    }

    private static CssColor? Hwb(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        double? h = Hue(reader);
        double? w = Component(reader, 100);
        double? b = Component(reader, 100);
        double? a = Alpha(reader);
        if (h is null || w is null || b is null || a is null)
            return null;
        return CssColorSpaces.FromHwb(h.Value, w.Value / 100, b.Value / 100, a.Value);
    }

    private static CssColor? Lab(IReadOnlyList<CssComponentValue> arguments, bool polar)
    {
        var reader = new CssValueReader(arguments);
        double? lightness = Component(reader, 100);
        double? second = Component(reader, polar ? 150 : 125);
        double? third = polar ? Hue(reader) : Component(reader, 125);
        double? a = Alpha(reader);
        if (lightness is null || second is null || third is null || a is null)
            return null;
        double l = Math.Clamp(lightness.Value, 0, 100);
        return polar
            ? CssColorSpaces.FromLch(l, Math.Max(0, second.Value), third.Value, a.Value)
            : CssColorSpaces.FromLab(l, second.Value, third.Value, a.Value);
    }

    private static CssColor? Oklab(IReadOnlyList<CssComponentValue> arguments, bool polar)
    {
        var reader = new CssValueReader(arguments);
        double? lightness = Component(reader, 1);
        double? second = Component(reader, 0.4);
        double? third = polar ? Hue(reader) : Component(reader, 0.4);
        double? a = Alpha(reader);
        if (lightness is null || second is null || third is null || a is null)
            return null;
        double l = Math.Clamp(lightness.Value, 0, 1);
        return polar
            ? CssColorSpaces.FromOklch(l, Math.Max(0, second.Value), third.Value, a.Value)
            : CssColorSpaces.FromOklab(l, second.Value, third.Value, a.Value);
    }

    private static CssHueMethod? HueMethod(string? keyword) =>
        keyword switch
        {
            "shorter" => CssHueMethod.Shorter,
            "longer" => CssHueMethod.Longer,
            "increasing" => CssHueMethod.Increasing,
            "decreasing" => CssHueMethod.Decreasing,
            _ => null,
        };

    // color-mix([in <space> [<method> hue]?,]? <color> <percentage>?, <color> <percentage>?) by CSS Color 5's percentage
    // normalization; without a space it mixes in oklab, as Chrome does.
    private static CssColorValue? Mix(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        bool named = reader.TryKeyword("in");
        CssMixSpace? space = !named
            ? CssMixSpace.Oklab
            : reader.PeekKeyword() switch
            {
                "srgb" => CssMixSpace.Srgb,
                "srgb-linear" => CssMixSpace.SrgbLinear,
                "lab" => CssMixSpace.Lab,
                "oklab" => CssMixSpace.Oklab,
                "xyz" or "xyz-d65" => CssMixSpace.XyzD65,
                "xyz-d50" => CssMixSpace.XyzD50,
                "hsl" => CssMixSpace.Hsl,
                "hwb" => CssMixSpace.Hwb,
                "lch" => CssMixSpace.Lch,
                "oklch" => CssMixSpace.Oklch,
                _ => null,
            };
        if (space is null)
            return null;
        var hue = CssHueMethod.Shorter;
        if (named)
        {
            reader.Next();
            if (CssColorSpaces.HasHue(space.Value) && HueMethod(reader.PeekKeyword()) is { } method)
            {
                reader.Next();
                if (!reader.TryKeyword("hue"))
                    return null;
                hue = method;
            }
            if (!reader.TryComma())
                return null;
        }
        if (MixOperand(reader) is not { } first || !reader.TryComma())
            return null;
        if (MixOperand(reader) is not { } second || !reader.AtEnd)
            return null;

        double? p1 = first.Percent;
        double? p2 = second.Percent;
        if (p1 is null && p2 is null)
            (p1, p2) = (50, 50);
        else if (p1 is null)
            p1 = 100 - p2;
        else if (p2 is null)
            p2 = 100 - p1;
        double sum = p1!.Value + p2!.Value;
        if (sum <= 0)
            return null;
        double weight = p2.Value / sum;
        double multiplier = sum < 100 ? sum / 100 : 1;

        if (first.Color is CssAbsoluteColor a && second.Color is CssAbsoluteColor b)
            return new CssAbsoluteColor(CssColorSpaces.Mix(space.Value, hue, a.Color, b.Color, weight, multiplier));
        return new CssColorMix(space.Value, hue, first.Color, second.Color, weight, multiplier);
    }

    private static CssLightDark? LightDark(IReadOnlyList<CssComponentValue> arguments)
    {
        var reader = new CssValueReader(arguments);
        return Parse(reader) is { } light && reader.TryComma() && Parse(reader) is { } dark && reader.AtEnd
            ? new CssLightDark(light, dark)
            : null;
    }

    private static (CssColorValue Color, double? Percent)? MixOperand(CssValueReader reader)
    {
        double? percent = MixPercent(reader);
        if (Parse(reader) is not { } color)
            return null;
        percent ??= MixPercent(reader);
        return percent is < 0 or > 100 ? null : (color, percent);
    }

    private static double? MixPercent(CssValueReader reader) =>
        CssGrammar.Numeric(reader, k => k == CssNumericKind.Percentage) is CssNumericLiteral literal ? literal.Value : null;
}
