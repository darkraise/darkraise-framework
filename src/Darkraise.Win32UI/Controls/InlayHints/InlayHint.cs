namespace Darkraise.Win32UI.Controls.InlayHints;

/// <summary>The category of an <see cref="InlayHint"/> — drives its tint.</summary>
public enum InlayHintKind
{
    /// <summary>An inferred type annotation (e.g. ": int" after a var declaration).</summary>
    Type,

    /// <summary>A parameter name at a call site (e.g. "count:" before an argument).</summary>
    Parameter,

    Other,
}

/// <summary>
/// A small annotation drawn inline between tokens (not part of the document text): an inferred type, a
/// parameter name, etc. Supplied by an <see cref="IInlayHintProvider"/> and painted as a muted chip at
/// (<see cref="Line"/>, <see cref="Column"/>) — the column is the raw character index it is inserted before.
/// </summary>
public sealed class InlayHint
{
    public required int Line { get; init; }

    /// <summary>The raw character column the hint is drawn immediately before.</summary>
    public required int Column { get; init; }

    /// <summary>The hint text, e.g. ": int" or "count:".</summary>
    public required string Text { get; init; }

    public InlayHintKind Kind { get; init; } = InlayHintKind.Other;

    /// <summary>Reserve half a character of space before the chip (default true).</summary>
    public bool PaddingLeft { get; init; } = true;

    /// <summary>Reserve half a character of space after the chip (default true).</summary>
    public bool PaddingRight { get; init; } = true;
}
