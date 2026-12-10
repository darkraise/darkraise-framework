using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class CliTests
{
    private sealed record Ran(int ExitCode, string Output, string Error)
    {
        public string[] OutputLines => Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static Ran Run(Func<IWorkerChannel> startWorker, params string[] args)
    {
        using StringWriter output = new();
        using StringWriter error = new();
        int exitCode = Cli.Run(args, output, error, startWorker);
        return new Ran(exitCode, output.ToString().ReplaceLineEndings("\n"), error.ToString().ReplaceLineEndings("\n"));
    }

    private static IWorkerChannel NoWorker() => throw new InvalidOperationException("this run starts no worker");

    private static string WriteManifest(TempTree tree)
    {
        string manifest = Path.Combine(tree.Root, "manifest.tsv");
        Assert.Equal(0, Run(NoWorker, "manifest", "--out", manifest, Path.Combine(tree.Root, "project")).ExitCode);
        return manifest;
    }

    [Fact]
    public void Manifest_writes_the_roots_named_and_those_under_a_parent_and_prints_each_root_s_totals()
    {
        using TempTree tree = new();
        tree.Write("games/beta/b.wav", 7);
        tree.Write("games/alpha/a.png", 3);
        tree.Write("games/alpha/skipme/hidden.png", 100);
        tree.Write("games/.git/x.png", 1);
        tree.Write("games/loose.png", 1);
        tree.Write("solo/c.jpg", 2);
        tree.Write("solo/d.png", 4);
        string games = Path.Combine(tree.Root, "games");
        string solo = Path.Combine(tree.Root, "solo");
        string manifest = Path.Combine(tree.Root, "out", "deeper", "manifest.tsv");

        Ran ran = Run(NoWorker, "manifest", "--out", manifest, "--ignore", "skipme", "--parent", games, solo);

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal("", ran.Error);
        using StreamReader text = File.OpenText(manifest);
        Manifest written = Manifest.Read(text);
        Assert.Equal([.. Manifest.DefaultIgnored, "skipme"], written.Ignored);
        Assert.Equal([Path.Combine(games, "alpha"), Path.Combine(games, "beta"), solo], written.Roots.Select(root => root.Path));
        Assert.Equal([new ManifestFile("png", 3, "a.png")], written.Roots[0].Files);
        Assert.Equal([new ManifestFile("wav", 7, "b.wav")], written.Roots[1].Files);
        Assert.Equal([new ManifestFile("jpg", 2, "c.jpg"), new ManifestFile("png", 4, "d.png")], written.Roots[2].Files);
        Assert.Equal(
            [
                $"{Path.Combine(games, "alpha")}: 1 png (3 bytes)",
                $"{Path.Combine(games, "beta")}: 1 wav (7 bytes)",
                $"{solo}: 1 png (4 bytes), 1 jpg (2 bytes)",
                "total: 3 roots, 4 files: 2 png (7 bytes), 1 jpg (2 bytes), 1 wav (7 bytes)",
                $"wrote {manifest}",
            ],
            ran.OutputLines
        );
    }

    [Fact]
    public void Manifest_says_so_when_a_root_holds_no_in_scope_file()
    {
        using TempTree tree = new();
        tree.Write("project/notes.txt", 5);

        Ran ran = Run(NoWorker, "manifest", "--out", Path.Combine(tree.Root, "m.tsv"), Path.Combine(tree.Root, "project"));

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal($"{Path.Combine(tree.Root, "project")}: no in-scope file", ran.OutputLines[0]);
        Assert.Equal("total: 1 roots, 0 files", ran.OutputLines[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nothing")]
    [InlineData("manifest")]
    [InlineData("manifest --out")]
    [InlineData("manifest --bogus x")]
    [InlineData("manifest --ignore")]
    [InlineData("manifest --parent")]
    [InlineData("sweep extra")]
    [InlineData("sweep --bogus")]
    [InlineData("sweep --manifest")]
    [InlineData("sweep --formats")]
    [InlineData("sweep --timeout")]
    [InlineData("sweep --workers")]
    [InlineData("sweep --failures")]
    public void Arguments_the_tool_does_not_take_exit_2_with_the_usage(string commandLine)
    {
        Ran ran = Run(NoWorker, commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(2, ran.ExitCode);
        Assert.Contains("darkraise-assets-sweep manifest", ran.Error, StringComparison.Ordinal);
        Assert.Contains("darkraise-assets-sweep sweep", ran.Error, StringComparison.Ordinal);
        Assert.Equal("", ran.Output);
    }

    [Theory]
    [InlineData("--parent")]
    [InlineData(null)]
    public void Manifest_exits_2_and_writes_nothing_for_a_folder_that_does_not_exist(string? option)
    {
        using TempTree tree = new();
        string manifest = Path.Combine(tree.Root, "m.tsv");
        string missing = Path.Combine(tree.Root, "missing");
        string[] args = option is null
            ? ["manifest", "--out", manifest, missing]
            : ["manifest", "--out", manifest, option, missing];

        Ran ran = Run(NoWorker, args);

        Assert.Equal(2, ran.ExitCode);
        Assert.Contains(missing, ran.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(manifest));
    }

    [Fact]
    public void Sweep_runs_the_manifest_s_files_of_the_formats_with_a_reader_through_real_workers()
    {
        using TempTree tree = new();
        string good = tree.WritePng("project/art/good.png");
        string bad = tree.Write("project/art/bad.png", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        tree.Write("project/model.fbx", 40);
        string manifest = WriteManifest(tree);
        string failures = Path.Combine(tree.Root, "reports", "failures.tsv");

        Ran ran = Run(WorkerProcessTests.StartWorker, "sweep", "--manifest", manifest, "--failures", failures, "--workers", "2");

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal("png: 1 ok, 1 failed, 0 crashed, 0 hung", ran.OutputLines[0]);
        Assert.StartsWith("  failed 1: UnsupportedFormatException: ", ran.OutputLines[1]);
        Assert.Equal($"    first: {bad}", ran.OutputLines[2]);
        Assert.Equal("total: 1 ok, 1 failed, 0 crashed, 0 hung", ran.OutputLines[3]);
        Assert.Equal(4, ran.OutputLines.Length);
        string failure = Assert.Single(File.ReadAllLines(failures));
        Assert.StartsWith($"failed\tpng\t{bad}\tUnsupportedFormatException: ", failure);
        Assert.Equal("2/2\n", ran.Error);
        Assert.True(File.Exists(good));
    }

    [Fact]
    public void Sweep_checks_only_the_formats_asked_for_with_the_timeout_asked_for_and_exits_1_on_a_crash()
    {
        using TempTree tree = new();
        string png = tree.Write("project/a.png", 1);
        string jpg = tree.Write("project/sub/b.jpg", 1);
        string gif = tree.Write("project/c.gif", 1);
        string manifest = WriteManifest(tree);
        var workers = new FakeWorkers(request =>
            request == $"gif\t{gif}" ? (ReceiveStatus.Exited, "exit code 9 (0x9)") : (ReceiveStatus.Line, "ok")
        );

        Ran ran = Run(
            workers.Start,
            "sweep",
            "--manifest",
            manifest,
            "--formats",
            "jpg,gif",
            "--timeout",
            "2.5",
            "--workers",
            "1"
        );

        Assert.Equal(1, ran.ExitCode);
        Assert.Equal([$"gif\t{gif}", $"jpg\t{jpg}"], workers.Started.SelectMany(channel => channel.Requests));
        Assert.All(
            workers.Started.SelectMany(channel => channel.Timeouts),
            waited => Assert.Equal(TimeSpan.FromSeconds(2.5), waited)
        );
        Assert.Equal(
            [
                "jpg: 1 ok, 0 failed, 0 crashed, 0 hung",
                "gif: 0 ok, 0 failed, 1 crashed, 0 hung",
                "  crashed 1: worker exited: exit code # (#x#)",
                $"    first: {gif}",
                "total: 1 ok, 0 failed, 1 crashed, 0 hung",
            ],
            ran.OutputLines
        );
        Assert.True(File.Exists(png));
    }

    [Fact]
    public void Sweep_runs_as_many_workers_at_once_as_asked_for()
    {
        using TempTree tree = new();
        foreach (string name in (string[])["a", "b", "c", "d", "e", "f"])
            tree.Write($"project/{name}.png", 1);
        string manifest = WriteManifest(tree);
        using var together = new Barrier(3);
        FakeWorkers workers = FakeWorkers.AnsweringOnlyTogether(together);

        Ran ran = Run(workers.Start, "sweep", "--manifest", manifest, "--workers", "3");

        Assert.Equal(["png: 6 ok, 0 failed, 0 crashed, 0 hung", "total: 6 ok, 0 failed, 0 crashed, 0 hung"], ran.OutputLines);
        Assert.Equal(3, workers.Started.Count);
    }

    [Theory]
    [InlineData("--formats", "fbx", "no reader")]
    [InlineData("--formats", "nope", "nope")]
    [InlineData("--formats", "png,,jpg", "format")]
    [InlineData("--timeout", "0", "--timeout")]
    [InlineData("--timeout", "-1", "--timeout")]
    [InlineData("--timeout", "soon", "--timeout")]
    [InlineData("--workers", "0", "--workers")]
    [InlineData("--workers", "1.5", "--workers")]
    public void Sweep_exits_2_for_a_value_it_cannot_use_and_starts_no_worker(string option, string value, string named)
    {
        using TempTree tree = new();
        tree.Write("project/a.png", 1);
        string manifest = WriteManifest(tree);

        Ran ran = Run(NoWorker, "sweep", "--manifest", manifest, option, value);

        Assert.Equal(2, ran.ExitCode);
        Assert.Contains(named, ran.Error, StringComparison.Ordinal);
        Assert.Equal("", ran.Output);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a manifest\n")]
    public void Sweep_exits_2_for_a_manifest_that_is_missing_or_not_one(string? content)
    {
        using TempTree tree = new();
        string manifest = Path.Combine(tree.Root, "m.tsv");
        if (content is not null)
            File.WriteAllText(manifest, content);

        Ran ran = Run(NoWorker, "sweep", "--manifest", manifest);

        Assert.Equal(2, ran.ExitCode);
        Assert.Contains(manifest, ran.Error, StringComparison.Ordinal);
    }
}
