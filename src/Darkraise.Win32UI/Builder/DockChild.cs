namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public static class DockChild
{
    public static Control Top(Control child) { DockLayout.SetDockPosition(child, DockPosition.Top); return child; }
    public static Control Bottom(Control child) { DockLayout.SetDockPosition(child, DockPosition.Bottom); return child; }
    public static Control Left(Control child) { DockLayout.SetDockPosition(child, DockPosition.Left); return child; }
    public static Control Right(Control child) { DockLayout.SetDockPosition(child, DockPosition.Right); return child; }
    public static Control Fill(Control child) { DockLayout.SetDockPosition(child, DockPosition.Fill); return child; }
}
