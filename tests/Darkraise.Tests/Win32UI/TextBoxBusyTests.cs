namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// TI-12 Busy slice (Task 8.3 Wave 1c): text-input.md TextBox Busy row — "a 16px Spinner occupies
/// the suffix slot; typing stays enabled, the clear button hides."
/// </summary>
[Collection("ThemeManager")]
public class TextBoxBusyTests
{
    public TextBoxBusyTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(TextBox tb)
    {
        var ctx = new RecordingDrawingContext();
        tb.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));
        return ctx;
    }

    private static int SpinnerStrokes(RecordingDrawingContext ctx) =>
        ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2.5f);

    [Fact]
    public void IsBusy_PaintsSpinnerInTheSuffixSlot()
    {
        var tb = new TextBox { Text = "abc" };

        Assert.Equal(0, SpinnerStrokes(Paint(tb)));

        tb.IsBusy = true;
        Assert.Equal(2, SpinnerStrokes(Paint(tb))); // SpinnerArc track + arc
    }

    [Fact]
    public void IsBusy_HidesTheClearButton()
    {
        var tb = new TextBox { Text = "abc", ShowClearButton = true };
        Assert.True(tb.ClearButtonVisible);

        tb.IsBusy = true;

        Assert.False(tb.ClearButtonVisible);
        // Only the spinner's two strokes paint in the suffix — the X glyph is gone.
        Assert.Equal(2, Paint(tb).Rects.Count(r => r.Op == "StrokePath"));
    }

    [Fact]
    public void IsBusy_TypingStaysEnabled()
    {
        var tb = new TextBox { IsBusy = true };

        tb.SimulateTypedTextForTest("q"); // async validation must not lock the field

        Assert.Equal("q", tb.Text);
    }

    [Fact]
    public void ClearingBusy_RestoresTheClearButton()
    {
        var tb = new TextBox
        {
            Text = "abc",
            ShowClearButton = true,
            IsBusy = true,
        };

        tb.IsBusy = false;

        Assert.True(tb.ClearButtonVisible);
        Assert.Equal(0, SpinnerStrokes(Paint(tb)));
    }
}
