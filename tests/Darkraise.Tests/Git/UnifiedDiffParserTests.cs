using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class UnifiedDiffParserTests
{
    private static readonly DiffOptions Defaults = new();

    private static IReadOnlyList<FileDiff> Parse(string output, DiffOptions? options = null) =>
        UnifiedDiffParser.Parse(Encoding.UTF8.GetBytes(output), options ?? Defaults, 1252);

    private static DiffLine Context(int oldLine, int newLine, string text) => new(DiffLineKind.Context, oldLine, newLine, text);

    private static DiffLine Added(int newLine, string text) => new(DiffLineKind.Added, null, newLine, text);

    private static DiffLine Deleted(int oldLine, string text) => new(DiffLineKind.Deleted, oldLine, null, text);

    private static DiffLine NoNewline() => new(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file");

    [Fact]
    public void A_renamed_file_keeps_its_hunk_line_numbers_and_header()
    {
        var files = Parse(
            "diff --git a/big.txt b/moved-big.txt\n"
                + "similarity index 90%\n"
                + "rename from big.txt\n"
                + "rename to moved-big.txt\n"
                + "index e8823e1..5401050 100644\n"
                + "--- a/big.txt\n"
                + "+++ b/moved-big.txt\n"
                + "@@ -12,7 +12,7 @@ section\n"
                + " 12\n 13\n 14\n-15\n+fifteen\n 16\n 17\n 18\n"
        );

        var file = Assert.Single(files);
        Assert.Equal(("big.txt", "moved-big.txt"), (file.OldPath, file.NewPath));
        Assert.Equal(ChangeKind.Renamed, file.Kind);
        Assert.Equal(90, file.Similarity);
        Assert.Equal(("100644", "100644"), (file.OldMode, file.NewMode));
        Assert.False(file.IsBinary);
        Assert.False(file.IsTruncated);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal((12, 7, 12, 7), (hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        Assert.Equal("@@ -12,7 +12,7 @@ section", hunk.Header);
        Assert.Equal(
            new[]
            {
                Context(12, 12, "12"),
                Context(13, 13, "13"),
                Context(14, 14, "14"),
                Deleted(15, "15"),
                Added(15, "fifteen"),
                Context(16, 16, "16"),
                Context(17, 17, "17"),
                Context(18, 18, "18"),
            },
            hunk.Lines
        );
    }

    [Fact]
    public void Spaces_carriage_returns_and_missing_final_newlines_survive()
    {
        var files = Parse(
            "diff --git a/file with space.txt b/file with space.txt\n"
                + "index 83db48f..a16f0f7 100644\n"
                + "--- a/file with space.txt\t\n"
                + "+++ b/file with space.txt\t\n"
                + "@@ -1,3 +1,4 @@\n"
                + " line1\n-line2\n+line2 changed\n line3\n+line4\n"
                + "diff --git a/crlf.txt b/crlf.txt\n"
                + "index 0aa0f34..a092d71 100644\n"
                + "--- a/crlf.txt\n"
                + "+++ b/crlf.txt\n"
                + "@@ -1,2 +1,2 @@\n"
                + " x\r\n-y\r\n+Y\r\n"
                + "diff --git a/nonl.txt b/nonl.txt\n"
                + "index 20cbb4d..0ba6e66 100644\n"
                + "--- a/nonl.txt\n"
                + "+++ b/nonl.txt\n"
                + "@@ -1 +1 @@\n"
                + "-no newline\n\\ No newline at end of file\n+no newline changed\n\\ No newline at end of file\n"
        );

        Assert.Equal(3, files.Count);
        Assert.Equal(("file with space.txt", "file with space.txt"), (files[0].OldPath, files[0].NewPath));
        Assert.Equal(
            new[]
            {
                Context(1, 1, "line1"),
                Deleted(2, "line2"),
                Added(2, "line2 changed"),
                Context(3, 3, "line3"),
                Added(4, "line4"),
            },
            files[0].Hunks[0].Lines
        );
        Assert.Equal(new[] { Context(1, 1, "x\r"), Deleted(2, "y\r"), Added(2, "Y\r") }, files[1].Hunks[0].Lines);
        var noNewline = Assert.Single(files[2].Hunks);
        Assert.Equal((1, 1, 1, 1), (noNewline.OldStart, noNewline.OldCount, noNewline.NewStart, noNewline.NewCount));
        Assert.Equal(
            new[] { Deleted(1, "no newline"), NoNewline(), Added(1, "no newline changed"), NoNewline() },
            noNewline.Lines
        );
    }

    [Fact]
    public void Sections_without_hunks_take_their_names_from_the_headers()
    {
        var files = Parse(
            "diff --git a/mode.sh b/mode.sh\n"
                + "old mode 100644\n"
                + "new mode 100755\n"
                + "diff --git a/bin.dat b/bin.dat\n"
                + "index 88768ef..3e3315e 100644\n"
                + "Binary files a/bin.dat and b/bin.dat differ\n"
                + "diff --git a/empty.txt b/empty.txt\n"
                + "new file mode 100644\n"
                + "index 0000000..e69de29\n"
                + "diff --git \"a/old\\tname.txt\" \"b/new\\tname.txt\"\n"
                + "similarity index 100%\n"
                + "rename from \"old\\tname.txt\"\n"
                + "rename to \"new\\tname.txt\"\n"
                + "diff --git a/c1.txt b/c2.txt\n"
                + "similarity index 100%\n"
                + "copy from c1.txt\n"
                + "copy to c2.txt\n"
                + "diff --git a/newbin.dat b/newbin.dat\n"
                + "new file mode 100644\n"
                + "index 0000000..8f90c8a\n"
                + "Binary files /dev/null and b/newbin.dat differ\n"
        );

        Assert.Equal(6, files.Count);
        Assert.All(files, file => Assert.Empty(file.Hunks));
        Assert.Equal(
            new FileDiff("mode.sh", "mode.sh", ChangeKind.Modified, false, "100644", "100755", null, files[0].Hunks, false),
            files[0]
        );
        Assert.Equal(
            new FileDiff("bin.dat", "bin.dat", ChangeKind.Modified, true, "100644", "100644", null, files[1].Hunks, false),
            files[1]
        );
        Assert.Equal(
            new FileDiff(null, "empty.txt", ChangeKind.Added, false, null, "100644", null, files[2].Hunks, false),
            files[2]
        );
        Assert.Equal(
            new FileDiff("old\tname.txt", "new\tname.txt", ChangeKind.Renamed, false, null, null, 100, files[3].Hunks, false),
            files[3]
        );
        Assert.Equal(
            new FileDiff("c1.txt", "c2.txt", ChangeKind.Copied, false, null, null, 100, files[4].Hunks, false),
            files[4]
        );
        Assert.Equal(
            new FileDiff(null, "newbin.dat", ChangeKind.Added, true, null, "100644", null, files[5].Hunks, false),
            files[5]
        );
    }

    [Fact]
    public void Quoted_and_octal_escaped_names_are_unquoted()
    {
        var files = Parse(
            "diff --git \"a/quo\\\"te.txt\" \"b/quo\\\"te.txt\"\n"
                + "index bca70f3..d169a2f 100644\n"
                + "--- \"a/quo\\\"te.txt\"\n"
                + "+++ \"b/quo\\\"te.txt\"\n"
                + "@@ -1 +1 @@\n"
                + "-q\n+q2\n"
                + "diff --git \"a/t\\303\\240i.md\" \"b/t\\303\\240i.md\"\n"
                + "old mode 100644\n"
                + "new mode 100755\n"
        );

        Assert.Equal(("quo\"te.txt", "quo\"te.txt"), (files[0].OldPath, files[0].NewPath));
        Assert.Equal(("tài.md", "tài.md"), (files[1].OldPath, files[1].NewPath));
    }

    [Fact]
    public void Body_lines_that_look_like_headers_stay_in_their_hunk()
    {
        var files = Parse(
            "diff --git a/notes.md b/notes.md\n"
                + "index 1111111..2222222 100644\n"
                + "--- a/notes.md\n"
                + "+++ b/notes.md\n"
                + "@@ -1,3 +1 @@\n"
                + " keep\n--- a/fake\n-++ b/fake\n"
                + "diff --git a/next.txt b/next.txt\n"
                + "index 3333333..4444444 100644\n"
                + "--- a/next.txt\n"
                + "+++ b/next.txt\n"
                + "@@ -1 +1 @@\n"
                + "-old\n+new\n"
        );

        Assert.Equal(2, files.Count);
        Assert.Equal(new[] { Context(1, 1, "keep"), Deleted(2, "-- a/fake"), Deleted(3, "++ b/fake") }, files[0].Hunks[0].Lines);
        Assert.Equal("next.txt", files[1].NewPath);
    }

    [Fact]
    public void A_deletion_followed_by_an_addition_of_the_same_path_is_a_type_change()
    {
        var files = Parse(
            "diff --git a/f.txt b/f.txt\n"
                + "deleted file mode 100644\n"
                + "index ce01362..0000000\n"
                + "--- a/f.txt\n"
                + "+++ /dev/null\n"
                + "@@ -1 +0,0 @@\n"
                + "-hello\n"
                + "diff --git a/f.txt b/f.txt\n"
                + "new file mode 120000\n"
                + "index 0000000..1de5659\n"
                + "--- /dev/null\n"
                + "+++ b/f.txt\n"
                + "@@ -0,0 +1 @@\n"
                + "+target\n"
                + "\\ No newline at end of file\n"
        );

        var file = Assert.Single(files);
        Assert.Equal(ChangeKind.TypeChanged, file.Kind);
        Assert.Equal(("f.txt", "f.txt"), (file.OldPath, file.NewPath));
        Assert.Equal(("100644", "120000"), (file.OldMode, file.NewMode));
        Assert.Equal(2, file.Hunks.Count);
        Assert.Equal(new[] { Deleted(1, "hello") }, file.Hunks[0].Lines);
        Assert.Equal(new[] { Added(1, "target"), NoNewline() }, file.Hunks[1].Lines);
    }

    private static string TypeChange(int deleted, int added)
    {
        var text = new StringBuilder();
        text.Append("diff --git a/f.txt b/f.txt\ndeleted file mode 100644\nindex ce01362..0000000\n");
        text.Append(CultureInfo.InvariantCulture, $"--- a/f.txt\n+++ /dev/null\n@@ -1,{deleted} +0,0 @@\n");
        for (var i = 1; i <= deleted; i++)
            text.Append(CultureInfo.InvariantCulture, $"-old {i}\n");
        text.Append("diff --git a/f.txt b/f.txt\nnew file mode 120000\nindex 0000000..1de5659\n");
        text.Append(CultureInfo.InvariantCulture, $"--- /dev/null\n+++ b/f.txt\n@@ -0,0 +1,{added} @@\n");
        for (var i = 1; i <= added; i++)
            text.Append(CultureInfo.InvariantCulture, $"+new {i}\n");
        return text.ToString();
    }

    [Fact]
    public void A_type_change_is_truncated_as_a_whole()
    {
        var bothUnder = Assert.Single(Parse(TypeChange(6, 6), new DiffOptions { MaxLines = 10 }));
        var oneOver = Assert.Single(Parse(TypeChange(12, 2), new DiffOptions { MaxLines = 10 }));
        var fits = Assert.Single(Parse(TypeChange(5, 5), new DiffOptions { MaxLines = 10 }));

        Assert.Equal((ChangeKind.TypeChanged, true), (bothUnder.Kind, bothUnder.IsTruncated));
        Assert.Empty(bothUnder.Hunks);
        Assert.True(oneOver.IsTruncated);
        Assert.Empty(oneOver.Hunks);
        Assert.False(fits.IsTruncated);
        Assert.Equal(2, fits.Hunks.Count);
    }

    [Fact]
    public void A_type_change_whose_halves_fit_the_byte_limit_alone_but_not_together_is_truncated()
    {
        var text = TypeChange(5, 5);
        var secondStart = text.IndexOf("diff --git", 1, StringComparison.Ordinal);
        var firstBytes = Encoding.UTF8.GetByteCount(text[..secondStart]);
        var secondBytes = Encoding.UTF8.GetByteCount(text[secondStart..]);

        var tooSmall = Assert.Single(Parse(text, new DiffOptions { MaxBytes = Math.Max(firstBytes, secondBytes) }));
        var fits = Assert.Single(Parse(text, new DiffOptions { MaxBytes = firstBytes + secondBytes }));

        Assert.Equal((ChangeKind.TypeChanged, true), (tooSmall.Kind, tooSmall.IsTruncated));
        Assert.Empty(tooSmall.Hunks);
        Assert.False(fits.IsTruncated);
        Assert.Equal(2, fits.Hunks.Count);
    }

    [Fact]
    public void A_submodule_gitlink_is_an_ordinary_one_line_section()
    {
        var files = Parse(
            "diff --git a/mod b/mod\n"
                + "new file mode 160000\n"
                + "index 0000000..bfe8f76\n"
                + "--- /dev/null\n"
                + "+++ b/mod\n"
                + "@@ -0,0 +1 @@\n"
                + "+Subproject commit bfe8f7668c44b45cf74ef846d6a1b3bcac442edf\n"
        );

        var file = Assert.Single(files);
        Assert.Equal((null, "mod", ChangeKind.Added, "160000"), (file.OldPath, file.NewPath, file.Kind, file.NewMode));
        Assert.Equal(new[] { Added(1, "Subproject commit bfe8f7668c44b45cf74ef846d6a1b3bcac442edf") }, file.Hunks[0].Lines);
    }

    private static string AddedFile(string name, int lines)
    {
        var text = new StringBuilder();
        text.Append(
            CultureInfo.InvariantCulture,
            $"diff --git a/{name} b/{name}\nnew file mode 100644\nindex 0000000..1234567\n--- /dev/null\n+++ b/{name}\n"
        );
        text.Append(CultureInfo.InvariantCulture, $"@@ -0,0 +1,{lines} @@\n");
        for (var i = 1; i <= lines; i++)
            text.Append(CultureInfo.InvariantCulture, $"+line {i}\n");
        return text.ToString();
    }

    [Fact]
    public void A_file_over_the_line_limit_is_truncated_without_hunks()
    {
        var files = Parse(AddedFile("big.txt", 20) + AddedFile("small.txt", 3), new DiffOptions { MaxLines = 10 });

        Assert.True(files[0].IsTruncated);
        Assert.Empty(files[0].Hunks);
        Assert.Equal((ChangeKind.Added, "big.txt"), (files[0].Kind, files[0].NewPath));
        Assert.False(files[1].IsTruncated);
        Assert.Equal(3, files[1].Hunks[0].Lines.Count);
    }

    [Fact]
    public void A_file_over_the_byte_limit_is_truncated_and_a_file_at_the_limit_is_not()
    {
        var exact = AddedFile("exact.txt", 3);
        var limit = Encoding.UTF8.GetByteCount(exact);

        var over = Parse(AddedFile("big.txt", 20), new DiffOptions { MaxBytes = limit });
        var at = Parse(exact, new DiffOptions { MaxBytes = limit });

        Assert.True(Assert.Single(over).IsTruncated);
        Assert.False(Assert.Single(at).IsTruncated);
        Assert.Equal(3, at[0].Hunks[0].Lines.Count);
    }

    private static string Describe(FileDiff file) =>
        $"{file.Kind} {file.OldPath}>{file.NewPath} {file.OldMode}>{file.NewMode} {file.Similarity} binary={file.IsBinary} "
        + $"truncated={file.IsTruncated}: "
        + string.Join(" | ", file.Hunks.Select(hunk => hunk.Header + " " + string.Join(",", hunk.Lines)));

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(64)]
    public void Output_read_in_pieces_parses_like_the_whole(int pieceSize)
    {
        var output = Encoding.UTF8.GetBytes(
            TypeChange(3, 2)
                + AddedFile("big.txt", 20)
                + AddedFile("small.txt", 3)
                + "diff --git a/n.txt b/n.txt\nindex 1111111..2222222 100644\n--- a/n.txt\n+++ b/n.txt\n@@ -1 +1 @@\n"
                + "-a\n\\ No newline at end of file\n+b\n\\ No newline at end of file"
        );
        var options = new DiffOptions { MaxLines = 10 };
        var reader = new UnifiedDiffReader(options, stopAtLimit: false, 1252);

        for (var start = 0; start < output.Length; start += pieceSize)
            Assert.True(reader.Write(output.AsSpan(start, Math.Min(pieceSize, output.Length - start))));
        var pieces = reader.Complete();

        Assert.Equal(UnifiedDiffParser.Parse(output, options, 1252).Select(Describe), pieces.Select(Describe));
        Assert.Equal(4, pieces.Count);
        Assert.Equal((ChangeKind.TypeChanged, false), (pieces[0].Kind, pieces[0].IsTruncated));
        Assert.True(pieces[1].IsTruncated);
        Assert.Equal(new[] { Deleted(1, "a"), NoNewline(), Added(1, "b"), NoNewline() }, pieces[3].Hunks[0].Lines);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(64)]
    public void Multi_byte_text_and_crlf_lines_survive_being_read_in_pieces(int pieceSize)
    {
        var output = Encoding.UTF8.GetBytes(
            "diff --git a/tài.txt b/tài.txt\nindex 1111111..2222222 100644\n--- a/tài.txt\n+++ b/tài.txt\n"
                + "@@ -1,2 +1,2 @@ chào\n tiếng Việt\r\n-cũ ✓\r\n+mới ✓\r\n"
        );
        var options = new DiffOptions();
        var reader = new UnifiedDiffReader(options, stopAtLimit: false, 1252);

        for (var start = 0; start < output.Length; start += pieceSize)
            Assert.True(reader.Write(output.AsSpan(start, Math.Min(pieceSize, output.Length - start))));
        var pieces = reader.Complete();

        Assert.Equal(UnifiedDiffParser.Parse(output, options, 1252).Select(Describe), pieces.Select(Describe));
        var file = Assert.Single(pieces);
        Assert.Equal("tài.txt", file.NewPath);
        var hunk = Assert.Single(file.Hunks);
        Assert.Equal("@@ -1,2 +1,2 @@ chào", hunk.Header);
        Assert.Equal(new[] { Context(1, 1, "tiếng Việt\r"), Deleted(2, "cũ ✓\r"), Added(2, "mới ✓\r") }, hunk.Lines);
    }

    [Fact]
    public void A_single_file_read_stops_once_its_output_passes_the_byte_limit()
    {
        var output = Encoding.UTF8.GetBytes(AddedFile("big.txt", 200));
        var reader = new UnifiedDiffReader(new DiffOptions { MaxBytes = 300 }, stopAtLimit: true, 1252);

        var accepted = 0;
        while (reader.Write(output.AsSpan(accepted * 100, 100)))
            accepted++;
        var file = Assert.Single(reader.Complete());

        Assert.Equal(3, accepted);
        Assert.True(reader.IsStopped);
        Assert.False(reader.Write("+more\n"u8));
        Assert.Equal((ChangeKind.Added, "big.txt", true), (file.Kind, file.NewPath, file.IsTruncated));
        Assert.Empty(file.Hunks);
    }

    [Fact]
    public void A_single_file_read_counts_both_halves_of_a_type_change_and_stops_at_the_line_limit()
    {
        var fits = new UnifiedDiffReader(new DiffOptions { MaxLines = 10 }, stopAtLimit: true, 1252);
        var over = new UnifiedDiffReader(new DiffOptions { MaxLines = 10 }, stopAtLimit: true, 1252);

        Assert.True(fits.Write(Encoding.UTF8.GetBytes(TypeChange(5, 5))));
        Assert.False(over.Write(Encoding.UTF8.GetBytes(TypeChange(6, 6))));

        Assert.Equal((ChangeKind.TypeChanged, false, 2), Summary(Assert.Single(fits.Complete())));
        Assert.Equal((ChangeKind.TypeChanged, true, 0), Summary(Assert.Single(over.Complete())));

        static (ChangeKind, bool, int) Summary(FileDiff file) => (file.Kind, file.IsTruncated, file.Hunks.Count);
    }

    [Fact]
    public void A_long_line_past_the_limits_is_not_kept()
    {
        var reader = new UnifiedDiffReader(new DiffOptions { MaxBytes = 1000 }, stopAtLimit: false, 1252);
        Assert.True(
            reader.Write(
                "diff --git a/one.txt b/one.txt\nnew file mode 100644\nindex 0000000..1234567\n--- /dev/null\n+++ b/one.txt\n@@ -0,0 +1 @@\n+"u8
            )
        );
        var piece = new byte[4096];
        piece.AsSpan().Fill((byte)'x');

        for (var i = 0; i < 256; i++)
            Assert.True(reader.Write(piece));
        var kept = reader.KeptBytesForTest;
        Assert.True(reader.Write(Encoding.UTF8.GetBytes("\n" + AddedFile("small.txt", 3))));
        var files = reader.Complete();

        Assert.True(kept < 1000, $"kept {kept} bytes of a 1 MiB line");
        Assert.Equal((true, false), (files[0].IsTruncated, files[1].IsTruncated));
        Assert.Equal(3, files[1].Hunks[0].Lines.Count);
    }

    [Fact]
    public void Content_that_is_not_utf8_is_decoded_with_the_fallback_code_page_per_file()
    {
        var output = new List<byte>();
        output.AddRange(
            Encoding.UTF8.GetBytes(
                "diff --git a/latin.txt b/latin.txt\nindex 1111111..2222222 100644\n--- a/latin.txt\n+++ b/latin.txt\n@@ -1 +1 @@\n-cafe\n+caf"
            )
        );
        output.Add(0xE9);
        output.AddRange(
            Encoding.UTF8.GetBytes(
                "\ndiff --git a/vi.txt b/vi.txt\nindex 3333333..4444444 100644\n--- a/vi.txt\n+++ b/vi.txt\n@@ -1 +1 @@\n-cu\n+tiếng Việt\n"
            )
        );

        var files = UnifiedDiffParser.Parse(output.ToArray(), Defaults, 1252);

        Assert.Equal(new[] { Deleted(1, "cafe"), Added(1, "café") }, files[0].Hunks[0].Lines);
        Assert.Equal(new[] { Deleted(1, "cu"), Added(1, "tiếng Việt") }, files[1].Hunks[0].Lines);
    }

    [Fact]
    public void A_blank_context_line_without_its_space_is_still_context()
    {
        var files = Parse(
            "diff --git a/a.txt b/a.txt\nindex 1111111..2222222 100644\n--- a/a.txt\n+++ b/a.txt\n@@ -1,3 +1,3 @@\n a\n\n-b\n+B\n"
        );

        Assert.Equal(new[] { Context(1, 1, "a"), Context(2, 2, ""), Deleted(3, "b"), Added(3, "B") }, files[0].Hunks[0].Lines);
    }

    [Fact]
    public void Output_without_sections_yields_nothing_and_leading_text_is_ignored()
    {
        Assert.Empty(Parse(""));
        Assert.Empty(Parse("0123456789abcdef0123456789abcdef01234567\n"));
        Assert.Single(Parse("commit header\ndiff --git a/x b/x\nold mode 100644\nnew mode 100755\n"));
    }
}
