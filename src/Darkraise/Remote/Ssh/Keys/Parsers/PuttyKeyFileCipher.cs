using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The cryptography of PuTTY's key files, which their format fixes: AES-256 in CBC mode without a padding of its own, and a MAC
// over the public and the decrypted private part, HMAC-SHA-1 in version 2 and HMAC-SHA-256 in version 3. None of it is ever
// negotiated: it opens a file, and no connection reaches it.
[Experimental("DRREMOTE001")]
internal static class PuttyKeyFileCipher
{
    public const int MaxMacSize = 32;

    private const int KeySize = 32;
    private const int IvSize = 16;
    private const int Sha1Size = 20;

    public static int MacSize(int version) => version == 2 ? Sha1Size : MaxMacSize;

    // The keys of an encrypted file, one behind the other: that of AES, the IV and that of the MAC. Version 2 has no `argon2`.
    public static SecretBuffer DeriveKeys(
        PuttyKeyFileArgon2? argon2,
        ReadOnlySpan<byte> passphrase,
        CancellationToken cancellationToken
    )
    {
        var keys = new SecretBuffer(KeySize + IvSize + (argon2 is null ? Sha1Size : MaxMacSize));
        bool isDerived = false;
        try
        {
            if (argon2 is null)
            {
                DeriveVersion2(passphrase, keys.Span);
            }
            else
            {
                argon2.Derive(passphrase, keys.Span, cancellationToken);
            }

            isDerived = true;
            return keys;
        }
        finally
        {
            if (!isDerived)
            {
                keys.Dispose();
            }
        }
    }

    // The key of the MAC in a file that is not encrypted: none in version 3, and in version 2 the one of the empty passphrase.
    public static SecretBuffer PlainMacKey(int version)
    {
        var key = new SecretBuffer(version == 2 ? Sha1Size : 0);
        if (version == 2)
        {
            DeriveVersion2MacKey([], key.Span);
        }

        return key;
    }

    public static ReadOnlySpan<byte> MacKeyOf(SecretBuffer keys) => keys.Span[(KeySize + IvSize)..];

    // The private part with its padding, whatever the keys are: only the MAC says whether they were right. The length of
    // `encrypted` was checked with PemCipher.CheckLength.
    public static SecretBuffer Decrypt(SecretBuffer keys, ReadOnlySpan<byte> encrypted)
    {
        var decrypted = new SecretBuffer(encrypted.Length);
        bool isDecrypted = false;
        try
        {
            using Aes aes = Aes.Create();
            aes.SetKey(keys.Span[..KeySize]);
            aes.DecryptCbc(encrypted, keys.Span.Slice(KeySize, IvSize), decrypted.Span, PaddingMode.None);
            isDecrypted = true;
            return decrypted;
        }
        finally
        {
            if (!isDecrypted)
            {
                decrypted.Dispose();
            }
        }
    }

    // The MAC is over the values of the first three headers as they stand in the file, then the two halves, each as a string of
    // SSH: its length in 32 bits and its bytes.
    public static bool HasMac(
        ReadOnlySpan<byte> expected,
        ReadOnlySpan<byte> macKey,
        ReadOnlySpan<byte> algorithm,
        ReadOnlySpan<byte> encryption,
        ReadOnlySpan<byte> comment,
        ReadOnlySpan<byte> publicBlob,
        ReadOnlySpan<byte> privatePart
    )
    {
        HashAlgorithmName hash = expected.Length == Sha1Size ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256;
        using IncrementalHash mac = IncrementalHash.CreateHMAC(hash, macKey);
        AppendString(mac, algorithm);
        AppendString(mac, encryption);
        AppendString(mac, comment);
        AppendString(mac, publicBlob);
        AppendString(mac, privatePart);
        Span<byte> actual = stackalloc byte[MaxMacSize];
        int size = mac.GetHashAndReset(actual);
        return CryptographicOperations.FixedTimeEquals(actual[..size], expected);
    }

    // The key is as much as AES takes of two digests over a counter and the passphrase, and the IV is zero.
    private static void DeriveVersion2(ReadOnlySpan<byte> passphrase, Span<byte> keys)
    {
        using var digests = new SecretBuffer(2 * Sha1Size);
        HashWithSha1([0, 0, 0, 0], passphrase, digests.Span);
        HashWithSha1([0, 0, 0, 1], passphrase, digests.Span[Sha1Size..]);
        digests.Span[..KeySize].CopyTo(keys);
        keys.Slice(KeySize, IvSize).Clear();
        DeriveVersion2MacKey(passphrase, keys[(KeySize + IvSize)..]);
    }

    private static void DeriveVersion2MacKey(ReadOnlySpan<byte> passphrase, Span<byte> key) =>
        HashWithSha1("putty-private-key-file-mac-key"u8, passphrase, key);

    private static void HashWithSha1(ReadOnlySpan<byte> prefix, ReadOnlySpan<byte> passphrase, Span<byte> digest)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(prefix);
        hash.AppendData(passphrase);
        hash.GetHashAndReset(digest);
    }

    private static void AppendString(IncrementalHash mac, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        mac.AppendData(length);
        mac.AppendData(value);
    }
}
