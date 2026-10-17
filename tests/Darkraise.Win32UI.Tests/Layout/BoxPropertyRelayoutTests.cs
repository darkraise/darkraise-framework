namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class BoxPropertyRelayoutTests
{
    public BoxPropertyRelayoutTests() => ThemeManager.Initialize();

    // Non-visual host without an HWND: its PerformLayout body no-ops, so the call count is the
    // observable RequestHostLayout contract.
    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    private static (CountingHost Host, Label Child) Hosted()
    {
        var host = new CountingHost();
        var child = new Label { Text = "Name" };
        host.Add(child);
        return (host, child);
    }

    [Fact]
    public void A_padding_change_requests_host_layout_and_the_same_value_does_not()
    {
        var (host, child) = Hosted();
        child.Padding = new Padding(4, 4, 4, 4);
        int baseline = host.Layouts;

        child.Padding = new Padding(4, 4, 4, 4);
        Assert.Equal(baseline, host.Layouts);

        child.Padding = new Padding(8, 4, 8, 4);
        Assert.Equal(baseline + 1, host.Layouts);
    }

    [Fact]
    public void A_margin_change_requests_host_layout_and_the_same_value_does_not()
    {
        var (host, child) = Hosted();
        child.Margin = new Margin(4, 0, 4, 0);
        int baseline = host.Layouts;

        child.Margin = new Margin(4, 0, 4, 0);
        Assert.Equal(baseline, host.Layouts);

        child.Margin = new Margin(0, 6, 0, 6);
        Assert.Equal(baseline + 1, host.Layouts);
    }

    [Fact]
    public void A_border_colour_change_requests_host_layout_and_the_same_value_does_not()
    {
        var (host, child) = Hosted();
        var colour = ThemeManager.Current.Destructive.Base;
        child.BorderColor = colour;
        int baseline = host.Layouts;

        child.BorderColor = colour;
        Assert.Equal(baseline, host.Layouts);

        child.BorderColor = null;
        Assert.Equal(baseline + 1, host.Layouts);
    }
}
