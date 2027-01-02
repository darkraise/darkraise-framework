using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Writing;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfAnnotationTests
{
    private static readonly byte[] s_turned = PdfFiles.Write(
        PdfFiles.Catalog,
        PdfFiles.Pages,
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Rotate 90/Contents 4 0 R>>",
        PdfFiles.Stream("", "0 0 0 rg 0 0 5 5 re f")
    );

    [Fact]
    public void Notes_marks_and_links_are_read()
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Annots[4 0 R 5 0 R 6 0 R 7 0 R 8 0 R 9 0 R]>>",
            "<</Subtype/Highlight/Rect[10 20 90 60]/QuadPoints[10 60 90 60 10 45 90 45 10 35 50 35 10 20 50 20]/C[1 .5 0]/CA .5"
                + "/Contents(why)/T(Ann)/Subj(What)/M(D:20261227100000Z)>>",
            "<</Subtype/Text/Rect[0 0 9 9]/IRT 4 0 R/F 2/C[0 0 0 1]/Contents(because)>>",
            "<</Subtype/Link/Rect[0 0 9 9]/Dest[3 0 R/Fit]>>",
            "<</Subtype/Link/Rect[0 0 9 9]/A<</S/URI/URI(http://a)>>>>",
            "<</Subtype/Widget/Rect[0 0 9 9]>>",
            "<</Subtype/Hologram/Rect[0 0 9 9]>>"
        );
        using PdfDocument document = PdfDocument.Open(file);

        IReadOnlyList<PdfAnnotation> all = document.Pages[0].GetAnnotations();

        Assert.Equal(
            [
                PdfAnnotationKind.Highlight,
                PdfAnnotationKind.Text,
                PdfAnnotationKind.Link,
                PdfAnnotationKind.Link,
                PdfAnnotationKind.Other,
            ],
            all.Select(one => one.Kind)
        );
        PdfAnnotation mark = all[0];
        Assert.Equal(
            ("why", "Ann", "What", new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero), new ColorRgba(255, 128, 0, 255)),
            (mark.Text, mark.Author, mark.Subject, mark.Time, mark.Color)
        );
        Assert.Equal((0.5, false, new PdfRectangle(10, 20, 90, 60)), (mark.Opacity, mark.IsHidden, mark.Area));
        Assert.Equal([new PdfRectangle(10, 45, 90, 60), new PdfRectangle(10, 20, 50, 35)], mark.MarkedAreas);
        Assert.Equal((mark, true, new ColorRgba(0, 0, 0, 255)), (all[1].AnswerTo, all[1].IsHidden, all[1].Color));
        Assert.Equal((0, "http://a", "Hologram"), (all[2].Destination?.PageIndex, all[3].Address, all[4].KindName));
    }

    public static TheoryData<PdfAnnotationKind> Kinds =>
        [
            PdfAnnotationKind.Text,
            PdfAnnotationKind.Highlight,
            PdfAnnotationKind.Underline,
            PdfAnnotationKind.Squiggly,
            PdfAnnotationKind.StrikeOut,
            PdfAnnotationKind.Square,
            PdfAnnotationKind.Circle,
            PdfAnnotationKind.Ink,
            PdfAnnotationKind.Stamp,
            PdfAnnotationKind.FreeText,
        ];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_note_is_seen_where_it_was_put_and_read_again(PdfAnnotationKind kind)
    {
        var markup = new PdfMarkup
        {
            Kind = kind,
            Areas = [new RectD(20, 100, 60, 40)],
            Strokes =
            [
                [new PointD(22, 102), new PointD(50, 138), new PointD(78, 102)],
                [new PointD(50, 120)],
            ],
            Text = "Näher",
            Author = "Ann",
            Subject = "What",
            Time = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(7)),
            Color = new ColorRgba(255, 0, 0, 255),
            Opacity = 0.5,
            LineWidth = 4,
            Draw = kind is PdfAnnotationKind.Stamp or PdfAnnotationKind.FreeText
                ? page =>
                    page.Fill(
                        GraphicsPath.Ellipse(new RectD(0, 0, page.Width, page.Height)),
                        new SolidPaint(new ColorRgba(255, 0, 0, 255))
                    )
                : null,
        };

        byte[] file = PdfWritten.Append(
            $"note-{kind}",
            s_turned,
            (writer, document) => writer.DrawOn(document.Pages[0]).AddAnnotation(markup)
        );

        using PdfDocument document = PdfDocument.Open(file);
        PdfAnnotation note = Assert.Single(document.Pages[0].GetAnnotations());
        Assert.Equal(
            (kind, "Näher", "Ann", "What", markup.Time, markup.Color, 0.5),
            (note.Kind, note.Text, note.Author, note.Subject, note.Time, note.Color, note.Opacity)
        );
        using PixelBuffer picture = document.Pages[0].Render();
        (int left, int top, int right, int bottom) = FindRed(picture);
        // The page is shown turned, and the note stands upright on it.
        Assert.InRange(left, 20, 24);
        Assert.InRange(right, 74, 80);
        Assert.InRange(
            top,
            kind is PdfAnnotationKind.Underline or PdfAnnotationKind.Squiggly or PdfAnnotationKind.StrikeOut ? 115 : 100,
            137
        );
        Assert.InRange(bottom, 118, 140);
        if (kind is PdfAnnotationKind.Highlight or PdfAnnotationKind.Underline)
            Assert.Equal([new PdfRectangle(100, 20, 140, 80)], note.MarkedAreas);
    }

    [Fact]
    public void Notes_alone_leave_what_a_page_shows()
    {
        byte[] file = PdfWritten.Append(
            "note-alone",
            s_turned,
            (writer, document) =>
                writer
                    .DrawOn(document.Pages[0])
                    .AddAnnotation(new PdfMarkup { Kind = PdfAnnotationKind.Text, Areas = [new RectD(5, 5, 0, 0)] })
        );

        using PdfDocument before = PdfDocument.Open(s_turned),
            after = PdfDocument.Open(file);
        Assert.Equal(
            ((Darkraise.Pdf.Objects.PdfReference)before.Pages[0].Dictionary.GetWritten("Contents")!).Number,
            (after.Pages[0].Dictionary.GetWritten("Contents") as Darkraise.Pdf.Objects.PdfReference)?.Number
        );
        Assert.Equal((20, 20), (after.Pages[0].GetAnnotations()[0].Area.Width, after.Pages[0].GetAnnotations()[0].Area.Height));
    }

    [Fact]
    public void A_note_goes_with_its_window_and_answers()
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Annots[4 0 R 5 0 R 6 0 R 7 0 R 8 0 R]>>",
            "<</Subtype/Text/Rect[0 0 9 9]/Popup 5 0 R>>",
            "<</Subtype/Popup/Rect[0 0 9 9]/Parent 4 0 R>>",
            "<</Subtype/Text/Rect[0 0 9 9]/IRT 4 0 R>>",
            "<</Subtype/Text/Rect[0 0 9 9]/IRT 6 0 R>>",
            "<</Subtype/Text/Rect[0 0 9 9]/Contents(stays)>>"
        );

        byte[] changed = PdfWritten.Append(
            "note-removed",
            file,
            (writer, document) =>
            {
                writer.RemoveAnnotation(document.Pages[0].GetAnnotations()[0]);
                writer.DrawOn(document.Pages[0]).AddLink(new RectD(0, 0, 9, 9), "http://a");
            }
        );

        using PdfDocument document = PdfDocument.Open(changed);
        Assert.Equal(["stays", ""], document.Pages[0].GetAnnotations().Select(one => one.Text));
        Assert.Equal(2, document.Pages[0].Dictionary.GetArray("Annots")!.Count);
        using PdfDocument other = PdfDocument.Open(file);
        Assert.Throws<ArgumentException>(() =>
            PdfWritten.Append("refused", file, (writer, _) => writer.RemoveAnnotation(other.Pages[0].GetAnnotations()[0]))
        );
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void A_new_object_is_none_that_the_file_misses(int missing)
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            $"<</Type/Pages/Kids[{missing} 0 R 3 0 R]/Count 2>>",
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]>>",
            "null"
        );

        byte[] changed = PdfWritten.Append(
            $"missing-{missing}",
            file,
            (writer, document) => writer.DrawOn(document.Pages[0]).AddLink(new RectD(0, 0, 9, 9), "http://a")
        );

        using PdfDocument document = PdfDocument.Open(changed);
        Assert.Single(document.Pages);
        Assert.Single(document.Pages[0].GetAnnotations());
    }

    [Fact]
    public void What_cannot_be_made_is_refused()
    {
        RectD[] area = [new RectD(0, 0, 9, 9)];
        PdfMarkup[] wrong =
        [
            new() { Kind = PdfAnnotationKind.Link, Areas = area },
            new() { Kind = PdfAnnotationKind.Stamp, Areas = area },
            new() { Kind = PdfAnnotationKind.Square },
            new() { Kind = PdfAnnotationKind.Square, Areas = [area[0], area[0]] },
            new() { Kind = PdfAnnotationKind.Highlight, Areas = [new RectD(0, 0, double.NaN, 9)] },
            new() { Kind = PdfAnnotationKind.Ink },
        ];

        Assert.All(
            wrong,
            markup =>
                Assert.Throws<ArgumentException>(() =>
                    PdfWritten.Write("refused", writer => writer.AddPage(9, 9).AddAnnotation(markup))
                )
        );
    }

    [Fact]
    public void Lists_cannot_be_changed()
    {
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Write(
                "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[5 0 R]>>>>",
                PdfFiles.Pages,
                "<</Type/Page/Parent 2 0 R/Annots[4 0 R 5 0 R]>>",
                "<</Type/Annot/Subtype/Highlight/Rect[0 0 9 9]/QuadPoints[0 9 9 9 0 0 9 0]>>",
                "<</Type/Annot/Subtype/Widget/T(list)/FT/Ch/Rect[0 0 9 9]/V[(a)(b)]/Opt[(a)(b)]>>"
            )
        );
        CancellationToken token = TestContext.Current.CancellationToken;
        IReadOnlyList<PdfAnnotation> notes = document.Pages[0].GetAnnotations(token);
        Darkraise.Pdf.Forms.PdfField field = Assert.Single(document.GetForm(token)!.Fields);

        AssertFixed(document.Pages);
        AssertFixed(notes);
        AssertFixed(notes[0].MarkedAreas);
        AssertFixed(document.GetSignatures(token));
        AssertFixed(document.GetForm(token)!.Fields);
        AssertFixed(field.Values);
        AssertFixed(field.Options);
        AssertFixed(field.Places);

        static void AssertFixed<T>(IReadOnlyList<T> list) => Assert.True(Assert.IsAssignableFrom<IList<T>>(list).IsReadOnly);
    }

    private static (int Left, int Top, int Right, int Bottom) FindRed(PixelBuffer picture)
    {
        (int left, int top, int right, int bottom) = (int.MaxValue, int.MaxValue, -1, -1);
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < picture.Width; x++)
            {
                if (row[x * 4] <= row[(x * 4) + 1] + 40)
                    continue;
                (left, top) = (Math.Min(left, x), Math.Min(top, y));
                (right, bottom) = (Math.Max(right, x), Math.Max(bottom, y));
            }
        }

        return (left, top, right, bottom);
    }
}
