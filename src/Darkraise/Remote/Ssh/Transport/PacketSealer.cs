using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// The sending half of one direction (RFC 4253 section 6): makes a packet out of a payload, in place, and counts the packets. It
// starts in the clear with sequence number 0. One loop uses it, for Dispose too.
[Experimental("DRREMOTE001")]
internal sealed class PacketSealer : IDisposable
{
    // Where a payload stands in its packet: behind packet_length and padding_length.
    internal const int PayloadOffset = 5;

    // What a packet has besides its payload at most: those 5 bytes, 67 of padding and the 64 of a MAC with SHA-512.
    internal const int MaxOverhead = 136;

    internal const int MinPadding = 4;

    // What a message of the login is padded to, as OpenSSH does for those that hold a password. With the cipher's own block the
    // size of the packet would tell the length of the password.
    private const int LoginBlockSize = 64;

    private const int RandomSize = 1024;

    // Random bytes for the padding of many packets, because each draw is a call into the platform. None is used twice.
    private readonly byte[] _random = new byte[RandomSize];
    private int _randomUsed = RandomSize;

    private PacketCipher _cipher = PacketCipher.Clear();

    // The number of the next packet. It is not sent, but nearly every tag covers it, and it wraps (RFC 4253 section 6.4).
    internal uint SequenceNumber { get; private set; }

    // What was sealed since the last change of keys; the bytes include the tags.
    internal long Packets { get; private set; }

    internal long Bytes { get; private set; }

    // Takes over the cipher of the next packet and disposes the one before. It is called right after NEWKEYS was sealed, which is
    // the last packet under the old keys. Strict key exchange restarts the sequence there.
    internal void ChangeKeys(PacketCipher cipher, bool restartSequence)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        _cipher.Dispose();
        _cipher = cipher;
        Packets = 0;
        Bytes = 0;
        if (restartSequence)
        {
            SequenceNumber = 0;
        }
    }

    // Completes the packet around the payload that stands at PayloadOffset and returns its size with the tag. The caller leaves
    // room for MaxOverhead bytes besides the payload; what stood there before does not matter and is not sent.
    internal int Seal(Span<byte> packet, int payloadLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(payloadLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payloadLength, packet.Length - PayloadOffset);
        int padding = PaddingOf(packet[PayloadOffset], payloadLength);
        if (packet.Length - PayloadOffset - payloadLength < padding + _cipher.TagSize)
        {
            throw new ArgumentException("There is no room behind the payload for the padding and the tag.", nameof(packet));
        }

        int end = PayloadOffset + payloadLength + padding;
        BinaryPrimitives.WriteInt32BigEndian(packet, end - PacketCipher.LengthFieldSize);
        packet[PacketCipher.LengthFieldSize] = (byte)padding;
        WritePadding(packet[(end - padding)..end]);

        int size = end + _cipher.TagSize;
        _cipher.Seal(SequenceNumber, packet[..size]);
        SequenceNumber++;
        Packets++;
        Bytes += size;
        return size;
    }

    public void Dispose() => _cipher.Dispose();

    // The least padding, of 4 bytes or more, that fills the last block.
    private int PaddingOf(byte message, int payloadLength)
    {
        int block = message is SshMessage.UserAuthRequest or SshMessage.UserAuthInfoResponse ? LoginBlockSize : _cipher.BlockSize;
        int counted = (_cipher.CountsLengthField ? PayloadOffset : PayloadOffset - PacketCipher.LengthFieldSize) + payloadLength;
        int padding = block - (counted % block);
        return padding < MinPadding ? padding + block : padding;
    }

    private void WritePadding(Span<byte> padding)
    {
        if (RandomSize - _randomUsed < padding.Length)
        {
            RandomNumberGenerator.Fill(_random);
            _randomUsed = 0;
        }

        _random.AsSpan(_randomUsed, padding.Length).CopyTo(padding);
        _randomUsed += padding.Length;
    }
}
