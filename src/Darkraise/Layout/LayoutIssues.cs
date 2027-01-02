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

    // Spanning cells past LayoutLimits.MaxTableSpanArea slots in the document: the rest span one slot.
    TableSpans,

    // A gradient with more than LayoutLimits.MaxGradientStops colour stops: the rest are left out.
    GradientStops,

    // A mask-image naming an SVG mask element of the page: the box is painted without its mask.
    MaskElement,

    // The boxes and their text reached LayoutLimits.MaxContentBytes: the rest of the document is not laid out.
    ContentSize,

    // The lines reached LayoutLimits.MaxLineBytes: the rest of each paragraph stays on one line.
    LineSize,

    // The display list reached LayoutLimits.MaxDisplayBytes: the rest is not painted.
    DisplaySize,

    // Containers took other sizes after LayoutLimits.MaxContainerPasses layouts: the last styles stand.
    ContainerPasses,

    // Something that would be vertical, or is in vertical text, is laid out horizontally, or otherwise than it says.
    WritingMode,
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

    // Images whose sizes a layout remembers for the next one, which else takes nothing over.
    internal const int MaxAskedImages = 10_000;

    // Changes of writing mode inside each other that are laid out: a box past them keeps the mode of its container. Each costs a
    // layout of its content more, and a deeper stack.
    internal const int MaxFlowChanges = 8;

    // Annotations inside each other that stand beside their bases: one in more of them is text of its line. Each takes a deeper
    // stack than a box does.
    internal const int MaxAnnotationDepth = 8;

    // Layouts one update may make for the rules that ask for the size of a container: one for each level of containers
    // whose answers change.
    internal const int MaxContainerPasses = 32;

    // Tracks a grid may have on each axis, implicit ones included: lines past it are clamped to it.
    internal const int MaxGridTracks = 10_000;

    // Columns a table may have; colspan and rowspan are capped as HTML caps them (1,000 and 65,534).
    internal const int MaxTableColumns = 10_000;

    internal const int MaxColumnSpan = 1_000;

    internal const int MaxRowSpan = 65_534;

    // Slots a document's spanning cells may cover together; past it, cells span one slot (TableSpans).
    internal const long MaxTableSpanArea = 1 << 24;

    // Colour stops of a gradient that are drawn (colour hints included): a raster searches them for every pixel, and
    // every paint resolves them again.
    internal const int MaxGradientStops = 1_000;

    // What a pass may keep, estimated in a 64-bit process: the boxes with their text as measured, their lines and
    // fragments, and what one frame draws.
    internal const long MaxContentBytes = 256L * 1024 * 1024;
    internal const long MaxLineBytes = 128L * 1024 * 1024;
    internal const long MaxDisplayBytes = 128L * 1024 * 1024;

    internal const int BytesPerBox = 768;
    internal const int BytesPerCharacter = 32;
    internal const int BytesPerLine = 256;
    internal const int BytesPerFragment = 96;
    internal const int BytesPerColumn = 96;
    internal const int BytesPerTableLine = 96;
    internal const int BytesPerDisplayItem = 192;
    internal const int BytesPerHit = 64;

    // Different issues of one layout that are kept.
    internal const int MaxIssues = 4096;
}
