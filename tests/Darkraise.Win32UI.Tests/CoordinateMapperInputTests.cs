namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CoordinateMapperInputTests
{
    public CoordinateMapperInputTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    private sealed class ProbeControl : Control
    {
        internal readonly List<(int X, int Y)> Downs = [];

        protected internal override void OnMouseDown(MouseButton button, int x, int y) => Downs.Add((x, y));
    }

    [Fact]
    public void HitTestAndCoordinateDelivery_AgreeUnderScale()
    {
        var host = new ScalingHost(2f)
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        var probe = new ProbeControl
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
        };
        host.Add(probe);
        host.X = 0;
        host.Y = 0;
        probe.X = 10;
        probe.Y = 10;

        // The probe's centre in child space is (30, 20); at 2x that is window point (60, 40).
        var hit = HitTestEngine.HitTest(host, 60, 40);
        Assert.Same(probe, hit);

        var (lx, ly) = CoordinateMapper.FromWindow(probe, 60f, 40f);

        // The delivered point must land inside the probe's own bounds.
        Assert.InRange(lx, 0f, probe.Width);
        Assert.InRange(ly, 0f, probe.Height);
        Assert.Equal(20f, lx, 3);
        Assert.Equal(10f, ly, 3);
    }

    [Fact]
    public void FromWindow_AtIdentity_MatchesLegacySubtraction()
    {
        var outer = new Panel
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        var inner = new Panel
        {
            Width = 100,
            Height = 50,
            IsVisualNode = true,
        };
        var leaf = new Panel
        {
            Width = 20,
            Height = 10,
            IsVisualNode = true,
        };
        outer.Add(inner);
        inner.Add(leaf);
        outer.X = 17;
        outer.Y = 23;
        inner.X = 4;
        inner.Y = 6;
        leaf.X = 2;
        leaf.Y = 3;

        var (x, y) = CoordinateMapper.FromWindow(leaf, 200f, 150f);

        Assert.Equal(200 - 17 - 4 - 2, (int)x);
        Assert.Equal(150 - 23 - 6 - 3, (int)y);
    }
}
