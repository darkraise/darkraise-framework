using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogFooterStatusTests
{
    public WindowDialogFooterStatusTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static void LayOut(WindowDialog dialog)
    {
        dialog.IsVisualNode = true;
        dialog.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog.ContentRoot);
        var size = dialog.MeasureDialog();
        dialog.ContentRoot.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    private static int AbsoluteX(Control control)
    {
        var x = 0;
        for (var c = control; c is not null; c = c.Parent)
            x += c.X;
        return x;
    }

    [Fact]
    public void FooterStatus_DefaultsToNull_AndLeavesTheFooterAsToday()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };

        Assert.Null(dialog.FooterStatus);
        Assert.Equal(2, Descendants(dialog.FooterBandForTest!).OfType<Button>().Count());
        Assert.Empty(Descendants(dialog.FooterBandForTest!).OfType<Label>());
    }

    [Fact]
    public void FooterStatus_SitsInTheFooterBand_LeftOfTheButtons()
    {
        var status = StatusLine.Create(IconKind.TriangleAlert, ThemeColor.Warning, "A branch named topic already exists.");
        var dialog = new WindowDialog
        {
            Title = "Create branch",
            Buttons = DialogButtons.OKCancel,
            FooterStatus = status,
            Content = new Panel { Width = 300, Height = 40 },
        };
        LayOut(dialog);
        var buttons = Descendants(dialog.FooterBandForTest!).OfType<Button>().ToList();

        Assert.Contains(status, Descendants(dialog.FooterBandForTest!));
        Assert.True(AbsoluteX(status) < buttons.Min(AbsoluteX));
    }

    [Fact]
    public void FooterStatus_StartsAtTheContentPadding_UnderTheHeaderImage()
    {
        var status = StatusLine.Create(IconKind.Info, ThemeColor.Muted, "Nothing to fetch.");
        var dialog = new WindowDialog
        {
            Title = "Fetch",
            Subtitle = "Fetch the latest changes from a remote.",
            HeaderStyle = DialogHeaderStyle.Body,
            HeaderImage = AppIcon.FromKind(IconKind.GitBranch),
            Buttons = DialogButtons.OKCancel,
            FooterStatus = status,
            Content = new Panel { Width = 300, Height = 40 },
        };
        LayOut(dialog);

        Assert.Equal(dialog.ContentPadding.Left, AbsoluteX(status));
    }

    [Fact]
    public void SettingFooterStatus_OnABuiltDialog_KeepsTheContentWhereItWas()
    {
        var content = new Panel { Width = 300, Height = 40 };
        var dialog = new WindowDialog
        {
            Title = "Create branch",
            Buttons = DialogButtons.OKCancel,
            Content = content,
        };
        LayOut(dialog);
        var parent = content.Parent;

        dialog.FooterStatus = StatusLine.Create(
            IconKind.TriangleAlert,
            ThemeColor.Warning,
            "A branch named topic already exists."
        );
        dialog.FooterStatus = StatusLine.Create(IconKind.Info, ThemeColor.Muted, "Ready.");
        dialog.FooterStatus = null;

        Assert.Contains(content, Descendants(dialog.ContentRoot));
        Assert.Same(parent, content.Parent);
        Assert.Empty(Descendants(dialog.FooterBandForTest!).OfType<Label>());
    }

    [Fact]
    public void FooterStatus_OnAButtonlessDialog_AddsTheFooterBand()
    {
        var content = new Panel { Width = 300, Height = 40 };
        var dialog = new WindowDialog
        {
            Title = "Settings",
            Content = content,
            Buttons = null,
        };
        LayOut(dialog);
        Assert.Null(dialog.FooterBandForTest);
        var parent = content.Parent;
        var status = StatusLine.Create(IconKind.Info, ThemeColor.Muted, "Saved.");

        dialog.FooterStatus = status;

        Assert.Contains(status, Descendants(dialog.FooterBandForTest!));
        Assert.Same(parent, content.Parent);
    }

    [Fact]
    public void StatusLine_HoldsTheIconAndOneLineOfMutedText()
    {
        var line = StatusLine.Create(IconKind.TriangleAlert, ThemeColor.Warning, "Pick a remote first.");

        var icon = Assert.Single(Descendants(line).OfType<Icon>());
        var label = Assert.Single(Descendants(line).OfType<Label>());
        Assert.Equal(IconKind.TriangleAlert, icon.Kind);
        Assert.Equal("Pick a remote first.", label.Text);
        Assert.Equal(ThemeColor.Muted, label.TextColor);
        Assert.False(label.Wrap);
    }
}
