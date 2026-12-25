using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The format that ssh-keygen writes by itself (OpenSSH's PROTOCOL.key). In the clear stand the cipher, how the passphrase makes
// its key, and the public half. The private section, encrypted or not, starts with a number written twice, which shows whether
// the passphrase was right, and holds the public half once more, the private one and the comment.
[Experimental("DRREMOTE001")]
internal static class OpenSshKeyFile
{
    public static ReadOnlySpan<byte> Label => "OPENSSH PRIVATE KEY"u8;

    private static ReadOnlySpan<byte> Magic => "openssh-key-v1\0"u8;

    public static bool Matches(ReadOnlySpan<byte> file) =>
        PemBlock.TryFind(file, out PemBlock block) && block.Label.SequenceEqual(Label);

    // False for a file whose clear part is damaged, too; loading it says how.
    public static bool IsEncrypted(ReadOnlySpan<byte> file)
    {
        try
        {
            using SecretBuffer content = Decode(file);
            return !ReadEnvelope(content.Span).CipherName.SequenceEqual("none"u8);
        }
        catch (Exception e) when (e is SshKeyException or RemoteProtocolException)
        {
            return false;
        }
    }

    // The public half stands in the clear whether the file is encrypted or not, and reading it takes no work that a limit would
    // have to bound. Null for a file whose clear part is damaged.
    public static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        try
        {
            using SecretBuffer content = Decode(file);
            return SshPublicKey.FromBlob(ReadEnvelope(content.Span).PublicBlob);
        }
        catch (Exception e) when (e is SshKeyException or RemoteProtocolException)
        {
            return null;
        }
    }

    public static SshPrivateKey Read(
        ReadOnlySpan<byte> file,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        using SecretBuffer content = Decode(file);
        try
        {
            Envelope envelope = ReadEnvelope(content.Span);
            SshPublicKey publicKey = SshPublicKey.FromBlob(envelope.PublicBlob);
            if (!publicKey.IsSupported)
            {
                throw KeyFileErrors.Unsupported("The type of the key", publicKey.KeyType);
            }

            // The private section holds a handle, with which only the device can sign. No passphrase would help.
            if (
                publicKey.SignatureAlgorithms[0]
                is SshSignatureAlgorithm.SecurityKeyEd25519
                    or SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
            )
            {
                throw KeyFileErrors.Unsupported(
                    "Signing with the key file of a security key",
                    publicKey.KeyType,
                    "Add the file to an agent with ssh-add and log in with the agent."
                );
            }

            OpenSshKeyCipher cipher = CipherOf(envelope);
            if (!cipher.Encrypts)
            {
                return ReadSection(envelope.Section, publicKey, isEncrypted: false);
            }

            using SecretBuffer section = Decrypt(envelope, cipher, passphrase, limits, cancellationToken);
            return ReadSection(section.Span, publicKey, isEncrypted: true);
        }
        catch (RemoteProtocolException e)
        {
            throw KeyFileErrors.Malformed(e.Message, e);
        }
    }

    private static SecretBuffer Decode(ReadOnlySpan<byte> file) =>
        PemBlock.TryFind(file, out PemBlock block)
            ? block.Decode()
            : throw KeyFileErrors.Malformed("The key file holds no PEM block.");

    private static Envelope ReadEnvelope(ReadOnlySpan<byte> content)
    {
        if (!content.StartsWith(Magic))
        {
            throw KeyFileErrors.Malformed("The key file is not of version 1 of OpenSSH's format.");
        }

        var reader = new WireReader(content[Magic.Length..], "The key file");
        ReadOnlySpan<byte> cipherName = reader.ReadString();
        ReadOnlySpan<byte> kdfName = reader.ReadString();
        ReadOnlySpan<byte> kdfOptions = reader.ReadString();
        uint count = reader.ReadUInt32();
        if (count != 1)
        {
            throw KeyFileErrors.Unsupported(
                "A key file with another number of keys than one",
                count.ToString(CultureInfo.InvariantCulture)
            );
        }

        ReadOnlySpan<byte> publicBlob = reader.ReadString();
        ReadOnlySpan<byte> section = reader.ReadString();
        return new Envelope
        {
            CipherName = cipherName,
            KdfName = kdfName,
            KdfOptions = kdfOptions,
            PublicBlob = publicBlob,
            Section = section,
            Tag = reader.ReadBytes(reader.Remaining),
        };
    }

    // The cipher, once the parts of the file fit it.
    private static OpenSshKeyCipher CipherOf(in Envelope envelope)
    {
        if (!OpenSshKeyCipher.TryGet(envelope.CipherName, out OpenSshKeyCipher? cipher))
        {
            throw KeyFileErrors.Unsupported("The encryption of the key file", envelope.CipherName);
        }

        bool derives = envelope.KdfName.SequenceEqual("bcrypt"u8);
        if (!derives && !envelope.KdfName.SequenceEqual("none"u8))
        {
            throw KeyFileErrors.Unsupported("The key derivation of the key file", envelope.KdfName);
        }

        if (derives != cipher.Encrypts)
        {
            throw KeyFileErrors.Malformed("The key file names a cipher or a key derivation, but not both.");
        }

        if (envelope.Section.IsEmpty || envelope.Section.Length % cipher.BlockSize != 0)
        {
            throw KeyFileErrors.Malformed("The key file's private section is not a whole number of blocks.");
        }

        return envelope.Tag.Length == cipher.TagSize
            ? cipher
            : throw KeyFileErrors.Malformed("What follows the key file's private section is not the tag of its cipher.");
    }

    // The private section. Everything that can be refused without the passphrase is refused before one is asked for.
    private static SecretBuffer Decrypt(
        in Envelope envelope,
        OpenSshKeyCipher cipher,
        RemoteSecret? passphrase,
        RemoteLimits limits,
        CancellationToken cancellationToken
    )
    {
        var options = new WireReader(envelope.KdfOptions, "The key file's key derivation");
        ReadOnlySpan<byte> salt = options.ReadString();
        uint rounds = options.ReadUInt32();
        options.ExpectEnd();
        if (salt.IsEmpty || rounds == 0)
        {
            throw KeyFileErrors.Malformed("The key file derives its key with an empty salt or without a round.");
        }

        if (rounds > limits.MaxKeyDerivationRounds)
        {
            throw KeyFileErrors.TooLarge(
                nameof(RemoteLimits.MaxKeyDerivationRounds),
                limits.MaxKeyDerivationRounds,
                string.Create(CultureInfo.InvariantCulture, $"the key file asks for {rounds} rounds of bcrypt")
            );
        }

        if (passphrase is null)
        {
            throw KeyFileErrors.PassphraseRequired();
        }

        // bcrypt takes no empty passphrase, so none has made a file.
        if (passphrase.Length == 0)
        {
            throw KeyFileErrors.WrongPassphrase();
        }

        using var derived = new SecretBuffer(cipher.KeySize + cipher.IvSize);
        BcryptPbkdf.Derive(passphrase.Span, salt, (int)rounds, derived.Span, cancellationToken);
        var section = new SecretBuffer(envelope.Section.Length);
        bool opened = false;
        try
        {
            opened = cipher.TryDecrypt(
                derived.Span[..cipher.KeySize],
                derived.Span[cipher.KeySize..],
                envelope.Section,
                envelope.Tag,
                section.Span
            );
        }
        finally
        {
            if (!opened)
            {
                section.Dispose();
            }
        }

        return opened ? section : throw KeyFileErrors.WrongPassphrase();
    }

    private static SshPrivateKey ReadSection(ReadOnlySpan<byte> section, SshPublicKey publicKey, bool isEncrypted)
    {
        var reader = new WireReader(section, "The key file's private section");
        uint check = reader.ReadUInt32();
        if (reader.ReadUInt32() != check)
        {
            throw isEncrypted
                ? KeyFileErrors.WrongPassphrase()
                : KeyFileErrors.Malformed("The two check numbers of the key file differ.");
        }

        if (reader.ReadText() != publicKey.KeyType)
        {
            throw HalvesDiffer();
        }

        SshPrivateKey key = publicKey.SignatureAlgorithms[0] switch
        {
            SshSignatureAlgorithm.Ed25519 => ReadEd25519(ref reader, publicKey),
            SshSignatureAlgorithm.EcdsaNistP256 or SshSignatureAlgorithm.EcdsaNistP384 or SshSignatureAlgorithm.EcdsaNistP521 =>
                ReadEcdsa(ref reader),
            SshSignatureAlgorithm.RsaSha512 => ReadRsa(ref reader),
            _ => throw new UnreachableException(),
        };
        if (key.PublicKey.Equals(publicKey))
        {
            return key;
        }

        key.Dispose();
        throw HalvesDiffer();
    }

    // The public key, then the seed and the public key once more in one string. The key is made from the seed, and the caller
    // holds what comes out against the file's public half, so all four are the same.
    private static SshPrivateKey ReadEd25519(ref WireReader reader, SshPublicKey publicKey)
    {
        ReadOnlySpan<byte> publicBytes = reader.ReadString();
        ReadOnlySpan<byte> seedAndPublic = reader.ReadString();
        string comment = ReadEnd(ref reader);
        ReadOnlySpan<byte> expected = publicKey.Blob.Span[^Ed25519.PublicKeySize..];
        if (
            seedAndPublic.Length != Ed25519.SeedSize + Ed25519.PublicKeySize
            || !seedAndPublic[Ed25519.SeedSize..].SequenceEqual(expected)
            || !publicBytes.SequenceEqual(expected)
        )
        {
            throw HalvesDiffer();
        }

        return SshPrivateKey.FromEd25519(seedAndPublic[..Ed25519.SeedSize], comment);
    }

    private static SshPrivateKey ReadEcdsa(ref WireReader reader)
    {
        string name = reader.ReadText();
        ReadOnlySpan<byte> point = reader.ReadString();
        ReadOnlySpan<byte> d = reader.ReadUnsignedMpint();
        string comment = ReadEnd(ref reader);

        // An empty point would be derived, and then agree with the file's public half by itself.
        return SshCurve.TryGet(name, out SshCurve? curve) && !point.IsEmpty
            ? SshPrivateKey.FromEcdsa(curve, point, d, comment)
            : throw HalvesDiffer();
    }

    // The modulus stands in front of the exponent here, and behind it in the public half.
    private static SshPrivateKey ReadRsa(ref WireReader reader)
    {
        ReadOnlySpan<byte> modulus = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> exponent = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> d = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> inverseQ = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> p = reader.ReadUnsignedMpint();
        ReadOnlySpan<byte> q = reader.ReadUnsignedMpint();
        string comment = ReadEnd(ref reader);
        return SshPrivateKey.FromRsa(modulus, exponent, d, p, q, inverseQ, comment);
    }

    // The comment, then 1, 2, 3 and so on up to the end of the section. As in OpenSSH their number is not looked at, because some
    // programs fill up a section that needs nothing with a whole block.
    private static string ReadEnd(ref WireReader reader)
    {
        string comment = reader.ReadText();
        byte expected = 1;
        while (!reader.End)
        {
            if (reader.ReadByte() != expected++)
            {
                throw KeyFileErrors.Malformed("The private section of the key file does not end in 1, 2, 3 and so on.");
            }
        }

        return comment;
    }

    private static SshKeyException HalvesDiffer() =>
        KeyFileErrors.Malformed("The public half in the key file is not the one of its private half.");

    // The parts of a decoded file. The tag is what follows the private section.
    private readonly ref struct Envelope
    {
        public ReadOnlySpan<byte> CipherName { get; init; }

        public ReadOnlySpan<byte> KdfName { get; init; }

        public ReadOnlySpan<byte> KdfOptions { get; init; }

        public ReadOnlySpan<byte> PublicBlob { get; init; }

        public ReadOnlySpan<byte> Section { get; init; }

        public ReadOnlySpan<byte> Tag { get; init; }
    }
}
