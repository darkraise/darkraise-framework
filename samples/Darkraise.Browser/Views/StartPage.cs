using Darkraise.Browser.Model;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>What an empty tab shows: a search box, the bookmarks and the files opened last.</summary>
internal sealed class StartPage : Panel
{
    private const int ContentWidth = 640;
    private const int MaxBookmarks = 12;
    private const int MaxFiles = 6;

    private readonly BrowserSession _session;
    private readonly LPC.StackPanel _bookmarks = new() { Gap = LPC.StackGap.Sm };
    private readonly LPC.WrapPanel _tiles = new();
    private readonly LPC.StackPanel _files = new() { Gap = LPC.StackGap.Sm };
    private readonly LPC.StackPanel _fileRows = new() { Gap = LPC.StackGap.None };
    private readonly Label _hint = View.Label("Pages you bookmark with the star in the address bar are shown here.")
        .Muted()
        .Wrap()
        .Center()
        .Build();

    public StartPage(BrowserSession session)
    {
        _session = session;
        Surface = SurfaceLevel.Base;
        Search = new TextBox { Placeholder = "Search or enter an address", AutomationName = "Search" };
        Search.Submitted += OnSearch;
        _bookmarks.Add(Heading("Bookmarks"));
        _bookmarks.Add(_tiles);
        _files.Add(Heading("Recent files"));
        _files.Add(_fileRows);

        var content = new LPC.StackPanel
        {
            Gap = LPC.StackGap.Xl,
            MaxWidth = ContentWidth,
            Padding = new(24, 72, 24, 32),
        };
        content.Add(View.Label("Darkraise Browser").FontSize(FontSize.Heading).Center().Build());
        content.Add(Search);
        content.Add(_hint);
        content.Add(_bookmarks);
        content.Add(_files);
        var column = new LPC.StackPanel { Align = StackAlign.Center };
        column.Add(content);
        Add(View.ScrollViewer(column).Build());
    }

    internal TextBox Search { get; }

    internal IReadOnlyList<Control> Tiles => _tiles.Children;

    internal IReadOnlyList<Control> Files => _fileRows.Children;

    /// <summary>Shows the lists as they are now.</summary>
    public void Sync()
    {
        Bookmark[] bookmarks = [.. _session.Profile.Bookmarks.Items.Take(MaxBookmarks)];
        _tiles.ReplaceChildren([.. bookmarks.Select(Tile)]);
        string[] files = [.. _session.Profile.Recent.Items.Take(MaxFiles)];
        _fileRows.ReplaceChildren([.. files.Select(FileRow)]);
        _bookmarks.Visible = bookmarks.Length > 0;
        _files.Visible = files.Length > 0;
        _hint.Visible = bookmarks.Length == 0;
    }

    private static Label Heading(string text) => View.Label(text).FontSize(FontSize.Emphasis).Muted().Build();

    private Button Tile(Bookmark bookmark)
    {
        string title = DisplayText.Line(bookmark.Title) is { Length: > 0 } name ? name : DisplayText.Address(bookmark.Address);
        var tile = new Button
        {
            Text = title,
            Icon = IconOf(bookmark.Address),
            Variant = ButtonVariant.Outline,
            TrimText = true,
            Width = 140,
            AutomationName = title,
        };
        tile.Click += () => _session.Active?.Go(bookmark.Address);
        return tile;
    }

    private Control FileRow(string path)
    {
        var row = new LPC.DockPanel { LastChildFill = true };
        var open = new Button
        {
            Text = DisplayText.Line(Path.GetFileName(path)),
            Icon = IconKind.File,
            Variant = ButtonVariant.Ghost,
            TrimText = true,
            AutomationName = DisplayText.Line(path),
        };
        open.Click += () => _session.Active?.Go(path);
        var remove = new ToolButton(IconKind.X, "Remove from the list") { Size = ButtonSize.Sm };
        remove.Click += () => _session.Host.Post(() => _session.Profile.Recent.Remove(path));
        row.Add(remove);
        row.SetDock(remove, DockPosition.Right);
        row.Add(open);
        row.SetDock(open, DockPosition.Left);
        row.Add(View.Label(DisplayText.Line(Path.GetDirectoryName(path) ?? "")).Muted().VCenter().Build());
        return row;
    }

    internal static IconKind IconOf(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) && uri.IsFile ? IconKind.File : IconKind.Globe;

    private void OnSearch()
    {
        string text = Search.Text;
        Search.Text = "";
        _session.GoTo(text, inNewTab: false);
    }
}
