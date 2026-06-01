namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class IconBuilder : ViewBuilder<Icon, IconBuilder>
{
    public IconBuilder(IconKind kind)
        : base(new Icon { Kind = kind }) { }

    public IconBuilder Size(float s)
    {
        Control.IconSize = s;
        return this;
    }

    public IconBuilder Color(ThemeColor c)
    {
        Control.Color = c;
        return this;
    }

    public IconBuilder StrokeThickness(float t)
    {
        Control.StrokeThickness = t;
        return this;
    }
}
