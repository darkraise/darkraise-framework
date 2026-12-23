using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// aes256-gcm@openssh.com and aes128-gcm@openssh.com: the packets of RFC 5647 section 7, whatever the size of the key. The length
// field stays in the clear and is authenticated as associated data. The nonce is the derived IV, whose last eight bytes are a
// big-endian number that goes up by one after each packet and wraps by itself; the sequence number has no part in it.
[Experimental("DRREMOTE001")]
internal sealed class GcmPacketCipher : PacketCipher
{
    internal const int NonceSize = 12;

    // Where the counter starts in the nonce.
    private const int CounterOffset = 4;
    private const int GcmTagSize = 16;

    private readonly AesGcm _aes;
    private readonly byte[] _nonce;

    internal GcmPacketCipher(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv)
    {
        _aes = new AesGcm(key, GcmTagSize);
        _nonce = iv.ToArray();
    }

    internal override int HeaderSize => LengthFieldSize;

    internal override int BlockSize => 16;

    internal override bool CountsLengthField => false;

    internal override int TagSize => GcmTagSize;

    internal override uint ReadLength(uint sequenceNumber, Span<byte> header) => BinaryPrimitives.ReadUInt32BigEndian(header);

    internal override bool TryOpen(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> body = packet[LengthFieldSize..^GcmTagSize];
        try
        {
            _aes.Decrypt(_nonce, body, packet[^GcmTagSize..], body, packet[..LengthFieldSize]);
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }

        NextNonce();
        return true;
    }

    internal override void Seal(uint sequenceNumber, Span<byte> packet)
    {
        Span<byte> body = packet[LengthFieldSize..^GcmTagSize];
        _aes.Encrypt(_nonce, body, body, packet[^GcmTagSize..], packet[..LengthFieldSize]);
        NextNonce();
    }

    public override void Dispose()
    {
        _aes.Dispose();
        CryptographicOperations.ZeroMemory(_nonce);
    }

    private void NextNonce()
    {
        Span<byte> counter = _nonce.AsSpan(CounterOffset);
        BinaryPrimitives.WriteUInt64BigEndian(counter, BinaryPrimitives.ReadUInt64BigEndian(counter) + 1);
    }
}
