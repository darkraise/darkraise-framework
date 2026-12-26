using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Ssh.Transport;

// The receiving half of one direction (RFC 4253 section 6): judges the packet at the start of a buffer, opens it in place and
// counts the packets. It starts in the clear with sequence number 0. One loop uses it, for Dispose too.
// A packet is judged in a fixed order, and each breach is a RemoteProtocolException that ends the connection. The length is held
// against the limit before the caller is asked for more than the header, so no buffer grows for a length that is refused. The tag
// is checked before any byte behind the length is used, also where the packet had to be decrypted for that. The padding and the
// message number come last.
[Experimental("DRREMOTE001")]
internal sealed class PacketOpener : IDisposable
{
    // The least packet_length: the padding length, one byte of payload and four of padding. The 16 bytes that RFC 4253 section 6
    // asks of a whole packet are not demanded, because OpenSSH sends packets of 12 under ChaCha20.
    private const int MinPacketLength = 6;

    // SSH_DISCONNECT_PROTOCOL_ERROR and SSH_DISCONNECT_MAC_ERROR (RFC 4253 section 11.1).
    private const int ProtocolError = 2;
    private const int MacError = 5;

    private readonly int _maxPacketLength;
    private readonly RemoteEndpoint? _endpoint;
    private PacketCipher _cipher = PacketCipher.Clear();

    // The packet_length of the packet at the start of the buffer, or 0 while its header has not been read.
    private int _packetLength;

    internal PacketOpener(RemoteLimits limits, RemoteEndpoint? endpoint = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        _maxPacketLength = limits.MaxPacketLength;
        _endpoint = endpoint;
    }

    // The number of the next packet. It is not sent, but nearly every tag covers it, and it wraps (RFC 4253 section 6.4).
    internal uint SequenceNumber { get; private set; }

    // What was opened since the last change of keys; the bytes include the tags.
    internal long Packets { get; private set; }

    internal long Bytes { get; private set; }

    // Takes over the cipher of the next packet and disposes the one before. It is called right after NEWKEYS was opened, before
    // TryOpen sees a byte behind it. Strict key exchange restarts the sequence there.
    internal void ChangeKeys(PacketCipher cipher, bool restartSequence)
    {
        ArgumentNullException.ThrowIfNull(cipher);
        if (_packetLength != 0)
        {
            throw new InvalidOperationException("The next packet has been started under the old keys.");
        }

        _cipher.Dispose();
        _cipher = cipher;
        Packets = 0;
        Bytes = 0;
        if (restartSequence)
        {
            SequenceNumber = 0;
        }
    }

    // The buffer starts with the next packet and holds a part of it or more than it. True: the packet is open where it stood,
    // payload is a part of the buffer, and size is what the packet takes of it with the tag. False: size bytes have to be there
    // before the next call, which starts with the same ones, since the header is read once and may have been decrypted in place.
    internal bool TryOpen(Span<byte> buffer, out ReadOnlySpan<byte> payload, out int size)
    {
        payload = default;
        if (_packetLength == 0)
        {
            size = _cipher.HeaderSize;
            if (buffer.Length < size)
            {
                return false;
            }

            _packetLength = RequireLength(_cipher.ReadLength(SequenceNumber, buffer[..size]));
        }

        size = PacketCipher.LengthFieldSize + _packetLength + _cipher.TagSize;
        if (buffer.Length < size)
        {
            return false;
        }

        Span<byte> packet = buffer[..size];
        if (!_cipher.TryOpen(SequenceNumber, packet))
        {
            throw new RemoteProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The tag of packet {SequenceNumber} does not hold: it was altered, or the two sides have different keys."
                ),
                _endpoint
            )
            {
                CodeToSend = MacError,
            };
        }

        payload = PayloadOf(packet[..(PacketCipher.LengthFieldSize + _packetLength)]);
        _packetLength = 0;
        SequenceNumber++;
        Packets++;
        Bytes += size;
        return true;
    }

    public void Dispose() => _cipher.Dispose();

    // The code for a length that is refused. Where the length comes out of a block that was decrypted before its MAC could be
    // checked, one that cannot be ends the connection like a MAC that does not hold. The DISCONNECT is encrypted and has one
    // size whatever its code is, so a code of its own would tell the server alone; but whoever altered the block sees the moment
    // of the end already, and nothing else is to differ.
    private int LengthError => _cipher.HeaderSize > PacketCipher.LengthFieldSize ? MacError : ProtocolError;

    private int RequireLength(uint length)
    {
        if (length > _maxPacketLength)
        {
            throw RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxPacketLength), _maxPacketLength, _endpoint, LengthError);
        }

        long counted = _cipher.CountsLengthField ? PacketCipher.LengthFieldSize + length : length;
        if (length < MinPacketLength || counted % _cipher.BlockSize != 0)
        {
            throw new RemoteProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A packet has the length {length}, below {MinPacketLength} or not padded to blocks of {_cipher.BlockSize}."
                ),
                _endpoint
            )
            {
                CodeToSend = LengthError,
            };
        }

        return (int)length;
    }

    // The payload of an open packet without its tag. One that has no payload, or whose payload starts with the number 0, which no
    // message has (RFC 4250 section 4.1), is refused.
    private ReadOnlySpan<byte> PayloadOf(ReadOnlySpan<byte> packet)
    {
        int padding = packet[PacketCipher.LengthFieldSize];
        int payloadLength = packet.Length - PacketSealer.PayloadOffset - padding;
        if (padding < PacketSealer.MinPadding || payloadLength < 1)
        {
            throw new RemoteProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A packet has {padding} bytes of padding: fewer than {PacketSealer.MinPadding}, or it leaves no payload."
                ),
                _endpoint
            );
        }

        ReadOnlySpan<byte> payload = packet.Slice(PacketSealer.PayloadOffset, payloadLength);
        return payload[0] != 0
            ? payload
            : throw new RemoteProtocolException("A packet has the message number 0, which SSH does not use.", _endpoint);
    }
}
