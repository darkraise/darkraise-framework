using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class GitDiffPageTests : IDisposable
{
    private const int MiB = 1024 * 1024;

    private static readonly DiffPageBudget Budget = new(20_000, 4 * MiB);

    private readonly GitTestEnvironment _environment = new();

    private sealed record Fixture(
        string Repository,
        RepositoryLayout Layout,
        CommitInfo Commit,
        IReadOnlyList<FileChange> Changes
    );

    // Two commits through fast-import, which takes seconds where 5,000 files in a work tree take minutes.
    private sealed class History
    {
        private readonly StringBuilder _script = new(
            "commit refs/heads/main\ncommitter T <t@example.invalid> 1700000000 +0000\ndata 4\nbase\n"
        );

        public History Write(string path, string content, string mode = "100644")
        {
            _script
                .Append(CultureInfo.InvariantCulture, $"M {mode} inline {path}\ndata {content.Length}\n")
                .Append(content)
                .Append('\n');
            return this;
        }

        public History Delete(string path)
        {
            _script.Append(CultureInfo.InvariantCulture, $"D {path}\n");
            return this;
        }

        public History SecondCommit()
        {
            _script.Append("\ncommit refs/heads/main\ncommitter T <t@example.invalid> 1700000001 +0000\ndata 6\nchange\n");
            return this;
        }

        public byte[] Script => Encoding.ASCII.GetBytes(_script.ToString());
    }

    private async Task<Fixture> ImportAsync(History history, params string[] config)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        foreach (var setting in config)
            await _environment.GitAsync(repository, "config", setting.Split('=')[0], setting.Split('=')[1]);
        await SyntheticHistory.ImportAsync(_environment, repository, history.Script);
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(_environment.Runner, open.Layout, new LogQuery(["HEAD"], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        var details = await GitCommitDetails.ReadAsync(_environment.Runner, open.Layout, commit);
        return new Fixture(repository, open.Layout, commit, details.Changes);
    }

    private static string Lines(string name, int count) =>
        string.Concat(Enumerable.Range(0, count).Select(line => $"{name} line {line}\n"));

    private static History FiveThousandFiles()
    {
        var history = new History().Write("a-first.txt", "x\n").SecondCommit();
        for (var i = 0; i < 5000; i++)
            history.Write($"f{i:D4}.txt", Lines($"f{i}", 200));
        return history;
    }

    private Task<DiffPage> PageAsync(
        Fixture fixture,
        DiffPageBudget budget,
        IReadOnlyList<FileChange>? changes,
        bool range = false,
        DiffOptions? options = null,
        GitRunner? runner = null
    ) =>
        range
            ? GitDiff.ReadRangePageAsync(
                runner ?? _environment.Runner,
                fixture.Layout,
                "HEAD~1",
                "HEAD",
                options ?? new(),
                budget,
                changes
            )
            : GitDiff.ReadCommitPageAsync(
                runner ?? _environment.Runner,
                fixture.Layout,
                fixture.Commit,
                options ?? new(),
                budget,
                changes
            );

    private static string Path(FileDiff file) => file.NewPath ?? file.OldPath!;

    // Everything a diff holds: FileDiff's own equality compares its hunk list by reference.
    private static string Whole(FileDiff file)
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

    private async Task<List<FileDiff>> ReadAllPagesAsync(Fixture fixture, DiffPageBudget budget, bool range = false)
    {
        var files = new List<FileDiff>();
        IReadOnlyList<FileChange> left = fixture.Changes;
        while (true)
        {
            var page = await PageAsync(fixture, budget, left, range);
            files.AddRange(page.Files);
            if (page.Complete)
                break;
            Assert.NotEmpty(page.Files);
            var returned = page.Files.Select(Path).ToHashSet();
            left = [.. left.Where(change => !returned.Contains(change.Path))];
        }
        Assert.Equal(fixture.Changes.Select(change => change.Path).Order(), files.Select(Path).Order());
        return files;
    }

    private async Task AssertFirstPageStopsGitAsync(Fixture fixture, bool range)
    {
        GitRunResult? run = null;
        GitDiff.PatchRunForTest.Value = result => run = result;
        var page = await PageAsync(fixture, Budget, null, range);
        GitDiff.PatchRunForTest.Value = null;

        Assert.False(page.Complete);
        var lines = page.Files.SelectMany(file => file.Hunks).SelectMany(hunk => hunk.Lines).ToList();
        Assert.InRange(lines.Count, 1, Budget.MaxLines);
        Assert.InRange(lines.Sum(line => (long)line.Text.Length), 1, Budget.MaxBytes);
        // The patch holds 5,000 files of 200 lines of at least 10 bytes.
        Assert.InRange(run!.StandardOutputBytesRead, 1, 5_000_000);
    }

    [Fact]
    public async Task A_page_over_a_huge_commit_stops_git() =>
        await AssertFirstPageStopsGitAsync(await ImportAsync(FiveThousandFiles()), range: false);

    [Fact]
    public async Task A_page_of_files_past_the_limits_stops_at_the_scan_budget()
    {
        var history = new History().Write("a.txt", "x\n").SecondCommit();
        var big = string.Concat(Enumerable.Repeat(new string('x', 63) + "\n", 2 * MiB / 64));
        // The same text in every file, so git stores one blob; the patch still prints it once a file.
        for (var i = 0; i < 40; i++)
            history.Write($"big{i:D3}.txt", big);
        var fixture = await ImportAsync(history);
        GitRunResult? run = null;
        GitDiff.PatchRunForTest.Value = result => run = result;

        var page = await PageAsync(fixture, Budget, null);
        GitDiff.PatchRunForTest.Value = null;

        Assert.False(page.Complete);
        Assert.NotEmpty(page.Files);
        Assert.All(page.Files, file => Assert.True(file.IsTruncated));
        Assert.InRange(run!.StandardOutputBytesRead, (32 * MiB) + 1, 33 * MiB);
    }

    [Fact]
    public async Task Paging_returns_every_file_once()
    {
        var history = new History();
        for (var i = 0; i < 60; i++)
            if (i % 4 != 0)
                history.Write($"f{i:D2}.txt", Lines($"f{i}", 30));
        history.SecondCommit();
        for (var i = 0; i < 60; i++)
            _ = (i % 4) switch
            {
                // The first file alone passes the budget.
                0 => history.Write($"f{i:D2}.txt", Lines($"f{i}", i == 0 ? 500 : 30)),
                1 => history.Write($"f{i:D2}.txt", Lines($"f{i}", 30).Replace("line 7\n", "line seven\n")),
                2 => history.Delete($"f{i:D2}.txt"),
                _ => history.Delete($"f{i:D2}.txt").Write($"moved/f{i:D2}.txt", Lines($"f{i}", 31)),
            };
        var fixture = await ImportAsync(history);
        Assert.Equal(60, fixture.Changes.Count);
        Assert.Equal(4, fixture.Changes.Select(change => change.Kind).Distinct().Count());

        foreach (var file in await ReadAllPagesAsync(fixture, new DiffPageBudget(200, 64 * 1024)))
        {
            var single = await GitDiff.ReadCommitFileAsync(
                _environment.Runner,
                fixture.Layout,
                fixture.Commit,
                Path(file),
                new()
            );
            Assert.Equal(Whole(single!), Whole(file));
        }
    }

    [Fact]
    public async Task Paging_a_huge_commit_returns_every_file_once()
    {
        var fixture = await ImportAsync(FiveThousandFiles());

        var files = await ReadAllPagesAsync(fixture, Budget);

        var whole = await GitDiff.ReadCommitAsync(_environment.Runner, fixture.Layout, fixture.Commit, new());
        Assert.Equal(whole.Count, files.Count);
        for (var i = 0; i < files.Count; i++)
        {
            Assert.Equal(Whole(whole[i]), Whole(files[i]));
            if (i % 50 != 0)
                continue;
            var single = await GitDiff.ReadCommitFileAsync(
                _environment.Runner,
                fixture.Layout,
                fixture.Commit,
                Path(files[i]),
                new()
            );
            Assert.Equal(Whole(single!), Whole(files[i]));
        }
    }

    [Fact]
    public async Task Ranges_page_like_commits()
    {
        var fixture = await ImportAsync(FiveThousandFiles());
        await AssertFirstPageStopsGitAsync(fixture, range: true);

        var files = await ReadAllPagesAsync(fixture, Budget, range: true);

        var whole = await GitDiff.ReadRangeAsync(_environment.Runner, fixture.Layout, "HEAD~1", "HEAD", new());
        Assert.Equal(whole.Select(Whole), files.Select(Whole));
    }

    [Theory]
    [InlineData(3_000)]
    [InlineData(3_101)]
    [InlineData(3_260)]
    [InlineData(260)]
    public async Task A_type_change_comes_back_whole(int maxLines)
    {
        var history = new History().Write("f25.txt", Lines("f25", 3_000));
        for (var i = 0; i < 51; i++)
            if (i != 25)
                history.Write($"f{i:D2}.txt", Lines($"f{i}", 10));
        history.SecondCommit().Write("f25.txt", "target", mode: "120000");
        for (var i = 0; i < 51; i++)
            if (i != 25)
                history.Write($"f{i:D2}.txt", Lines($"g{i}", 5));
        var fixture = await ImportAsync(history);

        var files = await ReadAllPagesAsync(fixture, new DiffPageBudget(maxLines, 4 * MiB));

        var file = Assert.Single(files, file => Path(file) == "f25.txt");
        Assert.Equal((ChangeKind.TypeChanged, "100644", "120000"), (file.Kind, file.OldMode, file.NewMode));
        Assert.Equal(3_001, file.Hunks.Sum(hunk => hunk.Lines.Count(line => line.Kind != DiffLineKind.NoNewlineMarker)));
    }

    [Fact]
    public async Task Deletes_and_adds_past_the_rename_limit_never_pair()
    {
        var history = new History();
        for (var i = 0; i < 1200; i++)
            history.Write($"old{i:D4}.txt", Lines($"f{i}", 20));
        history.SecondCommit();
        for (var i = 0; i < 1200; i++)
            history.Delete($"old{i:D4}.txt").Write($"new{i:D4}.txt", Lines($"f{i}", 21));
        var fixture = await ImportAsync(history, "diff.renameLimit=100");
        Assert.Equal(2400, fixture.Changes.Count);

        var files = await ReadAllPagesAsync(fixture, Budget);

        Assert.DoesNotContain(files, file => file.Kind == ChangeKind.Renamed);
        // Named in pairs, as few as the rename limit allows, they still do not pair.
        var pair = fixture.Changes.Where(change => change.Path.EndsWith("0007.txt", StringComparison.Ordinal)).ToList();
        var page = await PageAsync(fixture, Budget, pair);
        Assert.Equal([ChangeKind.Added, ChangeKind.Deleted], page.Files.Select(file => file.Kind));
    }

    [Fact]
    public async Task Named_renames_keep_their_similarity()
    {
        var history = new History();
        for (var i = 0; i < 5; i++)
            history.Write($"old{i}.txt", Lines($"f{i}", 20));
        history.SecondCommit();
        for (var i = 0; i < 5; i++)
            history.Delete($"old{i}.txt").Write($"new{i}.txt", Lines($"f{i}", 20 + i));
        var fixture = await ImportAsync(history);

        var page = await PageAsync(fixture, Budget, [.. fixture.Changes.Skip(1).Take(3)]);

        Assert.True(page.Complete);
        Assert.Equal(["new1.txt", "new2.txt", "new3.txt"], page.Files.Select(Path));
        foreach (var file in page.Files)
        {
            var single = await GitDiff.ReadCommitFileAsync(
                _environment.Runner,
                fixture.Layout,
                fixture.Commit,
                Path(file),
                new()
            );
            Assert.Equal((ChangeKind.Renamed, single!.Similarity), (file.Kind, file.Similarity));
            Assert.NotNull(file.Similarity);
        }
    }

    [Fact]
    public async Task Whitespace_only_files_complete_empty()
    {
        var fixture = await ImportAsync(
            new History()
                .Write("a.txt", "a b\n")
                .Write("b.txt", "c d\n")
                .SecondCommit()
                .Write("a.txt", "a  b\n")
                .Write("b.txt", "c   d\n")
        );
        Assert.Equal(2, fixture.Changes.Count);

        var page = await PageAsync(fixture, Budget, fixture.Changes, options: new DiffOptions { IgnoreWhitespace = true });

        Assert.Empty(page.Files);
        Assert.True(page.Complete);
    }

    [Fact]
    public async Task An_empty_list_starts_no_git()
    {
        var fixture = await ImportAsync(new History().Write("a.txt", "a\n").SecondCommit().Write("a.txt", "b\n"));
        var observer = new RecordingObserver();

        var page = await PageAsync(fixture, Budget, [], runner: Runner(observer));

        Assert.True(page.Complete);
        Assert.Empty(page.Files);
        Assert.Empty(observer.Started);
    }

    private sealed class RecordingObserver : IGitRunObserver
    {
        public ConcurrentQueue<GitRunStarted> Started { get; } = new();

        public ConcurrentQueue<GitRunCompleted> Completed { get; } = new();

        public void OnStarted(GitRunStarted run) => Started.Enqueue(run);

        public void OnCompleted(GitRunCompleted run) => Completed.Enqueue(run);
    }

    private GitRunner Runner(IGitRunObserver observer) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );

    // The argument as a Windows command line holds it, with the space before it.
    private static int QuotedLength(string argument) =>
        1
        + argument.Length
        + argument.Count(c => c is '"' or '\\')
        + (argument.Length == 0 || argument.Any(c => c is ' ' or '\t' or '"') ? 2 : 0);

    [Fact]
    public async Task Long_paths_split_into_short_runs()
    {
        static string Name(int i) => $"folder/{i:D4}-".PadRight(100, 'p');
        var history = new History();
        for (var i = 0; i < 2000; i++)
            history.Write(Name(i), $"one {i}\n");
        history.SecondCommit();
        for (var i = 0; i < 2000; i++)
            history.Write(Name(i), $"two {i}\n");
        var fixture = await ImportAsync(history);
        var observer = new RecordingObserver();

        var page = await PageAsync(fixture, new DiffPageBudget(1_000_000, 64 * MiB), fixture.Changes, runner: Runner(observer));

        Assert.True(page.Complete);
        Assert.True(observer.Started.Count > 1);
        Assert.All(observer.Started, run => Assert.InRange(run.Arguments.Sum(QuotedLength), 1, 23_999));
        var whole = await GitDiff.ReadCommitAsync(_environment.Runner, fixture.Layout, fixture.Commit, new());
        Assert.Equal(whole.Select(Whole), page.Files.Select(Whole));
    }

    private sealed class PageTraceListener : TraceListener
    {
        public ConcurrentQueue<string> Pages { get; } = new();

        public override void TraceEvent(TraceEventCache? cache, string source, TraceEventType type, int id, string? message)
        {
            if (type == TraceEventType.Information && message?.StartsWith("diff page: ", StringComparison.Ordinal) == true)
                Pages.Enqueue(message);
        }

        public override void Write(string? message) { }

        public override void WriteLine(string? message) { }
    }

    [Fact]
    public async Task Each_page_traces_one_line()
    {
        // 37 files, a count no other test pages, because the listener hears every test's pages.
        var history = new History().Write("a.txt", "x\n").SecondCommit();
        for (var i = 0; i < 37; i++)
            history.Write($"f{i:D2}.txt", Lines($"f{i:D2}", 10));
        var fixture = await ImportAsync(history);
        var budget = new DiffPageBudget(200, MiB);
        var observer = new RecordingObserver();
        using var listener = new PageTraceListener();
        using var cancelled = new CancellationTokenSource();
        Trace.Listeners.Add(listener);
        try
        {
            await PageAsync(fixture, budget, fixture.Changes, runner: Runner(observer));
            await PageAsync(fixture, budget, [.. fixture.Changes.Skip(20)]);
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GitDiff.ReadCommitPageAsync(
                    _environment.Runner,
                    fixture.Layout,
                    fixture.Commit,
                    new(),
                    budget,
                    [.. fixture.Changes.Skip(6)],
                    cancelled.Token
                )
            );
            await Assert.ThrowsAsync<GitCommandException>(() =>
                GitDiff.ReadRangePageAsync(
                    _environment.Runner,
                    fixture.Layout,
                    "no-such-ref",
                    "HEAD",
                    new(),
                    budget,
                    [.. fixture.Changes.Skip(8)]
                )
            );
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        string[] Requested(int files) =>
            [.. listener.Pages.Where(page => page.StartsWith($"diff page: requested {files} files, ", StringComparison.Ordinal))];
        Assert.Matches(
            "^diff page: requested 37 files, returned 20, kept 200 lines and [1-9][0-9]+ bytes, stop budget$",
            Assert.Single(Requested(37))
        );
        Assert.Matches(
            "^diff page: requested 17 files, returned 17, kept 170 lines and [1-9][0-9]+ bytes, stop complete$",
            Assert.Single(Requested(17))
        );
        Assert.Equal(
            "diff page: requested 31 files, returned 0, kept 0 lines and 0 bytes, stop cancelled",
            Assert.Single(Requested(31))
        );
        Assert.Empty(Requested(29));
        Assert.Equal(GitRunStopReason.Budget, Assert.Single(observer.Completed).StopReason);
    }

    public void Dispose() => _environment.Dispose();
}
