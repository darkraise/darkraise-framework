namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class CardBuilder : ViewBuilder<Card, CardBuilder>
{
    public CardBuilder(params Control[] children)
        : base(new Card())
    {
        foreach (var child in children)
            Control.Add(child);
    }

    public CardBuilder Surface(SurfaceLevel level)
    {
        Control.Surface = level;
        return this;
    }

    public CardBuilder CornerRadius(int r)
    {
        Control.CornerRadius = r;
        return this;
    }

    public CardBuilder NoBorder()
    {
        Control.ShowBorder = false;
        return this;
    }

    public CardBuilder Layout(ILayoutManager layout)
    {
        Control.Layout = layout;
        return this;
    }
}
