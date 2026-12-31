using System.Globalization;

namespace Darkraise.Css.Values;

/// <summary>
/// An sRGB colour with straight alpha. The channels are gamma-encoded and may lie outside 0-1 after a conversion from
/// a wider space (<c>lab()</c>, <c>oklch()</c>); they are clipped only when the colour is drawn, as Chrome does on an
/// sRGB display.
/// </summary>
internal readonly record struct CssColor(double R, double G, double B, double A)
{
    internal static readonly CssColor Transparent = new(0, 0, 0, 0);
    internal static readonly CssColor Black = new(0, 0, 0, 1);

    internal static CssColor FromBytes(byte r, byte g, byte b, byte a = 255) => new(r / 255.0, g / 255.0, b / 255.0, a / 255.0);

    /// <summary>
    /// The colour rounded to 8-bit channels and alpha, as Chrome stores a colour written in the legacy syntaxes (hex,
    /// named, <c>rgb()</c>, <c>hsl()</c>, <c>hwb()</c>).
    /// </summary>
    internal CssColor Quantized()
    {
        (byte r, byte g, byte b, byte a) = ToBytes();
        return FromBytes(r, g, b, a);
    }

    /// <summary>The colour as 8-bit channels, clipped to sRGB and rounded.</summary>
    internal (byte R, byte G, byte B, byte A) ToBytes() => (ToByte(R), ToByte(G), ToByte(B), ToByte(A));

    private static byte ToByte(double channel) =>
        double.IsNaN(channel) ? (byte)0 : (byte)Math.Round(Math.Clamp(channel, 0, 1) * 255, MidpointRounding.AwayFromZero);

    public override string ToString()
    {
        (byte r, byte g, byte b, byte a) = ToBytes();
        return a == 255 ? $"rgb({r}, {g}, {b})" : string.Create(CultureInfo.InvariantCulture, $"rgba({r}, {g}, {b}, {Alpha(a)})");
    }

    // Chrome writes an 8-bit alpha with two decimals when they read back as the same byte, else three.
    private static double Alpha(byte alpha)
    {
        double two = Math.Round(alpha / 255.0, 2);
        return Math.Round(two * 255, MidpointRounding.AwayFromZero) == alpha ? two : Math.Round(alpha / 255.0, 3);
    }
}

/// <summary>A colour value: an absolute colour, <c>currentColor</c>, a system colour, or a mix needing one of them.</summary>
internal abstract class CssColorValue : CssValue
{
    private protected CssColorValue() { }

    /// <summary>How many colours and functions the value holds, itself included.</summary>
    internal virtual int Size => 1;

    /// <summary>The colour, given the element's <c>color</c> and whether its used colour scheme is dark.</summary>
    internal abstract CssColor Resolve(CssColor currentColor, bool dark);
}

internal sealed class CssAbsoluteColor(CssColor color) : CssColorValue
{
    internal static readonly CssAbsoluteColor Transparent = new(CssColor.Transparent) { Name = "transparent" };

    internal CssColor Color { get; } = color;

    // The name the colour was written by, in lower case.
    internal string? Name { get; init; }

    internal override CssColor Resolve(CssColor currentColor, bool dark) => Color;

    public override string ToString() => Color.ToString();
}

internal sealed class CssCurrentColor : CssColorValue
{
    internal static readonly CssCurrentColor Instance = new();

    private CssCurrentColor() { }

    internal override CssColor Resolve(CssColor currentColor, bool dark) => currentColor;

    public override string ToString() => "currentcolor";
}

/// <summary>A CSS Color 4 system colour, light or dark as the element's used colour scheme says.</summary>
internal sealed class CssSystemColor : CssColorValue
{
    private CssSystemColor(string name, CssColor light, CssColor dark)
    {
        Name = name;
        Light = light;
        Dark = dark;
    }

    internal string Name { get; }

    internal CssColor Light { get; }

    internal CssColor Dark { get; }

    internal override CssColor Resolve(CssColor currentColor, bool dark) => dark ? Dark : Light;

    public override string ToString() => Name;

    // Headless Chrome 150's values on Linux, read from getComputedStyle under `color-scheme: light` and `dark`.
    internal static readonly Dictionary<string, CssSystemColor> ByName = Table(
        ("accentcolor", 0xff0075ff, 0xff0075ff),
        ("accentcolortext", 0xffffffff, 0xffffffff),
        ("activetext", 0xffff0000, 0xffff0000),
        ("buttonborder", 0xff000000, 0xffffffff),
        ("buttonface", 0xffefefef, 0xff6b6b6b),
        ("buttontext", 0xff000000, 0xffffffff),
        ("canvas", 0xffffffff, 0xff121212),
        ("canvastext", 0xff000000, 0xffffffff),
        ("field", 0xffffffff, 0xff3b3b3b),
        ("fieldtext", 0xff000000, 0xffffffff),
        ("graytext", 0xff808080, 0xff808080),
        ("highlight", 0xcc0041c6, 0xcc0041c6),
        ("highlighttext", 0xffffffff, 0xffffffff),
        ("linktext", 0xff0000ee, 0xff9e9eff),
        ("mark", 0xffffff00, 0xffffff00),
        ("marktext", 0xff000000, 0xff000000),
        ("selecteditem", 0xff1967d2, 0xff99c8ff),
        ("selecteditemtext", 0xffffffff, 0xff3b3b3b),
        ("visitedtext", 0xff551a8b, 0xffd0adf0),
        ("-webkit-activelink", 0xffff0000, 0xffff9e9e),
        ("-webkit-link", 0xff0000ee, 0xff9e9eff)
    );

    // -webkit-focus-ring-color, which only outlines take.
    internal static readonly CssSystemColor FocusRing = new(
        "-webkit-focus-ring-color",
        FromArgb(0xff101010),
        FromArgb(0xff101010)
    );

    private static Dictionary<string, CssSystemColor> Table(params (string Name, uint Light, uint Dark)[] entries) =>
        entries.ToDictionary(
            e => e.Name,
            e => new CssSystemColor(e.Name, FromArgb(e.Light), FromArgb(e.Dark)),
            StringComparer.OrdinalIgnoreCase
        );

    private static CssColor FromArgb(uint argb) =>
        CssColor.FromBytes((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
}

/// <summary>A <c>color-mix()</c> with an operand only known once the element is (currentColor or a system colour).</summary>
internal sealed class CssColorMix(
    CssMixSpace space,
    CssHueMethod hue,
    CssColorValue first,
    CssColorValue second,
    double secondWeight,
    double alphaMultiplier
) : CssColorValue
{
    internal CssMixSpace Space { get; } = space;

    internal CssHueMethod Hue { get; } = hue;

    internal CssColorValue First { get; } = first;

    internal CssColorValue Second { get; } = second;

    internal double SecondWeight { get; } = secondWeight;

    internal double AlphaMultiplier { get; } = alphaMultiplier;

    // Whether two mixes differ in their colours alone.
    internal bool IsAs(CssColorMix other) =>
        Space == other.Space
        && Hue == other.Hue
        && SecondWeight.Equals(other.SecondWeight)
        && AlphaMultiplier.Equals(other.AlphaMultiplier);

    internal override int Size { get; } = 1 + first.Size + second.Size;

    internal override CssColor Resolve(CssColor currentColor, bool dark) =>
        CssColorSpaces.Mix(
            Space,
            Hue,
            First.Resolve(currentColor, dark),
            Second.Resolve(currentColor, dark),
            SecondWeight,
            AlphaMultiplier
        );

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"color-mix(in {Space}, {First}, {Second} {SecondWeight * 100}%)");
}

/// <summary>A <c>light-dark()</c>: the first colour under a light scheme, the second under a dark one.</summary>
internal sealed class CssLightDark(CssColorValue light, CssColorValue dark) : CssColorValue
{
    internal CssColorValue Light { get; } = light;

    internal CssColorValue Dark { get; } = dark;

    internal override int Size { get; } = 1 + light.Size + dark.Size;

    internal CssColorValue Of(bool dark) => dark ? Dark : Light;

    internal override CssColor Resolve(CssColor currentColor, bool dark) => Of(dark).Resolve(currentColor, dark);

    public override string ToString() => $"light-dark({Light}, {Dark})";
}
