namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A labelled group of <see cref="SidebarItem"/>s inside a
/// <see cref="Sidebar"/>. The label renders as authored in Caption-size semibold
/// <c>ForegroundSubtle</c> text (navigation.md's section-label rule). When the
/// sidebar collapses the label text fades out but its row keeps its vertical space,
/// so the items below stay at the same position on toggle.
/// </summary>
public class SidebarSection : Panel
{
    [ThemeExempt(
        "hand-tuned rail rhythm; diverges from navigation.md's SpacingLg-per-section model — "
            + "reconciliation owned by the 8.7 docs pass"
    )]
    private static readonly Padding SectionPadding = new(4, 2, 4, 8);

    [ThemeExempt(
        "hand-tuned rail rhythm; diverges from navigation.md's SpacingLg-per-section model — "
            + "reconciliation owned by the 8.7 docs pass"
    )]
    private static readonly Margin LabelMargin = new(8, 2, 0, 6);

    [ThemeExempt(
        "hand-tuned rail rhythm; diverges from navigation.md's SpacingLg-per-section model — "
            + "reconciliation owned by the 8.7 docs pass"
    )]
    private const int LabelToRowsGap = 2;

    [ThemeExempt(
        "navigation.md Item row: '2px vertical gap between rows (rows are full-height hit targets, so the 4px "
            + "adjacent-target rule is satisfied by the row bounds)' — the spec pins the literal"
    )]
    private const int InterRowGap = 2;

    private readonly Label? _labelControl;
    private readonly ItemsHost _itemsHost;
    private bool _isCollapsed;

    public SidebarSection(string? label = null)
    {
        Padding = SectionPadding;
        Surface = SurfaceLevel.None;
        Layout = new StackLayout(Orientation.Vertical, LabelToRowsGap);

        if (!string.IsNullOrEmpty(label))
        {
            _labelControl = new Label
            {
                // Rendered as authored — navigation.md:33 section labels are Caption 11px,
                // weight 600, ForegroundSubtle, sentence case; an ALL-CAPS transform here
                // forced a casing §4 bans (the DataGrid header ruling applies identically).
                Text = label,
                FontSizeKind = FontSize.Caption,
                FontWeight = Tokens.FontWeightBold,
                TextColor = ThemeColor.Subtle,
                Margin = LabelMargin,
            };
            Add(_labelControl);
        }

        _itemsHost = new ItemsHost
        {
            AutomationName = string.IsNullOrEmpty(label) ? null : label,
            Padding = Padding.Zero,
            Surface = SurfaceLevel.None,
            // Center, not Stretch: expanded items measure full-width so both
            // alignments fill the rail, but collapsed items measure as small
            // squares that must center in the rail (web's `mx-auto` rule).
            Layout = new StackLayout(Orientation.Vertical, InterRowGap) { Align = StackAlign.Center },
        };
        Add(_itemsHost);
    }

    /// <summary>Vertical gap between rows, in pixels. Default 2, the nav-list rhythm; an icon-only rail
    /// spaces its squares further apart, which is the only reason this is settable.</summary>
    public int RowGap
    {
        get => ((StackLayout)_itemsHost.Layout!).Spacing;
        set
        {
            if (RowGap == value)
                return;
            _itemsHost.Layout = new StackLayout(Orientation.Vertical, value) { Align = StackAlign.Center };
            RequestHostLayout();
        }
    }

    /// <summary>The AutomationId UI Automation reads on the List that holds this section's items.</summary>
    public string? ListAutomationId
    {
        get => _itemsHost.AutomationId;
        set => _itemsHost.AutomationId = value;
    }

    /// <summary>The Name UI Automation reads on the List that holds this section's items; defaults to the label.</summary>
    public string? ListAutomationName
    {
        get => _itemsHost.AutomationName;
        set => _itemsHost.AutomationName = value;
    }

    /// <summary>Optional section header text, rendered as authored. Defaults to subtle color.</summary>
    public string? Title
    {
        get => _labelControl?.Text;
        set
        {
            if (_labelControl is not null)
                _labelControl.Text = value ?? string.Empty;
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

    /// <summary>Drives the label fade during the sidebar's collapse/expand
    /// transition — the section title and every item label share one opacity.</summary>
    internal void SetLabelFade(float opacity)
    {
        // Only the text fades; the title keeps its full vertical footprint (no margin collapse) so
        // the rows below never move when the sidebar toggles — a deliberate departure from the web
        // template's `-mt-8 opacity-0` icon-mode rule, which reclaims the space.
        if (_labelControl is not null)
            _labelControl.Opacity = opacity;
        foreach (var child in _itemsHost.Children)
            if (child is SidebarItem si)
                si.SetLabelFade(opacity);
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
                // Keep the label laid out (it reserves the row's height); just hide its text.
                _labelControl.Opacity = value ? 0f : 1f;
            foreach (var child in _itemsHost.Children)
                if (child is SidebarItem si)
                    si.IsCollapsed = value;
            PerformLayout();
        }
    }

    /// <summary>The panel that stacks the section's items; UI Automation reads it as the List of nav items.</summary>
    private sealed class ItemsHost : Panel
    {
        internal override ControlElementProvider CreateAutomationProvider() => new SidebarListElementProvider(this);
    }
}
