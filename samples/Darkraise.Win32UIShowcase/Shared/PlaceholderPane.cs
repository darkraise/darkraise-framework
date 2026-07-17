namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Canonical empty state (shared doc §2.5 / contradiction ruling #6): centered icon +
/// one line + optional hint + optional secondary action.
/// </summary>
public static class PlaceholderPane
{
    public static Control Build(IconKind icon, string line, string? hint = null, Button? action = null)
    {
        var children = new List<Control>
        {
            View.Icon(icon).Size(32).Color(ThemeColor.Muted).Build(),
            View.Label(line).Muted().Build(),
        };
        if (hint is not null)
            children.Add(View.Label(hint).FontSize(FontSize.Sm).Color(ThemeColor.Subtle).Build());
        if (action is not null)
            children.Add(action);

        var stack = View.VStack([.. children]).Gap(StackGap.Sm).Align(StackAlign.Center).Build();
        return View.Center(stack).Build();
    }
}
