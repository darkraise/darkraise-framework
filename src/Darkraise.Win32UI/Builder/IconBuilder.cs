namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="Icon"/>.</summary>
public class IconBuilder : ViewBuilder<Icon, IconBuilder>
{
    public IconBuilder(IconKind kind)
        : base(new Icon { Kind = kind }) { }

    /// <summary>Sets the icon size in pixels.</summary>
    public IconBuilder Size(float s)
    {
        Control.IconSize = s;
        return this;
    }

    /// <summary>Sets the stroke color from the theme palette.</summary>
    public IconBuilder Color(ThemeColor c)
    {
        Control.Color = c;
        return this;
    }

    /// <summary>Sets the stroke thickness.</summary>
    public IconBuilder StrokeThickness(float t)
    {
        Control.StrokeThickness = t;
        return this;
    }
}
