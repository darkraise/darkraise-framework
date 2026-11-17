namespace Darkraise.Win32UI.Controls.Completion;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;

/// <summary>The token under the pointer, handed to an <see cref="IHoverProvider"/>.</summary>
public sealed class HoverContext
{
    public required int Line { get; init; }

    public required int Column { get; init; }

    /// <summary>The identifier word under the pointer (empty when the pointer isn't over a word).</summary>
    public required string Word { get; init; }

    public required string LineText { get; init; }

    public required CodeLanguage Language { get; init; }

    public required int LineCount { get; init; }

    /// <summary>Reads a document line (0-based), so a provider can look beyond the hovered line.</summary>
    public required Func<int, string> GetLine { get; init; }
}

/// <summary>Information shown in the hover tooltip for a symbol.</summary>
public sealed class HoverInfo
{
    /// <summary>Optional bold heading (e.g. a signature) shown above the body.</summary>
    public string? Title { get; init; }

    /// <summary>The tooltip body text (may contain newlines).</summary>
    public required string Content { get; init; }

    /// <summary>
    /// Draws <see cref="Content"/> in the UI font rather than the code font, each <c>**…**</c> span bold,
    /// for prose such as a symbol's documentation. The title stays in the code font.
    /// </summary>
    public bool ProseContent { get; init; }

    /// <summary>
    /// Set for a diagnostic's card: its border takes the severity's colour (error destructive, warning
    /// warning) and its body is drawn in the foreground colour rather than muted.
    /// </summary>
    public DiagnosticSeverity? Severity { get; init; }
}

/// <summary>
/// Supplies hover tooltip content for the symbol under the pointer when it dwells over a word in a
/// <see cref="CodeDisplay"/>. The first provider to return non-null wins.
/// </summary>
public interface IHoverProvider
{
    HoverInfo? GetHover(HoverContext context);
}
