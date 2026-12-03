using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Darkraise.Git.Editing;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Rebase;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

// Every rebase here runs real git, which starts the helper host as its sequence editor and editor; the host asks
// the in-process EditorServer, whose IGitEditor rewrites the files.
public sealed class GitInteractiveRebaseTests : IDisposable
{
    private static readonly string HostExe = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "Darkraise.Tests.AskpassHost.exe" : "Darkraise.Tests.AskpassHost"
    );

    private readonly GitTestEnvironment _environment = new();

    // Bounds every edit, so a helper that never gets its answer fails the test instead of hanging it.
    private static EditorServer Server(IGitEditor editor) => new(editor) { EditTimeout = TimeSpan.FromSeconds(60) };

    // Rewrites the to-do list with `todo` (null declines) and each message with `message` (null declines).
    private sealed class RebaseEditor(
        Func<IReadOnlyList<RebaseTodoItem>, IReadOnlyList<RebaseTodoItem>?> todo,
        Func<string, string?>? message = null
    ) : IGitEditor
    {
        public ConcurrentQueue<(EditorRequest Request, string Text)> Received { get; } = new();

        public async Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            var text = await File.ReadAllTextAsync(request.FilePath, cancellationToken);
            Received.Enqueue((request, text));
            string? replacement;
            if (request.Kind == EditorRequestKind.RebaseTodo)
                replacement = todo(RebaseTodo.Parse(text)) is { } items ? RebaseTodo.Format(items) : null;
            else
                replacement = message is null ? text : message(text);
            if (replacement is null)
                return false;
            await File.WriteAllTextAsync(request.FilePath, replacement, cancellationToken);
            return true;
        }
    }

    private GitRunner BridgedRunner(EditorServer server) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = HostExe,
                EditorPipeName = server.PipeName,
            }
        );

    // main: base, then "commit a" to "commit d", each adding its own file.
    private async Task<(string Repository, RepositoryLayout Layout, string Base)> FourCommitsAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        foreach (var name in new[] { "a", "b", "c", "d" })
            await _environment.CommitFileAsync(repository, $"{name}.txt", $"{name}\n", $"commit {name}");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, baseSha);
    }

    private async Task<string[]> SubjectsAsync(string repository) =>
        (await _environment.GitAsync(repository, "log", "--format=%s")).Split('\n');

    private static RebaseTodoItem Find(IReadOnlyList<RebaseTodoItem> items, string subject) =>
        items.Single(item => item.Subject == subject);

    private async Task<(GitOperationResult Result, RebaseEditor Editor)> RebaseAsync(
        RepositoryLayout layout,
        string upstream,
        Func<IReadOnlyList<RebaseTodoItem>, IReadOnlyList<RebaseTodoItem>?> todo,
        Func<string, string?>? message = null,
        bool autoStash = false
    )
    {
        var editor = new RebaseEditor(todo, message);
        await using var server = Server(editor);
        server.Start();
        var result = await GitInteractiveRebase.StartAsync(BridgedRunner(server), layout, upstream, autoStash);
        return (result, editor);
    }

    [Fact]
    public async Task Commits_are_reordered_and_dropped_as_the_host_rewrote_the_list()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items =>
                [
                    Find(items, "commit c"),
                    Find(items, "commit a"),
                    Find(items, "commit b") with
                    {
                        Action = RebaseAction.Drop,
                    },
                    Find(items, "commit d"),
                ]
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit a", "commit c", "base" }, await SubjectsAsync(repository));
        Assert.False(File.Exists(Path.Combine(repository, "b.txt")));
        var (request, text) = Assert.Single(editor.Received);
        Assert.Equal(EditorRequestKind.RebaseTodo, request.Kind);
        Assert.EndsWith(Path.Combine("rebase-merge", "git-rebase-todo"), request.FilePath);
        Assert.Equal(
            new[] { "commit a", "commit b", "commit c", "commit d" },
            RebaseTodo.Parse(text).Select(item => item.Subject)
        );
    }

    [Fact]
    public async Task A_reword_asks_the_host_for_the_new_message()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit a" ? item with { Action = RebaseAction.Reword } : item)],
            text => text.StartsWith("commit a\n", StringComparison.Ordinal) ? "a, reworded\n" : null
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit c", "commit b", "a, reworded", "base" }, await SubjectsAsync(repository));
        Assert.Equal(
            new[] { EditorRequestKind.RebaseTodo, EditorRequestKind.CommitMessage },
            editor.Received.Select(received => received.Request.Kind)
        );
        Assert.EndsWith("COMMIT_EDITMSG", editor.Received.Last().Request.FilePath);
    }

    [Fact]
    public async Task A_squash_combines_two_commits_under_the_message_the_host_writes()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, editor) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit b" ? item with { Action = RebaseAction.Squash } : item)],
            text => text.Contains("# This is a combination of 2 commits.", StringComparison.Ordinal) ? "a and b\n" : null
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit d", "commit c", "a and b", "base" }, await SubjectsAsync(repository));
        Assert.Equal("a.txt\nb.txt", await _environment.GitAsync(repository, "show", "--name-only", "--format=", "HEAD~2"));
        Assert.Equal(2, editor.Received.Count);
    }

    [Fact]
    public async Task A_declined_list_aborts_before_anything_changes()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var (result, _) = await RebaseAsync(layout, baseSha, _ => null);

        Assert.False(result.Success);
        Assert.Contains("problem with the editor", result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task An_emptied_list_aborts_with_nothing_to_do()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var (result, _) = await RebaseAsync(layout, baseSha, _ => []);

        Assert.False(result.Success);
        Assert.Contains("nothing to do", result.Run.StandardError);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    [Fact]
    public async Task An_edit_item_stops_with_the_rebase_in_progress()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();

        var (result, _) = await RebaseAsync(
            layout,
            baseSha,
            items => [.. items.Select(item => item.Subject == "commit a" ? item with { Action = RebaseAction.Edit } : item)]
        );

        Assert.True(result.Success, result.Run.StandardError);
        var state = OperationStateReader.Read(layout);
        Assert.Equal((OperationKind.Rebase, 1, 4, "main"), (state.Kind, state.Step, state.Total, state.HeadName));
        await _environment.GitAsync(repository, "rebase", "--abort");
    }

    [Fact]
    public async Task A_reordering_that_conflicts_stops_as_a_conflict()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "f.txt", "0\n", "base");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "f.txt", "2\n", "two");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var (result, _) = await RebaseAsync(open.Layout, baseSha, items => [.. items.Reverse()]);

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        var state = OperationStateReader.Read(open.Layout);
        Assert.Equal((OperationKind.Rebase, 1, 2), (state.Kind, state.Step, state.Total));
        await _environment.GitAsync(repository, "rebase", "--abort");
    }

    [Fact]
    public async Task Local_changes_are_stashed_only_when_asked()
    {
        var (repository, layout, baseSha) = await FourCommitsAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "d.txt"), "local change\n");

        var (refused, _) = await RebaseAsync(layout, baseSha, items => [.. items.Reverse()]);
        var (stashed, _) = await RebaseAsync(layout, baseSha, items => [.. items.Reverse()], autoStash: true);

        Assert.False(refused.Success);
        Assert.Contains("You have unstaged changes", refused.Run.StandardError);
        Assert.True(stashed.Success, stashed.Run.StandardError);
        Assert.Equal(new[] { "commit a", "commit b", "commit c", "commit d", "base" }, await SubjectsAsync(repository));
        Assert.Equal("local change\n", await File.ReadAllTextAsync(Path.Combine(repository, "d.txt")));
    }

    [Fact]
    public async Task A_rebase_with_nothing_to_replay_offers_noop_and_succeeds_unchanged()
    {
        var (repository, layout, _) = await FourCommitsAsync();
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var received = new ConcurrentQueue<string>();
        var editor = new DelegateEditor(
            async (request, token) =>
            {
                received.Enqueue(await File.ReadAllTextAsync(request.FilePath, token));
                return true;
            }
        );
        await using var server = Server(editor);
        server.Start();

        var result = await GitInteractiveRebase.StartAsync(BridgedRunner(server), layout, "HEAD", autoStash: false);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.StartsWith("noop\n", Assert.Single(received));
        Assert.Empty(RebaseTodo.Parse(received.Single()));
        Assert.Equal(head, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
    }

    private sealed class DelegateEditor(Func<EditorRequest, CancellationToken, Task<bool>> edit) : IGitEditor
    {
        public Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken) =>
            edit(request, cancellationToken);
    }

    [Fact]
    public async Task A_list_git_writes_for_merges_and_branches_round_trips()
    {
        // base - side work (branch side) and base - a (branch stack) - merge of side - c on main.
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "side");
        await _environment.CommitFileAsync(repository, "s.txt", "s\n", "side work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "commit a");
        await _environment.GitAsync(repository, "branch", "stack");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "Merge branch 'side'", "side");
        await _environment.CommitFileAsync(repository, "c.txt", "c\n", "commit c");
        var captured = new ConcurrentQueue<string>();
        await using var server = Server(
            new DelegateEditor(
                async (request, token) =>
                {
                    captured.Enqueue(await File.ReadAllTextAsync(request.FilePath, token));
                    return false;
                }
            )
        );
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(
                new GitInvocation(repository, ["rebase", "-i", "--rebase-merges", "--update-refs", "--exec", "true", baseSha])
                {
                    IsRead = false,
                    UseEditor = true,
                }
            );

        Assert.False(result.Success);
        var text = Assert.Single(captured);
        var items = RebaseTodo.Parse(text);
        var commandLines = CommandLines(text);
        Assert.Equal(commandLines, RebaseTodo.Format(items));
        Assert.Equal(items, RebaseTodo.Parse(RebaseTodo.Format(items)));
        Assert.Equal(
            new[]
            {
                RebaseAction.Pick,
                RebaseAction.Exec,
                RebaseAction.Label,
                RebaseAction.Reset,
                RebaseAction.Merge,
                RebaseAction.UpdateRef,
            },
            items.Select(item => item.Action).Distinct().Order()
        );
        Assert.Contains(new RebaseTodoItem(RebaseAction.UpdateRef, null, null, "refs/heads/stack"), items);
    }

    [Theory]
    [InlineData("ab cd")]
    [InlineData("ab\tcd")]
    public void A_commit_operand_holding_whitespace_is_refused(string sha)
    {
        Assert.Throws<ArgumentException>(() => RebaseTodo.Format([new RebaseTodoItem(RebaseAction.Pick, sha, "subject", null)]));
    }

    // git's command lines in the form Format writes. git 2.47 writes "pick <sha> <subject>" and git 2.53
    // "pick <sha> # <subject>"; Format always writes the second, which every git reads.
    private const string BareSubject = @"^((?:pick|reword|edit|squash|drop|fixup(?: -[Cc])?) [0-9a-f]+ )(?!#)";

    private static string CommandLines(string todo) =>
        string.Concat(
            todo.Split('\n')
                .Where(line => line.Length > 0 && char.IsAsciiLetter(line[0]))
                .Select(line => Regex.Replace(line, BareSubject, "$1# ") + "\n")
        );

    // The same list as git 2.47 and git 2.53 write it: only the later one puts "# " before a pick's subject. A literal
    // list exercises both forms whichever git the machine has.
    [Theory]
    [InlineData("")]
    [InlineData("# ")]
    public void A_list_in_either_git_form_round_trips(string beforeSubject)
    {
        var text =
            $"label onto\n\n# Branch side\nreset onto\npick b173e8f {beforeSubject}side work\nexec true\nlabel side\n\n"
            + $"reset onto\npick 6c2f1d0 {beforeSubject}commit a\nupdate-ref refs/heads/stack\n"
            + "merge -C 9e1b7aa side # Merge branch 'side'\n\n# Rebase 0a1b2c3..9e1b7aa onto 0a1b2c3\n";
        var items = RebaseTodo.Parse(text);
        var commandLines = CommandLines(text);

        Assert.Equal(commandLines, RebaseTodo.Format(items));
        Assert.Equal(items, RebaseTodo.Parse(RebaseTodo.Format(items)));
    }

    [Fact]
    public async Task Without_an_editor_bridge_the_rebase_is_refused()
    {
        var (_, layout, baseSha) = await FourCommitsAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitInteractiveRebase.StartAsync(_environment.Runner, layout, baseSha, autoStash: false)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitInteractiveRebase.ContinueAsync(_environment.Runner, layout)
        );
        await Assert.ThrowsAsync<InvalidOperationException>(() => GitInteractiveRebase.SkipAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task Skipping_a_conflicting_commit_asks_the_host_for_the_next_reworded_message()
    {
        // Reversed, "two" (1 -> 2) is replayed onto base (0) first and conflicts; skipping it leaves "one" to reword.
        var repository = await _environment.InitRepositoryAsync("repo");
        var baseSha = await _environment.CommitFileAsync(repository, "f.txt", "0\n", "base");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "f.txt", "2\n", "two");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var editor = new RebaseEditor(
            items =>
                [.. items.Reverse().Select(item => item.Subject == "one" ? item with { Action = RebaseAction.Reword } : item)],
            text => text.StartsWith("one\n", StringComparison.Ordinal) ? "one, reworded after the skip\n" : null
        );
        await using var server = Server(editor);
        server.Start();
        var runner = BridgedRunner(server);

        var started = await GitInteractiveRebase.StartAsync(runner, open.Layout, baseSha, autoStash: false);
        var skipped = await GitInteractiveRebase.SkipAsync(runner, open.Layout);

        Assert.Equal(GitErrorKind.Conflict, started.Error);
        Assert.True(skipped.Success, skipped.Run.StandardError);
        Assert.Equal(new[] { "one, reworded after the skip", "base" }, await SubjectsAsync(repository));
        Assert.Equal(
            new[] { EditorRequestKind.RebaseTodo, EditorRequestKind.CommitMessage },
            editor.Received.Select(received => received.Request.Kind)
        );
        Assert.Equal(OperationKind.None, OperationStateReader.Read(open.Layout).Kind);
    }

    [Fact]
    public async Task Continuing_after_a_conflict_asks_the_host_for_the_reworded_message()
    {
        // work rewrites f.txt, main rewrites it differently, so rewording work onto main stops on a conflict first.
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "0\n", "base");
        await _environment.GitAsync(repository, "branch", "work");
        await _environment.CommitFileAsync(repository, "f.txt", "main\n", "main change");
        await _environment.GitAsync(repository, "checkout", "-q", "work");
        await _environment.CommitFileAsync(repository, "f.txt", "work\n", "work change");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var editor = new RebaseEditor(
            items => [.. items.Select(item => item with { Action = RebaseAction.Reword })],
            text => text.StartsWith("work change\n", StringComparison.Ordinal) ? "work, reworded after the conflict\n" : null
        );
        await using var server = Server(editor);
        server.Start();
        var runner = BridgedRunner(server);

        var started = await GitInteractiveRebase.StartAsync(runner, open.Layout, "main", autoStash: false);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "main and work\n");
        await _environment.GitAsync(repository, "add", "f.txt");
        var continued = await GitInteractiveRebase.ContinueAsync(runner, open.Layout);

        Assert.Equal(GitErrorKind.Conflict, started.Error);
        Assert.True(continued.Success, continued.Run.StandardError);
        Assert.Equal(new[] { "work, reworded after the conflict", "main change", "base" }, await SubjectsAsync(repository));
        Assert.Equal(
            new[] { EditorRequestKind.RebaseTodo, EditorRequestKind.CommitMessage },
            editor.Received.Select(received => received.Request.Kind)
        );
        Assert.Equal(OperationKind.None, OperationStateReader.Read(open.Layout).Kind);
    }

    public void Dispose() => _environment.Dispose();
}
