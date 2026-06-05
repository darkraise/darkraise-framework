namespace Darkraise.Win32UI.Controls.CodeActions;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;

/// <summary>
/// The editor state handed to an <see cref="ICodeActionProvider"/>: the caret position (or selection), the
/// language, the diagnostics overlapping the caret's line, and read-only access to the document.
/// </summary>
public sealed class CodeActionContext
{
    public required int Line { get; init; }

    public required int Column { get; init; }

    /// <summary>The full text of the caret's line.</summary>
    public required string LineText { get; init; }

    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads the text of a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }

    /// <summary>The diagnostics whose span covers the caret (most relevant to a quick fix), may be empty.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    public bool HasSelection { get; init; }

    public int SelectionStartLine { get; init; }

    public int SelectionStartColumn { get; init; }

    public int SelectionEndLine { get; init; }

    public int SelectionEndColumn { get; init; }
}
