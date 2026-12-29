namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// One line of status for a dialog footer (<see cref="WindowDialog.FooterStatus"/>): a semantic icon, then muted text
/// that trims with an ellipsis to the width it is given.
/// </summary>
public static class StatusLine
{
    private const int IconSize = 16;

    public static Control Create(IconKind icon, ThemeColor color, string text)
    {
        var line = new Panel { Layout = new DockLayout() };
        var dock = (DockLayout)line.Layout!;
        var glyph = new Icon
        {
            Kind = icon,
            IconSize = IconSize,
            Width = IconSize,
            Color = color,
        };
        dock.SetDockPosition(glyph, DockPosition.Left);
        line.Add(glyph);
        var gap = new Panel();
        gap.BindTokens(t => gap.Width = t.SpacingSm);
        dock.SetDockPosition(gap, DockPosition.Left);
        line.Add(gap);
        // The label fills what the icon leaves, so a long status trims rather than pushing the buttons.
        var label = new Label
        {
            Text = text,
            TextColor = ThemeColor.Muted,
            Wrap = false,
            VAlign = 1,
        };
        dock.SetDockPosition(label, DockPosition.Fill);
        line.Add(label);
        return line;
    }
}
