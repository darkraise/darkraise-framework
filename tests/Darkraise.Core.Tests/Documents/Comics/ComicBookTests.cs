using System.IO.Compression;
using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Comics;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Tests.IO;

namespace Darkraise.Tests.Documents.Comics;

public sealed class ComicBookTests
{
    private const string Info = """
        <?xml version="1.0"?>
        <ComicInfo><Title>One</Title><Series>A &amp; B</Series><Number>2.5</Number><Summary>Text</Summary><Year>2026</Year>
        <Month>2</Month><Day>30</Day><Writer>W, V</Writer><Penciller>P</Penciller><Inker>P</Inker><LanguageISO>ja</LanguageISO>
        <Manga>YesAndRightToLeft</Manga><Pages><Page Image="0" Bookmark="Start"/>
        <Page Image="1" Type="FrontCover" DoublePage="true"/></Pages></ComicInfo>
        """;

    // A white PNG of 3 by 2 pixels.
    private static readonly byte[] s_picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAAAAAC4HznGAAAAD0lEQVR4nGP4//8/AxADABfwBfuDlC5DAAAAAElFTkSuQmCC"
    );

    [Fact]
    public void Pages_are_in_the_order_people_count()
    {
        using ComicBook comic = Open([
            "v10/1.png",
            "v2/page 10.png",
            "v2/page 9.png",
            "V1/010.png",
            "V1/09a.png",
            "__MACOSX/._1.png",
            "v2/.x.png",
            "a.txt",
        ]);

        Assert.Equal(
            ["V1/09a.png", "V1/010.png", "v2/page 9.png", "v2/page 10.png", "v10/1.png"],
            comic.Pages.Select(p => p.Path)
        );
        Assert.Equal(["V1", "v2", "v10"], comic.Navigation.Select(item => item.Title));
        Assert.Equal("V1/09a.png", comic.CoverPath);
        Assert.False(((IBook)comic).IsRightToLeft);
    }

    [Fact]
    public void Names_are_ones_that_a_book_may_have()
    {
        using ComicBook comic = Open(["a/cover.png", "A/Cover.png", "b\u0001?.png", "c./d.png"]);

        Assert.Equal(["A/Cover.png", "a/cover-2.png", "b__.png", "c_/d.png"], comic.Pages.Select(page => page.Path));
    }

    [Fact]
    public void What_the_comic_says_is_read()
    {
        using ComicBook comic = Open(["1.png", "2.png"], Info);

        BookMetadata told = comic.Metadata;
        Assert.Equal("One", told.Title);
        Assert.Equal(new BookSeries("A & B", 2.5), told.Series);
        Assert.Equal("2026-02", told.Published);
        Assert.Equal(["ja"], told.Languages);
        Assert.Equal([new BookContributor("W"), new BookContributor("V"), new BookContributor("P", "ill")], told.Contributors);
        Assert.True(comic.IsRightToLeft);
        Assert.Equal("2.png", comic.CoverPath);
        Assert.True(comic.Pages[1].Info!.IsDoublePage);
        Assert.Equal("Start", Assert.Single(comic.Navigation).Title);
    }

    [Fact]
    public void A_series_makes_a_title()
    {
        using ComicBook comic = Open(["1.png"], "<ComicInfo><Series>A</Series><Number>1</Number></ComicInfo>");

        Assert.Equal("A #1", comic.Metadata.Title);
    }

    [Fact]
    public void A_page_has_the_size_of_its_picture()
    {
        using ComicBook comic = Open(["a & b.png"]);

        string page = Encoding.UTF8.GetString(comic.ReadResource(comic.Sections[0].Path));

        Assert.Contains("width=3, height=2", page);
        Assert.Contains("src=\"../a%20%26%20b.png\"", page);
        Assert.Equal(s_picture, comic.ReadPage(0));
    }

    [Fact]
    public void An_epub_is_made_that_goes_from_right_to_left()
    {
        using ComicBook comic = Open(["1.png", "2.jpg"], Info);
        using var file = new MemoryStream();

        EpubWriter.Write(comic, file);

        file.Position = 0;
        EpubValidationReport report = EpubValidator.Validate(file);
        Assert.True(report.IsValid, string.Join("\n", report.Findings));
        file.Position = 0;
        using EpubPackage epub = EpubPackage.Open(file, true);
        Assert.True(epub.IsRightToLeft);
        Assert.All(((IBook)epub).Sections, section => Assert.True(section.IsFixedLayout));
        Assert.Equal(
            "image/png",
            ((IBook)epub).Resources.Single(one => one.Path.EndsWith("2.jpg", StringComparison.Ordinal)).MediaType
        );
    }

    [Fact]
    public void An_archive_without_pictures_is_no_comic() => Assert.Throws<UnsupportedFormatException>(() => Open(["a.txt"]));

    [Fact]
    public void Pictures_that_readers_of_EPUB_need_not_know_are_converted()
    {
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        using PixelBuffer picture = PixelBuffer.Allocate(3, 2, PixelFormat.Rgba8);
        picture.GetRow(0, 0).Fill(0xFF);
        picture.GetRow(0, 1).Fill(0xFF);
        byte[] jpeg = Encode("jpeg", new EncoderOptions());
        picture.Orientation = 6;
        byte[] turned = Encode("tiff", new EncoderOptions());
        picture.Orientation = 1;
        using var packed = new MemoryStream();
        Assert.True(
            new JpegXlCodec().TryRecompressJpeg(
                ByteSource.FromMemory(jpeg),
                packed,
                new JpegXlEncoderOptions(),
                new DecodeLimits(),
                TestContext.Current.CancellationToken
            )
        );
        using ComicBook comic = Open([
            ("1.bmp", Encode("bmp", new EncoderOptions())),
            ("2.jxl", packed.ToArray()),
            ("3.tif", turned),
            ("4.avif", Encode("avif", new EncoderOptions())),
            ("5.bmp", [1, 2, 3]),
        ]);
        using var stream = new MemoryStream();

        EpubWriter.Write(comic, stream, TestContext.Current.CancellationToken);

        stream.Position = 0;
        using IBook epub = EpubPackage.Open(stream, leaveOpen: true);
        string[] types =
        [
            .. epub
                .Resources.Where(one => one.MediaType.StartsWith("image/", StringComparison.Ordinal))
                .Select(one => one.MediaType),
        ];
        Assert.Equal(["image/png", "image/jpeg", "image/png", "image/jpeg", "image/bmp"], types);
        Assert.Equal(jpeg, epub.ReadResource("EPUB/2.jxl"));
        ImageInfo upright = codecs.Identify(ByteSource.FromMemory(epub.ReadResource("EPUB/3.tif")));
        Assert.Equal((2, 3, 1), (upright.Width, upright.Height, upright.Orientation));
        Assert.Contains(
            "width=2, height=3",
            Encoding.UTF8.GetString(comic.ReadResource(comic.Sections[2].Path)),
            StringComparison.Ordinal
        );

        byte[] Encode(string format, EncoderOptions options)
        {
            using var output = new MemoryStream();
            codecs.Encode(format, [new EncodeFrame(picture)], output, options, TestContext.Current.CancellationToken);
            return output.ToArray();
        }
    }

    [Fact]
    public void A_missing_file_is_told()
    {
        using ComicBook comic = Open(["1.png"]);

        Assert.Throws<MalformedFileException>(() => comic.ReadResource("2.png"));
    }

    [Fact]
    public void The_opening_and_the_reading_can_be_stopped()
    {
        byte[] file = Make([("1.png", s_picture)], "<ComicInfo><Title>One</Title></ComicInfo>");
        Assert.True(StoppingByteSource.CountStops(file, (source, token) => ComicBook.Open(source, null, token)) > 3);
        var source = new StoppingByteSource(file);
        using ComicBook comic = ComicBook.Open(source);

        Assert.ThrowsAny<OperationCanceledException>(() => comic.ReadPage(0, source.StopAfter(1)));
        Assert.Equal(s_picture, comic.ReadPage(0));
    }

    private static ComicBook Open(string[] pictures, string? info = null) =>
        Open([.. pictures.Select(name => (name, s_picture))], info);

    private static ComicBook Open((string Name, byte[] Bytes)[] pictures, string? info = null) =>
        ComicBook.Open(ByteSource.FromMemory(Make(pictures, info)));

    private static byte[] Make((string Name, byte[] Bytes)[] pictures, string? info)
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] bytes) in pictures)
                Write(name, bytes);
            if (info is not null)
                Write("ComicInfo.xml", Encoding.UTF8.GetBytes(info));

            void Write(string name, byte[] bytes)
            {
                using Stream entry = archive.CreateEntry(name).Open();
                entry.Write(bytes);
            }
        }

        return file.ToArray();
    }
}
