using System.Text;
using Darkraise.Git.Commits;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitCommitsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path, GitRunner? runner = null)
    {
        var result = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<(string Repository, RepositoryLayout Layout)> StagedChangeAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a changed\n");
        await _environment.GitAsync(repository, "add", "a.txt");
        return (repository, await LayoutAsync(repository));
    }

    private Task<string> MessageAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "show", "-s", "--format=%B", revision);

    private static Task WriteHookAsync(string repository, string name, string script)
    {
        GitTestEnvironment.WriteExecutableScript(Path.Combine(repository, ".git", "hooks", name), "#!/bin/sh\n" + script + "\n");
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_multi_line_message_is_committed_through_stdin()
    {
        var (repository, layout) = await StagedChangeAsync();

        var result = await GitCommits.CreateAsync(
            _environment.Runner,
            layout,
            new CommitRequest("feat: thêm tiếng Việt ✓\r\n\r\n#123 stays, it is not a comment\r\nsecond \"quoted\" line\r\n")
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(new[] { "commit", "-F", "-" }, result.Run.Arguments.TakeLast(3));
        Assert.Equal(
            "feat: thêm tiếng Việt ✓\n\n#123 stays, it is not a comment\nsecond \"quoted\" line",
            await MessageAsync(repository)
        );
    }

    [Fact]
    public async Task Amending_replaces_the_message_and_adds_the_staged_change()
    {
        var (repository, layout) = await StagedChangeAsync();
        var original = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var result = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("amended") { Amend = true });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("amended", await MessageAsync(repository));
        Assert.Equal("1", await _environment.GitAsync(repository, "rev-list", "--count", "HEAD"));
        Assert.NotEqual(original, await _environment.GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Equal("a changed", await _environment.GitAsync(repository, "show", "HEAD:a.txt"));
    }

    [Fact]
    public async Task An_empty_commit_needs_allow_empty()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        var layout = await LayoutAsync(repository);

        var refused = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("empty"));
        var allowed = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("empty") { AllowEmpty = true });

        Assert.Equal(GitErrorKind.NothingToCommit, refused.Error);
        Assert.True(allowed.Success, allowed.Run.StandardError);
        Assert.Equal("empty", await MessageAsync(repository));
    }

    [Fact]
    public async Task A_failing_hook_stops_the_commit_unless_verification_is_skipped()
    {
        var (repository, layout) = await StagedChangeAsync();
        await WriteHookAsync(repository, "pre-commit", "echo \"pre-commit: thiếu kiểm thử\" >&2\nexit 1");

        var blocked = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("blocked"));
        var skipped = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("skipped") { NoVerify = true });

        Assert.Equal(GitErrorKind.HookFailed, blocked.Error);
        Assert.Contains("pre-commit: thiếu kiểm thử", blocked.Run.StandardError);
        Assert.True(skipped.Success, skipped.Run.StandardError);
        Assert.Equal("skipped", await MessageAsync(repository));
    }

    [Fact]
    public async Task The_prepare_commit_msg_hook_can_edit_the_message()
    {
        var (repository, layout) = await StagedChangeAsync();
        await WriteHookAsync(repository, "prepare-commit-msg", "printf '\\nRefs: TICKET-1\\n' >> \"$1\"");

        var result = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("subject"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("subject\n\nRefs: TICKET-1", await MessageAsync(repository));
    }

    [Fact]
    public async Task Signing_follows_the_request_over_the_configuration()
    {
        var signing = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = new GitIsolation(_environment.Home)
                {
                    ExtraConfig = ["commit.gpgsign=true", "gpg.program=darkraise-no-such-gpg"],
                },
            }
        );
        var (_, plainLayout) = await StagedChangeAsync();
        var layout = await LayoutAsync(plainLayout.CommandDirectory, signing);
        await _environment.GitAsync(layout.CommandDirectory, "config", "gpg.program", "darkraise-no-such-gpg");

        var configured = await GitCommits.CreateAsync(signing, layout, new CommitRequest("configured"));
        var forced = await GitCommits.CreateAsync(_environment.Runner, layout, new CommitRequest("forced") { Sign = true });
        var unsigned = await GitCommits.CreateAsync(signing, layout, new CommitRequest("unsigned") { Sign = false });

        Assert.Equal(GitErrorKind.SigningFailed, configured.Error);
        Assert.Equal(GitErrorKind.SigningFailed, forced.Error);
        Assert.True(unsigned.Success, unsigned.Run.StandardError);
        Assert.Contains("--no-gpg-sign", unsigned.Run.Arguments);
    }

    [Fact]
    public async Task The_first_commit_of_an_unborn_branch_is_created()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, "first.txt"), "first\n");
        await _environment.GitAsync(repository, "add", "first.txt");

        var result = await GitCommits.CreateAsync(_environment.Runner, await LayoutAsync(repository), new CommitRequest("root"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("root", await MessageAsync(repository));
    }

    [Fact]
    public async Task The_template_is_read_from_the_configured_file()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unset = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);
        await File.WriteAllTextAsync(Path.Combine(repository, ".gitmessage"), "type(scope): subject\n\n# why\n");
        await _environment.GitAsync(repository, "config", "commit.template", ".gitmessage");
        var relative = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);
        await _environment.GitAsync(repository, "config", "commit.template", "missing.txt");
        var missing = await GitCommits.ReadTemplateAsync(_environment.Runner, layout);

        Assert.Null(unset);
        Assert.Equal("type(scope): subject\n\n# why\n", relative);
        Assert.Null(missing);
    }

    [Fact]
    public async Task The_head_message_prefills_an_amend()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unborn = await GitCommits.ReadHeadMessageAsync(_environment.Runner, layout);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "subject line", "-m", "body line");

        var message = await GitCommits.ReadHeadMessageAsync(_environment.Runner, layout);

        Assert.Null(unborn);
        Assert.Equal("subject line\n\nbody line", message);
    }

    [Fact]
    public void Messages_are_utf8_without_a_byte_order_mark_and_with_lf_endings()
    {
        Assert.Equal("a\nb\n"u8.ToArray(), GitCommits.EncodeMessage("a\r\nb\r\n"));
        Assert.Equal("ệ"u8.ToArray(), GitCommits.EncodeMessage("ệ"));
    }

    [Fact]
    public void Only_crlf_pairs_are_rewritten_in_a_message()
    {
        const string Others = "lone\rcr\u0085nel\u2028ls\u2029ps";

        Assert.Equal(Encoding.UTF8.GetBytes(Others), GitCommits.EncodeMessage(Others));
        Assert.Equal("a\n\rb"u8.ToArray(), GitCommits.EncodeMessage("a\r\n\rb"));
    }

    public void Dispose() => _environment.Dispose();
}
