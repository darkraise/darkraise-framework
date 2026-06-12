namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class ScrollViewerBuilder : ViewBuilder<ScrollViewer, ScrollViewerBuilder>
{
    public ScrollViewerBuilder(Control child)
        : base(new ScrollViewer())
    {
        Control.Add(child);
    }

    public ScrollViewerBuilder Horizontal(bool h = true)
    {
        Control.HorizontalScrollEnabled = h;
        return this;
    }

    public ScrollViewerBuilder Vertical(bool v = true)
    {
        Control.VerticalScrollEnabled = v;
        return this;
    }
}
