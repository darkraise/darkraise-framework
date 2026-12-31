using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>What the browser's window shows: the bar with the address, and the page area. The tabs are in the title bar.</summary>
internal sealed class BrowserView : LPC.DockPanel
{
    private const int MaxEntriesListed = 15;

    private readonly BrowserSession _session;
    private readonly TimeProvider _clock;
    private readonly LPC.DockPanel _toolbar = new() { LastChildFill = true, Padding = new(6, 4, 6, 4) };
    private readonly LPC.StackPanel _bars = new() { Gap = LPC.StackGap.None };
    private readonly Banner _offer = new()
    {
        Variant = SemanticVariant.Info,
        Rounded = Banner.BannerRounded.None,
        Visible = false,
    };
    private readonly Banner _question = new()
    {
        Variant = SemanticVariant.Info,
        Rounded = Banner.BannerRounded.None,
        Visible = false,
    };
    private readonly Banner _stopped = new()
    {
        Variant = SemanticVariant.Warning,
        Rounded = Banner.BannerRounded.None,
        Text = "This page stopped updating",
        Visible = false,
    };
    private readonly BookmarkEditor _editor;
    private bool _areListsOld = true;
    private bool _isSyncing;
    private BrowserTab? _shownTab;
    private Window? _window;

    public BrowserView(BrowserSession session, TimeProvider clock)
    {
        (_session, _clock) = (session, clock);
        LastChildFill = true;
        Surface = SurfaceLevel.Raised;
        Tabs = new TabStrip(session);
        Tabs.NewTab.Click += NewTab;
        _editor = new BookmarkEditor(session);

        BackButton = new ToolButton(IconKind.ArrowLeft, "Back", "Alt+Left");
        BackButton.Click += () => session.Active?.Back();
        BackButton.Held += () => ListEntries(BackButton, forward: false);
        ForwardButton = new ToolButton(IconKind.ArrowRight, "Forward", "Alt+Right");
        ForwardButton.Click += () => session.Active?.Forward();
        ForwardButton.Held += () => ListEntries(ForwardButton, forward: true);
        ReloadButton = new ToolButton(IconKind.RotateCw, "Reload", "F5");
        ReloadButton.Click += ReloadOrStop;
        Address = new AddressBar(session, clock) { Margin = new(6, 0, 6, 0) };
        Address.Left += FocusPage;
        Address.Star.Click += KeepOrEditBookmark;
        Address.Issues.Click += ToggleIssues;
        DownloadsButton = new ToolButton(IconKind.Download, "Downloads", "Ctrl+J") { CustomIcon = PaintDownloads };
        DownloadsButton.Click += () => session.Show(InnerPage.Downloads);
        MenuButton = new ToolButton(IconKind.EllipsisVertical, "Menu");
        MenuButton.Click += () => session.Host.ShowMenu(MainMenu(), MenuButton, atPointer: false);
        foreach (Button button in new Button[] { BackButton, ForwardButton, ReloadButton })
            Dock(_toolbar, button, DockPosition.Left);
        foreach (Button button in new Button[] { MenuButton, DownloadsButton })
            Dock(_toolbar, button, DockPosition.Right);
        _toolbar.Add(Address);

        (Yes, No) = Answers(_question, agrees => session.Active?.Answer(agrees));
        (OpenOffered, RefuseOffered) = Answers(_offer, session.AnswerOffer);
        OpenOffered.Text = "Reopen";
        var again = new Button
        {
            Text = "Reload",
            Variant = ButtonVariant.Outline,
            Size = ButtonSize.Sm,
        };
        again.Click += () => session.Active?.Reload();
        _stopped.Action = again;
        _bars.Add(_offer);
        _bars.Add(_question);
        _bars.Add(_stopped);

        Start = new StartPage(session);
        Error = new ErrorView(action => session.Active?.Act(action));
        var files = new ToolButton(IconKind.EllipsisVertical, "Import and export");
        files.Click += () => session.Host.ShowMenu(BookmarkMenu(), files, atPointer: false);
        Bookmarks = new BookmarksPage(session, (bookmark, at) => _editor.Open(bookmark, at, isNew: false), files, clock);
        History = new HistoryPage(session, ClearButton(), clock);
        var removeEnded = new Button { Text = "Clear list", Variant = ButtonVariant.Outline };
        removeEnded.Click += session.Profile.Downloads.RemoveEnded;
        Downloads = new DownloadsPage(session, removeEnded, clock);
        Settings = new SettingsPage(session, ClearButton());
        foreach (Control page in new Control[] { Start, Error, Bookmarks, History, Downloads, Settings })
        {
            page.Visible = false;
            Area.Add(page);
        }
        Dock(this, _toolbar, DockPosition.Top);
        Dock(this, _bars, DockPosition.Top);
        Add(Area);

        session.Changed += Sync;
        session.PageMade += OnPageMade;
        session.PageClosed += OnPageClosed;
        session.Profile.Bookmarks.Changed += OnListChanged;
        session.Profile.History.Changed += OnListChanged;
        session.Profile.Recent.Changed += OnListChanged;
        session.Profile.Downloads.Changed += OnListChanged;
        session.Profile.Downloads.ItemChanged += OnDownloadChanged;
        session.Profile.Settings.Changed += OnListChanged;
        Sync();
    }

    /// <summary>The tabs, which the window's title bar holds.</summary>
    public TabStrip Tabs { get; }

    internal ToolButton BackButton { get; }

    internal ToolButton ForwardButton { get; }

    internal ToolButton ReloadButton { get; }

    internal ToolButton DownloadsButton { get; }

    internal ToolButton MenuButton { get; }

    internal AddressBar Address { get; }

    internal Button Yes { get; }

    internal Button No { get; }

    internal Banner QuestionBar => _question;

    internal Button OpenOffered { get; }

    internal Button RefuseOffered { get; }

    internal Banner OfferBar => _offer;

    internal Banner StoppedBar => _stopped;

    internal PageArea Area { get; } = new();

    internal StartPage Start { get; }

    internal ErrorView Error { get; }

    internal BookmarksPage Bookmarks { get; }

    internal HistoryPage History { get; }

    internal DownloadsPage Downloads { get; }

    internal SettingsPage Settings { get; }

    internal BookmarkEditor Editor => _editor;

    /// <summary>Joins the view to its window: the title bar, the keys and what is dropped on it.</summary>
    public void Attach(Window window)
    {
        _window = window;
        window.TitleBar = new WindowTitleBar { TitleVisible = false, Content = Tabs };
        window.PreviewKeyDown += HandleKey;
        window.FullScreenChanged += OnFullScreen;
        var drop = new DropTargetStateMachine(CanDrop) { AcceptsLinks = true };
        drop.FilesDropped += (_, e) => Drop(e.Files);
        window.EnableFileDrop(drop);
        Sync();
    }

    /// <summary>Opens a tab for the user, ready to type.</summary>
    public void NewTab()
    {
        _session.OpenTab();
        Address.Enter(_window);
    }

    /// <summary>The keys of the browser, which a page does not hear.</summary>
    /// <returns>Whether it was one.</returns>
    public bool HandleKey(KeyChord chord)
    {
        if (_session.Host.IsMenuOpen || _session.Active is not { } page)
            return false;
        const int Tab = 0x09,
            Escape = 0x1B,
            Home = 0x24,
            Left = 0x25,
            Right = 0x27,
            Delete = 0x2E,
            F3 = 0x72,
            F5 = 0x74,
            F6 = 0x75,
            F11 = 0x7A,
            Zero = 0x30,
            PadZero = 0x60,
            PadPlus = 0x6B,
            PadMinus = 0x6D,
            Plus = 0xBB,
            Minus = 0xBD;
        switch (chord)
        {
            case { Ctrl: true, Alt: false, Shift: false }:
                switch (chord.KeyCode)
                {
                    case 'T':
                        NewTab();
                        return true;
                    case 'W':
                        _session.Tabs.Close(page.Tab);
                        return true;
                    case Tab:
                        _session.Tabs.ActivateBy(1);
                        return true;
                    case 'L':
                        Address.Enter(_window);
                        return true;
                    case 'R':
                        page.Reload();
                        return true;
                    case F5:
                        page.Reload(isHard: true);
                        return true;
                    case 'F':
                        Find(page);
                        return true;
                    case 'D':
                        KeepOrEditBookmark();
                        return true;
                    case 'H':
                        _session.Show(InnerPage.History);
                        return true;
                    case 'J':
                        _session.Show(InnerPage.Downloads);
                        return true;
                    case 'O':
                        _ = OpenFileAsync();
                        return true;
                    case Plus or PadPlus:
                        page.Zoom(1);
                        return true;
                    case Minus or PadMinus:
                        page.Zoom(-1);
                        return true;
                    case Zero or PadZero:
                        page.Zoom(0);
                        return true;
                    case >= '1' and <= '9':
                        _session.Tabs.ActivateAt(chord.KeyCode - Zero);
                        return true;
                }
                return false;
            case { Ctrl: true, Alt: false, Shift: true }:
                switch (chord.KeyCode)
                {
                    case 'T':
                        _session.Reopen();
                        return true;
                    case Tab:
                        _session.Tabs.ActivateBy(-1);
                        return true;
                    // A keyboard with the plus sign above another one.
                    case Plus:
                        page.Zoom(1);
                        return true;
                }
                return false;
            case { Ctrl: false, Alt: true, Shift: false }:
                switch (chord.KeyCode)
                {
                    case 'D':
                        Address.Enter(_window);
                        return true;
                    case Left:
                        page.Back();
                        return true;
                    case Right:
                        page.Forward();
                        return true;
                    case Home:
                        page.ShowStart();
                        return true;
                }
                return false;
            case { Ctrl: false, Alt: false }:
                switch (chord.KeyCode)
                {
                    case F5:
                        page.Reload(isHard: chord.Shift);
                        return true;
                    case F6:
                        if (Address.Box.IsFocused)
                            FocusPage();
                        else
                            Address.Enter(_window);
                        return true;
                    // The find bar has the key while it is open.
                    case F3 when page.ShowsPage && page.View is { IsFindBarOpen: false }:
                        Find(page);
                        return true;
                    case F11:
                        ToggleFullScreen();
                        return true;
                    case Escape:
                        return Escaped(page);
                    case Delete:
                        return page.Inner switch
                        {
                            InnerPage.Bookmarks => Bookmarks.RemoveSelected(),
                            InnerPage.History => History.RemoveSelected(),
                            InnerPage.Downloads => Downloads.RemoveSelected(),
                            _ => false,
                        };
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>Whether something dragged over the window opens here: files or a link.</summary>
    internal static bool CanDrop(IReadOnlyList<string> what) => what.Any(text => !string.IsNullOrWhiteSpace(text));

    /// <summary>Opens what was dropped: the first in the empty tab, each other one in a tab of its own.</summary>
    internal void Drop(IReadOnlyList<string> what)
    {
        const int Most = 20;
        foreach (string text in what.Take(Most))
            _session.OpenPlace(text);
        FocusPage();
    }

    internal IReadOnlyList<MenuItem> MainMenu()
    {
        TabPage? page = _session.Active;
        bool showsPage = page is { ShowsPage: true };
        int zoom = (int)Math.Round((page?.View?.Zoom ?? 1) * 100);
        int issues = page?.Issues?.Issues.Count ?? 0;
        return
        [
            Menus.Item("New tab", IconKind.Plus, NewTab, shortcut: "Ctrl+T"),
            Menus.Item("Reopen closed tab", IconKind.Undo2, _session.Reopen, _session.CanReopen, "Ctrl+Shift+T"),
            Menus.Item("Open file...", IconKind.FolderOpen, () => _ = OpenFileAsync(), shortcut: "Ctrl+O"),
            MenuItem.Separator(),
            Menus.Item("Bookmarks", IconKind.Bookmark, () => _session.Show(InnerPage.Bookmarks)),
            Menus.Item("History", IconKind.History, () => _session.Show(InnerPage.History), shortcut: "Ctrl+H"),
            Menus.Item("Downloads", IconKind.Download, () => _session.Show(InnerPage.Downloads), shortcut: "Ctrl+J"),
            MenuItem.Separator(),
            Menus.Item("Find in page", IconKind.Search, () => Find(page), showsPage, "Ctrl+F"),
            Menus.Item("Zoom in", IconKind.ZoomIn, () => page?.Zoom(1), showsPage, "Ctrl++"),
            Menus.Item("Zoom out", IconKind.ZoomOut, () => page?.Zoom(-1), showsPage, "Ctrl+-"),
            Menus.Item($"Reset zoom ({zoom} %)", null, () => page?.Zoom(0), showsPage && zoom != 100, "Ctrl+0"),
            Menus.Item("Full screen", IconKind.Maximize, ToggleFullScreen, _window is not null, "F11"),
            Menus.Item($"What this page could not show ({issues})", IconKind.CircleAlert, ToggleIssues, showsPage && issues > 0),
            MenuItem.Separator(),
            Menus.Item("Settings", IconKind.Settings, () => _session.Show(InnerPage.Settings)),
            Menus.Item($"About Darkraise Browser {SettingsPage.Version}", IconKind.Info, () => _ = ShowAboutAsync()),
        ];
    }

    internal IReadOnlyList<MenuItem> BookmarkMenu() =>
        [
            Menus.Item("Import from a file...", IconKind.Import, () => _ = Bookmarks.ImportAsync()),
            Menus.Item(
                "Export to a file...",
                IconKind.FileDown,
                () => _ = Bookmarks.ExportAsync(),
                _session.Profile.Bookmarks.Items.Count > 0
            ),
        ];

    /// <summary>The entries of the history on one side of the page shown, the nearest first.</summary>
    internal IReadOnlyList<MenuItem> Entries(bool forward)
    {
        if (_session.Active is not { View: { } view } page)
            return [];
        List<MenuItem> items = [];
        int step = forward ? 1 : -1;
        for (int at = view.HistoryIndex + step; at >= 0 && at < view.History.Count && items.Count < MaxEntriesListed; at += step)
        {
            int by = at - view.HistoryIndex;
            var entry = view.History[at];
            string title = DisplayText.Line(entry.Title);
            if (title.Length == 0)
                title = DisplayText.Address(entry.Address);
            items.Add(Menus.Item(title, StartPage.IconOf(entry.Address), () => page.Step(by), entry.CanLoad));
        }
        return items;
    }

    protected override void OnDisposing()
    {
        _session.Changed -= Sync;
        _session.PageMade -= OnPageMade;
        _session.PageClosed -= OnPageClosed;
        BrowserProfile profile = _session.Profile;
        profile.Bookmarks.Changed -= OnListChanged;
        profile.History.Changed -= OnListChanged;
        profile.Recent.Changed -= OnListChanged;
        profile.Downloads.Changed -= OnListChanged;
        profile.Downloads.ItemChanged -= OnDownloadChanged;
        profile.Settings.Changed -= OnListChanged;
        _editor.Dispose();
        if (_window is { } window)
        {
            window.PreviewKeyDown -= HandleKey;
            window.FullScreenChanged -= OnFullScreen;
            window.DisableFileDrop();
        }
        base.OnDisposing();
    }

    private void OnFullScreen(bool isFull) => _toolbar.Visible = !isFull;

    private static void Dock(LPC.DockPanel panel, Control child, DockPosition position)
    {
        panel.Add(child);
        panel.SetDock(child, position);
    }

    private static (Button Yes, Button No) Answers(Banner bar, Action<bool> answer)
    {
        var yes = new Button { Variant = ButtonVariant.Primary, Size = ButtonSize.Sm };
        yes.Click += () => answer(true);
        var no = new Button
        {
            Text = "Not now",
            Variant = ButtonVariant.Outline,
            Size = ButtonSize.Sm,
        };
        no.Click += () => answer(false);
        var both = new LPC.Inline { Gap = LPC.StackGap.Sm };
        both.Add(yes);
        both.Add(no);
        bar.Action = both;
        return (yes, no);
    }

    private Button ClearButton()
    {
        var button = new Button { Text = "Clear browsing data...", Variant = ButtonVariant.Outline };
        button.Click += () => _ = ClearAsync();
        return button;
    }

    private void OnPageMade(TabPage page)
    {
        page.Issues!.Visible = false;
        Area.Add(page.Issues);
    }

    private void OnPageClosed(TabPage page)
    {
        if (page.Issues is { } issues)
            Area.Remove(issues);
    }

    private void OnListChanged(object? sender, EventArgs e)
    {
        _areListsOld = true;
        Sync();
    }

    private void OnDownloadChanged(object? sender, DownloadChangedEventArgs e)
    {
        // The end of the browser stops the downloads, and nobody is there to be told.
        if (_session.IsDisposed)
            return;
        DownloadItem item = e.Item;
        if (item.State is DownloadState.Finished or DownloadState.Failed)
            _session.Host.Notify(
                item.State == DownloadState.Finished
                    ? $"{DisplayText.Line(item.Name)} was saved"
                    : $"{DisplayText.Line(item.Name)} could not be saved: {DisplayText.Line(item.Reason ?? "")}",
                isError: item.State == DownloadState.Failed
            );
        DownloadsButton.Invalidate();
        if (Downloads.Visible)
            Downloads.Sync();
    }

    // Everything the window shows follows the tab here, and nowhere else.
    private void Sync()
    {
        if (_isSyncing || _session.Active is not { } page)
            return;
        _isSyncing = true;
        try
        {
            Tabs.Sync();
            Address.Sync();
            ShowButtons(page);
            ShowBars(page);
            ShowArea(page);
            if (_window is { } window)
                window.Title = $"{page.Title} - Darkraise Browser";
        }
        finally
        {
            _isSyncing = false;
        }
        if (_shownTab == page.Tab)
            return;
        _shownTab = page.Tab;
        Address.CloseSuggestions();
        if (page.IsUnused)
            Address.Enter(_window);
        else
            FocusPage();
    }

    private void ShowButtons(TabPage page)
    {
        BackButton.Enabled = page.CanGoBack;
        ForwardButton.Enabled = page.CanGoForward;
        BackButton.ContextMenu = MenuOfEntries(BackButton.ContextMenu, forward: false);
        ForwardButton.ContextMenu = MenuOfEntries(ForwardButton.ContextMenu, forward: true);
        bool stops = page.Tab.CanStop;
        ReloadButton.Icon = stops ? IconKind.X : IconKind.RotateCw;
        ReloadButton.Enabled = stops || page.Tab.CanReload && page.Inner == InnerPage.None;
        if (stops)
            ReloadButton.Describe("Stop", "Esc");
        else
            ReloadButton.Describe("Reload", "F5");
        int running = _session.Profile.Downloads.RunningCount;
        DownloadsButton.Describe(running == 0 ? "Downloads" : $"Downloads, {running} running", "Ctrl+J");
    }

    private ContextMenu MenuOfEntries(ContextMenu? menu, bool forward)
    {
        menu ??= new ContextMenu();
        menu.Items.Clear();
        menu.Items.AddRange(Entries(forward));
        return menu;
    }

    private void ShowBars(TabPage page)
    {
        _offer.Visible = _session.OfferedTabs is not null;
        if (_session.OfferedTabs is { Tabs.Count: var count })
            _offer.Text = $"The browser closed unexpectedly. Reopen your {(count == 1 ? "tab" : $"{count} tabs")}?";
        PageQuestion? question = page.Question;
        _question.Visible = question is not null;
        if (question is not null)
            (_question.Text, Yes.Text) = (question.Text, question.Yes);
        _stopped.Visible = page.ShowsPage && page.Tab.HasStoppedUpdating;
        RequestHostLayout();
    }

    private void ShowArea(TabPage page)
    {
        BrowserTab tab = page.Tab;
        Control shown = page.Inner switch
        {
            InnerPage.Bookmarks => Bookmarks,
            InnerPage.History => History,
            InnerPage.Downloads => Downloads,
            InnerPage.Settings => Settings,
            _ => tab.Area switch
            {
                TabArea.Error => Error,
                TabArea.Page when page.Issues is { } issues => issues,
                _ => Start,
            },
        };
        bool isNew = !shown.Visible;
        if (shown == Error && tab.Error is { } error)
            Error.Show(error, tab.State);
        if (isNew || _areListsOld)
        {
            _areListsOld = false;
            (
                shown == Start ? Start.Sync
                : shown == Bookmarks ? Bookmarks.Sync
                : shown == History ? History.Sync
                : shown == Downloads ? Downloads.Sync
                : shown == Settings ? Settings.Sync
                : (Action?)null
            )?.Invoke();
        }
        foreach (Control child in Area.Children)
            if (child != Area.Progress && child is not Panel { IsHitTestVisible: false })
                child.Visible = child == shown;
        Area.Progress.Visible = page.Inner == InnerPage.None && tab.State == TabState.Loading;
        Area.Progress.Value = tab.Progress ?? 0;
        Area.Link = page.ShowsPage && page.View?.HoveredLink is { } link ? DisplayText.Address(link) : "";
        if (isNew)
            Area.PerformLayout();
    }

    private void PaintDownloads(IDrawingContext ctx, float x, float y, float size, Color color)
    {
        ListBoxItemContext.DrawIcon(ctx, IconKind.Download, x, y, size, color);
        DownloadItem[] running = [.. _session.Profile.Downloads.Items.Where(item => item.State == DownloadState.Running)];
        if (running.Length == 0)
            return;
        ThemeTokens tokens = ThemeManager.Current;
        ctx.FillRoundedRect(x, y + size + 1, size, 3, 1.5f, tokens.Border);
        long expected = running.Sum(item => item.BytesExpected ?? 0);
        // One of an unknown length tells nothing of how far it is: the line is full.
        double share =
            running.Any(item => item.BytesExpected is null) || expected == 0
                ? 1
                : (double)running.Sum(item => item.BytesReceived) / expected;
        ctx.FillRoundedRect(x, y + size + 1, size * (float)Math.Clamp(share, 0, 1), 3, 1.5f, tokens.Primary.Base);
    }

    private void ListEntries(Button at, bool forward)
    {
        if (Entries(forward) is { Count: > 0 } entries)
            _session.Host.ShowMenu(entries, at, atPointer: false);
    }

    private void ReloadOrStop()
    {
        if (_session.Active is not { } page)
            return;
        if (page.Tab.CanStop)
            page.Stop();
        else
            page.Reload();
    }

    private void KeepOrEditBookmark()
    {
        if (_session.Active is not { ShowsPage: true } page || page.Tab.Address.Length == 0)
            return;
        Bookmarks bookmarks = _session.Profile.Bookmarks;
        Bookmark? kept = bookmarks.Find(page.Tab.Address);
        if ((kept ?? bookmarks.Add(page.Tab.Address, page.Tab.Title)) is { } bookmark)
            _editor.Open(bookmark, Address.Star, isNew: kept is null);
    }

    private void ToggleIssues()
    {
        if (_session.Active?.Issues is { } issues)
            issues.IsOpen = !issues.IsOpen;
    }

    private static void Find(TabPage? page)
    {
        if (page is { ShowsPage: true, View: { } view })
            view.ShowFindBar();
    }

    private bool Escaped(TabPage page)
    {
        if (Address.Suggestions.IsOpen)
        {
            Address.CloseSuggestions();
            return true;
        }
        if (page.Issues is { } issues && issues.CloseByKey(null))
        {
            _window?.SetFocus(Address.Issues, focusVisible: true);
            return true;
        }
        if (page.View is { IsFindBarOpen: true } || Address.Box.IsFocused && page.Tab.Draft is not null)
            return false;
        if (page.Tab.CanStop)
        {
            page.Stop();
            return true;
        }
        if (_window is not { IsFullScreen: true })
            return false;
        ToggleFullScreen();
        return true;
    }

    private void ToggleFullScreen()
    {
        if (_window is { } window)
            window.IsFullScreen = !window.IsFullScreen;
    }

    private void FocusPage()
    {
        if (_window is not { } window || _session.Active is not { } page)
            return;
        Control? target = page.Inner switch
        {
            InnerPage.Bookmarks => Bookmarks.Search,
            InnerPage.History => History.Search,
            InnerPage.Downloads => Downloads.Search,
            InnerPage.Settings => Settings.Search,
            _ => page.Tab.Area == TabArea.Error
                ? Error.Buttons is [var first, ..]
                    ? first
                    : null
                : page.View,
        };
        window.SetFocus(target ?? Address.Box);
    }

    private async Task OpenFileAsync()
    {
        if (await _session.Host.PickFileAsync() is { } path)
            _session.OpenPlace(path);
    }

    private async Task ClearAsync()
    {
        if (
            !await _session.Host.ConfirmAsync(
                "Clear browsing data?",
                "This removes the history, the recent files, the zoom of sites, the cookies, the closed tabs and what is kept of "
                    + "pages. You are signed out of sites. Bookmarks, downloads and settings stay.",
                "Clear"
            )
        )
            return;
        if (await _session.ClearBrowsingDataAsync())
            _session.Host.Notify("Browsing data was cleared", isError: false);
        else
            _session.Host.Notify(
                "The browsing data could not be removed from the disk: another program uses its files, or they are protected",
                isError: true
            );
    }

    private Task ShowAboutAsync() =>
        _session.Host.TellAsync(
            $"Darkraise Browser {SettingsPage.Version}",
            "A small web browser on Darkraise's own engine. It shows many pages, but not all that Chrome and Firefox do: a page "
                + "says in its address bar what it could not show."
        );
}
