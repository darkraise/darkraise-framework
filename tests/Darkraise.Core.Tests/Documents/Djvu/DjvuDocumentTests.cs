using System.IO.Compression;
using Darkraise.Documents.Djvu;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Djvu;

public sealed class DjvuDocumentTests
{
    [Fact]
    public void The_contents_lead_to_pages_and_elsewhere()
    {
        using DjvuDocument document = Open("document.djvu");

        IReadOnlyList<DjvuOutlineItem> outline = document.GetOutline();

        Assert.Equal(3, document.Pages.Count);
        Assert.Equal(["First \"part\"", "Web"], outline.Select(item => item.Title));
        Assert.Equal([0, null], outline.Select(item => item.PageIndex));
        DjvuOutlineItem inner = Assert.Single(outline[0].Children);
        Assert.Equal(("Inner w\u00f6rd", "#two.djvu", 1), (inner.Title, inner.Target, inner.PageIndex));
        Assert.Same(outline, document.GetOutline());
    }

    [Fact]
    public void Links_have_their_place_from_the_upper_left_corner()
    {
        using DjvuDocument document = Open("document.djvu");

        IReadOnlyList<DjvuLink> links = document.Pages[0].GetLinks();

        Assert.Equal(["#+1", "http://example.com/x"], links.Select(link => link.Target));
        Assert.Equal([1, null], links.Select(link => link.PageIndex));
        Assert.Equal("Next \"page\"", links[0].Description);
        Assert.Equal(new RectI(10, 110, 100, 50), links[0].Bounds);
        Assert.Empty(links[0].Points);
        Assert.Equal(new RectI(10, 90, 50, 80), links[1].Bounds);
        Assert.Equal([new PointI(10, 170), new PointI(60, 170), new PointI(30, 90)], links[1].Points);
    }

    [Theory]
    [InlineData("layers.djvu", 240, 180, 20, 14, 40, 16)]
    [InlineData("turned-1.djvu", 180, 240, 14, 180, 16, 40)]
    [InlineData("turned-2.djvu", 240, 180, 180, 150, 40, 16)]
    [InlineData("turned-3.djvu", 180, 240, 150, 20, 16, 40)]
    public void Words_have_their_place_on_the_page_as_it_is_shown(
        string name,
        int width,
        int height,
        int left,
        int top,
        int wordWidth,
        int wordHeight
    )
    {
        using DjvuDocument document = Open(name);
        DjvuPage page = document.Pages[0];

        DjvuPageText text = page.GetText();

        Assert.Equal((width, height, 100), (page.Width, page.Height, page.Dpi));
        Assert.Equal("Hello w\u00f6rld \nSecond line\n", text.Text);
        Assert.Equal(DjvuTextZoneKind.Page, text.Root!.Kind);
        Assert.Equal(["Hello w\u00f6rld \n", "Second line\n"], text.Root.Children.Select(text.GetText));
        DjvuTextZone word = text.Root.Children[0].Children[1];
        Assert.Equal((DjvuTextZoneKind.Word, "w\u00f6rld "), (word.Kind, text.GetText(word)));
        Assert.Equal(new RectI(left, top, wordWidth, wordHeight), text.Root.Children[0].Children[0].Bounds);
    }

    [Fact]
    public void A_page_without_text_has_none()
    {
        using DjvuDocument document = Open("text.djvu");

        Assert.Same(DjvuPageText.Empty, document.Pages[0].GetText());
        Assert.Empty(document.Pages[0].GetLinks());
        Assert.Empty(document.GetOutline());
    }

    [Theory]
    [InlineData("turned-1.djvu", 110, 130, 50, 100)]
    [InlineData("turned-2.djvu", 130, 20, 100, 50)]
    [InlineData("turned-3.djvu", 20, 10, 50, 100)]
    public void Links_of_a_turned_page_turn_with_it(string name, int left, int top, int width, int height)
    {
        using DjvuDocument document = Open(name);

        Assert.Equal(new RectI(left, top, width, height), document.Pages[0].GetLinks()[0].Bounds);
    }

    [Fact]
    public void A_smaller_picture_shows_the_page_too()
    {
        using DjvuDocument document = Open("photo-120x90.djvu");

        using PixelBuffer full = document.Pages[0].Render();
        using PixelBuffer half = document.Pages[0].Render(new DjvuRenderOptions { Scale = 0.5 });

        for (int y = 5; y < 40; y++)
        {
            for (int x = 5; x < 55; x++)
            {
                int expected =
                    full.GetRow(0, y * 2)[x * 8]
                    + full.GetRow(0, y * 2)[(x * 8) + 4]
                    + full.GetRow(0, (y * 2) + 1)[x * 8]
                    + full.GetRow(0, (y * 2) + 1)[(x * 8) + 4];
                Assert.InRange(half.GetRow(0, y)[x * 4], (expected / 4) - 24, (expected / 4) + 24);
            }
        }
    }

    [Theory]
    [InlineData(1, 180, 240)]
    [InlineData(0.5, 90, 120)]
    [InlineData(2, 360, 480)]
    [InlineData(0.001, 1, 1)]
    public void A_page_is_drawn_at_any_size(double scale, int width, int height)
    {
        using DjvuDocument document = Open("turned-1.djvu");

        using PixelBuffer picture = document.Pages[0].Render(new DjvuRenderOptions { Scale = scale });

        Assert.Equal((width, height, PixelFormat.Rgba8), (picture.Width, picture.Height, picture.Format));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_scale_that_is_none_is_refused(double scale) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new DjvuRenderOptions { Scale = scale });

    [Fact]
    public void Drawing_stops_when_it_is_asked_to()
    {
        using DjvuDocument document = Open("layers.djvu");
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => document.Pages[0].Render(null, stop.Token));
    }

    [Fact]
    public void A_document_in_several_files_finds_them_beside_it()
    {
        string folder = Directory.CreateTempSubdirectory("djvu").FullName;
        try
        {
            using (
                ZipArchive corpus = ZipFile.OpenRead(
                    RepositoryFiles.Path("tests/assets/verification/conformance/djvu/cases/djvu.zip")
                )
            )
            {
                foreach (
                    ZipArchiveEntry entry in corpus.Entries.Where(entry =>
                        entry.FullName.StartsWith("split/", StringComparison.Ordinal)
                    )
                )
                    entry.ExtractToFile(Path.Combine(folder, entry.Name));
            }

            using DjvuDocument document = DjvuDocument.Open(Path.Combine(folder, "index.djvu"));
            Assert.Equal([240, 17, 130], document.Pages.Select(page => page.Width));

            File.Delete(Path.Combine(folder, "two.djvu"));
            Assert.Throws<UnsupportedFormatException>(() => document.Pages[1].Render());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("document.djvu")]
    [InlineData("text.djvu")]
    public void A_closed_document_gives_nothing(string name)
    {
        DjvuDocument document = Open(name);
        document.Dispose();

        Assert.Throws<ObjectDisposedException>(() => document.Pages[0].Render());
        Assert.Throws<ObjectDisposedException>(() => document.Pages[0].GetText());
    }

    private static DjvuDocument Open(string name) =>
        DjvuDocument.Open(RepositoryFiles.Path($"tests/assets/verification/fuzz/djvu-read/seeds/{name}"));
}
