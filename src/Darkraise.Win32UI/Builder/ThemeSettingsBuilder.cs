namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>Fluent builder for <see cref="ThemeSettings"/> — the theme-axis form wired to the ThemeManager.</summary>
public class ThemeSettingsBuilder : ViewBuilder<ThemeSettings, ThemeSettingsBuilder>
{
    public ThemeSettingsBuilder()
        : base(new ThemeSettings()) { }

    /// <summary>Sets exactly which theme axes are shown.</summary>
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

    /// <summary>Removes the given axes from the form.</summary>
    public ThemeSettingsBuilder HideAxis(params ThemeAxis[] axes)
    {
        Control.HideAxis(axes);
        return this;
    }

    /// <summary>Adds the given axes back to the form.</summary>
    public ThemeSettingsBuilder ShowAxis(params ThemeAxis[] axes)
    {
        Control.ShowAxis(axes);
        return this;
    }

    /// <summary>Sets the default editor (Slider or Segmented) for the discrete axes (Density / Radius).</summary>
    public ThemeSettingsBuilder DiscreteEditor(AxisEditor editor)
    {
        Control.DiscreteEditor = editor;
        return this;
    }

    /// <summary>Overrides the editor for a single discrete axis, taking precedence over the global default.</summary>
    public ThemeSettingsBuilder DiscreteEditor(ThemeAxis axis, AxisEditor editor)
    {
        Control.SetAxisEditor(axis, editor);
        return this;
    }

    /// <summary>Sets the visual variant for the form's segmented controls (Mode, Background, segmented axes).</summary>
    public ThemeSettingsBuilder SegmentedVariant(SegmentedVariant variant)
    {
        Control.SegmentedVariant = variant;
        return this;
    }

    /// <summary>Explicitly opts the "Window" section's <see cref="Divider"/> in or out of the SurfaceOverlay-safe stroke. Unset, the form resolves this from its host surface (a popover-hosted form escalates automatically) — set it only for hosts the parent-chain walk cannot see.</summary>
    public ThemeSettingsBuilder OnOverlay(bool value = true)
    {
        Control.OnOverlay = value;
        return this;
    }
}
