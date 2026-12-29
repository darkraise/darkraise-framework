namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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

    // Arial's digits are 0.556 em wide, so these start at 264.4 and are 8.9 wide each.
    [Fact]
    public void APressBeforeTheFirstPaint_FindsTheTextWhereItsHostAlignsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DirectWrite measures the text.");
        var box = new TextBox
        {
            Flat = true,
            Text = "1250",
            HostText = new HostTextStyle("Arial", 16, 400 << 16, new Color(0, 0, 0), 20, Align: 1),
        };
        box.ArrangeOverride(new Rectangle(0, 0, 300, 30));

        Assert.Equal(0, box.CharIndexFromPointForTest(150, 15));
        Assert.Equal(2, box.CharIndexFromPointForTest(282, 15));
        Assert.Equal(4, box.CharIndexFromPointForTest(299, 15));
    }

    // With ten pixels after each character the digits, 8.9 wide, start at 224.4, and capital As, 10.7 wide, at 217.3.
    [Theory]
    [InlineData("1250", false, 229, 0)]
    [InlineData("1250", false, 240, 1)]
    [InlineData("1250", false, 285, 3)]
    [InlineData("1250", false, 295, 4)]
    [InlineData("aaaa", true, 230, 1)]
    public void APressInSpacedText_FindsTheCharacterAsItsHostShowsIt(string text, bool upper, int x, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DirectWrite measures the text.");
        var look = new HostTextStyle("Arial", 16, 400 << 16, new Color(0, 0, 0), 20, Align: 1, LetterSpacing: 10);
        var box = new TextBox
        {
            Flat = true,
            Text = text,
            HostText = upper ? look with { Case = HostTextCase.Upper } : look,
        };
        box.ArrangeOverride(new Rectangle(0, 0, 300, 30));

        Assert.Equal(expected, box.CharIndexFromPointForTest(x, 15));
    }

    // Drawn one by one, letters that run to the left would stand in the wrong order.
    [Theory]
    [InlineData("ab 12", 4f)]
    [InlineData("ab \u05D0\u05D1", 0f)]
    [InlineData("\u0627\u0628", 0f)]
    public void OnlyTextWithoutRightToLeftLetters_IsSpaced(string text, float spacing)
    {
        var look = new HostTextStyle("Arial", 16, 400 << 16, new Color(0, 0, 0), 20, LetterSpacing: 4);
        Assert.Equal(spacing, look.SpacingOf(text));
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
