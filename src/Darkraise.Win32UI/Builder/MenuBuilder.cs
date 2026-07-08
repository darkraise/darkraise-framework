namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="Menu"/> — a horizontal menu bar.</summary>
public class MenuBuilder : ViewBuilder<Menu, MenuBuilder>
{
    public MenuBuilder(params MenuItem[] items)
        : base(new Menu())
    {
        Control.Items.AddRange(items);
    }
}
