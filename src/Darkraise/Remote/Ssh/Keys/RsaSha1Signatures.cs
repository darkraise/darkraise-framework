using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys;

// The signatures of the algorithm ssh-rsa: RSA with PKCS#1 v1.5 padding and SHA-1 (RFC 4253 section 6.6). They are made and
// checked here and nowhere else.
//
// SHA-1 no longer resists collisions, so the algorithm is for servers that have no other one, and only where the policy names
// it. Some systems, RHEL 9 and Fedora among them, let no program use such signatures. .NET says so with the exception that it
// also has for numbers that are no signature. After one of those the system is asked to sign with a key of its own, and only
// when it refuses that too is its policy the reason: on a system that signs, no bytes of a peer earn that message.
[Experimental("DRREMOTE001")]
internal static class RsaSha1Signatures
{
    // What a person is told on a system that makes no such signatures.
    public const string RefusedBySystem =
        "The cryptographic policy of this system refuses RSA signatures with SHA-1, which is what ssh-rsa stands for.";

    private const int TrialKeySize = 2048;

    private static readonly Lazy<bool> SystemSigns = new(TrySigning);

    // Whether `signature`, the bare number in as many bytes as the modulus has, is the key's over the data. It throws the
    // SshKeyException of a system that makes no such signatures, and what .NET throws on any other. `systemSigns` says whether
    // this system makes them at all; null asks the system, once a process.
    public static bool Verify(RSA key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, Func<bool>? systemSigns = null)
    {
        try
        {
            return key.VerifyData(data, signature, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException e) when (!IsAllowed(systemSigns))
        {
            throw Refused(e);
        }
    }

    // The bare number, in as many bytes as the modulus has. It throws as Verify does.
    public static byte[] Sign(RSA key, ReadOnlySpan<byte> data, Func<bool>? systemSigns = null)
    {
        try
        {
            return key.SignData(data, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException e) when (!IsAllowed(systemSigns))
        {
            throw Refused(e);
        }
    }

    // Whether this system makes and checks such signatures at all. The first time it makes a key to find out.
    public static bool IsAllowed(Func<bool>? systemSigns = null) => systemSigns?.Invoke() ?? SystemSigns.Value;

    private static bool TrySigning()
    {
        try
        {
            using RSA key = RSA.Create(TrialKeySize);
            return key.SignData("ssh-rsa"u8, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1).Length > 0;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static SshKeyException Refused(CryptographicException cause) => new(RefusedBySystem, SshKeyError.Unsupported, cause);
}
