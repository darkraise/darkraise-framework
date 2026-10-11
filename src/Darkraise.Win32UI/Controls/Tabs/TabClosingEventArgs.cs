namespace Darkraise.Win32UI.Controls.Tabs;

/// <summary>Raised before a tab closes; set <see cref="Cancel"/> to keep it open.</summary>
public sealed class TabClosingEventArgs : EventArgs
{
    public TabItem Tab { get; init; } = default!;
    public int Index { get; init; }
    public bool Cancel { get; set; }
}
