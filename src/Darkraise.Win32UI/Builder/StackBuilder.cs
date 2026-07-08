namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for a <see cref="Panel"/> using a <see cref="StackLayout"/>.</summary>
public class StackBuilder : ViewBuilder<Panel, StackBuilder>
{
    public StackBuilder(Orientation orientation, params Control[] children)
        : base(new Panel { Layout = new StackLayout(orientation) })
    {
        foreach (var child in children)
            Control.Add(child);
    }

    public StackBuilder(Orientation orientation, int spacing, params Control[] children)
        : base(new Panel { Layout = new StackLayout(orientation, spacing) })
    {
        foreach (var child in children)
            Control.Add(child);
    }

    /// <summary>Sets a fixed background color.</summary>
    public StackBuilder Background(Graphics.Color c)
    {
        Control.BackgroundColor = c;
        return this;
    }

    /// <summary>Sets the border color.</summary>
    public StackBuilder Border(Graphics.Color c)
    {
        Control.BorderColor = c;
        return this;
    }

    /// <summary>Sets the corner radius in pixels.</summary>
    public StackBuilder CornerRadius(int r)
    {
        Control.CornerRadius = r;
        return this;
    }
}
