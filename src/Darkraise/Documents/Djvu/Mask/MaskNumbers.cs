using Darkraise.Documents.Djvu.Coding;

namespace Darkraise.Documents.Djvu.Mask;

/// <summary>The kinds of numbers in a mask, each of which is told by what was read of it before.</summary>
internal sealed class MaskNumbers
{
    internal ZpNumber Record { get; } = new();

    internal ZpNumber Size { get; } = new();

    internal ZpNumber Inherited { get; } = new();

    internal ZpNumber Index { get; } = new();

    internal ZpNumber Width { get; } = new();

    internal ZpNumber Height { get; } = new();

    internal ZpNumber WidthChange { get; } = new();

    internal ZpNumber HeightChange { get; } = new();

    internal ZpNumber Left { get; } = new();

    internal ZpNumber Top { get; } = new();

    internal ZpNumber Right { get; } = new();

    internal ZpNumber Up { get; } = new();

    internal ZpNumber LineRight { get; } = new();

    internal ZpNumber LineUp { get; } = new();

    internal ZpNumber CommentLength { get; } = new();

    internal ZpNumber CommentLetter { get; } = new();
}
