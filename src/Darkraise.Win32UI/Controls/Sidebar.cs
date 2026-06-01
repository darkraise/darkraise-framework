namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Vertical navigation rail anchored to the left of a window — mirrors the
/// web template's <c>&lt;SidebarLayout&gt;</c>. Hosts an optional
/// <see cref="Header"/> slot, an arbitrary number of
/// <see cref="SidebarSection"/>s in a scrollable middle region, an optional
/// <see cref="Footer"/> slot, and a built-in collapse-toggle button that
/// flips between <see cref="ExpandedWidth"/> (default 256) and
/// <see cref="CollapsedWidth"/> (default 64). In collapsed mode every
/// section label and item label is hidden, so the rail shows icons only.
/// </summary>
public class Sidebar : Panel
{
    private readonly Panel _topStrip;
    private readonly Panel _headerSlot;
    private readonly SidebarCollapseButton _collapseToggle;
    private readonly ScrollViewer _scroll;
    private readonly Panel _sectionsHost;
    private readonly Panel _footerHost;
    private bool _isCollapsed;
    private int _expandedWidth = 256;
    private int _collapsedWidth = 64;
    private bool _showCollapseToggle = true;

    public Sidebar()
    {
        // Render the sidebar with the dedicated surface token so light/dark
        // and accent-color choices all flow through naturally.
        Surface = SurfaceLevel.Sidebar;
        ShowBorder = false;
        Padding = new Padding(0);

        // Dock structure: top strip pinned top (always present when the
        // collapse toggle is visible), footer pinned bottom, scroll fills
        // the middle so a long nav list scrolls without pushing the footer
        // off-screen.
        var dock = new DockLayout();
        Layout = dock;

        _headerSlot = new Panel
        {
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
            Visible = false, // shown once a Header control is supplied
        };
        _collapseToggle = new SidebarCollapseButton();
        _collapseToggle.Click += ToggleCollapsed;

        _topStrip = new Panel
        {
            Padding = new Padding(8, 8),
            Surface = SurfaceLevel.None,
            Height = 48,
        };
        var stripDock = new DockLayout();
        stripDock.SetDockPosition(_collapseToggle, DockPosition.Right);
        stripDock.SetDockPosition(_headerSlot, DockPosition.Fill);
        _topStrip.Layout = stripDock;
        _topStrip.Add(_collapseToggle);
        _topStrip.Add(_headerSlot);

        _scroll = new ScrollViewer();
        _sectionsHost = new Panel
        {
            Padding = new Padding(0, 6),
            Surface = SurfaceLevel.None,
            Layout = new StackLayout(Orientation.Vertical, 2),
        };
        _scroll.Add(_sectionsHost);

        _footerHost = new Panel
        {
            Padding = new Padding(8, 8),
            Surface = SurfaceLevel.None,
            Visible = false,
        };

        dock.SetDockPosition(_topStrip, DockPosition.Top);
        dock.SetDockPosition(_footerHost, DockPosition.Bottom);
        dock.SetDockPosition(_scroll, DockPosition.Fill);

        Add(_topStrip);
        Add(_footerHost);
        Add(_scroll);

        Width = _expandedWidth;
    }

    /// <summary>
    /// Optional control rendered in the top strip — typically a
    /// <see cref="BrandLogo"/> or app name. Sits to the left of the built-in
    /// collapse-toggle button.
    /// </summary>
    public Control? Header
    {
        get => _headerSlot.Children.Count > 0 ? _headerSlot.Children[0] : null;
        set
        {
            while (_headerSlot.Children.Count > 0)
                _headerSlot.Remove(_headerSlot.Children[0]);
            if (value is not null)
                _headerSlot.Add(value);
            _headerSlot.Visible = value is not null && !_isCollapsed;
            UpdateTopStripVisibility();
        }
    }

    /// <summary>
    /// Optional control rendered at the bottom — typically a user avatar /
    /// settings button or a theme switcher.
    /// </summary>
    public Control? Footer
    {
        get => _footerHost.Children.Count > 0 ? _footerHost.Children[0] : null;
        set
        {
            while (_footerHost.Children.Count > 0)
                _footerHost.Remove(_footerHost.Children[0]);
            if (value is not null)
                _footerHost.Add(value);
            _footerHost.Visible = value is not null;
            PerformLayout();
        }
    }

    /// <summary>
    /// Show or hide the built-in collapse-toggle button. When false, the
    /// caller is responsible for flipping <see cref="IsCollapsed"/> from
    /// elsewhere (a top-bar button, a keyboard shortcut, etc.). Default true.
    /// </summary>
    public bool ShowCollapseToggle
    {
        get => _showCollapseToggle;
        set
        {
            if (_showCollapseToggle == value)
                return;
            _showCollapseToggle = value;
            _collapseToggle.Visible = value;
            UpdateTopStripVisibility();
        }
    }

    /// <summary>Width of the sidebar in expanded mode. Default 256 px.</summary>
    public int ExpandedWidth
    {
        get => _expandedWidth;
        set
        {
            _expandedWidth = value;
            if (!_isCollapsed)
                Width = value;
        }
    }

    /// <summary>Width of the sidebar in collapsed mode. Default 64 px.</summary>
    public int CollapsedWidth
    {
        get => _collapsedWidth;
        set
        {
            _collapsedWidth = value;
            if (_isCollapsed)
                Width = value;
        }
    }

    /// <summary>
    /// Collapsed mode hides every label, narrows the rail to
    /// <see cref="CollapsedWidth"/>, propagates the collapse flag into each
    /// section so item labels disappear in sync, and flips the built-in
    /// toggle button's icon between left and right double-chevrons.
    /// </summary>
    public bool IsCollapsed
    {
        get => _isCollapsed;
        set
        {
            if (_isCollapsed == value)
                return;
            _isCollapsed = value;
            Width = value ? _collapsedWidth : _expandedWidth;

            // Hide the user's header content when collapsed so only the toggle
            // remains visible in the narrow rail.
            _headerSlot.Visible = !value && _headerSlot.Children.Count > 0;

            // Toggle glyph flips to point the way the click would expand.
            _collapseToggle.IconKind = value ? IconKind.ChevronsRight : IconKind.ChevronsLeft;

            foreach (var child in _sectionsHost.Children)
                if (child is SidebarSection s)
                    s.IsCollapsed = value;

            // Setting Width via the property only invalidates the render host
            // — the parent layout doesn't re-measure unless we ask it to. Walk
            // up to the nearest ContainerControl and re-arrange so the
            // content area expands to fill the space the sidebar just gave
            // back (or shrink to the rail's wider footprint on expand).
            if (Parent is ContainerControl parent)
                parent.PerformLayout();
            PerformLayout();
            OwnerWindow?.InvalidateVisual();
        }
    }

    /// <summary>Flip the collapsed state — wired to the built-in toggle button's click.</summary>
    public void ToggleCollapsed() => IsCollapsed = !_isCollapsed;

    /// <summary>Append a <see cref="SidebarSection"/> to the body.</summary>
    public SidebarSection AddSection(SidebarSection section)
    {
        section.IsCollapsed = _isCollapsed;
        _sectionsHost.Add(section);
        return section;
    }

    /// <summary>Convenience: build and append a section in one call.</summary>
    public SidebarSection AddSection(string? label = null) => AddSection(new SidebarSection(label));

    /// <summary>
    /// Enumerate every <see cref="SidebarItem"/> in the order the user
    /// would see it. Useful for callers that wire click handlers post-hoc
    /// or want to drive the active-item state externally.
    /// </summary>
    public System.Collections.Generic.IEnumerable<SidebarItem> AllItems
    {
        get
        {
            foreach (var child in _sectionsHost.Children)
                if (child is SidebarSection section)
                    foreach (var item in section.Items)
                        yield return item;
        }
    }

    private void UpdateTopStripVisibility()
    {
        // The top strip stays visible whenever either the toggle button or
        // user-supplied header content has something to show.
        _topStrip.Visible = _showCollapseToggle || _headerSlot.Children.Count > 0;
        PerformLayout();
    }
}
