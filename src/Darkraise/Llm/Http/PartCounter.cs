namespace Darkraise.Llm.Http;

/// <summary>
/// Counts the parts of one streamed answer, such as blocks and tool calls, and refuses to go on over a limit: an empty part takes
/// many times the memory of the few bytes that begin it.
/// </summary>
internal sealed class PartCounter
{
    /// <summary>The most parts, far above what any answer has.</summary>
    internal const int MaxParts = 10_000;

    private int _count;

    /// <summary>Counts one more.</summary>
    /// <exception cref="InvalidDataException">The answer has more than <see cref="MaxParts"/>.</exception>
    internal void Add()
    {
        if (++_count > MaxParts)
            throw new InvalidDataException($"The answer has more than {MaxParts} parts.");
    }
}
