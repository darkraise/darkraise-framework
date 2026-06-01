namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;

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

    public TabItemBuilder Header(string header)
    {
        _header = header;
        return this;
    }

    public TabItemBuilder Icon(IconKind icon)
    {
        _icon = icon;
        return this;
    }

    public TabItemBuilder Badge(string badge)
    {
        _badge = badge;
        return this;
    }

    public TabItemBuilder Tooltip(string tooltip)
    {
        _tooltip = tooltip;
        return this;
    }

    public TabItemBuilder Closable(bool closable = true)
    {
        _closable = closable;
        return this;
    }

    public TabItemBuilder Enabled(bool enabled)
    {
        _enabled = enabled;
        return this;
    }

    public TabItemBuilder Content(Control content)
    {
        _content = content;
        return this;
    }

    public TabItemBuilder ContentFactory(Func<Control> factory)
    {
        _contentFactory = factory;
        return this;
    }

    public TabItemBuilder HeaderTemplate(Func<TabItem, Control> template)
    {
        _headerTemplate = template;
        return this;
    }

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
