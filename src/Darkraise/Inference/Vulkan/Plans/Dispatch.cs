using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Vulkan.Plans;

/// <summary>One call of a shader. It is recorded once, and each run says how many groups there are.</summary>
/// <param name="Shader">The shader.</param>
/// <param name="Push">The numbers that it is recorded with.</param>
/// <param name="Rows">What the rows belong to.</param>
/// <param name="First">The first row.</param>
/// <param name="Most">The most rows.</param>
/// <param name="RowsPerGroup">The rows of a group.</param>
/// <param name="GroupsPerRow">The groups that share those rows.</param>
/// <param name="WaitsForEarlier">Whether it needs, or writes over, something that an earlier one works with.</param>
internal sealed record Dispatch(
    ShaderVariant Shader,
    PushConstants Push,
    GraphAxis Rows,
    int First,
    int Most,
    int RowsPerGroup,
    uint GroupsPerRow,
    bool WaitsForEarlier
)
{
    /// <summary>The groups that work through the rows of a run.</summary>
    internal uint GroupsFor(ReadOnlySpan<int> counts)
    {
        int rows = Math.Clamp(counts[Rows.Index] - First, 0, Most);
        return (uint)(((long)rows + RowsPerGroup - 1) / RowsPerGroup);
    }
}

/// <summary>A part of the memory that a dispatch reads or writes.</summary>
internal readonly record struct Access(PlaceKind Kind, ulong Start, ulong End, bool IsWrite)
{
    /// <param name="place">The rows.</param>
    /// <param name="rows">How many there are.</param>
    /// <param name="words">The 32-bit words of a row that are used.</param>
    /// <param name="isWrite">Whether they are written.</param>
    internal static Access To(Place place, long rows, long words, bool isWrite) =>
        new(place.Kind, place.Start, place.Start + (ulong)(((rows - 1) * place.Words + words) * VulkanRows.WordBytes), isWrite);

    internal bool Conflicts(Access other) =>
        (IsWrite || other.IsWrite) && Kind == other.Kind && Start < other.End && other.Start < End;
}
