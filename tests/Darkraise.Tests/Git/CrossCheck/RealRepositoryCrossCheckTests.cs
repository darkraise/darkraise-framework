using System.Diagnostics;
using System.Runtime.CompilerServices;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git.CrossCheck;

// Real repositories are the owner's own, so this runs only when they are named explicitly.
public sealed class CrossCheckRepositoriesFactAttribute : FactAttribute
{
    public const string Variable = "DARKRAISE_GIT_CROSSCHECK_REPOS";

    public CrossCheckRepositoriesFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Set {Variable} to ';'-separated repository paths to cross-check them.";
    }
}

public sealed class RealRepositoryCrossCheckTests(ITestOutputHelper output) : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [CrossCheckRepositoriesFact]
    public async Task Listed_repositories_match_git()
    {
        var paths = Environment
            .GetEnvironmentVariable(CrossCheckRepositoriesFactAttribute.Variable)!
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // The isolated config does not carry the owner's safe.directory entries, and these repositories are
        // owned by another SID than the test process when they live on a shared drive.
        await File.AppendAllTextAsync(Path.Combine(_environment.Home, ".gitconfig"), "[safe]\n\tdirectory = *\n");

        Assert.NotEmpty(paths);

        foreach (var path in paths)
        {
            var layout = await CrossCheckHarness.LayoutAsync(_environment, path);
            var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);
            var reason = GitHistory.UnsupportedReason(layout, query);
            Assert.True(reason is null, $"{path}: the managed reader was not chosen: {reason}");

            var stopwatch = Stopwatch.StartNew();
            var git = await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query);
            var gitTime = stopwatch.Elapsed;
            stopwatch.Restart();
            var managed = await CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query);
            var managedTime = stopwatch.Elapsed;

            output.WriteLine(
                $"{path}: {git.Count} commits; git {gitTime.TotalMilliseconds:F0} ms, managed {managedTime.TotalMilliseconds:F0} ms"
            );
            CrossCheckHarness.AssertSameRecords(git, managed);
        }
    }

    public void Dispose() => _environment.Dispose();
}
