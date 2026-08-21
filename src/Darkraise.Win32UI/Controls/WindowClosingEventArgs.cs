namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Describes a close a <see cref="Window"/> is about to perform. Set <see cref="Cancel"/> in a
/// <see cref="Window.Closing"/> handler to veto it and leave the window open.
/// </summary>
public sealed class WindowClosingEventArgs
{
    public bool Cancel { get; set; }
}
