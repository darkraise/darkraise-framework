namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Footer row construction shared by the dialog types, so one button vocabulary serves both rather
/// than each consumer growing its own helper. Spacing and padding come from the host's footer band,
/// which differs per dialog type; only the row itself is shared.
/// </summary>
public static class DialogFooter
{
    /// <summary>A right-aligned row of footer buttons, in the order given.</summary>
    public static Panel Right(params Control[] buttons)
    {
        // Same token WindowDialog.ButtonSpacing resolves to; Control.Tokens is instance-only, and
        // this builder is static because neither dialog type owns it.
        var row = new Panel
        {
            Layout = new StackLayout(Orientation.Horizontal, ThemeManager.Current.SpacingSm) { Justify = StackJustify.End },
        };
        foreach (var button in buttons)
            row.Add(button);
        return row;
    }
}
