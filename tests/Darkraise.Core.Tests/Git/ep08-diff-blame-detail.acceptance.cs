using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Git.Blame;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// Acceptance tests of the EP-08 diff, blame and detail design (the framework half, EP-08a), written from the spec's
// acceptance text. A statement that also describes Sourced (EP-08b) is tested only as far as the framework's page,
// untracked, blame and trace APIs must go for it to hold.

// A fast-import script of a linear history on refs/heads/main.
internal sealed class Ep08Script
{
    private readonly ArrayBufferWriter<byte> _bytes = new();

    private void Text(string text) => _bytes.Write(Encoding.UTF8.GetBytes(text));

    internal Ep08Script Blob(int mark, string content)
    {
        var data = Encoding.UTF8.GetBytes(content);
        Text($"blob\nmark :{mark}\ndata {data.Length}\n");
        _bytes.Write(data);
        Text("\n");
        return this;
    }

    internal Ep08Script Commit(string message, long when)
    {
        var data = Encoding.UTF8.GetBytes(message);
        Text($"commit refs/heads/main\ncommitter T <t@example.invalid> {when} +0000\ndata {data.Length}\n");
        _bytes.Write(data);
        Text("\n");
        return this;
    }

    internal Ep08Script File(string path, string content, string mode = "100644") =>
        File(path, Encoding.UTF8.GetBytes(content), mode);

    internal Ep08Script File(string path, byte[] data, string mode = "100644")
    {
        Text($"M {mode} inline {path}\ndata {data.Length}\n");
        _bytes.Write(data);
        Text("\n");
        return this;
    }

    internal Ep08Script FileOfBlob(string path, int mark)
    {
        Text($"M 100644 :{mark} {path}\n");
        return this;
    }

    internal Ep08Script Delete(string path)
    {
        Text($"D {path}\n");
        return this;
    }

    internal Ep08Script Rename(string from, string to)
    {
        Text($"R {from} {to}\n");
        return this;
    }

    internal byte[] ToArray() => _bytes.WrittenSpan.ToArray();
}

internal sealed record Ep08Repo(string Path, RepositoryLayout Layout, CommitInfo Commit, IReadOnlyList<FileChange> Changes);

internal sealed class Ep08Observer : IGitRunObserver
{
    private readonly ConcurrentQueue<GitRunStarted> _started = new();
    private readonly ConcurrentQueue<GitRunCompleted> _completed = new();

    internal Action? OnRunStarted { get; set; }

    internal GitRunStarted[] Started => [.. _started];

    internal GitRunCompleted[] Completed => [.. _completed];

    public void OnStarted(GitRunStarted run)
    {
        _started.Enqueue(run);
        OnRunStarted?.Invoke();
    }

    public void OnCompleted(GitRunCompleted run) => _completed.Enqueue(run);

    internal void Clear()
    {
        _started.Clear();
        _completed.Clear();
    }
}

internal sealed class Ep08TraceListener : TraceListener
{
    private readonly ConcurrentQueue<string> _lines = new();

    internal string[] Lines => [.. _lines];

    public override void Write(string? message) { }

    public override void WriteLine(string? message) { }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message)
    {
        if (eventType == TraceEventType.Information)
            _lines.Enqueue(message ?? "");
    }

    public override void TraceEvent(
        TraceEventCache? eventCache,
        string source,
        TraceEventType eventType,
        int id,
        string? format,
        params object?[]? args
    )
    {
        if (eventType == TraceEventType.Information)
            _lines.Enqueue(
                args is null || args.Length == 0 ? format ?? "" : string.Format(CultureInfo.InvariantCulture, format ?? "", args)
            );
    }
}

internal static class Ep08Support
{
    internal const int MiB = 1024 * 1024;

    internal static string Lines(string name, int count, string suffix = "") =>
        string.Concat(Enumerable.Range(0, count).Select(line => $"{name} line {line}{suffix}\n"));

    internal static async Task<Ep08Repo> ImportAsync(
        GitTestEnvironment environment,
        string name,
        Ep08Script script,
        params string[] config
    )
    {
        var repository = await environment.InitRepositoryAsync(name, "-b", "main");
        foreach (var setting in config)
        {
            var at = setting.IndexOf('=', StringComparison.Ordinal);
            await environment.GitAsync(repository, "config", setting[..at], setting[(at + 1)..]);
        }
        await SyntheticHistory.ImportAsync(environment, repository, script.ToArray());
        var open = await RepositoryLocator.OpenAsync(environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(environment.Runner, open.Layout, new LogQuery(["HEAD"], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        var details = await GitCommitDetails.ReadAsync(environment.Runner, open.Layout, commit);
        return new Ep08Repo(repository, open.Layout, commit, details.Changes);
    }

    internal static GitRunner Observed(GitTestEnvironment environment, Ep08Observer observer) =>
        new(
            environment.Runner.Git,
            new GitRunnerOptions { Isolation = environment.Runner.Options.Isolation, Observer = observer }
        );

    internal static string KeyOf(FileDiff file) => file.NewPath ?? file.OldPath!;

    // Everything a diff holds: FileDiff's own equality compares its hunk list by reference.
    internal static string Whole(FileDiff file)
    {
        var text = new StringBuilder(
            $"{file.OldPath}>{file.NewPath} {file.Kind} {file.IsBinary} {file.OldMode}>{file.NewMode} {file.Similarity} {file.IsTruncated}"
        );
        foreach (var hunk in file.Hunks)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{hunk.Header}");
            foreach (var line in hunk.Lines)
                text.Append(CultureInfo.InvariantCulture, $"\n{line.Kind} {line.OldLine} {line.NewLine} {line.Text}");
        }
        return text.ToString();
    }

    internal static int LineCount(FileDiff file) => file.Hunks.Sum(hunk => hunk.Lines.Count);

    internal static long TextBytes(FileDiff file) =>
        file.Hunks.Sum(hunk => hunk.Lines.Sum(line => (long)Encoding.UTF8.GetByteCount(line.Text)));

    // The change a file of a page answers: the path git lists, which for a delete is the old one.
    internal static string KeyOf(FileChange change) => change.Path;

    // Name-status of a range, as the plumbing prints it.
    internal static async Task<IReadOnlyList<FileChange>> RangeChangesAsync(
        GitTestEnvironment environment,
        string repository,
        string from,
        string to
    )
    {
        var text = await environment.GitAsync(repository, "diff-tree", "-r", "--name-status", "-M", from, to);
        var changes = new List<FileChange>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('\t');
            var kind = fields[0][0] switch
            {
                'A' => ChangeKind.Added,
                'M' => ChangeKind.Modified,
                'D' => ChangeKind.Deleted,
                'R' => ChangeKind.Renamed,
                'T' => ChangeKind.TypeChanged,
                _ => throw new InvalidOperationException(line),
            };
            int? similarity = fields[0].Length > 1 ? int.Parse(fields[0].AsSpan(1), CultureInfo.InvariantCulture) : null;
            changes.Add(
                kind == ChangeKind.Renamed
                    ? new FileChange(kind, fields[2], fields[1], similarity)
                    : new FileChange(kind, fields[1])
            );
        }
        return changes;
    }

    internal static Task<DiffPage> PageAsync(
        GitRunner runner,
        Ep08Repo repo,
        DiffPageBudget budget,
        IReadOnlyList<FileChange>? changes,
        bool range,
        DiffOptions? options = null,
        CancellationToken cancellationToken = default
    ) =>
        range
            ? GitDiff.ReadRangePageAsync(
                runner,
                repo.Layout,
                "HEAD~1",
                "HEAD",
                options ?? new(),
                budget,
                changes,
                cancellationToken
            )
            : GitDiff.ReadCommitPageAsync(runner, repo.Layout, repo.Commit, options ?? new(), budget, changes, cancellationToken);

    // Pages one after another, each naming the changes not returned yet.
    internal static async Task<List<DiffPage>> ReadAllPagesAsync(
        GitRunner runner,
        Ep08Repo repo,
        DiffPageBudget budget,
        IReadOnlyList<FileChange> changes,
        bool range,
        DiffOptions? options = null
    )
    {
        var pages = new List<DiffPage>();
        var returned = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<FileChange> left = changes;
        for (var guard = 0; guard < 5000; guard++)
        {
            var page = await PageAsync(runner, repo, budget, left, range, options);
            pages.Add(page);
            foreach (var file in page.Files)
                returned.Add(KeyOf(file));
            if (page.Complete)
                return pages;
            Assert.NotEmpty(page.Files);
            left = [.. changes.Where(change => !returned.Contains(change.Path))];
        }
        throw new InvalidOperationException("The pages never completed.");
    }

    // The raw bytes of the commit's patch, limited to the paths when named, from the arguments the page reader runs.
    internal static async Task<long> WholePatchBytesAsync(GitRunner runner, Ep08Repo repo, IEnumerable<string>? paths = null)
    {
        long total = 0;
        string[] revisions =
            repo.Commit.Parents.Count > 0
                ? [repo.Commit.Parents[0], repo.Commit.Sha]
                : ["--root", "--no-commit-id", repo.Commit.Sha];
        string[] pathspecs = paths is null ? [] : [.. paths.Select(path => ":(literal)" + path)];
        var result = await runner.RunStreamingAsync(
            new GitInvocation(
                repo.Layout.CommandDirectory,
                [.. GitDiff.PatchArguments(new DiffOptions()), "--no-renames", .. revisions, "--", .. pathspecs]
            ),
            chunk =>
            {
                total += chunk.Length;
                return true;
            }
        );
        Assert.True(result.Success, result.StandardError);
        return total;
    }

    // The size of a command line after Windows quoting, a space after each argument.
    internal static int QuotedLength(IEnumerable<string> arguments) =>
        arguments.Sum(argument =>
        {
            if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
                return argument.Length + 1;
            var length = 3;
            var backslashes = 0;
            foreach (var c in argument)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                length += c == '"' ? (backslashes * 2) + 2 : backslashes + 1;
                backslashes = 0;
            }
            return length + (backslashes * 2);
        });

    internal static Ep08Script FiveThousandFiles()
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000).File("a-first.txt", "x\n").Commit("change", 1_700_000_001);
        for (var i = 0; i < 5000; i++)
            script.File($"f{i:D4}.txt", Lines($"f{i}", 200));
        return script;
    }

    private static readonly string TwoMebibyteLine = new('z', 62);

    // 300 files that share one 2 MiB blob, so the script stays small while git prints 600 MiB of patch.
    internal static Ep08Script ThreeHundredLargeFiles()
    {
        var content = string.Concat(Enumerable.Repeat(TwoMebibyteLine + "\n", (2 * MiB) / 63));
        var script = new Ep08Script().Blob(1, content).Commit("base", 1_700_000_000).File("a-first.txt", "x\n");
        script.Commit("change", 1_700_000_001);
        for (var i = 0; i < 300; i++)
            script.FileOfBlob($"big{i:D3}.txt", 1);
        return script;
    }

    internal const int LargeFileBytes = ((2 * MiB) / 63) * 63;
}

// A1, A3, A10: the budget of a page, for a commit and for a range.
public sealed class Ep08PageBudgetAcceptanceTests : IDisposable
{
    private static readonly DiffPageBudget Budget = new(20_000, 4 * Ep08Support.MiB);

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task PageStopsWithinTheBudgetAsync(bool range, bool named)
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", Ep08Support.FiveThousandFiles());
        Assert.Equal(5000, repo.Changes.Count);
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        GitRunResult? run = null;
        GitDiff.PatchRunForTest.Value = result => run ??= result;

        DiffPage page;
        try
        {
            page = await Ep08Support.PageAsync(runner, repo, Budget, named ? repo.Changes : null, range);
        }
        finally
        {
            GitDiff.PatchRunForTest.Value = null;
        }

        Assert.False(page.Complete);
        Assert.NotEmpty(page.Files);
        Assert.True(page.Files.Sum(Ep08Support.LineCount) <= 20_000);
        Assert.True(page.Files.Sum(Ep08Support.TextBytes) <= 4L * Ep08Support.MiB);
        // 200 lines a file: a page that stopped early on something else than the budget would hold far fewer.
        Assert.True(page.Files.Count >= 90, $"the page holds {page.Files.Count} files");
        Assert.All(page.Files, file => Assert.False(file.IsTruncated));
        Assert.Contains(observer.Completed, completed => completed.StopReason == GitRunStopReason.Budget && completed.Cancelled);
        Assert.NotNull(run);
        // Every added line is at least 12 bytes: the whole patch is over 12 MB, and git is stopped long before it.
        Assert.True(run.StandardOutputBytesRead < 4_000_000, $"git was read for {run.StandardOutputBytesRead} bytes");
    }

    [Fact]
    public Task a1_a_5000_file_commit_returns_one_page_and_git_stops_early() =>
        PageStopsWithinTheBudgetAsync(range: false, named: false);

    [Fact]
    public Task a1_named_changes_of_a_5000_file_commit_return_one_page_and_git_stops_early() =>
        PageStopsWithinTheBudgetAsync(range: false, named: true);

    [Fact]
    public Task a10_a_range_of_5000_files_returns_one_page_and_git_stops_early() =>
        PageStopsWithinTheBudgetAsync(range: true, named: false);

    private async Task PageStopsAfterEightTimesTheBytesAsync(bool range)
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", Ep08Support.ThreeHundredLargeFiles());
        Assert.Equal(300, repo.Changes.Count);
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        DiffPage page;
        try
        {
            page = await Ep08Support.PageAsync(runner, repo, Budget, null, range);
        }
        finally
        {
            GitDiff.PatchRunForTest.Value = null;
        }

        var run = Assert.Single(runs);
        var scanLimit = 8L * Budget.MaxBytes;
        Assert.True(run.StandardOutputBytesRead >= scanLimit, $"git was read for {run.StandardOutputBytesRead} bytes");
        Assert.True(
            run.StandardOutputBytesRead <= scanLimit + (4L * Ep08Support.MiB),
            $"git was read for {run.StandardOutputBytesRead} bytes"
        );
        Assert.False(page.Complete);
        Assert.NotEmpty(page.Files);
        Assert.True(page.Files.Count < 300);
        Assert.All(
            page.Files,
            file =>
            {
                Assert.True(file.IsTruncated, file.NewPath);
                Assert.True(Ep08Support.LineCount(file) <= 5000);
                Assert.True(Ep08Support.TextBytes(file) <= Ep08Support.MiB);
            }
        );
        Assert.Contains(observer.Completed, completed => completed.StopReason == GitRunStopReason.Budget && completed.Cancelled);
    }

    [Fact]
    public Task a1_a_page_of_300_large_files_stops_at_8_times_its_byte_budget_and_returns_them_truncated() =>
        PageStopsAfterEightTimesTheBytesAsync(range: false);

    [Fact]
    public Task a10_a_range_page_of_300_large_files_stops_at_8_times_its_byte_budget_and_returns_them_truncated() =>
        PageStopsAfterEightTimesTheBytesAsync(range: true);

    private async Task<(Ep08Repo Repo, IReadOnlyList<FileChange> Changes)> FirstFileFixtureAsync(
        string name,
        int firstLines,
        int othersLines
    )
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000).File("keep.txt", "x\n").Commit("change", 1_700_000_001);
        script.File("a-first.txt", Ep08Support.Lines("first", firstLines));
        for (var i = 0; i < 5; i++)
            script.File($"b{i}.txt", Ep08Support.Lines($"b{i}", othersLines));
        var repo = await Ep08Support.ImportAsync(_environment, name, script);
        Assert.Equal("a-first.txt", repo.Changes[0].Path);
        return (repo, repo.Changes);
    }

    private async Task FirstFileIsKeptAsync(bool range, int firstLines, DiffPageBudget budget, bool firstIsTruncated)
    {
        var (repo, changes) = await FirstFileFixtureAsync("repo", firstLines, othersLines: 10);

        var page = await Ep08Support.PageAsync(_environment.Runner, repo, budget, changes, range);

        var first = page.Files[0];
        Assert.Equal("a-first.txt", Ep08Support.KeyOf(first));
        Assert.Equal(firstIsTruncated, first.IsTruncated);
        var whole = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            repo.Layout,
            repo.Commit,
            "a-first.txt",
            new DiffOptions()
        );
        Assert.Equal(Ep08Support.Whole(whole!), Ep08Support.Whole(first));
        Assert.True(Ep08Support.LineCount(first) <= 5000);
        Assert.True(Ep08Support.TextBytes(first) <= Ep08Support.MiB);
        if (!firstIsTruncated)
            Assert.Equal(firstLines, Ep08Support.LineCount(first));
        if (!firstIsTruncated)
            Assert.False(page.Complete);
        if (page.Complete)
            return;
        var returned = page.Files.Select(Ep08Support.KeyOf).ToHashSet();
        var next = await Ep08Support.PageAsync(
            _environment.Runner,
            repo,
            budget,
            [.. changes.Where(change => !returned.Contains(change.Path))],
            range
        );
        Assert.NotEmpty(next.Files);
        Assert.DoesNotContain(next.Files, file => Ep08Support.KeyOf(file) == "a-first.txt");
    }

    [Fact]
    public Task a3_a_first_file_over_the_line_budget_is_kept_whole() =>
        FirstFileIsKeptAsync(
            range: false,
            firstLines: 3000,
            new DiffPageBudget(1000, 4 * Ep08Support.MiB),
            firstIsTruncated: false
        );

    [Fact]
    public Task a3_a_first_file_over_the_byte_budget_is_kept_whole() =>
        FirstFileIsKeptAsync(range: false, firstLines: 3000, new DiffPageBudget(100_000, 2000), firstIsTruncated: false);

    [Fact]
    public Task a3_a_first_file_over_the_per_file_limits_is_kept_truncated() =>
        FirstFileIsKeptAsync(
            range: false,
            firstLines: 6000,
            new DiffPageBudget(1000, 4 * Ep08Support.MiB),
            firstIsTruncated: true
        );

    [Fact]
    public Task a10_a_range_page_keeps_a_first_file_over_the_line_budget_whole() =>
        FirstFileIsKeptAsync(
            range: true,
            firstLines: 3000,
            new DiffPageBudget(1000, 4 * Ep08Support.MiB),
            firstIsTruncated: false
        );

    [Fact]
    public Task a10_a_range_page_keeps_a_first_file_over_the_byte_budget_whole() =>
        FirstFileIsKeptAsync(range: true, firstLines: 3000, new DiffPageBudget(100_000, 2000), firstIsTruncated: false);

    [Fact]
    public Task a10_a_range_page_keeps_a_first_file_over_the_per_file_limits_truncated() =>
        FirstFileIsKeptAsync(
            range: true,
            firstLines: 6000,
            new DiffPageBudget(1000, 4 * Ep08Support.MiB),
            firstIsTruncated: true
        );
}

// A2, A4, A5, A6, A7, A8, A10, A37, A39: what pages return and how they are read.
public sealed class Ep08PageContentAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    // 116 changes of every kind: modified (two hunks), a mode change, deleted, renamed with edits, and added.
    private static Ep08Script MixedCommit(bool thirdCommit)
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000);
        for (var i = 0; i < 40; i++)
            script.File($"mod/m{i:D3}.txt", Ep08Support.Lines($"m{i}", 30));
        for (var i = 0; i < 20; i++)
            script.File($"del/d{i:D3}.txt", Ep08Support.Lines($"d{i}", 25));
        for (var i = 0; i < 15; i++)
            script.File($"old/r{i:D3}.txt", Ep08Support.Lines($"r{i}", 40));
        script.File("exec/x000.sh", "echo one\n");
        script.Commit("change", 1_700_000_001);
        for (var i = 0; i < 40; i++)
            script.File(
                $"mod/m{i:D3}.txt",
                Ep08Support
                    .Lines($"m{i}", 30)
                    .Replace($"m{i} line 10", $"m{i} edited 10")
                    .Replace($"m{i} line 20", $"m{i} edited 20")
            );
        for (var i = 0; i < 20; i++)
            script.Delete($"del/d{i:D3}.txt");
        for (var i = 0; i < 15; i++)
            script
                .Rename($"old/r{i:D3}.txt", $"new/s{i:D3}.txt")
                .File($"new/s{i:D3}.txt", Ep08Support.Lines($"r{i}", 40).Replace($"r{i} line 5", $"r{i} moved 5"));
        for (var i = 0; i < 40; i++)
            script.File($"add/a{i:D3}.txt", Ep08Support.Lines($"a{i}", 35));
        script.File("exec/x000.sh", "echo one\n", "100755");
        if (thirdCommit)
        {
            script.Commit("again", 1_700_000_002);
            for (var i = 0; i < 40; i += 2)
                script.File($"mod/m{i:D3}.txt", Ep08Support.Lines($"m{i}", 30).Replace($"m{i} line 10", $"m{i} edited twice 10"));
        }
        return script;
    }

    private async Task PagesYieldEveryFileOnceAsync(bool range)
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", MixedCommit(thirdCommit: range));
        var from = range ? "HEAD~2" : "HEAD~1";
        var changes = range ? await Ep08Support.RangeChangesAsync(_environment, repo.Path, from, "HEAD") : repo.Changes;
        Assert.True(changes.Count >= 100, $"{changes.Count} changes");
        var runner = _environment.Runner;
        var budget = new DiffPageBudget(600, 4 * Ep08Support.MiB);
        async Task<DiffPage> Page(IReadOnlyList<FileChange> named) =>
            range
                ? await GitDiff.ReadRangePageAsync(runner, repo.Layout, from, "HEAD", new DiffOptions(), budget, named)
                : await GitDiff.ReadCommitPageAsync(runner, repo.Layout, repo.Commit, new DiffOptions(), budget, named);

        var files = new List<FileDiff>();
        var pages = 0;
        var left = changes;
        while (true)
        {
            var page = await Page(left);
            pages++;
            files.AddRange(page.Files);
            if (page.Complete)
                break;
            Assert.NotEmpty(page.Files);
            var returned = files.Select(Ep08Support.KeyOf).ToHashSet();
            left = [.. changes.Where(change => !returned.Contains(change.Path))];
            Assert.True(pages < 500);
        }

        Assert.True(pages > 3, $"{pages} pages");
        Assert.Equal(
            changes.Select(change => change.Path).Order(StringComparer.Ordinal),
            files.Select(Ep08Support.KeyOf).Order(StringComparer.Ordinal)
        );
        Assert.Equal(files.Count, files.Select(Ep08Support.KeyOf).Distinct().Count());
        var expected = await Task.WhenAll(
            files.Select(async file =>
            {
                var path = Ep08Support.KeyOf(file);
                if (range)
                    return null;
                return await GitDiff.ReadCommitFileAsync(runner, repo.Layout, repo.Commit, path, new DiffOptions());
            })
        );
        if (range)
        {
            var whole = await GitDiff.ReadRangeAsync(runner, repo.Layout, from, "HEAD", new DiffOptions());
            var byKey = whole.ToDictionary(Ep08Support.KeyOf);
            Assert.Equal(whole.Count, files.Count);
            foreach (var file in files)
                Assert.Equal(Ep08Support.Whole(byKey[Ep08Support.KeyOf(file)]), Ep08Support.Whole(file));
            return;
        }
        for (var i = 0; i < files.Count; i++)
        {
            Assert.NotNull(expected[i]);
            Assert.Equal(Ep08Support.Whole(expected[i]!), Ep08Support.Whole(files[i]));
        }
    }

    [Fact]
    public Task a2_pages_one_after_another_yield_every_file_once_equal_to_its_single_read() =>
        PagesYieldEveryFileOnceAsync(range: false);

    [Fact]
    public Task a10_range_pages_one_after_another_yield_every_file_once_equal_to_the_whole_range_read() =>
        PagesYieldEveryFileOnceAsync(range: true);

    // A page never ends between the sections of a type change, whatever its budget.
    private async Task TypeChangeIsNeverSplitAsync(bool range)
    {
        var script = new Ep08Script()
            .Commit("base", 1_700_000_000)
            .File("p1.txt", Ep08Support.Lines("p1", 12))
            .File("p2-type.txt", Ep08Support.Lines("type", 60))
            .File("p3.txt", Ep08Support.Lines("p3", 12))
            .Commit("change", 1_700_000_001)
            .File("p1.txt", Ep08Support.Lines("p1", 12).Replace("p1 line 5", "p1 edited 5"))
            .File("p2-type.txt", "p1.txt", "120000")
            .File("p3.txt", Ep08Support.Lines("p3", 12).Replace("p3 line 5", "p3 edited 5"));
        var repo = await Ep08Support.ImportAsync(_environment, "repo", script);
        Assert.Equal(ChangeKind.TypeChanged, Assert.Single(repo.Changes, change => change.Path == "p2-type.txt").Kind);
        var single = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            repo.Layout,
            repo.Commit,
            "p2-type.txt",
            new DiffOptions()
        );
        Assert.NotNull(single);
        Assert.Equal(ChangeKind.TypeChanged, single.Kind);
        Assert.Contains(single.Hunks.SelectMany(hunk => hunk.Lines), line => line.Kind == DiffLineKind.Deleted);
        Assert.Contains(single.Hunks.SelectMany(hunk => hunk.Lines), line => line.Kind == DiffLineKind.Added);
        var expected = Ep08Support.Whole(single);

        var budgets = Enumerable
            .Range(1, 90)
            .Select(lines => new DiffPageBudget(lines, 4 * Ep08Support.MiB))
            .Concat(Enumerable.Range(1, 60).Select(step => new DiffPageBudget(100_000, step * 40)))
            .ToArray();
        var failures = new ConcurrentQueue<string>();
        await Parallel.ForEachAsync(
            budgets,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            async (budget, _) =>
            {
                var pages = await Ep08Support.ReadAllPagesAsync(_environment.Runner, repo, budget, repo.Changes, range);
                var files = pages.SelectMany(page => page.Files).ToList();
                var typed = files.Where(file => Ep08Support.KeyOf(file) == "p2-type.txt").ToList();
                var describe = $"budget {budget}";
                if (typed.Count != 1)
                    failures.Enqueue($"{describe}: {typed.Count} diffs of the type change");
                else if (Ep08Support.Whole(typed[0]) != expected)
                    failures.Enqueue($"{describe}: the type change is not whole: {Ep08Support.Whole(typed[0])}");
                if (files.Count != 3)
                    failures.Enqueue($"{describe}: {files.Count} files");
            }
        );

        Assert.Empty(failures);
    }

    [Fact]
    public Task a4_a_type_change_comes_back_whole_on_one_page_whatever_the_budget() => TypeChangeIsNeverSplitAsync(range: false);

    [Fact]
    public Task a10_a_range_type_change_comes_back_whole_on_one_page_whatever_the_budget() =>
        TypeChangeIsNeverSplitAsync(range: true);

    // 1,200 deletes and 1,200 similar adds under different names; git's rename limit is below the pair count.
    private static Ep08Script DeletesAndAdds()
    {
        const string common =
            "shared line 00\nshared line 01\nshared line 02\nshared line 03\nshared line 04\nshared line 05\nshared line 06\nshared line 07\nshared line 08\nshared line 09\nshared line 10\nshared line 11\nshared line 12\nshared line 13\nshared line 14\nshared line 15\nshared line 16\nshared line 17\nshared line 18\nshared line 19\n";
        var script = new Ep08Script().Commit("base", 1_700_000_000);
        for (var i = 0; i < 1200; i++)
            script.File($"d/del-{i:D4}.txt", common + $"old unique {i}\n");
        script.Commit("swap", 1_700_000_001);
        for (var i = 0; i < 1200; i++)
            script.Delete($"d/del-{i:D4}.txt").File($"e/add-{i:D4}.txt", common + $"new unique {i}\n");
        return script;
    }

    [Fact]
    public async Task a5_files_that_name_status_lists_as_deletes_and_adds_never_page_as_renames()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", DeletesAndAdds(), "diff.renameLimit=500");
        Assert.Equal(1200, repo.Changes.Count(change => change.Kind == ChangeKind.Deleted));
        Assert.Equal(1200, repo.Changes.Count(change => change.Kind == ChangeKind.Added));
        Assert.DoesNotContain(repo.Changes, change => change.OldPath is not null || change.Kind == ChangeKind.Renamed);

        var pages = await Ep08Support.ReadAllPagesAsync(
            _environment.Runner,
            repo,
            new DiffPageBudget(4000, 4 * Ep08Support.MiB),
            repo.Changes,
            range: false
        );

        var files = pages.SelectMany(page => page.Files).ToList();
        Assert.True(pages.Count > 8, $"{pages.Count} pages");
        Assert.Equal(2400, files.Count);
        Assert.Equal(2400, files.Select(Ep08Support.KeyOf).Distinct().Count());
        Assert.DoesNotContain(files, file => file.Kind == ChangeKind.Renamed || file.Similarity is not null);
        Assert.Equal(1200, files.Count(file => file.Kind == ChangeKind.Added && file.OldPath is null));
        Assert.Equal(1200, files.Count(file => file.Kind == ChangeKind.Deleted && file.NewPath is null));
    }

    [Fact]
    public async Task a6_named_rename_pairs_come_back_as_renames_with_their_similarity()
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000);
        for (var i = 0; i < 12; i++)
            script.File($"src/s{i:D2}.txt", Ep08Support.Lines($"s{i}", 20));
        script.File("plain.txt", "p\n");
        script.Commit("move", 1_700_000_001);
        for (var i = 0; i < 12; i++)
        {
            var content = Ep08Support.Lines($"s{i}", 20);
            for (var edit = 0; edit < i % 6; edit++)
                content = content.Replace($"s{i} line {edit * 3}\n", $"s{i} changed {edit}\n");
            script.Rename($"src/s{i:D2}.txt", $"dst/n{i:D2}.txt").File($"dst/n{i:D2}.txt", content);
        }
        script.File("plain.txt", "p\nq\n");
        var repo = await Ep08Support.ImportAsync(_environment, "repo", script);
        var renames = repo.Changes.Where(change => change.Kind == ChangeKind.Renamed).ToList();
        Assert.Equal(12, renames.Count);
        Assert.True(renames.Select(rename => rename.Similarity).Distinct().Count() >= 4);

        var page = await GitDiff.ReadCommitPageAsync(
            _environment.Runner,
            repo.Layout,
            repo.Commit,
            new DiffOptions(),
            new DiffPageBudget(20_000, 4 * Ep08Support.MiB),
            renames
        );

        Assert.True(page.Complete);
        Assert.Equal(renames.Count, page.Files.Count);
        foreach (var (file, change) in page.Files.Zip(renames))
        {
            Assert.Equal(ChangeKind.Renamed, file.Kind);
            Assert.Equal(change.OldPath, file.OldPath);
            Assert.Equal(change.Path, file.NewPath);
            Assert.Equal(change.Similarity, file.Similarity);
            var single = await GitDiff.ReadCommitFileAsync(
                _environment.Runner,
                repo.Layout,
                repo.Commit,
                change.Path,
                new DiffOptions()
            );
            Assert.Equal(Ep08Support.Whole(single!), Ep08Support.Whole(file));
        }
    }

    [Fact]
    public async Task a7_a_completed_page_naming_only_whitespace_only_files_returns_no_files()
    {
        var script = new Ep08Script()
            .Commit("base", 1_700_000_000)
            .File("ws/a.txt", "one\n  two\nthree\n")
            .File("ws/b.txt", "alpha\nbeta\n")
            .File("real/c.txt", "c1\nc2\n")
            .Commit("whitespace", 1_700_000_001)
            .File("ws/a.txt", "one\n\ttwo  \nthree\n")
            .File("ws/b.txt", "alpha  \n beta\n")
            .File("real/c.txt", "c1\nc2 changed\n");
        var repo = await Ep08Support.ImportAsync(_environment, "repo", script);
        Assert.Equal(3, repo.Changes.Count);
        var options = new DiffOptions { IgnoreWhitespace = true };
        var budget = new DiffPageBudget(20_000, 4 * Ep08Support.MiB);
        var whitespaceOnly = repo.Changes.Where(change => change.Path.StartsWith("ws/", StringComparison.Ordinal)).ToList();

        var empty = await GitDiff.ReadCommitPageAsync(
            _environment.Runner,
            repo.Layout,
            repo.Commit,
            options,
            budget,
            whitespaceOnly
        );
        var all = await GitDiff.ReadCommitPageAsync(_environment.Runner, repo.Layout, repo.Commit, options, budget, repo.Changes);

        Assert.Empty(empty.Files);
        Assert.True(empty.Complete);
        Assert.Equal("real/c.txt", Ep08Support.KeyOf(Assert.Single(all.Files)));
        Assert.True(all.Complete);
    }

    [Fact]
    public async Task a8_pathspecs_for_2000_long_paths_run_in_batches_under_24000_characters()
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000).File("keep.txt", "x\n").Commit("many", 1_700_000_001);
        const string directory = "module-aaaaaaaaaaaaaaaaaaaa/section-bbbbbbbbbbbbbbbbbbbb/component-cccccccccccccccccccc";
        for (var i = 0; i < 2000; i++)
            script.File($"{directory}/file-{i:D4}-with-a-rather-long-name-padding.txt", $"content {i}\n");
        var repo = await Ep08Support.ImportAsync(_environment, "repo", script);
        Assert.Equal(2000, repo.Changes.Count);
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        var budget = new DiffPageBudget(1_000_000, 100 * Ep08Support.MiB);

        var page = await GitDiff.ReadCommitPageAsync(runner, repo.Layout, repo.Commit, new DiffOptions(), budget, repo.Changes);

        Assert.True(page.Complete);
        Assert.Equal(2000, page.Files.Count);
        Assert.Equal(repo.Changes.Select(change => change.Path), page.Files.Select(Ep08Support.KeyOf));
        var runs = observer.Started;
        var specCharacters = repo.Changes.Sum(change => ":(literal)".Length + change.Path.Length + 1);
        Assert.True(runs.Length >= (specCharacters / 24_000) + 1, $"{runs.Length} runs for {specCharacters} characters");
        foreach (var run in runs)
            Assert.True(
                Ep08Support.QuotedLength(run.Arguments) < 24_000,
                $"a run of {Ep08Support.QuotedLength(run.Arguments)} characters"
            );

        var shorter = repo.Changes.Take(40).ToList();
        observer.Clear();
        var short100 = await GitDiff.ReadCommitPageAsync(runner, repo.Layout, repo.Commit, new DiffOptions(), budget, shorter);
        Assert.Single(observer.Started);
        Assert.True(short100.Complete);
        Assert.Equal(40, short100.Files.Count);
        for (var i = 0; i < 40; i++)
            Assert.Equal(Ep08Support.Whole(short100.Files[i]), Ep08Support.Whole(page.Files[i]));
        var whole = await GitDiff.ReadCommitAsync(_environment.Runner, repo.Layout, repo.Commit, new DiffOptions());
        Assert.Equal(
            whole.Select(Ep08Support.Whole).Order(StringComparer.Ordinal),
            page.Files.Select(Ep08Support.Whole).Order(StringComparer.Ordinal)
        );
    }

    // 300 changes: a rename, then a plain add, and so on. The renames' sources are in the base commit.
    private static Ep08Script RenamesAndAdds()
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000);
        for (var i = 0; i < 150; i++)
            script.File($"src/s{i:D3}.txt", Ep08Support.Lines($"s{i}", 20));
        for (var i = 0; i < 20; i++)
            script.File($"mod/m{i:D3}.txt", Ep08Support.Lines($"m{i}", 10));
        script.Commit("change", 1_700_000_001);
        for (var i = 0; i < 150; i++)
            script
                .Rename($"src/s{i:D3}.txt", $"dst/r{i:D3}.txt")
                .File($"dst/r{i:D3}.txt", Ep08Support.Lines($"s{i}", 20).Replace($"s{i} line 3\n", $"s{i} edited 3\n"))
                .File($"add/a{i:D3}.txt", Ep08Support.Lines($"a{i}", 5));
        for (var i = 0; i < 20; i++)
            script.File($"mod/m{i:D3}.txt", Ep08Support.Lines($"m{i}", 10).Replace($"m{i} line 4", $"m{i} edited 4"));
        return script;
    }

    [Fact]
    public async Task a39_a_page_of_alternating_renames_and_adds_starts_at_most_8_git_runs()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", RenamesAndAdds());
        var renames = repo.Changes.Where(change => change.Kind == ChangeKind.Renamed).ToList();
        var adds = repo.Changes.Where(change => change.Kind == ChangeKind.Added).ToList();
        Assert.Equal(150, renames.Count);
        Assert.Equal(150, adds.Count);
        FileChange[] alternating = [.. renames.Zip(adds).SelectMany(pair => new[] { pair.First, pair.Second })];
        Assert.Equal(300, alternating.Length);
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        var budget = new DiffPageBudget(1_000_000, 100 * Ep08Support.MiB);

        var returned = new List<FileDiff>();
        IReadOnlyList<FileChange> left = alternating;
        var pages = 0;
        while (true)
        {
            observer.Clear();
            var page = await GitDiff.ReadCommitPageAsync(runner, repo.Layout, repo.Commit, new DiffOptions(), budget, left);
            pages++;
            Assert.True(observer.Started.Length <= 8, $"a page started {observer.Started.Length} runs");
            returned.AddRange(page.Files);
            if (page.Complete)
                break;
            Assert.NotEmpty(page.Files);
            var done = returned.Select(Ep08Support.KeyOf).ToHashSet();
            left = [.. alternating.Where(change => !done.Contains(change.Path))];
            Assert.True(pages < 200);
        }

        Assert.True(pages > 1);
        Assert.Equal(alternating.Select(change => change.Path), returned.Select(Ep08Support.KeyOf));
        for (var i = 0; i < alternating.Length; i++)
        {
            Assert.Equal(alternating[i].Kind, returned[i].Kind);
            Assert.Equal(alternating[i].Similarity, returned[i].Similarity);
        }
    }

    [Fact]
    public async Task a39_modified_entries_join_the_open_run()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", RenamesAndAdds());
        var renames = repo.Changes.Where(change => change.Kind == ChangeKind.Renamed).ToList();
        var adds = repo.Changes.Where(change => change.Kind == ChangeKind.Added).ToList();
        var modified = repo.Changes.Where(change => change.Kind == ChangeKind.Modified).ToList();
        Assert.Equal(20, modified.Count);
        FileChange[] named =
        [
            renames[0],
            modified[0],
            renames[1],
            modified[1],
            renames[2],
            modified[2],
            adds[0],
            modified[3],
            adds[1],
            modified[4],
            adds[2],
            modified[5],
        ];
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);

        var page = await GitDiff.ReadCommitPageAsync(
            runner,
            repo.Layout,
            repo.Commit,
            new DiffOptions(),
            new DiffPageBudget(1_000_000, 100 * Ep08Support.MiB),
            named
        );

        Assert.True(page.Complete);
        Assert.Equal(
            named.Select(change => change.Path).Order(StringComparer.Ordinal),
            page.Files.Select(Ep08Support.KeyOf).Order(StringComparer.Ordinal)
        );
        Assert.Equal(2, observer.Started.Length);
    }

    private async Task<Ep08Repo> TraceFixtureAsync(string name)
    {
        var script = new Ep08Script().Commit("base", 1_700_000_000).File("keep.txt", "x\n").Commit("change", 1_700_000_001);
        for (var i = 0; i < 47; i++)
            script.File($"t{i:D2}.txt", Ep08Support.Lines($"t{i}", 23));
        return await Ep08Support.ImportAsync(_environment, name, script);
    }

    private static int KeptLines(DiffPage page) => page.Files.Sum(Ep08Support.LineCount);

    [Fact]
    public async Task a37_a_page_writes_one_trace_line_with_its_counts_and_its_stop_reason()
    {
        var repo = await TraceFixtureAsync("repo");
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        using var listener = new Ep08TraceListener();
        Trace.Listeners.Add(listener);
        DiffPage complete;
        DiffPage stopped;
        try
        {
            complete = await GitDiff.ReadCommitPageAsync(
                runner,
                repo.Layout,
                repo.Commit,
                new DiffOptions(),
                new DiffPageBudget(20_000, 4 * Ep08Support.MiB),
                repo.Changes
            );
            stopped = await GitDiff.ReadCommitPageAsync(
                runner,
                repo.Layout,
                repo.Commit,
                new DiffOptions(),
                new DiffPageBudget(500, 4 * Ep08Support.MiB),
                repo.Changes
            );
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.True(complete.Complete);
        Assert.Equal(47, complete.Files.Count);
        Assert.Equal(47 * 23, KeptLines(complete));
        Assert.False(stopped.Complete);
        Assert.Equal(21, stopped.Files.Count);
        Assert.Equal(21 * 23, KeptLines(stopped));
        long completeBytes = await Ep08Support.WholePatchBytesAsync(_environment.Runner, repo);
        long stoppedBytes = await Ep08Support.WholePatchBytesAsync(
            _environment.Runner,
            repo,
            stopped.Files.Select(Ep08Support.KeyOf)
        );
        Assert.True(stoppedBytes < completeBytes);
        var completeLine = Assert.Single(
            listener.Lines,
            line => line.Contains($"kept 1081 lines and {completeBytes} bytes", StringComparison.Ordinal)
        );
        Assert.Contains("47", completeLine, StringComparison.Ordinal);
        Assert.Contains("complete", completeLine, StringComparison.OrdinalIgnoreCase);
        var stoppedLine = Assert.Single(
            listener.Lines,
            line => line.Contains($"kept 483 lines and {stoppedBytes} bytes", StringComparison.Ordinal)
        );
        Assert.Contains("47", stoppedLine, StringComparison.Ordinal);
        Assert.Contains("21", stoppedLine, StringComparison.Ordinal);
        Assert.Contains("budget", stoppedLine, StringComparison.OrdinalIgnoreCase);
        // Cancelled is true only when git was still running at the stop, and git can write this small diff and exit
        // before the page stops reading, so the stopped run is found by its stop reason.
        Assert.Equal(
            GitRunStopReason.Budget,
            Assert.Single(observer.Completed, run => run.StopReason != GitRunStopReason.None).StopReason
        );
        Assert.False(Assert.Single(observer.Completed, run => run.StopReason == GitRunStopReason.None).Cancelled);
    }

    [Fact]
    public async Task a37_a_page_cancelled_while_git_runs_writes_a_cancelled_trace_line()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", Ep08Support.ThreeHundredLargeFiles());
        Assert.Equal(300, repo.Changes.Count);
        using var cancel = new CancellationTokenSource();
        var observer = new Ep08Observer
        {
            OnRunStarted = () =>
            {
                // Another page cancelled at the same time, as a concurrent test's would be: the listener is process-wide.
                GitTrace.Information("diff page: requested all files, returned 0, kept 0 lines and 0 bytes, stop cancelled");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(250);
                    await cancel.CancelAsync();
                });
            },
        };
        var runner = Ep08Support.Observed(_environment, observer);
        using var listener = new Ep08TraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GitDiff.ReadCommitPageAsync(
                    runner,
                    repo.Layout,
                    repo.Commit,
                    new DiffOptions(),
                    new DiffPageBudget(int.MaxValue, int.MaxValue),
                    repo.Changes,
                    cancel.Token
                )
            );
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        // a39, the other test that names 300 files, never cancels.
        var line = Assert.Single(
            listener.Lines,
            line =>
                line.Contains("requested 300 ", StringComparison.Ordinal)
                && line.Contains("cancel", StringComparison.OrdinalIgnoreCase)
        );
        Assert.DoesNotContain("budget", line, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(GitRunStopReason.Cancelled, Assert.Single(observer.Completed).StopReason);
    }
}

// A9, A35: the reads that existed before the page methods, and the untracked read.
public sealed class Ep08ExistingReadsAcceptanceTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private static string TwentyLines(string a = "", string b = "") =>
        string.Concat(
            Enumerable
                .Range(1, 20)
                .Select(i =>
                    (
                        i == 2 ? $"L{i}{a}"
                        : i == 19 ? $"L{i}{b}"
                        : $"l{i}"
                    ) + "\n"
                )
        );

    [Fact]
    public void a9_diff_options_has_the_four_members_it_had()
    {
        var members = typeof(DiffOptions)
            .GetProperties()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["ContextLines", "IgnoreWhitespace", "MaxBytes", "MaxLines"], members);
        Assert.Empty(typeof(DiffOptions).GetFields());
        var defaults = new DiffOptions();
        Assert.Equal(
            (3, false, 5000, 1_048_576),
            (defaults.ContextLines, defaults.IgnoreWhitespace, defaults.MaxLines, defaults.MaxBytes)
        );
    }

    [Fact]
    public async Task a9_the_commit_range_and_file_reads_return_what_they_returned_before()
    {
        byte[] binaryBefore = [1, 2, 0, 3, 4];
        byte[] binaryAfter = [1, 2, 0, 3, 5, 6];
        var script = new Ep08Script()
            .Commit("base", 1_700_000_000)
            .File("mod.txt", TwentyLines().Replace("L2", "l2").Replace("L19", "l19"))
            .File("gone.txt", "bye\n")
            .File("old-name.txt", Ep08Support.Lines("moved", 20))
            .File("bin.dat", binaryBefore)
            .File("exec.sh", "echo hi\n")
            .File("big.txt", Ep08Support.Lines("old", 10))
            .Commit("change", 1_700_000_001)
            .File("mod.txt", TwentyLines())
            .Delete("gone.txt")
            .Rename("old-name.txt", "new-name.txt")
            .File("new-name.txt", Ep08Support.Lines("moved", 20).Replace("moved line 7\n", "moved edited 7\n"))
            .File("bin.dat", binaryAfter)
            .File("exec.sh", "echo hi\n", "100755")
            .File("big.txt", Ep08Support.Lines("new", 10))
            .File("added.txt", "a1\na2\na3\n");
        var repo = await Ep08Support.ImportAsync(_environment, "repo", script);
        var runner = _environment.Runner;
        var options = new DiffOptions();

        var commit = await GitDiff.ReadCommitAsync(runner, repo.Layout, repo.Commit, options);
        var range = await GitDiff.ReadRangeAsync(runner, repo.Layout, "HEAD~1", "HEAD", options);

        Assert.Equal(7, commit.Count);
        Assert.Equal(commit.Select(Ep08Support.Whole), range.Select(Ep08Support.Whole));
        var byKey = commit.ToDictionary(Ep08Support.KeyOf);
        foreach (var (key, file) in byKey)
        {
            var single = await GitDiff.ReadCommitFileAsync(runner, repo.Layout, repo.Commit, key, options);
            Assert.Equal(Ep08Support.Whole(file), Ep08Support.Whole(single!));
        }

        var mod = byKey["mod.txt"];
        Assert.Equal(
            (ChangeKind.Modified, "mod.txt", "mod.txt", false, false),
            (mod.Kind, mod.OldPath, mod.NewPath, mod.IsBinary, mod.IsTruncated)
        );
        Assert.Equal(2, mod.Hunks.Count);
        Assert.Equal((1, 5, 1, 5), (mod.Hunks[0].OldStart, mod.Hunks[0].OldCount, mod.Hunks[0].NewStart, mod.Hunks[0].NewCount));
        Assert.Equal(
            [
                new DiffLine(DiffLineKind.Context, 1, 1, "l1"),
                new DiffLine(DiffLineKind.Deleted, 2, null, "l2"),
                new DiffLine(DiffLineKind.Added, null, 2, "L2"),
                new DiffLine(DiffLineKind.Context, 3, 3, "l3"),
                new DiffLine(DiffLineKind.Context, 4, 4, "l4"),
                new DiffLine(DiffLineKind.Context, 5, 5, "l5"),
            ],
            mod.Hunks[0].Lines
        );
        Assert.Equal(
            (16, 5, 16, 5),
            (mod.Hunks[1].OldStart, mod.Hunks[1].OldCount, mod.Hunks[1].NewStart, mod.Hunks[1].NewCount)
        );
        Assert.Equal(
            [
                new DiffLine(DiffLineKind.Context, 16, 16, "l16"),
                new DiffLine(DiffLineKind.Context, 17, 17, "l17"),
                new DiffLine(DiffLineKind.Context, 18, 18, "l18"),
                new DiffLine(DiffLineKind.Deleted, 19, null, "l19"),
                new DiffLine(DiffLineKind.Added, null, 19, "L19"),
                new DiffLine(DiffLineKind.Context, 20, 20, "l20"),
            ],
            mod.Hunks[1].Lines
        );

        var added = byKey["added.txt"];
        Assert.Equal((ChangeKind.Added, (string?)null, "added.txt"), (added.Kind, added.OldPath, added.NewPath));
        Assert.Equal(
            [
                new DiffLine(DiffLineKind.Added, null, 1, "a1"),
                new DiffLine(DiffLineKind.Added, null, 2, "a2"),
                new DiffLine(DiffLineKind.Added, null, 3, "a3"),
            ],
            Assert.Single(added.Hunks).Lines
        );

        var gone = byKey["gone.txt"];
        Assert.Equal((ChangeKind.Deleted, "gone.txt", (string?)null), (gone.Kind, gone.OldPath, gone.NewPath));
        Assert.Equal([new DiffLine(DiffLineKind.Deleted, 1, null, "bye")], Assert.Single(gone.Hunks).Lines);

        var renamedLine = (await _environment.GitAsync(repo.Path, "diff-tree", "-r", "--name-status", "-M", "HEAD~1", "HEAD"))
            .Split('\n')
            .Single(line => line.StartsWith('R'));
        var similarity = int.Parse(renamedLine.Split('\t')[0][1..], CultureInfo.InvariantCulture);
        var renamed = byKey["new-name.txt"];
        Assert.Equal(
            (ChangeKind.Renamed, "old-name.txt", "new-name.txt", (int?)similarity),
            (renamed.Kind, renamed.OldPath, renamed.NewPath, renamed.Similarity)
        );
        Assert.Contains(
            renamed.Hunks.SelectMany(hunk => hunk.Lines),
            line => line is { Kind: DiffLineKind.Added, Text: "moved edited 7" }
        );

        var binary = byKey["bin.dat"];
        Assert.True(binary.IsBinary);
        Assert.Empty(binary.Hunks);

        var exec = byKey["exec.sh"];
        Assert.Equal((ChangeKind.Modified, "100644", "100755"), (exec.Kind, exec.OldMode, exec.NewMode));
        Assert.Empty(exec.Hunks);

        var truncated = await GitDiff.ReadCommitFileAsync(
            runner,
            repo.Layout,
            repo.Commit,
            "big.txt",
            new DiffOptions { MaxLines = 4 }
        );
        Assert.True(truncated!.IsTruncated);
        Assert.True(Ep08Support.LineCount(truncated) <= 4);
        var whole = await GitDiff.ReadCommitFileAsync(runner, repo.Layout, repo.Commit, "big.txt", options);
        Assert.False(whole!.IsTruncated);
        Assert.Equal(20, Ep08Support.LineCount(whole));

        var noContext = await GitDiff.ReadCommitFileAsync(
            runner,
            repo.Layout,
            repo.Commit,
            "mod.txt",
            new DiffOptions { ContextLines = 0 }
        );
        Assert.Equal(2, noContext!.Hunks.Count);
        Assert.Equal(
            (2, 1, 2, 1),
            (noContext.Hunks[0].OldStart, noContext.Hunks[0].OldCount, noContext.Hunks[0].NewStart, noContext.Hunks[0].NewCount)
        );
        Assert.Equal(2, noContext.Hunks[0].Lines.Count);
    }

    private async Task<(string Path, Ep08Repo Repo)> UntrackedRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo", "-b", "main");
        await _environment.CommitFileAsync(repository, "tracked.txt", "t\n", "first");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, new Ep08Repo(repository, open.Layout, null!, []));
    }

    // Two mebibytes of text lines, with a NUL written at the given indexes.
    private static byte[] TwoMebibytes(params int[] nulAt)
    {
        var data = new byte[2 * Ep08Support.MiB];
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)(i % 64 == 63 ? '\n' : 'a' + (i % 20));
        foreach (var index in nulAt)
            data[index] = 0;
        return data;
    }

    [Fact]
    public async Task a35_an_untracked_file_over_max_bytes_with_a_nul_in_its_first_8000_bytes_reads_as_binary()
    {
        var (repository, repo) = await UntrackedRepositoryAsync();
        await File.WriteAllBytesAsync(Path.Combine(repository, "early.dat"), TwoMebibytes(100));
        await File.WriteAllBytesAsync(Path.Combine(repository, "edge.dat"), TwoMebibytes(7999));

        foreach (var name in new[] { "early.dat", "edge.dat" })
        {
            var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, repo.Layout, name, new DiffOptions());

            Assert.NotNull(diff);
            Assert.True(diff.IsBinary, name);
            Assert.False(diff.IsTruncated, name);
            Assert.Equal(ChangeKind.Added, diff.Kind);
            Assert.Empty(diff.Hunks);
        }
    }

    [Fact]
    public async Task a35_an_untracked_text_file_over_max_bytes_reads_as_truncated_text_as_today()
    {
        var (repository, repo) = await UntrackedRepositoryAsync();
        await File.WriteAllBytesAsync(Path.Combine(repository, "plain.txt"), TwoMebibytes());
        await File.WriteAllBytesAsync(Path.Combine(repository, "late.dat"), TwoMebibytes(8000));

        foreach (var name in new[] { "plain.txt", "late.dat" })
        {
            var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, repo.Layout, name, new DiffOptions());

            Assert.NotNull(diff);
            Assert.False(diff.IsBinary, name);
            Assert.True(diff.IsTruncated, name);
        }
    }

    [Fact]
    public async Task a35_an_untracked_text_file_under_max_bytes_reads_as_added_lines()
    {
        var (repository, repo) = await UntrackedRepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "small.txt"), "one\ntwo\nthree\n");
        await File.WriteAllBytesAsync(Path.Combine(repository, "small.dat"), [1, 2, 0, 3]);

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, repo.Layout, "small.txt", new DiffOptions());
        var binary = await GitDiff.ReadUntrackedAsync(_environment.Runner, repo.Layout, "small.dat", new DiffOptions());

        Assert.NotNull(diff);
        Assert.Equal((ChangeKind.Added, false, false), (diff.Kind, diff.IsBinary, diff.IsTruncated));
        Assert.Equal(
            [
                new DiffLine(DiffLineKind.Added, null, 1, "one"),
                new DiffLine(DiffLineKind.Added, null, 2, "two"),
                new DiffLine(DiffLineKind.Added, null, 3, "three"),
            ],
            Assert.Single(diff.Hunks).Lines
        );
        Assert.NotNull(binary);
        Assert.True(binary.IsBinary);
    }
}

// A28: blame as a stream.
public sealed class Ep08BlameAcceptanceTests : IDisposable
{
    private const int Commits = 1200;

    private static readonly Regex PorcelainHeader = new(@"^([0-9a-f]{40}) \d+ (\d+)", RegexOptions.CultureInvariant);

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    // Commit i rewrites line i of a 1,200-line file and line i % 60 of a 60-line .docx, so blame walks every commit.
    private static Ep08Script History()
    {
        var script = new Ep08Script();
        string[] code = [.. Enumerable.Range(0, Commits).Select(line => $"code line {line} version 0")];
        string[] docx = [.. Enumerable.Range(0, 60).Select(line => $"docx line {line} version 0")];
        script
            .Commit("c0", 1_700_000_000)
            .File("src/code.txt", string.Join('\n', code) + "\n")
            .File("report.docx", string.Join('\n', docx) + "\n");
        for (var i = 1; i <= Commits; i++)
        {
            code[i - 1] = $"code line {i - 1} version {i}";
            docx[i % 60] = $"docx line {i % 60} version {i}";
            script
                .Commit($"c{i}", 1_700_000_000 + i)
                .File("src/code.txt", string.Join('\n', code) + "\n")
                .File("report.docx", string.Join('\n', docx) + "\n");
        }
        return script;
    }

    private static void WriteAttributes(Ep08Repo repo)
    {
        var info = Path.Combine(repo.Layout.GitDir, "info");
        Directory.CreateDirectory(info);
        File.WriteAllText(Path.Combine(info, "attributes"), "*.docx diff=word\n");
    }

    // line number (1-based) to commit, from git's own --porcelain --no-textconv.
    private async Task<string[]> PorcelainAsync(string repository, string sha, string path, int lines)
    {
        var text = await _environment.GitAsync(repository, "blame", "--porcelain", "--no-textconv", sha, "--", path);
        var owner = new string[lines + 1];
        foreach (var line in text.Split('\n'))
        {
            var match = PorcelainHeader.Match(line);
            if (match.Success)
                owner[int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)] = match.Groups[1].Value;
        }
        return owner;
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task a28_the_first_block_arrives_before_git_exits_and_the_blocks_cover_every_line_once()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", History(), "diff.word.textconv=echo converted");
        WriteAttributes(repo);
        var observer = new Ep08Observer();
        var runner = Ep08Support.Observed(_environment, observer);
        var porcelain = await PorcelainAsync(repo.Path, repo.Commit.Sha, "src/code.txt", Commits);

        var blocks = new List<BlameBlock>();
        var completedAtFirstBlock = -1;
        await foreach (var block in GitBlame.StreamAsync(runner, repo.Layout, "src/code.txt", repo.Commit.Sha))
        {
            if (blocks.Count == 0)
                completedAtFirstBlock = observer.Completed.Length;
            blocks.Add(block);
        }

        Assert.Equal(0, completedAtFirstBlock);
        Assert.NotEmpty(observer.Started);
        Assert.Equal(Commits, blocks.Sum(block => block.Count));
        var seen = new bool[Commits + 1];
        foreach (var block in blocks)
        {
            Assert.InRange(block.FinalStart, 1, Commits);
            for (var line = block.FinalStart; line < block.FinalStart + block.Count; line++)
            {
                Assert.False(seen[line], $"line {line} is in two blocks");
                seen[line] = true;
                Assert.Equal(porcelain[line], block.Commit.Sha);
            }
        }
        Assert.DoesNotContain(false, seen.Skip(1));
        var subjects = (await _environment.GitAsync(repo.Path, "log", "--format=%H %s", repo.Commit.Sha))
            .Split('\n')
            .ToDictionary(line => line[..40], line => line[41..]);
        Assert.All(blocks, block => Assert.Equal(subjects[block.Commit.Sha], block.Commit.Summary));
        foreach (var group in blocks.GroupBy(block => block.Commit.Sha))
            Assert.Single(group.Select(block => block.Commit).Distinct(ReferenceEqualityComparer.Instance));
    }

    [Fact]
    public async Task a28_a_docx_path_is_blamed_by_its_raw_lines()
    {
        var repo = await Ep08Support.ImportAsync(_environment, "repo", History(), "diff.word.textconv=echo converted");
        WriteAttributes(repo);
        var porcelain = await PorcelainAsync(repo.Path, repo.Commit.Sha, "report.docx", 60);

        var blocks = new List<BlameBlock>();
        await foreach (var block in GitBlame.StreamAsync(_environment.Runner, repo.Layout, "report.docx", repo.Commit.Sha))
            blocks.Add(block);

        Assert.Equal(60, blocks.Sum(block => block.Count));
        var seen = new bool[61];
        foreach (var block in blocks)
        {
            for (var line = block.FinalStart; line < block.FinalStart + block.Count; line++)
            {
                Assert.False(seen[line], $"line {line} is in two blocks");
                seen[line] = true;
                Assert.Equal(porcelain[line], block.Commit.Sha);
            }
        }
        Assert.DoesNotContain(false, seen.Skip(1));
    }
}
