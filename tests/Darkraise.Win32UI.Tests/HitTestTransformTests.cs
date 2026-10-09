namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HitTestTransformTests
{
    public HitTestTransformTests() => ThemeManager.Initialize();

    private sealed class ScalingHost(float scale) : ContainerControl
    {
        internal override ChildRenderTransform? GetChildRenderTransform() => new(scale, scale, 0f, 0f);
    }

    [Fact]
    public void HitTest_AtFractionalScale_PicksTheCorrectChild()
    {
        // X/Y are set AFTER Add(): ContainerControl.Add() runs PerformLayout(), and with no
        // Layout manager assigned it arrange-fills every child to the container's origin,
        // silently discarding X/Y set in an object initializer beforehand.
        var host = new ScalingHost(3f)
        {
            X = 0,
            Y = 0,
            Width = 600,
            Height = 400,
            IsVisualNode = true,
        };
        var first = new Panel
        {
            Width = 10,
            Height = 10,
            IsVisualNode = true,
        };
        var second = new Panel
        {
            Width = 10,
            Height = 10,
            IsVisualNode = true,
        };
        host.Add(first);
        host.Add(second);
        first.X = 0;
        first.Y = 0;
        second.X = 10;
        second.Y = 0;

        // Child-space x = 29/3 = 9.67 lies in `first`; integer division would give 9 as well,
        // but x = 31/3 = 10.33 lies in `second` where integer division gives 10 — the boundary
        // is where truncation used to misattribute the hit.
        Assert.Same(first, HitTestEngine.HitTest(host, 29, 5));
        Assert.Same(second, HitTestEngine.HitTest(host, 31, 5));
    }

    [Fact]
    public void HitTest_AtIdentity_IsUnchanged()
    {
        var outer = new Panel
        {
            X = 0,
            Y = 0,
            Width = 200,
            Height = 200,
            IsVisualNode = true,
        };
        var inner = new Panel
        {
            Width = 40,
            Height = 40,
            IsVisualNode = true,
        };
        outer.Add(inner);
        inner.X = 20;
        inner.Y = 30;

        // HitTestChildren only ever tests `outer`'s children against the point, never `outer`
        // itself (see HitTestEngineTests — a passive full-window overlay still falls through to
        // whatever is behind it, never to the container that was queried). A point outside every
        // child therefore hits nothing.
        Assert.Same(inner, HitTestEngine.HitTest(outer, 25, 35));
        Assert.Null(HitTestEngine.HitTest(outer, 5, 5));
    }
}
