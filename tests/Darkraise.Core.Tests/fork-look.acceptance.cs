using System.Diagnostics;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

// Acceptance tests for the Fork look design (A6), written from the spec's acceptance text.
public sealed class ForkLookAcceptanceTests : IDisposable
{
    private static readonly (string Name, string Message, bool HasBody)[] Commits =
    [
        ("subject-only", "subject only", false),
        ("body", "subject and body\n\nThe body says why.", true),
        ("wrapped-subject", "a subject wrapped\nover two lines", false),
        ("trailers-only", "trailers only\n\nSigned-off-by: Ada <ada@example.com>", true),
        ("two-paragraph-body", "subject\n\nfirst paragraph\n\nsecond paragraph", true),
    ];

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(RepositoryLayout Layout, LogQuery Query, Dictionary<string, bool> Expected)> SetUpAsync(bool commitGraph)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var expected = new Dictionary<string, bool>();
        foreach (var (name, message, hasBody) in Commits)
            expected[await _environment.CommitFileAsync(repository, $"{name}.txt", name, message)] = hasBody;
        if (commitGraph)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var opened = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(opened.Success, opened.Message);
        var refs = await RefStore.ReadAsync(_environment.Runner, opened.Layout);
        return (opened.Layout, LogQuery.AllRefs(refs), expected);
    }

    private static async Task<Dictionary<string, bool>> ReadAsync(IAsyncEnumerable<CommitInfo> commits)
    {
        var read = new Dictionary<string, bool>();
        await foreach (var commit in commits)
            read[commit.Sha] = commit.HasBody;
        return read;
    }

    [Fact]
    public async Task A6_the_managed_walker_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: false);

        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
        var read = await ReadAsync(GitHistory.ReadAsync(_environment.Runner, layout, query, LogSource.Managed));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_commit_graph_reader_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: true);

        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
        var read = await ReadAsync(GitHistory.ReadAsync(_environment.Runner, layout, query, LogSource.Managed));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_git_log_reader_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: false);

        var read = await ReadAsync(GitLog.ReadAsync(_environment.Runner, layout, query));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_git_log_reader_over_a_commit_graph_repository_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: true);

        var read = await ReadAsync(GitLog.ReadAsync(_environment.Runner, layout, query));

        Assert.Equal(expected, read);
    }

    // ── A3 ──────────────────────────────────────────────────────────────────

    private static string? RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;
        }
        return null;
    }

    // The range is pinned because sourced/main moves and is shared by later plans and by the base master, so a
    // ref-relative diff would fail on their test edits. PlanTip is the plan's last framework commit before this file's
    // pin; a framework commit added after it means re-taking PlanTip from the new tip's parent in a commit that touches
    // nothing else under tests/.
    private const string PlanBase = "0e669524c275c8921b84ef074b7e742493854555";
    private const string PlanTip = "0a417d749120d3af5e620b91504dea4caf654a1b";

    private static (int ExitCode, string Output) RunGit(string root, params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }

    [Fact]
    public void A3_existing_tests_lose_assertions_only_in_the_preset_tests_and_the_git_log_format_tests()
    {
        var root = RepositoryRoot();
        if (
            root is null
            || RunGit(root, "rev-parse", "--verify", "--quiet", PlanBase + "^{commit}").ExitCode != 0
            || RunGit(root, "rev-parse", "--verify", "--quiet", PlanTip + "^{commit}").ExitCode != 0
        )
            return;

        var (code, diff) = RunGit(root, "diff", "-U0", "--diff-filter=M", PlanBase, PlanTip, "--", "tests");

        Assert.Equal(0, code);
        string? file = null;
        var offenders = new SortedSet<string>();
        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("+++ b/", StringComparison.Ordinal))
                file = line[6..];
            else if (line.StartsWith('-') && !line.StartsWith("---", StringComparison.Ordinal) && file is not null)
                offenders.Add(file);
        }

        var allowed = new[] { "PresetTests.cs", "CrossCheckHarness.cs", "TopologyCrossCheckTests.cs" };
        var unexpected = offenders.Where(f => !allowed.Any(a => f.EndsWith("/" + a, StringComparison.Ordinal))).ToArray();
        Assert.True(unexpected.Length == 0, "existing tests edited: " + string.Join(", ", unexpected));
    }
}
