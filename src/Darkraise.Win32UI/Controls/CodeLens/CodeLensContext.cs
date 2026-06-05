namespace Darkraise.Win32UI.Controls.CodeLenses;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>The document an <see cref="ICodeLensProvider"/> is asked to annotate.</summary>
public sealed class CodeLensContext
{
    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads the text of a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }
}
