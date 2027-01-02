using System.Buffers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Signatures.Cms;

namespace Darkraise.Pdf.Signatures;

/// <summary>Checks one signature (ISO 32000-2, 12.8).</summary>
internal sealed class SignatureChecker(
    PdfDocument document,
    PdfSignature signature,
    PdfSignatureCheck check,
    CancellationToken cancellationToken
)
{
    private readonly PdfFile _file = document.File;
    private readonly List<(long Start, long Length)> _ranges = [];

    internal PdfSignatureReport Check()
    {
        byte[] message = ((PdfString)signature.Dictionary["Contents"]).Bytes.ToArray();
        if (!ReadRanges())
            return new PdfSignatureReport
            {
                Status = PdfSignatureStatus.Damaged,
                Coverage = PdfSignatureCoverage.Part,
                LaterChanges = PdfLaterChanges.Unknown,
                ChainStatus = X509ChainStatusFlags.PartialChain,
            };
        (PdfSignatureCoverage coverage, PdfLaterChanges changes) = FindCoverage(message);
        PdfSignatureReport report;
        try
        {
            report = signature.IsTimestamp ? CheckTimestamp(message) : CheckMessage(message);
        }
        catch (MalformedFileException)
        {
            report = new PdfSignatureReport
            {
                Status = PdfSignatureStatus.Damaged,
                ChainStatus = X509ChainStatusFlags.PartialChain,
            };
        }

        return report with
        {
            Coverage = coverage,
            LaterChanges = changes,
        };
    }

    private PdfSignatureReport CheckMessage(byte[] bytes)
    {
        string? format = signature.Dictionary.GetName("SubFilter");
        if (format == "adbe.x509.rsa_sha1")
            return CheckPlain(bytes);
        if (format is not ("adbe.pkcs7.detached" or "adbe.pkcs7.sha1" or "ETSI.CAdES.detached"))
            return new PdfSignatureReport
            {
                Status = PdfSignatureStatus.Unsupported,
                ChainStatus = X509ChainStatusFlags.PartialChain,
            };
        SignedMessage message = SignedMessage.Read(bytes);
        var content = new IncrementalMessage(Digest);
        // The oldest way signs a digest of the file, which the message has with it.
        bool isIndirect = message.Content is { Length: > 0 };
        CmsResult result = message.Verify(isIndirect ? IncrementalMessage.FromBytes(message.Content!) : content);
        if (
            result == CmsResult.Valid
            && isIndirect
            && !message.Content.AsSpan().SequenceEqual(content.GetDigest(HashAlgorithmName.SHA1))
        )
            result = CmsResult.OtherContent;
        PdfTimestamp? stamp = ReadStamp(message);
        PdfSignatureReport report = Describe(message, result, stamp);
        return isIndirect && report.Digest is { } digest
            ? report with
            {
                Digest = CmsAlgorithms.GetWeaker(digest, HashAlgorithmName.SHA1),
            }
            : report;
    }

    private PdfTimestamp? ReadStamp(SignedMessage message)
    {
        if (message.Timestamp is not { } token)
            return null;
        try
        {
            var stamp = TimestampMessage.Read(token);
            CmsResult result = stamp.Verify(IncrementalMessage.FromBytes(message.Signature));
            return Describe(stamp, result);
        }
        catch (MalformedFileException)
        {
            return new PdfTimestamp(default, PdfSignatureStatus.Damaged, null, null, X509ChainStatusFlags.PartialChain);
        }
    }

    private PdfTimestamp Describe(TimestampMessage stamp, CmsResult result) =>
        new(
            stamp.Time,
            ToStatus(result),
            stamp.WeakestDigest,
            stamp.Message.Signer,
            CheckChain(stamp.Message.Signer, stamp.Message.Certificates, check.Time ?? stamp.Time, CmsOids.TimestampPurpose)
        );

    private PdfSignatureReport CheckTimestamp(byte[] bytes)
    {
        var stamp = TimestampMessage.Read(bytes);
        CmsResult result = stamp.Verify(new IncrementalMessage(Digest));
        PdfTimestamp time = Describe(stamp, result);
        return Describe(stamp.Message, result, time) with { Digest = time.Digest };
    }

    private PdfSignatureReport Describe(SignedMessage message, CmsResult result, PdfTimestamp? stamp) =>
        new()
        {
            Status = ToStatus(result),
            Signer = message.Signer,
            Certificates = message.Certificates.AsReadOnly(),
            Digest = message.WeakestDigest,
            Timestamp = stamp,
            ChainStatus = CheckChain(message.Signer, message.Certificates, GetTime(stamp), null),
        };

    // A time that nobody vouches for would let an old certificate that was stolen sign for ever.
    private DateTimeOffset GetTime(PdfTimestamp? stamp) =>
        check.Time
        ?? (
            stamp is { Status: PdfSignatureStatus.Intact, ChainStatus: X509ChainStatusFlags.NoError }
            && stamp.Digest != HashAlgorithmName.MD5
            && stamp.Digest != HashAlgorithmName.SHA1
                ? stamp.Time
                : DateTimeOffset.UtcNow
        );

    private PdfSignatureReport CheckPlain(byte[] bytes)
    {
        PdfString? written = signature.Dictionary["Cert"] as PdfString ?? signature.Dictionary.GetArray("Cert")?[0] as PdfString;
        if (written is null)
            return new PdfSignatureReport
            {
                Status = PdfSignatureStatus.Damaged,
                ChainStatus = X509ChainStatusFlags.PartialChain,
            };
        return SignedMessage.Guard(() =>
        {
            X509Certificate2 signer = X509CertificateLoader.LoadCertificate(written.Bytes);
            byte[] own = new System.Formats.Asn1.AsnReader(bytes, System.Formats.Asn1.AsnEncodingRules.BER).ReadOctetString();
            using RSA? key = signer.GetRSAPublicKey();
            bool isValid =
                key?.VerifyHash(Digest(HashAlgorithmName.SHA1), own, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1) == true;
            return new PdfSignatureReport
            {
                Status = isValid ? PdfSignatureStatus.Intact : PdfSignatureStatus.Changed,
                Signer = signer,
                Certificates = [signer],
                Digest = HashAlgorithmName.SHA1,
                ChainStatus = CheckChain(signer, [signer], GetTime(null), null),
            };
        });
    }

    private static PdfSignatureStatus ToStatus(CmsResult result) =>
        result switch
        {
            CmsResult.Valid => PdfSignatureStatus.Intact,
            CmsResult.OtherContent => PdfSignatureStatus.Changed,
            CmsResult.OtherSignature => PdfSignatureStatus.Forged,
            CmsResult.NoCertificate => PdfSignatureStatus.Damaged,
            _ => PdfSignatureStatus.Unsupported,
        };

    private X509ChainStatusFlags CheckChain(
        X509Certificate2? signer,
        List<X509Certificate2> others,
        DateTimeOffset time,
        string? purpose
    )
    {
        if (signer is null)
            return X509ChainStatusFlags.PartialChain;
        using var chain = new X509Chain();
        X509ChainPolicy policy = chain.ChainPolicy;
        policy.RevocationMode = check.IsOnline ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
        policy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        policy.DisableCertificateDownloads = !check.IsOnline;
        // Windows counts its times from the year 1601, and throws for an earlier one.
        var earliest = new DateTimeOffset(1601, 1, 2, 0, 0, 0, TimeSpan.Zero);
        policy.VerificationTime = (time < earliest ? earliest : time).LocalDateTime;
        policy.VerificationTimeIgnored = false;
        foreach (X509Certificate2 other in others)
            policy.ExtraStore.Add(other);
        if (purpose is not null)
            policy.ApplicationPolicy.Add(new Oid(purpose));
        if (check.TrustedRoots is { } roots)
        {
            policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            policy.CustomTrustStore.AddRange(roots);
        }

        try
        {
            if (chain.Build(signer))
                return X509ChainStatusFlags.NoError;
        }
        catch (CryptographicException)
        {
            return X509ChainStatusFlags.PartialChain;
        }

        X509ChainStatusFlags all = chain.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (sum, one) => sum | one.Status);
        return all == X509ChainStatusFlags.NoError ? X509ChainStatusFlags.PartialChain : all;
    }

    private bool ReadRanges()
    {
        const int MostRanges = 1000;
        if (
            signature.Dictionary.GetArray("ByteRange") is not { Count: >= 2 and <= 2 * MostRanges } written
            || written.Count % 2 != 0
        )
            return false;
        long after = 0;
        for (int i = 0; i < written.Count; i += 2)
        {
            if (
                written[i] is not PdfNumber { IsInteger: true } first
                || written[i + 1] is not PdfNumber { IsInteger: true } second
            )
                return false;
            long start = first.ToInt64(),
                length = second.ToInt64();
            if (start < after || length < 0 || start > _file.Source.Length || length > _file.Source.Length - start)
                return false;
            _ranges.Add((start, length));
            after = start + length;
        }

        return true;
    }

    private byte[] Digest(HashAlgorithmName name)
    {
        using var hash = IncrementalHash.CreateHash(name);
        byte[] block = ArrayPool<byte>.Shared.Rent(1 << 16);
        try
        {
            foreach ((long start, long length) in _ranges)
            {
                for (long at = start; at < start + length; )
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int read = _file.Source.ReadAt(at, block.AsSpan(0, (int)Math.Min(block.Length, start + length - at)));
                    if (read == 0)
                        throw new MalformedFileException("The PDF file became shorter while it was read.");
                    hash.AppendData(block, 0, read);
                    at += read;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }

        return hash.GetHashAndReset();
    }

    private (PdfSignatureCoverage, PdfLaterChanges) FindCoverage(byte[] message)
    {
        // Only the message itself may be left out, and only where this signature has it.
        if (_ranges is not [(0, > 0), (_, > 0)] || !IsGap(_ranges[0].Length, _ranges[1].Start, message) || _file.IsRebuilt)
            return (PdfSignatureCoverage.Part, PdfLaterChanges.Unknown);
        long end = _ranges[1].Start + _ranges[1].Length;
        if (end == _file.Source.Length)
            return (PdfSignatureCoverage.File, PdfLaterChanges.None);
        try
        {
            using PdfFile? before = _file.OpenRevision(end, cancellationToken);
            if (before is null || !HasSignature(before))
                return (PdfSignatureCoverage.Part, PdfLaterChanges.Unknown);
            return (PdfSignatureCoverage.Revision, new RevisionComparer(before, document, cancellationToken).Compare());
        }
        catch (FileFormatException)
        {
            return (PdfSignatureCoverage.Part, PdfLaterChanges.Unknown);
        }
    }

    // A signature may be copied to another place, with other words beside it.
    private bool HasSignature(PdfFile before)
    {
        FormNode field = signature.Node;
        int number = (field.Dictionary.GetWritten("V") as PdfReference)?.Number ?? 0;
        PdfObject written =
            number > 0 ? before.Load(number)
            : field.Number > 0 && before.Load(field.Number) is PdfDictionary old ? old["V"]
            : PdfNull.Instance;
        return RevisionComparer.IsSame(written, signature.Dictionary, _file.Structure);
    }

    private bool IsGap(long start, long end, byte[] message)
    {
        long length = end - start;
        // Two digits for each byte, and the signs around them. Few programs write blanks between them.
        if (length < 2 || length > (4L * message.Length) + 2)
            return false;
        _file.Structure.Charge(length);
        byte[] gap = new byte[length];
        int done = 0;
        for (int read; done < gap.Length && (read = _file.Source.ReadAt(start + done, gap.AsSpan(done))) > 0; )
            done += read;
        if (gap[0] != '<' || gap[^1] != '>')
            return false;
        int digits = 0;
        foreach (byte one in gap.AsSpan(1, gap.Length - 2))
        {
            if (PdfReader.IsBlank(one))
                continue;
            if (!char.IsAsciiHexDigit((char)one) || digits / 2 >= message.Length)
                return false;
            int value = Convert.ToInt32(((char)one).ToString(), 16);
            if (value != (digits % 2 == 0 ? message[digits / 2] >> 4 : message[digits / 2] & 15))
                return false;
            digits++;
        }

        return (digits + 1) / 2 == message.Length;
    }
}
