using Darkraise.Proofreading;
using static Darkraise.Tests.Proofreading.FakeCheck;

namespace Darkraise.Tests.Proofreading;

public sealed class ProofreaderTests
{
    private const string Text = "The childrens was playing in garden";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_check_with_a_replacement_decides()
    {
        FakeCheck first = new("first", Issue(Text, "was playing", null, 0.9f), Issue(Text, "garden", null, 0.1f)),
            second = new("second", Issue(Text, "childrens", "children", 0.4f), Issue(Text, "was", "were", 0.3f)),
            third = new("third", Issue(Text, "childrens was", "children were", 0.8f), Issue(Text, "The", "the", 0.2f));

        CheckedPassage result = await CheckAsync(first, second, third);

        Assert.Null(result.Error);
        Assert.Equal(
            [
                ("third", "The", "the", 0.2f),
                // Another change of the same place does not speak for it.
                ("second", "childrens", "children", 0.4f),
                // That it is wrong does.
                ("second", "was", "were", 0.9f),
                ("first", "garden", null, 0.1f),
            ],
            result.Issues.Select(issue => (issue.Source, issue.Original, issue.Replacement, issue.Confidence))
        );
    }

    [Theory]
    // A space that becomes a comma and a space, a word with a comma, and the comma alone.
    [InlineData(13, 1, " ", ", ")]
    [InlineData(4, 9, "childrens", "childrens,")]
    [InlineData(4, 13, "childrens was", "childrens, was")]
    public async Task The_same_change_in_other_words_is_one_issue(int start, int length, string original, string replacement)
    {
        FakeCheck first = new("first", new TextIssue(13, 0, "", ",", "", 0.2f)),
            second = new("second", new TextIssue(start, length, original, replacement, "", 0.7f));

        TextIssue issue = Assert.Single((await CheckAsync(first, second)).Issues);
        Assert.Equal(new TextIssue(13, 0, "", ",", "first", 0.7f), issue);

        issue = Assert.Single((await CheckAsync(second, first)).Issues);
        Assert.Equal(("second", 0.7f), (issue.Source, issue.Confidence));
    }

    [Fact]
    public async Task A_word_that_is_only_doubted_stays_beside_a_comma()
    {
        FakeCheck doubt = new("doubt", Issue(Text, "childrens", null), Issue(Text, "was", null)),
            comma = new("comma", new TextIssue(13, 0, "", ",", "", 0.5f), new TextIssue(17, 1, " ", "-", "", 0.5f));

        CheckedPassage result = await CheckAsync(doubt, comma);

        Assert.Equal([(4, 13), (13, 13), (14, 17), (17, 18)], result.Issues.Select(issue => (issue.Start, issue.End)));
    }

    [Fact]
    public async Task Progress_and_errors_of_all_checks_are_reported()
    {
        List<int> reported = [];
        FakeCheck works = new("works", Issue("a b", "a", "c")),
            fails = new("fails", text => new CheckedPassage([], text == "a b" ? "No key." : null));

        IReadOnlyList<CheckedPassage> results = await new Proofreader([works, fails, fails]).CheckAsync(
            ["a b", "a c"],
            new Reports(reported),
            Token
        );

        Assert.Equal([0, 0, 1, 1, 1, 2], reported);
        Assert.Equal(["fails: No key. fails: No key.", null], results.Select(result => result.Error));
        Assert.All(results, result => Assert.Single(result.Issues));
    }

    [Fact]
    public async Task A_check_has_to_keep_the_rules()
    {
        Assert.Throws<ArgumentException>(() => new Proofreader([]));
        Assert.Throws<ArgumentException>(() => new Proofreader([null!]));
        foreach ((int start, int length) in new[] { (-1, 1), (0, 36), (36, 0), (1, -1), (int.MaxValue, int.MaxValue) })
        {
            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CheckAsync(new FakeCheck("wild", new TextIssue(start, length, "", "", "", 1)))
            );
            Assert.Contains("'wild' gave a place outside", error.Message);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => CheckAsync(new ShortCheck()));
        await Assert.ThrowsAsync<ArgumentException>(() => new Proofreader([new ShortCheck()]).CheckAsync([null!], null, Token));
    }

    private static async Task<CheckedPassage> CheckAsync(params IProofreadingCheck[] checks) =>
        Assert.Single(await new Proofreader(checks).CheckAsync([Text], cancellationToken: Token));

    private sealed class ShortCheck : IProofreadingCheck
    {
        public string Name => "short";

        public Task<IReadOnlyList<CheckedPassage>> CheckAsync(
            IReadOnlyList<string> passages,
            IProgress<int>? progress = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<CheckedPassage>>([]);
    }

    private sealed class Reports(List<int> values) : IProgress<int>
    {
        public void Report(int value) => values.Add(value);
    }
}
