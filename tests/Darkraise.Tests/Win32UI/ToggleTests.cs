namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ToggleTests
{
    public ToggleTests() => ThemeManager.Initialize();

    private static Swap SunMoon() =>
        new()
        {
            OnContent = new Icon { Kind = IconKind.Moon, IconSize = 16 },
            OffContent = new Icon { Kind = IconKind.Sun, IconSize = 16 },
        };

    [Fact]
    public void Content_IsHostedNonInteractiveAndFocusless()
    {
        var swap = SunMoon();
        _ = new Toggle { Content = swap };
        Assert.True(swap.IsVisualNode);
        Assert.False(swap.IsHitTestVisible); // clicks must reach the Toggle
        Assert.False(swap.Focusable); // the Toggle owns focus
    }

    [Fact]
    public void IsOn_DrivesHostedSwap_OneWay()
    {
        var swap = SunMoon();
        var toggle = new Toggle { Content = swap };
        Assert.False(swap.IsOn);

        toggle.IsOn = true;
        Assert.True(swap.IsOn);

        toggle.IsOn = false;
        Assert.False(swap.IsOn);
    }

    [Fact]
    public void SettingContent_AlignsSwapToCurrentToggleState()
    {
        var swap = SunMoon();
        var toggle = new Toggle { IsOn = true }; // on before the content is attached
        toggle.Content = swap;
        Assert.True(swap.IsOn);
    }

    [Fact]
    public void Click_TogglesAndDrivesSwap()
    {
        var swap = SunMoon();
        var toggle = new Toggle { Content = swap };
        bool? toggled = null;
        toggle.IsOnChanged += v => toggled = v;

        toggle.OnClick();
        Assert.True(toggle.IsOn);
        Assert.True(swap.IsOn);
        Assert.True(toggled);

        toggle.OnClick();
        Assert.False(toggle.IsOn);
        Assert.False(swap.IsOn);
    }

    [Fact]
    public void Measure_IconSizedContent_FloorsToControlHeightSquare()
    {
        var toggle = new Toggle { Content = SunMoon() };
        var size = toggle.MeasureOverride(new Size(1000, 1000));
        int ch = ThemeManager.Current.ControlHeightSm;

        Assert.Equal(ch, size.Height); // icon-sized content floors to the control height
        Assert.True(size.Width >= ch); // never narrower than the floor
        Assert.True(size.Width <= ch + 24); // not stretched into a wide bar
    }

    [Fact]
    public void Paint_WithContent_RendersSwapGlyphs_AndSkipsText()
    {
        var toggle = new Toggle { Text = "HIDDEN", Content = SunMoon() };

        var ctx = new RecordingDrawingContext();
        toggle.OnPaintContent(ctx, new Rectangle(0, 0, 32, 32));

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath"); // the swap's icon drew
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "HIDDEN"); // Content supersedes Text
    }
}
