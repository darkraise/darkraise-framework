namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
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
    public void Focus_within_recolors_border_ring_stays_keyboard_only()
    {
        // §6/TI-6: any focus turns the border BorderFocus; the halo appears only for KEYBOARD
        // focus of the inner field — pointer focus-within shows no ring.
        var g = new InputGroup();
        g.SetFocusWithinForTest(true);
        Assert.Equal(ThemeManager.Current.Primary.Base, g.CurrentBoxStyle.BorderColor);
        Assert.Null(g.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void Inner_keyboard_focus_adds_the_halo_and_reconcile_drops_it()
    {
        var g = new InputGroup();
        g.Input.IsFocusVisible = true;
        var t = ThemeManager.Current;
        var ring = g.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
        Assert.Equal(ThemeTokens.FocusHaloWidth, ring.Value.Width);
        Assert.Null(ring.Value.InnerColor); // the shell border IS the 1px outline

        // The router's same-control reconcile flips IsFocusVisible WITHOUT focus events — the
        // shell must drop the halo on that transition (Control.FocusVisibleChanged seam).
        g.Input.IsFocusVisible = false;
        Assert.Null(g.CurrentBoxStyle.FocusRing);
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

    private sealed class KeyProbe : ContainerControl
    {
        public readonly List<int> Keys = [];

        protected internal override bool OnKeyDown(int keyCode)
        {
            Keys.Add(keyCode);
            return true;
        }
    }

    [Fact]
    public void CtrlEnter_WithNoSubmitSubscriber_ReachesTheHost()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var host = new KeyProbe { OwnerWindow = window, IsVisualNode = true };
        window.Add(host);
        var group = new InputGroup();
        host.Add(group);
        router.SetFocus(group.Input);

        Assert.True(group.Input.HandleEnterKeyDown(shift: false, ctrl: true));

        Assert.Equal(new[] { 0x0D }, host.Keys);
    }

    [Fact]
    public void CtrlEnter_WithASubmitSubscriber_RaisesSubmittedOnly()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var host = new KeyProbe { OwnerWindow = window, IsVisualNode = true };
        window.Add(host);
        var group = new InputGroup();
        host.Add(group);
        int submits = 0;
        group.Submitted += () => submits++;
        router.SetFocus(group.Input);

        Assert.True(group.Input.HandleEnterKeyDown(shift: false, ctrl: true));

        Assert.Equal(1, submits);
    }
}
