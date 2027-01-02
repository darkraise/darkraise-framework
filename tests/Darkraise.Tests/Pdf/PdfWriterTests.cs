using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfWriterTests
{
    private static readonly SolidPaint s_black = new(new ColorRgba(0, 0, 0, 255));

    [Fact]
    public void Values_are_read_as_they_were_written()
    {
        PdfDictionary value = Values.Dictionary(
            ("Name with (#) and \u00E9", Values.Name("")),
            ("Text", new PdfString("a(b)\\c\r\nd\0\u00FF"u8.ToArray(), false)),
            ("Hex", new PdfString([0, 1, 254], true)),
            ("Numbers", Values.Numbers(0, -1, 0.5, 1e-7, 123456789.25, -0.000000000001)),
            ("Rest", Values.Array(PdfNull.Instance, PdfBoolean.True, PdfBoolean.False, PdfDictionary.Empty))
        );

        string written = Encoding.Latin1.GetString(new SyntaxWriter().Value(value).Written.Span);
        using var file = PdfFile.Open(
            ByteSource.FromMemory(PdfFiles.Create(written)),
            "",
            PdfLimits.Default,
            CancellationToken.None
        );
        var read = Assert.IsType<PdfDictionary>(file.Load(4));

        Assert.Equal("", read.GetName("Name with (#) and \u00E9"));
        Assert.Equal("a(b)\\c\r\nd\0\u00FF"u8, ((PdfString)read["Text"]).Bytes);
        Assert.Equal([0, 1, 254], ((PdfString)read["Hex"]).Bytes.ToArray());
        Assert.Equal(
            [0, -1, 0.5, 1e-7, 123456789.25, 0],
            read.GetArray("Numbers")!.Items.Select(number => ((PdfNumber)number).Value)
        );
        Assert.Equal(4, read.GetArray("Rest")!.Count);
    }

    [Theory]
    [InlineData(true, CompressionLevel.Optimal)]
    [InlineData(false, CompressionLevel.Optimal)]
    [InlineData(false, CompressionLevel.NoCompression)]
    [InlineData(true, CompressionLevel.NoCompression)]
    public void A_file_has_its_pages_and_the_same_bytes_each_time(bool packs, CompressionLevel compression)
    {
        var options = new PdfWriterOptions
        {
            UsesObjectStreams = packs,
            Compression = compression,
            Title = "Gr\u00FC\u00DFe",
            Author = "Someone",
            Created = new DateTimeOffset(2026, 12, 27, 6, 30, 0, TimeSpan.FromHours(7)),
            Language = "en-GB",
        };

        byte[] first = PdfWritten.Write($"plain-{packs}-{compression}", WritePages, options);

        Assert.Equal(first, PdfWritten.Write("again", WritePages, options));
        Assert.Equal(Enumerable.Range(1, 150).Select(i => $"Page {i}"), PdfWritten.ReadTexts(first).Select(text => text.Trim()));
        using PdfDocument document = PdfDocument.Open(first);
        PdfDictionary info = document.File.Trailer.GetDictionary("Info")!;
        Assert.Equal("Gr\u00FC\u00DFe", TextString.Read(((PdfString)info["Title"]).Bytes, document.File.Structure));
        Assert.Equal("D:20261227063000+07'00'", Encoding.ASCII.GetString(((PdfString)info["CreationDate"]).Bytes));
        Assert.Equal((300, 200), (document.Pages[0].Width, document.Pages[0].Height));

        static void WritePages(PdfWriter writer)
        {
            var font = PdfWritten.Load();
            for (int i = 1; i <= 150; i++)
            {
                using PdfPageWriter page = writer.AddPage(300, 200);
                page.DrawText(string.Create(CultureInfo.InvariantCulture, $"Page {i}"), font, 12, new PointD(20, 30), s_black);
            }
        }
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("open", "own")]
    [InlineData("none", "")]
    [InlineData("\u00FCber", null)]
    public void An_encrypted_file_opens_with_its_passwords(string user, string? owner)
    {
        byte[] file = PdfWritten.Write(
            $"locked-{user}",
            writer =>
            {
                writer.Attach("notes.txt", "attached"u8.ToArray());
                AddText(writer, "secret");
            },
            new PdfWriterOptions
            {
                Title = "Hidden title",
                UsesObjectStreams = user.Length != 4,
                Encryption = new PdfEncryption
                {
                    UserPassword = user,
                    OwnerPassword = owner,
                    Permissions = PdfPermissions.Print,
                },
            }
        );

        Assert.Equal("secret", PdfWritten.ReadTexts(file, user)[0].Trim());
        Assert.False(file.AsSpan().IndexOf("Hidden"u8) >= 0);
        using (PdfDocument document = PdfDocument.Open(file, new PdfOpenOptions { Password = user }))
        {
            Assert.Equal(PdfPermissions.Print, document.Permissions);
            Assert.Equal("attached"u8, document.GetAttachments()[0].Read().Span);
        }

        if (owner is { Length: > 0 })
        {
            using PdfDocument document = PdfDocument.Open(file, new PdfOpenOptions { Password = owner });
            Assert.Equal(PdfPermissions.All, document.Permissions);
        }

        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file, new PdfOpenOptions { Password = "wrong" }));

        byte[] longer = PdfWritten.Append($"locked-more-{user}", file, (writer, _) => AddText(writer, "more"), password: user);
        Assert.Equal(["secret", "more"], PdfWritten.ReadTexts(longer, user).Select(text => text.Trim()));

        if (user.Length != 4)
            return;
        // The last line leads nowhere, so that the file has to be searched.
        byte[] damaged = [.. file[..file.AsSpan().LastIndexOf("startxref"u8)], .. "startxref\n7\n%%EOF"u8];
        byte[] anew = PdfWritten.Append("locked-anew-" + user, damaged, (writer, _) => AddText(writer, "more"), password: user);
        Assert.Equal(["secret", "more"], PdfWritten.ReadTexts(anew, user).Select(text => text.Trim()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_added_to_a_file_comes_after_its_own_bytes(bool packs)
    {
        byte[] file = PdfWritten.Write(
            "before",
            writer =>
            {
                writer.Attach("one.txt", "1"u8.ToArray());
                writer.Attach("two.txt", "2"u8.ToArray());
                writer.Bookmarks.Add(new PdfBookmark("First", 0));
                AddText(writer, "old");
            },
            new PdfWriterOptions
            {
                UsesObjectStreams = packs,
                Title = "Old",
                Author = "Someone",
            }
        );

        byte[] longer = PdfWritten.Append(
            $"after-{packs}",
            file,
            (writer, document) =>
            {
                using (PdfPageWriter page = writer.DrawOn(document.Pages[0]))
                    page.DrawText("over", PdfWritten.Load(), 20, new PointD(10, 80), s_black);
                AddText(writer, "new");
                writer.Attach("two.txt", "22"u8.ToArray());
                writer.Bookmarks.Add(new PdfBookmark("Second", 1) { Items = { new PdfBookmark("Inside", 0, 40) } });
            },
            new PdfWriterOptions { Title = "New" }
        );

        Assert.True(longer.AsSpan().StartsWith(file));
        Assert.Equal(
            ["old over", "new"],
            PdfWritten
                .ReadTexts(longer)
                .Select(text => string.Join(' ', text.Split((char[])null!, StringSplitOptions.RemoveEmptyEntries)))
        );
        using PdfDocument read = PdfDocument.Open(longer);
        Assert.Equal(
            ["one.txt:1", "two.txt:22"],
            read.GetAttachments().Select(one => $"{one.Name}:{Encoding.ASCII.GetString(one.Read().Span)}")
        );
        IReadOnlyList<PdfOutlineItem> outline = read.GetOutline();
        Assert.Equal(["First", "Second"], outline.Select(item => item.Title));
        Assert.Equal(1, outline[1].Destination!.Value.PageIndex);
        Assert.Equal(60, outline[1].Items[0].Destination!.Value.Top);
        PdfDictionary info = read.File.Trailer.GetDictionary("Info")!;
        Assert.Equal("New", Encoding.ASCII.GetString(((PdfString)info["Title"]).Bytes));
        Assert.Equal("Someone", Encoding.ASCII.GetString(((PdfString)info["Author"]).Bytes));
    }

    [Fact]
    public void A_damaged_file_keeps_a_catalog_that_calls_itself_an_object_stream()
    {
        byte[] damaged = Encoding.ASCII.GetBytes(
            """
            %PDF-1.7
            1 0 obj
            <</Type/ObjStm/N 0/First 0/Pages 2 0 R/Length 0>>
            stream

            endstream
            endobj
            2 0 obj
            <</Type/Pages/Kids[3 0 R]/Count 1/MediaBox[0 0 200 200]>>
            endobj
            3 0 obj
            <</Type/Page/Parent 2 0 R>>
            endobj
            trailer
            <</Root 1 0 R/Size 4>>
            """
        );
        byte[] file = PdfWritten.Append("odd-catalog", damaged, (writer, _) => AddText(writer, "new"));
        using PdfDocument document = PdfDocument.Open(file);
        Assert.False(document.IsRepaired);
        Assert.Equal(2, document.Pages.Count);
    }

    [Fact]
    public void A_damaged_file_is_written_anew()
    {
        byte[] whole = PdfWritten.Write(
            "whole",
            writer => AddText(writer, "kept"),
            new PdfWriterOptions { UsesObjectStreams = false }
        );
        byte[] damaged = whole[..whole.AsSpan().LastIndexOf("xref\n0"u8)];

        byte[] file = PdfWritten.Append("repaired", damaged, (writer, _) => AddText(writer, "new"));

        Assert.Equal(["kept", "new"], PdfWritten.ReadTexts(file).Select(text => text.Trim()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void A_turned_page_is_drawn_on_as_it_is_shown(int turn)
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            "<</Type/Pages/Kids[3 0 R]/Count 1/MediaBox[0 0 200 100]/CropBox[10 10 190 90]>>",
            $"<</Type/Page/Parent 2 0 R/Rotate {turn}/Contents 4 0 R/Resources<</ExtGState<</D9<</ca 0>>>>>>>>",
            // It leaves its own matrix and colours behind.
            PdfFiles.Stream("", "/D9 gs 0.1 0 0 0.1 50 50 cm 1 0 0 rg")
        );

        byte[] drawn = PdfWritten.Append(
            $"turned-{turn}",
            file,
            (writer, document) =>
            {
                using PdfPageWriter page = writer.DrawOn(document.Pages[0]);
                page.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 20, 10)), s_black);
            }
        );

        using PixelBuffer picture = PdfWritten.Render(drawn);
        Assert.Equal(turn % 180 == 0 ? (180, 80) : (80, 180), (picture.Width, picture.Height));
        Assert.Equal(0, picture.GetRow(0, 5)[4 * 10]);
        Assert.Equal(255, picture.GetRow(0, 5)[4 * 25]);
        Assert.Equal(255, picture.GetRow(0, 15)[4 * 10]);
    }

    [Fact]
    public void Pictures_keep_their_pixels()
    {
        using PixelBuffer gray = Fill(PixelFormat.Gray8),
            color = Fill(PixelFormat.Rgb16),
            clear = Fill(PixelFormat.Bgra8),
            ink = Fill(PixelFormat.Cmyk8);
        using var jpeg = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(gray)], jpeg, new JpegEncoderOptions { Quality = 95 }, CancellationToken.None);

        byte[] file = PdfWritten.Write(
            "pictures",
            writer =>
            {
                PdfPicture[] pictures =
                [
                    writer.AddPicture(gray),
                    writer.AddPicture(color),
                    writer.AddPicture(clear),
                    writer.AddPicture(ink),
                    writer.AddJpeg(jpeg.ToArray()),
                ];
                using PdfPageWriter page = writer.AddPage(100, 20);
                for (int i = 0; i < pictures.Length; i++)
                    page.DrawPicture(pictures[i], new RectD(i * 20, 0, 20, 20));
            }
        );

        using PixelBuffer shown = PdfWritten.Render(file);
        using PixelBuffer first = PixelBuffer.Allocate(20, 20, PixelFormat.Rgba8);
        for (int y = 0; y < 20; y++)
        {
            PixelConverter.ConvertRows(gray.Format, gray.GetRow(0, y), 20, first.Format, first.GetRow(0, y), 80, 20, 1);
            Assert.Equal(first.GetRow(0, y), shown.GetRow(0, y)[..80]);
            PixelConverter.ConvertRows(color.Format, color.GetRow(0, y), 120, first.Format, first.GetRow(0, y), 80, 20, 1);
            Assert.Equal(first.GetRow(0, y), shown.GetRow(0, y)[80..160]);
        }

        static PixelBuffer Fill(PixelFormat format)
        {
            PixelBuffer picture = PixelBuffer.Allocate(20, 20, format);
            for (int y = 0; y < 20; y++)
            {
                Span<byte> row = picture.GetRow(0, y);
                for (int i = 0; i < row.Length; i++)
                    row[i] = (byte)((i * 5) + (y * 7));
            }

            return picture;
        }
    }

    [Theory]
    [InlineData("8388607")]
    [InlineData("2147483647")]
    public void Numbers_past_the_limit_do_not_end_the_writing(string number)
    {
        string file = Encoding.Latin1.GetString(PdfFiles.Create("(last)"));
        byte[] far = Encoding.Latin1.GetBytes(
            file.Replace("4 0 obj", number + " 0 obj", StringComparison.Ordinal)
                .Replace("startxref", "none", StringComparison.Ordinal)
        );

        byte[] written = PdfWritten.Append("far-" + number, far, (writer, _) => AddText(writer, "new"));

        Assert.Equal(["", "new"], PdfWritten.ReadTexts(written).Select(text => text.Trim()));
    }

    [Theory]
    [InlineData("1 0")]
    [InlineData("2 0")]
    [InlineData("3 0")]
    [InlineData("4 0")]
    public void What_a_file_is_built_on_gets_a_number_that_can_be_used(string number)
    {
        const string Far = "2147483647 0";
        string file = Encoding.Latin1.GetString(
            PdfFiles.Write(PdfFiles.Catalog, PdfFiles.Pages, PdfFiles.Page, "<</Title(known)>>")
        );
        byte[] far = Encoding.Latin1.GetBytes(
            file.Replace("/Size", "/Info 4 0 R/Size", StringComparison.Ordinal)
                .Replace(number + " obj", Far + " obj", StringComparison.Ordinal)
                .Replace(number + " R", Far + " R", StringComparison.Ordinal)
                .Replace("startxref", "none", StringComparison.Ordinal)
        );

        byte[] written = PdfWritten.Append("built-on-" + number, far, (writer, _) => AddText(writer, "new"));

        Assert.Equal(["", "new"], PdfWritten.ReadTexts(written).Select(text => text.Trim()));
        using PdfDocument document = PdfDocument.Open(written);
        Assert.False(document.IsRepaired);
        Assert.NotNull(document.File.Trailer.GetDictionary("Info")?.GetWritten("Title"));
    }

    [Fact]
    public void A_page_that_is_missing_does_not_become_a_new_object()
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            "<</Type/Pages/Kids[4 0 R 3 0 R]/Count 1/MediaBox[0 0 200 100]>>",
            PdfFiles.Page
        );

        byte[] written = PdfWritten.Append("missing", file, (writer, _) => AddText(writer, "new"));

        Assert.Equal(["", "new"], PdfWritten.ReadTexts(written).Select(text => text.Trim()));
    }

    [Fact]
    public void Glyphs_that_say_something_else_carry_their_text()
    {
        ShapingFont font = PdfWritten.Load();
        Assert.True(font.Instance.Face.CharacterMap!.TryGetGlyph('a', out ushort a));
        Assert.True(font.Instance.Face.CharacterMap!.TryGetGlyph('b', out ushort b));
        ShapedGlyph[] glyphs = [Place(a, 0), Place(b, 1), Place(a, 2), Place(b, 3), Place(a, 3), Place(b, 5), Place(a, 5)];
        const string Text = "abcxyba";
        var run = new GlyphRun(font, ShapingDirection.LeftToRight, UnicodeScript.Latin, 0, Text.Length, glyphs);

        byte[] file = PdfWritten.Write(
            "said",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(200, 100);
                page.DrawText(Text, run, new PointD(10, 40), 20, s_black);
            }
        );

        Assert.Equal(Text, PdfWritten.ReadTexts(file)[0].Trim());

        ShapedGlyph Place(ushort glyph, int cluster) =>
            new(glyph, cluster, font.Instance.GetAdvanceWidth(glyph), 0, 0, 0, ShapedGlyphFlags.None);
    }

    [Fact]
    public void A_page_that_is_the_encryption_too_becomes_one_of_its_own()
    {
        byte[] locked = PdfWritten.Write(
            "both",
            writer => writer.AddPage(100, 100).Dispose(),
            new PdfWriterOptions { UsesObjectStreams = false, Encryption = new PdfEncryption() }
        );
        string file = Encoding.Latin1.GetString(locked);
        string encryption = Regex.Match(file, @"/Encrypt (\d+) 0 R").Groups[1].Value;
        file = Regex.Replace(file, @"/Kids \[\d+ 0 R", $"/Kids [{encryption} 0 R");

        byte[] written = PdfWritten.Append(
            "both-drawn",
            Encoding.Latin1.GetBytes(file),
            (writer, document) => writer.DrawOn(document.Pages[0]).AddLink(new RectD(0, 0, 10, 10), "http://a")
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.False(document.IsRepaired);
        Assert.Equal(1, Assert.Single(document.Pages).Dictionary.GetArray("Annots")!.Count);
    }

    [Fact]
    public void What_leads_nowhere_does_not_lead_to_new_objects()
    {
        // Without cross-references, so that the numbers from 5 on are free.
        byte[] file = Encoding.Latin1.GetBytes(
            "%PDF-1.7\n1 0 obj<</Type/Catalog/Pages 2 0 R/Outlines 5 0 R/Metadata 6 0 R>>endobj\n"
                + "2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1/MediaBox[0 0 200 100]>>endobj\n"
                + "3 0 obj<</Type/Page/Parent 2 0 R/Contents 4 0 R/Thumb 7 0 R>>endobj\n4 0 obj<</Next 8 0 R>>endobj\n"
        );

        byte[] written = PdfWritten.Append(
            "nowhere",
            file,
            (writer, _) =>
            {
                AddText(writer, "new");
                writer.Bookmarks.Add(new PdfBookmark("One", 1));
            }
        );

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal(2, document.Pages.Count);
        Assert.Equal("One", Assert.Single(document.GetOutline()).Title);
        Assert.IsType<PdfNull>(document.File.Root["Metadata"]);
        Assert.IsType<PdfNull>(((PdfDictionary)document.File.Load(3))["Thumb"]);
        Assert.IsType<PdfNull>(((PdfDictionary)document.File.Load(4))["Next"]);
    }

    [Theory]
    [InlineData("2 0 R")]
    [InlineData("1 0 R")]
    [InlineData("<</Last 3 0 R>>")]
    public void Pages_that_are_named_as_bookmarks_stay_pages(string outlines)
    {
        byte[] file = PdfFiles.Write($"<</Type/Catalog/Pages 2 0 R/Outlines {outlines}>>", PdfFiles.Pages, PdfFiles.Page);

        byte[] written = PdfWritten.Append("outlines", file, (writer, _) => writer.Bookmarks.Add(new PdfBookmark("One", 0)));

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Single(document.Pages);
        Assert.Equal("One", Assert.Single(document.GetOutline()).Title);
    }

    [Fact]
    public void Names_that_mean_nothing_are_kept()
    {
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/Names<</EmbeddedFiles<</Names[(a)4 0 R(b)9 0 R(c)1]>>>>>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            PdfFiles.Stream("", "no file")
        );

        byte[] written = PdfWritten.Append("names", file, (writer, _) => writer.Attach("d", "1"u8.ToArray()));

        using PdfDocument document = PdfDocument.Open(written);
        Assert.Equal("d", Assert.Single(document.GetAttachments()).Name);
        PdfDictionary tree = document.File.Root.GetDictionary("Names")!.GetDictionary("EmbeddedFiles")!;
        Assert.IsType<PdfStream>(tree.GetArray("Names")![1]);
    }

    [Fact]
    public void A_file_may_say_that_it_has_many_more_objects_than_bytes()
    {
        string file = Encoding.Latin1.GetString(PdfFiles.Pack("/N 1/First 5", "/N 1/First 5"));

        byte[] written = PdfWritten.Append(
            "sized",
            Encoding.Latin1.GetBytes(file.Replace("/Size 13", "/Size 3000000", StringComparison.Ordinal)),
            (writer, _) => AddText(writer, "new")
        );

        Assert.Equal(["", "new"], PdfWritten.ReadTexts(written).Select(text => text.Trim()));
    }

    [Theory]
    [InlineData("D", "F1", "Im0")]
    [InlineData("D0x", "D", "DDDDDD")]
    [InlineData("D2x", "D1xy", "D0x7", "D12", "D99999999999x")]
    public void New_names_differ_from_those_of_the_page(string prefix, params string[] names)
    {
        PdfDictionary fonts = new(names.ToDictionary(name => name, PdfObject (_) => PdfNull.Instance));

        Assert.Equal(prefix, PageResources.FindPrefix(Values.Dictionary(("Font", fonts), ("ProcSet", PdfArray.Empty))));
    }

    [Fact]
    public void Links_lead_to_pages_that_come_later()
    {
        byte[] file = PdfWritten.Write(
            "links",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(200, 100);
                page.Transform(Matrix3x2D.Translation(10, 10));
                page.AddLink(new RectD(0, 0, 50, 10), 1, 25);
                page.AddLink(new RectD(0, 20, 50, 10), "https://example.org/?q=a(b)");
                AddText(writer, "there");
            }
        );

        using PdfDocument document = PdfDocument.Open(file);
        PdfArray links = document.Pages[0].Dictionary.GetArray("Annots")!;
        PdfDictionary inside = links.GetDictionary(0)!,
            outside = links.GetDictionary(1)!;
        Assert.Equal([10, 80, 60, 90], inside.GetArray("Rect")!.Items.Select(number => ((PdfNumber)number).Value));
        Assert.Equal(document.Pages[1].Number, ((PdfReference)inside.GetArray("Dest")!.Items[0]).Number);
        Assert.Equal(75, ((PdfNumber)inside.GetArray("Dest")![3]).Value);
        Assert.Equal("https://example.org/?q=a(b)"u8, ((PdfString)outside.GetDictionary("A")!["URI"]).Bytes);
    }

    [Fact]
    public void Text_that_is_not_seen_is_found()
    {
        byte[] file = PdfWritten.Write(
            "unseen",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(200, 100);
                page.DrawText("scanned words", PdfWritten.Load(), 14, new PointD(10, 40), null);
            }
        );

        Assert.Equal("scanned words", PdfWritten.ReadTexts(file)[0].Trim());
        using PixelBuffer picture = PdfWritten.Render(file);
        Assert.False(picture.GetRow(0, 36).ContainsAnyExcept((byte)255));
    }

    [Fact]
    public void An_open_group_does_not_hide_why_the_drawing_ended()
    {
        using var output = new MemoryStream();
        using var writer = new PdfWriter(output);

        Assert.Throws<IOException>(Draw);
        Assert.Throws<InvalidOperationException>(writer.Finish);

        void Draw()
        {
            using PdfPageWriter page = writer.AddPage(100, 100);
            page.BeginGroup();
            throw new IOException();
        }
    }

    [Fact]
    public void An_address_is_written_in_ascii()
    {
        byte[] file = PdfWritten.Write(
            "address",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(100, 100);
                page.AddLink(new RectD(0, 0, 9, 9), "https://example.com/caf\u00E9%20a?q=\u5831\U0001F600");
            }
        );

        using PdfDocument document = PdfDocument.Open(file);
        Assert.Equal(
            "https://example.com/caf%C3%A9%20a?q=%E5%A0%B1%F0%9F%98%80",
            Assert.Single(document.Pages[0].GetAnnotations(TestContext.Current.CancellationToken)).Address
        );
    }

    [Fact]
    public void Control_characters_are_read_as_they_were_written()
    {
        const string Text = "A\u0018B\u001FC\u007FD\u0001E";
        byte[] file = PdfWritten.Write(
            "control",
            writer =>
            {
                writer.AddPage(100, 100).Dispose();
                writer.Attach("a", new byte[1], description: Text + "\u001BF");
            }
        );

        using PdfDocument document = PdfDocument.Open(file);
        // The character that marks a language in such a text cannot be written.
        Assert.Equal(Text + "F", Assert.Single(document.GetAttachments(TestContext.Current.CancellationToken)).Description);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_a_file_says_of_itself_is_the_same_in_its_metadata(bool isWhole)
    {
        const string Metadata =
            "<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?><x:xmpmeta xmlns:x='adobe:ns:meta/'>"
            + "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
            + "<rdf:Description rdf:about='' xmlns:dc='http://purl.org/dc/elements/1.1/'>"
            + "<dc:title><rdf:Alt><rdf:li xml:lang='x-default'>old title</rdf:li></rdf:Alt></dc:title>"
            + "<dc:rights><rdf:Alt><rdf:li xml:lang='x-default'>kept</rdf:li></rdf:Alt></dc:rights></rdf:Description>"
            + "<rdf:Description rdf:about='' xmlns:xmp='http://ns.adobe.com/xap/1.0/' xmp:CreatorTool='old tool' xmp:Rating='4'/>"
            + "</rdf:RDF></x:xmpmeta><?xpacket end='w'?>";
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/Metadata 4 0 R>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            PdfFiles.Stream("/Type/Metadata/Subtype/XML", isWhole ? Metadata : Metadata[..^40])
        );

        using PdfDocument same = PdfDocument.Open(PdfWritten.Append("metadata-0", file, (_, _) => { })),
            changed = PdfDocument.Open(
                PdfWritten.Append(
                    "metadata-1",
                    file,
                    (_, _) => { },
                    new PdfWriterOptions
                    {
                        Title = "new <title> \u0001",
                        Creator = "new tool",
                        Modified = new DateTimeOffset(2026, 12, 31, 1, 2, 3, TimeSpan.FromHours(2)),
                    }
                )
            );

        Assert.Contains("old title", Read(same), StringComparison.Ordinal);
        if (!isWhole)
        {
            Assert.IsType<PdfNull>(changed.File.Root["Metadata"]);
            return;
        }

        string text = Read(changed);
        Assert.DoesNotContain("old", text, StringComparison.Ordinal);
        Assert.Contains("<rdf:li xml:lang=\"x-default\">new &lt;title&gt; \uFFFD</rdf:li>", text, StringComparison.Ordinal);
        Assert.Contains("<xmp:CreatorTool>new tool</xmp:CreatorTool>", text, StringComparison.Ordinal);
        Assert.Contains("<xmp:ModifyDate>2026-12-31T01:02:03+02:00</xmp:ModifyDate>", text, StringComparison.Ordinal);
        Assert.Contains(">kept<", text, StringComparison.Ordinal);
        Assert.Contains("xmp:Rating=\"4\"", text, StringComparison.Ordinal);
        Assert.Contains("<?xpacket end='w'?>", text, StringComparison.Ordinal);

        static string Read(PdfDocument document)
        {
            var metadata = Assert.IsType<PdfStream>(document.File.Root["Metadata"]);
            return Encoding.UTF8.GetString(metadata.Decode(document.File.Structure, 1 << 20).Bytes.Span);
        }
    }

    [Theory]
    [InlineData(0, 1_200_000, false)]
    [InlineData(40_000, 200_000, true)]
    public void Metadata_that_is_long_takes_little(int names, int elements, bool isKept)
    {
        // Elements of a space whose name comes before all others are the slowest to find in a tree.
        string metadata =
            "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#' xmlns:p='p' xmlns:q='q'"
            + string.Concat(Enumerable.Range(0, names).Select(i => $" xmlns:a{i}='{i}'"))
            + ">"
            + string.Concat(Enumerable.Repeat(names == 0 ? "<a/><a/>" : "<p:a/><q:a/>", elements / 2))
            + "</rdf:RDF>";
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/Metadata 4 0 R>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            PdfFiles.Stream("/Type/Metadata/Subtype/XML", metadata)
        );
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();

        byte[] changed = PdfWritten.Append("metadata-long", file, (_, _) => { }, new PdfWriterOptions { Title = "new" });

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(15));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 128 << 20);
        using PdfDocument document = PdfDocument.Open(changed);
        Assert.Equal(isKept, document.File.Root["Metadata"] is PdfStream);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("<a><b/></a>", null)]
    [InlineData("<rdf:RDF/>", null)]
    [InlineData("<rdf:RDF {0}/>", "<rdf:RDF {0}>{1}</rdf:RDF>")]
    [InlineData(
        "<!--a-->\n<x xmlns=\"u\">\n <rdf:RDF {0}><rdf:Description rdf:about=\"me\"><y></y><d:title xmlns:d=\"{2}\"><y /></d:title>"
            + " <z d:title=\"b\" xmlns:d=\"{2}\"><d:title /></z><![CDATA[<]]>&amp;</rdf:Description>"
            + "<rdf:Description d:title=\"c\" e=\"f\" xmlns:d=\"{2}\" /></rdf:RDF>"
            + "<rdf:RDF {0}><rdf:Description><d:title xmlns:d=\"{2}\" /></rdf:Description></rdf:RDF>"
            + "<w><d:title xmlns:d=\"{2}\" /></w></x>\n<?p q?>",
        "<!--a-->\n<x xmlns=\"u\">\n <rdf:RDF {0}><rdf:Description rdf:about=\"me\"><y></y>"
            + " <z d:title=\"b\" xmlns:d=\"{2}\"><d:title /></z><![CDATA[<]]>&amp;</rdf:Description>"
            + "<rdf:Description e=\"f\" xmlns:d=\"{2}\" />{1}</rdf:RDF>"
            + "<rdf:RDF {0}><rdf:Description><d:title xmlns:d=\"{2}\" /></rdf:Description></rdf:RDF>"
            + "<w><d:title xmlns:d=\"{2}\" /></w></x>\n<?p q?>"
    )]
    public void The_rest_of_the_metadata_stays_as_it_is(string metadata, string? expected)
    {
        const string Rdf = "xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"",
            Dc = "http://purl.org/dc/elements/1.1/";
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/Metadata 4 0 R>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            PdfFiles.Stream("/Type/Metadata/Subtype/XML", Fill(metadata, ""))
        );

        using PdfDocument document = PdfDocument.Open(
            PdfWritten.Append("metadata-rest", file, (_, _) => { }, new PdfWriterOptions { Title = "new" })
        );

        if (expected is null)
        {
            Assert.IsType<PdfNull>(document.File.Root["Metadata"]);
            return;
        }

        string about = metadata.Contains("\"me\"", StringComparison.Ordinal) ? "me" : "";
        var written = Assert.IsType<PdfStream>(document.File.Root["Metadata"]);
        Assert.Equal(
            Fill(
                expected,
                $"<rdf:Description {Rdf} xmlns:dc=\"{Dc}\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\""
                    + $" xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\" rdf:about=\"{about}\"><dc:title><rdf:Alt>"
                    + "<rdf:li xml:lang=\"x-default\">new</rdf:li></rdf:Alt></dc:title></rdf:Description>"
            ),
            Encoding.UTF8.GetString(written.Decode(document.File.Structure, 1 << 20).Bytes.Span)
        );

        static string Fill(string text, string added) =>
            text.Replace("{0}", Rdf, StringComparison.Ordinal)
                .Replace("{1}", added, StringComparison.Ordinal)
                .Replace("{2}", Dc, StringComparison.Ordinal);
    }

    [Fact]
    public void Misuse_is_refused()
    {
        using var output = new MemoryStream();
        using var writer = new PdfWriter(output);
        Assert.Throws<InvalidOperationException>(writer.Finish);
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.AddPage(0, 10));
        PdfPageWriter page = writer.AddPage(100, 100);
        Assert.Throws<InvalidOperationException>(page.Restore);
        Assert.Throws<InvalidOperationException>(page.EndGroup);
        Assert.Throws<ArgumentOutOfRangeException>(() => page.Transform(Matrix3x2D.Scale(double.NaN, 1)));
        page.BeginGroup();
        page.Dispose();
        Assert.Throws<InvalidOperationException>(writer.Finish);
        page.EndGroup();
        page.Dispose();
        Assert.Throws<InvalidOperationException>(page.Save);
        writer.Bookmarks.Add(new PdfBookmark("Nowhere", 7));
        Assert.Throws<InvalidOperationException>(writer.Finish);
    }

    private static void AddText(PdfWriter writer, string text)
    {
        using PdfPageWriter page = writer.AddPage(200, 100);
        page.DrawText(text, PdfWritten.Load(), 20, new PointD(10, 40), s_black);
    }
}
