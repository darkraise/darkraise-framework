using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The PEM forms of other programs, which ssh-keygen writes with -m PEM and -m PKCS8: PKCS#8, encrypted or not, PKCS#1 for RSA and
// SEC 1 for ECDSA, the last two also in the traditional encrypted form. None of them has a comment.
[Experimental("DRREMOTE001")]
internal static class PemKeyFile
{
    private enum Form
    {
        Pkcs8,
        EncryptedPkcs8,
        Rsa,
        Ec,
    }

    // Whether the file is this reader's to judge: any PEM block but OpenSSH's own.
    public static bool Matches(ReadOnlySpan<byte> file) =>
        PemBlock.TryFind(file, out PemBlock block) && !block.Label.SequenceEqual(OpenSshKeyFile.Label);

    public static bool IsEncrypted(ReadOnlySpan<byte> file) =>
        PemBlock.TryFind(file, out PemBlock block)
        && (!block.Headers.IsEmpty || block.Label.SequenceEqual("ENCRYPTED PRIVATE KEY"u8));

    // An encrypted file of these forms shows nothing of its key, and does not open without a passphrase.
    public static SshPublicKey? ReadPublicHalf(ReadOnlySpan<byte> file, RemoteLimits limits)
    {
        try
        {
            using SshPrivateKey key = Read(file, passphrase: null, limits, CancellationToken.None);
            return key.PublicKey;
        }
        catch (SshKeyException)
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
        if (!PemBlock.TryFind(file, out PemBlock block))
        {
            throw KeyFileErrors.Malformed("The key file holds no PEM block.");
        }

        Form form = FormOf(block.Label);
        bool isTraditional = !block.Headers.IsEmpty;
        if (isTraditional && form is not (Form.Rsa or Form.Ec))
        {
            throw KeyFileErrors.Unsupported("The encryption of the key file", "header lines in front of PKCS#8");
        }

        using SecretBuffer content = block.Decode();
        if (isTraditional)
        {
            using SecretBuffer opened = TraditionalPemKey.Decrypt(block.Headers, content.Span, passphrase);
            return ReadKey(form, opened.Memory, isEncrypted: true);
        }

        if (form == Form.EncryptedPkcs8)
        {
            using SecretBuffer opened = EncryptedPkcs8.Decrypt(content.Memory, passphrase, limits, cancellationToken);
            return ReadKey(Form.Pkcs8, opened.Memory, isEncrypted: true);
        }

        return ReadKey(form, content.Memory, isEncrypted: false);
    }

    private static Form FormOf(ReadOnlySpan<byte> label) =>
        label.SequenceEqual("PRIVATE KEY"u8) ? Form.Pkcs8
        : label.SequenceEqual("ENCRYPTED PRIVATE KEY"u8) ? Form.EncryptedPkcs8
        : label.SequenceEqual("RSA PRIVATE KEY"u8) ? Form.Rsa
        : label.SequenceEqual("EC PRIVATE KEY"u8) ? Form.Ec
        : throw KeyFileErrors.Unsupported("The PEM block of the key file", label);

    // Nothing vouches for a decrypted key, so one that does not parse was decrypted with the wrong passphrase.
    private static SshPrivateKey ReadKey(Form form, ReadOnlyMemory<byte> der, bool isEncrypted)
    {
        try
        {
            return form switch
            {
                Form.Rsa => Asn1PrivateKey.ReadRsa(der, publicHalf: []),
                Form.Ec => Asn1PrivateKey.ReadEc(der, curve: null, publicHalf: []),
                _ => Asn1PrivateKey.ReadPkcs8(der),
            };
        }
        catch (AsnContentException e)
        {
            throw isEncrypted
                ? KeyFileErrors.WrongPassphrase(e)
                : KeyFileErrors.Malformed("The key in the key file is malformed.", e);
        }
    }
}
