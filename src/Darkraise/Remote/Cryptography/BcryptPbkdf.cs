using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// OpenBSD's bcrypt_pbkdf, which makes the cipher key and the IV of an encrypted OpenSSH key file from its passphrase:
// PBKDF2's rounds, with a bcrypt over SHA-512 digests in place of the HMAC.
internal static class BcryptPbkdf
{
    public const int MaxOutputSize = BlockSize * BlockSize;

    private const int BlockSize = 32;

    // How often bcrypt repeats its two key schedules, and then the encryption of its plaintext.
    private const int Repetitions = 64;

    private static readonly uint[] NoSalt = new uint[Blowfish.KeyWords];

    private static ReadOnlySpan<byte> Plaintext => "OxychromaticBlowfishSwatDynamite"u8;

    // Takes what OpenBSD's function takes: a password, a salt and an output that are not empty, at most 1,024 bytes of
    // output, and one round or more. The token is read before each round, of a few milliseconds, and the output is
    // written only when all of them are done.
    public static void Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int rounds,
        Span<byte> output,
        CancellationToken cancellationToken
    )
    {
        if (password.IsEmpty)
        {
            throw new ArgumentException("The password is empty.", nameof(password));
        }

        if (salt.IsEmpty)
        {
            throw new ArgumentException("The salt is empty.", nameof(salt));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(rounds, 1);
        if (output.IsEmpty || output.Length > MaxOutputSize)
        {
            throw new ArgumentException($"The output takes from 1 to {MaxOutputSize} bytes.", nameof(output));
        }

        int blocks = (output.Length + BlockSize - 1) / BlockSize;
        Span<uint> state = stackalloc uint[Blowfish.StateWords];
        Span<uint> passwordWords = stackalloc uint[Blowfish.KeyWords];
        Span<uint> saltWords = stackalloc uint[Blowfish.KeyWords];
        Span<byte> hash = stackalloc byte[BlockSize];
        Span<byte> sums = stackalloc byte[blocks * BlockSize];
        sums.Clear();
        using IncrementalHash sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
        try
        {
            Digest(sha512, password, [], passwordWords);
            Span<byte> number = stackalloc byte[sizeof(uint)];
            for (int block = 0; block < blocks; block++)
            {
                BinaryPrimitives.WriteInt32BigEndian(number, block + 1);
                Digest(sha512, salt, number, saltWords);
                Span<byte> sum = sums.Slice(block * BlockSize, BlockSize);
                for (int round = 0; round < rounds; round++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Bcrypt(state, passwordWords, saltWords, hash);
                    for (int i = 0; i < BlockSize; i++)
                    {
                        sum[i] ^= hash[i];
                    }

                    Digest(sha512, hash, [], saltWords);
                }
            }

            // PBKDF2 writes one block after another; this function writes the first byte of each, then the second of each, and
            // so on.
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = sums[(i % blocks * BlockSize) + (i / blocks)];
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(state));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(passwordWords));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(saltWords));
            CryptographicOperations.ZeroMemory(hash);
            CryptographicOperations.ZeroMemory(sums);
        }
    }

    // The digest of two pieces one after the other, as the words a key schedule takes.
    private static void Digest(IncrementalHash sha512, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Span<uint> words)
    {
        Span<byte> digest = stackalloc byte[SHA512.HashSizeInBytes];
        sha512.AppendData(first);
        sha512.AppendData(second);
        sha512.GetHashAndReset(digest);
        for (int i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadUInt32BigEndian(digest[(i * sizeof(uint))..]);
        }

        CryptographicOperations.ZeroMemory(digest);
    }

    // bcrypt's words are big-endian going in, but bcrypt_pbkdf writes them out little-endian.
    private static void Bcrypt(Span<uint> state, ReadOnlySpan<uint> password, ReadOnlySpan<uint> salt, Span<byte> hash)
    {
        Blowfish.InitialState.CopyTo(state);
        Blowfish.ExpandKey(state, password, salt);
        for (int i = 0; i < Repetitions; i++)
        {
            Blowfish.ExpandKey(state, salt, NoSalt);
            Blowfish.ExpandKey(state, password, NoSalt);
        }

        for (int at = 0; at < BlockSize; at += 2 * sizeof(uint))
        {
            uint left = BinaryPrimitives.ReadUInt32BigEndian(Plaintext[at..]);
            uint right = BinaryPrimitives.ReadUInt32BigEndian(Plaintext[(at + sizeof(uint))..]);
            for (int i = 0; i < Repetitions; i++)
            {
                Blowfish.Encrypt(state, ref left, ref right);
            }

            BinaryPrimitives.WriteUInt32LittleEndian(hash[at..], left);
            BinaryPrimitives.WriteUInt32LittleEndian(hash[(at + sizeof(uint))..], right);
        }
    }
}
