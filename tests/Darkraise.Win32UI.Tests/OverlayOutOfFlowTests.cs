namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class OverlayOutOfFlowTests
{
    public OverlayOutOfFlowTests() => ThemeManager.Initialize();

    private sealed class Host : ContainerControl { }

    private static (int X, int Y, int W, int H) Rect(Control c) => (c.X, c.Y, c.Width, c.Height);

    private static (Host Host, Panel[] Docked) DockedHost()
    {
        var dock = new DockLayout();
        var host = new Host { IsVisualNode = true, Layout = dock };
        var top = new Panel { Height = 30 };
        var left = new Panel { Width = 50 };
        var right = new Panel { Width = 60 };
        var fill = new Panel();
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(left, DockPosition.Left);
        dock.SetDockPosition(right, DockPosition.Right);
        dock.SetDockPosition(fill, DockPosition.Fill);
        foreach (var child in new[] { top, left, right, fill })
            host.Add(child);
        return (host, [top, left, right, fill]);
    }

    private static Control OpenOverlay(string kind)
    {
        switch (kind)
        {
            case "dialog":
                return new ModalDialog { IsOpen = true };
            case "drawer":
                return new Drawer { IsOpen = true };
            default:
                return (Toast)Activator.CreateInstance(typeof(Toast), nonPublic: true)!;
        }
    }

    [Theory]
    [InlineData("dialog")]
    [InlineData("drawer")]
    [InlineData("toast")]
    public void AnOverlayInADockedHost_FillsTheHost_AndLeavesItsSiblingsAlone(string kind)
    {
        var (host, docked) = DockedHost();
        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var before = docked.Select(Rect).ToArray();

        var overlay = OpenOverlay(kind);
        host.Add(overlay);
        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Equal((0, 0, 800, 600), Rect(overlay));
        Assert.Equal(before, docked.Select(Rect).ToArray());

        host.ArrangeOverride(new Rectangle(0, 0, 1000, 700));
        Assert.Equal((0, 0, 1000, 700), Rect(overlay));
    }

    [Fact]
    public void AnOverlayInAStackHost_FillsTheHost()
    {
        var host = new Host { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 4) };
        var row = new Panel { Height = 40 };
        host.Add(row);
        var dialog = new ModalDialog { IsOpen = true };
        host.Add(dialog);

        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Equal((0, 0, 800, 600), Rect(dialog));
        Assert.Equal(0, row.Y);
    }

    [Fact]
    public void AnOverlayInAPanelWithALayout_FillsInsideTheBorder_IgnoringPadding()
    {
        var panel = new Panel
        {
            IsVisualNode = true,
            Layout = new StackLayout(Orientation.Vertical, 0),
            Padding = new Padding(10),
            BorderThickness = new BorderThickness(2),
        };
        panel.Add(new Panel { Height = 40 });
        var dialog = new ModalDialog { IsOpen = true };
        panel.Add(dialog);

        panel.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Equal((2, 2, 796, 596), Rect(dialog));
    }

    [Fact]
    public void AVisibleOverlay_DoesNotChangeTheMeasuredSize()
    {
        var (host, _) = DockedHost();
        var without = host.MeasureOverride(new Size(800, 600));

        host.Add(
            new ModalDialog
            {
                Content = new Panel { Width = 200, Height = 100 },
                IsOpen = true,
            }
        );

        Assert.Equal(without, host.MeasureOverride(new Size(800, 600)));
    }

    [Fact]
    public void AVisibleOverlay_DoesNotChangeAPanelsMeasuredSize()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 0) };
        panel.Add(new Panel { Height = 40 });
        var without = panel.MeasureOverride(new Size(800, 600));

        panel.Add(
            new ModalDialog
            {
                Content = new Panel { Width = 200, Height = 100 },
                IsOpen = true,
            }
        );

        Assert.Equal(without, panel.MeasureOverride(new Size(800, 600)));
    }

    [Fact]
    public void AHiddenOverlay_IsNotArranged()
    {
        var (host, _) = DockedHost();
        var dialog = new ModalDialog();
        host.Add(dialog);

        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Equal(0, dialog.Width);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APressOverAChromeSibling_LandsOnADialogThatRefusesToClose(bool busy)
    {
        var (host, _) = DockedHost();
        var dialog = new ModalDialog { Dismissible = busy };
        host.Add(dialog);
        dialog.IsOpen = true;
        dialog.IsBusy = busy;
        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        Assert.Same(dialog, HitTestEngine.HitTest(host, 400, 10));
        dialog.OnMouseDownForTest(400, 10);

        Assert.True(dialog.IsOpen);
    }
}
