namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CoordinateMapperTests
{
    public CoordinateMapperTests() => ThemeManager.Initialize();

    /// <summary>A container that scales its children, standing in for a real scaling host.</summary>
    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    private static (ScalingHost Host, Panel Child) ScaledTree(float scale)
    {
        var host = new ScalingHost(scale)
        {
            X = 10,
            Y = 20,
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        // ContainerControl.Add() runs PerformLayout(), which auto-fills a Layout-less
        // container's children to its top-left corner — so the child's explicit
        // position must be assigned after Add(), not via the object initializer.
        var child = new Panel
        {
            Width = 100,
            Height = 50,
            IsVisualNode = true,
        };
        host.Add(child);
        child.X = 5;
        child.Y = 7;
        return (host, child);
    }

    [Fact]
    public void FromWindow_WithoutTransform_MatchesPlainOffsetSubtraction()
    {
        var outer = new Panel
        {
            X = 10,
            Y = 20,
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
        outer.Add(inner);
        inner.X = 5;
        inner.Y = 7;

        var (x, y) = CoordinateMapper.FromWindow(inner, 100f, 100f);

        Assert.Equal(100f - 10f - 5f, x, 3);
        Assert.Equal(100f - 20f - 7f, y, 3);
    }

    [Fact]
    public void FromWindow_InvertsAncestorScale_BeforeSubtractingChildOffset()
    {
        var (host, child) = ScaledTree(2f);

        // Window point 110,120 is host-local 100,100; inverting the 2x scale gives
        // child-space 50,50; minus the child's own 5,7 origin gives 45,43.
        var (x, y) = CoordinateMapper.FromWindow(child, 110f, 120f);

        Assert.Equal(45f, x, 3);
        Assert.Equal(43f, y, 3);
    }

    [Fact]
    public void ToWindow_IsTheInverseOfFromWindow()
    {
        var (_, child) = ScaledTree(2f);

        var (wx, wy) = CoordinateMapper.ToWindow(child, 45f, 43f);
        var (lx, ly) = CoordinateMapper.FromWindow(child, wx, wy);

        Assert.Equal(110f, wx, 3);
        Assert.Equal(120f, wy, 3);
        Assert.Equal(45f, lx, 3);
        Assert.Equal(43f, ly, 3);
    }

    [Fact]
    public void RoundTrip_SurvivesNestedScales()
    {
        var outer = new ScalingHost(2f)
        {
            X = 3,
            Y = 4,
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        var middle = new ScalingHost(0.5f)
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        outer.Add(middle);
        middle.X = 6;
        middle.Y = 8;
        var leaf = new Panel
        {
            Width = 50,
            Height = 25,
            IsVisualNode = true,
        };
        middle.Add(leaf);
        leaf.X = 9;
        leaf.Y = 11;

        var (wx, wy) = CoordinateMapper.ToWindow(leaf, 12.5f, 17.25f);
        var (lx, ly) = CoordinateMapper.FromWindow(leaf, wx, wy);

        Assert.Equal(12.5f, lx, 3);
        Assert.Equal(17.25f, ly, 3);
    }

    [Fact]
    public void FromWindow_WithFractionalScale_KeepsSubPixelPrecision()
    {
        var (_, child) = ScaledTree(0.75f);

        var (x, _) = CoordinateMapper.FromWindow(child, 10f + 0.75f * (5f + 1f), 20f);

        Assert.Equal(1f, x, 3);
    }

    [Fact]
    public void FromWindow_IsAllocationFree()
    {
        var (_, child) = ScaledTree(2f);

        // Warm up so tiering and any lazy initialisation settle before measuring.
        for (int i = 0; i < 1000; i++)
            CoordinateMapper.FromWindow(child, 110f, 120f);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            CoordinateMapper.FromWindow(child, 110f, 120f);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void ToHwndClient_AccumulatesScaleFromAncestors()
    {
        var (host, child) = ScaledTree(2f);
        host.IsVisualNode = true;

        var mapped = CoordinateMapper.ToHwndClient(child);

        // host.Handle stays IntPtr.Zero here (no real HWND created in this suite — see
        // HwndGuardTests.cs), so the walk reaches the root without terminating early.
        Assert.Equal(IntPtr.Zero, mapped.Host);
        Assert.Equal(2f, mapped.ScaleX, 3);
        Assert.Equal(2f, mapped.ScaleY, 3);
        // child origin in host space is 2 * (5,7) = (10,14), plus the host's own (10,20)
        Assert.Equal(20f, mapped.X, 3);
        Assert.Equal(34f, mapped.Y, 3);
    }

    [Fact]
    public void ToHwndClient_WithoutScalingAncestors_ReportsUnitScale()
    {
        var outer = new Panel
        {
            X = 10,
            Y = 20,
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
        outer.Add(inner);
        inner.X = 5;
        inner.Y = 7;

        var mapped = CoordinateMapper.ToHwndClient(inner);

        Assert.Equal(IntPtr.Zero, mapped.Host);
        Assert.Equal(1f, mapped.ScaleX, 3);
        Assert.Equal(1f, mapped.ScaleY, 3);
        Assert.Equal(15f, mapped.X, 3);
        Assert.Equal(27f, mapped.Y, 3);
    }

    [Fact]
    public void ToHwndClient_SelfCheckRequiresALiveHandle_NotJustNonVisualNode()
    {
        // NativeWindow.DisallowHandleCreation is armed for the whole assembly (HwndGuardTests.cs),
        // so no Control here can ever report a non-zero Handle — CreateHandle throws under the
        // guard. That makes the actual "self/ancestor owns a live HWND" return path added by this
        // fix structurally unreachable in this headless suite; it mirrors the same limitation
        // already documented for Popover.FindHwndAncestor's live-Handle branches (see
        // PopoverAncestorScrollTests, which defers to the GUI harness). What IS verifiable here:
        // the self-check keys off BOTH "!IsVisualNode" AND "Handle != IntPtr.Zero" — a control
        // with IsVisualNode=false but no real Handle must NOT short-circuit with a zero offset; it
        // has to keep accumulating through its ancestors exactly as a visual-node control would.
        // Parent is wired directly (bypassing Add) so IsVisualNode=false survives — ContainerControl.Add
        // forces every child of a visual-node parent to IsVisualNode=true.
        var host = new ScalingHost(2f)
        {
            X = 10,
            Y = 20,
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        var query = new Panel
        {
            X = 5,
            Y = 7,
            Width = 100,
            Height = 50,
            IsVisualNode = false,
        };
        query.Parent = host;

        var mapped = CoordinateMapper.ToHwndClient(query);

        Assert.Equal(IntPtr.Zero, mapped.Host);
        Assert.Equal(2f, mapped.ScaleX, 3);
        Assert.Equal(2f, mapped.ScaleY, 3);
        Assert.Equal(20f, mapped.X, 3);
        Assert.Equal(34f, mapped.Y, 3);
    }
}
