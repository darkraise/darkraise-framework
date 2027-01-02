namespace Darkraise.Proofreading;

/// <summary>Finds errors in texts with several checks, one after the other, and joins what they find.</summary>
public sealed class Proofreader
{
    private readonly IProofreadingCheck[] _checks;

    /// <summary>A proofreader with some checks.</summary>
    /// <param name="checks">
    /// The checks. Where two want to change the same place, the first one in the list decides.
    /// </param>
    /// <exception cref="ArgumentException">There is no check.</exception>
    public Proofreader(IReadOnlyList<IProofreadingCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        if (checks.Count == 0 || checks.Contains(null!))
            throw new ArgumentException("There is no check, or one is null.", nameof(checks));
        _checks = [.. checks];
    }

    /// <summary>
    /// Checks passages. Of issues that overlap one stays: the first with a replacement, in the order of the checks. When another
    /// check says the same of the place, or only that it is wrong, the larger confidence of both counts.
    /// </summary>
    /// <param name="passages">The passages, such as the paragraphs of a book, in their order.</param>
    /// <param name="progress">
    /// Gets the number of passages that are done. A passage that only some of the checks have read counts as that part of one.
    /// </param>
    /// <param name="cancellationToken">Ends the work.</param>
    /// <returns>For each passage its issues, and why a check has no result for it.</returns>
    /// <exception cref="InvalidOperationException">A check does not keep the rules of <see cref="IProofreadingCheck"/>.</exception>
    public async Task<IReadOnlyList<CheckedPassage>> CheckAsync(
        IReadOnlyList<string> passages,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(passages);
        if (passages.Contains(null!))
            throw new ArgumentException("A passage is null.", nameof(passages));
        IReadOnlyList<CheckedPassage>[] found = new IReadOnlyList<CheckedPassage>[_checks.Length];
        for (int i = 0; i < _checks.Length; i++)
        {
            CheckProgress? part = progress is null ? null : new(progress, (long)i * passages.Count, _checks.Length);
            found[i] = await _checks[i].CheckAsync(passages, part, cancellationToken).ConfigureAwait(false);
            if (found[i].Count != passages.Count)
                throw new InvalidOperationException(
                    $"The check '{_checks[i].Name}' gave {found[i].Count} results for {passages.Count} passages."
                );
        }

        return [.. passages.Select((text, i) => Join(text, [.. found.Select(results => results[i])]))];
    }

    private CheckedPassage Join(string text, CheckedPassage[] results)
    {
        List<TextIssue> joined = [];
        TextIssue[] issues = [.. results.SelectMany(result => result.Issues)];
        foreach (TextIssue issue in issues)
        {
            if (issue.Start < 0 || issue.Length < 0 || issue.Start > text.Length - issue.Length)
                throw new InvalidOperationException($"The check '{issue.Source}' gave a place outside of its passage.");
        }

        foreach (TextIssue issue in issues.OrderBy(issue => issue.Replacement is null))
            Add(joined, issue);
        string[] errors =
        [
            .. results
                .Zip(_checks)
                .Where(result => result.First.Error is not null)
                .Select(result => $"{result.Second.Name}: {result.First.Error}"),
        ];
        return new CheckedPassage(joined, errors.Length == 0 ? null : string.Join(' ', errors));
    }

    // The issues of the list are in the order of their starts and of their ends.
    private static void Add(List<TextIssue> joined, TextIssue issue)
    {
        int low = 0,
            high = joined.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (joined[middle].End < issue.Start)
                low = middle + 1;
            else
                high = middle;
        }

        bool isFree = true;
        int place = low;
        for (int i = low; i < joined.Count && joined[i].Start <= issue.End; i++)
        {
            TextIssue other = joined[i];
            if (!Collide(other, issue))
            {
                if (other.End <= issue.Start)
                    place = i + 1;
                continue;
            }

            isFree = false;
            if (other.Replacement is null || issue.Replacement is null || ChangeOf(other) == ChangeOf(issue))
                joined[i] = other with { Confidence = Math.Max(other.Confidence, issue.Confidence) };
        }

        if (isFree)
            joined.Insert(place, issue);
    }

    // Two changes that only touch can still be the same one, such as a comma behind a word and a word with a comma.
    private static bool Collide(TextIssue one, TextIssue other) =>
        one.Replacement is not null && other.Replacement is not null
            ? one.Start <= other.End && other.Start <= one.End
            : one.Start < other.End && other.Start < one.End;

    // Without the characters that stay, so that ", " for a space is the same as a comma before it.
    private static (int Start, string Removed, string Added) ChangeOf(TextIssue issue)
    {
        string removed = issue.Original,
            added = issue.Replacement!;
        int start = removed.AsSpan().CommonPrefixLength(added),
            end = 0;
        while (end < Math.Min(removed.Length, added.Length) - start && removed[^(end + 1)] == added[^(end + 1)])
            end++;
        return (issue.Start + start, removed[start..^end], added[start..^end]);
    }

    private sealed class CheckProgress(IProgress<int> progress, long before, int checks) : IProgress<int>
    {
        public void Report(int value) => progress.Report((int)((before + value) / checks));
    }
}
