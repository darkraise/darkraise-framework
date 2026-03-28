using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ThemingView : ViewBase<ThemingViewModel>
{
    protected override Control BuildView(ThemingViewModel vm)
    {
        var t = ThemeManager.Current;

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                // Section: Theme
                Card(
                    View.Label("Theme").FontSize(FontSize.Lg).Bold(),
                    View.Label("Switch between Light and Dark themes.").Muted(),
                    View.Spacer(4),
                    View.Stack(Orientation.Horizontal, 8,
                        View.Button("Light").Variant(ButtonVariant.Outline)
                            .OnClick(() => ThemeManager.SetTheme(AppTheme.Light)),
                        View.Button("Dark").Variant(ButtonVariant.Outline)
                            .OnClick(() => ThemeManager.SetTheme(AppTheme.Dark))
                    )
                ),

                // Section: Accent Colors
                Card(
                    View.Label("Accent Colors").FontSize(FontSize.Lg).Bold(),
                    View.Label("Choose a preset accent color for the primary palette.").Muted(),
                    View.Spacer(4),
                    View.Flow(8, 8,
                        AccentButton("Blue", AccentPreset.Blue),
                        AccentButton("Red", AccentPreset.Red),
                        AccentButton("Orange", AccentPreset.Orange),
                        AccentButton("Amber", AccentPreset.Amber),
                        AccentButton("Yellow", AccentPreset.Yellow),
                        AccentButton("Lime", AccentPreset.Lime),
                        AccentButton("Green", AccentPreset.Green),
                        AccentButton("Teal", AccentPreset.Teal),
                        AccentButton("Cyan", AccentPreset.Cyan),
                        AccentButton("Indigo", AccentPreset.Indigo),
                        AccentButton("Violet", AccentPreset.Violet),
                        AccentButton("Purple", AccentPreset.Purple),
                        AccentButton("Pink", AccentPreset.Pink),
                        AccentButton("Rose", AccentPreset.Rose)
                    )
                ),

                // Section: Surface Palettes
                Card(
                    View.Label("Surface Palettes").FontSize(FontSize.Lg).Bold(),
                    View.Label("Surface palettes control background and border tones.").Muted(),
                    View.Spacer(4),
                    View.Flow(8, 8,
                        SurfaceButton("Neutral", SurfacePalette.Neutral),
                        SurfaceButton("Slate", SurfacePalette.Slate),
                        SurfaceButton("Stone", SurfacePalette.Stone),
                        SurfaceButton("Sand", SurfacePalette.Sand),
                        SurfaceButton("Olive", SurfacePalette.Olive),
                        SurfaceButton("Mauve", SurfacePalette.Mauve),
                        SurfaceButton("Ocean", SurfacePalette.Ocean)
                    )
                ),

                // Section: Color Tokens Preview
                Card(
                    View.Label("Current Token Preview").FontSize(FontSize.Lg).Bold(),
                    View.Spacer(4),
                    View.Stack(Orientation.Vertical, 4,
                        View.Label("Primary text color").Color(ThemeColor.Primary),
                        View.Label("Destructive text color").Color(ThemeColor.Destructive),
                        View.Label("Success text color").Color(ThemeColor.Success),
                        View.Label("Warning text color").Color(ThemeColor.Warning),
                        View.Label("Muted text color").Color(ThemeColor.Muted),
                        View.Label("Subtle text color").Color(ThemeColor.Subtle)
                    )
                ),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    /// <summary>
    /// Creates a card-like panel with Surface1 background, border, and rounded corners.
    /// </summary>
    private static Control Card(params Control[] children) =>
        View.Card(children);

    private static Control AccentButton(string name, AccentPreset preset)
    {
        var colors = AccentColor.BuildColorSet(AccentColor.GetBaseColor(preset));
        var btn = View.Button(name)
            .OnClick(() => ThemeManager.SetAccent(preset))
            .Build();
        btn.CustomColors = colors;
        return btn;
    }

    private static Control SurfaceButton(string name, SurfacePalette palette)
    {
        var surface = ThemeManager.GetSurfaceTokens(ThemeManager.Theme, palette);
        var colors = new ColorSet(
            surface.Surface1,
            surface.Surface2,
            surface.Surface3,
            surface.Foreground);
        var btn = View.Button(name)
            .OnClick(() => ThemeManager.SetSurface(palette))
            .Build();
        btn.CustomColors = colors;
        return btn;
    }
}
