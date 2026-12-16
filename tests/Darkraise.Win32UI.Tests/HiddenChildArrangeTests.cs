namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A no-layout host (a <see cref="Panel"/>, a bare <see cref="ContainerControl"/>, a <see cref="Window"/>) arranges only
/// its visible children. A hidden child keeps its last bounds until shown; its <see cref="Control.Visible"/> setter
/// requests the host layout that arranges it at the fill bounds of that moment.
/// </summary>
[Collection("ThemeManager")]
public sealed class HiddenChildArrangeTests : IDisposable
{
    public HiddenChildArrangeTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public int Measures;
        public int Arranges;

        public override Size MeasureOverride(Size available)
        {
            Measures++;
            return new Size(10, 10);
        }

        public override void ArrangeOverride(Rectangle bounds)
        {
            Arranges++;
            base.ArrangeOverride(bounds);
        }

        protected override string GetWindowClassName() => "HiddenChildArrangeProbe";
    }

    private sealed class BareHost : ContainerControl { }

    /// <summary>
    /// A window with no HWND: its layout pass runs at the client size a shown window's <c>GetClientRect</c> would
    /// report, through the host-test seam that arranges the title bar and body exactly as a shown window's resize does.
    /// </summary>
    private sealed class TestWindow : Window
    {
        public int ClientWidth = 800;
        public int ClientHeight = 600;

        public override void PerformLayout() => ArrangeForHostTest(ClientWidth, ClientHeight);

        public void Resize(int width, int height)
        {
            ClientWidth = width;
            ClientHeight = height;
            PerformLayout();
        }
    }

    private sealed record Rig(TestWindow Window, ContainerControl Host, Probe Shown, Probe Hidden);

    /// <summary>A window holding the host (or being it), the host holding one visible and one hidden probe, laid
    /// out once at 800 by 600 with the probes' counters then cleared.</summary>
    private static Rig Build(string kind)
    {
        var window = new TestWindow();
        ContainerControl host = kind switch
        {
            "panel" => new Panel(),
            "container" => new BareHost(),
            _ => window,
        };
        if (host != window)
            window.Add(host);

        var shown = new Probe();
        var hidden = new Probe { Visible = false };
        host.Add(shown);
        host.Add(hidden);

        window.PerformLayout();
        shown.Measures = shown.Arranges = hidden.Measures = hidden.Arranges = 0;
        return new Rig(window, host, shown, hidden);
    }

    private static (int X, int Y, int W, int H) Rect(Control c) => (c.X, c.Y, c.Width, c.Height);

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_layout_pass_measures_and_arranges_the_visible_child_and_skips_the_hidden_one(string kind)
    {
        var rig = Build(kind);

        rig.Host.Measure(new Size(800, 600));
        rig.Window.PerformLayout();

        Assert.True(rig.Shown.Measures > 0, "the visible child was not measured");
        Assert.True(rig.Shown.Arranges > 0, "the visible child was not arranged");
        Assert.Equal(0, rig.Hidden.Measures);
        Assert.Equal(0, rig.Hidden.Arranges);
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void Showing_a_hidden_child_gives_it_the_fill_bounds_in_the_pass_its_flip_requests(string kind)
    {
        var rig = Build(kind);

        rig.Hidden.Visible = true;

        Assert.True(rig.Hidden.Arranges > 0, "the flip's pass did not arrange the child");
        Assert.Equal((0, 0, 800, 600), Rect(rig.Hidden));
        Assert.Equal(Rect(rig.Shown), Rect(rig.Hidden));
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_child_shown_after_the_host_resized_while_it_was_hidden_gets_the_new_fill_bounds(string kind)
    {
        var rig = Build(kind);
        rig.Hidden.Visible = true;
        rig.Hidden.Visible = false;

        rig.Window.Resize(1000, 700);
        rig.Hidden.Visible = true;

        Assert.Equal((0, 0, 1000, 700), Rect(rig.Hidden));
        Assert.Equal(Rect(rig.Shown), Rect(rig.Hidden));
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("container")]
    [InlineData("window")]
    public void A_child_shown_inside_a_batch_after_a_resize_gets_the_new_fill_bounds_when_the_batch_ends(string kind)
    {
        var rig = Build(kind);
        rig.Hidden.Visible = true;
        rig.Hidden.Visible = false;

        rig.Window.Resize(1000, 700);
        Control.BatchHostLayouts(() =>
        {
            rig.Hidden.Visible = true;
            // The hidden child kept its last bounds through the resize, and the flip's pass waits for the batch.
            Assert.Equal((0, 0, 800, 600), Rect(rig.Hidden));
        });

        Assert.Equal((0, 0, 1000, 700), Rect(rig.Hidden));
    }

    [Fact]
    public void A_hidden_drawer_opened_after_a_window_resize_covers_the_new_size()
    {
        var window = new TestWindow();
        window.Add(new Panel());
        var drawer = new Drawer();
        window.Add(drawer);
        window.PerformLayout();
        var before = Rect(drawer);

        window.Resize(1000, 700);
        Assert.Equal(before, Rect(drawer));

        drawer.IsOpen = true;

        Assert.Equal((0, 0, 1000, 700), Rect(drawer));
    }

    [Fact]
    public void A_hidden_modal_dialog_opened_after_a_window_resize_covers_the_new_size()
    {
        var window = new TestWindow();
        window.Add(new Panel());
        var dialog = new ModalDialog();
        window.Add(dialog);
        window.PerformLayout();
        var before = Rect(dialog);

        window.Resize(1000, 700);
        Assert.Equal(before, Rect(dialog));

        dialog.IsOpen = true;

        Assert.Equal((0, 0, 1000, 700), Rect(dialog));
    }
}
