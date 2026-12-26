namespace Darkraise.Css.Values;

/// <summary>The rectangular spaces <c>color-mix()</c> interpolates in.</summary>
internal enum CssMixSpace : byte
{
    Srgb,
    SrgbLinear,
    Lab,
    Oklab,
    XyzD50,
    XyzD65,
}

/// <summary>Colour-space conversions with the matrices of CSS Color 4's sample code.</summary>
internal static class CssColorSpaces
{
    private const double Kappa = 24389.0 / 27;
    private const double Epsilon = 216.0 / 24389;

    private static readonly double[] D50White = [0.3457 / 0.3585, 1.0, (1.0 - 0.3457 - 0.3585) / 0.3585];

    private static readonly double[,] LinearSrgbToXyz =
    {
        { 0.41239079926595934, 0.357584339383878, 0.1804807884018343 },
        { 0.21263900587151027, 0.715168678767756, 0.07219231536073371 },
        { 0.01933081871559182, 0.11919477979462598, 0.9505321522496607 },
    };

    private static readonly double[,] XyzToLinearSrgb =
    {
        { 3.2409699419045226, -1.537383177570094, -0.4986107602930034 },
        { -0.9692436362808796, 1.8759675015077202, 0.04155505740717559 },
        { 0.05563007969699366, -0.20397695888897652, 1.0569715142428786 },
    };

    private static readonly double[,] D50ToD65 =
    {
        { 0.955473421488075, -0.02309845494876471, 0.06325924320057072 },
        { -0.0283697093338637, 1.0099953980813041, 0.021041441191917323 },
        { 0.012314014864481998, -0.020507649298898964, 1.330365926242124 },
    };

    private static readonly double[,] D65ToD50 =
    {
        { 1.0479297925449969, 0.022946870601609652, -0.05019226628920524 },
        { 0.02962780877005599, 0.9904344267538799, -0.017073799063418826 },
        { -0.009243040646204504, 0.015055191490298152, 0.7518742814281371 },
    };

    private static readonly double[,] XyzToLms =
    {
        { 0.8190224379967030, 0.3619062600528904, -0.1288737815209879 },
        { 0.0329836539323885, 0.9292868615863434, 0.0361446663506424 },
        { 0.0481771893596242, 0.2642395317527308, 0.6335478284694309 },
    };

    private static readonly double[,] LmsToOklab =
    {
        { 0.2104542683093140, 0.7936177747023054, -0.0040720430116193 },
        { 1.9779985324311684, -2.4285922420485799, 0.4505937096174110 },
        { 0.0259040424655478, 0.7827717124575296, -0.8086757549230774 },
    };

    private static readonly double[,] OklabToLms =
    {
        { 1.0, 0.3963377773761749, 0.2158037573099136 },
        { 1.0, -0.1055613458156586, -0.0638541728258133 },
        { 1.0, -0.0894841775298119, -1.2914855480194092 },
    };

    private static readonly double[,] LmsToXyz =
    {
        { 1.2268798758459243, -0.5578149944602171, 0.2813910456659647 },
        { -0.0405757452148008, 1.1122868032803170, -0.0717110580655164 },
        { -0.0763729366746601, -0.4214933324022432, 1.5869240198367816 },
    };

    internal static CssColor FromHsl(double hue, double saturation, double lightness, double alpha)
    {
        hue = NormalizeHue(hue);
        saturation = Math.Clamp(saturation, 0, 1);
        lightness = Math.Clamp(lightness, 0, 1);
        double chroma = saturation * Math.Min(lightness, 1 - lightness);
        double Channel(int n)
        {
            double k = (n + hue / 30) % 12;
            return lightness - chroma * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1));
        }
        return new CssColor(Channel(0), Channel(8), Channel(4), alpha);
    }

    internal static CssColor FromHwb(double hue, double whiteness, double blackness, double alpha)
    {
        whiteness = Math.Clamp(whiteness, 0, 1);
        blackness = Math.Clamp(blackness, 0, 1);
        if (whiteness + blackness >= 1)
        {
            double gray = whiteness / (whiteness + blackness);
            return new CssColor(gray, gray, gray, alpha);
        }
        CssColor pure = FromHsl(hue, 1, 0.5, alpha);
        double scale = 1 - whiteness - blackness;
        return new CssColor(pure.R * scale + whiteness, pure.G * scale + whiteness, pure.B * scale + whiteness, alpha);
    }

    internal static CssColor FromLab(double lightness, double a, double b, double alpha) =>
        FromXyzD50(LabToXyzD50(lightness, a, b), alpha);

    internal static CssColor FromLch(double lightness, double chroma, double hue, double alpha)
    {
        (double a, double b) = FromPolar(chroma, hue);
        return FromLab(lightness, a, b, alpha);
    }

    internal static CssColor FromOklab(double lightness, double a, double b, double alpha) =>
        FromXyzD65(OklabToXyz(lightness, a, b), alpha);

    internal static CssColor FromOklch(double lightness, double chroma, double hue, double alpha)
    {
        (double a, double b) = FromPolar(chroma, hue);
        return FromOklab(lightness, a, b, alpha);
    }

    internal static double NormalizeHue(double degrees)
    {
        if (!double.IsFinite(degrees))
            return 0;
        double hue = degrees % 360;
        return hue < 0 ? hue + 360 : hue;
    }

    /// <summary>
    /// <c>color-mix()</c>: both colours in the space, premultiplied by alpha, interpolated by
    /// <paramref name="secondWeight"/> (0 is the first colour), and the alpha scaled by
    /// <paramref name="alphaMultiplier"/> when the percentages summed under 100 %.
    /// </summary>
    internal static CssColor Mix(CssMixSpace space, CssColor first, CssColor second, double secondWeight, double alphaMultiplier)
    {
        double[] a = ToSpace(space, first);
        double[] b = ToSpace(space, second);
        double alpha = first.A + (second.A - first.A) * secondWeight;
        var mixed = new double[3];
        for (int i = 0; i < 3; i++)
        {
            double value = a[i] * first.A + (b[i] * second.A - a[i] * first.A) * secondWeight;
            mixed[i] = alpha == 0 ? value : value / alpha;
        }
        return FromSpace(space, mixed, alpha * alphaMultiplier);
    }

    private static double[] ToSpace(CssMixSpace space, CssColor color)
    {
        double[] linear = [Linearize(color.R), Linearize(color.G), Linearize(color.B)];
        if (space == CssMixSpace.SrgbLinear)
            return linear;
        if (space == CssMixSpace.Srgb)
            return [color.R, color.G, color.B];
        double[] xyz = Multiply(LinearSrgbToXyz, linear);
        return space switch
        {
            CssMixSpace.XyzD65 => xyz,
            CssMixSpace.XyzD50 => Multiply(D65ToD50, xyz),
            CssMixSpace.Lab => XyzD50ToLab(Multiply(D65ToD50, xyz)),
            _ => XyzToOklab(xyz),
        };
    }

    private static CssColor FromSpace(CssMixSpace space, double[] value, double alpha) =>
        space switch
        {
            CssMixSpace.Srgb => new CssColor(value[0], value[1], value[2], alpha),
            CssMixSpace.SrgbLinear => new CssColor(Encode(value[0]), Encode(value[1]), Encode(value[2]), alpha),
            CssMixSpace.XyzD65 => FromXyzD65(value, alpha),
            CssMixSpace.XyzD50 => FromXyzD50(value, alpha),
            CssMixSpace.Lab => FromLab(value[0], value[1], value[2], alpha),
            _ => FromOklab(value[0], value[1], value[2], alpha),
        };

    private static (double A, double B) FromPolar(double chroma, double hue)
    {
        double radians = NormalizeHue(hue) * Math.PI / 180;
        return (chroma * Math.Cos(radians), chroma * Math.Sin(radians));
    }

    private static CssColor FromXyzD50(double[] xyz, double alpha) => FromXyzD65(Multiply(D50ToD65, xyz), alpha);

    private static CssColor FromXyzD65(double[] xyz, double alpha)
    {
        double[] linear = Multiply(XyzToLinearSrgb, xyz);
        return new CssColor(Encode(linear[0]), Encode(linear[1]), Encode(linear[2]), alpha);
    }

    private static double[] LabToXyzD50(double lightness, double a, double b)
    {
        double f1 = (lightness + 16) / 116;
        double f0 = a / 500 + f1;
        double f2 = f1 - b / 200;
        double x = Math.Pow(f0, 3) > Epsilon ? Math.Pow(f0, 3) : (116 * f0 - 16) / Kappa;
        double y = lightness > Kappa * Epsilon ? Math.Pow(f1, 3) : lightness / Kappa;
        double z = Math.Pow(f2, 3) > Epsilon ? Math.Pow(f2, 3) : (116 * f2 - 16) / Kappa;
        return [x * D50White[0], y * D50White[1], z * D50White[2]];
    }

    private static double[] XyzD50ToLab(double[] xyz)
    {
        double F(double v) => v > Epsilon ? Math.Cbrt(v) : (Kappa * v + 16) / 116;
        double f0 = F(xyz[0] / D50White[0]);
        double f1 = F(xyz[1] / D50White[1]);
        double f2 = F(xyz[2] / D50White[2]);
        return [116 * f1 - 16, 500 * (f0 - f1), 200 * (f1 - f2)];
    }

    private static double[] OklabToXyz(double lightness, double a, double b)
    {
        double[] lms = Multiply(OklabToLms, [lightness, a, b]);
        return Multiply(LmsToXyz, [lms[0] * lms[0] * lms[0], lms[1] * lms[1] * lms[1], lms[2] * lms[2] * lms[2]]);
    }

    private static double[] XyzToOklab(double[] xyz)
    {
        double[] lms = Multiply(XyzToLms, xyz);
        return Multiply(LmsToOklab, [Math.Cbrt(lms[0]), Math.Cbrt(lms[1]), Math.Cbrt(lms[2])]);
    }

    // sRGB's transfer function, extended to negative values by symmetry as CSS Color 4 does.
    private static double Linearize(double channel)
    {
        double magnitude = Math.Abs(channel);
        double linear = magnitude <= 0.04045 ? magnitude / 12.92 : Math.Pow((magnitude + 0.055) / 1.055, 2.4);
        return Math.CopySign(linear, channel);
    }

    private static double Encode(double linear)
    {
        double magnitude = Math.Abs(linear);
        double encoded = magnitude > 0.0031308 ? 1.055 * Math.Pow(magnitude, 1 / 2.4) - 0.055 : 12.92 * magnitude;
        return Math.CopySign(encoded, linear);
    }

    private static double[] Multiply(double[,] matrix, double[] vector) =>
        [
            matrix[0, 0] * vector[0] + matrix[0, 1] * vector[1] + matrix[0, 2] * vector[2],
            matrix[1, 0] * vector[0] + matrix[1, 1] * vector[1] + matrix[1, 2] * vector[2],
            matrix[2, 0] * vector[0] + matrix[2, 1] * vector[1] + matrix[2, 2] * vector[2],
        ];
}
