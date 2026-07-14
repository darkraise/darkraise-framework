namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 0 (S1): <see cref="Control.HostSurface"/> resolves the surface a control rests
/// on from the nearest ancestor that paints one (<see cref="Control.ProvidedSurface"/>) or
/// declares one (<see cref="Control.HostSurfaceOverride"/>), defaulting to
/// <see cref="SurfaceLevel.Base"/> — with a topology-generation cache that must invalidate on
/// reparenting and on surface mutations.
/// </summary>
[Collection("ThemeManager")]
public class HostSurfaceResolutionTests
{
    public HostSurfaceResolutionTests() => ThemeManager.Initialize();

    private sealed class Probe : Control;

    [Fact]
    public void DeadEndWalk_ResolvesToBase()
    {
        Assert.Equal(SurfaceLevel.Base, new Probe().HostSurface);
    }

    [Fact]
    public void ChildOfSurfacePanel_ResolvesThatSurface()
    {
        var panel = new Panel { Surface = SurfaceLevel.Raised };
        var probe = new Probe();
        panel.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
    }

    [Fact]
    public void TransparentPanel_PassesThroughToNearestSurface()
    {
        var outer = new Panel { Surface = SurfaceLevel.Overlay };
        var inner = new Panel(); // Surface = None — paints nothing
        var probe = new Probe();
        outer.Add(inner);
        inner.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void CustomBackgroundColorPanel_ProvidesNothing()
    {
        // A custom color is outside the token ladder — the walk passes through; consumers that
        // need laddered steps on such a panel stamp HostSurfaceOverride instead.
        var outer = new Panel { Surface = SurfaceLevel.Raised };
        var custom = new Panel { Surface = SurfaceLevel.Overlay, BackgroundColor = new Color(10, 20, 30) };
        var probe = new Probe();
        outer.Add(custom);
        custom.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
    }

    [Fact]
    public void HostSurfaceOverride_OnDetachedRoot_CoversItselfAndSubtree()
    {
        // The manually-hosted-subtree seam: hosts that set OwnerWindow but never Parent
        // (DataGrid cell hosts, the find bar) stamp the hosted root.
        var root = new Panel { HostSurfaceOverride = SurfaceLevel.Overlay };
        var probe = new Probe();
        root.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, root.HostSurface);
        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void AncestorProvidedSurface_WinsOverItsOwnOverride()
    {
        // What an ancestor paints is directly behind us; its override describes only what shows
        // through when it paints nothing.
        var root = new Panel { Surface = SurfaceLevel.Raised, HostSurfaceOverride = SurfaceLevel.Overlay };
        var probe = new Probe();
        root.Add(probe);

        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface);
        Assert.Equal(SurfaceLevel.Overlay, root.HostSurface); // the root itself rests on its declared host
    }

    [Fact]
    public void WindowProvidesBase()
    {
        var window = new Window { Width = 100, Height = 100 };
        var probe = new Probe();
        window.Add(probe);

        Assert.Equal(SurfaceLevel.Base, probe.HostSurface);
    }

    [Fact]
    public void PopoverContent_ResolvesOverlay()
    {
        var popover = new Popover();
        var probe = new Probe();
        popover.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void MenuPopup_ResolvesOverlay_DespiteNullParent()
    {
        // MenuPopup is a self-painting leaf overlay: no child controls, Parent never set (it IS a
        // top-level popup), so the walk would dead-end at Base and a host-aware MenuRendering sweep
        // would step to Surface1 on SurfaceOverlay — invisible (1.035:1) — while DropdownMenu
        // (a real Popover) resolved Overlay through its parent chain. The constructor's
        // HostSurfaceOverride keeps the two menu paths agreeing under one shared renderer.
        var popup = new MenuPopup([new MenuItem { Text = "Copy" }], null);

        Assert.Null(popup.Parent);
        Assert.Equal(SurfaceLevel.Overlay, popup.HostSurface);
        Assert.Equal(ThemeManager.Current.Surface3, ThemeManager.Current.HoverStepFor(popup.HostSurface));
    }

    // ── Cache invalidation ──

    [Fact]
    public void Reparent_InvalidatesCachedResolution()
    {
        var raised = new Panel { Surface = SurfaceLevel.Raised };
        var overlay = new Panel { Surface = SurfaceLevel.Overlay };
        var probe = new Probe();
        raised.Add(probe);
        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface); // populate the cache

        raised.Detach(probe);
        overlay.Add(probe);

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void AncestorSurfaceMutation_InvalidatesCachedResolution()
    {
        var panel = new Panel { Surface = SurfaceLevel.Raised };
        var probe = new Probe();
        panel.Add(probe);
        Assert.Equal(SurfaceLevel.Raised, probe.HostSurface); // populate the cache

        panel.Surface = SurfaceLevel.Overlay;

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }

    [Fact]
    public void OverrideMutation_InvalidatesCachedResolution()
    {
        var root = new Panel();
        var probe = new Probe();
        root.Add(probe);
        Assert.Equal(SurfaceLevel.Base, probe.HostSurface); // populate the cache

        root.HostSurfaceOverride = SurfaceLevel.Overlay;

        Assert.Equal(SurfaceLevel.Overlay, probe.HostSurface);
    }
}
