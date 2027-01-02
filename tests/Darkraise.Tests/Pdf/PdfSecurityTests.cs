using System.IO.Compression;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Security;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfSecurityTests
{
    // What pikepdf allows unless it is told otherwise, without copying.
    private const PdfPermissions Made = PdfPermissions.All & ~(PdfPermissions.Copy | PdfPermissions.Assemble);

    // Both passwords of PDFium's files, whose accents tell the encodings apart.
    [Theory]
    [InlineData("encrypted_hello_world_r2.pdf", "hôtel", false)]
    [InlineData("encrypted_hello_world_r2.pdf", "âge", true)]
    [InlineData("encrypted_hello_world_r3.pdf", "hôtel", false)]
    [InlineData("encrypted_hello_world_r3.pdf", "âge", true)]
    [InlineData("encrypted_hello_world_r5.pdf", "hôtel", false)]
    [InlineData("encrypted_hello_world_r5.pdf", "âge", true)]
    [InlineData("encrypted_hello_world_r6.pdf", "hôtel", false)]
    [InlineData("encrypted_hello_world_r6.pdf", "âge", true)]
    [InlineData("made/aes128-owner.pdf", "user", false)]
    [InlineData("made/aes128-owner.pdf", "owner", true)]
    public void Either_password_opens_a_file(string name, string password, bool isOwner)
    {
        byte[] file = ReadFile(name);

        using PdfDocument document = PdfDocument.Open(file, new PdfOpenOptions { Password = password });

        Assert.True(document.IsEncrypted);
        Assert.Equal(isOwner, document.File.Security!.IsOwner);
        Assert.Single(document.Pages);
        Assert.False(Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file)).HadPassword);
        var wrong = new PdfOpenOptions { Password = password + "x" };
        Assert.True(Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(file, wrong)).HadPassword);
    }

    [Theory]
    [InlineData("made/rc4.pdf", true)]
    [InlineData("made/aes128.pdf", true)]
    [InlineData("made/aes128-open-metadata.pdf", true)]
    [InlineData("made/aes256-packed.pdf", true)]
    [InlineData("made/packed.pdf", false)]
    public void A_file_without_a_password_gives_its_texts(string name, bool isEncrypted)
    {
        using PdfDocument document = PdfDocument.Open(ReadFile(name));

        PdfPage page = Assert.Single(document.Pages);
        Assert.Equal(isEncrypted, document.IsEncrypted);
        Assert.Equal(isEncrypted ? Made : PdfPermissions.All, document.Permissions);
        Assert.Equal("Gr\u00fcn", Encoding.Latin1.GetString(((PdfString)page.Dictionary["Title"]).Bytes));
        var content = Assert.IsType<PdfStream>(page.Dictionary["Contents"]);
        string text = Encoding.Latin1.GetString(content.Decode(document.File.Structure, 1 << 20).Bytes.Span);
        Assert.StartsWith("0 0 m 100 100 l S\n", text);
        var metadata = Assert.IsType<PdfStream>(document.File.Root["Metadata"]);
        Assert.Contains("xmpmeta", Encoding.Latin1.GetString(metadata.Decode(document.File.Structure, 1 << 20).Bytes.Span));
    }

    // RFC 6229 and the examples every description of the cipher has.
    [Theory]
    [InlineData("4b6579", "506c61696e74657874", "bbf316e8d940af0ad3")]
    [InlineData("0102030405", "00000000000000000000000000000000", "b2396305f03dc027ccc3524a0a1118a8")]
    public void Rc4_gives_the_published_bytes(string key, string plain, string expected)
    {
        byte[] data = Convert.FromHexString(plain);

        Rc4.Apply(Convert.FromHexString(key), data);

        Assert.Equal(expected, Convert.ToHexStringLower(data));
    }

    [Theory]
    [InlineData("/Filter/Foo/V 4/R 4", typeof(UnsupportedFormatException))]
    [InlineData("/Filter/Standard/V 3/R 3", typeof(UnsupportedFormatException))]
    [InlineData("/Filter/Standard/V 5/R 4", typeof(UnsupportedFormatException))]
    [InlineData("/Filter/Standard/V 2/R 3/Length 9999", typeof(MalformedFileException))]
    [InlineData("/Filter/Standard/V 2/R 3/O(short)/U(short)", typeof(MalformedFileException))]
    public void Encryption_that_is_unknown_or_damaged_is_refused(string entries, Type error)
    {
        string file = Encoding
            .Latin1.GetString(PdfFiles.Create())
            .Replace("trailer\n<<", $"trailer\n<</Encrypt<<{entries}>>", StringComparison.Ordinal);

        Assert.Throws(error, () => PdfDocument.Open(Encoding.Latin1.GetBytes(file)));
    }

    [Theory]
    [InlineData("/V2/Length 5", 5)]
    [InlineData("/V2/Length 16", 16)]
    [InlineData("/V2/Length 48", 6)]
    [InlineData("/V2/Length 128", 16)]
    [InlineData("/V2", 16)]
    [InlineData("/AESV2/Length 5", 16)]
    public void A_filter_gives_the_length_of_its_key_in_bytes_or_bits(string filter, int length)
    {
        string key = new('0', 64);
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Create($"<</V 4/R 4/O<{key}>/U<{key}>/CF<</A<</CFM{filter}>>>>/StmF/A>>")
        );

        EncryptionSettings settings = EncryptionSettings.Read((PdfDictionary)document.File.Load(4), []);

        Assert.Equal(length, settings.KeyLength);
        Assert.Equal(PdfCipherKind.None, settings.GetCipher(settings.StringCipher));
    }

    [Fact]
    public void Aes_with_another_length_of_its_key_is_refused()
    {
        string key = new('0', 64);
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Create(
                $"<</V 4/R 4/O<{key}>/U<{key}>/CF<</A<</CFM/V2/Length 5>>/B<</CFM/AESV2>>>>/StmF/A/StrF/B>>",
                $"<</V 4/R 4/O<{key}>/U<{key}>/CF<</A<</CFM/V2/Length 16>>/B<</CFM/AESV2>>>>/StmF/A/StrF/B>>"
            )
        );

        Assert.Throws<MalformedFileException>(() => EncryptionSettings.Read((PdfDictionary)document.File.Load(4), []));
        Assert.Equal(16, EncryptionSettings.Read((PdfDictionary)document.File.Load(5), []).KeyLength);
    }

    [Fact]
    public void Aes_with_an_old_revision_has_a_key_of_its_length()
    {
        byte[] padding = Convert.FromHexString("28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A");
        byte[] owner = new byte[32];
        byte[] key = PasswordCheck.Md5([.. padding, .. owner, 0, 0, 0, 0]);
        Rc4.Apply(key, padding);
        string entries =
            $"/Filter/Standard/V 4/R 2/P 0/O<{Convert.ToHexString(owner)}>/U<{Convert.ToHexString(padding)}>/CF<</A<</CFM/AESV2>>>>/StmF/A/StrF/A";
        string file = Encoding
            .Latin1.GetString(PdfFiles.Create("(0123456789abcdef0123456789abcdef)"))
            .Replace("trailer\n<<", $"trailer\n<</Encrypt<<{entries}>>", StringComparison.Ordinal);

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(file));

        Assert.True(document.IsEncrypted);
        Assert.IsType<PdfString>(document.File.Load(4));
    }

    private static byte[] ReadFile(string name)
    {
        CorpusGate.SkipOrFail("conformance.pdf", file => VerificationAssets.Path($"conformance/pdf/{file}"), "cases/pdfium.zip");
        using ZipArchive archive = ZipFile.OpenRead(VerificationAssets.Path("conformance/pdf/cases/pdfium.zip"));
        using Stream entry = archive.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        entry.CopyTo(bytes);
        return bytes.ToArray();
    }
}
