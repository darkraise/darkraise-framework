namespace Darkraise.Win32UI.Controls;

using System.ComponentModel;
using Darkraise.Logging;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;

/// <summary>
/// Full-screen shell that composes a <see cref="Sidebar"/> with a <see cref="NavigationHost"/>, bound to a
/// <see cref="OneActiveConductor{DarkraiseScreen}"/>. Pages are declared via <see cref="ShellPage"/> and
/// navigated by key, index, or sidebar click.
/// </summary>
public class AppShell : ContainerControl
{
    public AppShell()
    {
        // The shell owns the window's content width, which makes it the natural container-query
        // subject for app-level responsive rules (collapse the sidebar, drop a pane).
        IsExplicitQueryContainer = true;
    }

    private readonly NavigationHost _content = new();
    private readonly List<ShellPage> _ordered = [];
    private readonly Dictionary<string, ShellPage> _pages = new();
    private readonly Dictionary<string, SidebarItem> _items = new();
    private readonly Dictionary<string, DarkraiseScreen> _screens = new();
    private readonly Dictionary<DarkraiseScreen, string> _keyOf = new();
    private OneActiveConductor<DarkraiseScreen>? _conductor;
    private Func<ISimpleLogger?>? _loggerFactory;
    private SidebarItem? _activeItem;

    private bool _layoutBuilt;
    private bool _showSidebar = true;
    private Control? _rightPanel;
    private Control? _bottomPanel;
    private Control? _topBar;
    private Control? _statusBar;

    public Sidebar Sidebar { get; } = new();

    public bool ShowSidebar
    {
        get => _showSidebar;
        set
        {
            if (_showSidebar == value)
                return;
            _showSidebar = value;
            RebuildLayout();
        }
    }

    public Control? RightPanel
    {
        get => _rightPanel;
        set
        {
            if (ReferenceEquals(_rightPanel, value))
                return;
            _rightPanel = value;
            RebuildLayout();
        }
    }

    public Control? BottomPanel
    {
        get => _bottomPanel;
        set
        {
            if (ReferenceEquals(_bottomPanel, value))
                return;
            _bottomPanel = value;
            RebuildLayout();
        }
    }

    /// <summary>Optional bar docked across the top of the content region (right of the sidebar), above the
    /// navigation host — typically an <see cref="AppBar"/>. Persists across page navigation.</summary>
    public Control? TopBar
    {
        get => _topBar;
        set
        {
            if (ReferenceEquals(_topBar, value))
                return;
            _topBar = value;
            RebuildLayout();
        }
    }

    /// <summary>Optional strip docked across the bottom of the content region — typically a
    /// <see cref="Controls.StatusBar"/>. Added ahead of every other bottom-edge region, so it is the
    /// outermost bottom strip and <see cref="BottomPanel"/> stacks above it. Persists across navigation.</summary>
    public Control? StatusBar
    {
        get => _statusBar;
        set
        {
            if (ReferenceEquals(_statusBar, value))
                return;
            _statusBar = value;
            RebuildLayout();
        }
    }

    public string? CurrentPageKey { get; private set; }
    public event Action<string>? Navigated;

    private ISimpleLogger? Log => _loggerFactory?.Invoke();

    public void Bind(
        OneActiveConductor<DarkraiseScreen> conductor,
        IReadOnlyList<ShellPage> pages,
        Func<ISimpleLogger?>? logger = null
    )
    {
        _conductor = conductor;
        _loggerFactory = logger;
        _ordered.AddRange(pages);
        foreach (var p in pages)
            _pages[p.Key] = p;
        BuildSidebar(pages);
        _content.Bind(conductor);
        conductor.PropertyChanged += OnConductorChanged;
        // A custom view binds the shell itself instead of going through AppShellView; without this its view
        // model's NavigateAsync would do nothing.
        if (conductor is Mvvm.AppShellViewModel shellViewModel)
            shellViewModel.Navigator = NavigateAsync;
        BuildLayout();
    }

    public async Task NavigateAsync(string key)
    {
        if (_conductor is null || !_pages.TryGetValue(key, out var page))
        {
            Log?.Warning($"AppShell.Navigate: unknown page key '{key}'");
            return;
        }
        if (
            key != CurrentPageKey
            && _conductor is Mvvm.AppShellViewModel shellViewModel
            && !await shellViewModel.CanNavigateAsync(CurrentPageKey, key)
        )
            return;
        if (!_screens.TryGetValue(key, out var screen))
        {
            screen = page.ScreenFactory is not null
                ? page.ScreenFactory()
                : new ShellContentPage(page.ControlFactory!(), page.Label);
            _screens[key] = screen;
            _keyOf[screen] = key;
        }
        CurrentPageKey = key;
        await _conductor.ActivateItemAsync(screen);
        Navigated?.Invoke(key);
    }

    public void Navigate(string key) => _ = NavigateInternalAsync(key);

    private async Task NavigateInternalAsync(string key)
    {
        try
        {
            await NavigateAsync(key);
        }
        catch (Exception ex)
        {
            Log?.Error($"AppShell navigation to '{key}' failed", ex);
        }
    }

    public void NavigateTo(int index)
    {
        if (index >= 0 && index < _ordered.Count)
            Navigate(_ordered[index].Key);
    }

    private void OnConductorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName == nameof(DarkraiseScreen.IsActive)
            && _conductor!.IsActive
            && CurrentPageKey is null
            && _ordered.Count > 0
        )
            Navigate(_ordered[0].Key);
        else if (e.PropertyName == nameof(OneActiveConductor<DarkraiseScreen>.ActiveItem))
            SyncSelection();
    }

    private void SyncSelection()
    {
        var active = _conductor?.ActiveItem;
        if (_activeItem is not null)
            _activeItem.IsActive = false;
        if (active is not null && _keyOf.TryGetValue(active, out var key) && _items.TryGetValue(key, out var item))
        {
            item.IsActive = true;
            _activeItem = item;
        }
        else
            _activeItem = null;
    }

    private void BuildSidebar(IReadOnlyList<ShellPage> pages)
    {
        SidebarSection Section(string? category) =>
            category is null ? Sidebar.AddSection(string.Empty) : Sidebar.AddSection(category);

        var sections = new Dictionary<string, SidebarSection>();
        foreach (var page in pages)
        {
            var catKey = page.Category ?? string.Empty;
            if (!sections.TryGetValue(catKey, out var section))
            {
                section = sections[catKey] = Section(page.Category);
                // A UI Automation client finds the navigation by these ids, so they follow the page keys and
                // categories rather than the visible labels.
                section.ListAutomationId = "nav.section." + (page.Category is null ? "main" : AutomationSlug(page.Category));
                section.ListAutomationName ??= "Navigation";
            }
            var item = section.AddItem(page.Icon, page.Label);
            item.AutomationId = "nav." + page.Key;
            if (page.Badge is { Length: > 0 } badge)
                item.Trailing = new Badge { Text = badge, Size = Badge.BadgeSize.Sm };
            var k = page.Key;
            item.Click += () => Navigate(k);
            _items[k] = item;
        }
    }

    private static string AutomationSlug(string text) =>
        string.Join('-', text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private void BuildLayout()
    {
        var rootLayout = new DockLayout();
        if (ShowSidebar)
            rootLayout.SetDockPosition(Sidebar, DockPosition.Left);
        if (StatusBar is not null)
            rootLayout.SetDockPosition(StatusBar, DockPosition.Bottom);
        if (TopBar is not null)
            rootLayout.SetDockPosition(TopBar, DockPosition.Top);
        if (RightPanel is not null)
        {
            if (RightPanel is DockPane rp)
                rp.Edge = DockEdge.Right;
            rootLayout.SetDockPosition(RightPanel, DockPosition.Right);
        }
        if (BottomPanel is not null)
        {
            if (BottomPanel is DockPane bp)
                bp.Edge = DockEdge.Bottom;
            rootLayout.SetDockPosition(BottomPanel, DockPosition.Bottom);
        }
        rootLayout.SetDockPosition(_content, DockPosition.Fill);

        Layout = rootLayout;
        if (ShowSidebar)
            Add(Sidebar);
        // Ahead of every other Bottom region: DockLayout gives each Bottom child the bottom of what
        // remains, so the earliest-added one ends up outermost.
        if (StatusBar is not null)
            Add(StatusBar);
        if (TopBar is not null)
            Add(TopBar);
        if (RightPanel is not null)
            Add(RightPanel);
        if (BottomPanel is not null)
            Add(BottomPanel);
        Add(_content);
        _layoutBuilt = true;
    }

    // §M #10 / ON-35: region properties were consumed only by BuildLayout inside Bind, so post-Bind
    // sets silently changed nothing on screen. Detach (never Remove — Remove disposes, and the rail
    // plus any swapped-out panel remain owned by their creators), rebuild the dock, and push the new
    // arrangement out through the host.
    private void RebuildLayout()
    {
        if (!_layoutBuilt)
            return;
        foreach (var child in Children.ToArray())
            Detach(child);
        BuildLayout();
        PerformLayout();
        RequestHostLayout();
        Invalidate();
    }

    protected override void OnDisposing()
    {
        if (_conductor is not null)
            _conductor.PropertyChanged -= OnConductorChanged;
        base.OnDisposing();
    }
}
