using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Darkraise.Remote.Cryptography;

// chacha20-poly1305@openssh.com as OpenSSH's PROTOCOL.chacha20poly1305 describes it. The first half of the key encrypts the
// payload and makes the Poly1305 key of every packet; the second half encrypts the four-byte packet length alone, so that a
// receiver can learn how much to read before it is able to check the tag. Both take the packet's sequence number, as eight
// big-endian bytes, for the nonce. The tag covers the encrypted length and the encrypted payload.
// One instance serves one direction of a connection, one packet at a time: it keeps both halves of the key expanded and
// writes each packet's counter and nonce into them. Dispose counts as a call, because it clears the key: a packet that it
// overtook would be encrypted with a key of zeros.
internal sealed class OpenSshChaChaPoly : IDisposable
{
    internal const int KeySize = 2 * ChaCha20.KeySize;
    internal const int LengthSize = sizeof(uint);
    internal const int TagSize = Poly1305.TagSize;

    // Pinned, because a garbage collection that moved them would leave copies of the key that Dispose cannot clear.
    private readonly uint[] _payloadState = GC.AllocateArray<uint>(ChaCha20.StateWords, pinned: true);
    private readonly uint[] _lengthState = GC.AllocateArray<uint>(ChaCha20.StateWords, pinned: true);
    private bool _disposed;

    internal OpenSshChaChaPoly(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException("The key has 64 bytes.", nameof(key));
        }

        ChaCha20.SetKey(_payloadState, key[..ChaCha20.KeySize]);
        ChaCha20.SetKey(_lengthState, key[ChaCha20.KeySize..]);
    }

    // The length that the first four bytes of a packet hold. No tag has vouched for it yet, so the caller checks it against
    // its limit before it reads or allocates by it.
    internal uint DecryptLength(uint sequenceNumber, ReadOnlySpan<byte> encryptedLength)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (encryptedLength.Length != LengthSize)
        {
            throw new ArgumentException("A packet length has 4 bytes.", nameof(encryptedLength));
        }

        Span<byte> length = stackalloc byte[LengthSize];
        Start(_lengthState, sequenceNumber, block: 0);
        ChaCha20.Xor(_lengthState, encryptedLength, length);
        return BinaryPrimitives.ReadUInt32BigEndian(length);
    }

    // Encrypts a packet, its length and its payload, in place and writes the tag.
    internal void Seal(uint sequenceNumber, Span<byte> packet, Span<byte> tag)
    {
        Check(packet, tag);
        Crypt(sequenceNumber, packet);
        Authenticate(sequenceNumber, packet, tag);
    }

    // Decrypts a packet, its length and its payload, in place when the tag is its own. Otherwise returns false and leaves the
    // packet as it was.
    internal bool TryOpen(uint sequenceNumber, Span<byte> packet, ReadOnlySpan<byte> tag)
    {
        Check(packet, tag);
        Span<byte> expected = stackalloc byte[TagSize];
        Authenticate(sequenceNumber, packet, expected);
        bool authentic = CryptographicOperations.FixedTimeEquals(expected, tag);
        CryptographicOperations.ZeroMemory(expected);
        if (authentic)
        {
            Crypt(sequenceNumber, packet);
        }

        return authentic;
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_payloadState.AsSpan()));
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_lengthState.AsSpan()));
    }

    private void Check(ReadOnlySpan<byte> packet, ReadOnlySpan<byte> tag)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (packet.Length < LengthSize)
        {
            throw new ArgumentException("A packet starts with its length of 4 bytes.", nameof(packet));
        }

        if (tag.Length != TagSize)
        {
            throw new ArgumentException("A tag has 16 bytes.", nameof(tag));
        }
    }

    // Encrypts or decrypts. The payload starts at block 1, because block 0 makes the Poly1305 key.
    private void Crypt(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> length = packet[..LengthSize];
        Start(_lengthState, sequenceNumber, block: 0);
        ChaCha20.Xor(_lengthState, length, length);

        Span<byte> payload = packet[LengthSize..];
        Start(_payloadState, sequenceNumber, block: 1);
        ChaCha20.Xor(_payloadState, payload, payload);
    }

    private void Authenticate(uint sequenceNumber, ReadOnlySpan<byte> packet, Span<byte> tag)
    {
        Span<byte> block = stackalloc byte[ChaCha20.BlockSize];
        Start(_payloadState, sequenceNumber, block: 0);
        ChaCha20.Block(_payloadState, block);
        Poly1305 mac = default;
        mac.Init(block[..Poly1305.KeySize]);
        mac.Update(packet);
        mac.Finish(tag);
        CryptographicOperations.ZeroMemory(block);
    }

    // The nonce is the sequence number as eight big-endian bytes, which the state takes as two little-endian words: the first
    // is zero and the second the number with its bytes turned round.
    private static void Start(uint[] state, uint sequenceNumber, uint block)
    {
        state[12] = block;
        state[13] = 0;
        state[14] = 0;
        state[15] = BinaryPrimitives.ReverseEndianness(sequenceNumber);
    }
}
