using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

public sealed class PartialPatchBuilderTests
{
    private static FileDiff Diff(string patch) =>
        Assert.Single(UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(patch), new DiffOptions(), 1252));

    private static string Build(FileDiff diff, ApplyMode mode, params (int Hunk, int Line)[] lines) =>
        Encoding.UTF8.GetString(
            PartialPatchBuilder.Build(diff, lines.Select(l => new DiffLineRef(l.Hunk, l.Line)).ToHashSet(), mode)
        );

    // Old: 1 2 3 4 5 6 7 8 9 10 11 12. New: 1 2 3 three-and-a-half 4 5 7 8 9 10 11 twelve.
    private const string TwoHunks =
        "diff --git a/f.txt b/f.txt\n"
        + "index 1111111..2222222 100644\n"
        + "--- a/f.txt\n"
        + "+++ b/f.txt\n"
        + "@@ -1,7 +1,7 @@\n"
        + " 1\n 2\n 3\n+3.5\n 4\n 5\n-6\n 7\n"
        + "@@ -9,4 +9,4 @@\n"
        + " 9\n 10\n 11\n-12\n+twelve\n";

    [Fact]
    public void Staging_one_added_line_keeps_unselected_deletions_as_context()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Stage, (0, 3));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n@@ -1,7 +1,8 @@\n 1\n 2\n 3\n+3.5\n 4\n 5\n 6\n 7\n",
            patch
        );
    }

    [Fact]
    public void A_later_hunk_is_shifted_by_the_lines_an_earlier_one_adds()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Stage, (0, 3), (1, 3), (1, 4));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n"
                + "@@ -1,7 +1,8 @@\n 1\n 2\n 3\n+3.5\n 4\n 5\n 6\n 7\n"
                + "@@ -9,4 +10,4 @@\n 9\n 10\n 11\n-12\n+twelve\n",
            patch
        );
    }

    [Fact]
    public void Unstaging_one_deleted_line_drops_unselected_deletions_and_keeps_unselected_additions()
    {
        var patch = Build(Diff(TwoHunks), ApplyMode.Unstage, (0, 6), (1, 4));

        Assert.Equal(
            "diff --git a/f.txt b/f.txt\n--- a/f.txt\n+++ b/f.txt\n"
                + "@@ -1,8 +1,7 @@\n 1\n 2\n 3\n 3.5\n 4\n 5\n-6\n 7\n"
                + "@@ -10,3 +9,4 @@\n 9\n 10\n 11\n+twelve\n",
            patch
        );
    }

    [Fact]
    public void Build_hunk_selects_every_changed_line_of_that_hunk()
    {
        var diff = Diff(TwoHunks);

        Assert.Equal(
            Build(diff, ApplyMode.DiscardWorkTree, (1, 3), (1, 4)),
            Encoding.UTF8.GetString(PartialPatchBuilder.BuildHunk(diff, 1, ApplyMode.DiscardWorkTree))
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => PartialPatchBuilder.BuildHunk(diff, 2, ApplyMode.Stage));
    }

    [Fact]
    public void Nothing_selected_builds_an_empty_patch()
    {
        Assert.Empty(PartialPatchBuilder.Build(Diff(TwoHunks), new HashSet<DiffLineRef> { new(0, 0) }, ApplyMode.Stage));
        Assert.Empty(PartialPatchBuilder.Build(Diff(TwoHunks), new HashSet<DiffLineRef>(), ApplyMode.Unstage));
    }

    // Old: "a\nb" without a final newline. New: "a\nc\n".
    private const string NoNewline =
        "diff --git a/n.txt b/n.txt\n"
        + "index 1111111..2222222 100644\n"
        + "--- a/n.txt\n"
        + "+++ b/n.txt\n"
        + "@@ -1,2 +1,2 @@\n"
        + " a\n-b\n\\ No newline at end of file\n+c\n";

    [Fact]
    public void Staging_a_line_after_a_last_line_without_newline_gives_that_line_one()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.Stage, (0, 3));

        Assert.Equal(
            "diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,2 +1,3 @@\n a\n-b\n\\ No newline at end of file\n+b\n+c\n",
            patch
        );
    }

    [Fact]
    public void Staging_only_the_deletion_keeps_the_marker_on_the_removed_line()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.Stage, (0, 1));

        Assert.Equal(
            "diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,2 +1,1 @@\n a\n-b\n\\ No newline at end of file\n",
            patch
        );
    }

    [Fact]
    public void Restoring_a_line_without_newline_before_kept_lines_gives_it_one()
    {
        var patch = Build(Diff(NoNewline), ApplyMode.DiscardWorkTree, (0, 1));

        Assert.Equal("diff --git a/n.txt b/n.txt\n--- a/n.txt\n+++ b/n.txt\n@@ -1,3 +1,2 @@\n a\n-b\n c\n", patch);
    }

    private const string AddedFile =
        "diff --git a/new file.txt b/new file.txt\n"
        + "new file mode 100644\n"
        + "index 0000000..2222222\n"
        + "--- /dev/null\n"
        + "+++ b/new file.txt\t\n"
        + "@@ -0,0 +1,3 @@\n"
        + "+one\n+two\n+three\n";

    [Fact]
    public void An_added_file_stages_selected_lines_as_a_new_file()
    {
        var patch = Build(Diff(AddedFile), ApplyMode.Stage, (0, 0), (0, 2));

        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\nnew file mode 100644\n--- /dev/null\n+++ b/new file.txt\t\n@@ -0,0 +1,2 @@\n+one\n+three\n",
            patch
        );
    }

    [Fact]
    public void An_added_file_unstages_some_lines_as_a_modification_and_all_lines_as_a_new_file()
    {
        var some = Build(Diff(AddedFile), ApplyMode.Unstage, (0, 1));
        var all = Build(Diff(AddedFile), ApplyMode.Unstage, (0, 0), (0, 1), (0, 2));

        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\n--- a/new file.txt\t\n+++ b/new file.txt\t\n@@ -1,2 +1,3 @@\n one\n+two\n three\n",
            some
        );
        Assert.Equal(
            "diff --git a/new file.txt b/new file.txt\nnew file mode 100644\n--- /dev/null\n+++ b/new file.txt\t\n@@ -0,0 +1,3 @@\n+one\n+two\n+three\n",
            all
        );
    }

    private const string DeletedFile =
        "diff --git a/gone.txt b/gone.txt\n"
        + "deleted file mode 100644\n"
        + "index 2222222..0000000\n"
        + "--- a/gone.txt\n"
        + "+++ /dev/null\n"
        + "@@ -1,3 +0,0 @@\n"
        + "-one\n-two\n-three\n";

    [Fact]
    public void A_deleted_file_stages_some_lines_as_a_modification_and_all_lines_as_a_deletion()
    {
        var some = Build(Diff(DeletedFile), ApplyMode.Stage, (0, 1));
        var all = Build(Diff(DeletedFile), ApplyMode.Stage, (0, 0), (0, 1), (0, 2));

        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\n--- a/gone.txt\n+++ b/gone.txt\n@@ -1,3 +1,2 @@\n one\n-two\n three\n",
            some
        );
        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\ndeleted file mode 100644\n--- a/gone.txt\n+++ /dev/null\n@@ -1,3 +0,0 @@\n-one\n-two\n-three\n",
            all
        );
    }

    [Fact]
    public void Restoring_lines_of_a_deleted_file_recreates_it_from_the_selection()
    {
        var patch = Build(Diff(DeletedFile), ApplyMode.DiscardWorkTree, (0, 0), (0, 2));

        Assert.Equal(
            "diff --git a/gone.txt b/gone.txt\ndeleted file mode 100644\n--- a/gone.txt\n+++ /dev/null\n@@ -1,2 +0,0 @@\n-one\n-three\n",
            patch
        );
    }

    [Theory]
    [InlineData("diff --git a/b.dat b/b.dat\nindex 1111111..2222222 100644\nBinary files a/b.dat and b/b.dat differ\n")]
    [InlineData("diff --git a/m.sh b/m.sh\nold mode 100644\nnew mode 100755\n")]
    [InlineData(
        "diff --git a/m.sh b/m.sh\nold mode 100644\nnew mode 100755\nindex 1111111..2222222\n--- a/m.sh\n+++ b/m.sh\n@@ -1 +1 @@\n-a\n+b\n"
    )]
    [InlineData(
        "diff --git a/old.txt b/new.txt\nsimilarity index 90%\nrename from old.txt\nrename to new.txt\nindex 1111111..2222222 100644\n--- a/old.txt\n+++ b/new.txt\n@@ -1 +1 @@\n-a\n+b\n"
    )]
    [InlineData(
        "diff --git a/mod b/mod\nindex 1111111..2222222 160000\n--- a/mod\n+++ b/mod\n@@ -1 +1 @@\n-Subproject commit 1111111111111111111111111111111111111111\n+Subproject commit 2222222222222222222222222222222222222222\n"
    )]
    [InlineData(
        "diff --git a/big.psd b/big.psd\nindex 1111111..2222222 100644\n--- a/big.psd\n+++ b/big.psd\n@@ -1,3 +1,3 @@\n version https://git-lfs.github.com/spec/v1\n-oid sha256:aaaa\n+oid sha256:bbbb\n size 10\n"
    )]
    public void Whole_file_changes_cannot_be_applied_partially(string patch)
    {
        var diff = Diff(patch);

        Assert.False(PartialPatchBuilder.CanPartiallyApply(diff));
        Assert.Throws<ArgumentException>(() => PartialPatchBuilder.Build(diff, new HashSet<DiffLineRef>(), ApplyMode.Stage));
    }

    [Fact]
    public void A_truncated_diff_cannot_be_applied_partially()
    {
        var diff = Assert.Single(
            UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(TwoHunks), new DiffOptions { MaxLines = 3 }, 1252)
        );

        Assert.True(diff.IsTruncated);
        Assert.False(PartialPatchBuilder.CanPartiallyApply(diff));
    }

    [Fact]
    public void Text_changes_to_modified_added_and_deleted_files_can_be_applied_partially()
    {
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(TwoHunks)));
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(AddedFile)));
        Assert.True(PartialPatchBuilder.CanPartiallyApply(Diff(DeletedFile)));
    }

    [Fact]
    public void Names_git_would_quote_are_quoted()
    {
        var diff = new FileDiff(
            "say \"hi\".txt",
            "say \"hi\".txt",
            Darkraise.Git.Log.ChangeKind.Modified,
            false,
            "100644",
            "100644",
            null,
            [
                new DiffHunk(
                    1,
                    1,
                    1,
                    1,
                    "@@ -1 +1 @@",
                    [new DiffLine(DiffLineKind.Deleted, 1, null, "a"), new DiffLine(DiffLineKind.Added, null, 1, "b")]
                ),
            ],
            false
        );

        var patch = Build(diff, ApplyMode.Stage, (0, 0), (0, 1));

        Assert.StartsWith(
            "diff --git \"a/say \\\"hi\\\".txt\" \"b/say \\\"hi\\\".txt\"\n--- \"a/say \\\"hi\\\".txt\"\n+++ \"b/say \\\"hi\\\".txt\"\n",
            patch
        );
    }

    [Fact]
    public void The_no_newline_marker_does_not_count_toward_the_line_limit()
    {
        var added = string.Concat(Enumerable.Range(1, 10).Select(i => $"+line {i}\n"));
        var patch =
            $"diff --git a/f b/f\nnew file mode 100644\n--- /dev/null\n+++ b/f\n@@ -0,0 +1,10 @@\n{added}\\ No newline at end of file\n";

        var file = Assert.Single(UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(patch), new DiffOptions { MaxLines = 10 }, 1252));

        Assert.False(file.IsTruncated);
        Assert.Equal(10, file.Hunks.Single().Lines.Count(line => line.Kind == DiffLineKind.Added));
    }
}
