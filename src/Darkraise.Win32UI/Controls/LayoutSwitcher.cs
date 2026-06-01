namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Runtime layout selector — mirrors the web template's
/// <c>&lt;LayoutSwitcher&gt;</c>. Renders a row of buttons (Sidebar /
/// TopNav / Stacked / Split) that swap the active route layout. The
/// actual layout swap is application-side: the switcher fires
/// <see cref="LayoutChanged"/> with the chosen variant.
/// </summary>
public class LayoutSwitcher : Panel
{
    public enum LayoutVariant
    {
        Sidebar,
        TopNav,
        Stacked,
        Split,
    }

    public LayoutSwitcher()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, 4) { Align = StackAlign.Center };
        foreach (var v in System.Enum.GetValues<LayoutVariant>())
        {
            var btn = new Button { Text = v.ToString(), Variant = ButtonVariant.Outline };
            var capture = v;
            btn.Click += () =>
            {
                Current = capture;
                LayoutChanged?.Invoke(capture);
            };
            Add(btn);
        }
    }

    public LayoutVariant Current { get; private set; } = LayoutVariant.Sidebar;
    public event System.Action<LayoutVariant>? LayoutChanged;
}
