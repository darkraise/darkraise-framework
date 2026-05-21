namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Horizontal row of <see cref="Toggle"/> buttons — mirrors the web
/// template's <c>&lt;ToggleGroup&gt;</c>. Supports single-select (radio-
/// like) or multi-select modes.
/// </summary>
public class ToggleGroup : Panel
{
    public ToggleGroup()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 4);
    }

    /// <summary>When true, toggling one turns off the others.</summary>
    public bool SingleSelect { get; set; }

    public ToggleGroup AddOption(string label, bool startOn = false)
    {
        var t = new Toggle { Text = label, IsOn = startOn };
        t.Toggled += isOn =>
        {
            if (SingleSelect && isOn)
            {
                foreach (var c in Children)
                    if (c is Toggle other && !ReferenceEquals(other, t))
                        other.IsOn = false;
            }
        };
        Add(t);
        return this;
    }
}
