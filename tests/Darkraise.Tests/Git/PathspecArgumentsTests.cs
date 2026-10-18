using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class PathspecArgumentsTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static string[] Names(int count) => Enumerable.Range(0, count).Select(i => $"f{i}.txt").ToArray();

    [Fact]
    public void A_short_list_is_passed_inline_as_literal_pathspecs()
    {
        var (arguments, input) = PathspecArguments.Build(["a.txt", "dir/b c.txt", "a[1].txt"]);

        Assert.Equal(new[] { "--", ":(literal)a.txt", ":(literal)dir/b c.txt", ":(literal)a[1].txt" }, arguments);
        Assert.Null(input);
    }

    [Fact]
    public void More_than_the_inline_limit_goes_through_stdin()
    {
        var (atLimit, atLimitInput) = PathspecArguments.Build(Names(PathspecArguments.InlineLimit));
        var (overLimit, overLimitInput) = PathspecArguments.Build(Names(PathspecArguments.InlineLimit + 1));

        Assert.Equal(PathspecArguments.InlineLimit + 1, atLimit.Count);
        Assert.Null(atLimitInput);
        Assert.Equal(new[] { "--pathspec-from-file=-", "--pathspec-file-nul" }, overLimit);
        Assert.NotNull(overLimitInput);
        var entries = Encoding.UTF8.GetString(overLimitInput.Value.Span).Split('\0');
        Assert.Equal(PathspecArguments.InlineLimit + 2, entries.Length);
        Assert.Equal(":(literal)f0.txt", entries[0]);
        Assert.Equal("", entries[^1]);
    }

    [Fact]
    public void A_long_total_length_goes_through_stdin()
    {
        // Each inline path costs ":(literal)" (10) plus its length plus one separator.
        var fits = new string('a', PathspecArguments.InlineCharacterLimit - 11);
        var tooLong = new string('a', PathspecArguments.InlineCharacterLimit - 10);

        Assert.Null(PathspecArguments.Build([fits]).StandardInput);
        Assert.NotNull(PathspecArguments.Build([tooLong]).StandardInput);
    }

    [Fact]
    public void Empty_lists_and_bad_paths_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build([]));
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build([""]));
        Assert.Throws<ArgumentException>(() => PathspecArguments.Build(["a\0b"]));
        Assert.Throws<ArgumentNullException>(() => PathspecArguments.Build(null!));
    }

    private async Task<string> RepositoryWithFilesAsync(IEnumerable<string> names)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        foreach (var name in names)
            await File.WriteAllTextAsync(Path.Combine(repository, name), name);
        return repository;
    }

    private async Task<GitRunResult> AddAsync(string repository, IReadOnlyList<string> paths)
    {
        var (arguments, input) = PathspecArguments.Build(paths);
        return await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["add", .. arguments]) { IsRead = false, StandardInput = input }
        );
    }

    [Fact]
    public async Task Git_reads_both_forms_and_treats_glob_characters_literally()
    {
        var inlinePaths = new[] { "tài liệu.md", "b[1].txt" };
        var many = Names(150).Append("a[1].txt").Append("ghi chú.md").ToArray();
        var repository = await RepositoryWithFilesAsync([.. many, .. inlinePaths, "a1.txt", "b1.txt"]);

        var inline = await AddAsync(repository, inlinePaths);
        var fromStdin = await AddAsync(repository, many);

        Assert.True(inline.Success, inline.StandardError);
        Assert.True(fromStdin.Success, fromStdin.StandardError);
        var staged = (await _environment.GitAsync(repository, "diff", "--cached", "--name-only", "-z")).Split(
            '\0',
            StringSplitOptions.RemoveEmptyEntries
        );
        Assert.Equal(154, staged.Length);
        Assert.Contains("a[1].txt", staged);
        Assert.Contains("b[1].txt", staged);
        Assert.Contains("tài liệu.md", staged);
        Assert.Contains("ghi chú.md", staged);
        Assert.DoesNotContain("a1.txt", staged);
        Assert.DoesNotContain("b1.txt", staged);
    }

    public void Dispose() => _environment.Dispose();
}
