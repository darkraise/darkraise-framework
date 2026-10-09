namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ToggleTests
{
    public ToggleTests() => ThemeManager.Initialize();

    private static void AssertGlyphColor(RecordingDrawingContext ctx, Color expected)
    {
        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath").ToList();
        Assert.NotEmpty(strokes);
        Assert.All(strokes, r => Assert.Equal(expected, r.Color));
    }

    // ── A-19: full state matrix (unchecked/checked × rest/hover/pressed) ──

    [Fact]
    public void ComputeBoxStyle_Unchecked_Rest_TransparentFill()
    {
        var t = new Toggle();
        Assert.Equal(Color.Transparent, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Unchecked_Hover_Surface1()
    {
        var t = new Toggle();
        t.IsHovered = true;
        t.OnMouseEnter(); // InputRouter sets IsHovered, then calls this — invalidates the box style cache
        Assert.Equal(ThemeManager.Current.Surface1, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Unchecked_Pressed_Surface2()
    {
        var t = new Toggle();
        t.IsPressed = true;
        t.OnMouseDown(MouseButton.Left, 0, 0); // InputRouter sets IsPressed, then calls this
        Assert.Equal(ThemeManager.Current.Surface2, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Checked_Rest_PrimaryBase()
    {
        var t = new Toggle { IsOn = true };
        Assert.Equal(ThemeManager.Current.Primary.Base, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Checked_Hover_PrimaryHover()
    {
        var t = new Toggle { IsOn = true };
        t.IsHovered = true;
        t.OnMouseEnter();
        Assert.Equal(ThemeManager.Current.Primary.Hover, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Checked_Pressed_PrimaryPressed()
    {
        var t = new Toggle { IsOn = true };
        t.IsPressed = true;
        t.OnMouseDown(MouseButton.Left, 0, 0);
        Assert.Equal(ThemeManager.Current.Primary.Pressed, t.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ComputeBoxStyle_Checked_PressReleased_ReturnsToRest()
    {
        var t = new Toggle { IsOn = true };
        t.IsPressed = true;
        t.OnMouseDown(MouseButton.Left, 0, 0);
        Assert.Equal(ThemeManager.Current.Primary.Pressed, t.CurrentBoxStyle.Background);

        t.IsPressed = false;
        t.OnMouseUp(MouseButton.Left, 0, 0); // must also invalidate, or the pressed fill would stick
        Assert.Equal(ThemeManager.Current.Primary.Base, t.CurrentBoxStyle.Background);
    }

    // ── actions.md Toggle States table, "Rest | Unchecked": "transparent fill, no border".
    // Hover/Pressed | Unchecked are silent on border (fill-only recipes), so borderless carries
    // forward from Rest rather than reintroducing one. ──

    [Fact]
    public void ComputeBoxStyle_Unchecked_Rest_NoBorder()
    {
        var t = new Toggle();
        Assert.Null(t.CurrentBoxStyle.BorderColor);
        Assert.Equal(0f, t.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void ComputeBoxStyle_Unchecked_Hover_NoBorder()
    {
        var t = new Toggle();
        t.IsHovered = true;
        t.OnMouseEnter();
        Assert.Null(t.CurrentBoxStyle.BorderColor);
        Assert.Equal(0f, t.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void ComputeBoxStyle_Unchecked_Pressed_NoBorder()
    {
        var t = new Toggle();
        t.IsPressed = true;
        t.OnMouseDown(MouseButton.Left, 0, 0);
        Assert.Null(t.CurrentBoxStyle.BorderColor);
        Assert.Equal(0f, t.CurrentBoxStyle.BorderWidth);
    }

    // ── A-19: glyph colors — icon-only climbs from ForegroundMuted, a label stays full-strength,
    // checked always reads Primary.Foreground regardless of hover/press ──

    [Fact]
    public void Paint_IconOnly_Unchecked_Rest_GlyphIsForegroundMuted()
    {
        var t = new Toggle { Icon = IconKind.Star };
        var ctx = new RecordingDrawingContext();
        t.OnPaintContent(ctx, new Rectangle(0, 0, 32, 32));
        AssertGlyphColor(ctx, ThemeManager.Current.ForegroundMuted);
    }

    [Fact]
    public void Paint_IconOnly_Unchecked_Hover_GlyphRisesToForeground()
    {
        var t = new Toggle { Icon = IconKind.Star };
        t.IsHovered = true; // OnPaintContent reads state fresh — no box-style cache involved
        var ctx = new RecordingDrawingContext();
        t.OnPaintContent(ctx, new Rectangle(0, 0, 32, 32));
        AssertGlyphColor(ctx, ThemeManager.Current.Foreground);
    }

    [Fact]
    public void Paint_IconOnly_Unchecked_Pressed_GlyphIsForeground()
    {
        var t = new Toggle { Icon = IconKind.Star };
        t.IsPressed = true;
        var ctx = new RecordingDrawingContext();
        t.OnPaintContent(ctx, new Rectangle(0, 0, 32, 32));
        AssertGlyphColor(ctx, ThemeManager.Current.Foreground);
    }

    [Fact]
    public void Paint_LabeledToggle_Unchecked_Rest_LabelIsFullForeground_NotMuted()
    {
        var t = new Toggle { Text = "Bold" };
        var ctx = new RecordingDrawingContext();
        t.OnPaintContent(ctx, new Rectangle(0, 0, 60, 32));
        Assert.Equal(ThemeManager.Current.Foreground, Assert.Single(ctx.Texts).Color);
    }

    [Fact]
    public void Paint_Checked_Icon_GlyphIsPrimaryForeground_RegardlessOfHover()
    {
        var t = new Toggle { Icon = IconKind.Star, IsOn = true };
        t.IsHovered = true;
        var ctx = new RecordingDrawingContext();
        t.OnPaintContent(ctx, new Rectangle(0, 0, 32, 32));
        AssertGlyphColor(ctx, ThemeManager.Current.Primary.Foreground);
    }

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
