namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DialogTitleIconSizeTests
{
    public DialogTitleIconSizeTests() => ThemeManager.Initialize();

    private static (float TitleX, float PaintedSize) PaintHeader(int? iconSize)
    {
        float painted = -1f;
        var dialog = new ModalDialog
        {
            Title = "Header",
            ShowCloseButton = false,
            TitlePainter = (_, _, _, size, _) => painted = size,
        };
        if (iconSize is { } requested)
            dialog.TitleIconSize = requested;

        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        dialog.SetAnimProgressForTests(1f);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(dialog, ctx, 800, 600);
        var title = Assert.Single(ctx.Texts, t => t.Text == "Header");
        return (title.X, painted);
    }

    [Fact]
    public void TitleIconSize_DefaultsTo18() => Assert.Equal(18, new ModalDialog().TitleIconSize);

    [Fact]
    public void TitleIconSize_WidensTheSlotAndMovesTheTitleByTheDifference()
    {
        var small = PaintHeader(null);
        var large = PaintHeader(32);

        Assert.Equal(18f, small.PaintedSize);
        Assert.Equal(32f, large.PaintedSize);
        Assert.Equal(14f, large.TitleX - small.TitleX, 3);
    }

    [Fact]
    public void TitleIconSize_ClampsToTheHeaderBand()
    {
        var dialog = new ModalDialog { TitleIconSize = 100 };
        Assert.Equal(40, dialog.TitleIconSize);

        dialog.TitleIconSize = 2;
        Assert.Equal(8, dialog.TitleIconSize);
    }

    [Fact]
    public void TitleIconSize_OnAnArrangedDialog_ReflowsTheCard()
    {
        // A title long enough that the header, not the minimum card width, sets the card's width, so a
        // wider icon slot must widen the card and move the footer with it.
        var footer = new Panel { Width = 60, Height = 30 };
        var dialog = new ModalDialog
        {
            Title = "A title long enough to size the card on its own",
            ShowCloseButton = false,
            TitleIcon = IconKind.Sparkles,
            Footer = footer,
        };
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        var bounds = new Rectangle(0, 0, 800, 600);
        dialog.ArrangeOverride(bounds);
        int widthBefore = dialog.CardRectForTests(bounds).Width;
        int footerBefore = footer.X;

        dialog.TitleIconSize = 32;

        Assert.Equal(widthBefore + 14, dialog.CardRectForTests(bounds).Width);
        Assert.True(footer.X < footerBefore, $"footer stayed at {footer.X}");
    }
}
