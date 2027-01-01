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
/// <param name="Choice">When it is made at all; null for always.</param>
/// <param name="WaitsForEarlier">Whether it needs, or writes over, something that an earlier one works with.</param>
internal sealed record Dispatch(
    ShaderVariant Shader,
    PushConstants Push,
    GraphAxis Rows,
    int First,
    int Most,
    int RowsPerGroup,
    uint GroupsPerRow,
    KeyChoice? Choice = null,
    bool WaitsForEarlier = false
)
{
    /// <summary>The groups that work through the rows of a run.</summary>
    internal uint GroupsFor(ReadOnlySpan<int> counts)
    {
        int rows = Math.Clamp(counts[Rows.Index] - First, 0, Most);
        return (uint)(((long)rows + RowsPerGroup - 1) / RowsPerGroup);
    }
}

/// <summary>Attention has a shader for rows that share their keys and one for others, and the ranges of a run say which it is.</summary>
/// <param name="Starts">For each row the number that rows with shared keys have in common, in the first column.</param>
/// <param name="AreShared">Whether the call is the one for shared keys.</param>
internal sealed record KeyChoice(GraphValue Starts, bool AreShared)
{
    /// <summary>Whether the rows with the same start lie together in fours or more, on average.</summary>
    /// <param name="starts">The starts of the rows.</param>
    /// <param name="columns">How far they lie apart.</param>
    internal static bool IsShared(ReadOnlySpan<int> starts, int columns)
    {
        int changes = 0;
        for (int i = columns; i < starts.Length; i += columns)
        {
            if (starts[i] != starts[i - columns])
                changes++;
        }

        return (changes + 1) * 4 <= starts.Length / columns;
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
