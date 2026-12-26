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

        IReadOnlyList<PdfOutlineItem> outline = document.Outline;

        Assert.Equal(["One", "Web", "Nowhere"], outline.Select(item => item.Title));
        Assert.Equal(new PdfDestination(0, 10, 90, 2), outline[0].Destination);
        Assert.True(outline[0].IsOpen);
        Assert.Equal(["\u05D0 \u05D1", "Name"], outline[0].Items.Select(item => item.Title));
        Assert.Equal(new PdfDestination(0, null, 70, null), outline[0].Items[0].Destination);
        Assert.Equal(new PdfDestination(0, 1, 4, null), outline[0].Items[1].Destination);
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

        Assert.InRange(document.Outline.Count, 1, 2);
        Assert.Equal("a", document.Outline[0].Title);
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

        Assert.Equal(["\u00E9.txt", "b.txt", "third"], document.Attachments.Select(attachment => attachment.Name));
        PdfAttachment first = document.Attachments[0];
        Assert.Equal("A note", first.Description);
        Assert.Equal("text/plain", first.MediaType);
        Assert.Equal(5, first.Size);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 9, 30, 15, new TimeSpan(5, 30, 0)), first.Created);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), first.Modified);
        Assert.Equal("hello"u8, first.Read(TestContext.Current.CancellationToken).Span);
        Assert.True(document.Attachments[1].Read(TestContext.Current.CancellationToken).IsEmpty);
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

        Assert.Null(Assert.Single(document.Attachments).Modified);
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

        PdfAttachment attachment = Assert.Single(document.Attachments);
        Assert.Equal("a.txt", attachment.Name);
        Assert.Throws<PdfPasswordException>(() => attachment.Read(TestContext.Current.CancellationToken));
    }

    private static PdfDocument Open(string catalog, params string[] objects) =>
        PdfDocument.Open(PdfFiles.Write([$"<</Type/Catalog/Pages 2 0 R{catalog}>>", PdfFiles.Pages, PdfFiles.Page, .. objects]));
}
