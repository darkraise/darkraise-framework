namespace Darkraise.Proofreading;

/// <summary>One way to find errors. It gets passages and returns the issues of each.</summary>
public interface IProofreadingCheck
{
    /// <summary>A short name for <see cref="TextIssue.Source"/>.</summary>
    string Name { get; }

    /// <summary>Finds the errors of all passages of a text.</summary>
    /// <param name="passages">The passages, such as the paragraphs of a book, in their order.</param>
    /// <param name="progress">Gets the number of passages that are done; null for none.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>For each passage its issues, or why it has no result.</returns>
    Task<IReadOnlyList<CheckedPassage>> CheckAsync(
        IReadOnlyList<string> passages,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    );
}

/// <summary>What was found in a passage.</summary>
/// <param name="Issues">The issues in the order of their places. Those with a replacement neither overlap nor touch.</param>
/// <param name="Error">Why a part of the passage, or all of it, was not checked; null when it was.</param>
public sealed record CheckedPassage(IReadOnlyList<TextIssue> Issues, string? Error = null);
