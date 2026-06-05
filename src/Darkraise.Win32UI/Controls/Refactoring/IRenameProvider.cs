namespace Darkraise.Win32UI.Controls.Refactoring;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Editing;

/// <summary>
/// Resolves the edit locations for an F2 rename. A host with semantic information returns the exact edits;
/// when no provider returns a result the editor falls back to replacing every whole-word occurrence of the
/// identifier in the document. The first provider to return a non-null list wins.
/// </summary>
public interface IRenameProvider
{
    /// <summary>The edits that rename <see cref="RenameContext.Identifier"/> to <paramref name="newName"/>,
    /// or <c>null</c> to defer to the next provider (and ultimately the built-in whole-word fallback).</summary>
    IReadOnlyList<CodeTextEdit>? GetRenameEdits(RenameContext context, string newName);
}
