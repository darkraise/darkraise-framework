using System.Globalization;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfFileTests
{
    [Theory]
    [InlineData("-.5", "-0.5")]
    [InlineData("+17", "17")]
    [InlineData("4.", "4")]
    [InlineData("--5", "-5")]
    [InlineData("1.2.3", "1.2")]
    [InlineData("(a\\(b\\)\\101\\7(c)\\\nd\\r)", "<612862294107286329640d>")]
    [InlineData("(a\r\nb\rc)", "<610a620a63>")]
    [InlineData("<48 65 6C6c 7>", "<48656c6c70>")]
    [InlineData("/A#20B#G", "/4120422347")]
    [InlineData("[1 0 R 2 3 1 0 R(x)/N null true]", "[1 0 R 2 3 1 0 R <78> /4e null true]")]
    [InlineData("<</A 1/B<</C[]>>/A 2>>", "<</41 2 /42 <</43 []>>>>")]
    [InlineData("[1 % a remark ]\n 2]", "[1 2]")]
    [InlineData("[1 2", "[1 2]")]
    [InlineData("<</A 1 junk /B 2", "<</41 1 /42 2>>")]
    public void A_value_is_read_as_it_is_written(string written, string expected)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create(written));

        Assert.Equal(expected, PdfDump.Write(document.File.Load(4)));
    }

    [Fact]
    public void A_page_takes_from_the_nodes_around_it_what_it_lacks()
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            "<</Kids[3 0 R 4 0 R 2 0 R]/MediaBox[200 100 0 0]/Rotate 90/Resources<</A 1>>>>",
            "<</Type/Page>>",
            "<</Kids[5 0 R]/CropBox[-10 10 50 400]/Rotate -90>>",
            "<</Type/Page/MediaBox[0 0 80 90]/Resources<</B 2>>>>"
        );

        using PdfDocument document = PdfDocument.Open(file);

        Assert.Equal(2, document.Pages.Count);
        PdfPage first = document.Pages[0],
            second = document.Pages[1];
        Assert.Equal(new PdfRectangle(0, 0, 200, 100), first.MediaBox);
        Assert.Equal(first.MediaBox, first.CropBox);
        Assert.Equal((0, 90, 1), (first.Index, first.Rotation, first.Resources.GetInt32("A")));
        Assert.Equal(new PdfRectangle(0, 10, 50, 90), second.CropBox);
        Assert.Equal((1, 270, 2), (second.Index, second.Rotation, second.Resources.GetInt32("B")));
        Assert.False(document.IsRepaired);
        Assert.False(document.IsEncrypted);
        Assert.Equal(PdfPermissions.All, document.Permissions);
        Assert.Equal("1.7", document.Version);
    }

    [Fact]
    public void A_later_section_replaces_and_deletes_objects()
    {
        string first = Encoding.Latin1.GetString(PdfFiles.Create("(old)", "(gone)"));
        int start = first.LastIndexOf("xref\n0", StringComparison.Ordinal),
            changed = first.Length + "4 0 obj(new)endobj\n".Length;
        string file =
            first
            + $"4 0 obj(new)endobj\nxref\n4 2\n{first.Length:0000000000} 00000 n \n0000000000 00001 f \n"
            + $"trailer<</Root 1 0 R/Prev {start}>>\nstartxref\n{changed}\n%%EOF";

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(file));

        Assert.Equal("<6e6577>", PdfDump.Write(document.File.Load(4)));
        Assert.Same(PdfNull.Instance, document.File.Load(5));
        Assert.Same(PdfNull.Instance, document.File.Load(99));
        Assert.Single(document.Pages);
        Assert.False(document.IsRepaired);
    }

    [Theory]
    [InlineData("xref", "xxxx")]
    [InlineData("startxref", "startxxxx")]
    [InlineData("0000000", "0000009")]
    public void A_file_with_damaged_references_is_searched(string part, string damage)
    {
        string file = Encoding.Latin1.GetString(PdfFiles.Create("(kept)")).Replace(part, damage, StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(file));

        Assert.True(document.IsRepaired);
        Assert.Single(document.Pages);
        Assert.Equal("<6b657074>", PdfDump.Write(document.File.Load(4)));
    }

    [Fact]
    public void A_root_that_is_no_catalog_gives_way_to_the_one_found()
    {
        string file = Encoding.Latin1.GetString(PdfFiles.Create("<</Title(none)>>"));

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(file.Replace("/Root 1 0 R", "/Root 4 0 R")));

        Assert.Single(document.Pages);
    }

    [Fact]
    public void An_object_that_is_not_where_the_table_says_is_searched_for()
    {
        string file = Encoding.Latin1.GetString(PdfFiles.Create("(first)", "(second)"));
        string offset = file.IndexOf("4 0 obj", StringComparison.Ordinal).ToString("0000000000", CultureInfo.InvariantCulture);

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(file.Replace(offset, "0000000009")));

        Assert.False(document.IsRepaired);
        Assert.Equal("<6669727374>", PdfDump.Write(document.File.Load(4)));
        Assert.True(document.IsRepaired);
        Assert.Equal("<7365636f6e64>", PdfDump.Write(document.File.Load(5)));
    }

    [Fact]
    public void A_search_for_an_object_can_be_stopped()
    {
        const string Font = "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>";
        string text = Encoding.Latin1.GetString(PdfFiles.Show("BT /F 10 Tf 50 500 Td (a) Tj ET", "/Font<</F 5 0 R>>", Font, "9"));
        // The search goes through all of the last object before it is done.
        text = Move(Move(text, 3), 5).Replace("6 0 obj\n9", "6 0 obj\n9" + new string(' ', 4 << 20), StringComparison.Ordinal);
        int tail = text.LastIndexOf("xref\n0 7", StringComparison.Ordinal);
        text = text[..text.LastIndexOf("startxref", StringComparison.Ordinal)] + $"startxref\n{tail}\n%%EOF\n";
        using var stop = new CancellationTokenSource();
        using var source = new SlowSource(Encoding.Latin1.GetBytes(text));
        using PdfDocument document = PdfDocument.Open(source, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(document.IsRepaired);

        // The first of them looks for the page, and the second for its font.
        source.Stop = stop;
        Assert.ThrowsAny<OperationCanceledException>(() => document.GetForm(stop.Token));
        Assert.InRange(source.Windows, 1, 4);
        Assert.False(document.IsRepaired);

        source.Stop = null;
        Assert.Equal("a", Assert.Single(document.Pages).GetText(TestContext.Current.CancellationToken).Text);
        Assert.True(document.IsRepaired);
    }

    [Fact]
    public void A_search_for_a_signature_can_be_stopped()
    {
        string text = Encoding.Latin1.GetString(
            PdfFiles.Write(
                "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R]>>>>",
                PdfFiles.Pages,
                PdfFiles.Page,
                "<</FT/Sig/T(s)/V 5 0 R>>",
                "<</Type/Sig/Contents<00>/ByteRange[0 1 2 3]>>",
                "9"
            )
        );
        text = Move(text, 5).Replace("6 0 obj\n9", "6 0 obj\n9" + new string(' ', 4 << 20), StringComparison.Ordinal);
        int tail = text.LastIndexOf("xref\n0 7", StringComparison.Ordinal);
        text = text[..text.LastIndexOf("startxref", StringComparison.Ordinal)] + $"startxref\n{tail}\n%%EOF\n";
        using var stop = new CancellationTokenSource();
        using var source = new SlowSource(Encoding.Latin1.GetBytes(text));
        using PdfDocument document = PdfDocument.Open(source, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(document.GetForm(TestContext.Current.CancellationToken));
        Assert.False(document.IsRepaired);

        source.Stop = stop;
        Assert.ThrowsAny<OperationCanceledException>(() => document.GetSignatures(stop.Token));
        Assert.InRange(source.Windows, 1, 4);

        source.Stop = null;
        Assert.Single(document.GetSignatures(TestContext.Current.CancellationToken));
    }

    private static string Move(string file, int number)
    {
        string offset = file.IndexOf($"\n{number} 0 obj", StringComparison.Ordinal)
            .ToString("0000000000", CultureInfo.InvariantCulture);
        string right = (int.Parse(offset, CultureInfo.InvariantCulture) + 1).ToString("0000000000", CultureInfo.InvariantCulture);
        return file.Replace(right, "0000000009", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("%PDF-1.7 and nothing more")]
    [InlineData("no PDF")]
    public void A_source_that_is_no_document_is_disposed(string file)
    {
        using var source = new SlowSource(Encoding.Latin1.GetBytes(file));

        Assert.Throws<MalformedFileException>(() => PdfDocument.Open(source));

        Assert.True(source.IsDisposed);
    }

    [Fact]
    public void A_source_is_disposed_with_its_document()
    {
        using var source = new SlowSource(PdfFiles.Create());

        PdfDocument document = PdfDocument.Open(source);
        Assert.False(source.IsDisposed);

        document.Dispose();
        Assert.True(source.IsDisposed);
    }

    // It counts large reads, and stops something at the first of them.
    private sealed class SlowSource(byte[] bytes) : IByteSource
    {
        internal CancellationTokenSource? Stop { get; set; }

        internal int Windows { get; private set; }

        internal bool IsDisposed { get; private set; }

        public long Length => bytes.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (Stop is not null && destination.Length > 1 << 15)
            {
                Windows++;
                Stop.Cancel();
            }

            int count = (int)Math.Clamp(bytes.Length - offset, 0, destination.Length);
            bytes.AsSpan((int)Math.Min(offset, bytes.Length), count).CopyTo(destination);
            return count;
        }

        public void Dispose() => IsDisposed = true;
    }

    [Fact]
    public void Bytes_before_the_header_move_every_offset()
    {
        using PdfDocument document = PdfDocument.Open((byte[])[.. "junk\r\n"u8, .. PdfFiles.Create("(x)")]);

        Assert.Equal("<78>", PdfDump.Write(document.File.Load(4)));
        Assert.False(document.IsRepaired);
    }

    [Theory]
    [InlineData("<</Length 3>>stream\nabc\nendstream", "abc")]
    [InlineData("<</Length 5 0 R>>stream\r\nabc\r\nendstream", "abc")]
    [InlineData("<</Length 99999>>stream\nabc\r\nendstream", "abc")]
    [InlineData("<</Length 1>>stream\nabendc\nendstream", "abendc")]
    [InlineData("<<>>stream\nabc", "abc")]
    [InlineData("<</Length 0>>stream\nendstream", "")]
    [InlineData("<</Length 99999>>stream\n(endstream) /endobj\nendstream", "(endstream) /endobj")]
    [InlineData("<</Length 4 0 R>>stream\nabc\nendstream", "abc")]
    public void A_stream_ends_where_its_length_or_the_word_says(string written, string expected)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create(written, "3"));

        var stream = Assert.IsType<PdfStream>(document.File.Load(4));

        Assert.Equal(expected, Encoding.Latin1.GetString(stream.ReadRaw(document.File.Structure)));
    }

    [Theory]
    [InlineData("/N 11 0 R/First 5", "/N 1/First 5", false, true)] // Its own count is in it.
    [InlineData("/N 1/First 5/Filter 11 0 R", "/N 1/First 5", true, true)] // As if it had no filter.
    [InlineData("/N 12 0 R/First 5", "/N 11 0 R/First 5", false, false)] // Each has the other's count.
    public void An_object_stream_that_needs_itself_ends(string first, string second, bool hasFirst, bool hasSecond)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Pack(first, second));

        Assert.Single(document.Pages);
        Assert.Equal(hasFirst, document.File.Load(11) is PdfNumber { Value: 1 });
        Assert.Equal(hasSecond, document.File.Load(12) is PdfNumber { Value: 1 });
    }

    [Theory]
    [InlineData("2147483647 2147483647 2147483647")]
    [InlineData("0 0 0")]
    [InlineData("-1 2 1")]
    public void Widths_of_no_use_are_as_if_there_were_no_references(string widths)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Pack("/N 1/First 5", "/N 1/First 5", widths));
        Assert.True(document.IsRepaired);
        Assert.Single(document.Pages);
    }

    [Fact]
    public void References_in_a_circle_are_nothing()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create("5 0 R", "4 0 R", "[6 0 R]"));

        Assert.Same(PdfNull.Instance, document.File.Load(4));
        var array = Assert.IsType<PdfArray>(document.File.Load(6));
        Assert.Same(array, array[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no such file")]
    [InlineData("%PDF-1.4")]
    [InlineData("%PDF-1.4\ntrailer<</Root 1 0 R>>")]
    public void What_has_no_pages_is_refused(string file) =>
        Assert.Throws<MalformedFileException>(() => PdfDocument.Open(Encoding.Latin1.GetBytes(file)));

    [Fact]
    public void Costs_are_limited()
    {
        byte[] deep = PdfFiles.Create(new string('[', 100_000)),
            many = PdfFiles.Write(PdfFiles.Catalog, "<</Kids[3 0 R 3 0 R 3 0 R]>>", "<</Type/Page>>");
        var options = new PdfOpenOptions { Limits = new PdfLimits { MaxPages = 2 } };

        using PdfDocument first = PdfDocument.Open(deep);
        Assert.Same(PdfNull.Instance, first.File.Load(4));
        using PdfDocument second = PdfDocument.Open(many, options);
        Assert.Throws<ImageLimitExceededException>(() => second.Pages);
        Assert.Throws<ImageLimitExceededException>(() =>
        {
            // Each node holds the next one twice, so there are 2^60 ways through them.
            string[] nodes = [.. Enumerable.Range(3, 60).Select(i => $"<</Kids[{i} 0 R {i} 0 R]>>")];
            using PdfDocument document = PdfDocument.Open(
                PdfFiles.Write([PdfFiles.Catalog, .. nodes, "<</Kids[]>>"]),
                new PdfOpenOptions { Limits = new PdfLimits { MaxStructureBytes = 1 << 20 } }
            );
            _ = document.Pages;
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfLimits { MaxPages = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new PdfLimits { MaxStreamBytes = long.MaxValue });
    }

    [Fact]
    public async Task Many_threads_read_one_document()
    {
        string[] objects = [.. Enumerable.Range(0, 500).Select(i => $"[{i} {4 + ((i + 1) % 500)} 0 R]")];
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create(objects));

        int[] sums = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(_ =>
                    Task.Run(
                        () =>
                            Enumerable
                                .Range(4, 500)
                                .Sum(n => ((PdfNumber)((PdfArray)((PdfArray)document.File.Load(n))[1])[0]).ToInt32()),
                        TestContext.Current.CancellationToken
                    )
                )
        );

        Assert.All(sums, sum => Assert.Equal(500 * 499 / 2, sum));
    }

    [Fact]
    public void A_file_on_disk_is_closed_with_its_document()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, PdfFiles.Create());
        try
        {
            using (PdfDocument document = PdfDocument.Open(path))
                Assert.Single(document.Pages);
            File.WriteAllText(path, "no PDF file");
            Assert.Throws<MalformedFileException>(() => PdfDocument.Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
