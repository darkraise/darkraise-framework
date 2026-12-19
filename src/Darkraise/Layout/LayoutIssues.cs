namespace Darkraise.Layout;

internal enum LayoutIssueKind : byte
{
    // Elements nested deeper than LayoutLimits.MaxTreeDepth: they and their content are not laid out.
    TreeDepth,

    // A list-style-type naming a counter style outside the supported set: its markers count in decimal.
    ListStyle,

    // The pass laid boxes out more than LayoutLimits.MaxBoxLayouts times (nested flex containers measure their items
    // before placing them): the rest of the pass lays each flex item out once, without measuring.
    LayoutBudget,

    // A table cell starting past LayoutLimits.MaxTableColumns: it is not laid out.
    TableColumns,

    // Spanning cells past LayoutLimits.MaxTableSpanArea slots in one table (overlapping spans): the rest span one slot.
    TableSpans,

    // A background layer naming an image file (url()): it is not drawn; the subject is the address.
    BackgroundImage,

    // A background clipped to the text: the text takes the background's average colour instead.
    BackgroundClipText,

    // A gradient with more than LayoutLimits.MaxGradientStops colour stops: the rest are left out.
    GradientStops,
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

    // Box layouts one pass may make before flex and grid layout stop measuring (D6: linear work in the box count).
    internal const int MaxBoxLayouts = 500_000;

    // Tracks a grid may have on each axis, implicit ones included: lines past it are clamped to it.
    internal const int MaxGridTracks = 10_000;

    // Columns a table may have; colspan and rowspan are capped as HTML caps them (1,000 and 65,534).
    internal const int MaxTableColumns = 10_000;

    internal const int MaxColumnSpan = 1_000;

    internal const int MaxRowSpan = 65_534;

    // Slots one table's spanning cells may cover together; past it, cells span one slot (TableSpans).
    internal const long MaxTableSpanArea = 1 << 24;

    // Colour stops of a gradient that are drawn (colour hints included): a raster searches them for every pixel, and
    // every paint resolves them again.
    internal const int MaxGradientStops = 1_000;
}
