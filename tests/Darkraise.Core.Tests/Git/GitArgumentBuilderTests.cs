using Darkraise.Git.Archiving;
using Darkraise.Git.Bisect;
using Darkraise.Git.Branching;
using Darkraise.Git.Execution;
using Darkraise.Git.Flow;
using Darkraise.Git.Layout;
using Darkraise.Git.Lfs;
using Darkraise.Git.Patches;
using Darkraise.Git.Rebase;
using Darkraise.Git.Stash;
using Darkraise.Git.Submodules;
using Darkraise.Git.Worktrees;

namespace Darkraise.Tests.Git;

// Every argument builder against the run of its operation: the operation runs real git through an observed runner,
// and the command git was started with, less the arguments the runner prepends, equals the builder's output for the
// same inputs. A run that fails still counts, as long as git was started.
public sealed class GitArgumentBuilderTests : IDisposable
{
    private static readonly FlowConfig Classic = new("main", "develop", "feature/", "release/", "hotfix/", "v");

    private readonly GitTestEnvironment _environment = new();
    private readonly RunRecorder _runs;
    private readonly GitRunner _runner;

    public GitArgumentBuilderTests()
    {
        var isolation = _environment.Runner.Options.Isolation!;
        _runs = new RunRecorder(isolation);
        _runner = new GitRunner(_environment.Runner.Git, new GitRunnerOptions { Isolation = isolation, Observer = _runs });
    }

    [Fact]
    public async Task Branch_and_tag_commands_run_what_their_builders_return()
    {
        var (_, layout, _, commits) = await BranchingFixture.WithRemoteAsync(_environment);

        await GitBranching.CreateBranchAsync(_runner, layout, "fix", commits["base"], checkout: false);
        Assert.Equal(GitBranching.CreateBranchArguments("fix", commits["base"], checkout: false), _runs.Last());
        await GitBranching.CreateBranchAsync(_runner, layout, "feature", "origin/main", checkout: true);
        Assert.Equal(GitBranching.CreateBranchArguments("feature", "origin/main", checkout: true), _runs.Last());
        await GitBranching.RenameBranchAsync(_runner, layout, "fix", "fix-2");
        Assert.Equal(GitBranching.RenameBranchArguments("fix", "fix-2"), _runs.Last());
        await GitBranching.SetUpstreamAsync(_runner, layout, "fix-2", "origin/main");
        Assert.Equal(GitBranching.SetUpstreamArguments("fix-2", "origin/main"), _runs.Last());
        await GitBranching.SetUpstreamAsync(_runner, layout, "fix-2", null);
        Assert.Equal(GitBranching.SetUpstreamArguments("fix-2", null), _runs.Last());
        await GitBranching.DeleteBranchAsync(_runner, layout, "fix-2", force: false);
        Assert.Equal(GitBranching.DeleteBranchArguments("fix-2", force: false), _runs.Last());
        await GitBranching.DeleteBranchAsync(_runner, layout, "topic", force: true);
        Assert.Equal(GitBranching.DeleteBranchArguments("topic", force: true), _runs.Last());
        await GitBranching.DeleteRemoteBranchAsync(_runner, layout, "origin", "topic");
        Assert.Equal(GitBranching.DeleteRemoteBranchArguments("origin", "topic"), _runs.Last());

        await GitBranching.CreateTagAsync(_runner, layout, "light", "HEAD", null);
        Assert.Equal(GitBranching.CreateTagArguments("light", "HEAD", null), _runs.Last());
        await GitBranching.CreateTagAsync(_runner, layout, "annotated", "HEAD", "Release\n");
        Assert.Equal(GitBranching.CreateTagArguments("annotated", "HEAD", "Release\n"), _runs.Last());
        await GitBranching.PushTagAsync(_runner, layout, "origin", "light");
        Assert.Equal(GitBranching.PushTagArguments("origin", "light"), _runs.Last());
        await GitBranching.DeleteTagAsync(_runner, layout, "light");
        Assert.Equal(GitBranching.DeleteTagArguments("light"), _runs.Last());
    }

    [Fact]
    public async Task Checkout_runs_what_its_builder_returns_for_each_kind_of_target()
    {
        var (_, layout, _, commits) = await BranchingFixture.WithRemoteAsync(_environment);
        CheckoutRequest[] requests =
        [
            new("main"),
            new("origin/topic") { NewBranch = "tracking", Track = true },
            new(commits["base"]) { NewBranch = "at-base" },
            new(commits["base"]) { Detach = true },
            new("main") { Force = true },
        ];

        foreach (var request in requests)
        {
            await GitBranching.CheckoutAsync(_runner, layout, request);
            Assert.Equal(GitBranching.Arguments(request), _runs.Last());
        }
    }

    [Fact]
    public async Task Merge_rebase_pick_and_reset_run_what_their_builders_return()
    {
        var (_, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        MergeRequest[] merges =
        [
            new("main") { FastForward = MergeFastForward.Only },
            new("main") { FastForward = MergeFastForward.Never, NoCommit = true },
            new("main") { Squash = true },
            new("main"),
        ];
        foreach (var merge in merges)
        {
            await GitBranching.MergeAsync(_runner, layout, merge);
            Assert.Equal(GitBranching.Arguments(merge), _runs.Last());
            await BranchingFixture.RawAsync(_environment, layout.CommandDirectory, "merge", "--abort");
            await _environment.GitAsync(layout.CommandDirectory, "reset", "-q", "--hard");
        }

        RebaseRequest[] rebases = [new("main") { AutoStash = true }, new(commits["base"]) { Onto = "main" }];
        foreach (var rebase in rebases)
        {
            await GitBranching.RebaseAsync(_runner, layout, rebase);
            Assert.Equal(GitBranching.Arguments(rebase), _runs.Last());
            await BranchingFixture.RawAsync(_environment, layout.CommandDirectory, "rebase", "--abort");
        }

        foreach (var noCommit in new[] { false, true })
        {
            await GitBranching.CherryPickAsync(_runner, layout, [commits["main 1"]], noCommit);
            Assert.Equal(GitBranching.CherryPickArguments([commits["main 1"]], noCommit), _runs.Last());
            await BranchingFixture.RawAsync(_environment, layout.CommandDirectory, "cherry-pick", "--abort");
            await GitBranching.RevertAsync(_runner, layout, [commits["topic 2"]], noCommit);
            Assert.Equal(GitBranching.RevertArguments([commits["topic 2"]], noCommit), _runs.Last());
            await BranchingFixture.RawAsync(_environment, layout.CommandDirectory, "revert", "--abort");
            await _environment.GitAsync(layout.CommandDirectory, "reset", "-q", "--hard");
        }

        foreach (var mode in new[] { ResetMode.Soft, ResetMode.Mixed, ResetMode.Hard })
        {
            await GitBranching.ResetAsync(_runner, layout, commits["topic 2"], mode);
            Assert.Equal(GitBranching.ResetArguments(commits["topic 2"], mode), _runs.Last());
        }
    }

    [Fact]
    public void The_merge_builder_refuses_a_message_whose_file_only_the_merge_writes()
    {
        var error = Assert.Throws<ArgumentException>(() => GitBranching.Arguments(new MergeRequest("main") { Message = "m" }));

        Assert.Equal("request", error.ParamName);
    }

    [Fact]
    public async Task An_interactive_rebase_runs_what_its_builder_returns()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        // No such editor: git starts with the argv, then fails to open the to-do list and stops.
        var bridged = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                Observer = _runs,
                EditorExecutable = Path.Combine(_environment.Root, "no-editor.exe"),
                EditorPipeName = "darkraise-no-editor",
            }
        );

        foreach (var autoStash in new[] { true, false })
        {
            await GitInteractiveRebase.StartAsync(bridged, layout, "main", autoStash);
            Assert.Equal(GitInteractiveRebase.StartArguments("main", autoStash), _runs.Last());
            await BranchingFixture.RawAsync(_environment, layout.CommandDirectory, "rebase", "--abort");
        }
    }

    [Fact]
    public async Task Stash_commands_run_what_their_builders_return()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        var file = Path.Combine(repository, "f.txt");
        StashRequest[] pushes =
        [
            new() { Message = "with untracked", IncludeUntracked = true },
            new() { KeepIndex = true },
            new() { Staged = true },
            new() { Paths = ["f.txt"] },
        ];
        var round = 0;
        foreach (var push in pushes)
        {
            await File.WriteAllTextAsync(file, $"change {round++}\n");
            await File.WriteAllTextAsync(Path.Combine(repository, "u.txt"), "untracked\n");
            await _environment.GitAsync(repository, "add", "f.txt");
            await GitStash.PushAsync(_runner, layout, push);
            Assert.Equal(GitStash.Arguments(push), _runs.Last());
        }
        await _environment.GitAsync(repository, "reset", "-q", "--hard");
        await _environment.GitAsync(repository, "clean", "-q", "-f");

        await GitStash.ApplyAsync(_runner, layout, 0, restoreIndex: true);
        Assert.Equal(GitStash.ApplyArguments(0, restoreIndex: true), _runs.Last());
        await _environment.GitAsync(repository, "reset", "-q", "--hard");
        await GitStash.ApplyAsync(_runner, layout, 1, restoreIndex: false);
        Assert.Equal(GitStash.ApplyArguments(1, restoreIndex: false), _runs.Last());
        await _environment.GitAsync(repository, "reset", "-q", "--hard");
        await GitStash.PopAsync(_runner, layout, 0);
        Assert.Equal(GitStash.PopArguments(0), _runs.Last());
        await _environment.GitAsync(repository, "reset", "-q", "--hard");
        await GitStash.DropAsync(_runner, layout, 0);
        Assert.Equal(GitStash.DropArguments(0), _runs.Last());
        await GitStash.BranchAsync(_runner, layout, 0, "from-stash");
        Assert.Equal(GitStash.BranchArguments(0, "from-stash"), _runs.Last());
    }

    [Fact]
    public async Task Submodule_commands_run_what_their_builders_return()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "library");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "app.txt", "app\n", "app");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        await GitSubmodules.AddAsync(_runner, layout, library, "lib");
        Assert.Equal(GitSubmodules.AddArguments(library, "lib"), _runs.Last());
        await GitSubmodules.UpdateAsync(_runner, layout, [], init: true, recursive: true);
        Assert.Equal(GitSubmodules.UpdateArguments([], init: true, recursive: true), _runs.Last());
        await GitSubmodules.UpdateAsync(_runner, layout, ["lib"], init: false, recursive: false);
        Assert.Equal(GitSubmodules.UpdateArguments(["lib"], init: false, recursive: false), _runs.Last());
        await GitSubmodules.SetUrlAsync(_runner, layout, "lib", library + "-moved");
        Assert.Equal(GitSubmodules.SetUrlArguments("lib", library + "-moved"), _runs.Last());
        await GitSubmodules.DeinitAsync(_runner, layout, "lib", force: false);
        Assert.Equal(GitSubmodules.DeinitArguments("lib", force: false), _runs.Last());
        await GitSubmodules.DeinitAsync(_runner, layout, "lib", force: true);
        Assert.Equal(GitSubmodules.DeinitArguments("lib", force: true), _runs.Last());
    }

    [LfsFact]
    public async Task Lfs_commands_run_what_their_builders_return()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        await GitLfs.InstallAsync(_runner, layout);
        Assert.Equal(GitLfs.InstallArguments(), _runs.Last());
        await GitLfs.TrackAsync(_runner, layout, "my file.psd");
        Assert.Equal(GitLfs.TrackArguments("my file.psd"), _runs.Last());
        await GitLfs.UntrackAsync(_runner, layout, "my[[:space:]]file.psd");
        Assert.Equal(GitLfs.UntrackArguments("my[[:space:]]file.psd"), _runs.Last());
    }

    [Fact]
    public async Task Worktree_commands_run_what_their_builders_return()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "branch", "free", commits["base"]);
        var added = Path.Combine(_environment.Root, "wt-new");
        var existing = Path.Combine(_environment.Root, "wt-free");
        var detached = Path.Combine(_environment.Root, "wt-detached");

        await GitWorktrees.AddAsync(_runner, layout, added, "wt-new", commits["main 1"], newBranch: true);
        Assert.Equal(GitWorktrees.AddArguments(added, "wt-new", commits["main 1"], newBranch: true), _runs.Last());
        await GitWorktrees.AddAsync(_runner, layout, existing, "free", null, newBranch: false);
        Assert.Equal(GitWorktrees.AddArguments(existing, "free", null, newBranch: false), _runs.Last());
        await GitWorktrees.AddAsync(_runner, layout, detached, null, commits["base"], newBranch: false);
        Assert.Equal(GitWorktrees.AddArguments(detached, null, commits["base"], newBranch: false), _runs.Last());
        await GitWorktrees.LockAsync(_runner, layout, added, null);
        Assert.Equal(GitWorktrees.LockArguments(added, null), _runs.Last());
        await GitWorktrees.LockAsync(_runner, layout, existing, "on a removable drive");
        Assert.Equal(GitWorktrees.LockArguments(existing, "on a removable drive"), _runs.Last());
        await GitWorktrees.RemoveAsync(_runner, layout, detached, force: false);
        Assert.Equal(GitWorktrees.RemoveArguments(detached, force: false), _runs.Last());
        await GitWorktrees.RemoveAsync(_runner, layout, added, force: true);
        Assert.Equal(GitWorktrees.RemoveArguments(added, force: true), _runs.Last());
        await GitWorktrees.PruneAsync(_runner, layout);
        Assert.Equal(GitWorktrees.PruneArguments(), _runs.Last());
    }

    [Fact]
    public async Task An_archive_runs_its_builder_with_the_temporary_file_beside_the_output()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        foreach (var format in new[] { "zip", "tar.gz" })
        {
            var output = Path.Combine(_environment.Root, "out." + format);
            var result = await GitArchive.CreateAsync(_runner, layout, "main", output, format);

            Assert.True(result.Success, result.Run.StandardError);
            var ran = _runs.Last();
            var temporary = ran[3];
            Assert.Equal(GitArchive.CreateArguments("main", temporary, format), ran);
            Assert.Equal(Path.GetDirectoryName(output), Path.GetDirectoryName(temporary));
            Assert.StartsWith("." + Path.GetFileName(output) + ".", Path.GetFileName(temporary));
        }
    }

    [Fact]
    public async Task Patch_commands_run_what_their_builders_return()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        var folder = Path.Combine(_environment.Root, "patches");
        string[] shas = [commits["topic 1"], commits["topic 2"], commits["topic 1"]];

        var (formatted, files) = await GitPatches.FormatAsync(_runner, layout, shas, folder);

        Assert.True(formatted.Success, formatted.Run.StandardError);
        Assert.Equal(GitPatches.FormatArguments(shas, folder), _runs.Last());
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        foreach (var (check, threeWay) in new[] { (true, false), (false, true), (false, false) })
        {
            await GitPatches.ApplyAsync(_runner, layout, files[1], check, threeWay);
            Assert.Equal(GitPatches.ApplyArguments(files[1], check, threeWay), _runs.Last());
            await _environment.GitAsync(repository, "reset", "-q", "--hard");
            await _environment.GitAsync(repository, "clean", "-q", "-f");
        }
    }

    [Fact]
    public async Task A_bisect_starts_with_what_its_builder_returns()
    {
        var (_, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        await GitBisect.StartAsync(_runner, layout, commits["topic 2"], commits["base"]);

        Assert.Equal(GitBisect.StartArguments(commits["topic 2"], commits["base"]), _runs.Last());
    }

    [Fact]
    public async Task Git_flow_init_and_start_run_what_their_builders_return()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "app.txt", "1.0\n", "initial");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        var first = await GitFlow.InitAsync(_runner, layout, Classic);
        Assert.True(first.Success, first.Run.StandardError);
        Assert.Equal(GitFlow.InitCommands(Classic, developExists: false), _runs.TakeWrites());
        var again = await GitFlow.InitAsync(_runner, layout, Classic);
        Assert.True(again.Success, again.Run.StandardError);
        Assert.Equal(GitFlow.InitCommands(Classic, developExists: true), _runs.TakeWrites());

        await GitFlow.StartAsync(_runner, layout, FlowBranchKind.Feature, "login");
        Assert.Equal(GitFlow.StartArguments(Classic, FlowBranchKind.Feature, "login"), Assert.Single(_runs.TakeWrites()));
        await GitFlow.StartAsync(_runner, layout, FlowBranchKind.Hotfix, "1.0.1");
        Assert.Equal(GitFlow.StartArguments(Classic, FlowBranchKind.Hotfix, "1.0.1"), Assert.Single(_runs.TakeWrites()));
    }

    [Fact]
    public async Task Git_flow_finishes_run_what_their_builder_returns()
    {
        var (repository, layout) = await FlowRepositoryAsync();

        // Two commits ahead of develop: a merge commit, then the branch is deleted.
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "login")).Success);
        await _environment.CommitFileAsync(repository, "login.txt", "1\n", "login one");
        await _environment.CommitFileAsync(repository, "login.txt", "2\n", "login two");
        await FinishAsync(layout, FlowBranchKind.Feature, "login", keepBranch: false, [2], tagExists: false);

        // One commit ahead: a fast-forward, and the branch is kept.
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "tiny")).Success);
        await _environment.CommitFileAsync(repository, "tiny.txt", "tiny\n", "tiny");
        await FinishAsync(layout, FlowBranchKind.Feature, "tiny", keepBranch: true, [1], tagExists: false);

        // A release ahead of main by the five commits above and its own, and of develop by its own: both merges and the
        // tag.
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.1")).Success);
        await _environment.CommitFileAsync(repository, "app.txt", "1.1\n", "bump to 1.1");
        await FinishAsync(layout, FlowBranchKind.Release, "1.1", keepBranch: false, [5, 1], tagExists: false);
    }

    [Fact]
    public async Task A_resumed_git_flow_finish_runs_what_its_builder_returns()
    {
        var (repository, layout) = await FlowRepositoryAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0")).Success);
        await _environment.CommitFileAsync(repository, "notes.txt", "release notes\n", "release notes");
        await _environment.GitAsync(repository, "switch", "-q", "develop");
        await _environment.CommitFileAsync(repository, "notes.txt", "develop notes\n", "develop notes");
        await _environment.GitAsync(repository, "switch", "-q", "release/2.0");

        // The merge into develop conflicts, so the finish stops after it.
        await FinishAsync(layout, FlowBranchKind.Release, "2.0", keepBranch: false, [1, 1], tagExists: false, stopsAt: 5);
        await File.WriteAllTextAsync(Path.Combine(repository, "notes.txt"), "merged notes\n");
        await _environment.GitAsync(repository, "add", "notes.txt");
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");

        // Both merges and the tag are done: only the switches and the delete remain.
        await FinishAsync(layout, FlowBranchKind.Release, "2.0", keepBranch: false, [0, 0], tagExists: true);
    }

    // A repository with one commit on main, git-flow initialized, and develop checked out.
    private async Task<(string Repository, RepositoryLayout Layout)> FlowRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("flow");
        await _environment.CommitFileAsync(repository, "app.txt", "1.0\n", "initial");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);
        Assert.True((await GitFlow.InitAsync(_environment.Runner, layout, Classic)).Success);
        await _environment.GitAsync(repository, "switch", "-q", "develop");
        return (repository, layout);
    }

    // Finishes through the observed runner and compares its writes with FinishCommands, the first stopsAt of them when
    // the finish stops early. The merge message, git's own, is compared apart.
    private async Task FinishAsync(
        RepositoryLayout layout,
        FlowBranchKind kind,
        string name,
        bool keepBranch,
        int[] ahead,
        bool tagExists,
        int? stopsAt = null
    )
    {
        const string Slot = "<merge message>";
        var expected = GitFlow.FinishCommands(Classic, kind, name, keepBranch, ahead, tagExists, Slot);

        var result = await GitFlow.FinishAsync(_runner, layout, kind, name, keepBranch, null);

        Assert.Equal(stopsAt is null, result.Success);
        var writes = _runs.TakeWrites();
        foreach (var merge in writes.Where(command => command[0] == "merge"))
            Assert.StartsWith($"Merge branch '{FlowPrefix(kind)}{name}'", merge[5]);
        IReadOnlyList<IReadOnlyList<string>> normalized =
        [
            .. writes.Select(command =>
                command[0] == "merge" ? (IReadOnlyList<string>)[.. command.Take(5), Slot, .. command.Skip(6)] : command
            ),
        ];
        Assert.Equal(stopsAt is { } count ? [.. expected.Take(count)] : expected, normalized);
    }

    private static string FlowPrefix(FlowBranchKind kind) =>
        kind switch
        {
            FlowBranchKind.Feature => Classic.FeaturePrefix,
            FlowBranchKind.Release => Classic.ReleasePrefix,
            _ => Classic.HotfixPrefix,
        };

    // Records every command git is started with, and strips what GitEnvironment.BuildArguments prepends; a write's
    // prefix also carries gc.auto=0, which tells writes from reads.
    private sealed class RunRecorder(GitIsolation isolation) : IGitRunObserver
    {
        private readonly IReadOnlyList<string> _writePrefix = GitEnvironment.BuildArguments([], isRead: false, isolation);
        private readonly IReadOnlyList<string> _readPrefix = GitEnvironment.BuildArguments([], isRead: true, isolation);
        private readonly List<IReadOnlyList<string>> _started = [];
        private int _taken;

        public void OnStarted(GitRunStarted run)
        {
            lock (_started)
                _started.Add(run.Arguments);
        }

        public void OnCompleted(GitRunCompleted run) { }

        // The command of the last run.
        public IReadOnlyList<string> Last()
        {
            lock (_started)
                return Strip(_started[^1]).Command;
        }

        // The writes started since the last call, in order.
        public IReadOnlyList<string>[] TakeWrites()
        {
            lock (_started)
            {
                var writes = _started.Skip(_taken).Select(Strip).Where(run => run.IsWrite).Select(run => run.Command).ToArray();
                _taken = _started.Count;
                return writes;
            }
        }

        private (bool IsWrite, IReadOnlyList<string> Command) Strip(IReadOnlyList<string> arguments)
        {
            if (arguments.Take(_writePrefix.Count).SequenceEqual(_writePrefix))
                return (true, [.. arguments.Skip(_writePrefix.Count)]);
            if (arguments.Take(_readPrefix.Count).SequenceEqual(_readPrefix))
                return (false, [.. arguments.Skip(_readPrefix.Count)]);
            throw new InvalidOperationException($"Unexpected global arguments: {string.Join(' ', arguments)}");
        }
    }

    public void Dispose() => _environment.Dispose();
}
