namespace Darkraise.Proofreading;

/// <summary>A place of a text that is probably wrong.</summary>
/// <param name="Start">The first character of it.</param>
/// <param name="Length">The number of characters; 0 where something is missing.</param>
/// <param name="Original">What stands there.</param>
/// <param name="Replacement">What should stand there, empty for nothing; null when the check cannot say it.</param>
/// <param name="Source">The <see cref="IProofreadingCheck.Name"/> of the check that found it.</param>
/// <param name="Confidence">How sure the check is, from 0 to 1. Each check has a scale of its own.</param>
public sealed record TextIssue(int Start, int Length, string Original, string? Replacement, string Source, float Confidence)
{
    internal int End => Start + Length;
}
