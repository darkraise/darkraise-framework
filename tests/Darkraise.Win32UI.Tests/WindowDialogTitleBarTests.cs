namespace Darkraise.Win32UI.Tests;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class WindowDialogTitleBarTests
{
    private const int Width = 480;
    private const int Height = 300;

    public WindowDialogTitleBarTests() => ThemeManager.Initialize();

    // The Quick Launch shape: no header, no footer and a field against the top edge.
    private static (WindowDialog Dialog, TextBox Field) Palette(bool showTitleBar)
    {
        var field = new TextBox { Height = 32 };
        var content = new Panel { Height = 400, Layout = new StackLayout(Orientation.Vertical) };
        content.Add(field);
        var dialog = new WindowDialog
        {
            Title = "Quick Launch",
            HeaderStyle = DialogHeaderStyle.None,
            Buttons = null,
            ContentPadding = new Padding(0),
            Content = content,
            WorkAreaForTest = new Size(2560, 1400),
            ShowTitleBar = showTitleBar,
        };
        return (dialog, field);
    }

    private static int HitAt(Window window, int x, int y) =>
        (int)window.HandleMessageForTest(NativeConstants.WM_NCHITTEST, IntPtr.Zero, (IntPtr)((y << 16) | x));

    private static int AbsoluteY(Control control)
    {
        int y = 0;
        for (Control? c = control; c is not null and not Window; c = c.Parent)
            y += c.Y;
        return y;
    }

    [Fact]
    public void Shown_by_default_with_the_strip_above_the_body()
    {
        var dialog = new WindowDialog { Title = "Fetch", Message = "Done" };
        dialog.ArrangeForHostTest(Width, Height);

        Assert.True(dialog.ShowTitleBar);
        Assert.True(dialog.BarForTest.Visible);
        Assert.Equal(dialog.Chrome.TitleBarHeight, dialog.BarForTest.Height);
        Assert.Equal(dialog.Chrome.TitleBarHeight, dialog.ContentRoot.Y);
    }

    [Theory]
    [InlineData(36)]
    [InlineData(32)]
    public void Hidden_the_dialog_measures_shorter_by_exactly_the_bar(int barHeight)
    {
        var (with, _) = Palette(showTitleBar: true);
        var (without, _) = Palette(showTitleBar: false);
        with.Chrome.TitleBarHeight = barHeight;
        without.Chrome.TitleBarHeight = barHeight;

        var tall = with.MeasureDialog();
        var small = without.MeasureDialog();

        Assert.Equal(barHeight, tall.Height - small.Height);
        Assert.Equal(tall.Width, small.Width);
    }

    [Fact]
    public void Hidden_the_body_fills_the_client_area_from_the_top()
    {
        var (dialog, field) = Palette(showTitleBar: false);

        dialog.ArrangeForHostTest(Width, Height);

        Assert.Equal((0, 0), (dialog.ContentRoot.X, dialog.ContentRoot.Y));
        Assert.Equal((Width, Height), (dialog.ContentRoot.Width, dialog.ContentRoot.Height));
        Assert.Equal(0, AbsoluteY(field));
    }

    // Physical pixels: at 144 dpi the 36 px strip is 54 pixels tall.
    [Theory]
    [InlineData(96, 5)]
    [InlineData(96, 35)]
    [InlineData(144, 5)]
    [InlineData(144, 53)]
    public void The_strip_is_a_caption_only_while_it_is_shown(int dpi, int y)
    {
        var (with, _) = Palette(showTitleBar: true);
        var (without, _) = Palette(showTitleBar: false);
        foreach (var dialog in new[] { with, without })
        {
            dialog.AdoptMonitorDpi((uint)dpi);
            dialog.ArrangeForHostTest(Width, Height);
        }
        int close = Width * dpi / 96 - 5;

        Assert.Equal(NativeConstants.HTCAPTION, HitAt(with, 5, y));
        Assert.Equal(NativeConstants.HTCLOSE, HitAt(with, close, y));
        Assert.Equal(NativeConstants.HTCLIENT, HitAt(without, 5, y));
        Assert.Equal(NativeConstants.HTCLIENT, HitAt(without, close, y));
    }

    [Fact]
    public void Hidden_a_field_at_the_top_gets_the_pointer()
    {
        var (dialog, field) = Palette(showTitleBar: false);
        dialog.ArrangeForHostTest(Width, Height);

        Assert.Same(field, HitTestEngine.HitTest(dialog, 5, 0));
        Assert.Same(field, HitTestEngine.HitTest(dialog, Width - 5, 10));
    }

    [Fact]
    public void Hidden_nothing_of_the_bar_is_painted()
    {
        Assert.True(BarMarks(true) > 0, "the close glyph strokes when the bar is shown");
        Assert.Equal(0, BarMarks(false));

        // The dialog's content is a bare panel, so the only strokes and caption-coloured fills are the bar's.
        static int BarMarks(bool shown)
        {
            var dialog = new WindowDialog
            {
                Content = new Panel(),
                Buttons = null,
                ShowTitleBar = shown,
            };
            dialog.ArrangeForHostTest(Width, Height);
            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.Render(dialog, ctx, Width, Height);
            var caption = dialog.Chrome.ResolveCaptionBackground(ThemeManager.Current, true);
            return ctx.Rects.Count(r =>
                r.Op is "StrokePath" or "DrawLine" || r.Op.StartsWith("Fill", StringComparison.Ordinal) && r.Color == caption
            );
        }
    }

    [Fact]
    public void Hidden_the_title_stays_and_escape_still_closes()
    {
        var (dialog, _) = Palette(showTitleBar: false);

        Assert.Equal("Quick Launch", dialog.Title);
        Assert.True(dialog.OnKeyDown(VirtualKeys.Escape));
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void Hidden_the_frame_stays_the_custom_one()
    {
        var (dialog, _) = Palette(showTitleBar: false);

        // Without a TitleBar the window falls back to the native caption, so it is hidden, never removed.
        Assert.Same(dialog.BarForTest, dialog.TitleBar);
    }

    [Fact]
    public void Changed_later_the_body_is_laid_out_again_and_the_size_follows_on_request()
    {
        var (dialog, _) = Palette(showTitleBar: true);
        dialog.ResizeToContent();
        int tall = dialog.Height;
        dialog.ArrangeForHostTest(Width, Height);
        int layouts = dialog.InvalidateVisualCountForTest;

        dialog.ShowTitleBar = false;

        Assert.True(dialog.InvalidateVisualCountForTest > layouts, "hiding the bar must ask for a layout");
        Assert.Equal(tall, dialog.Height);
        dialog.ResizeToContent();
        Assert.Equal(tall - dialog.Chrome.TitleBarHeight, dialog.Height);
        dialog.ArrangeForHostTest(Width, Height);
        Assert.Equal(0, dialog.ContentRoot.Y);

        dialog.ShowTitleBar = true;
        dialog.ArrangeForHostTest(Width, Height);
        Assert.Equal(dialog.Chrome.TitleBarHeight, dialog.ContentRoot.Y);
        Assert.Equal(NativeConstants.HTCAPTION, HitAt(dialog, 5, 5));
    }
}
