namespace Darkraise.Win32UI.Controls.Tabs;

public sealed class TabClosingEventArgs : EventArgs
{
    public TabItem Tab { get; init; } = default!;
    public int Index { get; init; }
    public bool Cancel { get; set; }
}
