namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class ThemeSettingsBuilder : ViewBuilder<ThemeSettings, ThemeSettingsBuilder>
{
    public ThemeSettingsBuilder()
        : base(new ThemeSettings()) { }

    public ThemeSettingsBuilder VisibleAxes(ThemeAxis axes)
    {
        Control.VisibleAxes = axes;
        return this;
    }

    /// <summary>Set the semantic width preset (Sm / Md / Lg).</summary>
    public ThemeSettingsBuilder Size(ThemeSettingsSize size)
    {
        Control.Size = size;
        return this;
    }

    public ThemeSettingsBuilder HideAxis(params ThemeAxis[] axes)
    {
        Control.HideAxis(axes);
        return this;
    }

    public ThemeSettingsBuilder ShowAxis(params ThemeAxis[] axes)
    {
        Control.ShowAxis(axes);
        return this;
    }
}
