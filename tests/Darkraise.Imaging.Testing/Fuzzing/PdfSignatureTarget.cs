using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Pdf;
using Darkraise.Pdf.Signatures;
using Darkraise.Pdf.Signatures.Cms;
using Darkraise.Pdf.Writing;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>pdf-signature</c> target: the input is a PDF file whose signatures are checked, and which is then signed, or the
/// message of a signature. A file that was signed last is covered whole, and the signatures before it are not.
/// </summary>
public static class PdfSignatureTarget
{
    /// <summary>A larger file returns before the reader.</summary>
    public const int MaxFileBytes = 65_536;

    private const int MostSignatures = 4;

    // Made when they are first used: the fuzzer's own memory is not there yet when the targets are listed.
    private static readonly Lazy<PdfLimits> Limits = new(() =>
        new PdfLimits
        {
            MaxStructureBytes = 1 << 23,
            MaxStreamBytes = 1 << 20,
            MaxContentBytes = 1 << 22,
            MaxPages = 1_000,
        }
    );

    private static readonly Lazy<PdfSigner> Signer = new(() =>
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Fuzz", key, HashAlgorithmName.SHA256);
        return new PdfSigner(request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddYears(100)));
    });

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "pdf-signature",
            ["Darkraise.Pdf"],
            [
                "src/Darkraise/Pdf",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PdfSignatureTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1 << 22, IdentifyBudget: 1 << 25, BufferBudget: 1 << 27, HeapCeiling: 1 << 28),
            "pdf-signature.dict",
            false,
            Run,
            error => error is FileFormatException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        if (input.Span.StartsWith((byte)0x30))
        {
            CheckMessage(input);
            return;
        }

        using PdfDocument document = Open(input, context.CancellationToken);
        context.MarkIdentifyDone();
        PdfSignature[] before = [.. document.GetSignatures(context.CancellationToken)];
        foreach (PdfSignature signature in before.Take(MostSignatures))
            Check(signature, context.CancellationToken);
        CheckSigning(document, before.Length, context.CancellationToken);
    }

    private static void CheckMessage(ReadOnlyMemory<byte> input)
    {
        SignedMessage message = SignedMessage.Read(input);
        message.Verify(IncrementalMessage.FromBytes(input));
        if (message.Content is { } content)
            message.Verify(IncrementalMessage.FromBytes(content));
        if (message.ContentType == CmsOids.TimestampInfo)
            TimestampMessage.Read(input).Verify(IncrementalMessage.FromBytes(input));
    }

    private static void CheckSigning(PdfDocument document, int before, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        try
        {
            var options = new PdfWriterOptions
            {
                Signing = new PdfSigning { Signer = Signer.Value, ReservedBytes = 1024 },
            };
            using var writer = PdfWriter.Append(document, output, options, cancellationToken);
            if (writer.PageCount == 0)
                return;
            writer.Finish();
        }
        catch (FileFormatException)
        {
            return;
        }

        using PdfDocument signed = Open(output.ToArray(), cancellationToken);
        PdfSignature[] all = [.. signed.GetSignatures(cancellationToken)];
        // A damaged file is written anew and not added to, and what it called a signature may be another object too.
        if (signed.IsRepaired || (document.IsRepaired ? all.Length == 0 : all.Length != before + 1))
            throw new InvalidOperationException($"Of {before} signatures and a new one {all.Length} are there.");
        PdfSignatureReport[] reports = [.. all.Select(one => Check(one, cancellationToken))];
        if (reports.Count(one => one.Coverage == PdfSignatureCoverage.File && one.Status == PdfSignatureStatus.Intact) != 1)
            throw new InvalidOperationException("The new signature is not the one that covers the file.");
    }

    private static PdfSignatureReport Check(PdfSignature signature, CancellationToken cancellationToken) =>
        signature.Check(
            new PdfSignatureCheck { TrustedRoots = [], Time = DateTimeOffset.UnixEpoch.AddYears(56) },
            cancellationToken
        );

    private static PdfDocument Open(ReadOnlyMemory<byte> file, CancellationToken cancellationToken) =>
        PdfDocument.Open(file, new PdfOpenOptions { Limits = Limits.Value }, cancellationToken);
}
