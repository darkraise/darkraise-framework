namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ScrollViewer"/>.</summary>
public class ScrollViewerBuilder : ViewBuilder<ScrollViewer, ScrollViewerBuilder>
{
    public ScrollViewerBuilder(Control child)
        : base(new ScrollViewer())
    {
        Control.Add(child);
    }

    /// <summary>Enables horizontal scrolling.</summary>
    public ScrollViewerBuilder Horizontal(bool h = true)
    {
        Control.HorizontalScrollEnabled = h;
        return this;
    }

    /// <summary>Enables vertical scrolling.</summary>
    public ScrollViewerBuilder Vertical(bool v = true)
    {
        Control.VerticalScrollEnabled = v;
        return this;
    }
}
