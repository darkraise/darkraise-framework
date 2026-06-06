namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Stub color picker — mirrors the web template's <c>&lt;ColorPicker&gt;</c>.
/// First-cut: a 17-swatch grid sampling the accent palette + 4 default
/// neutrals. Selecting a swatch raises <see cref="ColorPicked"/>.
/// </summary>
/// <remarks>
/// A full HSV wheel + RGB sliders + hex input is a substantial control
/// in its own right. This palette-grid stub is sufficient for "pick a
/// theme accent" UIs (which is the most common usage in dashboard apps);
/// the full color picker lands in a dedicated commit.
/// </remarks>
public class ColorPicker : Panel
{
    public ColorPicker()
    {
        Padding = new Padding(8);
        // Use the existing Grid primitive for a 4-column swatch grid.
        Layout = new StackLayout(Orientation.Horizontal, 6) { Align = StackAlign.Center };
        BuildSwatches();
    }

    private void BuildSwatches()
    {
        var accents = new[]
        {
            AccentPreset.Red,
            AccentPreset.Orange,
            AccentPreset.Amber,
            AccentPreset.Yellow,
            AccentPreset.Lime,
            AccentPreset.Green,
            AccentPreset.Emerald,
            AccentPreset.Teal,
            AccentPreset.Cyan,
            AccentPreset.Sky,
            AccentPreset.Blue,
            AccentPreset.Indigo,
            AccentPreset.Violet,
            AccentPreset.Purple,
            AccentPreset.Fuchsia,
            AccentPreset.Pink,
            AccentPreset.Rose,
        };
        foreach (var a in accents)
        {
            var color = AccentPalette.Shade(a, 500);
            var swatch = new ColorSwatch { Color = color };
            swatch.Click += () => ColorPicked?.Invoke(color);
            Add(swatch);
        }
    }

    public event System.Action<Color>? ColorPicked;
}

/// <summary>A single 20x20 round colour swatch — used by <see cref="ColorPicker"/>.</summary>
internal class ColorSwatch : Control
{
    public Color Color { get; set; }

    public ColorSwatch()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Color,
            Radius = new CornerRadius(9999),
            BorderColor = ThemeManager.Current.Border,
            BorderWidth = 1f,
        };

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : 20, HasExplicitHeight ? Height : 20);
}
