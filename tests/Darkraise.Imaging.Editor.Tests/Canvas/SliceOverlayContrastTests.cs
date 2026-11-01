using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

// Inside Darkraise.Imaging.* the bare name binds to the Darkraise.Imaging.Color namespace first.
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>OP-3: every slice outline keeps its token's hue and clears 3:1 against both checkerboard tones.</summary>
[Collection("ThemeManager")]
public sealed class SliceOverlayContrastTests
{
    private static double Ratio(Color a, Color b)
    {
        double la = ColorHelper.GetLuminance(a);
        double lb = ColorHelper.GetLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact]
    public void EveryOutlineColourClearsThreeToOneOnBothCheckerTonesInEveryTheme()
    {
        var theme = ThemeManager.Theme;
        var accent = ThemeManager.Accent;
        var surface = ThemeManager.Surface;
        try
        {
            foreach (var appTheme in Enum.GetValues<AppTheme>())
            foreach (var palette in Enum.GetValues<SurfacePalette>())
            foreach (var preset in Enum.GetValues<AccentPreset>())
            {
                ThemeManager.SetTheme(appTheme);
                ThemeManager.SetSurface(palette);
                ThemeManager.SetAccent(preset);
                var tokens = ThemeManager.Current;
                var (checkerBase, checkerAlternate) = CanvasControl.CheckerColors(tokens);
                var painted = SliceOverlay.Palette(tokens);
                string where = $"{appTheme}/{palette}/{preset}";

                foreach (
                    var (name, token, colour) in new[]
                    {
                        ("border", tokens.Border, painted.Border),
                        ("accent", tokens.Primary.Base, painted.Accent),
                        ("warning", tokens.Warning.Base, painted.Warning),
                    }
                )
                {
                    Assert.True(
                        Ratio(colour, checkerBase) >= SliceOverlay.OutlineContrastFloor
                            && Ratio(colour, checkerAlternate) >= SliceOverlay.OutlineContrastFloor,
                        $"{where}: the {name} outline {colour} is under 3:1 on a checker tone"
                    );
                    bool tokenClears =
                        Ratio(token, checkerBase) >= SliceOverlay.OutlineContrastFloor
                        && Ratio(token, checkerAlternate) >= SliceOverlay.OutlineContrastFloor;
                    if (tokenClears)
                        Assert.True(
                            token == colour,
                            $"{where}: the {name} token already clears 3:1 and must be painted unchanged"
                        );
                }
            }
        }
        finally
        {
            ThemeManager.SetTheme(theme);
            ThemeManager.SetSurface(surface);
            ThemeManager.SetAccent(accent);
        }
    }
}
