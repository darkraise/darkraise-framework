using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class UnifiedDiffReaderPageTests
{
    private const int MiB = 1024 * 1024;

    private static byte[] Added(string path, int lines, int lineBytes = 20) =>
        Section(
            path,
            "new file mode 100644\nindex 0000000..1111111\n--- /dev/null",
            $"+++ b/{path}",
            $"-0,0 +1,{lines}",
            '+',
            lines,
            lineBytes
        );

    private static byte[] Deleted(string path, int lines, int lineBytes = 20) =>
        Section(
            path,
            $"deleted file mode 100644\nindex 1111111..0000000\n--- a/{path}",
            "+++ /dev/null",
            $"-1,{lines} +0,0",
            '-',
            lines,
            lineBytes
        );

    private static byte[] Section(string path, string minus, string plus, string range, char marker, int lines, int lineBytes)
    {
        var text = new StringBuilder($"diff --git a/{path} b/{path}\n{minus}\n{plus}\n@@ {range} @@\n");
        for (var i = 0; i < lines; i++)
            text.Append(marker).Append('x', lineBytes - 2).Append('\n');
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    // A modified file whose section is exactly this many bytes, header included.
    private static byte[] ModifiedOfSize(string path, int bytes)
    {
        const int LineBytes = 64;
        var lines = (bytes / LineBytes) - 8;
        var header =
            $"diff --git a/{path} b/{path}\nindex 1111111..2222222 100644\n--- a/{path}\n+++ b/{path}\n@@ -0,0 +1,{lines} @@\n";
        var text = new StringBuilder(header);
        for (var i = 1; i < lines; i++)
            text.Append('+').Append('x', LineBytes - 2).Append('\n');
        text.Append('+').Append('x', bytes - text.Length - 1).Append('\n');
        Assert.Equal(bytes, text.Length);
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    // Feeds the sections as one stream in chunks of one size, and returns the chunk Write refused (start, end), or null.
    private static (long Start, long End)? Feed(UnifiedDiffReader reader, IEnumerable<byte[]> sections, int chunkSize)
    {
        var chunk = new byte[chunkSize];
        var filled = 0;
        long start = 0;
        foreach (var section in sections)
        {
            var rest = section.AsSpan();
            while (!rest.IsEmpty)
            {
                var copied = Math.Min(rest.Length, chunkSize - filled);
                rest[..copied].CopyTo(chunk.AsSpan(filled));
                rest = rest[copied..];
                filled += copied;
                if (filled < chunkSize)
                    continue;
                if (!reader.Write(chunk))
                    return (start, start + chunkSize);
                start += chunkSize;
                filled = 0;
            }
        }
        return reader.Write(chunk.AsSpan(0, filled)) ? null : (start, start + filled);
    }

    private static (UnifiedDiffReader Reader, DiffPageTally Tally) Page(DiffPageBudget budget, DiffOptions? options = null)
    {
        var tally = new DiffPageTally(budget);
        return (new UnifiedDiffReader(options ?? new DiffOptions(), tally, 1252), tally);
    }

    private static IEnumerable<string?> Names(IReadOnlyList<FileDiff> files) =>
        files.Select(file => file.NewPath ?? file.OldPath);

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(81_920)]
    public void A_page_stops_before_the_file_that_passes_the_budget(int chunkSize)
    {
        var (reader, tally) = Page(new DiffPageBudget(20_000, 4 * MiB));
        var sections = Enumerable.Range(1, 150).Select(i => Added($"file-{i:D3}.txt", 200)).ToList();

        var refused = Feed(reader, sections, chunkSize);

        var start = sections.Take(100).Sum(section => (long)section.Length);
        Assert.NotNull(refused);
        Assert.True(refused.Value.Start < start + sections[100].Length && refused.Value.End > start, $"stopped at {refused}");
        var files = reader.Complete();
        Assert.Equal(Enumerable.Range(1, 100).Select(i => (string?)$"file-{i:D3}.txt"), Names(files));
        Assert.All(files, file => Assert.Equal(200, Assert.Single(file.Hunks).Lines.Count));
        Assert.True(reader.PageStopped);
        Assert.Equal((20_000L, 100), (tally.KeptLines, tally.FilesKept));
        Assert.Equal(start, tally.KeptBytes);
        Assert.Equal(refused.Value.End, tally.ScannedBytes);
    }

    [Theory]
    [InlineData(3_000, false, 1)]
    [InlineData(3_000, false, 7)]
    [InlineData(3_000, false, 81_920)]
    [InlineData(6_000, true, 1)]
    [InlineData(6_000, true, 7)]
    [InlineData(6_000, true, 81_920)]
    public void The_first_file_is_kept_whatever_its_size(int lines, bool truncated, int chunkSize)
    {
        var (reader, _) = Page(new DiffPageBudget(10, 1024));

        Feed(reader, [Added("first.txt", lines), Added("second.txt", 20)], chunkSize);

        var file = Assert.Single(reader.Complete());
        Assert.Equal(("first.txt", truncated), (file.NewPath, file.IsTruncated));
        Assert.Equal(truncated ? 0 : lines, file.Hunks.Sum(hunk => hunk.Lines.Count));
        Assert.True(reader.PageStopped);
    }

    [Theory]
    [InlineData("in the add half", 25, 1)]
    [InlineData("in the add half", 25, 7)]
    [InlineData("in the add half", 25, 81_920)]
    [InlineData("between the halves", 20, 1)]
    [InlineData("between the halves", 20, 7)]
    [InlineData("between the halves", 20, 81_920)]
    [InlineData("in the delete half", 15, 1)]
    [InlineData("in the delete half", 15, 7)]
    [InlineData("in the delete half", 15, 81_920)]
    public void A_type_change_is_never_split(string budgetEnds, int maxLines, int chunkSize)
    {
        byte[][] typeChange = [Deleted("link", 10), Added("link", 10)];
        var budget = new DiffPageBudget(maxLines, MiB);

        var (second, _) = Page(budget);
        Feed(second, [Added("a.txt", 10), .. typeChange, Added("z.txt", 1)], chunkSize);
        var (first, _) = Page(budget);
        Feed(first, [.. typeChange, Added("z.txt", 10)], chunkSize);

        Assert.True(second.PageStopped, budgetEnds);
        Assert.Equal(["a.txt"], Names(second.Complete()));
        var file = Assert.Single(first.Complete());
        Assert.Equal((ChangeKind.TypeChanged, false, 2), (file.Kind, file.IsTruncated, file.Hunks.Count));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(81_920)]
    public void The_scan_budget_stops_after_eight_times_the_bytes(int chunkSize)
    {
        const int SectionBytes = (2 * MiB) + (32 * 1024);
        const long LastScanned = 33_554_432;
        var (reader, tally) = Page(new DiffPageBudget(20_000, 4 * MiB));

        var refused = Feed(
            reader,
            Enumerable.Range(1, 300).Select(i => ModifiedOfSize($"file-{i:D3}.txt", SectionBytes)),
            chunkSize
        );

        Assert.NotNull(refused);
        Assert.True(refused.Value.Start <= LastScanned && refused.Value.End > LastScanned, $"stopped at {refused}");
        var files = reader.Complete();
        Assert.Equal(Enumerable.Range(1, 16).Select(i => (string?)$"file-{i:D3}.txt"), Names(files));
        Assert.All(files, file => Assert.True(file.IsTruncated));
        Assert.True(reader.PageStopped);
        Assert.Equal(0, tally.KeptLines);
    }

    [Theory]
    [InlineData("an unrelated file", 1)]
    [InlineData("an unrelated file", 7)]
    [InlineData("an unrelated file", 81_920)]
    [InlineData("nothing", 1)]
    [InlineData("nothing", 7)]
    [InlineData("nothing", 81_920)]
    [InlineData("its add half", 1)]
    [InlineData("its add half", 7)]
    [InlineData("its add half", 81_920)]
    [InlineData("its add half and a file", 1)]
    [InlineData("its add half and a file", 7)]
    [InlineData("its add half and a file", 81_920)]
    public void The_scan_budget_never_returns_an_empty_page(string followedBy, int chunkSize)
    {
        var (reader, tally) = Page(new DiffPageBudget(100, 1024), new DiffOptions { MaxBytes = 4096 });
        byte[][] next = followedBy switch
        {
            "nothing" => [],
            "an unrelated file" => [Added("other.txt", 3)],
            "its add half" => [Added("big.txt", 3)],
            _ => [Added("big.txt", 3), Added("other.txt", 3)],
        };

        Feed(reader, [Deleted("big.txt", 200, lineBytes: 100), .. next], chunkSize);

        var file = Assert.Single(reader.Complete());
        var typeChange = followedBy.StartsWith("its add half", StringComparison.Ordinal);
        Assert.Equal((typeChange ? ChangeKind.TypeChanged : ChangeKind.Deleted, true), (file.Kind, file.IsTruncated));
        Assert.Equal("big.txt", file.OldPath);
        Assert.Equal(followedBy is "an unrelated file" or "its add half and a file", reader.PageStopped);
        Assert.Equal((0L, 1), (tally.KeptLines, tally.FilesKept));
    }

    // C10: at the scan stop an unfinished deletion, and an unfinished add half with its deletion, are dropped even when
    // truncated, because the next page must start with the whole file.
    [Theory]
    [InlineData("deletion", 1)]
    [InlineData("deletion", 81_920)]
    [InlineData("add half", 1)]
    [InlineData("add half", 81_920)]
    public void The_scan_stop_drops_an_unfinished_half_of_a_type_change(string half, int chunkSize)
    {
        var (reader, _) = Page(new DiffPageBudget(100, 1024), new DiffOptions { MaxBytes = 4096 });
        byte[][] big =
            half == "deletion"
                ? [Deleted("big.txt", 200, lineBytes: 100)]
                : [Deleted("big.txt", 1), Added("big.txt", 200, lineBytes: 100)];
        // Truncated, so it uses the scan budget and none of the page's lines or bytes.
        var first = Added("first.txt", 50, lineBytes: 100);

        Feed(reader, [first, .. big], chunkSize);

        Assert.True(reader.PageStopped);
        Assert.Equal(["first.txt"], Names(reader.Complete()));
    }
}
