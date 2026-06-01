namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Header + sub-header (typically tabs) + main content — mirrors the
/// web template's <c>&lt;StackedLayout&gt;</c>. Typical use: settings
/// pages with a top header bar above a row of tabs above the route
/// content.
/// </summary>
public class StackedLayout : ContainerControl
{
    public StackedLayout()
    {
        UsesBoxModel = true;
    }

    private const int HeaderHeight = 56;
    private const int SubHeaderHeight = 40;

    private Control? _header;
    public Control? Header
    {
        get => _header;
        set
        {
            if (_header is not null)
                Remove(_header);
            _header = value;
            if (value is not null)
                Add(value);
        }
    }

    private Control? _subHeader;
    public Control? SubHeader
    {
        get => _subHeader;
        set
        {
            if (_subHeader is not null)
                Remove(_subHeader);
            _subHeader = value;
            if (value is not null)
                Add(value);
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (value is not null)
                Add(value);
        }
    }

    protected override BoxStyle ComputeBoxStyle() => new() { Background = Tokens.SurfaceBase };

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        if (Header is not null)
        {
            Header.IsVisualNode = true;
            Header.ArrangeOverride(new Rectangle(0, 0, bounds.Width, HeaderHeight));
        }
        if (SubHeader is not null)
        {
            SubHeader.IsVisualNode = true;
            SubHeader.ArrangeOverride(new Rectangle(0, HeaderHeight, bounds.Width, SubHeaderHeight));
        }
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            Content.ArrangeOverride(
                new Rectangle(0, HeaderHeight + SubHeaderHeight, bounds.Width, bounds.Height - HeaderHeight - SubHeaderHeight)
            );
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : available.Height);
}
