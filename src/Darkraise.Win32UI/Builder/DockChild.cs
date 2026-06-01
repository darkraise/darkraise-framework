namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class DockChild(DockLayout layout)
{
    public Control Top(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Top);
        return child;
    }

    public Control Bottom(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Bottom);
        return child;
    }

    public Control Left(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Left);
        return child;
    }

    public Control Right(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Right);
        return child;
    }

    public Control Fill(Control child)
    {
        layout.SetDockPosition(child, DockPosition.Fill);
        return child;
    }
}
