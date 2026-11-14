namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Theming;
using Xunit;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The sign-off "T7 test": the §3.1 raise-ladder invariant, run over every built-in palette in both
/// modes, plus the byte-exact §3.1–§3.4 reference values for the default (Neutral) palette. Guards
/// against the role collapse/inversion (prior-audit T-6) and the palette drift (T-10) — dark sunken
/// must sit BELOW base, the six roles must stay distinct, and the border trio must never collide
/// (fixing the HSL-builder collisions BorderSubtle==Border light / Border==Surface3 dark).
/// </summary>
[Collection("ThemeManager")]
public class SurfaceLadderInvariantTests
{
    /// <summary>The 12 built-in palettes (7 hand-authored + 5 HSL-built). Custom is caller-supplied and excluded.</summary>
    public static TheoryData<SurfacePalette> AllPalettes =>
        new()
        {
            SurfacePalette.Neutral,
            SurfacePalette.Slate,
            SurfacePalette.Stone,
            SurfacePalette.Sand,
            SurfacePalette.Olive,
            SurfacePalette.Mauve,
            SurfacePalette.Ocean,
            SurfacePalette.Zinc,
            SurfacePalette.Gray,
            SurfacePalette.Iron,
            SurfacePalette.Graphite,
            SurfacePalette.Sepia,
        };

    private static double Lum(Color c) => ColorHelper.GetLuminance(c);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Dark_RaiseLadder_StrictlyOrdered(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Dark, surface: palette);
        var t = ThemeManager.Current;

        // §3.1: recessed well < page < card body < floating overlay, by relative luminance.
        Assert.True(Lum(t.SurfaceSunken) < Lum(t.SurfaceBase), $"{palette}: Sunken !< Base (dark ladder inverted)");
        Assert.True(Lum(t.SurfaceBase) < Lum(t.SurfaceRaised), $"{palette}: Base !< Raised");
        Assert.True(Lum(t.SurfaceRaised) < Lum(t.SurfaceOverlay), $"{palette}: Raised !< Overlay");
    }

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Dark_SixRoles_PairwiseDistinct(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Dark, surface: palette);
        var t = ThemeManager.Current;
        Color[] roles = [t.SurfaceSunken, t.SurfaceBase, t.SurfaceSidebar, t.SurfaceHeader, t.SurfaceRaised, t.SurfaceOverlay];
        AssertPairwiseDistinct(roles, palette, "dark §3.1 roles");
    }

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Light_SunkenRecessed_RaisedEqualsOverlay(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        var t = ThemeManager.Current;

        // Light keeps identical role semantics: sunken/sidebar recede below the page, raised steps
        // above it. The §3.1 table sets raised == overlay (both #FFFFFF for Neutral), so assert that
        // authored equality — never blanket distinctness.
        Assert.True(Lum(t.SurfaceSunken) < Lum(t.SurfaceBase), $"{palette}: light Sunken !< Base");
        Assert.True(Lum(t.SurfaceSidebar) < Lum(t.SurfaceBase), $"{palette}: light Sidebar !< Base");
        Assert.True(Lum(t.SurfaceBase) < Lum(t.SurfaceRaised), $"{palette}: light Base !< Raised");
        Assert.Equal(t.SurfaceRaised, t.SurfaceOverlay);
    }

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Borders_Distinct_Dark(SurfacePalette palette) => AssertBordersDistinct(AppTheme.Dark, palette);

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void Borders_Distinct_Light(SurfacePalette palette) => AssertBordersDistinct(AppTheme.Light, palette);

    // ── Neutral byte-exact (§3.1 surfaces, §3.2 foreground, §3.3 borders) ──

    [Fact]
    public void Neutral_Dark_MatchesReferenceHexes()
    {
        ThemeManager.Initialize(AppTheme.Dark, surface: SurfacePalette.Neutral);
        var t = ThemeManager.Current;

        Assert.Equal(Hex(0x0E, 0x0F, 0x11), t.SurfaceSunken);
        Assert.Equal(Hex(0x14, 0x15, 0x18), t.SurfaceBase);
        Assert.Equal(Hex(0x10, 0x11, 0x14), t.SurfaceSidebar);
        Assert.Equal(Hex(0x17, 0x18, 0x1C), t.SurfaceHeader);
        Assert.Equal(Hex(0x1B, 0x1D, 0x21), t.SurfaceRaised);
        Assert.Equal(Hex(0x21, 0x24, 0x29), t.SurfaceOverlay);
        Assert.Equal(Hex(0x1F, 0x21, 0x26), t.Surface1);
        Assert.Equal(Hex(0x26, 0x28, 0x2E), t.Surface2);
        Assert.Equal(Hex(0x2D, 0x30, 0x37), t.Surface3);

        Assert.Equal(Hex(0xE8, 0xEA, 0xED), t.Foreground);
        Assert.Equal(Hex(0xA5, 0xAB, 0xB5), t.ForegroundMuted);
        Assert.Equal(Hex(0x6B, 0x72, 0x80), t.ForegroundSubtle);

        Assert.Equal(Hex(0x23, 0x25, 0x2B), t.BorderSubtle);
        Assert.Equal(Hex(0x2E, 0x31, 0x38), t.Border);
        Assert.Equal(Hex(0x3D, 0x41, 0x49), t.BorderHover);

        // SurfaceBase is the page background token too (§3.1 role = page/window background).
        Assert.Equal(t.SurfaceBase, t.Background);
    }

    [Fact]
    public void Neutral_Light_MatchesReferenceHexes()
    {
        ThemeManager.Initialize(AppTheme.Light, surface: SurfacePalette.Neutral);
        var t = ThemeManager.Current;

        Assert.Equal(Hex(0xEE, 0xF0, 0xF3), t.SurfaceSunken);
        Assert.Equal(Hex(0xF7, 0xF8, 0xFA), t.SurfaceBase);
        Assert.Equal(Hex(0xF2, 0xF3, 0xF6), t.SurfaceSidebar);
        Assert.Equal(Hex(0xFA, 0xFB, 0xFC), t.SurfaceHeader);
        Assert.Equal(Hex(0xFF, 0xFF, 0xFF), t.SurfaceRaised);
        Assert.Equal(Hex(0xFF, 0xFF, 0xFF), t.SurfaceOverlay);
        Assert.Equal(Hex(0xEC, 0xEE, 0xF2), t.Surface1);
        Assert.Equal(Hex(0xE3, 0xE6, 0xEB), t.Surface2);
        Assert.Equal(Hex(0xD9, 0xDD, 0xE3), t.Surface3);

        Assert.Equal(Hex(0x1A, 0x1D, 0x21), t.Foreground);
        Assert.Equal(Hex(0x56, 0x5F, 0x6A), t.ForegroundMuted); // darkened to clear the §10 4.5:1 floor vs Surface3
        Assert.Equal(Hex(0x8B, 0x93, 0xA0), t.ForegroundSubtle);

        Assert.Equal(Hex(0xE6, 0xE9, 0xEE), t.BorderSubtle);
        Assert.Equal(Hex(0xD8, 0xDC, 0xE2), t.Border);
        Assert.Equal(Hex(0xC2, 0xC8, 0xD1), t.BorderHover);
    }

    // ── §3.4 semantic bases (authored; on-colors resolve via ColorHelper, not asserted here) ──

    [Fact]
    public void Semantics_Dark_MatchReferenceBases()
    {
        ThemeManager.Initialize(AppTheme.Dark);
        var t = ThemeManager.Current;
        Assert.Equal(Hex(0xF0, 0x56, 0x4A), t.Destructive.Base);
        Assert.Equal(Hex(0xF5, 0xA6, 0x23), t.Warning.Base);
        Assert.Equal(Hex(0x3F, 0xB9, 0x50), t.Success.Base);
        Assert.Equal(Hex(0x4C, 0x9A, 0xFF), t.Info.Base);
    }

    [Fact]
    public void Semantics_Light_MatchReferenceBases()
    {
        ThemeManager.Initialize(AppTheme.Light);
        var t = ThemeManager.Current;
        Assert.Equal(Hex(0xDC, 0x26, 0x26), t.Destructive.Base);
        Assert.Equal(Hex(0xA4, 0x4C, 0x08), t.Warning.Base);
        Assert.Equal(Hex(0x15, 0x80, 0x3D), t.Success.Base);
        Assert.Equal(Hex(0x25, 0x63, 0xEB), t.Info.Base);
    }

    [Theory]
    [MemberData(nameof(AllPalettes))]
    public void WarningText_Light_ReadsOnEverySurfaceItIsDrawnOn(SurfacePalette palette)
    {
        ThemeManager.Initialize(AppTheme.Light, surface: palette);
        var t = ThemeManager.Current;
        double warning = ColorHelper.GetLuminance(t.Warning.Base);
        foreach (
            var (name, surface) in new[]
            {
                ("surface1", t.Surface1),
                ("sidebar", t.SurfaceSidebar),
                ("base", t.SurfaceBase),
                ("header", t.SurfaceHeader),
            }
        )
        {
            double ratio = ColorHelper.GetContrastRatio(warning, ColorHelper.GetLuminance(surface));
            Assert.True(ratio >= 4.5, $"{palette}: Warning on {name} is {ratio:0.00}:1");
        }
    }

    private static void AssertBordersDistinct(AppTheme mode, SurfacePalette palette)
    {
        ThemeManager.Initialize(mode, surface: palette);
        var t = ThemeManager.Current;
        Assert.NotEqual(t.BorderSubtle, t.Border);
        Assert.NotEqual(t.Border, t.BorderHover);
        Assert.NotEqual(t.BorderSubtle, t.BorderHover);
    }

    private static void AssertPairwiseDistinct(Color[] colors, SurfacePalette palette, string what)
    {
        for (int i = 0; i < colors.Length; i++)
        {
            for (int j = i + 1; j < colors.Length; j++)
            {
                Assert.False(colors[i] == colors[j], $"{palette}: {what} collide at [{i}]==[{j}] value {colors[i]}");
            }
        }
    }

    private static Color Hex(byte r, byte g, byte b) => new(r, g, b);
}
