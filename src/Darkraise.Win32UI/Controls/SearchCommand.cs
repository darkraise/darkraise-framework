namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Header search bar that opens a <see cref="Command"/> palette on
/// click — mirrors the web template's <c>&lt;SearchCommand&gt;</c>.
/// Composed of a small button (icon + "Search…" label) plus the
/// modal palette that opens on click.
/// </summary>
public class SearchCommand : Panel
{
    public SearchCommand()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 8) { Align = StackAlign.Center };

        _trigger = new Button
        {
            Text = "Search…",
            Variant = ButtonVariant.Outline,
            Width = 200,
        };
        _trigger.Click += () => Palette.IsOpen = true;
        Add(_trigger);
    }

    private readonly Button _trigger;
    public Command Palette { get; } = new();
}
