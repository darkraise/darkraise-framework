namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class PanelBuilder : ViewBuilder<Panel, PanelBuilder>
{
    public PanelBuilder(params Control[] children)
        : base(new Panel())
    {
        foreach (var child in children)
            Control.Add(child);
    }

    public PanelBuilder Background(Graphics.Color c)
    {
        Control.BackgroundColor = c;
        return this;
    }

    public PanelBuilder Surface(SurfaceLevel level)
    {
        Control.Surface = level;
        return this;
    }

    public PanelBuilder Border(Graphics.Color c)
    {
        Control.BorderColor = c;
        return this;
    }

    public PanelBuilder ShowBorder(bool show = true)
    {
        Control.ShowBorder = show;
        return this;
    }

    public PanelBuilder CornerRadius(int r)
    {
        Control.CornerRadius = r;
        return this;
    }

    public PanelBuilder Layout(ILayoutManager layout)
    {
        Control.Layout = layout;
        return this;
    }
}
