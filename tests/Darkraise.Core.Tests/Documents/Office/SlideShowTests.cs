using System.Diagnostics;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Presentation;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Tests.Documents.Office.OfficeArchive;

namespace Darkraise.Tests.Documents.Office;

public sealed class SlideShowTests
{
    private static SlideShow Open(string shapes, params (string, string)[] others) =>
        SlideShow.Open(
            Source(
                Make([
                    Types("ppt/presentation.xml", "presentationml.presentation.main"),
                    Relate("", ("officeDocument", "ppt/presentation.xml")),
                    Relate("ppt/presentation.xml", ("slide", "slides/slide1.xml"), ("slide", "slides/slide2.xml")),
                    (
                        "ppt/presentation.xml",
                        $"<p:presentation {Slides}><p:sldIdLst><p:sldId id=\"256\" r:id=\"r1\"/><p:sldId id=\"257\" r:id=\"r2\"/>"
                            + "</p:sldIdLst><p:sldSz cx=\"9144000\" cy=\"6858000\"/></p:presentation>"
                    ),
                    ("ppt/slides/slide1.xml", Slide(shapes)),
                    ("ppt/slides/slide2.xml", Slide("").Replace("<p:sld ", "<p:sld show=\"0\" ", StringComparison.Ordinal)),
                    .. others,
                ])
            )
        );

    private static string Slide(string shapes) => $"<p:sld {Slides}><p:cSld><p:spTree>{shapes}</p:spTree></p:cSld></p:sld>";

    private static string Shape(string place, string box, string paragraphs) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"n\"/><p:cNvSpPr/><p:nvPr>{place}</p:nvPr></p:nvSpPr><p:spPr>{box}</p:spPr>"
        + $"<p:txBody><a:bodyPr/>{paragraphs}</p:txBody></p:sp>";

    private static string Box(int left, int top, int width, int height, string more = "") =>
        $"<a:xfrm><a:off x=\"{left * 12700}\" y=\"{top * 12700}\"/><a:ext cx=\"{width * 12700}\" cy=\"{height * 12700}\"/>{more}</a:xfrm>";

    [Fact]
    public void A_presentation_comes_back_as_it_was_saved()
    {
        using var show = new SlideShow { Width = 720 };
        var first = new Slide();
        first.Shapes.Add(new SlideText("Title", SlideTextKind.Title, default));
        first.Shapes.Add(new SlideText("Below", SlideTextKind.Subtitle, new SlideBox(10, 20, 300, 40)));
        var second = new Slide { IsHidden = true };
        var body = new SlideText("One\nTwo\n\nFour", SlideTextKind.Body, default);
        body.Paragraphs[1].Level = 2;
        body.Paragraphs[3].Bullet = SlideBullet.Number;
        body.Paragraphs[3]
            .Runs.Add(
                new SlideRun("\nnext")
                {
                    Link = "#slide-1",
                    IsBold = true,
                    IsItalic = false,
                    Size = 20.5,
                }
            );
        body.Paragraphs[3]
            .Runs.Add(
                new SlideRun(" web")
                {
                    Link = "https://example.com/",
                    IsStruck = true,
                    IsUnderlined = true,
                }
            );
        second.Shapes.Add(new SlideText("Second", SlideTextKind.Title, default));
        second.Shapes.Add(body);
        second.Shapes.Add(
            new SlidePicture(OfficeArchive.Png, new SlideBox(1, 2, 30, 40)) { Description = "<dot>", Link = "#slide-2" }
        );
        var table = new SlideTable { HasHeader = true, Box = new SlideBox(10, 10, 300, 60) };
        table.AddRow("a", "b", "c");
        table.Rows.Add([new SlideCell("d") { ColumnSpan = 2, RowSpan = 2 }, new SlideCell("e")]);
        table.AddRow("f");
        second.Shapes.Add(table);
        second.Notes.Add(new SlideParagraph("Say this."));
        show.Slides.Add(first);
        show.Slides.Add(second);

        byte[] file = OfficeArchive.Save(show.Save);
        Assert.Equal(file, OfficeArchive.Save(show.Save));
        using SlideShow read = SlideShow.Open(Source(file));

        Assert.Equal((720.0, 540.0), (read.Width, read.Height));
        Assert.Equal((false, "Title"), (read.Slides[0].IsHidden, read.Slides[0].Title));
        var below = (SlideText)read.Slides[0].Shapes[1];
        Assert.Equal((SlideTextKind.Subtitle, new SlideBox(10, 20, 300, 40)), (below.Kind, below.Box));
        Slide back = read.Slides[1];
        Assert.True(back.IsHidden);
        var texts = (SlideText)back.Shapes[1];
        Assert.Equal(SlideTextKind.Body, texts.Kind);
        // Its place comes from the layout.
        Assert.True(texts.Box.Width > 600);
        Assert.Equal(["One", "Two", "", "Four\nnext web"], texts.Paragraphs.Select(paragraph => paragraph.Text));
        Assert.Equal([0, 2, 0, 0], texts.Paragraphs.Select(paragraph => paragraph.Level));
        Assert.Equal(
            [SlideBullet.Mark, SlideBullet.Mark, SlideBullet.Mark, SlideBullet.Number],
            texts.Paragraphs.Select(paragraph => paragraph.Bullet)
        );
        SlideRun[] runs = [.. texts.Paragraphs[3].Runs];
        Assert.Equal(
            new SlideRun("next")
            {
                Link = "#slide-1",
                IsBold = true,
                IsItalic = false,
                Size = 20.5,
            },
            runs[2]
        );
        Assert.Equal(
            new SlideRun(" web")
            {
                Link = "https://example.com/",
                IsStruck = true,
                IsUnderlined = true,
            },
            runs[3]
        );
        var picture = (SlidePicture)back.Shapes[2];
        Assert.Equal(("image/png", "<dot>", "#slide-2"), (picture.MediaType, picture.Description, picture.Link));
        Assert.Equal(OfficeArchive.Png, picture.ReadBytes());
        var cells = (SlideTable)back.Shapes[3];
        Assert.True(cells.HasHeader);
        Assert.Equal(["a b c", "d e", "f"], cells.Rows.Select(row => string.Join(' ', row.Select(cell => cell.Text))));
        Assert.Equal((2, 2), (cells.Rows[1][0].ColumnSpan, cells.Rows[1][0].RowSpan));
        Assert.Equal("Say this.", Assert.Single(back.Notes).Text);
        Assert.Equal("Title\nBelow\n\nSecond\nOne\nTwo\n\nFour\nnext web\na\tb\tc\nd\te\nf\n", read.GetText());
    }

    [Fact]
    public void Shapes_take_places_and_marks_from_the_layout_and_the_design()
    {
        using SlideShow show = Open(
            Shape("<p:ph type=\"title\"/>", "", "<a:p><a:r><a:t>T</a:t></a:r></a:p>")
                + Shape(
                    "<p:ph idx=\"7\"/>",
                    "",
                    "<a:p><a:r><a:t>mark</a:t></a:r></a:p><a:p><a:pPr lvl=\"1\"/><a:r><a:t>number</a:t></a:r></a:p>"
                        + "<a:p><a:pPr><a:buNone/></a:pPr><a:r><a:t>none</a:t></a:r></a:p>"
                )
                + Shape(
                    "",
                    Box(1, 2, 3, 4),
                    "<a:p><a:fld type=\"x\"><a:t>box</a:t></a:fld><a:br/><a:r><a:t>line</a:t></a:r></a:p>"
                )
                + Shape("<p:ph type=\"sldNum\" idx=\"9\"/>", "", "<a:p><a:r><a:t>1</a:t></a:r></a:p>"),
            Relate("ppt/slides/slide1.xml", ("slideLayout", "../slideLayouts/slideLayout1.xml")),
            Relate("ppt/slideLayouts/slideLayout1.xml", ("slideMaster", "../slideMasters/slideMaster1.xml")),
            (
                "ppt/slideLayouts/slideLayout1.xml",
                $"<p:sldLayout {Slides}><p:cSld><p:spTree>{Shape("<p:ph type=\"title\"/>", "", "")}"
                    + Shape(
                        "<p:ph idx=\"7\"/>",
                        Box(5, 6, 7, 8),
                        "<a:lstStyle><a:lvl2pPr><a:buAutoNum type=\"arabicPeriod\"/></a:lvl2pPr></a:lstStyle>"
                    )
                    + "</p:spTree></p:cSld></p:sldLayout>"
            ),
            (
                "ppt/slideMasters/slideMaster1.xml",
                $"<p:sldMaster {Slides}><p:cSld><p:spTree>{Shape("<p:ph type=\"title\"/>", Box(1, 1, 9, 9), "")}</p:spTree></p:cSld>"
                    + "<p:txStyles><p:bodyStyle><a:lvl1pPr><a:buChar char=\"-\"/></a:lvl1pPr></p:bodyStyle></p:txStyles></p:sldMaster>"
            )
        );

        SlideText[] texts = [.. show.Slides[0].Shapes.Cast<SlideText>()];
        Assert.Equal(
            [new SlideBox(1, 1, 9, 9), new SlideBox(5, 6, 7, 8), new SlideBox(1, 2, 3, 4), default],
            texts.Select(text => text.Box)
        );
        Assert.Equal(
            [SlideBullet.Mark, SlideBullet.Number, SlideBullet.None],
            texts[1].Paragraphs.Select(paragraph => paragraph.Bullet)
        );
        Assert.Equal("box\nline", texts[2].Text);
        Assert.Equal(SlideTextKind.Footer, texts[3].Kind);
        Assert.Equal((720.0, 540.0), (show.Width, show.Height));
        Assert.True(show.Slides[1].IsHidden);
        Assert.Equal("T\nmark\nnumber\nnone\nbox\nline\n\n", show.GetText());
    }

    [Fact]
    public void Shapes_of_a_group_are_where_the_group_puts_them()
    {
        string inner = "<a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"127000\" cy=\"127000\"/>";
        using SlideShow show = Open(
            $"<p:grpSp><p:grpSpPr>{Box(100, 100, 20, 40, inner)}</p:grpSpPr>"
                + $"<p:grpSp><p:grpSpPr>{Box(5, 5, 5, 5, inner)}</p:grpSpPr>{Shape("", Box(2, 2, 4, 4), "<a:p/>")}</p:grpSp>"
                + $"{Shape("", Box(1, 1, 1, 1), "<a:p/>")}</p:grpSp>{Shape("", Box(1, 1, 1, 1), "<a:p/>")}"
        );

        Assert.Equal(
            [new SlideBox(112, 124, 4, 8), new SlideBox(102, 104, 2, 4), new SlideBox(1, 1, 1, 1)],
            show.Slides[0].Shapes.Select(shape => shape.Box)
        );
    }

    [Fact]
    public void Html_has_what_the_slides_say_and_nothing_that_runs()
    {
        using var show = new SlideShow();
        var slide = new Slide();
        var body = new SlideText("a <b>\nin\nback", SlideTextKind.Body, default);
        body.Paragraphs[1].Level = 1;
        body.Paragraphs[2].Runs.Add(new SlideRun(" run") { Link = "javascript:alert(1)" });
        slide.Shapes.Add(body);
        slide.Shapes.Add(new SlideText("T", SlideTextKind.Title, default));
        slide.Notes.Add(new SlideParagraph("n"));
        show.Slides.Add(slide);

        Assert.Equal(
            "<section id=\"slide-1\">\n<h2>T</h2>\n<ul>\n<li>a &lt;b&gt;<ul>\n<li>in</li>\n</ul>\n</li>\n<li>back run</li>\n</ul>\n"
                + "<aside>\n<p>n</p>\n</aside>\n</section>\n",
            show.ToHtml()
        );
    }

    [Fact]
    public void Of_two_titles_only_the_first_is_read_first()
    {
        using var show = new SlideShow();
        var slide = new Slide();
        slide.Shapes.Add(new SlideText("one", SlideTextKind.Body, default));
        slide.Shapes.Add(new SlideText("First", SlideTextKind.Title, default));
        slide.Shapes.Add(new SlideText("two", SlideTextKind.Body, default));
        slide.Shapes.Add(new SlideText("Second", SlideTextKind.Title, default));
        show.Slides.Add(slide);
        using var file = new MemoryStream();
        show.Save(file);
        using SlideShow copy = SlideShow.Open(ByteSource.FromMemory(file.ToArray()));

        Assert.Equal(["First", "one", "two", "Second"], show.GetText().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(show.GetText(), copy.GetText());
    }

    [Fact]
    public void A_table_of_too_many_places_is_not_saved()
    {
        using var show = new SlideShow();
        var slide = new Slide();
        var table = new SlideTable();
        for (int i = 0; i < 200; i++)
            table.Rows.Add([new SlideCell { ColumnSpan = 1000 }]);
        slide.Shapes.Add(table);
        show.Slides.Add(slide);

        Assert.Throws<InvalidOperationException>(() => show.Save(new MemoryStream()));
    }

    [Fact]
    public void A_table_too_large_to_write_is_refused_before_it_is_laid_out()
    {
        using var show = new SlideShow();
        var slide = new Slide();
        var table = new SlideTable();
        table.Rows.Add([.. Enumerable.Range(0, 50_000).Select(_ => new SlideCell { RowSpan = 65_534 })]);
        for (int i = 0; i < 100_000; i++)
            table.Rows.Add([]);
        slide.Shapes.Add(table);
        show.Slides.Add(slide);

        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidOperationException>(() => show.Save(new MemoryStream()));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 20);
    }

    [Fact]
    public void One_large_part_cannot_be_read_for_every_slide()
    {
        const int Count = 300;
        IEnumerable<int> numbers = Enumerable.Range(1, Count);
        string notes = $"<p:notes {Slides}><p:cSld><p:spTree>{new string(' ', 100_000)}</p:spTree></p:cSld></p:notes>";
        byte[] file = Make([
            Types("ppt/presentation.xml", "presentationml.presentation.main"),
            Relate("", ("officeDocument", "ppt/presentation.xml")),
            Relate("ppt/presentation.xml", [.. numbers.Select(number => ("slide", $"slides/slide{number}.xml"))]),
            (
                "ppt/presentation.xml",
                $"<p:presentation {Slides}><p:sldIdLst>{string.Concat(numbers.Select(number => $"<p:sldId r:id=\"r{number}\"/><p:sldId r:id=\"r{number}\"/>"))}"
                    + "</p:sldIdLst></p:presentation>"
            ),
            ("ppt/notes.xml", notes),
            .. numbers.Select(number => ($"ppt/slides/slide{number}.xml", Slide(""))),
            .. numbers.Select(number => Relate($"ppt/slides/slide{number}.xml", ("notesSlide", "../notes.xml"))),
        ]);

        using SlideShow show = SlideShow.Open(Source(file));
        Assert.Equal(Count, show.Slides.Count);
        Assert.Throws<ImageLimitExceededException>(() =>
            SlideShow.Open(Source(file), new OfficeOptions { MaxPartBytes = 10_000_000 })
        );
    }

    [Fact]
    public void A_group_has_one_place()
    {
        const string Frame =
            "<a:xfrm><a:off x=\"127000\" y=\"0\"/><a:ext cx=\"127000\" cy=\"127000\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"127000\" cy=\"127000\"/></a:xfrm>";
        using SlideShow show = Open(
            $"<p:grpSp><p:grpSpPr>{Frame}{Frame}</p:grpSpPr><p:grpSpPr>{Frame}</p:grpSpPr>"
                + "<p:sp><p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"12700\" cy=\"12700\"/></a:xfrm></p:spPr>"
                + "<p:txBody><a:p><a:r><a:t>a</a:t></a:r></a:p></p:txBody></p:sp></p:grpSp>"
        );
        Assert.Equal(10, show.Slides[0].Shapes.Single().Box.Left);
    }
}
