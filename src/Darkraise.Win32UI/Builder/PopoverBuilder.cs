namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="Popover"/>.</summary>
public class PopoverBuilder : ViewBuilder<Popover, PopoverBuilder>
{
    public PopoverBuilder()
        : base(new Popover()) { }

    /// <summary>Sets the trigger control the popover anchors to (clicking it toggles the popover).</summary>
    public PopoverBuilder Target(Control target)
    {
        Control.Target = target;
        return this;
    }

    /// <summary>Sets the preferred placement (one of 12 positions; auto-flips when out of space).</summary>
    public PopoverBuilder Placement(PopoverPlacement p)
    {
        Control.Placement = p;
        return this;
    }

    /// <summary>Sets the gap between the popover and its target in pixels.</summary>
    public PopoverBuilder Offset(int px)
    {
        Control.Offset = px;
        return this;
    }

    /// <summary>Sets plain text body content (alternative to <see cref="Content"/>).</summary>
    public PopoverBuilder Text(string text)
    {
        Control.Text = text;
        return this;
    }

    /// <summary>Sets an arbitrary control as the popover body.</summary>
    public PopoverBuilder Content(Control content)
    {
        Control.Content = content;
        return this;
    }

    /// <summary>Sets the padding around the body content.</summary>
    public PopoverBuilder ContentPadding(int padding)
    {
        Control.ContentPadding = padding;
        return this;
    }

    /// <summary>Invokes the action when the popover opens.</summary>
    public PopoverBuilder OnOpened(Action action)
    {
        Control.Opened += action;
        return this;
    }

    /// <summary>Invokes the action when the popover closes.</summary>
    public PopoverBuilder OnClosed(Action action)
    {
        Control.Closed += action;
        return this;
    }
}
