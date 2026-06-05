namespace Darkraise.Win32UI.Controls.Refactoring;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>The identifier being renamed, handed to an <see cref="IRenameProvider"/>.</summary>
public sealed class RenameContext
{
    public required int Line { get; init; }

    public required int Column { get; init; }

    /// <summary>The identifier under the caret (the old name).</summary>
    public required string Identifier { get; init; }

    public required string LineText { get; init; }

    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads the text of a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }
}
