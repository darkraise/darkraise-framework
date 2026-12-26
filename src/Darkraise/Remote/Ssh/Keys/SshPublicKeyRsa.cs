using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys;

// An ssh-rsa key (RFC 4253 section 6.6), which signs with PKCS#1 v1.5 padding and either hash of RFC 8332, or with SHA-1 for a
// server that knows neither.
[Experimental("DRREMOTE001")]
internal sealed class SshPublicKeyRsa : SshPublicKeyMaterial
{
    // OpenSSH's bounds. SshAlgorithms.MinimumRsaKeySize raises the lower one for a connection.
    private const int MinModulusBits = 1024;
    private const int MaxModulusBits = 16_384;

    // OpenSSL takes no longer exponent once the modulus passes 3,072 bits.
    private const int MaxExponentSize = 8;

    private readonly Lock _gate = new();

    // Used under the lock.
    private readonly Lazy<RSA> _key;

    private SshPublicKeyRsa(byte[] exponent, byte[] modulus)
    {
        KeySize = BitLength(modulus);
        _key = new Lazy<RSA>(() => RSA.Create(new RSAParameters { Exponent = exponent, Modulus = modulus }));
    }

    public override int KeySize { get; }

    // The numbers are read strictly. A reader that takes a zero byte in front of one gives the key a second blob, under which
    // neither a known_hosts line nor a revocation finds it.
    public static SshPublicKeyRsa Read(ref WireReader fields)
    {
        ReadOnlySpan<byte> exponent = fields.ReadUnsignedMpint(strict: true);
        ReadOnlySpan<byte> modulus = fields.ReadUnsignedMpint(strict: true);
        int bits = BitLength(modulus);
        if (bits > MaxModulusBits)
        {
            throw new SshKeyException(
                string.Create(CultureInfo.InvariantCulture, $"An ssh-rsa key has a modulus of at most {MaxModulusBits} bits."),
                SshKeyError.TooLarge
            );
        }

        if (!IsOdd(modulus))
        {
            throw new SshKeyException("An ssh-rsa key has an odd modulus.", SshKeyError.Malformed);
        }

        if (exponent.Length > MaxExponentSize || !IsOdd(exponent) || exponent is [1])
        {
            throw new SshKeyException(
                "An ssh-rsa key has an odd exponent of at least 3 and at most 64 bits.",
                SshKeyError.Malformed
            );
        }

        // Last, because it says that nothing else is wrong with the key.
        if (bits < MinModulusBits)
        {
            throw new SshKeyException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The ssh-rsa key has {bits} bits, and at least {MinModulusBits} are needed."
                ),
                SshKeyError.TooSmall
            )
            {
                ShortRsaKeySize = bits,
            };
        }

        return new SshPublicKeyRsa(exponent.ToArray(), modulus.ToArray());
    }

    // The hash of an algorithm that signs with an RSA key. RsaSha1Signatures has the one that is not here.
    public static HashAlgorithmName HashOf(SshSignatureAlgorithm algorithm) =>
        algorithm switch
        {
            SshSignatureAlgorithm.RsaSha512 => HashAlgorithmName.SHA512,
            SshSignatureAlgorithm.RsaSha256 => HashAlgorithmName.SHA256,
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "No RSA key signs with this algorithm."),
        };

    public override bool Verify(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        ReadOnlySpan<byte> number = ReadSingleString(signature);
        int size = (KeySize + 7) / 8;
        if (number.Length > size)
        {
            return false;
        }

        // Some signers leave out the leading zero bytes, which RFC 8332 section 3 lets a verifier accept and .NET does not.
        byte[] padded = new byte[size];
        number.CopyTo(padded.AsSpan(size - number.Length));
        lock (_gate)
        {
            return algorithm == SshSignatureAlgorithm.RsaSha1
                ? RsaSha1Signatures.Verify(_key.Value, data, padded)
                : _key.Value.VerifyData(data, padded, HashOf(algorithm), RSASignaturePadding.Pkcs1);
        }
    }

    // Of a number without leading zero bytes.
    private static int BitLength(ReadOnlySpan<byte> number) =>
        number.IsEmpty ? 0 : (8 * number.Length) - byte.LeadingZeroCount(number[0]);

    private static bool IsOdd(ReadOnlySpan<byte> number) => !number.IsEmpty && (number[^1] & 1) == 1;
}
