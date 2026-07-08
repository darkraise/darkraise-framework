namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;

/// <summary>Fluent builder for <see cref="TabItem"/>, used with the TabControlBuilder.Tab overloads.</summary>
public sealed class TabItemBuilder
{
    private string _header = "";
    private IconKind? _icon;
    private string? _badge;
    private string? _tooltip;
    private bool _closable;
    private bool _enabled = true;
    private Control? _content;
    private Func<Control>? _contentFactory;
    private Func<TabItem, Control>? _headerTemplate;

    /// <summary>Sets the header text.</summary>
    public TabItemBuilder Header(string header)
    {
        _header = header;
        return this;
    }

    /// <summary>Sets an icon shown before the header text.</summary>
    public TabItemBuilder Icon(IconKind icon)
    {
        _icon = icon;
        return this;
    }

    /// <summary>Sets a badge text shown on the tab.</summary>
    public TabItemBuilder Badge(string badge)
    {
        _badge = badge;
        return this;
    }

    /// <summary>Sets the tooltip shown when hovering the tab.</summary>
    public TabItemBuilder Tooltip(string tooltip)
    {
        _tooltip = tooltip;
        return this;
    }

    /// <summary>Shows a close button on this tab.</summary>
    public TabItemBuilder Closable(bool closable = true)
    {
        _closable = closable;
        return this;
    }

    /// <summary>Sets whether the tab can be activated.</summary>
    public TabItemBuilder Enabled(bool enabled)
    {
        _enabled = enabled;
        return this;
    }

    /// <summary>Sets the tab content control.</summary>
    public TabItemBuilder Content(Control content)
    {
        _content = content;
        return this;
    }

    /// <summary>Sets a factory that creates the content lazily on first activation.</summary>
    public TabItemBuilder ContentFactory(Func<Control> factory)
    {
        _contentFactory = factory;
        return this;
    }

    /// <summary>Sets a custom header control factory replacing the default text header.</summary>
    public TabItemBuilder HeaderTemplate(Func<TabItem, Control> template)
    {
        _headerTemplate = template;
        return this;
    }

    /// <summary>Creates the configured <see cref="TabItem"/>.</summary>
    public TabItem Build() =>
        new()
        {
            Header = _header,
            Icon = _icon,
            Badge = _badge,
            Tooltip = _tooltip,
            IsClosable = _closable,
            IsEnabled = _enabled,
            Content = _content,
            ContentFactory = _contentFactory,
            HeaderTemplate = _headerTemplate,
        };
}
