using System.IO.Compression;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Presentation;
using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Documents.Office.Word;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Tests.IO;
using static Darkraise.Tests.Documents.Office.OfficeArchive;

namespace Darkraise.Tests.Documents.Office;

public sealed class OfficeFileTests
{
    private static readonly OfficeProperties s_properties = new()
    {
        Title = "A & B",
        Creator = "Me",
        Created = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
        Application = "Tests",
        Custom = new Dictionary<string, object>
        {
            ["text"] = "t",
            ["whole"] = 7L,
            ["real"] = 1.5,
            ["flag"] = true,
            ["time"] = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        },
    };

    private static byte[] Replace(byte[] file, OfficeProperties properties) =>
        OfficeArchive.Save(stream => OfficeFile.WriteProperties(Source(file), stream, properties));

    private static void AssertSame(OfficeProperties expected, OfficeProperties actual)
    {
        var none = new Dictionary<string, object>();
        Assert.Equal(expected with { Custom = none }, actual with { Custom = none });
        Assert.Equal(
            expected.Custom.OrderBy(one => one.Key, StringComparer.Ordinal),
            actual.Custom.OrderBy(one => one.Key, StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Properties_are_written_and_the_rest_stays()
    {
        byte[] file = MakeWord("<w:p/>", ("word/other.bin", "stays"));

        byte[] first = Replace(file, s_properties);
        OfficeProperties read = OfficeFile.ReadProperties(Source(first));
        AssertSame(s_properties, read);
        OfficeProperties changed = read with
        {
            Title = null,
            Custom = new Dictionary<string, object> { ["whole"] = 8L },
        };
        byte[] second = Replace(first, changed);

        AssertSame(changed, OfficeFile.ReadProperties(Source(second)));
        using var archive = new ZipArchive(new MemoryStream(second));
        using var other = new StreamReader(archive.GetEntry("word/other.bin")!.Open());
        Assert.Equal("stays", other.ReadToEnd());
        Assert.Equal(archive.Entries.Count, archive.Entries.Select(entry => entry.FullName).Distinct().Count());
        using WordDocument document = WordDocument.Open(Source(second));
        Assert.Single(document.Blocks);
    }

    [Fact]
    public void Properties_that_the_file_does_not_name_are_found_and_replaced()
    {
        const string Core = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
        byte[] file = MakeWord(
            "<w:p/>",
            (
                "docProps/core.xml",
                $"<cp:coreProperties xmlns:cp=\"{Core}\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>Old</dc:title></cp:coreProperties>"
            )
        );

        Assert.Equal("Old", OfficeFile.ReadProperties(Source(file)).Title);
        Assert.Equal("New", OfficeFile.ReadProperties(Source(Replace(file, new OfficeProperties { Title = "New" }))).Title);
    }

    [Fact]
    public void A_file_in_the_strict_spelling_stays_strict()
    {
        const string Strict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
        (string path, string relations) = Relate("", ("officeDocument", "word/document.xml"));
        byte[] file = Make(
            Types("word/document.xml", "wordprocessingml.document.main"),
            (path, relations.Replace(Relations, Strict, StringComparison.Ordinal)),
            (
                "word/document.xml",
                "<w:document xmlns:w=\"http://purl.oclc.org/ooxml/wordprocessingml/main\"><w:body><w:p><w:r><w:t>a</w:t></w:r></w:p>"
                    + "</w:body></w:document>"
            )
        );

        byte[] copy = Replace(file, s_properties);
        AssertSame(s_properties, OfficeFile.ReadProperties(Source(copy)));
        using var archive = new ZipArchive(new MemoryStream(copy));
        using var named = new StreamReader(archive.GetEntry("_rels/.rels")!.Open());
        Assert.DoesNotContain(Relations, named.ReadToEnd());
        using WordDocument document = WordDocument.Open(Source(copy));
        Assert.Equal("a", document.GetText().Trim());
    }

    [Fact]
    public void A_file_of_another_program_is_refused_by_name()
    {
        byte[] word = MakeWord("<w:p/>"),
            sheet = MakeSheet("<sheetData/>");

        Assert.Equal(OfficeKind.Document, OfficeFile.GetKind(Source(word)));
        Assert.Equal(OfficeKind.Workbook, OfficeFile.GetKind(Source(sheet)));
        Assert.Throws<UnsupportedFormatException>(() => WordDocument.Open(Source(sheet)));
        Assert.Throws<UnsupportedFormatException>(() => Workbook.Open(Source(word)));
        Assert.Throws<UnsupportedFormatException>(() => SlideShow.Open(Source(word)));
        byte[] old = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[600]];
        Assert.Throws<UnsupportedFormatException>(() => Workbook.Open(Source(old)));
        Assert.ThrowsAny<FileFormatException>(() => Workbook.Open(Source([1, 2, 3])));
    }

    [Fact]
    public void Damaged_and_hostile_files_are_refused()
    {
        Assert.Throws<MalformedFileException>(() => WordDocument.Open(Source(MakeWord("<w:p>"))));
        Assert.Throws<MalformedFileException>(() =>
            WordDocument.Open(Source(MakeWord(string.Concat(Enumerable.Repeat("<w:sdt><w:sdtContent>", 5000)))))
        );
        byte[] entity = Make(
            Types("word/document.xml", "wordprocessingml.document.main"),
            Relate("", ("officeDocument", "word/document.xml")),
            ("word/document.xml", $"<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///etc/passwd\">]><w:document {Word}>&b;</w:document>")
        );
        Assert.Throws<MalformedFileException>(() => WordDocument.Open(Source(entity)));
        byte[] many = MakeWord(string.Concat(Enumerable.Repeat("<w:p/>", 2000)));
        Assert.Throws<ImageLimitExceededException>(() => WordDocument.Open(Source(many), new OfficeOptions { MaxItems = 1000 }));
        Assert.Throws<ImageLimitExceededException>(() =>
            WordDocument.Open(Source(many), new OfficeOptions { MaxPartBytes = 1000 })
        );
    }

    [Theory]
    [InlineData(10)]
    [InlineData(5000)]
    [InlineData(50_000)]
    public void Letters_that_are_none_are_damage(int before)
    {
        byte[] file = MakeWord($"<w:p><w:r><w:t>{new string('a', before)}\u0001</w:t></w:r></w:p>");
        using var archive = new MemoryStream(file);
        using var changed = new MemoryStream();
        using (var from = new ZipArchive(archive))
        using (var to = new ZipArchive(changed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in from.Entries)
            {
                using var content = new MemoryStream();
                using (Stream part = entry.Open())
                    part.CopyTo(content);
                using Stream copy = to.CreateEntry(entry.FullName).Open();
                copy.Write([.. content.ToArray().Select(one => one == 1 ? (byte)0xFF : one)]);
            }
        }

        Assert.Throws<MalformedFileException>(() => WordDocument.Open(Source(changed.ToArray())).GetText());
    }

    [Fact]
    public void A_file_can_be_cut_or_changed_anywhere()
    {
        using var show = new SlideShow { Properties = s_properties };
        var slide = new Slide();
        slide.Shapes.Add(new SlideText("Title", SlideTextKind.Title, default));
        show.Slides.Add(slide);
        byte[] file = OfficeArchive.Save(show.Save);
        var random = new Random(7);
        for (int i = 0; i < 400; i++)
        {
            byte[] damaged = i % 2 == 0 ? file[..random.Next(file.Length)] : [.. file];
            for (int change = 0; change < i % 5 && damaged.Length > 0; change++)
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            try
            {
                using SlideShow read = SlideShow.Open(Source(damaged));
                _ = read.ToHtml();
            }
            catch (FileFormatException) { }
        }
    }

    [Fact]
    public void All_parts_together_have_a_limit()
    {
        (string, string)[] parts =
        [
            .. Enumerable.Range(0, 20).Select(number => ($"word/x{number}.xml", new string(' ', 10_000))),
        ];
        byte[] file = MakeWord("", parts);
        var options = new OfficeOptions { MaxTotalBytes = 100_000 };
        using var changed = new MemoryStream();
        Assert.Throws<ImageLimitExceededException>(() =>
            OfficeFile.WriteProperties(Source(file), changed, new OfficeProperties(), options)
        );
    }

    [Fact]
    public void Pictures_and_sheets_that_are_asked_for_count_too()
    {
        var options = new OfficeOptions { MaxTotalBytes = 100_000 };
        (string, string)[] pictures =
        [
            .. Enumerable.Range(1, 20).Select(number => ($"word/{number}.png", new string('a', 10_000))),
        ];
        byte[] file = MakeWord(
            string.Concat(
                Enumerable
                    .Range(1, 20)
                    .Select(number => $"<w:p><w:r><w:drawing><a:blip r:embed=\"r{number}\"/></w:drawing></w:r></w:p>")
            ),
            [Relate("word/document.xml", [.. Enumerable.Range(1, 20).Select(number => ("image", $"{number}.png"))]), .. pictures]
        );
        using (WordDocument document = WordDocument.Open(Source(file), options))
        {
            Assert.Throws<ImageLimitExceededException>(() => document.Save(Stream.Null));
            // What was read once may be read again.
            using WordDocument small = WordDocument.Open(Source(file), new OfficeOptions { MaxTotalBytes = 210_000 });
            Assert.Equal(small.ToHtml(), small.ToHtml());
        }

        const string Rows = "<sheetData><row><c><v>1</v></c></row></sheetData>";
        string names = string.Concat(
            Enumerable.Range(1, 20).Select(number => $"<sheet name=\"s{number}\" sheetId=\"{number}\" r:id=\"r{number}\"/>")
        );
        byte[] book = Make([
            Types("xl/workbook.xml", "spreadsheetml.sheet.main"),
            Relate("", ("officeDocument", "xl/workbook.xml")),
            Relate("xl/workbook.xml", [.. Enumerable.Range(1, 20).Select(number => ("worksheet", $"{number}.xml"))]),
            ("xl/workbook.xml", $"<workbook {Sheet}><sheets>{names}</sheets></workbook>"),
            .. Enumerable
                .Range(1, 20)
                .Select(number => ($"xl/{number}.xml", $"<worksheet {Sheet}>{Rows}{new string(' ', 10_000)}</worksheet>")),
        ]);
        using Workbook workbook = Workbook.Open(Source(book), options);
        Assert.Throws<ImageLimitExceededException>(() => workbook.Sheets.Sum(sheet => sheet.ReadRows().Count()));
        Assert.Equal(1, workbook.Sheets[0].ReadRows().Count());
    }

    [Theory]
    [InlineData("x")]
    [InlineData("99999999999")]
    [InlineData("2147483647")]
    public void Properties_with_damaged_numbers_are_replaced(string number)
    {
        byte[] file = MakeWord(
            "",
            (
                "docProps/custom.xml",
                "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">"
                    + $"<property fmtid=\"x\" pid=\"{number}\" name=\"old\"><vt:empty/></property></Properties>"
            )
        );
        using var changed = new MemoryStream();
        var properties = new OfficeProperties { Custom = new Dictionary<string, object> { ["one"] = 1L } };
        OfficeFile.WriteProperties(Source(file), changed, properties);
        Assert.Equal(1L, OfficeFile.ReadProperties(Source(changed.ToArray())).Custom["one"]);
    }

    [Fact]
    public void A_workbook_is_saved_over_the_file_it_is_read_from() =>
        SaveOverItself(
            path =>
            {
                using var made = new Workbook();
                made.AddSheet("One")["A1"].Value = 1;
                made.AddSheet("Two")["A1"].Value = "two";
                made.Save(path);
            },
            path =>
            {
                using Workbook workbook = Workbook.Open(path);
                workbook.Sheets[0]["A1"].Value = new string('x', 5000);
                workbook.Save(path);
                Assert.Equal("two\n", workbook.Sheets[1].GetText());
                using Workbook saved = Workbook.Open(path);
                Assert.Equal(5000, saved.Sheets[0]["A1"].Text.Length);
            }
        );

    [Fact]
    public void A_document_is_saved_over_the_file_it_is_read_from() =>
        SaveOverItself(
            path =>
            {
                using var made = new WordDocument();
                made.Blocks.Add(new WordParagraph { Inlines = { new WordPicture(Png, 10, 10) } });
                made.Save(path);
            },
            path =>
            {
                using WordDocument document = WordDocument.Open(path);
                document.Blocks.Insert(0, new WordParagraph(string.Concat(Enumerable.Range(0, 5000))));
                document.Save(path);
                Assert.Equal(Png, ((WordPicture)((WordParagraph)document.Blocks[1]).Inlines[0]).ReadBytes());
            }
        );

    [Fact]
    public void A_presentation_is_saved_over_the_file_it_is_read_from() =>
        SaveOverItself(
            path =>
            {
                using var made = new SlideShow();
                made.Slides.Add(new Slide { Shapes = { new SlidePicture(Png, new SlideBox(1, 2, 30, 40)) } });
                made.Save(path);
            },
            path =>
            {
                using SlideShow show = SlideShow.Open(path);
                SlideShape picture = show.Slides[0].Shapes[0];
                show.Slides.Insert(0, new Slide());
                show.Save(path);
                Assert.Equal(Png, ((SlidePicture)picture).ReadBytes());
            }
        );

    private static void SaveOverItself(Action<string> make, Action<string> change)
    {
        string folder = Directory.CreateTempSubdirectory("office-").FullName;
        try
        {
            string path = Path.Combine(folder, "file");
            make(path);
            change(path);
            Assert.Equal([path], Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_opening_of_an_office_file_can_be_stopped()
    {
        byte[] words = OfficeArchive.Save(stream => new WordDocument().Save(stream)),
            cells = OfficeArchive.Save(stream => MakeWorkbook().Save(stream)),
            slides = OfficeArchive.Save(stream => new SlideShow { Slides = { new Slide() } }.Save(stream));

        Assert.True(StoppingByteSource.CountStops(words, (source, token) => WordDocument.Open(source, null, token)) > 5);
        Assert.True(StoppingByteSource.CountStops(cells, (source, token) => Workbook.Open(source, null, token)) > 5);
        Assert.True(StoppingByteSource.CountStops(slides, (source, token) => SlideShow.Open(source, null, token)) > 5);
        Assert.True(StoppingByteSource.CountStops(cells, Kind) > 5);
        Assert.True(StoppingByteSource.CountStops(cells, Properties) > 5);
        Assert.True(StoppingByteSource.CountStops(cells, Copy) > 5);

        static IDisposable Kind(IByteSource source, CancellationToken token)
        {
            OfficeFile.GetKind(source, token);
            return source;
        }

        static IDisposable Properties(IByteSource source, CancellationToken token)
        {
            OfficeFile.ReadProperties(source, null, token);
            return source;
        }

        static IDisposable Copy(IByteSource source, CancellationToken token)
        {
            using var copy = new MemoryStream();
            try
            {
                OfficeFile.WriteProperties(source, copy, s_properties, null, token);
            }
            catch (OperationCanceledException)
            {
                Assert.Equal(0, copy.Length);
                throw;
            }

            return source;
        }
    }

    [Fact]
    public void The_token_of_the_opening_does_not_end_what_is_read_later()
    {
        using var stop = new CancellationTokenSource();
        byte[] file = OfficeArchive.Save(stream => MakeWorkbook().Save(stream));
        using Workbook workbook = Workbook.Open(Source(file), null, stop.Token);
        stop.Cancel();

        Assert.Equal("1\n", workbook.Sheets[0].GetText());
        Assert.Equal(file, OfficeArchive.Save(stream => workbook.Save(stream)));
    }

    [Fact]
    public void A_stopped_save_leaves_the_file_as_it_was() =>
        SaveOverItself(
            path => MakeWorkbook().Save(path),
            path =>
            {
                byte[] file = File.ReadAllBytes(path);
                var source = new StoppingByteSource(file);
                using Workbook workbook = Workbook.Open(source);
                var stopped = new CancellationToken(canceled: true);

                Assert.ThrowsAny<OperationCanceledException>(() => workbook.Save(path, source.StopAfter(1)));
                Assert.ThrowsAny<OperationCanceledException>(() => new WordDocument().Save(path, stopped));
                Assert.ThrowsAny<OperationCanceledException>(() => new SlideShow().Save(path, stopped));

                Assert.Equal(file, File.ReadAllBytes(path));
            }
        );

    private static Workbook MakeWorkbook()
    {
        var workbook = new Workbook { Properties = s_properties };
        workbook.AddSheet("One")["A1"].Value = 1;
        return workbook;
    }
}
