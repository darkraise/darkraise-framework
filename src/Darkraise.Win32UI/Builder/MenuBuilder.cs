namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class MenuBuilder : ViewBuilder<Menu, MenuBuilder>
{
    public MenuBuilder(params MenuItem[] items)
        : base(new Menu())
    {
        Control.Items.AddRange(items);
    }
}
