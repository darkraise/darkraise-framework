using System.Diagnostics;
using Darkraise.Git.Scanning;

namespace Darkraise.Tests.Git;

public sealed class RepositoryScannerTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static async Task<List<string>> ScanAsync(
        string root,
        int maxDepth = 4,
        CancellationToken cancellationToken = default
    )
    {
        var found = new List<string>();
        await foreach (var repository in RepositoryScanner.ScanAsync(root, maxDepth, cancellationToken))
            found.Add(repository);
        return found;
    }

    private string Relative(string path) =>
        Path.GetRelativePath(Path.Combine(_environment.Root, "scan"), path).Replace('\\', '/');

    private async Task<string> BuildTreeAsync()
    {
        var scan = _environment.CreateDirectory("scan");
        var alpha = await _environment.InitRepositoryAsync("scan/alpha");
        await _environment.CommitFileAsync(alpha, "a.txt", "a", "first");
        await _environment.InitRepositoryAsync("scan/alpha/nested");
        await _environment.GitAsync(alpha, "worktree", "add", "-q", Path.Combine(scan, "wt"));
        await _environment.InitRepositoryAsync("scan/group/beta");
        await _environment.InitRepositoryAsync("scan/group/deep/a/four");
        await _environment.InitRepositoryAsync("scan/group/deep/a/b/five");
        await _environment.InitRepositoryAsync("scan/node_modules/package");
        await _environment.InitRepositoryAsync("scan/tool/bin/output");
        await _environment.InitRepositoryAsync("scan/tool/obj/output");
        await _environment.InitRepositoryAsync("scan/.hidden/repo");
        // Linux has no hidden attribute (only dot names are hidden), so this case is built on Windows only.
        if (OperatingSystem.IsWindows())
        {
            var hidden = await _environment.InitRepositoryAsync("scan/attribute-hidden/repo");
            File.SetAttributes(Path.GetDirectoryName(hidden)!, FileAttributes.Directory | FileAttributes.Hidden);
        }
        _environment.CreateDirectory("scan/plain/empty");
        _environment.CreateDirectory("scan/fake/.git");
        return scan;
    }

    [Fact]
    public async Task Work_trees_are_found_breadth_first_down_to_the_depth_limit()
    {
        var scan = await BuildTreeAsync();

        var found = await ScanAsync(scan);
        var deeper = await ScanAsync(scan, maxDepth: 5);

        Assert.Equal(new[] { "alpha", "wt", "group/beta", "group/deep/a/four" }, found.Select(Relative));
        Assert.Equal(new[] { "alpha", "wt", "group/beta", "group/deep/a/four", "group/deep/a/b/five" }, deeper.Select(Relative));
    }

    [Fact]
    public async Task A_root_that_is_a_repository_is_the_only_result()
    {
        var scan = await BuildTreeAsync();

        var found = await ScanAsync(Path.Combine(scan, "alpha") + Path.DirectorySeparatorChar);

        Assert.Equal(new[] { Path.Combine(scan, "alpha") }, found);
    }

    [Fact]
    public async Task A_missing_root_yields_nothing_and_depth_zero_checks_only_the_root()
    {
        var scan = await BuildTreeAsync();

        Assert.Empty(await ScanAsync(Path.Combine(scan, "missing")));
        Assert.Empty(await ScanAsync(scan, maxDepth: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ScanAsync(scan, maxDepth: -1));
    }

    [Fact]
    public async Task Cancellation_stops_the_scan()
    {
        var scan = await BuildTreeAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScanAsync(scan, cancellationToken: cancellation.Token));
    }

    public void Dispose()
    {
        var hidden = Path.Combine(_environment.Root, "scan", "attribute-hidden");
        if (Directory.Exists(hidden))
            File.SetAttributes(hidden, FileAttributes.Directory);
        _environment.Dispose();
    }

    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "/c", "mklink", "/J", Path.GetFullPath(link), Path.GetFullPath(target) })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("cmd.exe did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000))
        {
            process.Kill(entireProcessTree: true);
            throw new IOException("mklink did not finish.");
        }
        Task.WaitAll(output, error);
        if (process.ExitCode != 0)
            throw new IOException($"mklink failed: {error.Result}");
    }

    [Fact]
    public async Task A_junction_or_symbolic_link_to_a_repository_is_not_followed()
    {
        var scan = _environment.CreateDirectory("scan-links");
        await _environment.InitRepositoryAsync("scan-links/real");
        var target = await _environment.InitRepositoryAsync("outside/target");
        var link = Path.Combine(scan, "linked");
        try
        {
            CreateDirectoryLink(link, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip($"A directory link cannot be created here: {exception.Message}");
        }
        Assert.True(File.Exists(Path.Combine(link, ".git", "HEAD")), "The link does not lead to the repository.");

        var found = await ScanAsync(scan);

        Assert.Equal(new[] { Path.Combine(scan, "real") }, found);
    }

    [Fact]
    public async Task A_folder_with_the_system_attribute_is_skipped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a system attribute for folders.");
        var scan = _environment.CreateDirectory("scan-system");
        await _environment.InitRepositoryAsync("scan-system/visible");
        var system = await _environment.InitRepositoryAsync("scan-system/system-folder");
        File.SetAttributes(system, FileAttributes.Directory | FileAttributes.System);
        try
        {
            var found = await ScanAsync(scan);

            Assert.Equal(new[] { Path.Combine(scan, "visible") }, found);
        }
        finally
        {
            File.SetAttributes(system, FileAttributes.Directory);
        }
    }

    [Fact]
    public async Task Cancelling_after_the_first_result_stops_the_scan()
    {
        var scan = await BuildTreeAsync();
        using var cancellation = new CancellationTokenSource();
        await using var results = RepositoryScanner.ScanAsync(scan, 4, cancellation.Token).GetAsyncEnumerator(cancellation.Token);

        Assert.True(await results.MoveNextAsync());
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await results.MoveNextAsync());
    }
}
