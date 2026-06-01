namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A labelled group of <see cref="SidebarItem"/>s inside a
/// <see cref="Sidebar"/>. The label renders in muted uppercase tracking-wider
/// text (matching the web template's <c>SidebarNav</c> group-label rule) and
/// is hidden when the sidebar collapses.
/// </summary>
public class SidebarSection : Panel
{
    private readonly Label? _labelControl;
    private readonly Panel _itemsHost;
    private bool _isCollapsed;

    public SidebarSection(string? label = null)
    {
        Padding = new Padding(4, 8);
        Surface = SurfaceLevel.None;
        Layout = new StackLayout(Orientation.Vertical, 2);

        if (!string.IsNullOrEmpty(label))
        {
            _labelControl = new Label
            {
                Text = label!.ToUpperInvariant(),
                FontSizeKind = FontSize.Sm,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
                Margin = new Margin(8, 4, 0, 6),
            };
            Add(_labelControl);
        }

        _itemsHost = new Panel
        {
            Padding = new Padding(0),
            Surface = SurfaceLevel.None,
            Layout = new StackLayout(Orientation.Vertical, 2),
        };
        Add(_itemsHost);
    }

    /// <summary>Optional uppercase section header text. Defaults to muted color.</summary>
    public string? Title
    {
        get => _labelControl?.Text;
        set
        {
            if (_labelControl is not null)
                _labelControl.Text = value?.ToUpperInvariant() ?? string.Empty;
        }
    }

    /// <summary>
    /// Append a <see cref="SidebarItem"/> to this section. The item inherits
    /// the section's collapsed state so labels hide in sync.
    /// </summary>
    public SidebarItem AddItem(SidebarItem item)
    {
        item.IsCollapsed = _isCollapsed;
        _itemsHost.Add(item);
        return item;
    }

    /// <summary>Convenience overload that constructs the item inline.</summary>
    public SidebarItem AddItem(IconKind icon, string label) => AddItem(new SidebarItem(icon, label));

    /// <summary>The items currently in this section, in display order.</summary>
    public System.Collections.Generic.IEnumerable<SidebarItem> Items
    {
        get
        {
            foreach (var child in _itemsHost.Children)
                if (child is SidebarItem si)
                    yield return si;
        }
    }

    internal bool IsCollapsed
    {
        get => _isCollapsed;
        set
        {
            if (_isCollapsed == value)
                return;
            _isCollapsed = value;
            if (_labelControl is not null)
                _labelControl.Visible = !value;
            foreach (var child in _itemsHost.Children)
                if (child is SidebarItem si)
                    si.IsCollapsed = value;
            PerformLayout();
        }
    }
}
