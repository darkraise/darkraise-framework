namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Sidebar + main-content composite layout — mirrors the web template's
/// <c>&lt;SidebarLayout&gt;</c>. Renders a vertical navigation rail on
/// the left (collapsible to icon-only width) and the main route content
/// on the right.
/// </summary>
public class SidebarLayout : ContainerControl
{
    public SidebarLayout()
    {
        UsesBoxModel = true;
    }

    private const int ExpandedSidebarWidth = 240;
    private const int CollapsedSidebarWidth = 64;

    /// <summary>When true, the sidebar collapses to an icon-only rail.</summary>
    public bool Collapsed { get; set; }

    private Control? _sidebar;
    public Control? Sidebar
    {
        get => _sidebar;
        set
        {
            if (_sidebar is not null)
                Remove(_sidebar);
            _sidebar = value;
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
        int sidebarW = Collapsed ? CollapsedSidebarWidth : ExpandedSidebarWidth;
        if (Sidebar is not null)
        {
            Sidebar.IsVisualNode = true;
            Sidebar.ArrangeOverride(new Rectangle(0, 0, sidebarW, bounds.Height));
        }
        if (Content is not null)
        {
            Content.IsVisualNode = true;
            Content.ArrangeOverride(new Rectangle(sidebarW, 0, bounds.Width - sidebarW, bounds.Height));
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : available.Width, HasExplicitHeight ? Height : available.Height);
}
