namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SettingRowTests
{
    public SettingRowTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var d in Descendants(child))
                yield return d;
        }
    }

    private static (int X, int Y) Offset(Control control, Control root)
    {
        int x = 0,
            y = 0;
        for (var c = control; c is not null && !ReferenceEquals(c, root); c = c.Parent)
        {
            x += c.X;
            y += c.Y;
        }
        return (x, y);
    }

    private static void Lay(Control control, int w = 500)
    {
        control.IsVisualNode = true;
        var size = control.Measure(new Size(w, int.MaxValue));
        control.ArrangeOverride(new Rectangle(0, 0, w, size.Height));
    }

    private static Label LabelWith(Control root, string text) => Descendants(root).OfType<Label>().Single(l => l.Text == text);

    [Fact]
    public void Inline_TitleOverMutedDescription_ContentOnTheRight()
    {
        var button = new Button { Text = "Go" };
        var row = new SettingRow
        {
            Title = "Launch at startup",
            Description = "Start automatically.",
            Content = button,
        };
        Lay(row);

        var title = LabelWith(row, "Launch at startup");
        var description = LabelWith(row, "Start automatically.");
        Assert.Equal(600, title.FontWeight);
        Assert.Equal(FontSize.Body, title.FontSizeKind);
        Assert.Equal(FontSize.Small, description.FontSizeKind);
        Assert.Equal(ThemeColor.Muted, description.TextColor);
        Assert.True(description.Wrap);
        Assert.True(Offset(button, row).X > Offset(title, row).X);
        Assert.True(Offset(description, row).Y > Offset(title, row).Y);
    }

    [Fact]
    public void ATitleLongerThanItsRoom_Wraps_InsteadOfBeingCut()
    {
        const string text = "Quick-capture hotkey (default Ctrl+Shift+Q) and a few more words";
        var row = new SettingRow
        {
            Title = text,
            Content = new Button { Text = "A wide button for the row" },
        };
        Lay(row, 320);

        var title = LabelWith(row, text);
        Assert.True(title.Wrap);
        var oneLine = new Label
        {
            Text = text,
            FontSizeKind = FontSize.Body,
            FontWeight = 600,
        }.Measure(new Size(10_000, 1_000));
        Assert.True(title.Height >= oneLine.Height * 1.5f, $"{title.Height} px against one line's {oneLine.Height} px");
    }

    [Fact]
    public void Padding_IsSpacingMdTopAndBottom()
    {
        var row = new SettingRow { Title = "T", Description = "D" };

        Assert.Equal(ThemeManager.Current.SpacingMd, row.Padding.Top);
        Assert.Equal(ThemeManager.Current.SpacingMd, row.Padding.Bottom);
    }

    [Fact]
    public void Stacked_PutsTheContentBelowTheText()
    {
        var content = new Panel { Height = 40 };
        var row = new SettingRow
        {
            Title = "Theme",
            Description = "Pick one.",
            Stacked = true,
            Content = content,
        };
        Lay(row);

        Assert.True(Offset(content, row).Y > Offset(LabelWith(row, "Pick one."), row).Y);
    }

    [Fact]
    public void NoContent_IsTheInfoBlockAlone()
    {
        var row = new SettingRow { Title = "T", Description = "D" };
        Lay(row);

        Assert.All(Descendants(row), c => Assert.True(c is Label || c is ContainerControl));
        Assert.Equal(2, Descendants(row).OfType<Label>().Count());
    }

    [Fact]
    public void Info_ReplacesTheTitleAndDescription()
    {
        var info = new Label { Text = "Quiet hours (Beta)" };
        var row = new SettingRow
        {
            Info = info,
            Content = new Button { Text = "Set" },
        };
        Lay(row);

        Assert.Contains(info, Descendants(row));
        Assert.Single(Descendants(row).OfType<Label>());
    }

    [Fact]
    public void ChangingTitle_KeepsTheCallersContentAlive()
    {
        var button = new Button { Text = "Go" };
        var row = new SettingRow { Title = "A", Content = button };
        Lay(row);

        row.Title = "B";
        Lay(row);

        Assert.Contains(button, Descendants(row));
        Assert.Contains(Descendants(row).OfType<Label>(), l => l.Text == "B");
    }

    [Fact]
    public void Disposing_AnUnbuiltRow_DisposesTheCallersContent()
    {
        var button = new Button { Text = "Go" };
        var content = new Panel();
        content.Add(button);
        var info = new Label { Text = "Quiet hours" };
        var row = new SettingRow
        {
            Title = "T",
            Content = content,
            Info = info,
        };

        ContainerControl.DisposeTree(row);

        Assert.True(content.IsDisposed);
        Assert.True(button.IsDisposed);
        Assert.True(info.IsDisposed);
    }

    [Fact]
    public void Disposing_ABuiltRow_StillDisposesTheContentOnce()
    {
        var button = new Button { Text = "Go" };
        var content = new Panel();
        content.Add(button);
        var info = new Label { Text = "Quiet hours" };
        var row = new SettingRow
        {
            Title = "T",
            Content = content,
            Info = info,
        };
        Lay(row);

        ContainerControl.DisposeTree(row);

        Assert.True(content.IsDisposed);
        Assert.True(button.IsDisposed);
        Assert.True(info.IsDisposed);
    }

    [Fact]
    public void CardHead_TitleIsEmphasisWeight600()
    {
        var head = new CardHead { Icon = IconKind.Bell, Title = "Notifications" };
        Lay(head);

        var title = LabelWith(head, "Notifications");
        Assert.Equal(FontSize.Emphasis, title.FontSizeKind);
        Assert.Equal(600, title.FontWeight);
    }

    [Fact]
    public void CardHead_TrailingControl_SitsRightOfTheTitle()
    {
        var trailing = new Button { Text = "Restore defaults" };
        var head = new CardHead
        {
            Icon = IconKind.Keyboard,
            Title = "Keyboard shortcuts",
            Trailing = trailing,
        };
        Lay(head);

        Assert.Contains(trailing, Descendants(head));
        Assert.True(Offset(trailing, head).X > Offset(LabelWith(head, "Keyboard shortcuts"), head).X);
    }

    [Fact]
    public void Markup_BuildsTheLibraryControls()
    {
        var head = Assert.IsType<CardHead>(
            Darkraise.Win32UI.Draml.DramlView.Parse("""<View><CardHead Icon="Bell" Title="Notifications" /></View>""").Root
        );
        var row = Assert.IsType<SettingRow>(
            Darkraise
                .Win32UI.Draml.DramlView.Parse(
                    """
                    <View>
                      <SettingRow Title="Desktop" Description="Show banners." Stacked="True">
                        <Content><Button Text="Go" /></Content>
                      </SettingRow>
                    </View>
                    """
                )
                .Root
        );
        Assert.Equal(IconKind.Bell, head.Icon);
        Assert.True(row.Stacked);
        Assert.IsType<Button>(row.Content);
    }
}
