namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Theme-axis switcher — mirrors the web template's
/// <c>theme/theme-switcher</c>. A panel of dropdowns exposing every
/// axis (Mode / Accent / Surface / Density / Elevation / Radius /
/// BackgroundStyle) so end users can flip the active theme live.
/// </summary>
public class ThemeSwitcher : Panel
{
    public ThemeSwitcher()
    {
        Surface = SurfaceLevel.Raised;
        ShowBorder = true;
        CornerRadius = 8;
        Padding = new Padding(16);
        Layout = new StackLayout(Orientation.Vertical, 12);

        AddRow("Mode", new[] { "Light", "Dark" }, ThemeManager.Theme == AppTheme.Dark ? 1 : 0,
            idx => ThemeManager.SetTheme(idx == 1 ? AppTheme.Dark : AppTheme.Light));

        var accents = System.Enum.GetNames<AccentPreset>();
        AddRow("Accent", accents, System.Array.IndexOf(accents, ThemeManager.Accent.ToString()),
            idx => ThemeManager.SetAccent((AccentPreset)idx));

        var densities = System.Enum.GetNames<Density>();
        AddRow("Density", densities, System.Array.IndexOf(densities, ThemeManager.Density.ToString()),
            idx => ThemeManager.SetDensity((Density)idx));

        var elevations = System.Enum.GetNames<Elevation>();
        AddRow("Elevation", elevations, System.Array.IndexOf(elevations, ThemeManager.Elevation.ToString()),
            idx => ThemeManager.SetElevation((Elevation)idx));

        var radii = System.Enum.GetNames<Radius>();
        AddRow("Radius", radii, System.Array.IndexOf(radii, ThemeManager.RadiusAxis.ToString()),
            idx => ThemeManager.SetRadius((Radius)idx));

        var bgs = System.Enum.GetNames<BackgroundStyle>();
        AddRow("Background", bgs, System.Array.IndexOf(bgs, ThemeManager.BackgroundStyle.ToString()),
            idx => ThemeManager.SetBackgroundStyle((BackgroundStyle)idx));
    }

    private void AddRow(string label, string[] options, int selected, System.Action<int> onChange)
    {
        var row = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, 12) { Align = StackAlign.Center },
            Padding = new Padding(0),
        };
        row.Add(new Label { Text = label, Width = 80 });
        var cbx = new ComboBox { Width = 160 };
        cbx.Items.AddRange(options);
        if (selected >= 0) cbx.SelectedIndex = selected;
        cbx.SelectionChanged += idx => { if (idx >= 0) onChange(idx); };
        row.Add(cbx);
        Add(row);
    }
}
