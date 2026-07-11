namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class InputGroupTests
{
    public InputGroupTests() => ThemeManager.Initialize();

    [Fact]
    public void Input_is_a_flat_textarea()
    {
        var g = new InputGroup();
        Assert.True(g.Input.Flat);
    }

    [Fact]
    public void Footer_adds_height_over_no_footer()
    {
        var noFooter = new InputGroup();
        noFooter.Input.LineHeightOverrideForTest = 20f;
        var withFooter = new InputGroup
        {
            Footer = new Panel { Height = 28, IsVisualNode = true },
        };
        withFooter.Input.LineHeightOverrideForTest = 20f;
        var a = noFooter.MeasureOverride(new Size(400, 1000));
        var b = withFooter.MeasureOverride(new Size(400, 1000));
        Assert.True(b.Height > a.Height);
    }

    [Fact]
    public void Explicit_height_wins()
    {
        var g = new InputGroup { Height = 200 };
        g.Input.LineHeightOverrideForTest = 20f;
        Assert.Equal(200, g.MeasureOverride(new Size(400, 1000)).Height);
    }

    [Fact]
    public void Footer_setter_swaps_child()
    {
        var g = new InputGroup();
        var a = new Panel { IsVisualNode = true };
        var b = new Panel { IsVisualNode = true };
        g.Footer = a;
        Assert.Contains(a, g.Children);
        g.Footer = b;
        Assert.Contains(b, g.Children);
        Assert.DoesNotContain(a, g.Children);
    }

    [Fact]
    public void Value_proxy_routes_to_input()
    {
        var g = new InputGroup { Value = "hello" };
        Assert.Equal("hello", g.Input.Text);
    }

    [Fact]
    public void Focus_within_shows_focus_ring()
    {
        var g = new InputGroup();
        g.SetFocusWithinForTest(false);
        Assert.Null(g.CurrentBoxStyle.FocusRing);
        g.SetFocusWithinForTest(true);
        Assert.NotNull(g.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var g = new InputGroup();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, g.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AutoGrow_input_grows_the_group()
    {
        var g = new InputGroup();
        g.Input.LineHeightOverrideForTest = 20f;
        g.Input.AutoGrow = true;
        g.Input.MinRows = 1;
        g.Input.MaxRows = 6;
        g.Input.SetTextForTest("one line");
        int shortH = g.MeasureOverride(new Size(400, 10000)).Height;
        g.Input.SetTextForTest("a\nb\nc\nd");
        int tallH = g.MeasureOverride(new Size(400, 10000)).Height;
        Assert.True(tallH > shortH);
    }
}
