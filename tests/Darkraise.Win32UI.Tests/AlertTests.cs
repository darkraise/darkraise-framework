namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AlertTests
{
    public AlertTests() => ThemeManager.Initialize();

    [Fact]
    public void Constructor_UsesSpacingTokens_ForPaddingAndLayoutGap()
    {
        var alert = new Alert();

        var stack = Assert.IsType<StackLayout>(alert.Layout);
        Assert.Equal(ThemeManager.Current.SpacingXs, stack.Spacing);
        Assert.Equal(ThemeManager.Current.SpacingLg, alert.Padding.Left);
        Assert.Equal(ThemeManager.Current.SpacingLg, alert.Padding.Right);
        Assert.Equal(ThemeManager.Current.SpacingMd, alert.Padding.Top);
        Assert.Equal(ThemeManager.Current.SpacingMd, alert.Padding.Bottom);
    }

    [Fact]
    public void MeasureOverride_ReservesTheBorderAroundTheDescription()
    {
        const string text = "Nothing moves automatically. Preview, then apply.";
        var alert = new Alert
        {
            Title = "Review",
            Description = text,
            Variant = SemanticVariant.Info,
        };

        int height = alert.MeasureOverride(new Size(800, 400)).Height;

        float line = Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(text, ThemeManager.Current.FontSizeSm).Height;
        Assert.True(height - alert.Padding.Vertical - 2 - 22 >= line, $"{height} px leaves less than the {line} px line");
    }

    [Fact]
    public void Constructor_ReadsSpacingTokens_NotHardcodedLiterals()
    {
        // Regression: Padding(16, 12) and the StackLayout gap of 4 used to be raw literals that
        // happen to equal the Comfortable-density token values — so a default-density assertion
        // alone can't prove the source is Tokens.Spacing* rather than a coincidence. Switching
        // density before construction is the only way to distinguish "reads the token" from
        // "hardcoded to the token's Comfortable value".
        try
        {
            ThemeManager.SetDensity(Density.Compact);
            var compact = new Alert();
            var compactStack = Assert.IsType<StackLayout>(compact.Layout);
            Assert.Equal(ThemeManager.Current.SpacingLg, compact.Padding.Left);
            Assert.Equal(ThemeManager.Current.SpacingMd, compact.Padding.Top);
            Assert.Equal(ThemeManager.Current.SpacingXs, compactStack.Spacing);

            ThemeManager.SetDensity(Density.Spacious);
            var spacious = new Alert();

            Assert.NotEqual(compact.Padding.Left, spacious.Padding.Left);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    // ── Hug honesty (§13.1, Task 6.6): guard-only fill-type width ──

    [Fact]
    public void Unbounded_FallsBackToTheSameFloorConstant()
    {
        var alert = new Alert { Title = "Heads up", Description = "Something happened." };
        var size = alert.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(240, size.Width);
    }

    [Fact]
    public void Bounded_BelowFloor_StillClampsUpToFloor()
    {
        // Pre-existing floor behavior (available.Width < 240), unaffected by the new ceiling guard.
        var alert = new Alert();
        Assert.Equal(240, alert.MeasureOverride(new Size(100, 200)).Width);
    }

    [Fact]
    public void Bounded_AboveFloor_ReportsAvailableWidth()
    {
        var alert = new Alert();
        Assert.Equal(500, alert.MeasureOverride(new Size(500, 200)).Width);
    }
}
