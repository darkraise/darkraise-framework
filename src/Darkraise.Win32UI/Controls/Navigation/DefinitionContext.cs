namespace Darkraise.Win32UI.Controls.Navigation;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>The document and position handed to an <see cref="IDefinitionProvider"/>.</summary>
public sealed class DefinitionContext
{
    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads a document line (0-based).</summary>
    public required Func<int, string> GetLine { get; init; }

    /// <summary>The 0-based line of the position asked about.</summary>
    public required int Line { get; init; }

    /// <summary>The 0-based character column of the position asked about.</summary>
    public required int Column { get; init; }
}
