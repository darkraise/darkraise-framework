namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Keyboard chord: one <see cref="Kbd"/> per key (shared doc §2.6 / contradiction ruling #5),
/// with optional subtle "+" separators for shortcut-list rows.
/// </summary>
public static class KbdChord
{
    public static Control Build(bool plusSeparators, params string[] keys)
    {
        var children = new List<Control>();
        for (int i = 0; i < keys.Length; i++)
        {
            if (i > 0 && plusSeparators)
                children.Add(View.Label("+").FontSize(FontSize.Caption).Color(ThemeColor.Subtle).Build());
            children.Add(View.Kbd(keys[i], Kbd.KbdSize.Sm));
        }
        return View.HStack([.. children]).Gap(StackGap.Xs).Align(Darkraise.Win32UI.Layout.StackAlign.Center).Build();
    }
}
