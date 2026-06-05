namespace Darkraise.Win32UI.Controls.InlayHints;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>The line range an <see cref="IInlayHintProvider"/> is asked to annotate (the visible window).</summary>
public sealed class InlayHintContext
{
    /// <summary>First document line in range (0-based, inclusive).</summary>
    public required int FirstLine { get; init; }

    /// <summary>Last document line in range (0-based, inclusive).</summary>
    public required int LastLine { get; init; }

    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads the text of a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }
}
