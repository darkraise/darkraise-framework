using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RemoteCryptoSpike.Cipher;

internal enum Poly1305Candidate
{
    L64,
    L26,
    Vec,
}

/// <summary>What every Poly1305 candidate offers, so a caller can be written once and compiled for each.</summary>
internal interface IPoly1305
{
    void Init(ReadOnlySpan<byte> key);

    void Update(ReadOnlySpan<byte> data);

    void Finish(Span<byte> tag);
}

/// <summary>
/// <c>chacha20-poly1305@openssh.com</c> as OpenSSH's <c>PROTOCOL.chacha20poly1305</c> describes it. The 64-byte key
/// is K_2, which encrypts the payload and makes the Poly1305 key, followed by K_1, which encrypts the packet length.
/// A packet is the encrypted 4-byte length, the encrypted payload and the 16-byte tag over both.
/// </summary>
internal static class OpenSshChaChaPoly
{
    public const int KeySize = 2 * ChaCha20.KeySize;
    public const int LengthSize = 4;
    public const int TagSize = 16;
    public const int Overhead = LengthSize + TagSize;

    public static void Seal(
        ReadOnlySpan<byte> key,
        uint sequenceNumber,
        ReadOnlySpan<byte> payload,
        Span<byte> packet,
        ChaChaPath path,
        Poly1305Candidate poly
    )
    {
        if (key.Length != KeySize || packet.Length != payload.Length + Overhead)
        {
            throw new ArgumentException("The key has 64 bytes and the packet is the payload and 20 bytes more.");
        }

        int authenticated = LengthSize + payload.Length;
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];

        Span<byte> length = stackalloc byte[LengthSize];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)payload.Length);
        Start(state, key[ChaCha20.KeySize..], sequenceNumber);
        ChaCha20.Xor(state, length, packet, path);

        Span<byte> block0 = stackalloc byte[ChaCha20.BlockSize];
        Start(state, key[..ChaCha20.KeySize], sequenceNumber);
        ChaCha20.Block(state, block0);
        state[12] = 1;
        ChaCha20.Xor(state, payload, packet[LengthSize..], path);

        Tag(poly, block0[..32], packet[..authenticated], packet[authenticated..]);
    }

    /// <summary>
    /// Checks the tag before it decrypts anything. Returns false, with nothing written to
    /// <paramref name="plaintext"/>, when the tag does not match or the decrypted length is not the payload's.
    /// </summary>
    public static bool Open(
        ReadOnlySpan<byte> key,
        uint sequenceNumber,
        ReadOnlySpan<byte> packet,
        Span<byte> plaintext,
        ChaChaPath path,
        Poly1305Candidate poly
    )
    {
        if (key.Length != KeySize || packet.Length != plaintext.Length + Overhead)
        {
            throw new ArgumentException("The key has 64 bytes and the packet is the plaintext and 20 bytes more.");
        }

        int authenticated = LengthSize + plaintext.Length;
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];

        Span<byte> block0 = stackalloc byte[ChaCha20.BlockSize];
        Start(state, key[..ChaCha20.KeySize], sequenceNumber);
        ChaCha20.Block(state, block0);

        Span<byte> tag = stackalloc byte[TagSize];
        Tag(poly, block0[..32], packet[..authenticated], tag);
        if (!CryptographicOperations.FixedTimeEquals(tag, packet[authenticated..]))
        {
            return false;
        }

        Span<uint> lengthState = stackalloc uint[ChaCha20.StateWords];
        Span<byte> length = stackalloc byte[LengthSize];
        Start(lengthState, key[ChaCha20.KeySize..], sequenceNumber);
        ChaCha20.Xor(lengthState, packet[..LengthSize], length, path);
        if (BinaryPrimitives.ReadUInt32BigEndian(length) != (uint)plaintext.Length)
        {
            return false;
        }

        state[12] = 1;
        ChaCha20.Xor(state, packet[LengthSize..authenticated], plaintext, path);
        return true;
    }

    public static void Tag(Poly1305Candidate poly, ReadOnlySpan<byte> key, ReadOnlySpan<byte> data, Span<byte> tag)
    {
        if (poly == Poly1305Candidate.L64)
        {
            Tag<Poly1305L64>(key, data, tag);
        }
        else if (poly == Poly1305Candidate.L26)
        {
            Tag<Poly1305L26>(key, data, tag);
        }
        else
        {
            Tag<Poly1305Vec>(key, data, tag);
        }
    }

    private static void Tag<TPoly>(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data, Span<byte> tag)
        where TPoly : struct, IPoly1305
    {
        TPoly mac = default;
        mac.Init(key);
        mac.Update(data);
        mac.Finish(tag);
    }

    // Block counter zero and, as the nonce, the sequence number as eight big-endian bytes.
    private static void Start(Span<uint> state, ReadOnlySpan<byte> key, uint sequenceNumber)
    {
        Span<byte> nonce = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(nonce, sequenceNumber);
        ChaCha20.SetKey(state, key);
        state[12] = 0;
        state[13] = 0;
        state[14] = BinaryPrimitives.ReadUInt32LittleEndian(nonce);
        state[15] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[4..]);
    }
}
