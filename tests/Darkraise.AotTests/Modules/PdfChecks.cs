using System.IO.Compression;
using System.Text;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;

namespace Darkraise.AotTests.Modules;

internal static class PdfChecks
{
    private const string Encryption =
        "<</Filter/Standard/V 5/R 6/Length 256/P -1044/O<dec8297d6b6d63bc98114cece8933dbba71828754b83918df6ba"
        + "9069ad5cdb1b0777474a70fd6dfde16201e45886ec75>/U<ba44682cf687df30be6c1cdaad68de1da6e89085941ac364b38a"
        + "6184246f9b671402395d03a7d4bd380b51b4d0251e7c>/OE<9f8e10b925fc264c9e43a556f9e83e9f45b5d18fc27209e1fa5"
        + "08bf606316806>/UE<8d42fb5e089e05c00fee5b0773d2daf2dd6b759bb9bc5f280e819935ee6c6b56>/CF<</StdCF<</CFM"
        + "/AESV3>>>>/StmF/StdCF/StrF/StdCF>>";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Pdf", "A file's pages are found", Pages));
        checks.Add(new("Pdf/Objects", "A file without references is searched", Search));
        checks.Add(new("Pdf/Filters", "Filters and predictors are undone", Filters));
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

    // Without cross-references, which the file is searched for.
    private static byte[] Write(string last) =>
        Encoding.Latin1.GetBytes(
            "%PDF-1.7\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n"
                + "2 0 obj<</Kids[3 0 R]/MediaBox[0 0 200 100]/Rotate 90>>endobj\n3 0 obj<</Type/Page>>endobj\n"
                + $"4 0 obj {last} endobj\n"
        );
}
