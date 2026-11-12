using System.Text;
using Darkraise.Git.Blame;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitBlameTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    [Fact]
    public async Task Each_line_names_the_commit_that_last_changed_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            ".mailmap",
            "New Name <new@example.com> Old Name <old@example.com>\n",
            "add mailmap"
        );
        var first = await _environment.CommitFileAsync(
            repository,
            "f.txt",
            "a\nb\nc\n",
            "first",
            "--author=Old Name <old@example.com>",
            "--date=2026-10-04T20:53:36+07:00"
        );
        var second = await _environment.CommitFileAsync(repository, "f.txt", "a\nB\nc\nd\n", "second subject");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "f.txt");

        Assert.Equal(new[] { 1, 2, 3, 4 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { first, second, first, second }, lines.Select(line => line.Sha));
        Assert.Equal(new[] { "a", "B", "c", "d" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { "first", "second subject", "first", "second subject" }, lines.Select(line => line.Summary));
        Assert.Equal("New Name", lines[0].Author.Name);
        Assert.Equal("new@example.com", lines[2].Author.Email);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 20, 53, 36, TimeSpan.FromHours(7)), lines[0].Author.When);
        Assert.Equal(TimeSpan.FromHours(7), lines[0].Author.When.Offset);
        Assert.Equal("Darkraise Test", lines[1].Author.Name);
    }

    [Fact]
    public async Task An_older_revision_unicode_and_crlf_content_are_read()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "tài liệu/ghi chú.md",
            "xin chào\r\nthế giới\r\n",
            "Thêm ghi chú",
            "--author=Đạt <dat@example.com>"
        );
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "replaced\n", "replace");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "tài liệu/ghi chú.md", "HEAD~1");

        Assert.Equal(new[] { "xin chào", "thế giới" }, lines.Select(line => line.Text));
        Assert.All(lines, line => Assert.Equal("Đạt", line.Author.Name));
        Assert.All(lines, line => Assert.Equal("Thêm ghi chú", line.Summary));
    }

    [Fact]
    public async Task A_missing_path_throws()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<GitCommandException>(() => GitBlame.ReadAsync(_environment.Runner, layout, "missing.txt"));
    }

    [Fact]
    public void The_parser_reuses_commit_fields_that_appear_only_once()
    {
        const string first = "973fd9d9da64061217c2c38ce98a93150a82bb9e";
        const string second = "7fa6d74a866c12db8f228fde730807a395ece470";
        var output =
            $"{first} 1 1 1\nauthor New Name\nauthor-mail <new@example.com>\nauthor-time 1791122016\nauthor-tz +0700\n"
            + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
            + "summary first\nboundary\nfilename f.txt\n\ta\n"
            + $"{second} 2 2 1\nauthor Darkraise Test\nauthor-mail <test@darkraise.invalid>\nauthor-time 1791214806\nauthor-tz -0130\n"
            + "committer Darkraise Test\ncommitter-mail <test@darkraise.invalid>\ncommitter-time 1791214806\ncommitter-tz +0700\n"
            + $"summary second subject\nprevious {first} f.txt\nfilename f.txt\n\tB\r\n"
            + $"{first} 3 3 2\n\tc\n{first} 4 4\n\t\n";

        var lines = BlamePorcelainParser.Parse(Encoding.UTF8.GetBytes(output), 1252);

        Assert.Equal(new[] { 1, 2, 3, 4 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { "a", "B", "c", "" }, lines.Select(line => line.Text));
        Assert.Equal(new[] { first, second, first, first }, lines.Select(line => line.Sha));
        Assert.Equal("first", lines[3].Summary);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1791214806).ToOffset(new TimeSpan(-1, -30, 0)), lines[1].Author.When);
    }

    [Fact]
    public void Content_that_is_not_utf8_uses_the_fallback_code_page()
    {
        var header = Encoding.UTF8.GetBytes(
            "973fd9d9da64061217c2c38ce98a93150a82bb9e 1 1 1\nauthor A\nauthor-mail <a@b>\nauthor-time 0\nauthor-tz +0000\nsummary s\n\tcaf"
        );

        var lines = BlamePorcelainParser.Parse([.. header, 0xE9, (byte)'\n'], 1252);

        Assert.Equal("café", Assert.Single(lines).Text);
    }

    [Fact]
    public async Task A_revision_that_looks_like_an_option_is_refused()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "a\nb\nc\n", "first");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() => GitBlame.ReadAsync(_environment.Runner, layout, "f.txt", "-L1,1"));
    }

    [Theory]
    [InlineData("+9999", 0)]
    [InlineData("-9999", 0)]
    [InlineData("+0099", 0)]
    [InlineData("-0160", 0)]
    [InlineData("+0700", 420)]
    public void An_out_of_range_author_zone_reads_as_no_offset(string zone, int expectedMinutes)
    {
        var lines = BlamePorcelainParser.Parse(Encoding.UTF8.GetBytes(Porcelain("1791122016", zone)), 1252);

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), Assert.Single(lines).Author.When.Offset);
    }

    [Theory]
    [InlineData("99999999999999")]
    [InlineData("999999999999999999999999")]
    public void An_unusable_author_time_is_invalid_data(string time)
    {
        Assert.Throws<InvalidDataException>(() =>
            BlamePorcelainParser.Parse(Encoding.UTF8.GetBytes(Porcelain(time, "+0000")), 1252)
        );
    }

    private static string Porcelain(string time, string zone) =>
        $"{new string('a', 40)} 1 1 1\nauthor A\nauthor-mail <a@example.com>\nauthor-time {time}\nauthor-tz {zone}\n"
        + "committer A\ncommitter-mail <a@example.com>\ncommitter-time 1791122016\ncommitter-tz +0000\n"
        + "summary s\nfilename f.txt\n\tx\n";

    public void Dispose() => _environment.Dispose();

    [Fact]
    public async Task A_committed_empty_file_has_no_blame_lines()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "empty.txt", "", "add an empty file");
        var layout = await LayoutAsync(repository);

        var lines = await GitBlame.ReadAsync(_environment.Runner, layout, "empty.txt");

        Assert.Empty(lines);
    }

    [Fact]
    public void A_sha256_header_that_repeats_a_commit_gives_each_line_its_number_and_commit()
    {
        var sha = new string('a', 64);
        var output =
            $"{sha} 1 1 2\nauthor A\nauthor-mail <a@example.com>\nauthor-time 1791122016\nauthor-tz +0000\n"
            + "committer A\ncommitter-mail <a@example.com>\ncommitter-time 1791122016\ncommitter-tz +0000\n"
            + $"summary s\nfilename f.txt\n\tone\n{sha} 2 2\n\ttwo\n";

        var lines = BlamePorcelainParser.Parse(Encoding.UTF8.GetBytes(output), 1252);

        Assert.Equal(new[] { 1, 2 }, lines.Select(line => line.LineNumber));
        Assert.Equal(new[] { "one", "two" }, lines.Select(line => line.Text));
        Assert.All(
            lines,
            line =>
            {
                Assert.Equal(sha, line.Sha);
                Assert.Equal("s", line.Summary);
            }
        );
    }
}
