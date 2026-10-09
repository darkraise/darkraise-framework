namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The single subscriber to a zoom change, and the order it works in: popups die first — they
/// captured the old scale at open — then the persistent surfaces re-scale, then each window applies
/// or defers.
/// </summary>
[Collection("UiZoom")] // shares the static live-window registry with WindowZoomApplyTests
public class UiZoomCoordinatorTests
{
    // A WindowDialog reads theme tokens in its constructor, so this suite cannot rely on whichever
    // other suite happened to run first having initialized them.
    public UiZoomCoordinatorTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class OrderedPopup(List<string> order) : IScaleVolatilePopup
    {
        public void DismissForScaleChange() => order.Add("popup");
    }

    private sealed class OrderedSurface(List<string> order) : IScaleVolatileSurface
    {
        public void RefreshScale() => order.Add("surface");
    }

    [Fact]
    public void Apply_RunsPopupsThenSurfacesThenWindows()
    {
        var order = new List<string>();
        var window = new Window();
        window.SetScalesForTest(1f, 1f);

        UiZoomCoordinator.Apply(
            1.44f,
            new[] { window },
            new IScaleVolatilePopup[] { new OrderedPopup(order) },
            new IScaleVolatileSurface[] { new OrderedSurface(order) }
        );

        Assert.Equal(new[] { "popup", "surface" }, order);
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void Apply_ReachesEveryWindowIncludingADialog()
    {
        var window = new Window();
        var dialog = new WindowDialog();
        window.SetScalesForTest(1f, 1f);
        dialog.SetScalesForTest(1f, 1f);

        UiZoomCoordinator.Apply(1.2f, new Window[] { window, dialog }, [], []);

        Assert.Equal(1.2f, window.AppliedZoom);
        Assert.Equal(1.2f, dialog.AppliedZoom);
    }

    [Fact]
    public void Apply_IteratesASnapshotOfTheLiveRegistry()
    {
        var window = new Window();
        window.SetScalesForTest(1f, 1f);
        window.RegisterLive();
        try
        {
            UiZoomCoordinator.Apply(1.2f, Window.LiveWindows, [], []);

            Assert.Equal(1.2f, window.AppliedZoom);
        }
        finally
        {
            window.UnregisterLive();
        }
    }
}
