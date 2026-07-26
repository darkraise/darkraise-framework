namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Shared fluent surface for <see cref="Drawer"/> and its <see cref="Sheet"/> subclass. Generic over the
/// concrete control so <see cref="ViewBuilder{TControl, TBuilder}.Build"/> keeps the precise type — a
/// Sheet builder returns a Sheet, not the base Drawer.
/// </summary>
public abstract class DrawerBuilderBase<TControl, TBuilder> : ViewBuilder<TControl, TBuilder>
    where TControl : Drawer
    where TBuilder : DrawerBuilderBase<TControl, TBuilder>
{
    protected DrawerBuilderBase(TControl control)
        : base(control) { }

    /// <summary>Sets the panel's body content.</summary>
    public TBuilder Content(Control content)
    {
        Control.Content = content;
        return (TBuilder)this;
    }

    /// <summary>Sets the parent edge the panel slides in from.</summary>
    public TBuilder Side(Drawer.DrawerSide side)
    {
        Control.Side = side;
        return (TBuilder)this;
    }

    /// <summary>Sets the panel's size along its slide axis (width when edge-docked, height when bottom/top).</summary>
    public TBuilder Extent(int px)
    {
        Control.Extent = px;
        return (TBuilder)this;
    }

    /// <summary>Sets whether clicking the backdrop or pressing Escape closes the panel.</summary>
    public TBuilder Dismissible(bool dismissible = true)
    {
        Control.Dismissible = dismissible;
        return (TBuilder)this;
    }

    /// <summary>Shows or hides the close button in the header row.</summary>
    public TBuilder ShowCloseButton(bool show = true)
    {
        Control.ShowCloseButton = show;
        return (TBuilder)this;
    }

    /// <summary>Shows or hides the drag handle (the grabber a Sheet shows by default).</summary>
    public TBuilder ShowDragHandle(bool show = true)
    {
        Control.ShowDragHandle = show;
        return (TBuilder)this;
    }

    /// <summary>Wraps the body in a scroll viewer so long content scrolls inside the panel.</summary>
    public TBuilder ScrollBody(bool scroll = true)
    {
        Control.ScrollBody = scroll;
        return (TBuilder)this;
    }

    /// <summary>Sets the pinned header above the body (shares its row with the close button).</summary>
    public TBuilder Header(Control header)
    {
        Control.Header = header;
        return (TBuilder)this;
    }

    /// <summary>Sets the pinned footer below the body.</summary>
    public TBuilder Footer(Control footer)
    {
        Control.Footer = footer;
        return (TBuilder)this;
    }

    /// <summary>Sets the backdrop blur radius in pixels (0 disables the blur).</summary>
    public TBuilder BackdropBlur(float radius)
    {
        Control.BackdropBlur = radius;
        return (TBuilder)this;
    }

    /// <summary>Overrides the enter (slide-in) animation duration.</summary>
    public TBuilder OpenDuration(TimeSpan duration)
    {
        Control.OpenDuration = duration;
        return (TBuilder)this;
    }

    /// <summary>Overrides the exit (slide-out) animation duration.</summary>
    public TBuilder CloseDuration(TimeSpan duration)
    {
        Control.CloseDuration = duration;
        return (TBuilder)this;
    }
}

/// <summary>Fluent builder for <see cref="Drawer"/>, the edge-anchored sliding panel.</summary>
public class DrawerBuilder : DrawerBuilderBase<Drawer, DrawerBuilder>
{
    /// <summary>Creates a builder for an empty right-side drawer.</summary>
    public DrawerBuilder()
        : base(new Drawer()) { }
}

/// <summary>Fluent builder for <see cref="Sheet"/>, the bottom-anchored drawer variant.</summary>
public class SheetBuilder : DrawerBuilderBase<Sheet, SheetBuilder>
{
    /// <summary>Creates a builder for an empty bottom sheet.</summary>
    public SheetBuilder()
        : base(new Sheet()) { }
}
