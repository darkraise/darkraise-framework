using Darkraise.Proofreading;

namespace Darkraise.Tests.Proofreading;

/// <summary>A check whose results a test gives.</summary>
internal sealed class FakeCheck(string name, Func<string, CheckedPassage> check) : IProofreadingCheck
{
    internal FakeCheck(string name, params TextIssue[] issues)
        : this(name, _ => new CheckedPassage([.. issues.Select(issue => issue with { Source = name })])) { }

    public string Name => name;

    internal List<string> Passages { get; } = [];

    /// <summary>An issue for the first place of a text.</summary>
    internal static TextIssue Issue(string text, string original, string? replacement, float confidence = 0.5f) =>
        new(text.IndexOf(original, StringComparison.Ordinal), original.Length, original, replacement, "", confidence);

    public Task<IReadOnlyList<CheckedPassage>> CheckAsync(
        IReadOnlyList<string> passages,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default
    )
    {
        Passages.AddRange(passages);
        List<CheckedPassage> results = [];
        foreach (string passage in passages)
        {
            results.Add(check(passage));
            progress?.Report(results.Count);
        }

        return Task.FromResult<IReadOnlyList<CheckedPassage>>(results);
    }
}
