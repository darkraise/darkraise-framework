namespace Darkraise.Win32UI.Controls.CodeLenses;

/// <summary>
/// A clickable annotation drawn on its own row above a code line (reference counts, "run test", etc.).
/// Supplied by an <see cref="ICodeLensProvider"/>. Clicking it runs <see cref="Command"/> if set. Several
/// lenses on the same line share one annotation row, separated by a thin divider.
/// </summary>
public sealed class CodeLens
{
    /// <summary>The 0-based document line the lens annotates (drawn in the reserved row directly above it).</summary>
    public required int Line { get; init; }

    /// <summary>The annotation text, e.g. "3 references" or "run test".</summary>
    public required string Text { get; init; }

    /// <summary>An optional command run when the lens is clicked.</summary>
    public System.Action? Command { get; init; }
}
