using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogSizingTests
{
    public WindowDialogSizingTests() => ThemeManager.Initialize();

    private static WindowDialog Dialog(bool resizable, Size? initial = null, Size? minimum = null) =>
        new()
        {
            Title = "Tool",
            Resizable = resizable,
            InitialSize = initial,
            MinimumSize = minimum,
            Content = new Panel { Width = 300, Height = 120 },
            WorkAreaForTest = new Size(2560, 1400),
        };

    private static RECT Area(int width, int height) =>
        new()
        {
            Left = 0,
            Top = 0,
            Right = width,
            Bottom = height,
        };

    [Fact]
    public void WithoutOptions_SizeAndMinimumAreTheMeasuredSize()
    {
        var dialog = Dialog(resizable: true);
        var measured = dialog.MeasureDialog();

        Assert.Equal((measured, measured), dialog.InitialMetricsForTest());
    }

    [Fact]
    public void Resizable_UsesTheInitialAndMinimumSizes()
    {
        var dialog = Dialog(resizable: true, new Size(1020, 720), new Size(640, 400));

        Assert.Equal((new Size(1020, 720), new Size(640, 400)), dialog.InitialMetricsForTest());
    }

    [Fact]
    public void NotResizable_IgnoresTheInitialSize()
    {
        var dialog = Dialog(resizable: false, new Size(1020, 720));

        Assert.Equal(dialog.MeasureDialog(), dialog.InitialMetricsForTest().Size);
    }

    [Fact]
    public void TheInitialSize_IsClampedToTheWorkArea()
    {
        var dialog = Dialog(resizable: true, new Size(4000, 3000));
        dialog.WorkAreaForTest = new Size(1024, 768);

        var (size, _) = dialog.InitialMetricsForTest();

        Assert.True(size.Width <= 1024, $"width {size.Width}");
        Assert.True(size.Height <= 768, $"height {size.Height}");
    }

    [Fact]
    public void Zoom_KeepsTheMinimumSize_ElseTheMeasuredOne()
    {
        Assert.Equal(new Size(640, 400), Dialog(true, minimum: new Size(640, 400)).ZoomMinimum(new Size(900, 700)));
        Assert.Equal(new Size(900, 700), Dialog(true).ZoomMinimum(new Size(900, 700)));
    }

    [Theory]
    [InlineData(100, 100, 100, 100)]
    [InlineData(-500, 50, 0, 50)]
    [InlineData(2400, 1300, 1560, 400)]
    public void ManualPlacement_KeepsTheWindowInsideTheWorkArea(int x, int y, int expectedX, int expectedY)
    {
        var placed = WindowDialog.ManualPlacement((x, y), 1f, Area(2560, 1400), new Size(1000, 1000));

        Assert.Equal((expectedX, expectedY), placed);
    }

    [Fact]
    public void ManualPlacement_KeepsAPositionOnTheMonitorItLandsOn()
    {
        var left = Area(2560, 1400);
        var right = new RECT
        {
            Left = 2560,
            Top = 0,
            Right = 5120,
            Bottom = 1400,
        };
        RECT At(int x, int y) => x >= right.Left ? right : left;

        var onRight = WindowDialog.ManualPlacement((3000, 100), 1f, At, new Size(1000, 1000));
        var pastRight = WindowDialog.ManualPlacement((4800, 100), 1f, At, new Size(1000, 1000));

        Assert.Equal((3000, 100), onRight);
        Assert.Equal((4120, 100), pastRight);
    }

    [Theory]
    [InlineData(0, 0, 1024, 768, 279, 0)]
    [InlineData(1500, 700, 1920, 1032, 1454, 152)]
    [InlineData(-400, 100, 300, 900, 0, 60)]
    [InlineData(400, 100, 1500, 1000, 717, 110)]
    public void CenteredPlacement_CentersOnTheOwnerAndKeepsTheWindowInsideTheWorkArea(
        int left,
        int top,
        int right,
        int bottom,
        int expectedX,
        int expectedY
    )
    {
        var owner = new RECT(left, top, right, bottom);

        var size = new Size(466, 880);
        var centered = WindowDialog.CenteredPlacement((owner.Left, owner.Top, owner.Width, owner.Height), size);
        var placed = WindowDialog.ManualPlacement(centered, 1f, Area(1920, 1032), size);

        Assert.Equal((expectedX, expectedY), placed);
    }

    [Fact]
    public void ManualPlacement_ScalesLogicalToPhysical()
    {
        Assert.Equal((150, 150), WindowDialog.ManualPlacement((100, 100), 1.5f, Area(2560, 1400), new Size(100, 100)));
    }

    [Fact]
    public void ResizeToContent_RemeasuresAndHonoursTheHeightCap()
    {
        var content = new Panel { Width = 300, Height = 120 };
        var dialog = new WindowDialog
        {
            Content = content,
            WorkAreaForTest = new Size(1000, 1000),
            MaxHeightFraction = 0.85,
        };

        dialog.ResizeToContent();
        var small = dialog.Height;
        content.Height = 2000;
        dialog.ResizeToContent();

        Assert.True(dialog.Height > small);
        Assert.True(dialog.Height <= 850, $"height {dialog.Height}");
    }

    [Fact]
    public void ContentThatScrollsItself_IsArrangedToTheCappedBody()
    {
        var strip = new Panel { Height = 40 };
        var scroller = new ScrollViewer { HugContent = true };
        scroller.Add(new Panel { Height = 2000 });
        var dock = new DockLayout();
        dock.SetDockPosition(strip, DockPosition.Top);
        dock.SetDockPosition(scroller, DockPosition.Fill);
        var content = new Panel { Layout = dock };
        content.Add(strip);
        content.Add(scroller);
        var dialog = new WindowDialog
        {
            Content = content,
            WorkAreaForTest = new Size(1000, 1000),
            MaxHeightFraction = 0.9,
            ScrollsContent = false,
        };

        dialog.ResizeToContent();
        dialog.ArrangeForHostTest(dialog.Width, dialog.Height);

        Assert.Equal(900, dialog.Height);
        Assert.True(content.Height < 900, $"content {content.Height}");
        Assert.Equal(40, strip.Height);
        Assert.Equal(content.Height - 40, scroller.Height);
        Assert.True(scroller.MaxScrollY > 0);
    }

    [Fact]
    public void TheDefaults_AreToday()
    {
        var dialog = new WindowDialog();

        Assert.Null(dialog.InitialSize);
        Assert.Null(dialog.MinimumSize);
        Assert.Null(dialog.MaxHeightFraction);
        Assert.True(dialog.ScrollsContent);
        Assert.Equal(DialogStartPosition.CenterOwner, dialog.StartPosition);
    }
}
