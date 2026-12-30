using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Browser.Views;

internal static class Menus
{
    public static MenuItem Item(string text, IconKind? icon, Action act, bool isEnabled = true, string? shortcut = null) =>
        new()
        {
            Text = text,
            Icon = icon,
            IsEnabled = isEnabled,
            ShortcutText = shortcut,
            Command = new RelayCommand(act),
        };
}
