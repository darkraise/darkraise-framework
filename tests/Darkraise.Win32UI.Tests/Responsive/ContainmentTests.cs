namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ContainmentTests
{
    public ContainmentTests() => ThemeManager.Initialize();

    private sealed class Host : ContainerControl
    {
        public void Resolve(int width, bool imposed) => ResolveResponsive(width, imposed);
    }

    private static Panel RuledPanel()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);
        return p;
    }

    [Fact]
    public void ImposedWidthResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900, imposed: true);

        Assert.True(child.Visible);
    }

    [Fact]
    public void ContentDeterminedWidthDoesNotResolve()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(900, imposed: false);

        Assert.False(child.Visible);
    }

    [Fact]
    public void UnboundedOfferNeverResolves()
    {
        var host = new Host { IsVisualNode = true };
        var child = RuledPanel();
        host.Add(child);

        host.Resolve(int.MaxValue, imposed: true);

        Assert.False(child.Visible);
    }

    [Fact]
    public void ExplicitWidthCountsAsImposed()
    {
        var panel = new Panel { IsVisualNode = true, Width = 900 };

        Assert.True(panel.HasExplicitWidth);
    }

    /// <summary>
    /// The oscillation fixture the containment rule exists to prevent: a hug-width parent that
    /// measures wider WITH child B than without, carrying a rule that hides B above a threshold
    /// between the two widths. Resolving against its own content-determined width would alternate
    /// forever. It must converge instead.
    /// </summary>
    [Fact]
    public void HugWidthOscillationFixtureConverges()
    {
        var hug = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Horizontal, 0) };
        var anchor = new Panel
        {
            IsVisualNode = true,
            Width = 350,
            Height = 20,
        };
        var b = new Panel
        {
            IsVisualNode = true,
            Width = 100,
            Height = 20,
        };
        b.AddResponsiveRule(ResponsiveProperty.Visible, 400, false);
        hug.Add(anchor);
        hug.Add(b);

        var states = new List<bool>();
        for (int pass = 0; pass < 8; pass++)
        {
            var desired = hug.Measure(new Size(int.MaxValue, int.MaxValue));
            hug.ArrangeOverride(new Rectangle(0, 0, desired.Width, desired.Height));
            states.Add(b.Visible);
        }

        // Every pass after the first must agree with the one before it — no alternation.
        for (int i = 2; i < states.Count; i++)
            Assert.Equal(states[i - 1], states[i]);
    }
}
