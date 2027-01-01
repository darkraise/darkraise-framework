using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Pdf;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfFormTests
{
    private const string Widget = "/Type/Annot/Subtype/Widget";

    // A group with a name and a colour, boxes, lists, and a field that only the page knows.
    [Theory]
    [InlineData("/")]
    [InlineData("(")]
    public void A_long_text_that_many_entries_have_is_bounded(string start)
    {
        string text = start + new string('a', 20_000) + (start == "(" ? ")" : ""),
            entries = string.Concat(Enumerable.Repeat("6 0 R ", 2_000));
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R]>>>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            "<</T(a)/FT/Ch/Opt 5 0 R>>",
            $"[{entries}]",
            text
        );
        using PdfDocument document = PdfDocument.Open(
            file,
            new PdfOpenOptions { Limits = new PdfLimits { MaxStructureBytes = 1 << 22 } }
        );

        Assert.Throws<LimitExceededException>(() => document.GetForm());
    }

    private static readonly byte[] s_form = PdfFiles.Write(
        "<</Type/Catalog/Pages 2 0 R/AcroForm<</DA(/Helv 12 Tf 0 g)/DR<</Font<</Helv 4 0 R>>>>/Fields[5 0 R 8 0 R 9 0 R 12 0 R 13 0 R 14 0 R]>>>>",
        PdfFiles.Pages,
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Annots[6 0 R 7 0 R 8 0 R 10 0 R 11 0 R 12 0 R 13 0 R 14 0 R 15 0 R<</Subtype/Text/Rect[150 0 159 9]>>]>>",
        "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>",
        "<</T(person)/FT/Tx/DA(/Helv 10 Tf 1 0 0 rg)/Kids[6 0 R 7 0 R]>>",
        $"<<{Widget}/T(name)/Parent 5 0 R/TU(Your name)/V(Ann)/RV(<b>Ann</b>)/Ff 2/Rect[10 170 110 190]/MK<</BC[0 0 1]/BG[0.9]>>>>",
        $"<<{Widget}/T(notes)/Parent 5 0 R/Ff 4096/Rect[10 110 70 165]>>",
        $"<<{Widget}/T(agree)/FT/Btn/Rect[120 170 140 190]/AS/Off/V/Off/AP<</N<</Yep 16 0 R/Off 17 0 R>>>>>>",
        "<</T(size)/FT/Btn/Ff 49152/V/S/Kids[10 0 R 11 0 R]>>",
        $"<<{Widget}/Parent 9 0 R/Rect[120 140 135 155]/AS/S/AP<</N<</S 16 0 R/Off 17 0 R>>>>>>",
        $"<<{Widget}/Parent 9 0 R/Rect[140 140 155 155]/AS/Off/AP<</N<</L 16 0 R/Off 17 0 R>>>>>>",
        $"<<{Widget}/T(color)/FT/Ch/Ff 131072/Opt[[(r)(Red)][(g)(Green)]]/V(r)/Rect[10 80 70 100]>>",
        $"<<{Widget}/T(parts)/FT/Ch/Ff 2097152/Opt[(One)(Two)(Three)]/V[(One)(Three)]/I[0 2]/Rect[80 60 140 110]>>",
        $"<<{Widget}/T(code)/FT/Tx/Ff 16777216/MaxLen 4/Rect[10 40 70 60]>>",
        $"<<{Widget}/T(lost)/FT/Tx/Rect[10 10 70 30]>>",
        PdfFiles.Stream("/Type/XObject/Subtype/Form/BBox[0 0 10 10]", "1 0 0 rg 0 0 10 10 re f"),
        PdfFiles.Stream("/Type/XObject/Subtype/Form/BBox[0 0 10 10]", "0 0 1 rg 4 4 2 2 re f")
    );

    [Fact]
    public void Fields_say_what_they_are()
    {
        using PdfDocument document = PdfDocument.Open(s_form);
        PdfForm form = document.GetForm()!;

        Assert.Same(form, document.GetForm());
        Assert.False(form.HasXfa);
        Assert.Equal(
            ["person.name", "person.notes", "agree", "size", "color", "parts", "code", "lost"],
            form.Fields.Select(field => field.Name)
        );
        PdfField name = Get(form, "person.name");
        Assert.Equal((PdfFieldKind.Text, "Ann", "Your name"), (name.Kind, name.Value, name.Label));
        Assert.True(name.IsRequired);
        Assert.False(name.IsReadOnly || name.IsMultiline || name.IsPassword);
        Assert.Equal((0, (string?)null), (Assert.Single(name.Places).PageIndex, name.Places[0].State));
        Assert.True(Get(form, "person.notes").IsMultiline);
        Assert.Equal((PdfFieldKind.CheckBox, ""), (Get(form, "agree").Kind, Get(form, "agree").Value));
        PdfField size = Get(form, "size");
        Assert.Equal((PdfFieldKind.RadioButtons, "S"), (size.Kind, size.Value));
        Assert.Equal(["S", "L"], size.Places.Select(place => place.State));
        Assert.Equal(PdfFieldKind.DropDown, Get(form, "color").Kind);
        Assert.Equal([new("r", "Red"), new("g", "Green")], Get(form, "color").Options);
        Assert.True(Get(form, "parts").TakesSeveral);
        Assert.Equal(["One", "Three"], Get(form, "parts").Values);
        Assert.Equal(4, Get(form, "code").MaxLength);
    }

    [Fact]
    public void A_document_without_fields_has_no_form()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create());

        Assert.Null(document.GetForm());
    }

    [Fact]
    public void Filled_fields_are_read_and_seen()
    {
        byte[] written = PdfWritten.Append("form-filled", s_form, Fill);

        using PdfDocument document = PdfDocument.Open(written);
        PdfForm form = document.GetForm()!;
        Assert.Equal(
            ["Bob (Jr.)", "one two three four five", "Yep", "L", "g", "Two", "A7", "é"],
            form.Fields.Select(field => field.Value)
        );
        Assert.Equal(["Two", "Three"], Get(form, "parts").Values);
        PdfDictionary name = Get(form, "person.name").Nodes[0].Dictionary;
        Assert.Null(name.GetWritten("RV"));
        Assert.Equal(
            [1, 2],
            Get(form, "parts").Nodes[0].Dictionary.GetArray("I")!.Items.Select(item => ((PdfNumber)item).ToInt32())
        );
        Assert.Equal(["Off", "L"], Get(form, "size").Widgets.Select(widget => widget.Dictionary.GetName("AS")));

        using PixelBuffer picture = PdfWritten.Render(written);
        // The box that is ticked, the button that is on, and the one that is not any more.
        Assert.Equal((255, 0, 0), ReadPixel(picture, 122, 12));
        Assert.Equal((255, 0, 0), ReadPixel(picture, 142, 47));
        Assert.Equal((255, 255, 255), ReadPixel(picture, 122, 47));
        // The frame, the background, and the chosen entries.
        Assert.Equal((0, 0, 255), ReadPixel(picture, 60, 10));
        Assert.Equal((230, 230, 230), ReadPixel(picture, 105, 20));
        Assert.True(CountInk(picture, 12, 12, 60, 17) > 50);
        Assert.True(CountInk(picture, 12, 142, 28, 16) > 10);
    }

    [Fact]
    public void A_flat_form_looks_the_same_and_is_none()
    {
        byte[] filled = PdfWritten.Append("form-filled-2", s_form, Fill),
            flat = PdfWritten.Append(
                "form-flat",
                s_form,
                (writer, document) =>
                {
                    Fill(writer, document);
                    writer.FlattenForm();
                }
            );

        using PdfDocument document = PdfDocument.Open(flat);
        Assert.Null(document.GetForm());
        Assert.Null(document.File.Root.GetWritten("AcroForm"));
        Assert.Equal("Text", document.Pages[0].Dictionary.GetArray("Annots")!.GetDictionary(0)!.GetName("Subtype"));
        Assert.Contains("Bob (Jr.)", document.Pages[0].GetText().Text, StringComparison.Ordinal);
        AssertSame(filled, flat);
    }

    [Fact]
    public void Copied_pages_can_be_made_flat()
    {
        byte[] filled = PdfWritten.Append("form-filled-3", s_form, Fill);
        using PdfDocument source = PdfDocument.Open(filled);

        byte[] flat = PdfWritten.Write(
            "form-copied-flat",
            writer =>
            {
                writer.AddPages(source.Pages);
                writer.FlattenForm();
            }
        );

        using PdfDocument document = PdfDocument.Open(flat);
        Assert.Null(document.GetForm());
        AssertSame(filled, flat);
    }

    [Fact]
    public void Text_without_a_look_is_drawn_when_a_form_is_made_flat()
    {
        byte[] flat = PdfWritten.Append("form-flat-plain", s_form, (writer, _) => writer.FlattenForm());

        string text = Assert.Single(PdfWritten.ReadTexts(flat));
        Assert.Contains("Ann", text, StringComparison.Ordinal);
        Assert.Contains("Red", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_font_writes_what_the_field_s_own_has_not()
    {
        const string Text = "Привет";
        var refused = Assert.Throws<InvalidOperationException>(() =>
            PdfWritten.Append(
                "form-refused",
                s_form,
                (writer, document) => writer.SetField(Get(document.GetForm()!, "lost"), Text)
            )
        );
        Assert.Contains("lost", refused.Message, StringComparison.Ordinal);

        byte[] written = PdfWritten.Append(
            "form-font",
            s_form,
            (writer, document) =>
            {
                writer.FieldFont = PdfWritten.Load();
                writer.SetField(Get(document.GetForm()!, "lost"), Text);
                writer.FlattenForm();
            }
        );

        Assert.Contains(Text, Assert.Single(PdfWritten.ReadTexts(written)), StringComparison.Ordinal);
    }

    [Fact]
    public void Values_a_field_does_not_take_are_refused()
    {
        using PdfDocument document = PdfDocument.Open(s_form),
            other = PdfDocument.Open(s_form);
        PdfForm form = document.GetForm()!;
        using var writer = PdfWriter.Append(document, new MemoryStream());

        Assert.Throws<ArgumentException>(() => writer.SetField(Get(form, "code"), "12345"));
        Assert.Throws<ArgumentException>(() => writer.SetField(Get(form, "color"), "Red"));
        Assert.Throws<ArgumentException>(() => writer.SetField(Get(form, "size"), "M"));
        Assert.Throws<ArgumentException>(() => writer.SetField(Get(form, "color"), ["r", "g"]));
        Assert.Throws<ArgumentException>(() => writer.SetField(Get(form, "color"), true));
        Assert.Throws<ArgumentException>(() => writer.SetField(Get(other.GetForm()!, "code"), "1"));
    }

    [Fact]
    public void Fields_that_cannot_be_changed_are_refused()
    {
        // One is written inside the page, and one is the page.
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[3 0 R]>>>>",
            PdfFiles.Pages,
            $"<</Type/Page/Parent 2 0 R/T(page)/FT/Tx/Annots[<<{Widget}/T(part)/FT/Tx/Rect[0 0 9 9]>>]>>"
        );
        using PdfDocument document = PdfDocument.Open(file);
        PdfForm form = document.GetForm()!;
        using var writer = PdfWriter.Append(document, new MemoryStream());

        Assert.Equal(["page", "part"], form.Fields.Select(field => field.Name));
        Assert.Throws<MalformedFileException>(() => writer.SetField(form.Fields[0], "1"));
        Assert.Throws<MalformedFileException>(() => writer.SetField(form.Fields[1], "1"));
    }

    [Fact]
    public void Fields_inside_themselves_are_read_once()
    {
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R 4 0 R]>>>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            "<</T(a)/Parent 5 0 R/Kids[5 0 R]>>",
            "<</T(b)/Parent 4 0 R/FT/Tx/Kids[4 0 R 5 0 R]>>"
        );
        using PdfDocument document = PdfDocument.Open(file);

        Assert.True(document.GetForm()!.Fields.Count <= 1);
    }

    private static void Fill(PdfWriter writer, PdfDocument document)
    {
        PdfForm form = document.GetForm()!;
        writer.SetField(Get(form, "person.name"), "Bob (Jr.)");
        writer.SetField(Get(form, "person.notes"), "one two three four five");
        writer.SetField(Get(form, "agree"), true);
        writer.SetField(Get(form, "size"), "L");
        writer.SetField(Get(form, "color"), "g");
        writer.SetField(Get(form, "parts"), ["Two", "Three"]);
        writer.SetField(Get(form, "code"), "A7");
        writer.SetField(Get(form, "lost"), "é");
    }

    private static PdfField Get(PdfForm form, string name) =>
        form.TryGetField(name, out PdfField? field) ? field : throw new InvalidOperationException(name);

    private static void AssertSame(byte[] first, byte[] second)
    {
        using PixelBuffer one = PdfWritten.Render(first, scale: 2),
            other = PdfWritten.Render(second, scale: 2);
        for (int y = 0; y < one.Height; y++)
            Assert.True(one.GetRow(0, y).SequenceEqual(other.GetRow(0, y)), $"Row {y} is another.");
    }

    private static (int, int, int) ReadPixel(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(x * 4, 4);
        return (pixel[0], pixel[1], pixel[2]);
    }

    private static int CountInk(PixelBuffer picture, int left, int top, int width, int height)
    {
        int count = 0;
        for (int y = top; y < top + height; y++)
        {
            for (int x = left; x < left + width; x++)
            {
                (int red, int green, int blue) = ReadPixel(picture, x, y);
                count += Math.Min(green, blue) < 150 || red < 150 ? 1 : 0;
            }
        }

        return count;
    }
}
