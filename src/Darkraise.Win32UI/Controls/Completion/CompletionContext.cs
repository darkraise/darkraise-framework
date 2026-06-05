namespace Darkraise.Win32UI.Controls.Completion;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// The editor state handed to an <see cref="ICompletionProvider"/>: the word prefix being typed, the caret
/// position, the language, and read-only access to the document lines.
/// </summary>
public sealed class CompletionContext
{
    /// <summary>The word characters typed so far before the caret (may be empty for an explicit trigger).</summary>
    public required string Prefix { get; init; }

    public required int Line { get; init; }

    public required int Column { get; init; }

    /// <summary>The full text of the caret's line.</summary>
    public required string LineText { get; init; }

    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads the text of a document line (0-based); the cheap way to scan without materializing all lines.</summary>
    public required Func<int, string> GetLine { get; init; }
}
