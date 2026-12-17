namespace Darkraise.Layout;

internal enum LayoutIssueKind : byte
{
    // Elements nested deeper than LayoutLimits.MaxTreeDepth: they and their content are not laid out.
    TreeDepth,

    // A list-style-type naming a counter style outside the supported set: its markers count in decimal.
    ListStyle,
}

/// <summary>What layout could not show, deduplicated by kind and subject, for the page report.</summary>
internal sealed record LayoutIssue(LayoutIssueKind Kind, string Subject)
{
    internal int Count { get; set; } = 1;
}

internal static class LayoutLimits
{
    // Elements deeper than this (the root element at depth 1) get no box (D6); WebLimits will carry it.
    internal const int MaxTreeDepth = 256;
}
