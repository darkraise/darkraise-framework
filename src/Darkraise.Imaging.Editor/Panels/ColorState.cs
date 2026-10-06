using System.Globalization;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The HSV+alpha authoritative colour model behind the Color panel (FR-UI-17). H is in degrees
/// [0, 360); S and V are PERCENTAGES in [0, 100], matching Darkraise.Win32UI's Hsv
/// (Controls/ColorMath.cs:6-10). The framework's HSL helper uses [0, 1] for S and L instead
/// (Theming/ColorHelper.cs:7), so the two scales are converted at that one boundary and never share a
/// clamp. Alpha is a byte because every consumer — ColorRgba, framework Color, the hex field — is
/// byte-valued, so no rounding is introduced by the model itself.
/// </summary>
public sealed class ColorState : ObservableObject
{
    private double _h;
    private double _s;
    private double _v;
    private byte _a = 255;

    public double H => _h;
    public double S => _s;
    public double V => _v;
    public byte A => _a;

    public ColorRgba Rgba
    {
        get
        {
            var c = ColorMath.HsvToRgb(new Hsv(_h, _s, _v));
            return new ColorRgba(c.R, c.G, c.B, _a);
        }
    }

    /// <summary>The framework colour for the picker parts and swatches; carries the app-side alpha.</summary>
    public Color ToColor()
    {
        var c = ColorMath.HsvToRgb(new Hsv(_h, _s, _v));
        return c.WithAlpha(_a);
    }

    /// <summary>Lowercase #rrggbb. Alpha is deliberately absent — ColorMath.ToHex drops it (ColorMath.cs:115).</summary>
    public string Hex => ColorMath.ToHex(ColorMath.HsvToRgb(new Hsv(_h, _s, _v)));

    /// <summary>H in degrees, S and L in [0, 1] — the ColorHelper scale, not this type's HSV scale.</summary>
    public (double H, double S, double L) Hsl
    {
        get
        {
            var (h, s, l) = ColorHelper.ToHsl(ColorMath.HsvToRgb(new Hsv(_h, _s, _v)));
            return (h, s, l);
        }
    }

    public void SetFromHsv(double h, double s, double v)
    {
        _h = ((h % 360) + 360) % 360;
        _s = Math.Clamp(s, 0, 100);
        _v = Math.Clamp(v, 0, 100);
        RaiseAll();
    }

    public void SetAlpha(byte a)
    {
        _a = a;
        RaiseAll();
    }

    /// <summary>
    /// Converts an RGB edit in. A gray colour has no hue and a black colour has no saturation, so those
    /// fields keep their previous values instead of collapsing to zero — otherwise dragging the value
    /// slider to the bottom and back loses the hue the user picked (doc 12 §Color panel).
    /// </summary>
    public void SetFromRgb(byte r, byte g, byte b, byte a)
    {
        var hsv = ColorMath.RgbToHsv(new Color(r, g, b));
        if (hsv.S > 0)
            _h = hsv.H;
        if (hsv.V > 0)
            _s = hsv.S;
        _v = hsv.V;
        _a = a;
        RaiseAll();
    }

    /// <summary>S and L are in [0, 1] here — the ColorHelper scale (Theming/ColorHelper.cs:7).</summary>
    public void SetFromHsl(double h, double s, double l)
    {
        var c = ColorHelper.FromHsl(
            (float)h,
            (float)Math.Clamp(s, 0, 1),
            (float)Math.Clamp(l, 0, 1),
            _a
        );
        SetFromRgb(c.R, c.G, c.B, _a);
    }

    /// <summary>
    /// Accepts 3/4/6/8-digit hex with an optional leading '#'. NormalizeHex validates and expands
    /// shorthand but keeps only the RGB portion (ColorMath.cs:36), so the 4/8-digit alpha is parsed
    /// here; an omitted alpha leaves the current one alone. Returns false without mutating anything.
    /// </summary>
    public bool SetFromHex(string? hex)
    {
        var normalized = ColorMath.NormalizeHex(hex);
        if (normalized is null || ColorMath.HexToColor(normalized) is not { } rgb)
            return false;
        SetFromRgb(rgb.R, rgb.G, rgb.B, ParseAlpha(hex) ?? _a);
        return true;
    }

    private static byte? ParseAlpha(string? hex)
    {
        var span = (hex ?? string.Empty).Trim().AsSpan();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];
        return span.Length switch
        {
            4 => (byte)(Digit(span[3]) * 17),
            8 => (byte)(Digit(span[6]) * 16 + Digit(span[7])),
            _ => null,
        };
    }

    private static int Digit(char c) =>
        int.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private void RaiseAll()
    {
        Raise(nameof(H));
        Raise(nameof(S));
        Raise(nameof(V));
        Raise(nameof(A));
        Raise(nameof(Rgba));
        Raise(nameof(Hex));
        Raise(nameof(Hsl));
    }
}
