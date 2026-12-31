using Darkraise.Browser.Model;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Browser.Views;

/// <summary>The tabs and the button for a new one, in the window's title bar.</summary>
internal sealed class TabStrip : Panel
{
    internal const int MaxTabWidth = 220;
    private const int MinTabWidth = 72;

    private readonly BrowserSession _session;
    private readonly Dictionary<BrowserTab, TabItem> _items = [];
    private bool _isSyncing;

    public TabStrip(BrowserSession session)
    {
        _session = session;
        Layout = new StripLayout();
        Strip = new TabControl
        {
            Variant = TabVariant.Flat,
            Sizing = TabSizing.Fill,
            MinTabWidth = MinTabWidth,
            MaxTabWidth = MaxTabWidth,
            FillStopsAtMinimum = true,
            OverflowMode = TabOverflowMode.Menu,
            CloseOnMiddleClick = true,
            CanReorderTabs = true,
            // The window has these keys, whatever has the focus.
            EnableKeyboardShortcuts = false,
            ContentAnimation = TabContentAnimation.None,
            AutomationName = "Tabs",
            TabContextMenu = MenuOf,
        };
        NewTab = new ToolButton(IconKind.Plus, "New tab", "Ctrl+T") { Size = ButtonSize.Sm };
        Strip.ActiveTabChanged += OnActivated;
        Strip.TabClosing += OnClosing;
        Strip.TabReordered += OnReordered;
        Add(Strip);
        Add(NewTab);
    }

    internal TabControl Strip { get; }

    internal ToolButton NewTab { get; }

    /// <summary>Shows the tabs as they are now.</summary>
    public void Sync()
    {
        _isSyncing = true;
        try
        {
            IReadOnlyList<BrowserTab> tabs = _session.Tabs.Tabs;
            bool isOther = tabs.Count != _items.Count;
            foreach (BrowserTab gone in _items.Keys.Where(tab => tab.IsClosed).ToArray())
            {
                _items.Remove(gone, out TabItem? item);
                Strip.RemoveTab(item!);
            }
            for (int i = 0; i < tabs.Count; i++)
            {
                if (!_items.TryGetValue(tabs[i], out TabItem? item))
                {
                    _items[tabs[i]] = item = new TabItem(DisplayText.Line(_session.PageOf(tabs[i]).Title)) { IsClosable = true };
                    Strip.AddTab(item);
                }
                int at = IndexOf(item);
                if (at != i)
                    Strip.MoveTab(at, i);
                Show(_session.PageOf(tabs[i]), item);
            }
            if (_session.Tabs.ActiveTab is { } active && _items.TryGetValue(active, out TabItem? shown))
                Strip.ActiveTabIndex = IndexOf(shown);
            if (isOther)
                PerformLayout();
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private int IndexOf(TabItem item)
    {
        for (int i = 0; i < Strip.Tabs.Count; i++)
            if (ReferenceEquals(Strip.Tabs[i], item))
                return i;
        return -1;
    }

    private void Show(TabPage page, TabItem item)
    {
        string title = page.Title;
        bool isBusy = page.Inner == InnerPage.None && page.Tab.State == TabState.Loading;
        CustomIconPainter? painter = page.Inner == InnerPage.None ? page.IconPainter : null;
        IconKind icon = IconOf(page);
        string address = page.Inner == InnerPage.None ? DisplayText.Address(page.Tab.Address) : "";
        string tooltip = address.Length > 0 && address != title ? $"{title}\n{address}" : title;
        if (
            item.Header == title
            && item.IsBusy == isBusy
            && item.Icon == icon
            && item.CustomIcon == painter
            && item.Tooltip == tooltip
        )
            return;
        (item.Header, item.IsBusy, item.Icon, item.CustomIcon, item.Tooltip) = (title, isBusy, icon, painter, tooltip);
        Strip.RefreshTab(item);
    }

    private static IconKind IconOf(TabPage page) =>
        page.Inner switch
        {
            InnerPage.Bookmarks => IconKind.Bookmark,
            InnerPage.History => IconKind.History,
            InnerPage.Downloads => IconKind.Download,
            InnerPage.Settings => IconKind.Settings,
            _ => page.Tab.Icon switch
            {
                TabIcon.StartPage => IconKind.House,
                TabIcon.File => IconKind.File,
                TabIcon.Warning => IconKind.TriangleAlert,
                _ => IconKind.Globe,
            },
        };

    private BrowserTab TabOf(TabItem item) => _items.First(pair => ReferenceEquals(pair.Value, item)).Key;

    private void OnActivated(int index)
    {
        if (!_isSyncing && index >= 0 && index < Strip.Tabs.Count)
            _session.Tabs.Activate(TabOf(Strip.Tabs[index]));
    }

    private void OnClosing(TabClosingEventArgs e)
    {
        if (_isSyncing)
            return;
        // The model closes it and says which tab comes next; Sync then removes it here.
        e.Cancel = true;
        _session.Tabs.Close(TabOf(e.Tab));
    }

    private void OnReordered(TabItem item, int from, int to)
    {
        if (!_isSyncing)
            _session.Tabs.Move(TabOf(item), to);
    }

    private ContextMenu MenuOf(TabItem item)
    {
        BrowserTab tab = TabOf(item);
        TabPage page = _session.PageOf(tab);
        var menu = new ContextMenu();
        menu.Items.Add(Menus.Item("New tab", IconKind.Plus, () => _session.OpenTab(), shortcut: "Ctrl+T"));
        menu.Items.Add(Menus.Item("Reload", IconKind.RotateCw, () => page.Reload(), tab.CanReload));
        menu.Items.Add(
            Menus.Item("Duplicate", IconKind.Copy, () => _session.OpenTab().Go(tab.AddressToKeep), tab.AddressToKeep.Length > 0)
        );
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(Menus.Item("Close tab", IconKind.X, () => _session.Tabs.Close(tab), shortcut: "Ctrl+W"));
        menu.Items.Add(
            Menus.Item(
                "Close other tabs",
                null,
                () =>
                {
                    foreach (BrowserTab other in _session.Tabs.Tabs.Where(other => other != tab).ToArray())
                        _session.Tabs.Close(other);
                },
                _session.Tabs.Tabs.Count > 1
            )
        );
        menu.Items.Add(Menus.Item("Reopen closed tab", IconKind.Undo2, _session.Reopen, _session.CanReopen, "Ctrl+Shift+T"));
        return menu;
    }

    // The tabs take the width they need, the button follows them, and the rest drags the window: always some of it.
    private sealed class StripLayout : ILayoutManager
    {
        private const int DragWidth = 56;
        private const int ButtonGap = 4;

        public Size Measure(IReadOnlyList<Control> children, Size available, Padding padding) => available;

        public void Arrange(IReadOnlyList<Control> children, Rectangle bounds, Padding padding)
        {
            if (children is not [TabControl tabs, var button])
                return;
            Size size = button.Measure(new Size(bounds.Width, bounds.Height));
            int most = bounds.Width - DragWidth - size.Width - 2 * ButtonGap;
            int width = Math.Clamp(tabs.Tabs.Count * MaxTabWidth, 0, Math.Max(0, most));
            tabs.TabHeight = bounds.Height;
            tabs.ArrangeOverride(new Rectangle(bounds.X, bounds.Y, width, bounds.Height));
            button.ArrangeOverride(
                new Rectangle(bounds.X + width + ButtonGap, bounds.Y + (bounds.Height - size.Height) / 2, size.Width, size.Height)
            );
        }
    }
}
