namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="Panel"/>.</summary>
public class PanelBuilder : ViewBuilder<Panel, PanelBuilder>
{
    public PanelBuilder(params Control[] children)
        : base(new Panel())
    {
        foreach (var child in children)
            Control.Add(child);
    }

    /// <summary>Sets a fixed background color (bypasses the theme-aware surface).</summary>
    public PanelBuilder Background(Graphics.Color c)
    {
        Control.BackgroundColor = c;
        return this;
    }

    /// <summary>Sets the theme-aware surface role (Base, Raised, Overlay, Sunken, Sidebar, Header).</summary>
    public PanelBuilder Surface(SurfaceLevel level)
    {
        Control.Surface = level;
        return this;
    }

    /// <summary>Sets the border color.</summary>
    public PanelBuilder Border(Graphics.Color c)
    {
        Control.BorderColor = c;
        return this;
    }

    /// <summary>Toggles the border on or off.</summary>
    public PanelBuilder ShowBorder(bool show = true)
    {
        Control.ShowBorder = show;
        return this;
    }

    /// <summary>Sets the corner radius in pixels.</summary>
    public PanelBuilder CornerRadius(int r)
    {
        Control.CornerRadius = r;
        return this;
    }

    /// <summary>Sets the layout manager arranging the children.</summary>
    public PanelBuilder Layout(ILayoutManager layout)
    {
        Control.Layout = layout;
        return this;
    }
}
