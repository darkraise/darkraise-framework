using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Pdf.Security;

/// <summary>
/// Finds the key of an encrypted file from a password (ISO 32000-2, 7.6.4). Revisions 2 to 4 stretch it with MD5 and RC4;
/// revisions 5 and 6 keep the key itself, encrypted with a hash of the password.
/// </summary>
internal sealed class PasswordCheck(EncryptionSettings settings)
{
    private const int HashSize = 32;
    private const int SaltSize = 8;

    private static ReadOnlySpan<byte> Padding =>
        [
            0x28,
            0xBF,
            0x4E,
            0x5E,
            0x4E,
            0x75,
            0x8A,
            0x41,
            0x64,
            0x00,
            0x4E,
            0x56,
            0xFF,
            0xFA,
            0x01,
            0x08,
            0x2E,
            0x2E,
            0x00,
            0xB6,
            0xD0,
            0x68,
            0x3E,
            0x80,
            0x2F,
            0x0C,
            0xA9,
            0xFE,
            0x64,
            0x53,
            0x69,
            0x7A,
        ];

    /// <summary>The key, or null when the password is neither the user's nor the owner's.</summary>
    internal byte[]? FindKey(ReadOnlySpan<byte> password, out bool isOwner)
    {
        isOwner = false;
        if (settings.Revision >= 5)
            return FindStoredKey(password, out isOwner);
        if (TryUser(password, out byte[]? key))
            return key;
        if (!TryUser(GetUserPassword(password), out key))
            return null;
        isOwner = true;
        return key;
    }

    private bool TryUser(ReadOnlySpan<byte> password, [NotNullWhen(true)] out byte[]? key)
    {
        key = GetKey(password);
        byte[] expected;
        if (settings.Revision == 2)
        {
            expected = Padding.ToArray();
            Rc4.Apply(key, expected);
        }
        else
        {
            expected = Md5([.. Padding, .. settings.FileId]);
            ApplyMany(key, expected, first: 0);
        }

        // Later revisions fill the other half up with anything.
        if (settings.User.AsSpan().StartsWith(expected))
            return true;
        key = null;
        return false;
    }

    private byte[] GetKey(ReadOnlySpan<byte> password)
    {
        Span<byte> permissions = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(permissions, settings.Permissions);
        ReadOnlySpan<byte> metadata = settings is { Revision: >= 4, IsMetadataEncrypted: false } ? [255, 255, 255, 255] : [];
        byte[] hash = Md5([
            .. Pad(password),
            .. settings.Owner.AsSpan(0, HashSize),
            .. permissions,
            .. settings.FileId,
            .. metadata,
        ]);
        if (settings.Revision >= 3)
        {
            for (int i = 0; i < 50; i++)
                hash = Md5(hash.AsSpan(0, settings.KeyLength));
        }

        return hash[..settings.KeyLength];
    }

    // The owner's password opens the user's.
    private byte[] GetUserPassword(ReadOnlySpan<byte> ownerPassword)
    {
        byte[] hash = Md5(Pad(ownerPassword));
        if (settings.Revision >= 3)
        {
            for (int i = 0; i < 50; i++)
                hash = Md5(hash);
        }

        byte[] password = settings.Owner[..HashSize],
            key = hash[..settings.KeyLength];
        if (settings.Revision == 2)
            Rc4.Apply(key, password);
        else
            ApplyMany(key, password, first: 19);
        return password;
    }

    // Twenty rounds, each with the key changed by its number: from 0 up to encrypt, from 19 down to decrypt.
    private static void ApplyMany(ReadOnlySpan<byte> key, Span<byte> data, int first)
    {
        Span<byte> changed = stackalloc byte[key.Length];
        for (int i = 0; i < 20; i++)
        {
            int round = Math.Abs(first - i);
            for (int n = 0; n < key.Length; n++)
                changed[n] = (byte)(key[n] ^ round);
            Rc4.Apply(changed, data);
        }
    }

    private byte[]? FindStoredKey(ReadOnlySpan<byte> password, out bool isOwner)
    {
        const int MaxPassword = 127;
        password = password[..Math.Min(password.Length, MaxPassword)];
        // The hash of the owner's password is made with the user's too.
        ReadOnlySpan<byte> user = settings.User.AsSpan(0, HashSize + (2 * SaltSize));
        foreach (bool owner in (ReadOnlySpan<bool>)[true, false])
        {
            isOwner = owner;
            ReadOnlySpan<byte> stored = owner ? settings.Owner : settings.User,
                added = owner ? user : [];
            if (
                !Hash(settings.Revision, password, stored.Slice(HashSize, SaltSize), added)
                    .AsSpan()
                    .SequenceEqual(stored[..HashSize])
            )
                continue;
            using Aes aes = Aes.Create();
            aes.Key = Hash(settings.Revision, password, stored.Slice(HashSize + SaltSize, SaltSize), added);
            return aes.DecryptCbc(owner ? settings.OwnerKey : settings.UserKey, new byte[16], PaddingMode.None);
        }

        isOwner = false;
        return null;
    }

    // ISO 32000-2, algorithm 2.B; revision 5 stops after the first hash.
    internal static byte[] Hash(int revision, ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> added)
    {
        const int Rounds = 64;
        byte[] key = SHA256.HashData([.. password, .. salt, .. added]);
        if (revision == 5)
            return key;
        using Aes aes = Aes.Create();
        for (int round = 0, last = 0; round < Rounds || last > round - 32; round++)
        {
            byte[] once = [.. password, .. key, .. added],
                many = new byte[once.Length * 64];
            for (int i = 0; i < 64; i++)
                once.CopyTo(many, i * once.Length);
            aes.Key = key[..16];
            byte[] encrypted = aes.EncryptCbc(many, key.AsSpan(16, 16), PaddingMode.None);
            // The first 16 bytes as one number modulo 3, which is their sum modulo 3.
            int sum = 0;
            foreach (byte value in encrypted.AsSpan(0, 16))
                sum += value;
            key = (sum % 3) switch
            {
                0 => SHA256.HashData(encrypted),
                1 => SHA384.HashData(encrypted),
                _ => SHA512.HashData(encrypted),
            };
            last = encrypted[^1];
        }

        return key[..HashSize];
    }

    private static byte[] Pad(ReadOnlySpan<byte> password)
    {
        byte[] padded = new byte[HashSize];
        password = password[..Math.Min(password.Length, HashSize)];
        password.CopyTo(padded);
        Padding[..(HashSize - password.Length)].CopyTo(padded.AsSpan(password.Length));
        return padded;
    }

    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The format prescribes MD5."
    )]
    internal static byte[] Md5(ReadOnlySpan<byte> data) => MD5.HashData(data);
}
