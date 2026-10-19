namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Closeout register row 22: the single-line TextBox paints, hit-tests and places its clear button inside its border
/// and Padding in HWND mode too, so a press lands on the character painted under it.
/// </summary>
[Collection("ThemeManager")]
public class TextBoxContentBoxTests
{
    public TextBoxContentBoxTests() => ThemeManager.Initialize();

    // Border 1 on every edge, Padding 40 left and 24 right: the content box runs from x 41 to x 275.
    private static TextBox Padded(string text) =>
        new()
        {
            Width = 300,
            Height = 36,
            Padding = new Padding(40, 0, 24, 0),
            Text = text,
        };

    [Fact]
    public void HwndModePaint_DrawsTheTextInsideTheBorderAndPadding()
    {
        var box = Padded("abcdefghij");
        var ctx = new RecordingDrawingContext();

        box.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, box.Width, box.Height)));

        var text = Assert.Single(ctx.Texts, t => t.Text == "abcdefghij");
        Assert.Equal((float)(1 + 40 + TextBox.InnerTextPadding), text.X);
    }

    [Fact]
    public void APressJustInsideThePaintedTextStart_IsCharacterZero()
    {
        var box = Padded("abcdefghij");

        Assert.Equal(0, box.CharIndexFromPointForTest(1 + 40 + TextBox.InnerTextPadding + 1, 18));
    }

    [Fact]
    public void TheClearButtonHitZone_EndsAtThePaddedContentEdge()
    {
        var box = Padded("abc");
        box.ShowClearButton = true;
        int glyphRight = 300 - 1 - 24 - TextBox.InnerTextPadding;

        box.OnMouseMove(glyphRight - 2, 18); // over the painted glyph
        Assert.Equal(CursorType.Hand, box.Cursor);

        box.OnMouseMove(300 - 5, 18); // in the right Padding, past the content edge
        Assert.Equal(CursorType.IBeam, box.Cursor);
    }
}
