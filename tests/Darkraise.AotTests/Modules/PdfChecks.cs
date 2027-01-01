using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;
using Darkraise.Pdf.Signatures;
using Darkraise.Pdf.Text;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.AotTests.Modules;

internal static class PdfChecks
{
    private const string Encryption =
        "<</Filter/Standard/V 5/R 6/Length 256/P -1044/O<dec8297d6b6d63bc98114cece8933dbba71828754b83918df6ba"
        + "9069ad5cdb1b0777474a70fd6dfde16201e45886ec75>/U<ba44682cf687df30be6c1cdaad68de1da6e89085941ac364b38a"
        + "6184246f9b671402395d03a7d4bd380b51b4d0251e7c>/OE<9f8e10b925fc264c9e43a556f9e83e9f45b5d18fc27209e1fa5"
        + "08bf606316806>/UE<8d42fb5e089e05c00fee5b0773d2daf2dd6b759bb9bc5f280e819935ee6c6b56>/CF<</StdCF<</CFM"
        + "/AESV3>>>>/StmF/StdCF/StrF/StdCF>>";

    private static readonly SolidPaint s_red = new(new ColorRgba(255, 0, 0, 255));

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Pdf", "A file's pages are found", Pages));
        checks.Add(new("Pdf/Objects", "A file without references is searched", Search));
        checks.Add(new("Pdf/Filters", "Filters and predictors are undone", Filters));
        checks.Add(new("Pdf/Navigation", "Bookmarks and attachments are found", Navigation));
        checks.Add(new("Pdf/Content", "Contents and their forms are followed", Contents));
        checks.Add(new("Pdf/Fonts", "Fonts and Adobe's maps give characters", Fonts));
        checks.Add(new("Pdf/Text", "Lines and blocks are found", Text));
        checks.Add(new("Pdf/Color", "Spaces and functions give colours", Colors));
        checks.Add(new("Pdf/Rendering", "Paths, pictures, masks and glyphs are drawn", Rendering));
        checks.Add(new("Pdf/Writing", "Written pages, texts and pictures are read", Writing));
        checks.Add(new("Pdf/Forms", "A form is filled and made flat", Forms));
        checks.Add(new("Pdf/Annotations", "A note is put on a page and read", Annotations));
        checks.Add(new("Pdf/Signatures", "A signed file is intact", Signatures));
        checks.Add(new("Pdf/Security", "Encrypted texts are read", Security));
    }

    private static void Pages(CheckContext context)
    {
        using PdfDocument document = PdfDocument.Open(Write("null"));
        context.Require(document.Pages.Count == 1, $"{document.Pages.Count} pages");
        context.Require(
            document.Pages[0].CropBox == new PdfRectangle(0, 0, 200, 100) && document.Pages[0].Rotation == 90,
            $"{document.Pages[0].CropBox}, {document.Pages[0].Rotation}"
        );
        context.Require(document.Version == "1.7", document.Version);
    }

    private static void Navigation(CheckContext context)
    {
        using PdfDocument document = PdfDocument.Open(
            Show(
                "",
                "",
                "/Outlines<</First<</Title(One)/Dest[3 0 R/XYZ 1 2 0]>>>>/Names<</EmbeddedFiles<</Names[(a)<</F(b.txt)/EF<</F 4 0 R>>>>]>>>>"
            )
        );
        PdfOutlineItem? item = document.GetOutline().SingleOrDefault();
        context.Require(
            item is { Title: "One", Destination: { PageIndex: 0, Left: 1, Top: 2, Zoom: null } },
            $"{item?.Title}, {item?.Destination}"
        );
        context.Require(document.GetAttachments().SingleOrDefault()?.Name == "b.txt", "the attachment is not found");
    }

    private static void Contents(CheckContext context) =>
        RequireText(
            context,
            "q 2 0 0 2 0 0 cm /X Do Q BI/W 1/H 1/BPC 8/CS/G ID a EI",
            "/XObject<</X 5 0 R>>",
            "in",
            Stream("/Subtype/Form/Resources<</Font<</F<</Subtype/Type1/BaseFont/Courier>>>>>>", "BT/F 9 Tf 9 9 Td(in)Tj ET")
        );

    private static void Forms(CheckContext context)
    {
        using PdfDocument document = PdfDocument.Open(
            Show("", "", "/AcroForm<</Fields[5 0 R]>>", "<</T(a)/Subtype/Widget/FT/Tx/DA(/F 9 Tf)/Rect[0 0 90 20]>>")
        );
        PdfField? field = document.GetForm()?.Fields.SingleOrDefault();
        context.Require(field is { Name: "a", Kind: PdfFieldKind.Text }, $"{field?.Name}, {field?.Kind}");
        using var output = new MemoryStream();
        using (var writer = PdfWriter.Append(document, output))
        {
            writer.SetField(field!, "one");
            writer.Finish();
        }

        using PdfDocument filled = PdfDocument.Open(output.ToArray());
        context.Require(filled.GetForm()?.Fields[0].Value == "one", "the value is not there");
    }

    private static void Annotations(CheckContext context)
    {
        using var output = new MemoryStream();
        using (var writer = new PdfWriter(output))
        {
            var note = new PdfMarkup
            {
                Kind = PdfAnnotationKind.Text,
                Areas = [new RectD(1, 1, 0, 0)],
                Text = "one",
            };
            writer.AddPage(99, 99).AddAnnotation(note);
            writer.Finish();
        }

        using PdfDocument document = PdfDocument.Open(output.ToArray());
        PdfAnnotation? read = document.Pages[0].GetAnnotations().SingleOrDefault();
        context.Require(read is { Kind: PdfAnnotationKind.Text, Text: "one" }, $"{read?.Kind}, {read?.Text}");
    }

    private static void Signatures(CheckContext context)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Check", key, HashAlgorithmName.SHA256);
        using X509Certificate2 certificate = request.CreateSelfSigned(
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddYears(99)
        );
        using var output = new MemoryStream();
        using (
            var writer = new PdfWriter(
                output,
                new PdfWriterOptions { Signing = new PdfSigning { Signer = new PdfSigner(certificate) } }
            )
        )
        {
            writer.AddPage(9, 9).Dispose();
            writer.Finish();
        }

        using PdfDocument document = PdfDocument.Open(output.ToArray());
        PdfSignatureReport? report = document
            .GetSignatures()
            .SingleOrDefault()
            ?.Check(new PdfSignatureCheck { TrustedRoots = [certificate] });
        context.Require(
            report
                is {
                    Status: PdfSignatureStatus.Intact,
                    Coverage: PdfSignatureCoverage.File,
                    ChainStatus: X509ChainStatusFlags.NoError
                },
            $"{report?.Status}, {report?.Coverage}, {report?.ChainStatus}"
        );
    }

    private static void Fonts(CheckContext context) =>
        RequireText(
            context,
            "BT/F 9 Tf 9 9 Td<82A0>Tj/G 9 Tf(\\341)Tj ET",
            "/Font<</F<</Subtype/Type0/BaseFont/A/Encoding/90ms-RKSJ-H/DescendantFonts[<</Subtype/CIDFontType0/BaseFont/A"
                + "/CIDSystemInfo<</Registry(Adobe)/Ordering(Japan1)/Supplement 2>>>>]>>/G<</Subtype/Type1/BaseFont/Times-Roman"
                + "/Encoding/WinAnsiEncoding>>>>",
            "\u3042\u00E1"
        );

    private static void Text(CheckContext context)
    {
        using PdfDocument document = PdfDocument.Open(
            Show("BT/F 9 Tf 9 80 Td(One exam-)Tj 0 -10 Td(ple.)Tj ET", "/Font<</F<</Subtype/Type1/BaseFont/Helvetica>>>>")
        );
        PdfPageText text = document.Pages[0].GetText();
        context.Require(text.Text == "One example.", text.Text);
        IReadOnlyList<PdfTextBlock> blocks = text.GetBlocks();
        context.Require(blocks.Count == 1 && blocks[0].Lines.Count == 2, $"{blocks.Count} blocks");
        context.Require(blocks[0].Text == "One example.", blocks[0].Text);
    }

    private static void Colors(CheckContext context) =>
        RequirePixels(
            context,
            "/S cs 1 scn 0 0 100 100 re f /L cs 100 0 0 sc 100 0 100 100 re f",
            "/ColorSpace<</S[/Separation/Spot/DeviceRGB 5 0 R]" + "/L[/Lab<</WhitePoint[0.9505 1 1.089]>>]>>",
            [(50, 50, 0x00FF33), (150, 50, 0xFFFFFF)],
            Stream("/FunctionType 4/Domain[0 1]/Range[0 1 0 1 0 1]", "{0 exch 0.2}")
        );

    private static void Rendering(CheckContext context) =>
        RequirePixels(
            context,
            "1 0 0 rg 0 0 50 100 re f q 50 0 0 100 50 0 cm /I Do Q q /M gs 0 0 1 rg 100 0 50 100 re f Q"
                + " 0 g BT /F 200 Tf 150 0 Td (l) Tj ET",
            "/XObject<</I 5 0 R>>/ExtGState<</M<</SMask<</S/Luminosity/G 6 0 R>>>>>>/Font<</F<</Subtype/Type1/BaseFont/Helvetica>>>>",
            [(25, 50, 0xFF0000), (62, 50, 0x000000), (87, 50, 0xFFFFFF), (125, 25, 0x0000FF), (125, 75, 0xFFFFFF), (171, 50, 0)],
            Stream("/Subtype/Image/Width 2/Height 1/ColorSpace/DeviceGray/BitsPerComponent 8/Filter/AHx", "00FF>"),
            Stream("/Subtype/Form/BBox[0 0 200 100]/Group<</S/Transparency/CS/DeviceGray>>", "1 g 0 50 200 50 re f")
        );

    private static void RequirePixels(
        CheckContext context,
        string content,
        string resources,
        (int X, int Y, int Color)[] expected,
        params string[] objects
    )
    {
        using PdfDocument document = PdfDocument.Open(Show(content, resources, "", objects));
        using PixelBuffer picture = document.Pages[0].Render();
        foreach ((int x, int y, int color) in expected)
        {
            ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(x * 4, 4);
            int found = (pixel[0] << 16) | (pixel[1] << 8) | pixel[2];
            context.Require(found == color && pixel[3] == 255, $"{found:X6} at {x}, {y}");
        }
    }

    private static void RequireText(
        CheckContext context,
        string content,
        string resources,
        string expected,
        params string[] objects
    )
    {
        using PdfDocument document = PdfDocument.Open(Show(content, resources, "", objects));
        string found = document.Pages[0].GetText().Text;
        context.Require(found == expected, found);
    }

    private static void Search(CheckContext context)
    {
        using PdfDocument document = PdfDocument.Open(Write("[(a\\051) <62> /C#20 1.5 true 1 0 R]"));
        context.Require(document.IsRepaired, "the file was not searched");
        var array = document.File.Load(4) as PdfArray;
        context.Require(
            array is { Count: 6 }
                && array[0] is PdfString text
                && text.Bytes.SequenceEqual("a)"u8)
                && array[2] is PdfName { Value: "C " }
                && array[3] is PdfNumber { Value: 1.5 }
                && ReferenceEquals(array[5], document.File.Root),
            "the array is another"
        );
    }

    private static void Filters(CheckContext context)
    {
        using var packed = new MemoryStream();
        using (var deflater = new ZLibStream(packed, CompressionLevel.Optimal))
            deflater.Write([2, 1, 2, 3, 2, 1, 1, 1]);
        string data = Convert.ToHexString(packed.ToArray()) + ">";
        const string Entries = "/Filter[/AHx/FlateDecode]/DecodeParms[null<</Predictor 12/Columns 3>>]";
        using PdfDocument document = PdfDocument.Open(Write($"<<{Entries}/Length {data.Length}>>stream\n{data}\nendstream"));
        byte[] found = ((PdfStream)document.File.Load(4)).Decode(document.File.Structure, 1024).Bytes.ToArray();
        context.Require(found.AsSpan().SequenceEqual((byte[])[1, 2, 3, 2, 3, 4]), Convert.ToHexString(found));
    }

    private static void Writing(CheckContext context)
    {
        ShapingFont font = ShapingFont.Create(FontFile.Read(FontSamples.TrueType).Faces[0].DefaultInstance);
        byte[] file = Write(null, page => page.DrawText("A", font, 40, new PointD(10, 60), s_red));
        using PdfDocument first = PdfDocument.Open(file, new PdfOpenOptions { Password = "open" });
        byte[] longer = Write(
            first,
            page =>
            {
                using PixelBuffer dot = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
                ((ReadOnlySpan<byte>)[0, 0, 255, 255]).CopyTo(dot.GetRow(0, 0));
                page.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 20, 20)), new ImagePaint(dot, TileMode.Repeat, TileMode.Repeat));
                page.Fill(
                    GraphicsPath.Rectangle(new RectD(20, 0, 20, 20)),
                    new LinearGradientPaint(new PointD(0, 0), new PointD(0, 1), [new(0, new ColorRgba(0, 255, 0, 255))])
                );
            }
        );

        using PdfDocument both = PdfDocument.Open(longer, new PdfOpenOptions { Password = "open" });
        context.Require(!both.IsRepaired && both.Pages.Count == 2, $"{both.Pages.Count} pages");
        context.Require(both.Pages[0].GetText().Text.Trim() == "A", both.Pages[0].GetText().Text);
        using PixelBuffer picture = both.Pages[1].Render();
        Span<byte> row = picture.GetRow(0, 10);
        context.Require(row[(4 * 10) + 2] == 255 && row[4 * 10] == 0, "the tile is not blue");
        context.Require(row[(4 * 30) + 1] == 255 && row[4 * 30] == 0, "the gradient is not green");

        static byte[] Write(PdfDocument? before, Action<PdfPageWriter> draw)
        {
            using var output = new MemoryStream();
            var options = new PdfWriterOptions { Encryption = new PdfEncryption { UserPassword = "open" } };
            using PdfWriter writer = before is null ? new PdfWriter(output, options) : PdfWriter.Append(before, output);
            using (PdfPageWriter page = writer.AddPage(100, 80))
                draw(page);
            writer.Finish();
            return output.ToArray();
        }
    }

    private static void Security(CheckContext context)
    {
        byte[] data = "Plaintext"u8.ToArray();
        Rc4.Apply("Key"u8, data);
        context.Require(Convert.ToHexString(data) == "BBF316E8D940AF0AD3", Convert.ToHexString(data));

        // The encryption of made/aes256-packed.pdf in conformance/pdf, whose password is empty.
        EncryptionSettings settings = EncryptionSettings.Read(ReadDictionary(Encryption), []);
        byte[]? key = new PasswordCheck(settings).FindKey([], out bool isOwner);
        context.Require(key is { Length: 32 } && !isOwner, "the empty password does not open the file");
        key = new PasswordCheck(settings).FindKey("owner"u8, out isOwner);
        context.Require(key is { Length: 32 } && isOwner, "the owner's password does not open the file");
    }

    private static PdfDictionary ReadDictionary(string text)
    {
        using PdfDocument document = PdfDocument.Open(Write(text));
        return (PdfDictionary)document.File.Load(4);
    }

    private static byte[] Show(string content, string resources, string catalog = "", params string[] objects) =>
        Encoding.Latin1.GetBytes(
            $"%PDF-1.7\n1 0 obj<</Type/Catalog/Pages 2 0 R{catalog}>>endobj\n2 0 obj<</Kids[3 0 R]/MediaBox[0 0 200 100]>>endobj\n"
                + $"3 0 obj<</Type/Page/Contents 4 0 R/Resources<<{resources}>>>>endobj\n4 0 obj {Stream("", content)} endobj\n"
                + string.Concat(objects.Select((value, index) => $"{index + 5} 0 obj {value} endobj\n"))
        );

    private static string Stream(string entries, string data) => $"<<{entries}/Length {data.Length}>>stream\n{data}\nendstream";

    // Without cross-references, which the file is searched for.
    private static byte[] Write(string last) =>
        Encoding.Latin1.GetBytes(
            "%PDF-1.7\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n"
                + "2 0 obj<</Kids[3 0 R]/MediaBox[0 0 200 100]/Rotate 90>>endobj\n3 0 obj<</Type/Page>>endobj\n"
                + $"4 0 obj {last} endobj\n"
        );
}
