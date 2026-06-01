namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class PopoverBuilder : ViewBuilder<Popover, PopoverBuilder>
{
    public PopoverBuilder()
        : base(new Popover()) { }

    public PopoverBuilder Target(Control target)
    {
        Control.Target = target;
        return this;
    }

    public PopoverBuilder Placement(PopoverPlacement p)
    {
        Control.Placement = p;
        return this;
    }

    public PopoverBuilder Offset(int px)
    {
        Control.Offset = px;
        return this;
    }

    public PopoverBuilder Text(string text)
    {
        Control.Text = text;
        return this;
    }

    public PopoverBuilder Content(Control content)
    {
        Control.Content = content;
        return this;
    }

    public PopoverBuilder ContentPadding(int padding)
    {
        Control.ContentPadding = padding;
        return this;
    }

    public PopoverBuilder OnOpened(Action action)
    {
        Control.Opened += action;
        return this;
    }

    public PopoverBuilder OnClosed(Action action)
    {
        Control.Closed += action;
        return this;
    }
}
