using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Browser.Views;

/// <summary>What the browser's window shows: the tabs, the bar with the address, and the page area.</summary>
internal sealed class BrowserView : LPC.DockPanel
{
    public BrowserView() => LastChildFill = true;
}
