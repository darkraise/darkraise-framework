using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Signatures;
using Darkraise.Pdf.Signatures.Cms;
using Darkraise.Pdf.Writing;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>Signatures, whose messages .NET's own package for them checks and makes too.</summary>
public sealed class PdfSignatureTests
{
    private const string Widget = "/Type/Annot/Subtype/Widget";

    private static readonly TestCertificates s_certificates = new();

    private static readonly byte[] s_form = PdfFiles.Write(
        "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R 5 0 R]>>/Metadata 6 0 R>>",
        PdfFiles.Pages,
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Rotate 90/Annots[4 0 R 5 0 R]>>",
        $"<<{Widget}/T(name)/FT/Tx/DA(/F 9 Tf)/Rect[10 10 90 30]>>",
        $"<<{Widget}/T(sign)/FT/Sig/Rect[100 10 180 30]/MK<</R 90>>>>",
        PdfFiles.Stream("/Type/Metadata/Subtype/XML", "<rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'/>")
    );

    [Theory]
    [InlineData("rsa", "SHA256", false)]
    [InlineData("rsa", "SHA512", true)]
    [InlineData("nistP256", "SHA256", false)]
    [InlineData("nistP384", "SHA384", false)]
    [InlineData("nistP521", "SHA512", false)]
    public void A_signed_file_is_intact(string key, string digest, bool usesPss)
    {
        X509Certificate2 certificate = s_certificates.Create(key);
        var signing = new PdfSigning
        {
            Signer = new PdfSigner(certificate)
            {
                Chain = [s_certificates.Root],
                Digest = new HashAlgorithmName(digest),
                UsesPss = usesPss,
            },
            Name = "Ann",
            Reason = "Näher (1)",
            Location = "Here",
            ContactInfo = "ann@example.org",
            Time = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(7)),
        };

        byte[] file = PdfWritten.Write($"signed-{key}-{digest}", AddPage, new PdfWriterOptions { Signing = signing });

        using PdfDocument document = PdfDocument.Open(file);
        Assert.False(document.IsRepaired);
        PdfSignature signature = Assert.Single(document.GetSignatures());
        Assert.Equal(
            ("Ann", "Näher (1)", "Here", "ann@example.org", signing.Time, false, null),
            (
                signature.SignerName,
                signature.Reason,
                signature.Location,
                signature.ContactInfo,
                signature.Time,
                signature.IsTimestamp,
                signature.Certification
            )
        );
        PdfSignatureReport report = Check(signature);
        Assert.Equal(
            (PdfSignatureStatus.Intact, PdfSignatureCoverage.File, PdfLaterChanges.None, X509ChainStatusFlags.NoError),
            (report.Status, report.Coverage, report.LaterChanges, report.ChainStatus)
        );
        Assert.Equal(
            (certificate.Thumbprint, digest, null),
            (report.Signer!.Thumbprint, report.Digest!.Value.Name, report.Timestamp)
        );
        Assert.Equal(2, report.Certificates.Count);
        // Nobody knows the root when it is not named.
        Assert.NotEqual(X509ChainStatusFlags.NoError, signature.Check().ChainStatus);

        (byte[] content, byte[] message, _) = Split(file);
        var other = new SignedCms(new ContentInfo(content), detached: true);
        other.Decode(message);
        other.CheckSignature(verifySignatureOnly: true);
    }

    [Fact]
    public void Another_byte_is_noticed()
    {
        byte[] file = Sign("altered");
        int at = file.AsSpan().IndexOf("/MediaBox"u8);
        file[at + 12]++;

        PdfSignatureReport report = CheckOnly(file);

        Assert.Equal((PdfSignatureStatus.Changed, PdfSignatureCoverage.File), (report.Status, report.Coverage));
    }

    [Fact]
    public void Another_signature_value_is_noticed()
    {
        byte[] file = Sign("forged");
        (_, byte[] message, int at) = Split(file);
        // The last byte of the message is the signature's.
        message[^1] ^= 1;
        Encoding.ASCII.GetBytes(Convert.ToHexString(message), file.AsSpan(at + 1));

        Assert.Equal(PdfSignatureStatus.Forged, CheckOnly(file).Status);
    }

    [Fact]
    public void Each_later_change_is_named()
    {
        byte[] signed = Sign("later-0", s_form, new PdfSigning { Signer = s_certificates.Signer, FieldName = "sign" });
        Assert.Equal(PdfLaterChanges.None, CheckOnly(signed).LaterChanges);

        AssertChanges(PdfLaterChanges.Form, "later-1", (writer, document) => writer.SetField(document.GetForm()!.Fields[0], "x"));
        AssertChanges(
            PdfLaterChanges.Notes,
            "later-2",
            (writer, document) => writer.DrawOn(document.Pages[0]).AddLink(default, "http://a")
        );
        AssertChanges(
            PdfLaterChanges.Contents,
            "later-3",
            (writer, document) =>
                writer
                    .DrawOn(document.Pages[0])
                    .Fill(GraphicsPath.Rectangle(new RectD(0, 0, 9, 9)), new SolidPaint(new ColorRgba(0, 0, 0, 255)))
        );
        // A title and the metadata that repeats it are not shown.
        AssertChanges(
            PdfLaterChanges.None,
            "later-8",
            (writer, _) => { },
            new PdfWriterOptions { Title = "new", UsesObjectStreams = false }
        );
        AssertChanges(PdfLaterChanges.Contents, "later-4", (writer, _) => writer.AddPage(10, 10).Dispose());
        AssertChanges(PdfLaterChanges.Contents, "later-5", (writer, _) => writer.TurnPage(0, 90));
        AssertChanges(PdfLaterChanges.Contents, "later-6", (writer, _) => writer.Attach("a", new byte[1]));
        AssertChanges(PdfLaterChanges.Contents, "later-7", (writer, _) => writer.FlattenForm());

        void AssertChanges(
            PdfLaterChanges expected,
            string name,
            Action<PdfWriter, PdfDocument> change,
            PdfWriterOptions? options = null
        )
        {
            options ??= new PdfWriterOptions { UsesObjectStreams = false };
            byte[] changed = PdfWritten.Append(name, signed, change, options);
            using PdfDocument document = PdfDocument.Open(changed);
            // A form that was made flat has no signatures.
            if (name == "later-7")
            {
                Assert.Empty(document.GetSignatures());
                return;
            }

            PdfSignatureReport report = Check(Assert.Single(document.GetSignatures()));
            Assert.Equal((PdfSignatureStatus.Intact, PdfSignatureCoverage.Revision), (report.Status, report.Coverage));
            Assert.Equal(expected, report.LaterChanges);
        }
    }

    [Fact]
    public void A_file_is_signed_by_several()
    {
        byte[] first = Sign(
                "several-1",
                s_form,
                new PdfSigning
                {
                    Signer = s_certificates.Signer,
                    FieldName = "sign",
                    Certification = PdfCertification.FormFilling,
                }
            ),
            second = Sign("several-2", first, new PdfSigning { Signer = new PdfSigner(s_certificates.Create("nistP256")) });

        using PdfDocument document = PdfDocument.Open(second);
        IReadOnlyList<PdfSignature> signatures = document.GetSignatures();
        Assert.Equal(["sign", "Signature"], signatures.Select(signature => signature.Field.Name));
        Assert.Equal([PdfCertification.FormFilling, null], signatures.Select(signature => signature.Certification));
        PdfSignatureReport one = Check(signatures[0]),
            other = Check(signatures[1]);
        Assert.Equal(
            (PdfSignatureStatus.Intact, PdfSignatureCoverage.Revision, PdfLaterChanges.Signatures),
            (one.Status, one.Coverage, one.LaterChanges)
        );
        Assert.Equal((PdfSignatureStatus.Intact, PdfSignatureCoverage.File), (other.Status, other.Coverage));
        Assert.Throws<InvalidOperationException>(() =>
            Sign("refused", first, new PdfSigning { Signer = s_certificates.Signer, Certification = PdfCertification.NoChanges })
        );
        Assert.Throws<InvalidOperationException>(() =>
            Sign("refused", first, new PdfSigning { Signer = s_certificates.Signer, FieldName = "sign" })
        );
        Assert.Throws<InvalidOperationException>(() =>
            Sign("refused", first, new PdfSigning { Signer = s_certificates.Signer, FieldName = "name" })
        );
    }

    [Theory]
    [InlineData("sign")]
    [InlineData(null)]
    public void A_signature_is_seen_upright_on_a_turned_page(string? field)
    {
        byte[] signed = Sign(
            $"seen-{field}",
            s_form,
            new PdfSigning
            {
                Signer = s_certificates.Signer,
                FieldName = field,
                Area = new RectD(10, 100, 20, 80),
                Draw = page =>
                {
                    Assert.Equal((20, 80), (page.Width, page.Height));
                    page.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 20, 10)), new SolidPaint(new ColorRgba(255, 0, 0, 255)));
                },
            }
        );

        using PixelBuffer picture = PdfWritten.Render(signed);
        Assert.Equal((100, 200), (picture.Width, picture.Height));
        // The upper end of the field, which lies elsewhere on the page than the new one's.
        int top = field is null ? 100 : 100,
            left = 10;
        Assert.Equal([255, 0, 0], picture.GetRow(0, top + 5).Slice((left + 10) * 4, 3).ToArray());
        Assert.Equal([255, 255, 255], picture.GetRow(0, top + 40).Slice((left + 10) * 4, 3).ToArray());
    }

    [Fact]
    public void An_encrypted_file_is_signed()
    {
        var options = new PdfWriterOptions
        {
            Encryption = new PdfEncryption { UserPassword = "a" },
            Signing = new PdfSigning { Signer = s_certificates.Signer, Reason = "why" },
        };
        byte[] signed = PdfWritten.Write("signed-encrypted", AddPage, options),
            twice = PdfWritten.Append(
                "signed-encrypted-2",
                signed,
                (_, _) => { },
                new PdfWriterOptions { Signing = new PdfSigning { Signer = s_certificates.Signer } },
                "a"
            );

        using PdfDocument document = PdfDocument.Open(twice, new PdfOpenOptions { Password = "a" });
        PdfSignatureReport[] reports = [.. document.GetSignatures().Select(Check)];
        Assert.Equal("why", document.GetSignatures()[0].Reason);
        Assert.Equal([PdfSignatureStatus.Intact, PdfSignatureStatus.Intact], reports.Select(report => report.Status));
        Assert.Equal([PdfSignatureCoverage.Revision, PdfSignatureCoverage.File], reports.Select(report => report.Coverage));
        Assert.Equal(PdfLaterChanges.Signatures, reports[0].LaterChanges);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("plain")]
    [InlineData("sha1")]
    public void Messages_of_other_programs_are_read(string kind)
    {
        byte[] file = Sign("foreign");
        (_, _, int at) = Split(file);
        (kind == "sha1" ? "/adbe.pkcs7.sha1    "u8 : "/adbe.pkcs7.detached"u8).CopyTo(
            file.AsSpan(file.AsSpan().IndexOf("/ETSI.CAdES.detached"u8))
        );
        (byte[] content, _, _) = Split(file);
        X509Certificate2 certificate = s_certificates.Create("rsa");
        if (kind == "sha1")
#pragma warning disable CA5350 // The format adbe.pkcs7.sha1 is made of it.
            content = SHA1.HashData(content);
#pragma warning restore CA5350
        var cms = new SignedCms(new ContentInfo(content), detached: kind != "sha1");
        var signer = new CmsSigner(
            kind == "key" ? SubjectIdentifierType.SubjectKeyIdentifier : SubjectIdentifierType.IssuerAndSerialNumber,
            certificate
        );
        if (kind != "plain")
            signer.SignedAttributes.Add(new Pkcs9SigningTime(DateTime.UtcNow));
        cms.ComputeSignature(signer);
        Encoding.ASCII.GetBytes(Convert.ToHexString(cms.Encode()), file.AsSpan(at + 1));

        PdfSignatureReport report = CheckOnly(file);

        Assert.Equal((PdfSignatureStatus.Intact, PdfSignatureCoverage.File), (report.Status, report.Coverage));
        Assert.Equal(certificate.Thumbprint, report.Signer!.Thumbprint);
        Assert.Equal(kind == "sha1" ? "SHA1" : "SHA256", report.Digest!.Value.Name);
    }

    [Theory]
    [InlineData("0102030405060708", "0102030405060708")]
    [InlineData("FF02030405060708", "00FF02030405060708")]
    [InlineData("0002030405060708", "02030405060708")]
    [InlineData("0080030405060708", "0080030405060708")]
    [InlineData("0000000000000005", "05")]
    [InlineData("0000000000000000", "00")]
    public void An_authority_is_asked_with_any_random_number(string nonce, string expected)
    {
        byte[] request = TimestampMessage.WriteRequest(HashAlgorithmName.SHA256, new byte[32], Convert.FromHexString(nonce));

        AsnReader reader = new AsnReader(request, AsnEncodingRules.DER).ReadSequence();
        reader.ReadInteger();
        reader.ReadSequence();
        Assert.Equal(expected, Convert.ToHexString(reader.ReadIntegerBytes().Span));
    }

    [Fact]
    public void An_authority_says_when_it_was_signed()
    {
        var time = new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);
        byte[] signed = Sign(
                "stamped",
                null,
                new PdfSigning { Signer = s_certificates.Signer, TimeAuthority = request => s_certificates.Answer(request, time) }
            ),
            twice = Sign(
                "stamped-2",
                signed,
                new PdfSigning { TimeAuthority = request => s_certificates.Answer(request, time.AddHours(1)) }
            );

        using PdfDocument document = PdfDocument.Open(twice);
        IReadOnlyList<PdfSignature> signatures = document.GetSignatures();
        PdfSignatureReport[] reports = [.. signatures.Select(Check)];
        Assert.Equal([false, true], signatures.Select(signature => signature.IsTimestamp));
        Assert.Equal([PdfSignatureStatus.Intact, PdfSignatureStatus.Intact], reports.Select(report => report.Status));
        Assert.Equal([time, time.AddHours(1)], reports.Select(report => report.Timestamp!.Time));
        Assert.All(
            reports,
            report =>
                Assert.Equal(
                    (PdfSignatureStatus.Intact, X509ChainStatusFlags.NoError),
                    (report.Timestamp!.Status, report.Timestamp.ChainStatus)
                )
        );
    }

    [Fact]
    public void A_time_before_there_were_certificates_is_no_time_of_theirs()
    {
        byte[] signed = Sign(
            "stamped-3",
            null,
            new PdfSigning
            {
                Signer = s_certificates.Signer,
                TimeAuthority = request => s_certificates.Answer(request, DateTimeOffset.MinValue),
            }
        );

        PdfTimestamp stamp = CheckOnly(signed).Timestamp!;

        Assert.Equal((PdfSignatureStatus.Intact, DateTimeOffset.MinValue), (stamp.Status, stamp.Time));
        Assert.True(stamp.ChainStatus.HasFlag(X509ChainStatusFlags.NotTimeValid));
    }

    [Fact]
    public void An_answer_that_is_none_is_refused()
    {
        byte[]? first = null;
        byte[] Repeat(byte[] request) => first ??= s_certificates.Answer(request, DateTimeOffset.UtcNow);
        var signing = new PdfSigning { TimeAuthority = Repeat };
        Sign("answered", null, signing);

        // The answer to another request.
        Assert.Throws<InvalidOperationException>(() => Sign("refused", null, signing));
        Assert.Throws<InvalidOperationException>(() =>
            Sign("refused", null, new PdfSigning { TimeAuthority = _ => [0x30, 0x05, 0x30, 0x03, 0x02, 0x01, 0x02] })
        );
        Assert.Throws<MalformedFileException>(() => Sign("refused", null, new PdfSigning { TimeAuthority = _ => [1, 2, 3] }));
    }

    [Fact]
    public void A_signature_in_another_place_covers_nothing()
    {
        // The words beside the message are others, and the message says what the first file was.
        byte[] signed = Sign("moved", null, new PdfSigning { Signer = s_certificates.Signer, Reason = "one" });
        string text = Encoding.Latin1.GetString(signed);
        int start = text.LastIndexOf(
            " 0 obj\n<<",
            text.IndexOf("/ByteRange", StringComparison.Ordinal),
            StringComparison.Ordinal
        );
        int number = int.Parse(
            text[(text.LastIndexOf('\n', start) + 1)..start],
            System.Globalization.CultureInfo.InvariantCulture
        );
        string dictionary = text[(start + 7)..text.IndexOf("endobj", start, StringComparison.Ordinal)]
            .Replace("(one)", "(two)", StringComparison.Ordinal);
        string last = text[text.LastIndexOf("startxref", StringComparison.Ordinal)..].Split('\n')[1];
        string root = System.Text.RegularExpressions.Regex.Match(text, @"/Root \d+ 0 R").Value;
        string added = $"{number} 0 obj\n{dictionary}endobj\n";
        text +=
            added
            + $"xref\n{number} 1\n{signed.Length:D10} 00000 n \ntrailer <<{root}/Size 99/Prev {last}>>\nstartxref\n{signed.Length + added.Length}\n%%EOF\n";

        using PdfDocument document = PdfDocument.Open(Encoding.Latin1.GetBytes(text));
        PdfSignature signature = Assert.Single(document.GetSignatures());
        PdfSignatureReport report = Check(signature);

        Assert.False(document.IsRepaired);
        Assert.Equal("two", signature.Reason);
        Assert.Equal((PdfSignatureStatus.Intact, PdfSignatureCoverage.Part), (report.Status, report.Coverage));
    }

    [Fact]
    public void What_a_page_draws_is_no_note()
    {
        // The content of the page is one of its notes too, which would make its change one of a note.
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 99 99]/Contents 4 0 R/Annots[4 0 R]>>",
            PdfFiles.Stream("/Subtype/Widget/FT/Sig", "0 0 9 9 re f")
        );
        byte[] signed = Sign("shadow", file, new PdfSigning { Signer = s_certificates.Signer });

        PdfSignatureReport report = CheckOnly(Add(signed, 4, PdfFiles.Stream("/Subtype/Widget/FT/Sig", "0 0 99 99 re f")));

        Assert.Equal(PdfSignatureCoverage.Revision, report.Coverage);
        Assert.True(report.LaterChanges.HasFlag(PdfLaterChanges.Contents), report.LaterChanges.ToString());
    }

    [Fact]
    public void A_field_that_only_its_place_knows_is_compared()
    {
        byte[] file = PdfFiles.Write(
            PdfFiles.Catalog,
            PdfFiles.Pages,
            "<</Type/Page/Parent 2 0 R/MediaBox[0 0 99 99]/Annots[4 0 R]>>",
            $"<<{Widget}/Parent 5 0 R/Rect[0 0 9 9]>>",
            "<</T(a)/FT/Tx/V(one)>>"
        );
        byte[] signed = Sign("orphan", file, new PdfSigning { Signer = s_certificates.Signer });

        PdfSignatureReport report = CheckOnly(Add(signed, 5, "<</T(a)/FT/Tx/V(two)>>"));

        Assert.Equal((PdfSignatureCoverage.Revision, PdfLaterChanges.Form), (report.Coverage, report.LaterChanges));
    }

    [Fact]
    public void An_action_that_becomes_a_field_is_compared()
    {
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/OpenAction 4 0 R>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            "<</S/URI/URI(a)>>"
        );
        byte[] signed = Sign("action", file, new PdfSigning { Signer = s_certificates.Signer });
        PdfReference[] notes = GetNotes(signed);
        string all = string.Concat(notes.Select(note => $"{note.Number} 0 R "));
        byte[] listed = Add(signed, 3, $"<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 100]/Annots[{all}4 0 R]>>"),
            changed = Add(listed, 4, "<</Type/Annot/Subtype/Widget/FT/Sig/S/URI/URI(b)>>");

        PdfSignatureReport report = CheckOnly(changed);

        Assert.Equal(PdfSignatureCoverage.Revision, report.Coverage);
        Assert.True(report.LaterChanges.HasFlag(PdfLaterChanges.Contents), report.LaterChanges.ToString());

        static PdfReference[] GetNotes(byte[] file)
        {
            using PdfDocument document = PdfDocument.Open(file);
            return [.. document.Pages[0].Dictionary.GetArray("Annots")!.Items.Cast<PdfReference>()];
        }
    }

    [Fact]
    public void Another_look_of_what_is_signed_is_none_of_a_signature()
    {
        byte[] signed = Sign("look", s_form, new PdfSigning { Signer = s_certificates.Signer, FieldName = "sign" });
        int value;
        using (PdfDocument document = PdfDocument.Open(signed))
            value = ((PdfReference)document.GetSignatures()[0].Node.Dictionary.GetWritten("V")!).Number;
        byte[] changed = Add(signed, 5, $"<<{Widget}/T(sign)/FT/Sig/Rect[100 10 180 30]/MK<</R 90/CA(Paid)>>/V {value} 0 R>>");

        PdfSignatureReport report = CheckOnly(changed);

        Assert.Equal((PdfSignatureCoverage.Revision, PdfLaterChanges.Contents), (report.Coverage, report.LaterChanges));
    }

    [Theory]
    [InlineData("1.2.840.113549.1.1.5", "SHA1")]
    [InlineData("1.2.840.113549.1.1.4", "MD5")]
    [InlineData("1.2.840.113549.1.1.10", "SHA1")]
    [InlineData("1.2.840.113549.1.1.1", "SHA256")]
    [InlineData("1.2.840.113549.1.1.13", "SHA256")]
    public void The_weaker_digest_is_told(string algorithm, string expected)
    {
        HashAlgorithmName? signed = CmsAlgorithms.FindSigned(new CmsAlgorithm(algorithm, default), HashAlgorithmName.SHA256);

        Assert.NotNull(signed);
        Assert.Equal(expected, CmsAlgorithms.GetWeaker(HashAlgorithmName.SHA256, signed).Name);
    }

    [Fact]
    public void A_flat_form_is_signed_in_a_new_field_only()
    {
        var signing = new PdfSigning { Signer = s_certificates.Signer };
        byte[] flat = PdfWritten.Append(
            "flat-signed",
            s_form,
            (writer, _) => writer.FlattenForm(),
            new PdfWriterOptions { Signing = signing }
        );

        Assert.Equal((PdfSignatureStatus.Intact, PdfSignatureCoverage.File), (CheckOnly(flat).Status, CheckOnly(flat).Coverage));
        Assert.Throws<InvalidOperationException>(() =>
            PdfWritten.Append(
                "refused",
                s_form,
                (writer, _) => writer.FlattenForm(),
                new PdfWriterOptions { Signing = signing with { FieldName = "sign" } }
            )
        );
    }

    [Theory]
    [InlineData("[0 10]")]
    [InlineData("[0 10 5 10]")]
    [InlineData("[0 10 20 99999999]")]
    [InlineData("[0 -1 20 5]")]
    [InlineData("(a)")]
    public void Ranges_that_are_none_cover_nothing(string ranges)
    {
        byte[] file = PdfFiles.Write(
            "<</Type/Catalog/Pages 2 0 R/AcroForm<</Fields[4 0 R]>>>>",
            PdfFiles.Pages,
            PdfFiles.Page,
            $"<</T(a)/FT/Sig/V<</Type/Sig/SubFilter/adbe.pkcs7.detached/ByteRange{ranges}/Contents<3000>>>>>"
        );

        PdfSignatureReport report = CheckOnly(file);

        Assert.Equal((PdfSignatureStatus.Damaged, PdfSignatureCoverage.Part), (report.Status, report.Coverage));
    }

    [Fact]
    public void A_place_that_is_too_small_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Sign(
                "refused",
                null,
                new PdfSigning
                {
                    Signer = new PdfSigner(s_certificates.Create("rsa")) { Chain = [s_certificates.Root] },
                    ReservedBytes = 1024,
                }
            )
        );

        Assert.Contains(nameof(PdfSigning.ReservedBytes), error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(10, "message", true)]
    [InlineData(11, "message", false)]
    [InlineData(10, "massage", false)]
    public void A_salt_of_any_length_is_checked(int salt, string message, bool isValid)
    {
        // Made by OpenSSL with a salt of ten bytes.
        const string Key =
            "MIHJAoHBAL4TwkzICAmr5cPi38fjW1/ZwJrnDLL8jej7yS5fzKaUxqeOH1vzuFQgyv2l03Clv3EwZQHG3epsNSYNO92+lU3iLCy+"
            + "BDaFR48VclkwoG+Dq5LnsimS5DuO6hFOdtgZKgOnWawhtPt24peElepaXLcWXXp7fRLqOCtzzxy2ztJS8fvAgH7dpVL4H4L1PMuK"
            + "bjJTkmZ4t9sXhbgF0ualrEgow075XuJkNrBT8XQDWm2Q1O2FioFmfpx9IR3rqBM6XwIDAQAB";
        const string Signature =
            "p8XVRVL9yz7OspLqWIVLByoqi8TkrR1nFPnvHpIBoMtd7C0EY4nZJlsLiI7WbLWUHFwqFoOpcTObryKB2kh7lrEt+gBBQlcP3o+N"
            + "bm+1+Yg91sLVQRHM/UBO7X0utvUCRAdT5jG9YDA53jNYSNhbEs2dD4iPa4eXT9bKD/8MVPdj9UFlotgno05c35RT4aez8LY+KJH4"
            + "PFwbIt6MVnHZ1rT5iYOTYMV+JHjwdVukTgwD2uSAt3ZoDzJnM5sL3jkO";
        using var key = RSA.Create();
        key.ImportRSAPublicKey(Convert.FromBase64String(Key), out _);

        Assert.Equal(
            isValid,
            PssSignature.Verify(
                key.ExportParameters(false),
                SHA256.HashData(Encoding.ASCII.GetBytes(message)),
                HashAlgorithmName.SHA256,
                salt,
                Convert.FromBase64String(Signature)
            )
        );
    }

    // Another object of a number, as a later save writes it.
    private static byte[] Add(byte[] file, int number, string value)
    {
        string text = Encoding.Latin1.GetString(file),
            last = text[text.LastIndexOf("startxref", StringComparison.Ordinal)..].Split('\n')[1],
            added = $"{number} 0 obj\n{value}\nendobj\n";
        return Encoding.Latin1.GetBytes(
            text
                + added
                + $"xref\n{number} 1\n{file.Length:D10} 00000 n \ntrailer <</Root 1 0 R/Size 99/Prev {last}>>\n"
                + $"startxref\n{file.Length + added.Length}\n%%EOF\n"
        );
    }

    private static void AddPage(PdfWriter writer) => writer.AddPage(100, 100).Dispose();

    private static byte[] Sign(string name, byte[]? file = null, PdfSigning? signing = null)
    {
        var options = new PdfWriterOptions
        {
            Signing = signing ?? new PdfSigning { Signer = s_certificates.Signer },
            UsesObjectStreams = false,
        };
        return file is null ? PdfWritten.Write(name, AddPage, options) : PdfWritten.Append(name, file, (_, _) => { }, options);
    }

    private static PdfSignatureReport Check(PdfSignature signature) =>
        signature.Check(new PdfSignatureCheck { TrustedRoots = [s_certificates.Root] }, TestContext.Current.CancellationToken);

    private static PdfSignatureReport CheckOnly(byte[] file)
    {
        using PdfDocument document = PdfDocument.Open(file);
        return Check(Assert.Single(document.GetSignatures()));
    }

    // What is signed, the message, and where that is.
    private static (byte[] Content, byte[] Message, int At) Split(byte[] file)
    {
        int at = file.AsSpan().IndexOf("/Contents <3"u8) + 10,
            end = at + file.AsSpan(at).IndexOf((byte)'>');
        byte[] padded = Convert.FromHexString(Encoding.ASCII.GetString(file, at + 1, end - at - 1));
        AsnDecoder.ReadEncodedValue(padded, AsnEncodingRules.BER, out _, out _, out int length);
        return ([.. file[..at], .. file[(end + 1)..]], padded[..length], at);
    }

    // A root, what it vouches for, and an authority for times.
    private sealed class TestCertificates
    {
        private readonly Dictionary<string, X509Certificate2> _known = [];

        internal TestCertificates()
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=Root", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            Root = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-1), DateTimeOffset.UtcNow.AddYears(5));
        }

        internal X509Certificate2 Root { get; }

        internal PdfSigner Signer => new(Create("rsa"));

        internal X509Certificate2 Create(string kind)
        {
            lock (_known)
            {
                if (!_known.TryGetValue(kind, out X509Certificate2? known))
                    _known.Add(kind, known = Make(kind));
                return known;
            }
        }

        internal byte[] Answer(byte[] request, DateTimeOffset time)
        {
            Assert.True(Rfc3161TimestampRequest.TryDecode(request, out Rfc3161TimestampRequest? asked, out _));
            var info = new Rfc3161TimestampTokenInfo(
                new Oid("1.2.3"),
                asked!.HashAlgorithmId,
                asked.GetMessageHash(),
                new byte[] { 7 },
                time,
                nonce: asked.GetNonce()
            );
            X509Certificate2 authority = Create("time");
            var cms = new SignedCms(new ContentInfo(new Oid("1.2.840.113549.1.9.16.1.4"), info.Encode()));
            var signer = new CmsSigner(authority) { DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1") };
            cms.ComputeSignature(signer);
            var writer = new AsnWriter(AsnEncodingRules.DER);
            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                    writer.WriteInteger(0);
                writer.WriteEncodedValue(cms.Encode());
            }

            return writer.Encode();
        }

        private X509Certificate2 Make(string kind)
        {
            CertificateRequest request;
            AsymmetricAlgorithm key;
            if (kind.StartsWith("nist", StringComparison.Ordinal))
            {
                var curve = ECDsa.Create(ECCurve.CreateFromFriendlyName(kind));
                key = curve;
                request = new CertificateRequest($"CN={kind}", curve, HashAlgorithmName.SHA256);
            }
            else
            {
                var rsa = RSA.Create(2048);
                key = rsa;
                request = new CertificateRequest($"CN={kind}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }

            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            if (kind == "time")
                request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.8")], true));
            using X509Certificate2 made = request.Create(
                Root.SubjectName,
                X509SignatureGenerator.CreateForRSA(Root.GetRSAPrivateKey()!, RSASignaturePadding.Pkcs1),
                Root.NotBefore,
                Root.NotAfter,
                [1, 2, 3, (byte)_known.Count]
            );
            return key is RSA own ? made.CopyWithPrivateKey(own) : made.CopyWithPrivateKey((ECDsa)key);
        }
    }
}
