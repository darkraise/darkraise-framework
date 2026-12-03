using System.Text;
using Darkraise.Git.Lfs;

namespace Darkraise.Tests.Git;

// Runs without git-lfs: pointer and .gitattributes parsing are pure.
public sealed class GitLfsParsingTests
{
    private const string Oid = "sha256:4859402c258b836d02e955d1090e29f586e58b2040504d68afec3d8d43757bba";

    // The pointer git-lfs 3.7.1 stored for "hello lfs\n" (probe, 2026-10-06).
    private const string Recorded = "version https://git-lfs.github.com/spec/v1\noid " + Oid + "\nsize 10\n";

    [Theory]
    [InlineData(Recorded)]
    [InlineData("version https://hawser.github.com/spec/v1\noid " + Oid + "\nsize 10\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\next-0-foo sha256:00\noid " + Oid + "\nsize 0\n")]
    public void Pointers_in_the_spec_format_are_recognised(string text)
    {
        Assert.True(GitLfs.IsPointer(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid " + Oid + "\nsize 10")]
    [InlineData("version https://git-lfs.github.com/spec/v1\r\noid " + Oid + "\r\nsize 10\r\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\nsize 10\noid " + Oid + "\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid " + Oid + "\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\nsize 10\n")]
    [InlineData(
        "version https://git-lfs.github.com/spec/v1\noid sha256:4859402C258B836D02E955D1090E29F586E58B2040504D68AFEC3D8D43757BBA\nsize 10\n"
    )]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid sha256:4859402c\nsize 10\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid sha1:4859402c258b836d02e955d1090e29f586e58b20\nsize 10\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid " + Oid + "\nsize ten\n")]
    [InlineData("version https://git-lfs.github.com/spec/v1\noid  " + Oid + "\nsize 10\n")]
    [InlineData("version https://example.com/spec/v9\noid " + Oid + "\nsize 10\n")]
    [InlineData("oid " + Oid + "\nversion https://git-lfs.github.com/spec/v1\nsize 10\n")]
    [InlineData("hello lfs\n")]
    public void Anything_else_is_not_a_pointer(string text)
    {
        Assert.False(GitLfs.IsPointer(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void A_pointer_must_stay_under_1024_bytes_and_be_utf8()
    {
        var padded =
            "version https://git-lfs.github.com/spec/v1\next-0-pad " + new string('a', 1024) + "\noid " + Oid + "\nsize 10\n";
        byte[] latin1 = [.. Encoding.UTF8.GetBytes(Recorded[..^1]), 0xE9, (byte)'\n'];

        Assert.False(GitLfs.IsPointer(Encoding.UTF8.GetBytes(padded)));
        Assert.False(GitLfs.IsPointer(latin1));
    }

    [Fact]
    public void Tracked_patterns_are_read_from_lfs_filter_lines()
    {
        var gitattributes =
            "# binaries\r\n"
            + "*.bin filter=lfs diff=lfs merge=lfs -text\r\n"
            + "my[[:space:]]file.psd filter=lfs diff=lfs merge=lfs -text\r\n"
            + "*.txt text eol=lf\r\n"
            + "[attr]lfsmacro filter=lfs diff=lfs merge=lfs\r\n"
            + "\r\n"
            + "docs/*.pdf\tfilter=lfs -text\r\n"
            + "*.bin filter=lfs diff=lfs merge=lfs -text\r\n"
            + "filter=lfs\n";

        Assert.Equal(new[] { "*.bin", "my[[:space:]]file.psd", "docs/*.pdf" }, GitLfs.ParseTrackedPatterns(gitattributes));
        Assert.Empty(GitLfs.ParseTrackedPatterns(""));
    }

    [Fact]
    public void Hooks_and_version_output_are_recognised()
    {
        // The pre-push hook git-lfs 3.7.1 installs (probe, 2026-10-06), shortened to its last line.
        Assert.True(GitLfs.IsLfsHook("#!/bin/sh\ncommand -v git-lfs >/dev/null 2>&1 || exit 2\ngit lfs pre-push \"$@\"\n"));
        Assert.False(GitLfs.IsLfsHook("#!/bin/sh\nnpx husky run pre-push\n"));
        Assert.True(GitLfs.IsLfsVersion("git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)\n"));
        Assert.False(GitLfs.IsLfsVersion("git: 'lfs' is not a git command. See 'git --help'.\n"));
    }
}
