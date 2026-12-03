namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>A box-model control whose fill and shadow are plain properties, each invalidating its box style.</summary>
internal sealed class StyleProbe : Control
{
    private Color _fill = Color.White;
    private BoxShadow? _shadow;

    public StyleProbe(BoxShadow? shadow = null)
    {
        UsesBoxModel = true;
        _shadow = shadow;
    }

    public Color Fill
    {
        get => _fill;
        set
        {
            _fill = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    public BoxShadow? Shadow
    {
        get => _shadow;
        set
        {
            _shadow = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = _fill, Shadows = _shadow is { } shadow ? new[] { shadow } : ReadOnlyMemory<BoxShadow>.Empty };
}

public class PartialInvalidationTests
{
    private static readonly BoxShadow DropShadow = new(0, 12, 24, 8, Color.Black);

    internal static (Window Window, StyleProbe Probe) ProbeInPanel(BoxShadow? shadow = null)
    {
        var window = WindowTreeFixture.Create();
        var panel = new Panel();
        window.Add(panel);
        var probe = new StyleProbe(shadow);
        panel.Add(probe);
        (panel.X, panel.Y, panel.Width, panel.Height) = (10, 10, 400, 300);
        (probe.X, probe.Y, probe.Width, probe.Height) = (100, 50, 80, 20);
        window.TakePendingInvalidation();
        return (window, probe);
    }

    [Fact]
    public void A1_invalidate_dirties_the_box_plus_overscan_in_window_coordinates()
    {
        var (window, probe) = ProbeInPanel();

        probe.Invalidate();

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
        Assert.Equal(new Control.InvalidationForHostTest(78, 28, 144, 84, false), probe.LastInvalidationForHostTest);
    }

    [Fact]
    public void The_first_style_change_before_any_build_invalidates_and_applies()
    {
        var (window, probe) = ProbeInPanel();

        probe.Fill = new Color(255, 0, 0);

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.Equal(new Color(255, 0, 0), probe.CurrentBoxStyle.Background);
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("enabled")]
    public void A1_box_style_and_enabled_changes_take_the_partial_path(string change)
    {
        var (window, probe) = ProbeInPanel();

        if (change == "fill")
            probe.Fill = new Color(255, 0, 0);
        else
            probe.Enabled = false;

        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }

    [Fact]
    public void A1_the_dirty_rectangle_keeps_the_last_dirtied_extent()
    {
        var (window, probe) = ProbeInPanel();
        probe.Shadow = DropShadow;
        window.TakePendingInvalidation();

        probe.Shadow = null;

        Assert.Equal(new Rectangle(78, 28, 144, 96), window.PendingDirtyForTest);
        window.TakePendingInvalidation();
        probe.Invalidate();
        Assert.Equal(new Rectangle(78, 28, 144, 84), window.PendingDirtyForTest);
    }

    [Fact]
    public void A1_the_dirty_rectangle_keeps_the_last_painted_extent()
    {
        var (window, probe) = ProbeInPanel(DropShadow);
        VisualTreeRenderer.Render(window, new RecordingDrawingContext(), 800, 600);
        window.TakePendingInvalidation();

        probe.Shadow = null;

        Assert.Equal(new Rectangle(78, 28, 144, 96), window.PendingDirtyForTest);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    public void A1_clipping_ancestors_cut_the_rectangle(string row)
    {
        var window = WindowTreeFixture.Create();
        var viewer = new ScrollViewer
        {
            X = 0,
            Y = 0,
            Width = 200,
            Height = 100,
        };
        window.Add(viewer);
        var rows = new List<StyleProbe>();
        for (int i = 0; i < 12; i++)
        {
            var r = new StyleProbe { Width = 200, Height = 40 };
            rows.Add(r);
            viewer.Add(r);
        }
        var hidden = new Panel
        {
            X = 300,
            Y = 300,
            Width = 100,
            Height = 100,
            Visible = false,
        };
        window.Add(hidden);
        var rowC = new StyleProbe { Width = 50, Height = 50 };
        hidden.Add(rowC);
        viewer.PerformLayout();
        viewer.ScrollTo(280);
        Assert.Equal(-280, rows[0].Y);
        Assert.Equal(80, rows[9].Y);
        window.TakePendingInvalidation();

        var target = row switch
        {
            "A" => rows[0],
            "B" => rows[9],
            _ => rowC,
        };
        target.Invalidate();

        Assert.Equal(row == "B" ? new Rectangle(0, 48, 200, 52) : null, window.PendingDirtyForTest);
        Assert.False(window.PendingWholeWindowForTest);
    }
}

[Collection(PartialRepaintSwitchesCollection.Name)]
public class PartialInvalidationSwitchTests
{
    [Fact]
    public void A1_the_switch_off_makes_every_invalidation_whole_window()
    {
        var (window, probe) = PartialInvalidationTests.ProbeInPanel();
        bool previous = PartialRepaint.Enabled;
        PartialRepaint.Enabled = false;
        try
        {
            probe.Invalidate();

            Assert.True(window.PendingWholeWindowForTest);
            Assert.Null(window.PendingDirtyForTest);
            Assert.True(probe.LastInvalidationForHostTest?.WholeWindow);
        }
        finally
        {
            PartialRepaint.Enabled = previous;
        }
    }
}
