namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A 600 x 500 card centred in a 1000 x 900 host lands at (200, 200), so its header hairline is row 256,
/// its footer hairline row 640 and its border the columns 200 and 799. Nothing here shows a window:
/// OwnerWindow is assigned directly, the pattern ModalDialogZeroHeightBodyTests uses.
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogBodyInsetTests
{
    public ModalDialogBodyInsetTests() => ThemeManager.Initialize();

    private static Panel ArrangedBody(Padding? inset, bool footer = true)
    {
        var dialog = new ModalDialog
        {
            Title = "Settings",
            CardWidth = 600,
            CardHeight = 500,
            BodyInset = inset,
        };
        dialog.OwnerWindow = new Window { Width = 1000, Height = 900 };
        dialog.IsVisualNode = true;
        var body = new Panel();
        dialog.Content = body;
        if (footer)
            dialog.Footer = new Panel();
        dialog.ArrangeOverride(new Rectangle(0, 0, 1000, 900));
        return body;
    }

    [Fact]
    public void BodyInset_DefaultsToNull() => Assert.Null(new ModalDialog().BodyInset);

    [Fact]
    public void NoInset_KeepsTheStandardBody()
    {
        var body = ArrangedBody(null);

        // Pad 20 on the left, 6 on the right, 16 above and below.
        Assert.Equal((220, 272, 574, 352), (body.X, body.Y, body.Width, body.Height));
    }

    [Fact]
    public void ZeroInset_FillsBetweenTheBorderAndTheHairlines()
    {
        var body = ArrangedBody(Padding.Zero);

        Assert.Equal((201, 257, 598, 383), (body.X, body.Y, body.Width, body.Height));
    }

    [Fact]
    public void Inset_IsAddedOnEachSide()
    {
        var body = ArrangedBody(new Padding(10, 20, 30, 40));

        Assert.Equal((211, 277, 558, 323), (body.X, body.Y, body.Width, body.Height));
    }

    [Fact]
    public void ZeroInset_WithoutFooter_StopsAboveTheBottomBorder()
    {
        var body = ArrangedBody(Padding.Zero, footer: false);

        Assert.Equal(699, body.Y + body.Height);
    }

    // No CardHeight below, so the card sizes to its content: these two pin the measure pass.
    private static Panel AutoHeightBody(Padding? inset)
    {
        var dialog = new ModalDialog
        {
            Title = "Settings",
            CardWidth = 600,
            BodyInset = inset,
        };
        dialog.OwnerWindow = new Window { Width = 1000, Height = 900 };
        dialog.IsVisualNode = true;
        var body = new Panel { Height = 100 };
        dialog.Content = body;
        dialog.Footer = new Panel();
        dialog.ArrangeOverride(new Rectangle(0, 0, 1000, 900));
        return body;
    }

    [Fact]
    public void ZeroInset_AutoHeightCardFitsTheBodyExactly()
    {
        // 56 header + 1 hairline + 100 body + 60 footer = 217, centred at y 341; body top 341 + 57.
        var body = AutoHeightBody(Padding.Zero);

        Assert.Equal((398, 100), (body.Y, body.Height));
    }

    [Fact]
    public void NoInset_AutoHeightCardKeepsTheStandardChrome()
    {
        // 56 + 16 + 100 + 16 + 60 = 248, centred at y 326; body top 326 + 72.
        var body = AutoHeightBody(null);

        Assert.Equal((398, 100), (body.Y, body.Height));
    }
}
