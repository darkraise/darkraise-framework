using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// PKCS#8's encrypted form (RFC 5958 section 3) under PBES2 (RFC 8018 appendix A.4), with PBKDF2 and AES in CBC mode. The
// platform has an import for it, which is not used: it runs any number of iterations that a file asks for, and it takes the older
// schemes of MD5 with DES.
[Experimental("DRREMOTE001")]
internal static class EncryptedPkcs8
{
    private const string Encryption = "The encryption of the key file";

    // The PrivateKeyInfo inside. Everything that can be refused without the passphrase is refused before one is asked for.
    public static SecretBuffer Decrypt(
        ReadOnlyMemory<byte> der,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        Scheme scheme = Read(der, limits);
        PemCipher.CheckLength(scheme.Data.Span);
        if (passphrase is null)
        {
            throw KeyFileErrors.PassphraseRequired();
        }

        // Nothing interrupts the platform's PBKDF2, so this is the last moment to give up.
        cancellationToken.ThrowIfCancellationRequested();
        using var key = new SecretBuffer(scheme.KeySize);
        Rfc2898DeriveBytes.Pbkdf2(passphrase.Span, scheme.Salt.Span, key.Span, scheme.Iterations, scheme.Prf);
        return PemCipher.Decrypt(key.Span, scheme.Iv.Span, scheme.Data.Span);
    }

    private static Scheme Read(ReadOnlyMemory<byte> der, RemoteLimits limits)
    {
        try
        {
            AsnReader info = Asn1PrivateKey.OpenSequence(der);
            AsnReader algorithm = info.ReadSequence();
            ReadOnlyMemory<byte> data = Asn1PrivateKey.ReadOctets(info);
            info.ThrowIfNotEmpty();

            string type = algorithm.ReadObjectIdentifier();
            if (type != KeyFileOids.Pbes2)
            {
                throw KeyFileErrors.Unsupported(Encryption, KeyFileOids.NameOf(type));
            }

            AsnReader parameters = algorithm.ReadSequence();
            algorithm.ThrowIfNotEmpty();
            AsnReader derivation = parameters.ReadSequence();
            AsnReader cipher = parameters.ReadSequence();
            parameters.ThrowIfNotEmpty();

            (int keySize, ReadOnlyMemory<byte> iv) = ReadCipher(cipher);
            string kdf = derivation.ReadObjectIdentifier();
            if (kdf != KeyFileOids.Pbkdf2)
            {
                throw KeyFileErrors.Unsupported("The key derivation of the key file", KeyFileOids.NameOf(kdf));
            }

            AsnReader pbkdf2 = derivation.ReadSequence();
            derivation.ThrowIfNotEmpty();
            ReadOnlyMemory<byte> salt = Asn1PrivateKey.ReadOctets(pbkdf2);
            if (salt.IsEmpty)
            {
                throw KeyFileErrors.Malformed("The key file derives its key with an empty salt.");
            }

            int iterations = ReadIterations(pbkdf2, limits);

            // The length of the key may be named beside the cipher, which has only one.
            if (Asn1PrivateKey.IsNext(pbkdf2, Asn1Tag.Integer) && !(pbkdf2.TryReadInt32(out int declared) && declared == keySize))
            {
                throw KeyFileErrors.Malformed("The key file derives a key of another length than its cipher takes.");
            }

            HashAlgorithmName prf = ReadPrf(pbkdf2);
            return new Scheme(salt, iterations, prf, keySize, iv, data);
        }
        catch (AsnContentException e)
        {
            throw KeyFileErrors.Malformed("The encrypted key in the key file is malformed.", e);
        }
    }

    private static (int KeySize, ReadOnlyMemory<byte> Iv) ReadCipher(AsnReader cipher)
    {
        string oid = cipher.ReadObjectIdentifier();
        int keySize = oid switch
        {
            KeyFileOids.Aes128Cbc => 16,
            KeyFileOids.Aes192Cbc => 24,
            KeyFileOids.Aes256Cbc => 32,
            _ => throw KeyFileErrors.Unsupported(Encryption, KeyFileOids.NameOf(oid)),
        };
        ReadOnlyMemory<byte> iv = Asn1PrivateKey.ReadOctets(cipher);
        cipher.ThrowIfNotEmpty();
        return iv.Length == PemCipher.BlockSize ? (keySize, iv) : throw new AsnContentException("An IV of AES has 16 bytes.");
    }

    // The number may be of any size, so what no int holds is judged by its sign.
    private static int ReadIterations(AsnReader pbkdf2, RemoteLimits limits)
    {
        bool fits = pbkdf2.TryReadInt32(out int iterations);
        if (fits ? iterations < 1 : pbkdf2.ReadIntegerBytes().Span[0] >= 0x80)
        {
            throw KeyFileErrors.Malformed("The key file derives its key with less than one iteration.");
        }

        if (!fits || iterations > limits.MaxKeyDerivationIterations)
        {
            string count = fits ? iterations.ToString(CultureInfo.InvariantCulture) : "more than 2,147,483,647";
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyDerivationIterations),
                limits.MaxKeyDerivationIterations,
                $"the key file asks for {count} iterations of PBKDF2"
            );
        }

        return iterations;
    }

    // Left out, it is HMAC with SHA-1.
    private static HashAlgorithmName ReadPrf(AsnReader pbkdf2)
    {
        if (!pbkdf2.HasData)
        {
            return HashAlgorithmName.SHA1;
        }

        AsnReader prf = pbkdf2.ReadSequence();
        pbkdf2.ThrowIfNotEmpty();
        string oid = prf.ReadObjectIdentifier();
        if (prf.HasData)
        {
            prf.ReadNull();
            prf.ThrowIfNotEmpty();
        }

        return oid switch
        {
            KeyFileOids.HmacSha1 => HashAlgorithmName.SHA1,
            KeyFileOids.HmacSha256 => HashAlgorithmName.SHA256,
            KeyFileOids.HmacSha384 => HashAlgorithmName.SHA384,
            KeyFileOids.HmacSha512 => HashAlgorithmName.SHA512,
            _ => throw KeyFileErrors.Unsupported("The key derivation of the key file", KeyFileOids.NameOf(oid)),
        };
    }

    // What the file says in the clear about how its key is encrypted, and the encrypted key.
    private readonly record struct Scheme(
        ReadOnlyMemory<byte> Salt,
        int Iterations,
        HashAlgorithmName Prf,
        int KeySize,
        ReadOnlyMemory<byte> Iv,
        ReadOnlyMemory<byte> Data
    );
}
