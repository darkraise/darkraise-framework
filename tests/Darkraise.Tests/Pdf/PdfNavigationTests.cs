using Darkraise.Imaging;
using Darkraise.Pdf;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfNavigationTests
{
    [Fact]
    public void Bookmarks_lead_to_places_names_and_addresses()
    {
        using PdfDocument document = Open(
            "/Outlines 4 0 R/Dests<</old[3 0 R/FitH 70]>>/Names<</Dests<</Kids[<</Names[(new)<</D[3 0 R/FitR 1 2 3 4]>>]>>]>>>>",
            "<</First 5 0 R>>",
            "<</Title(One)/Dest[3 0 R/XYZ 10 90 2]/First 6 0 R/Count 2/Next 8 0 R>>",
            "<</Title<FEFF05D0000D05D1>/Dest/old/Next 7 0 R>>",
            "<</Title(Name)/A<</S/GoTo/D(new)>>>>",
            "<</Title(Web)/A<</S/URI/URI(https://example.com/a)>>/Next 9 0 R>>",
            "<</Title(Nowhere)/Dest[99 0 R/Fit]>>"
        );

        IReadOnlyList<PdfOutlineItem> outline = document.GetOutline(TestContext.Current.CancellationToken);

        Assert.Equal(["One", "Web", "Nowhere"], outline.Select(item => item.Title));
        Assert.Equal(
            new PdfDestination
            {
                Fit = PdfPageFit.None,
                Left = 10,
                Top = 90,
                Zoom = 2,
            },
            outline[0].Destination
        );
        Assert.True(outline[0].IsOpen);
        Assert.Equal(["\u05D0 \u05D1", "Name"], outline[0].Items.Select(item => item.Title));
        Assert.Equal(new PdfDestination { Fit = PdfPageFit.Width, Top = 70 }, outline[0].Items[0].Destination);
        Assert.Equal(
            new PdfDestination
            {
                Fit = PdfPageFit.Rectangle,
                Left = 1,
                Bottom = 2,
                Right = 3,
                Top = 4,
            },
            outline[0].Items[1].Destination
        );
        Assert.Equal("https://example.com/a", outline[1].Uri);
        Assert.Null(outline[1].Destination);
        Assert.Null(outline[2].Destination);
        Assert.Null(outline[2].Uri);
    }

    [Theory]
    [InlineData("<</Title(a)/Next 5 0 R/First 5 0 R>>")]
    [InlineData("<</Title(a)/First 4 0 R>>")]
    [InlineData("<</Title(a)/Next 4 0 R>>")]
    public void Bookmarks_that_lead_back_end(string item)
    {
        using PdfDocument document = Open("/Outlines 4 0 R", "<</First 5 0 R>>", item);

        Assert.InRange(document.GetOutline(TestContext.Current.CancellationToken).Count, 1, 2);
        Assert.Equal("a", document.GetOutline(TestContext.Current.CancellationToken)[0].Title);
    }

    [Fact]
    public void Attachments_have_their_names_times_and_bytes()
    {
        using PdfDocument document = Open(
            "/Names<</EmbeddedFiles<</Names[(key)4 0 R(second)<</F(b.txt)/EF<</F 9 0 R>>>>(third)<<>>]>>>>",
            "<</Type/Filespec/F(old.txt)/UF<FEFF00E9002E007400780074>/Desc(A note)/EF<</F 5 0 R>>>>",
            PdfFiles.Stream(
                "/Type/EmbeddedFile/Subtype/text#2Fplain/Params<</Size 5/CreationDate(D:20261227093015+05'30')/ModDate(D:2026)>>",
                "hello"
            )
        );

        Assert.Equal(
            ["\u00E9.txt", "b.txt", "third"],
            document.GetAttachments(TestContext.Current.CancellationToken).Select(attachment => attachment.Name)
        );
        PdfAttachment first = document.GetAttachments(TestContext.Current.CancellationToken)[0];
        Assert.Equal("A note", first.Description);
        Assert.Equal("text/plain", first.MediaType);
        Assert.Equal(5, first.Size);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 9, 30, 15, new TimeSpan(5, 30, 0)), first.Created);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), first.Modified);
        Assert.Equal("hello"u8, first.Read(TestContext.Current.CancellationToken).Span);
        Assert.True(
            document.GetAttachments(TestContext.Current.CancellationToken)[1].Read(TestContext.Current.CancellationToken).IsEmpty
        );
    }

    [Theory]
    [InlineData("D:20261301")]
    [InlineData("D:20260101250000")]
    [InlineData("D:20260101000000+99'00'")]
    [InlineData("yesterday")]
    [InlineData("")]
    public void A_time_that_is_none_is_left_out(string date)
    {
        using PdfDocument document = Open(
            "/Names<</EmbeddedFiles<</Names[(a)<</EF<</F 4 0 R>>>>]>>>>",
            PdfFiles.Stream($"/Params<</ModDate({date})>>", "")
        );

        Assert.Null(Assert.Single(document.GetAttachments(TestContext.Current.CancellationToken)).Modified);
    }

    [Fact]
    public void Attachments_that_alone_are_encrypted_are_listed_and_ask_for_the_password()
    {
        string key = new('x', 32);
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog.Replace(
                ">>",
                "/Names<</EmbeddedFiles<</Names[(a)<</F(a.txt)/EF<</F 4 0 R>>>>]>>>>>>",
                StringComparison.Ordinal
            ),
            PdfFiles.Pages,
            PdfFiles.Page,
            PdfFiles.Stream("/Type/EmbeddedFile", new string('x', 48))
        );
        string text = System
            .Text.Encoding.Latin1.GetString(file)
            .Replace(
                "trailer\n<<",
                $"trailer\n<</Encrypt<</Filter/Standard/V 4/R 4/P 0/O({key})/U({key})/CF<</C<</CFM/AESV2>>>>/EFF/C>>",
                StringComparison.Ordinal
            );

        using PdfDocument document = PdfDocument.Open(System.Text.Encoding.Latin1.GetBytes(text));

        PdfAttachment attachment = Assert.Single(document.GetAttachments(TestContext.Current.CancellationToken));
        Assert.Equal("a.txt", attachment.Name);
        Assert.Throws<PdfPasswordException>(() => attachment.Read(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void An_address_counts_for_each_bookmark()
    {
        IEnumerable<string> items = Enumerable.Range(5, 1000).Select(i => $"<</A<</S/URI/URI 4 0 R>>/Next {i + 1} 0 R>>");
        using PdfDocument document = PdfDocument.Open(
            Write("/Outlines<</First 5 0 R>>", [$"({new string('a', 30_000)})", .. items]),
            new PdfOpenOptions { Limits = new PdfLimits { MaxStructureBytes = 10_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.GetOutline(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_page_that_the_document_has_twice_counts_twice()
    {
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Write(
                "<</Type/Catalog/Pages 2 0 R/Outlines<</First<</Title(a)/Dest[1/Fit]>>>>>>",
                PdfFiles.Pages.Replace("[3 0 R]", "[3 0 R 3 0 R]", StringComparison.Ordinal),
                PdfFiles.Page
            )
        );

        Assert.Equal(2, document.Pages.Count);
        PdfOutlineItem item = Assert.Single(document.GetOutline(TestContext.Current.CancellationToken));
        Assert.Equal(1, item.Destination?.PageIndex);
    }

    [Fact]
    public void Names_and_descriptions_count_for_each_attachment()
    {
        using PdfDocument document = PdfDocument.Open(
            Write(
                $"/Names<</EmbeddedFiles<</Names[{string.Concat(Enumerable.Repeat("(a)4 0 R ", 1000))}]>>>>",
                $"<</F(a)/Desc({new string('a', 30_000)})>>"
            ),
            new PdfOpenOptions { Limits = new PdfLimits { MaxStructureBytes = 10_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.GetAttachments(TestContext.Current.CancellationToken));
    }

    private static PdfDocument Open(string catalog, params string[] objects) => PdfDocument.Open(Write(catalog, objects));

    private static byte[] Write(string catalog, params string[] objects) =>
        PdfFiles.Write([$"<</Type/Catalog/Pages 2 0 R{catalog}>>", PdfFiles.Pages, PdfFiles.Page, .. objects]);
}
