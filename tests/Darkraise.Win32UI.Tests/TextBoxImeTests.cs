using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The native half (ImmSetCompositionWindow on a live EDIT) needs a window and an IME, so it is left to a manual check; these
// pin the coordinate mapping and the caret a focused paint records for it.
[Collection("ThemeManager")]
public sealed class TextBoxImeTests
{
    public TextBoxImeTests() => ThemeManager.Initialize();

    [Fact]
    public void The_anchor_maps_the_painted_caret_to_physical_EDIT_client_pixels()
    {
        var (position, area) = TextBox.ImeAnchor(new RectangleF(10.5f, 4f, 1.5f, 18f), 100f, 50f, 1f, 1f, 1.5f, 10000, 10010);

        Assert.Equal((10166, 10091), (position.X, position.Y));
        Assert.Equal((10166, 10091, 10168, 10118), (area.Left, area.Top, area.Right, area.Bottom));
    }

    [Fact]
    public void The_anchor_applies_a_scaled_containers_render_scale()
    {
        var (position, area) = TextBox.ImeAnchor(new RectangleF(10.5f, 4f, 1.5f, 18f), 100f, 50f, 2f, 0.5f, 1f, 0, 0);

        Assert.Equal((121, 52), (position.X, position.Y));
        Assert.Equal((121, 52, 124, 61), (area.Left, area.Top, area.Right, area.Bottom));
    }

    [Fact]
    public void A_focused_paint_records_the_caret_it_painted()
    {
        var box = new TextBox { Text = "abc", SelectionOverrideForTest = (3, 3) };
        box.OnGotFocus();
        var fontSize = ThemeManager.Current.FontSizeMd;

        box.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 200, 32));

        var caret = Assert.IsType<RectangleF>(box.ImeCaretForTest);
        Assert.Equal(TextBox.InnerTextPadding + 3 * fontSize * 0.6f, caret.X, 0.01);
        Assert.Equal((32 - fontSize) / 2f, caret.Y, 0.01);
        Assert.Equal(1.5f, caret.Width, 0.01);
        Assert.Equal(fontSize, caret.Height, 0.01);
    }

    [Fact]
    public void A_selection_still_records_the_caret_at_its_moving_end()
    {
        var box = new TextBox { Text = "abcdef", SelectionOverrideForTest = (1, 4) };
        box.OnGotFocus();
        var fontSize = ThemeManager.Current.FontSizeMd;

        box.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 200, 32));

        Assert.Equal(TextBox.InnerTextPadding + 4 * fontSize * 0.6f, box.ImeCaretForTest!.Value.X, 0.01);
    }

    [Fact]
    public void A_backward_selection_records_the_caret_at_its_moving_end()
    {
        var box = new TextBox { Text = "abcdef", SelectionOverrideForTest = (4, 1) };
        box.OnGotFocus();
        var fontSize = ThemeManager.Current.FontSizeMd;

        box.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 200, 32));

        Assert.Equal(TextBox.InnerTextPadding + 1 * fontSize * 0.6f, box.ImeCaretForTest!.Value.X, 0.01);
    }

    [Fact]
    public void An_unfocused_paint_records_no_caret()
    {
        var box = new TextBox { Text = "abc", SelectionOverrideForTest = (3, 3) };

        box.OnPaintContent(new RecordingDrawingContext(), new Rectangle(0, 0, 200, 32));

        Assert.Null(box.ImeCaretForTest);
    }
}
