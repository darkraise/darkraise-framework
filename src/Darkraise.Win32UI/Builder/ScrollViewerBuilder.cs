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

    public ScrollViewerBuilder ScrollbarSize(int width, int margin = 3)
    {
        Control.ScrollbarWidth = width;
        Control.ScrollbarMargin = margin;
        return this;
    }

    public ScrollViewerBuilder MinThumbHeight(int h)
    {
        Control.ScrollbarMinThumbHeight = h;
        return this;
    }
}
