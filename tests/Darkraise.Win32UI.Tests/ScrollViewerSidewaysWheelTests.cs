namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="ScrollViewer.WheelScrollsSideways"/>: a one-line strip scrolls along its line with the plain wheel; a
/// viewer without it lets that wheel go on to the page around it.
/// </summary>
[Collection("ThemeManager")]
public sealed class ScrollViewerSidewaysWheelTests : IDisposable
{
    private readonly SmoothScrollerClock _clock = new();

    public ScrollViewerSidewaysWheelTests() => ThemeManager.Initialize();

    public void Dispose() => _clock.Dispose();

    private static ScrollViewer Viewer(bool sideways, int contentWidth = 600, bool vertical = false)
    {
        var viewer = new ScrollViewer
        {
            HorizontalScrollEnabled = true,
            VerticalScrollEnabled = vertical,
            WheelScrollsSideways = sideways,
        };
        viewer.Add(new Panel { Width = contentWidth, Height = vertical ? 400 : 20 });
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 40));
        return viewer;
    }

    private bool Wheel(ScrollViewer viewer, int notches)
    {
        bool taken = ((IScrollable)viewer).HandleScroll(notches * NativeConstants.WHEEL_DELTA, horizontal: false);
        _clock.Advance(1_000);
        return taken;
    }

    [Fact]
    public void ThePlainWheel_ScrollsSideways_OnlyWhenAsked()
    {
        var sideways = Viewer(sideways: true);
        var plain = Viewer(sideways: false);

        Assert.True(Wheel(sideways, -1));
        Assert.False(Wheel(plain, -1));

        Assert.Equal((48, 0), (sideways.ScrollX, plain.ScrollX));
    }

    [Fact]
    public void AtEitherEnd_OrWithContentThatFits_TheWheelGoesOnToTheParent()
    {
        var viewer = Viewer(sideways: true);
        var fits = Viewer(sideways: true, contentWidth: 100);

        Assert.False(Wheel(viewer, 1));
        Assert.False(Wheel(fits, -1));
    }

    [Fact]
    public void AViewerThatAlsoScrollsVertically_KeepsTheWheelVertical()
    {
        var viewer = Viewer(sideways: true, vertical: true);

        Wheel(viewer, -1);

        Assert.Equal((0, 48), (viewer.ScrollX, viewer.ScrollY));
    }
}
