namespace Darkraise.Win32UI.Controls.CodeActions;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Editing;

/// <summary>The category of a <see cref="CodeAction"/> — drives the glyph shown in the lightbulb menu.</summary>
public enum CodeActionKind
{
    /// <summary>A fix for a diagnostic under the caret (e.g. "add using", "remove unused").</summary>
    QuickFix,

    /// <summary>A refactor that changes structure without fixing a problem (e.g. "extract method").</summary>
    Refactor,

    /// <summary>A source-level action (e.g. "organize imports", "suppress").</summary>
    Source,
}

/// <summary>
/// One action offered by an <see cref="ICodeActionProvider"/> for the caret position (the lightbulb /
/// Ctrl+. menu). Selecting it applies <see cref="Edits"/> as a single undo unit, then runs <see cref="Invoke"/>
/// if set. An action may carry only edits, only a callback, or both.
/// </summary>
public sealed class CodeAction
{
    /// <summary>The menu label, e.g. "Remove unused variable 'x'".</summary>
    public required string Title { get; init; }

    public CodeActionKind Kind { get; init; } = CodeActionKind.QuickFix;

    /// <summary>The edits applied (atomically, bottom-to-top) when this action is chosen.</summary>
    public IReadOnlyList<CodeTextEdit> Edits { get; init; } = [];

    /// <summary>An optional command run after the edits (for actions a host resolves itself).</summary>
    public System.Action? Invoke { get; init; }
}
