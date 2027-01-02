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
/// <param name="RowsPerGroup">The rows of a group that shares its keys.</param>
/// <param name="Heads">The groups for so many rows.</param>
internal sealed record KeySharing(GraphValue Starts, int RowsPerGroup, int Heads)
{
    /// <summary>
    /// Whether sharing is the faster way. A group reads the keys of its texts one text after the other, and the run lasts as long
    /// as the group with the most texts. That pays only when the card has enough groups to work on in the meantime.
    /// </summary>
    /// <param name="starts">The starts of the rows, those of each row as far apart as <see cref="Starts"/> has columns.</param>
    /// <param name="fullGroups">The groups that the card needs for each text of a group.</param>
    internal bool IsFaster(ReadOnlySpan<int> starts, int fullGroups)
    {
        int columns = Starts.Columns,
            rows = starts.Length / columns,
            texts = 0,
            textsInGroup = 0,
            most = 0;
        for (int row = 0; row < rows; row++)
        {
            bool isNew = row == 0 || starts[row * columns] != starts[(row - 1) * columns];
            if (isNew)
                texts++;
            if (row % RowsPerGroup == 0)
                textsInGroup = 1;
            else if (isNew)
                textsInGroup++;
            most = Math.Max(most, textsInGroup);
        }

        long groups = ((long)rows + RowsPerGroup - 1) / RowsPerGroup * Heads;
        return texts * 4 <= rows && groups >= (long)most * fullGroups;
    }
}

/// <summary>One of the two calls of an attention, of which a run makes one.</summary>
/// <param name="Sharing">What they depend on.</param>
/// <param name="AreShared">Whether the call is the one for shared keys.</param>
internal sealed record KeyChoice(KeySharing Sharing, bool AreShared);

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
