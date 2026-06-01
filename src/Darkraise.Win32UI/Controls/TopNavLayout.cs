namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Header bar + main-content composite layout — mirrors the web
/// template's <c>&lt;TopNavLayout&gt;</c>. Top navigation row stretches
/// across the full width; main route content fills the remainder
/// vertically.
/// </summary>
public class TopNavLayout : ContainerControl
{
    public TopNavLayout()
    {
        UsesBoxModel = true;
    }

    private const int HeaderHeight = 56;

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
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            Content.ArrangeOverride(new Rectangle(0, HeaderHeight, bounds.Width, bounds.Height - HeaderHeight));
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : available.Height);
}
