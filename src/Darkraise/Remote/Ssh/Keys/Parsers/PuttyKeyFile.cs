using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The format that PuTTYgen writes, a .ppk file (appendix C of PuTTY's manual), in its versions 2 and 3. It is lines of text: in
// the clear stand the algorithm, the comment and the public half, or a certificate in its place, then how the passphrase makes
// the keys. The private half, encrypted or not, is under a MAC over all of the file that counts, so nothing in it is looked at
// before the MAC was found right, and a wrong one means a wrong passphrase. What follows the MAC is ignored, as PuTTY does.
[Experimental("DRREMOTE001")]
internal static class PuttyKeyFile
{
    // What PuTTYgen makes and this module signs with, each plain or in a certificate.
    private static readonly string[] KeyTypes =
    [
        SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.Ed25519),
        SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.EcdsaNistP256),
        SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.EcdsaNistP384),
        SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.EcdsaNistP521),
        SshSignatureAlgorithms.KeyTypeOf(SshSignatureAlgorithm.RsaSha512),
    ];

    // Whatever the version: that is judged by loading the file.
    public static bool Matches(ReadOnlySpan<byte> file) => file.StartsWith(PuttyKeyFileReader.Prefix);

    // False for a file whose clear part is damaged or of another version, too; loading it says how.
    public static bool IsEncrypted(ReadOnlySpan<byte> file)
    {
        try
        {
            using ClearPart clear = ReadClearPart(file, out _);
            return !clear.Encryption.SequenceEqual("none"u8);
        }
        catch (SshKeyException)
        {
            return false;
        }
    }

    // The public half stands in the clear whether the file is encrypted or not. Null for a file whose clear part is damaged or of
    // another version. A key of a type that this reader does not load is shown all the same.
    public static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        try
        {
            using ClearPart clear = ReadClearPart(file, out _);
            return PublicKeyOf(AlgorithmOf(clear), clear.PublicBlob.Span, limits, out _);
        }
        catch (SshKeyException)
        {
            return null;
        }
    }

    // The certificate that stands in the place of the public half, whatever its role: whoever takes it looks at that. Null for a
    // file that stores none, and where ReadPublicHalf gives null.
    public static SshCertificate? ReadCertificate(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        try
        {
            using ClearPart clear = ReadClearPart(file, out _);
            _ = PublicKeyOf(AlgorithmOf(clear), clear.PublicBlob.Span, limits, out SshCertificate? certificate);
            return certificate;
        }
        catch (SshKeyException)
        {
            return null;
        }
    }

    // The key, with the certificate that the file stores. A file whose certificate does not load is refused, for it has no other
    // public half. Everything that can be refused without the passphrase is refused before one is asked for.
    public static SshPrivateKey Read(
        ReadOnlySpan<byte> file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        using ClearPart clear = ReadClearPart(file, out PuttyKeyFileReader reader);
        string algorithm = AlgorithmOf(clear);
        CheckAlgorithm(algorithm);
        SshPublicKey publicKey = PublicKeyOf(algorithm, clear.PublicBlob.Span, limits, out SshCertificate? certificate);
        bool isEncrypted = clear.Encryption.SequenceEqual("aes256-cbc"u8);
        if (!isEncrypted && !clear.Encryption.SequenceEqual("none"u8))
        {
            throw KeyFileErrors.Unsupported(
                "The encryption of the PuTTY key file",
                clear.Encryption,
                "Load the file in the program that wrote it and save it with aes256-cbc, which PuTTYgen uses."
            );
        }

        PuttyKeyFileArgon2? argon2 = isEncrypted && clear.Version == 3 ? PuttyKeyFileArgon2.Read(ref reader, limits) : null;
        using SecretBuffer stored = reader.ReadLines("Private-Lines");
        Span<byte> mac = stackalloc byte[PuttyKeyFileCipher.MacSize(clear.Version)];
        if (reader.ReadHex("Private-MAC", mac) != mac.Length)
        {
            throw KeyFileErrors.Malformed("The Private-MAC of the PuTTY key file is too short.");
        }

        if (!isEncrypted)
        {
            using SecretBuffer macKey = PuttyKeyFileCipher.PlainMacKey(clear.Version);
            return HasMac(mac, macKey.Span, clear, stored.Span)
                ? ReadPrivatePart(publicKey, certificate, stored.Span, CommentOf(clear))
                : throw KeyFileErrors.Malformed(
                    "The PuTTY key file was changed after it was written: its MAC is not that of its content."
                );
        }

        PemCipher.CheckLength(stored.Span);
        if (passphrase is null)
        {
            throw KeyFileErrors.PassphraseRequired();
        }

        using SecretBuffer keys = PuttyKeyFileCipher.DeriveKeys(argon2, passphrase.Span, cancellationToken);
        using SecretBuffer privatePart = PuttyKeyFileCipher.Decrypt(keys, stored.Span);
        return HasMac(mac, PuttyKeyFileCipher.MacKeyOf(keys), clear, privatePart.Span)
            ? ReadPrivatePart(publicKey, certificate, privatePart.Span, CommentOf(clear))
            : throw KeyFileErrors.WrongPassphrase();
    }

    // The key of a private part that is in the clear and whose MAC was found right. `algorithm` and `publicBlob` are what the
    // file has in its first line and its public lines.
    public static SshPrivateKey ReadPrivatePart(
        string algorithm,
        ReadOnlySpan<byte> publicBlob,
        ReadOnlySpan<byte> privatePart,
        string comment,
        RemoteLimits limits
    )
    {
        CheckAlgorithm(algorithm);
        SshPublicKey publicKey = PublicKeyOf(algorithm, publicBlob, limits, out SshCertificate? certificate);
        return ReadPrivatePart(publicKey, certificate, privatePart, comment);
    }

    private static ClearPart ReadClearPart(ReadOnlySpan<byte> file, out PuttyKeyFileReader reader)
    {
        reader = new PuttyKeyFileReader(file);
        int version = reader.ReadVersion(out ReadOnlySpan<byte> algorithm);
        ReadOnlySpan<byte> encryption = reader.ReadHeader("Encryption");
        ReadOnlySpan<byte> comment = reader.ReadHeader("Comment");
        return new ClearPart
        {
            Version = version,
            Algorithm = algorithm,
            Encryption = encryption,
            Comment = comment,
            PublicBlob = reader.ReadLines("Public-Lines"),
        };
    }

    private static string AlgorithmOf(in ClearPart clear) => Encoding.UTF8.GetString(clear.Algorithm);

    private static string CommentOf(in ClearPart clear) => Encoding.UTF8.GetString(clear.Comment);

    private static bool HasMac(
        ReadOnlySpan<byte> expected,
        ReadOnlySpan<byte> macKey,
        in ClearPart clear,
        ReadOnlySpan<byte> privatePart
    ) =>
        PuttyKeyFileCipher.HasMac(
            expected,
            macKey,
            clear.Algorithm,
            clear.Encryption,
            clear.Comment,
            clear.PublicBlob.Span,
            privatePart
        );

    // The public half: the key in the blob or, when the algorithm is a certificate's, the one that the certificate in the blob
    // certifies.
    private static SshPublicKey PublicKeyOf(
        string algorithm,
        ReadOnlySpan<byte> blob,
        RemoteLimits limits,
        out SshCertificate? certificate
    )
    {
        string? certified = CertifiedTypeOf(algorithm);
        certificate = certified is null ? null : CertificateOf(blob, limits);
        SshPublicKey key = certificate?.Key ?? SshPublicKey.FromBlob(blob);
        return key.KeyType == (certified ?? algorithm)
            ? key
            : throw KeyFileErrors.Malformed("The public half in the PuTTY key file is of another type than its first line says.");
    }

    // The type of the key in a certificate of this type, or null when it is none that PuTTYgen puts into a file.
    private static string? CertifiedTypeOf(string algorithm)
    {
        foreach (string keyType in KeyTypes)
        {
            if (SshSignatureAlgorithms.CertificateTypeOf(keyType) == algorithm)
            {
                return keyType;
            }
        }

        return null;
    }

    private static void CheckAlgorithm(string algorithm)
    {
        if (!KeyTypes.Contains(algorithm) && CertifiedTypeOf(algorithm) is null)
        {
            throw KeyFileErrors.Unsupported(
                "The algorithm of the PuTTY key file",
                algorithm,
                "Make a new key with PuTTYgen, of type Ed25519, ECDSA or RSA."
            );
        }
    }

    private static SshCertificate CertificateOf(ReadOnlySpan<byte> blob, RemoteLimits limits)
    {
        try
        {
            return SshCertificate.FromBlob(blob, limits);
        }
        catch (SshKeyException e) when (e.Reason is not (SshKeyError.TooLarge or SshKeyError.TooSmall))
        {
            throw KeyFileErrors.Malformed($"The certificate in the PuTTY key file does not load. {e.Message}", e);
        }
    }

    // What follows the numbers of the key is the padding up to a whole block.
    private static SshPrivateKey ReadPrivatePart(
        SshPublicKey publicKey,
        SshCertificate? certificate,
        ReadOnlySpan<byte> privatePart,
        string comment
    )
    {
        try
        {
            var reader = new WireReader(privatePart, "The PuTTY key file's private part");
            var blob = new WireReader(publicKey.Blob.Span, "The PuTTY key file's public part");
            _ = blob.ReadString();
            SshPrivateKey key = publicKey.SignatureAlgorithms[0] switch
            {
                SshSignatureAlgorithm.Ed25519 => ReadEd25519(ref reader, comment),
                SshSignatureAlgorithm.EcdsaNistP256
                or SshSignatureAlgorithm.EcdsaNistP384
                or SshSignatureAlgorithm.EcdsaNistP521 => ReadEcdsa(ref reader, ref blob, comment),
                SshSignatureAlgorithm.RsaSha512 => ReadRsa(ref reader, ref blob, comment),
                _ => throw new UnreachableException(),
            };
            if (key.PublicKey.Equals(publicKey))
            {
                key.Take(certificate, failure: null);
                return key;
            }

            key.Dispose();
            throw HalvesDiffer();
        }
        catch (RemoteProtocolException e)
        {
            throw KeyFileErrors.Malformed(e.Message, e);
        }
    }

    // PuTTY up to 0.74 wrote the seed as a little-endian number and dropped the zero bytes at its end, so one key in 256 has a
    // shorter one.
    private static SshPrivateKey ReadEd25519(ref WireReader reader, string comment)
    {
        ReadOnlySpan<byte> stored = reader.ReadString();
        if (stored.Length > Ed25519.SeedSize)
        {
            throw KeyFileErrors.Malformed("The Ed25519 key in the PuTTY key file is longer than 32 bytes.");
        }

        using var seed = new SecretBuffer(Ed25519.SeedSize);
        stored.CopyTo(seed.Span);
        return SshPrivateKey.FromEd25519(seed.Span, comment);
    }

    private static SshPrivateKey ReadEcdsa(ref WireReader reader, ref WireReader publicBlob, string comment)
    {
        string name = publicBlob.ReadText();
        ReadOnlySpan<byte> point = publicBlob.ReadString();
        return SshCurve.TryGet(name, out SshCurve? curve)
            ? SshPrivateKey.FromEcdsa(curve, point, reader.ReadUnsignedMpint(), comment)
            : throw HalvesDiffer();
    }

    private static SshPrivateKey ReadRsa(ref WireReader reader, ref WireReader publicBlob, string comment)
    {
        ReadOnlySpan<byte> exponent = publicBlob.ReadUnsignedMpint();
        ReadOnlySpan<byte> modulus = publicBlob.ReadUnsignedMpint();
        ReadOnlySpan<byte> d = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> p = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> q = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> inverseQ = reader.ReadUnsignedMpint();
        return SshPrivateKey.FromRsa(modulus, exponent, d, p, q, inverseQ, comment);
    }

    private static SshKeyException HalvesDiffer() =>
        KeyFileErrors.Malformed("The public half in the PuTTY key file is not the one of its private half.");

    // What stands in front of the private half, encrypted or not. The three values are kept as they stand in the file, because
    // the MAC is over their bytes.
    private readonly ref struct ClearPart
    {
        public int Version { get; init; }

        public ReadOnlySpan<byte> Algorithm { get; init; }

        public ReadOnlySpan<byte> Encryption { get; init; }

        public ReadOnlySpan<byte> Comment { get; init; }

        public SecretBuffer PublicBlob { get; init; }

        public void Dispose() => PublicBlob.Dispose();
    }
}
