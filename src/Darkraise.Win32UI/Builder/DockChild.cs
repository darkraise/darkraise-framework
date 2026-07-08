namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Assigns dock positions to children of a <see cref="DockLayout"/>; each method returns the child.</summary>
public class DockChild(DockLayout layout)
{
    /// <summary>Docks the child to the top edge.</summary>
    public Control Top(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Top);
        return child;
    }

    /// <summary>Docks the child to the bottom edge.</summary>
    public Control Bottom(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Bottom);
        return child;
    }

    /// <summary>Docks the child to the left edge.</summary>
    public Control Left(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Left);
        return child;
    }

    /// <summary>Docks the child to the right edge.</summary>
    public Control Right(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Right);
        return child;
    }

    /// <summary>Makes the child fill the remaining space.</summary>
    public Control Fill(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Fill);
        return child;
    }
}
