using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class WindowDialogHeaderTests
{
    public WindowDialogHeaderTests() => ThemeManager.Initialize();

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

    private static WindowDialog Body(string? subtitle = "Fetch the latest changes from a remote.", AppIcon? image = null) =>
        new()
        {
            Title = "Fetch",
            Subtitle = subtitle,
            HeaderImage = image ?? AppIcon.FromKind(IconKind.GitBranch),
            HeaderStyle = DialogHeaderStyle.Body,
            Content = new Panel { Width = 300, Height = 80 },
            Buttons = DialogButtons.OKCancel,
        };

    [Fact]
    public void Caption_IsTheDefault_AndKeepsTheTitleInTheCaption()
    {
        var dialog = new WindowDialog { Title = "Fetch", TitleIcon = IconKind.Download };

        Assert.Equal(DialogHeaderStyle.Caption, dialog.HeaderStyle);
        Assert.Equal("Fetch", dialog.BarForTest.Title);
        Assert.NotNull(dialog.BarForTest.Icon);
        Assert.Null(dialog.HeaderRowForTest);
    }

    [Fact]
    public void Body_MovesTheTitleIntoAHeaderRow_WithTheSubtitleUnderIt()
    {
        var dialog = Body();

        Assert.Equal("", dialog.BarForTest.Title);
        Assert.Null(dialog.BarForTest.Icon);
        Assert.Equal("Fetch", dialog.Title);
        var row = Assert.IsAssignableFrom<Panel>(dialog.HeaderRowForTest);
        var labels = Descendants(row).OfType<Label>().ToList();
        Assert.Equal(["Fetch", "Fetch the latest changes from a remote."], labels.Select(l => l.Text));
        Assert.Equal(ThemeColor.Muted, labels[1].TextColor);
        Assert.Single(Descendants(row).OfType<Icon>());
    }

    [Fact]
    public void Body_WithoutAnImage_StartsTheTitleAtTheContentPadding()
    {
        var dialog = new WindowDialog { Title = "Fetch", HeaderStyle = DialogHeaderStyle.Body };

        Assert.Empty(Descendants(dialog.HeaderRowForTest!).OfType<Icon>());
        Assert.Single(Descendants(dialog.HeaderRowForTest!).OfType<Label>());
    }

    [Fact]
    public void None_DrawsNoCaptionTitleAndNoHeaderRow()
    {
        var dialog = new WindowDialog
        {
            Title = "Settings",
            HeaderStyle = DialogHeaderStyle.None,
            TitleIcon = IconKind.Settings,
        };

        Assert.Equal("", dialog.BarForTest.Title);
        Assert.Null(dialog.BarForTest.Icon);
        Assert.Null(dialog.HeaderRowForTest);
        Assert.Equal("Settings", dialog.Title);
    }

    [Fact]
    public void Body_WithAnImage_DropsTheMessageVariantGlyph_ButKeepsTheVariant()
    {
        var dialog = new WindowDialog
        {
            Title = "Delete branch",
            Message = "Delete topic?",
            Variant = SemanticVariant.Destructive,
            HeaderStyle = DialogHeaderStyle.Body,
            HeaderImage = AppIcon.FromKind(IconKind.GitBranch),
            Buttons = DialogButtons.OKCancel,
        };
        var bodyIcons = Descendants(dialog.ContentRoot).OfType<Icon>().Where(i => i.Kind == IconKind.CircleX);

        Assert.Empty(bodyIcons);
        Assert.NotNull(dialog.Chrome.BorderColor);
    }

    [Fact]
    public void Body_PutsContentAtTheTitlesLeftEdge()
    {
        var dialog = Body();
        dialog.IsVisualNode = true;
        dialog.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog.ContentRoot);
        var size = dialog.MeasureDialog();
        dialog.ContentRoot.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, size.Width, size.Height));
        var title = Descendants(dialog.HeaderRowForTest!).OfType<Label>().First();

        Assert.Equal(AbsoluteX(title), AbsoluteX(dialog.Content!));
    }

    [Fact]
    public void Body_WrapsALongSubtitleInsideTheDialog()
    {
        var dialog = Body("Stop the merge and put the branch back as it was before it started, keeping nothing of it?");
        dialog.Size = DialogSize.Small;
        dialog.Content = null;
        dialog.Message = "";
        dialog.IsVisualNode = true;
        dialog.ContentRoot.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog.ContentRoot);
        var size = dialog.MeasureDialog();
        dialog.ContentRoot.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, size.Width, size.Height));
        var labels = Descendants(dialog.HeaderRowForTest!).OfType<Label>().ToList();
        var subtitle = labels[1];

        Assert.True(
            AbsoluteX(subtitle) + subtitle.Width <= size.Width,
            $"subtitle ends at {AbsoluteX(subtitle) + subtitle.Width} of {size.Width}"
        );
        Assert.True(subtitle.Height > labels[0].Height, "a subtitle wider than the dialog wraps onto a second line");
    }

    private static int AbsoluteX(Control control)
    {
        var x = 0;
        for (var c = control; c is not null; c = c.Parent)
            x += c.X;
        return x;
    }
}
