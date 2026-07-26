namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="StatusBar"/>.</summary>
public class StatusBarBuilder : ViewBuilder<StatusBar, StatusBarBuilder>
{
    public StatusBarBuilder(string message = "")
        : base(new StatusBar { Message = message }) { }

    /// <summary>Sets the leading status message. Blank resets to the resting message.</summary>
    public StatusBarBuilder Message(string message)
    {
        Control.Message = message;
        return this;
    }

    /// <summary>Puts rich content in the flexible leading zone, in place of the plain message.</summary>
    public StatusBarBuilder Leading(Control leading)
    {
        Control.Leading = leading;
        return this;
    }

    /// <summary>Appends a trailing cell.</summary>
    public StatusBarBuilder Cell(Control cell)
    {
        Control.AddCell(cell);
        return this;
    }

    /// <summary>Appends a plain muted text cell.</summary>
    public StatusBarBuilder TextCell(string text) => Cell(StatusBar.TextCell(text));

    /// <summary>Appends a mono-face cell, for values whose width would otherwise jitter.</summary>
    public StatusBarBuilder MonoCell(string text) => Cell(StatusBar.MonoCell(text));
}
