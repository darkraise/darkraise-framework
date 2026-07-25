using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class DialogLayoutTests
{
    public DialogLayoutTests() => ThemeManager.Initialize();

    [Fact]
    public void Dialog_ContentAssignedAfterArrange_LandsInsideTheCard()
    {
        var dialog = new ModalDialog { Title = "", ShowCloseButton = false };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var late = new Panel { Width = 100, Height = 40 };
        dialog.Content = late; // Add() -> PerformLayout() with bounds already set

        // Card: w=280, h=128, centered -> (260, 236); content at (card.X+20, card.Y+56+16).
        Assert.Equal(280, late.X);
        Assert.Equal(308, late.Y);
    }

    [Fact]
    public void Dialog_RemovingContent_KeepsFooterInsideTheCard()
    {
        var dialog = new ModalDialog { Title = "", ShowCloseButton = false };
        var content = new Panel { Width = 100, Height = 40 };
        var footer = new Panel { Width = 80, Height = 30 };
        dialog.Content = content;
        dialog.Footer = footer;
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.Content = null; // Remove() -> PerformLayout()

        // Card width still clamps to MinCardW 280 -> card.X = 260; footer at card.X + Pad.
        Assert.Equal(280, footer.X);
    }

    [Fact]
    public void Drawer_ContentAssignedAfterArrange_LandsInsideTheSheet()
    {
        var drawer = new Drawer { ShowCloseButton = false }; // Side=Right, Extent=360; no header reserve
        drawer.IsVisualNode = true;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var late = new Panel { Width = 100, Height = 40 };
        drawer.Content = late;

        // Sheet = (440, 0, 360, 600); content inset 16; explicit size kept.
        Assert.Equal(456, late.X);
        Assert.Equal(16, late.Y);
        Assert.Equal(100, late.Width);
        Assert.Equal(40, late.Height);
    }

    [Fact]
    public void Dialog_RawAddedChild_StillArrangeFills()
    {
        var dialog = new ModalDialog { Title = "", ShowCloseButton = false };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        var raw = new Panel();
        dialog.Add(raw); // not Content/Footer — base fill contract applies

        Assert.Equal(800, raw.Width);
        Assert.Equal(600, raw.Height);
    }

    [Fact]
    public void AlertDialog_BadgeContent_ArrangesCenteredInBadgeBox()
    {
        var icon = new Icon { Kind = IconKind.User, IconSize = 20f };
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            BadgeContent = icon,
        };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600)); // cascades to the body's PerformLayout

        // 20px content centred in the fixed 40px badge box (body-local coords).
        Assert.Equal(10, icon.X);
        Assert.Equal(10, icon.Y);
        Assert.Equal(20, icon.Width);
        Assert.Equal(20, icon.Height);
    }

    [Fact]
    public void AlertDialog_ContentAlignmentCenter_BadgeContentArrangesAtCenteredX()
    {
        var icon = new Icon { Kind = IconKind.User, IconSize = 20f };
        var dialog = new AlertDialog
        {
            Message = "m",
            ConfirmText = "Delete",
            ContentAlignment = AlertDialog.AlertContentAlignment.Center,
            BadgeContent = icon,
        };
        dialog.IsVisualNode = true;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600)); // cascades to the body's PerformLayout

        // Body content width = CardWidth(360) - ModalDialog's Pad(20) - BodyPadR(6) = 334;
        // BadgeX(334) centres the 40px box: (334 - 40) / 2 = 147. Content then centres inside THAT box,
        // same as the Left-mode test above: (40 - 20) / 2 = 10 -> 147 + 10 = 157.
        Assert.Equal(157, icon.X);
        Assert.Equal(10, icon.Y);
        Assert.Equal(20, icon.Width);
        Assert.Equal(20, icon.Height);
    }
}
