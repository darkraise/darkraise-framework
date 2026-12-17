using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

[CollectionDefinition(nameof(GitHistoryEnvironmentTests), DisableParallelization = true)]
public sealed class GitHistoryEnvironmentCollectionDefinition { }

// These tests set process-wide variables that every git process started meanwhile would inherit, so they run
// alone.
[Collection(nameof(GitHistoryEnvironmentTests))]
public sealed class GitHistoryEnvironmentTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<string> CreateAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        return repository;
    }

    private static async Task WithVariableAsync(string name, string value, Func<Task> action)
    {
        Environment.SetEnvironmentVariable(name, value);
        try
        {
            await action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private async Task<List<string>> ReadRecordsAsync(RepositoryLayout layout, LogQuery query)
    {
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        return records;
    }

    [Theory]
    [InlineData("GIT_SHALLOW_FILE")]
    [InlineData("GIT_GRAFT_FILE")]
    [InlineData("GIT_REPLACE_REF_BASE")]
    public async Task A_variable_that_changes_ancestry_resolves_to_git(string variable)
    {
        var repository = await CreateAsync();
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = new LogQuery(["HEAD"]);
        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));

        await WithVariableAsync(
            variable,
            Path.Combine(_environment.Root, "elsewhere"),
            () =>
            {
                Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, query, LogSource.Managed));
                return Task.CompletedTask;
            }
        );

        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
    }

    [Fact]
    public async Task An_inherited_shallow_file_cuts_the_history_like_git()
    {
        var repository = await CreateAsync();
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = new LogQuery(["HEAD"]);
        var shallowFile = Path.Combine(_environment.Root, "shallow-elsewhere");
        await File.WriteAllTextAsync(shallowFile, await _environment.GitAsync(repository, "rev-parse", "HEAD") + "\n");

        await WithVariableAsync(
            "GIT_SHALLOW_FILE",
            shallowFile,
            async () =>
            {
                var expected = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
                Assert.Single(expected);

                var records = await ReadRecordsAsync(layout, query);

                CrossCheckHarness.AssertSameRecords(expected, records);
            }
        );
    }

    [Fact]
    public async Task Replace_refs_stay_on_git_when_git_is_told_to_ignore_them()
    {
        var repository = await _environment.InitRepositoryAsync("replaced");
        var one = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        var three = await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        await _environment.GitAsync(repository, "replace", one, three);
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = new LogQuery(["HEAD"]);
        var replaced = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);

        await WithVariableAsync(
            "GIT_NO_REPLACE_OBJECTS",
            "1",
            async () =>
            {
                Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, query, LogSource.Managed));
                var expected = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
                // git now ignores the replacement, so it reports the original history.
                Assert.NotEqual(replaced, expected);

                var records = await ReadRecordsAsync(layout, query);

                CrossCheckHarness.AssertSameRecords(expected, records);
            }
        );
    }

    public void Dispose() => _environment.Dispose();
}
