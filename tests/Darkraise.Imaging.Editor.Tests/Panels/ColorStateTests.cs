using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

using Color = Darkraise.Win32UI.Graphics.Color;

public sealed class ColorStateTests
{
    [Fact]
    public void SetFromHsv_UsesTheFrameworkPercentScale()
    {
        var state = new ColorState();

        state.SetFromHsv(h: 210, s: 80, v: 90);

        // HSV 210deg / 80% / 90% is #2e8ae6. Read as 0.8 and 0.9 on a 0..1 scale it would be 0.8% at
        // 0.9% — (2, 2, 2), effectively black — which is exactly the bug this fixture exists to catch.
        Assert.Equal(new ColorRgba(46, 138, 230, 255), state.Rgba);
        Assert.Equal("#2e8ae6", state.Hex);
    }

    [Fact]
    public void SetFromRgb_RoundTripsBackToHsv()
    {
        var state = new ColorState();

        state.SetFromRgb(46, 138, 230, 255);

        Assert.Equal(210.0, state.H, 3);
        Assert.Equal(80.0, state.S, 1);
        Assert.Equal(90.2, state.V, 1);
    }

    [Fact]
    public void DegenerateColors_RetainHueAndSaturationFields()
    {
        var state = new ColorState();
        state.SetFromHsv(h: 210, s: 80, v: 90);

        state.SetFromRgb(0, 0, 0, 255); // black: both hue and saturation are undefined
        Assert.Equal(210.0, state.H, 3);
        Assert.Equal(80.0, state.S, 1);
        Assert.Equal(0.0, state.V, 3);

        state.SetFromRgb(128, 128, 128, 255); // gray: hue undefined, saturation genuinely zero
        Assert.Equal(210.0, state.H, 3);
        Assert.Equal(0.0, state.S, 3);
        Assert.Equal(50.2, state.V, 1);
    }

    [Fact]
    public void SetFromHex_AcceptsShorthandAndAlpha_AndRejectsGarbage()
    {
        var state = new ColorState();

        Assert.True(state.SetFromHex("#3c64c8"));
        Assert.Equal(new ColorRgba(60, 100, 200, 255), state.Rgba);

        Assert.True(state.SetFromHex("3C64C880")); // 8-digit carries alpha; ColorMath drops it, we do not
        Assert.Equal(new ColorRgba(60, 100, 200, 0x80), state.Rgba);

        Assert.True(state.SetFromHex("#f00")); // 3-digit shorthand expands
        Assert.Equal(new ColorRgba(255, 0, 0, 0x80), state.Rgba); // alpha survives an rgb-only edit

        Assert.False(state.SetFromHex("#nothex"));
        Assert.Equal(new ColorRgba(255, 0, 0, 0x80), state.Rgba); // a rejected edit changes nothing
    }

    [Fact]
    public void SetFromHsl_UsesTheUnitScale_NotThePercentOne()
    {
        var state = new ColorState();

        state.SetFromHsl(h: 210, s: 0.8, l: 0.5);

        // HSL 210deg / 0.8 / 0.5 is approximately (26, 128, 230); ColorHelper works in float and rounds
        // with +0.5 truncation (Theming/ColorHelper.cs:169), so allow one unit either way. Passing 80
        // and 50 on the HSV percent scale drives q negative and clamps the result to black.
        var rgba = state.Rgba;
        Assert.InRange(rgba.R, 24, 28);
        Assert.InRange(rgba.G, 126, 130);
        Assert.InRange(rgba.B, 228, 232);
    }

    [Fact]
    public void Hsl_ReportsTheUnitScale_NotThisTypesPercentScale()
    {
        var state = new ColorState();
        state.SetFromHsv(h: 210, s: 80, v: 90);

        // RGB (46, 138, 230): max = 0.901961, min = 0.180392, so L = 0.541176 and, since L > 0.5,
        // S = delta / (2 - max - min) = 0.721569 / 0.917647 = 0.786325. Reported on the HSV percent
        // scale instead these would read 78.6 and 54.1 — the one member whose scale differs from the
        // type's own, and therefore the easiest place to reintroduce the confusion this task exists to
        // defeat. Neither figure is 0 or 1, so no misreading can coincide with the correct answer.
        var (h, s, l) = state.Hsl;

        Assert.Equal(210.0, h, 2);
        Assert.Equal(0.786, s, 3);
        Assert.Equal(0.541, l, 3);
    }

    [Fact]
    public void ToColor_CarriesRgbAndTheAppSideAlpha()
    {
        var state = new ColorState();

        state.SetFromRgb(46, 138, 230, 0x80);

        // The framework picker is opaque by design, so the alpha can only arrive via WithAlpha here.
        Assert.Equal(new Color(46, 138, 230, 0x80), state.ToColor());
    }

    [Fact]
    public void SetAlpha_ReplacesAlphaAndLeavesTheColorAlone()
    {
        var state = new ColorState();
        state.SetFromHsv(h: 210, s: 80, v: 90);

        state.SetAlpha(0x40);

        Assert.Equal((byte)0x40, state.A);
        Assert.Equal(new ColorRgba(46, 138, 230, 0x40), state.Rgba);
        Assert.Equal("#2e8ae6", state.Hex); // alpha is absent from hex by contract
    }

    [Fact]
    public void SetFromHex_ExpandsTheFourDigitFormIncludingItsAlphaNibble()
    {
        var state = new ColorState();

        Assert.True(state.SetFromHex("#39cd"));

        // #39cd expands to #3399cc = (51, 153, 204), and the alpha nibble 'd' expands to 0xdd, i.e.
        // 13 * 17 — not 13 * 16 = 0xd0, the classic shorthand off-by-one. Starting from a fresh state
        // whose alpha is 255 also means dropping the 4-digit arm entirely reads as 255, not as 0xdd.
        Assert.Equal(new ColorRgba(51, 153, 204, 0xdd), state.Rgba);
    }

    [Fact]
    public void EveryMutation_RaisesPropertyChangedForAllSevenDerivedMembers()
    {
        var state = new ColorState();
        var raised = new List<string?>();
        state.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        state.SetFromHsv(h: 210, s: 80, v: 90);

        // ObservableObject is the only route by which any of this state reaches the rendered panel, so
        // a dropped Raise silently freezes one field in the UI. Sorted rather than sequenced: the order
        // of the raises is not a contract, but the membership of the set is.
        var names = raised.Select(n => n ?? string.Empty).OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(new[] { "A", "H", "Hex", "Hsl", "Rgba", "S", "V" }, names);
    }
}
