using System.Collections;
using System.Reflection;
using System.Text.Json;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// The <see cref="ControlBorderContrast"/> axis and its two tokens: High holds
/// <see cref="ThemeTokens.ControlBorder"/> at 3:1 and <see cref="ThemeTokens.ControlBorderHover"/> at 4:1 against every
/// surface an input rests on, Standard leaves both equal to the structural borders, and the axis flows through
/// configuration, state and capture like the other axes.
/// </summary>
[Collection("ThemeManager")]
public sealed class ThemeTokensControlBorderTests : IDisposable
{
    public ThemeTokensControlBorderTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static readonly SurfaceTokens CustomDark = new()
    {
        Background = new Color(24, 18, 30),
        Surface1 = new Color(44, 34, 54),
        Surface2 = new Color(60, 48, 72),
        Surface3 = new Color(76, 62, 90),
        Foreground = new Color(236, 230, 240),
        ForegroundMuted = new Color(176, 164, 184),
        ForegroundSubtle = new Color(126, 114, 134),
        Border = new Color(66, 54, 78),
        BorderHover = new Color(84, 70, 98),
    };

    private static readonly SurfaceTokens CustomLight = new()
    {
        Background = new Color(236, 240, 232),
        Surface1 = new Color(224, 230, 218),
        Surface2 = new Color(212, 220, 204),
        Surface3 = new Color(198, 208, 188),
        Foreground = new Color(26, 32, 20),
        ForegroundMuted = new Color(74, 84, 64),
        ForegroundSubtle = new Color(130, 140, 118),
        Border = new Color(206, 214, 198),
        BorderHover = new Color(188, 198, 178),
    };

    /// <summary>Every palette in both themes; <see cref="SurfacePalette.Custom"/> is a caller's surface that authors
    /// none of the optional values.</summary>
    public static TheoryData<AppTheme, SurfacePalette> Surfaces
    {
        get
        {
            var data = new TheoryData<AppTheme, SurfacePalette>();
            foreach (var theme in Enum.GetValues<AppTheme>())
            foreach (var palette in Enum.GetValues<SurfacePalette>())
                data.Add(theme, palette);
            return data;
        }
    }

    private static void Use(AppTheme theme, SurfacePalette palette)
    {
        ThemeManager.Initialize(theme, surface: palette);
        if (palette == SurfacePalette.Custom)
            ThemeManager.SetSurface(theme == AppTheme.Dark ? CustomDark : CustomLight);
    }

    private static double Contrast(Color a, Color b) =>
        ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));

    private static (string Name, Color Color)[] Hosts(ThemeTokens t) =>
        [
            (nameof(t.Background), t.Background),
            (nameof(t.Surface1), t.Surface1),
            (nameof(t.SurfaceSunken), t.SurfaceSunken),
            (nameof(t.SurfaceRaised), t.SurfaceRaised),
            (nameof(t.SurfaceOverlay), t.SurfaceOverlay),
        ];

    private static void AssertFloors(ThemeTokens tokens)
    {
        Assert.Equal((255, 255), (tokens.ControlBorder.A, tokens.ControlBorderHover.A));
        foreach (var (name, host) in Hosts(tokens))
        {
            double rest = Contrast(tokens.ControlBorder, host);
            double hover = Contrast(tokens.ControlBorderHover, host);
            Assert.True(rest >= 3.0, $"ControlBorder {tokens.ControlBorder} on {name} {host}: {rest:F2}");
            Assert.True(hover >= 4.0, $"ControlBorderHover {tokens.ControlBorderHover} on {name} {host}: {hover:F2}");
        }
    }

    // ── The ratios ──

    [Theory]
    [MemberData(nameof(Surfaces))]
    public void High_ClearsTheFloorsOnEverySurface(AppTheme theme, SurfacePalette palette)
    {
        Use(theme, palette);

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        AssertFloors(ThemeManager.Current);
        Assert.NotEqual(ThemeManager.Current.ControlBorder, ThemeManager.Current.ControlBorderHover);
    }

    [Theory]
    [InlineData(AppTheme.Dark, 0x6B, 0x72, 0x80)]
    [InlineData(AppTheme.Light, 0x7D, 0x85, 0x93)]
    public void High_Neutral_PaintsItsAuthoredBorder(AppTheme theme, byte r, byte g, byte b)
    {
        ThemeManager.Initialize(theme, controlBorderContrast: ControlBorderContrast.High);

        Assert.Equal(new Color(r, g, b), ThemeManager.Current.ControlBorder);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void High_DerivesTheLeastMixThatHolds(AppTheme theme)
    {
        Use(theme, SurfacePalette.Slate);
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var t = ThemeManager.Current;

        foreach (var (painted, floor) in new[] { (t.ControlBorder, 3.0), (t.ControlBorderHover, 4.0) })
        {
            int step = Enumerable.Range(0, 256).First(i => Color.Lerp(t.Border, t.Foreground, i / 255f) == painted);
            var before = Color.Lerp(t.Border, t.Foreground, (step - 1) / 255f);
            Assert.Contains(Hosts(t), host => Contrast(before, host.Color) < floor);
        }
    }

    [Fact]
    public void High_KeepsWhatACallerAuthors()
    {
        var rest = new Color(150, 150, 160);
        var hover = new Color(190, 190, 200);
        ThemeManager.SetSurface(CustomDark with { ControlBorder = rest, ControlBorderHover = hover });

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        Assert.Equal((rest, hover), (ThemeManager.Current.ControlBorder, ThemeManager.Current.ControlBorderHover));
    }

    [Fact]
    public void High_LiftsAnAuthoredValueThatMissesTheFloor()
    {
        ThemeManager.SetSurface(
            CustomDark with
            {
                ControlBorder = new Color(80, 60, 60),
                ControlBorderHover = new Color(90, 60, 60),
            }
        );

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        AssertFloors(ThemeManager.Current);
    }

    [Fact]
    public void High_KeepsStructuralBordersThatAlreadyClear()
    {
        var border = new Color(170, 170, 180);
        var hover = new Color(200, 200, 210);
        ThemeManager.SetSurface(CustomDark with { Border = border, BorderHover = hover });

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        Assert.Equal((border, hover), (ThemeManager.Current.ControlBorder, ThemeManager.Current.ControlBorderHover));
    }

    [Fact]
    public void High_MeasuresATranslucentBorderAsItLands()
    {
        // White at 10%: its own channels clear any floor, the line it paints does not.
        ThemeManager.SetSurface(
            CustomDark with
            {
                Border = new Color(255, 255, 255, 26),
                BorderHover = new Color(255, 255, 255, 40),
            }
        );

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        AssertFloors(ThemeManager.Current);
        Assert.NotEqual(Color.White, ThemeManager.Current.ControlBorder);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void High_MeasuresTheSurfacesTheRecipeResolved(AppTheme theme)
    {
        ThemeManager.Initialize(theme, controlBorderContrast: ControlBorderContrast.High);
        var authored = ThemeManager.Current.ControlBorder;

        // Each step moves a well and an overlay toward the border, past what the authored value clears.
        ThemeManager.SetSurfaceStyle(
            SurfaceStyles.Default with
            {
                SurfaceOverlay = (s, _) => Color.Lerp(s.Surface3, s.Foreground, 0.1f),
                SurfaceSunken = (s, _) => s.Surface3,
            }
        );

        Assert.NotEqual(authored, ThemeManager.Current.ControlBorder);
        AssertFloors(ThemeManager.Current);
    }

    [Fact]
    public void High_StopsAtTheForeground()
    {
        var foreground = new Color(90, 90, 90);
        ThemeManager.SetSurface(CustomDark with { Foreground = foreground });

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        Assert.Equal((foreground, foreground), (ThemeManager.Current.ControlBorder, ThemeManager.Current.ControlBorderHover));
    }

    [Theory]
    [InlineData(ThemePreset.Default)]
    [InlineData(ThemePreset.Flat)]
    public void High_ClearsTheFloorsUnderEveryPreset(ThemePreset preset)
    {
        ThemeManager.Initialize(preset: preset, controlBorderContrast: ControlBorderContrast.High);

        AssertFloors(ThemeManager.Current);
    }

    // ── Standard ──

    [Theory]
    [MemberData(nameof(Surfaces))]
    public void Standard_EqualsTheStructuralBorders_AndHighChangesNothingElse(AppTheme theme, SurfacePalette palette)
    {
        Use(theme, palette);
        var standard = ThemeManager.Current;
        Assert.Equal((standard.Border, standard.BorderHover), (standard.ControlBorder, standard.ControlBorderHover));

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var high = ThemeManager.Current;

        foreach (var property in typeof(ThemeTokens).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name is nameof(ThemeTokens.ControlBorder) or nameof(ThemeTokens.ControlBorderHover))
                continue;
            Assert.True(Same(property.GetValue(standard), property.GetValue(high)), $"{property.Name} differs");
        }

        ThemeManager.SetControlBorderContrast(ControlBorderContrast.Standard);
        Assert.Equal(standard.Border, ThemeManager.Current.ControlBorder);
        Assert.Equal(standard.BorderHover, ThemeManager.Current.ControlBorderHover);
    }

    [Fact]
    public void Standard_IgnoresWhatASurfaceAuthors()
    {
        ThemeManager.SetSurface(CustomDark with { ControlBorder = Color.White, ControlBorderHover = Color.White });

        Assert.Equal(CustomDark.Border, ThemeManager.Current.ControlBorder);
        Assert.Equal(CustomDark.BorderHover, ThemeManager.Current.ControlBorderHover);
    }

    [Fact]
    public void TokensBuiltByHand_FollowTheirOwnStructuralBorders()
    {
        var tokens = new ThemeTokens { Border = Color.White, BorderHover = Color.Black };

        Assert.Equal((Color.White, Color.Black), (tokens.ControlBorder, tokens.ControlBorderHover));
        Assert.Equal(Color.Black, (tokens with { Border = Color.Black }).ControlBorder);
    }

    // ── The axis ──

    [Fact]
    public void SetControlBorderContrast_RaisesTokensChangedAndBumpsGeneration()
    {
        int raised = 0;
        int before = ThemeManager.Generation;
        void Handler() => raised++;
        ThemeManager.TokensChanged += Handler;
        try
        {
            ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        }
        finally
        {
            ThemeManager.TokensChanged -= Handler;
        }

        Assert.Equal(1, raised);
        Assert.Equal(ControlBorderContrast.High, ThemeManager.ControlBorderContrast);
        Assert.True(ThemeManager.Generation > before);
    }

    [Fact]
    public void High_SurvivesASurfaceAndAThemeChange()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        ThemeManager.SetSurface(SurfacePalette.Sepia);
        AssertFloors(ThemeManager.Current);
        ThemeManager.SetTheme(AppTheme.Light);
        AssertFloors(ThemeManager.Current);
    }

    [Fact]
    public void Initialize_ResetsToStandard()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);

        ThemeManager.Initialize();

        Assert.Equal(ControlBorderContrast.Standard, ThemeManager.ControlBorderContrast);
    }

    [Fact]
    public void CaptureAndApply_RoundTripTheAxisThroughJson()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var json = JsonSerializer.Serialize(ThemeManager.CaptureState(), ThemeStateJsonContext.Default.ThemeState);
        Assert.Contains("\"controlBorderContrast\": \"High\"", json, StringComparison.Ordinal);
        ThemeManager.Initialize();

        ThemeManager.Apply(JsonSerializer.Deserialize(json, ThemeStateJsonContext.Default.ThemeState)!, notify: false);

        Assert.Equal(ControlBorderContrast.High, ThemeManager.ControlBorderContrast);
        Assert.NotEqual(ThemeManager.Current.Border, ThemeManager.Current.ControlBorder);
    }

    [Fact]
    public void ASavedStateWithoutTheAxis_LoadsAsStandard()
    {
        ThemeManager.SetControlBorderContrast(ControlBorderContrast.High);
        var old = JsonSerializer.Deserialize(
            """{"mode":"Dark","surface":"Slate","selectionTint":"Neutral"}""",
            ThemeStateJsonContext.Default.ThemeState
        )!;
        Assert.Equal(ControlBorderContrast.Standard, old.ControlBorderContrast);

        ThemeManager.Apply(old, notify: false);

        Assert.Equal(ControlBorderContrast.Standard, ThemeManager.ControlBorderContrast);
        Assert.Equal(ThemeManager.Current.Border, ThemeManager.Current.ControlBorder);
    }

    [Fact]
    public void ConfigurationAndState_CarryTheAxis()
    {
        var config = new ApplicationConfiguration { ControlBorderContrast = ControlBorderContrast.High };
        Assert.Equal(ControlBorderContrast.Standard, new ApplicationConfiguration().ControlBorderContrast);

        var state = new ThemeState();
        Assert.Equal(ControlBorderContrast.Standard, state.ControlBorderContrast);
        state.CopyFrom(ThemeState.FromConfiguration(config));
        Assert.Equal(ControlBorderContrast.High, state.ControlBorderContrast);

        ThemeBootstrap.InitializeFromConfiguration(config);
        Assert.Equal(ControlBorderContrast.High, ThemeManager.ControlBorderContrast);
    }

    private static bool Same(object? a, object? b) =>
        (a, b) switch
        {
            (ReadOnlyMemory<BoxShadow> x, ReadOnlyMemory<BoxShadow> y) => x.Span.SequenceEqual(y.Span),
            (IEnumerable x, IEnumerable y) when a is not string => x.Cast<object>().SequenceEqual(y.Cast<object>()),
            _ => Equals(a, b),
        };
}
