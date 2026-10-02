namespace Darkraise.Win32UI.Controls.InlayHints;

using System;

/// <summary>The category of an <see cref="InlayHint"/>.</summary>
public enum InlayHintKind
{
    /// <summary>An inferred type annotation (e.g. ": int" after a var declaration).</summary>
    Type,

    /// <summary>A parameter name at a call site (e.g. "count:" before an argument).</summary>
    Parameter,

    Other,
}

/// <summary>The colour family of a chip. Resolved from the theme at paint time, so a re-theme recolours every chip
/// without asking the providers again.</summary>
public enum InlayHintTone
{
    Default,
    Success,
    Warning,
    Destructive,
}

/// <summary>
/// A small annotation drawn inline between tokens (not part of the document text): an inferred type, a
/// parameter name, etc. Supplied by an <see cref="IInlayHintProvider"/> and painted as a chip, muted unless its
/// <see cref="Tone"/> says otherwise, at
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

    /// <summary>The chip's colour family; <see cref="InlayHintTone.Default"/> is the muted chip.</summary>
    public InlayHintTone Tone { get; init; } = InlayHintTone.Default;

    /// <summary>Text shown in the hover popup while the pointer rests on the chip; null shows none.</summary>
    public string? Tooltip { get; init; }

    /// <summary>Run when the chip is clicked; null leaves a click to place the caret as usual.</summary>
    public Action? Click { get; init; }
}
