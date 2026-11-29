namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Regression coverage for the Popover.MaxWidth/MaxHeight -> base Control member migration
// (req 3): MeasurePopupContent must budget/clamp exactly as it did when Popover declared
// these members itself. Source-compatible rename, not new behavior.
[Collection("ThemeManager")]
public class PopoverMeasureClampTests
{
    public PopoverMeasureClampTests() => ThemeManager.Initialize();

    private sealed class FixedContent(int width, int height) : Control
    {
        public override Size MeasureOverride(Size available) => new(width, height);
    }

    [Fact]
    public void MaxWidth_ClampsPopupWidthToMax()
    {
        var pop = new Popover { Content = new FixedContent(1000, 40), MaxWidth = 300 };

        var (w, _) = pop.MeasurePopupContentForTest();

        Assert.Equal(300, w);
    }

    [Fact]
    public void TextWithAMaxWidth_WrapsWithinIt_AndGrowsTaller()
    {
        var text = "Run 1 of 'flow' failed at flow/n2: " + string.Join(" ", Enumerable.Repeat("word", 80)) + " (line 2)";
        var (oneLineW, oneLineH) = new Popover { Text = text }.MeasurePopupContentForTest();

        var (w, h) = new Popover { Text = text, MaxWidth = 480 }.MeasurePopupContentForTest();

        Assert.True(oneLineW > 480, $"one line {oneLineW}");
        Assert.InRange(w, 60, 480);
        Assert.True(h > oneLineH * 2, $"wrapped {h}, one line {oneLineH}");
    }

    [Fact]
    public void MaxHeight_ClampsPopupHeightToMax()
    {
        var pop = new Popover { Content = new FixedContent(80, 1000), MaxHeight = 250 };

        var (_, h) = pop.MeasurePopupContentForTest();

        Assert.Equal(250, h);
    }

    [Fact]
    public void MaxUnset_FallsBackToContentSizePlusPadding()
    {
        int pad = Tokens().SpacingMd * 2;
        var pop = new Popover { Content = new FixedContent(80, 40) };

        var (w, h) = pop.MeasurePopupContentForTest();

        Assert.Equal(80 + pad, w);
        Assert.Equal(40 + pad, h);
    }

    [Fact]
    public void MaxUnset_ContentLargerThanDefaultBudget_StillUnclamped()
    {
        // Content measured against the 400/600 default fallback budget can still report
        // back larger than that budget (e.g. unwrapped text) — with Max unset there is no
        // ceiling, matching the pre-migration Popover-declared-member behavior.
        int pad = Tokens().SpacingMd * 2;
        var pop = new Popover { Content = new FixedContent(900, 40) };

        var (w, _) = pop.MeasurePopupContentForTest();

        Assert.Equal(900 + pad, w);
    }

    private static ThemeTokens Tokens() => ThemeManager.Current;
}
