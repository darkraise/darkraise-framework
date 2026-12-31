using System.Text;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfPageOperationTests
{
    private static readonly SolidPaint s_black = new(new ColorRgba(0, 0, 0, 255));

    // Pages of 200 by 100 points in two nodes, of which the second turns its pages.
    private static readonly byte[] s_tree = PdfFiles.Write(
        PdfFiles.Catalog,
        "<</Type/Pages/Count 3/Kids[3 0 R 4 0 R]/MediaBox[0 0 200 100]/Resources<</Font<</F 5 0 R>>>>>>",
        "<</Type/Page/Parent 2 0 R/Contents 6 0 R/Annots[9 0 R 10 0 R 11 0 R<</Subtype/Link/Rect[0 0 9 9]/A<</S/URI/URI(http://a)>>>>]>>",
        "<</Type/Pages/Parent 2 0 R/Count 2/Rotate 90/CropBox[0 0 100 100]/Kids[12 0 R 13 0 R]>>",
        "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>",
        PdfFiles.Stream("", "BT/F 20 Tf 10 40 Td(one)Tj ET"),
        PdfFiles.Stream("", "BT/F 20 Tf 10 40 Td(two)Tj ET"),
        PdfFiles.Stream("", "BT/F 20 Tf 10 40 Td(three)Tj ET"),
        "<</Subtype/Link/Rect[0 0 9 9]/P 3 0 R/Dest[12 0 R/Fit]>>",
        "<</Subtype/Link/Rect[0 0 9 9]/A<</S/GoTo/D[2/XYZ 1 2 0]>>>>",
        "<</Subtype/Text/Rect[0 0 9 9]/Contents(note)/StructParent 1>>",
        "<</Type/Page/Parent 4 0 R/Contents 7 0 R/StructParents 0>>",
        "<</Type/Page/Parent 4 0 R/Contents 8 0 R>>"
    );

    [Fact]
    public void Pages_are_moved_taken_out_and_turned()
    {
        byte[] written = PdfWritten.Append(
            "arranged",
            s_tree,
            (writer, _) =>
            {
                writer.MovePage(2, 0);
                writer.TurnPage(0, -90);
                writer.TurnPage(1, 450);
                writer.RemovePage(2);
                writer.AddPage(50, 60).Dispose();
                writer.TurnPage(2, 180);
                writer.Bookmarks.Add(new PdfBookmark("One", 1, 10));
            }
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(["three", "one", ""], ReadTexts(document));
        Assert.Equal([0, 90, 180], document.Pages.Select(page => page.Rotation));
        Assert.Equal([(100, 100), (100, 200), (50, 60)], document.Pages.Select(page => (page.Width, page.Height)));
        PdfDestination place = Assert.Single(document.GetOutline()).Destination!.Value;
        Assert.Equal((1, 10, 0), (place.PageIndex, place.Left, place.Top));
    }

    [Fact]
    public void A_turned_page_alone_keeps_the_tree()
    {
        byte[] written = PdfWritten.Append("turned", s_tree, (writer, _) => writer.TurnPage(1, 90));

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal([0, 180, 90], document.Pages.Select(page => page.Rotation));
        Assert.Equal(2, document.File.Root.GetDictionary("Pages")!.GetArray("Kids")!.Count);
    }

    [Fact]
    public void Copied_pages_bring_what_they_show_and_the_links_among_them()
    {
        using PdfDocument source = PdfDocument.Open(s_tree);
        byte[] written = PdfWritten.Write(
            "copied",
            writer =>
            {
                writer.AddPages([source.Pages[0], source.Pages[1]]);
                using PdfPageWriter page = writer.AddPage(source.Pages[0]);
                page.DrawText("over", PdfWritten.Load(), 20, new PointD(100, 60), s_black);
            }
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(["one", "two", "one over"], ReadTexts(document));
        Assert.Equal((90, 100), (document.Pages[1].Rotation, document.Pages[1].CropBox.Right));
        Assert.DoesNotContain("three", Encoding.Latin1.GetString(written), StringComparison.Ordinal);
        Assert.Null(document.Pages[1].Dictionary.GetWritten("StructParents"));
        PdfArray notes = document.Pages[0].Dictionary.GetArray("Annots")!,
            again = document.Pages[2].Dictionary.GetArray("Annots")!;
        // The link to the third page is gone.
        Assert.Equal((3, 3), (notes.Count, again.Count));
        Assert.Same(document.Pages[1].Dictionary, notes.GetDictionary(0)!.GetArray("Dest")![0]);
        Assert.Equal("Text", notes.GetDictionary(1)!.GetName("Subtype"));
        Assert.Null(notes.GetDictionary(1)!.GetWritten("StructParent"));
        Assert.Equal("URI", notes.GetDictionary(2)!.GetDictionary("A")!.GetName("S"));
        Assert.Same(document.Pages[2].Dictionary, again.GetDictionary(0)!["P"]);
        Assert.NotEqual(((PdfReference)notes.Items[0]).Number, ((PdfReference)again.Items[0]).Number);
    }

    [Fact]
    public void A_place_inside_itself_leads_nowhere_twice()
    {
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/Dests<</a[3 0 R/XYZ<</Dest/a>>1 2 3 4 5 6 7]>>>>",
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/Annots[<</Subtype/Link/Rect[0 0 9 9]/Dest/a>>]>>"
        );
        using PdfDocument source = PdfDocument.Open(file);

        byte[] written = PdfWritten.Write("itself", writer => writer.AddPages(source.Pages));

        using PdfDocument document = PdfDocument.Open(written);
        PdfArray place = document.Pages[0].Dictionary.GetArray("Annots")!.GetDictionary(0)!.GetArray("Dest")!;
        Assert.Equal(6, place.Count);
        Assert.Same(document.Pages[0].Dictionary, place[0]);
    }

    [Fact]
    public void A_page_of_the_file_itself_is_added_a_second_time()
    {
        byte[] written = PdfWritten.Append(
            "second",
            s_tree,
            (writer, document) =>
            {
                writer.AddPage(document.Pages[2]).DrawText("new", PdfWritten.Load(), 20, new PointD(5, 20), s_black);
                writer.MovePage(3, 0);
            }
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(4, document.Pages.Count);
        Assert.Contains("new", ReadTexts(document)[0], StringComparison.Ordinal);
        Assert.Equal(["one", "two", "three"], ReadTexts(document)[1..]);
        Assert.Equal(90, document.Pages[0].Rotation);
    }

    [Fact]
    public void Fields_come_with_their_pages()
    {
        byte[] form = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</DA(/F 9 Tf)/DR<</Font<</F 10 0 R>>>>/Fields[5 0 R 8 0 R 9 0 R]>>>>",
            "<</Type/Pages/Count 2/Kids[3 0 R 4 0 R]/MediaBox[0 0 200 100]>>",
            "<</Type/Page/Parent 2 0 R/Annots[6 0 R 8 0 R]>>",
            "<</Type/Page/Parent 2 0 R/Annots[7 0 R 9 0 R]>>",
            "<</T(name)/FT/Tx/V(said)/Kids[6 0 R 7 0 R]>>",
            "<</Subtype/Widget/Rect[0 0 50 20]/Parent 5 0 R/P 3 0 R>>",
            "<</Subtype/Widget/Rect[0 0 50 20]/Parent 5 0 R/P 4 0 R>>",
            "<</Subtype/Widget/Rect[0 50 50 70]/T(signed)/FT/Sig/V<</Type/Sig>>>>",
            "<</Subtype/Widget/Rect[0 50 50 70]/T(other)/FT/Tx/V(secret)>>",
            "<</Type/Font/Subtype/Type1/BaseFont/Courier>>"
        );
        using PdfDocument first = PdfDocument.Open(form),
            second = PdfDocument.Open(form);

        byte[] written = PdfWritten.Write("fields", writer => writer.AddPages([first.Pages[0], second.Pages[0]]));

        using PdfDocument document = PdfDocument.Open(written);
        PdfDictionary merged = document.File.Root.GetDictionary("AcroForm")!;
        PdfArray fields = merged.GetArray("Fields")!;
        PdfDictionary[] all = [.. Enumerable.Range(0, fields.Count).Select(i => fields.GetDictionary(i)!)];
        Assert.Equal(
            ["name", "signed", "name-2", "signed-2"],
            all.Select(field => Encoding.Latin1.GetString(((PdfString)field["T"]).Bytes))
        );
        Assert.Same(document.Pages[0].Dictionary.GetArray("Annots")![0], Assert.Single(all[0].GetArray("Kids")!.Items).Resolved);
        Assert.Same(document.Pages[0].Dictionary, all[0].GetArray("Kids")!.GetDictionary(0)!["P"]);
        Assert.Equal("/F 9 Tf", Encoding.Latin1.GetString(((PdfString)all[2]["DA"]).Bytes));
        Assert.Null(all[1].GetWritten("V"));
        Assert.Equal("Courier", merged.GetDictionary("DR")!.GetDictionary("Font")!.GetDictionary("F")!.GetName("BaseFont"));
        Assert.DoesNotContain("secret", Encoding.Latin1.GetString(written), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/OFF[5 0 R]")]
    [InlineData("/BaseState/OFF/ON[6 0 R]")]
    public void Hidden_layers_stay_hidden(string settings)
    {
        byte[] layers = PdfFiles.Write(
            $"<</Type/Catalog/Pages 2 0 R/OCProperties<</OCGs[5 0 R 6 0 R 7 0 R]/D<<{settings}>>>>>>",
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/Contents 4 0 R/Resources<</Properties<</A 5 0 R/B 6 0 R>>>>>>",
            PdfFiles.Stream("", "/OC/A BDC 1 0 0 rg 0 0 50 50 re f EMC/OC/B BDC 0 0 1 rg 50 0 50 50 re f EMC"),
            "<</Type/OCG/Name(a)>>",
            "<</Type/OCG/Name(b)>>",
            "<</Type/OCG/Name(unused)>>"
        );
        using PdfDocument source = PdfDocument.Open(layers);

        byte[] written = PdfWritten.Write("layers", writer => writer.AddPages(source.Pages));

        using PixelBuffer before = source.Pages[0].Render(),
            after = PdfWritten.Render(written);
        Assert.True(before.GetRow(0, 90).SequenceEqual(after.GetRow(0, 90)));
        Assert.Equal(
            [255, 255, 255, 255, 0, 0, 255, 255],
            [.. after.GetRow(0, 90)[..4], .. after.GetRow(0, 90).Slice(4 * 60, 4)]
        );
        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(2, document.File.Root.GetDictionary("OCProperties")!.GetArray("OCGs")!.Count);
    }

    [Theory]
    [InlineData("<</Kids[<</Type/Page/Contents 3 0 R>>]/MediaBox[0 0 200 100]>>")]
    [InlineData("<</Type/Page/Contents 3 0 R/MediaBox[0 0 200 100]>>")]
    public void Pages_written_inside_other_objects_stay(string pages)
    {
        byte[] file = PdfFiles.Write(
            $"<</Type/Catalog/Pages {pages}>>",
            "null",
            PdfFiles.Stream("", "BT/F 20 Tf 10 40 Td(old)Tj ET")
        );

        byte[] written = PdfWritten.Append(
            "inside",
            file,
            (writer, document) =>
            {
                writer.DrawOn(document.Pages[0]).DrawText("drawn", PdfWritten.Load(), 20, new PointD(100, 60), s_black);
                writer.AddPage(100, 100).Dispose();
            }
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(2, document.Pages.Count);
        Assert.Contains("drawn", ReadTexts(document)[0], StringComparison.Ordinal);
        Assert.Equal(200, document.Pages[0].Width);
    }

    [Fact]
    public void Pages_that_are_not_there_are_refused()
    {
        using PdfDocument document = PdfDocument.Open(s_tree);
        using var writer = PdfWriter.Append(document, new MemoryStream());

        Assert.Throws<ArgumentOutOfRangeException>(() => writer.MovePage(0, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.RemovePage(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.TurnPage(0, 45));
        writer.RemovePage(0);
        Assert.Throws<InvalidOperationException>(() => writer.DrawOn(document.Pages[0]));
    }

    private static string[] ReadTexts(PdfDocument document)
    {
        Assert.False(document.IsRepaired);
        return
        [
            .. document.Pages.Select(page =>
                string.Join(' ', page.GetText().Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            ),
        ];
    }
}
