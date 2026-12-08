using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git.CrossCheck;

// Compares the managed reader with git log on the fields the spec's exit criteria name: the ordered commit
// set, parents, author and committer identity after mailmap, timestamps and subjects.
internal static class CrossCheckHarness
{
    internal const string Format = "%H%n%P%n%aN%n%aE%n%aI%n%cN%n%cE%n%cI%n%s%n%b";

    public static async Task<RepositoryLayout> LayoutAsync(GitTestEnvironment environment, string path)
    {
        var open = await RepositoryLocator.OpenAsync(environment.Runner, path);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    public static async Task<LogQuery> QueryAsync(
        GitRunner runner,
        RepositoryLayout layout,
        IReadOnlyList<string>? revisions,
        int? maxCount
    )
    {
        if (revisions is not null)
            return new LogQuery(revisions, maxCount);
        var refs = await RefStore.ReadAsync(runner, layout);
        return LogQuery.AllRefs(refs) with { MaxCount = maxCount };
    }

    // C10's oracle: the order git log gives for every ref and HEAD, run after the change under test.
    public static async Task<IReadOnlyList<string>> OracleAsync(GitTestEnvironment environment, string repository)
    {
        var head = await environment.Runner.RunAsync(new GitInvocation(repository, ["rev-parse", "--verify", "-q", "HEAD"]));
        List<string> arguments = ["log", "--topo-order", "--format=%H", "--branches", "--remotes", "--tags"];
        if (head.Success)
            arguments.Add("HEAD");
        var output = await environment.GitAsync(repository, [.. arguments]);
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    public static async Task<List<string>> GitRecordsAsync(GitRunner runner, RepositoryLayout layout, LogQuery query)
    {
        if (query.Revisions.Count == 0)
            return [];

        var arguments = new List<string> { "log", "--topo-order", "--no-show-signature", "-z", "--format=" + Format };
        if (query.MaxCount is { } maxCount)
            arguments.Add("--max-count=" + maxCount.ToString(CultureInfo.InvariantCulture));
        arguments.AddRange(query.Revisions);
        arguments.Add("--");

        var result = await runner.RunAsync(new GitInvocation(layout.CommandDirectory, arguments));
        Assert.True(result.Success, result.StandardError);
        return Encoding
            .UTF8.GetString(result.StandardOutput)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(BodyAsFlag)
            .ToList();
    }

    // The managed readers report only whether git's %b is non-blank, so git's tenth field is reduced to that.
    private static string BodyAsFlag(string record)
    {
        var fields = record.Split('\n', 10);
        Assert.Equal(10, fields.Length);
        fields[9] = BodyFlag(!string.IsNullOrWhiteSpace(fields[9]));
        return string.Join('\n', fields);
    }

    // With incremental set, asserts whether the read ran the incremental walk (C11).
    public static async Task<List<string>> ManagedRecordsAsync(
        GitRunner runner,
        RepositoryLayout layout,
        LogQuery query,
        bool? incremental = null
    )
    {
        var records = new List<string>();
        bool? walked = null;
        await foreach (
            var commit in GitHistory.ReadManagedAsync(runner, layout, query, walkForTest: walk => walked = walk is not null)
        )
            records.Add(FormatRecord(commit));
        if (incremental is bool expected)
            Assert.True(
                walked == expected,
                $"expected the incremental walk: {expected}; it ran: {walked?.ToString() ?? "no walk"}"
            );
        return records;
    }

    public static string FormatRecord(CommitInfo commit) =>
        string.Join(
            '\n',
            commit.Sha,
            string.Join(' ', commit.Parents),
            commit.Author.Name,
            commit.Author.Email,
            Iso(commit.Author.When),
            commit.Committer.Name,
            commit.Committer.Email,
            Iso(commit.Committer.When),
            commit.Subject,
            BodyFlag(commit.HasBody)
        );

    private static string BodyFlag(bool hasBody) => hasBody ? "body" : "no body";

    // git's %aI: strict ISO 8601, with Z for a zero offset.
    public static string Iso(DateTimeOffset when) =>
        when.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        + (when.Offset == TimeSpan.Zero ? "Z" : when.ToString("zzz", CultureInfo.InvariantCulture));

    // Asserts the managed reader is chosen and produces git's records exactly; returns git's records.
    public static async Task<List<string>> AssertManagedMatchesGitAsync(
        GitTestEnvironment environment,
        string repository,
        IReadOnlyList<string>? revisions = null,
        int? maxCount = null,
        bool? incremental = null
    )
    {
        var layout = await LayoutAsync(environment, repository);
        var query = await QueryAsync(environment.Runner, layout, revisions, maxCount);
        var reason = GitHistory.UnsupportedReason(layout, query);
        Assert.True(reason is null, $"the managed reader was not chosen: {reason}");

        var git = await GitRecordsAsync(environment.Runner, layout, query);
        var managed = await ManagedRecordsAsync(environment.Runner, layout, query, incremental);
        AssertSameRecords(git, managed);
        return git;
    }

    public static void AssertSameRecords(IReadOnlyList<string> git, IReadOnlyList<string> managed)
    {
        for (var i = 0; i < Math.Min(git.Count, managed.Count); i++)
        {
            if (git[i] != managed[i])
                Assert.Fail($"record {i} differs\n--- git\n{git[i]}\n--- managed\n{managed[i]}");
        }
        Assert.Equal(git.Count, managed.Count);
    }
}
