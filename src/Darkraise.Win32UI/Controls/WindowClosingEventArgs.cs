namespace Darkraise.Win32UI.Controls;

using Darkraise.Dialogs;

/// <summary>
/// Describes a close a <see cref="Window"/> is about to perform. Set <see cref="Cancel"/> in a
/// <see cref="Window.Closing"/> handler to veto it and leave the window open.
/// </summary>
public class WindowClosingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
}

/// <summary>
/// A <see cref="Window.Closing"/> raise from a dialog, carrying the result the close is attempting.
/// A handler typed against the base sees only <see cref="WindowClosingEventArgs.Cancel"/>; a
/// dialog-aware handler pattern-matches for <see cref="Result"/>. There is still exactly one
/// <see cref="Window.Closing"/> event on the object — a subclass contributes richer args to it
/// rather than declaring a second event, which would shadow the inherited one.
/// </summary>
public class DialogClosingEventArgs(DialogResult result) : WindowClosingEventArgs
{
    /// <summary>The result this close would complete with if no handler vetoes it.</summary>
    public DialogResult Result { get; } = result;
}
