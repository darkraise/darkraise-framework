using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.SqlServer.Protocol;

// The stream SslStream runs over under TDS 7.4 framing (MS-TDS 2.2.6.5): while Framing is on, every write is sent as
// PRELOGIN packets and every read returns the payloads of PRELOGIN packets; once the handshake ends the caller turns
// Framing off and TLS records pass through unchanged. Both ends of the handshake use it, the scripted server included.
[Experimental("DRDATA001")]
internal sealed class TlsPreLoginStream(Stream inner, int packetSize = TlsPreLoginStream.HandshakePacketSize) : Stream
{
    // The packet size before LOGIN7 negotiates one.
    public const int HandshakePacketSize = 4096;

    private const int HeaderSize = TdsPacketWriter.HeaderSize;

    private readonly byte[] _header = new byte[HeaderSize];
    private int _remaining;
    private byte _packetId;

    public bool Framing { get; set; } = true;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!Framing)
        {
            return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        if (buffer.IsEmpty)
        {
            return 0;
        }

        while (_remaining == 0)
        {
            int read = await ReadAtLeastAsync(_header, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return 0;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(_header.AsSpan(2));
            if (_header[0] != PacketType.PreLogin || length < HeaderSize || length > packetSize)
            {
                throw new DatabaseProtocolException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The server sent a packet of type 0x{_header[0]:X2} and length {length} during the TLS handshake; a PRELOGIN packet of at most {packetSize} bytes was expected."
                    )
                );
            }

            _remaining = length - HeaderSize;
        }

        int count = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, _remaining)], cancellationToken).ConfigureAwait(false);
        if (count == 0)
        {
            throw new IOException("The connection closed inside a PRELOGIN packet.");
        }

        _remaining -= count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!Framing)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            return;
        }

        int chunk = packetSize - HeaderSize;
        byte[] packet = new byte[Math.Min(buffer.Length, chunk) + HeaderSize];
        while (!buffer.IsEmpty)
        {
            int count = Math.Min(buffer.Length, chunk);
            bool last = count == buffer.Length;
            packet[0] = PacketType.PreLogin;
            packet[1] = last ? PacketStatus.EndOfMessage : (byte)0;
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)(count + HeaderSize));
            packet[4] = 0;
            packet[5] = 0;
            packet[6] = ++_packetId;
            packet[7] = 0;
            buffer.Span[..count].CopyTo(packet.AsSpan(HeaderSize));
            await inner.WriteAsync(packet.AsMemory(0, count + HeaderSize), cancellationToken).ConfigureAwait(false);
            buffer = buffer[count..];
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override void Flush() => inner.Flush();

    // SslStream is driven through its asynchronous methods only.
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }

    // Reads the whole header; 0 when the stream ended before its first byte.
    private async ValueTask<int> ReadAtLeastAsync(byte[] target, CancellationToken cancellationToken)
    {
        int filled = 0;
        while (filled < target.Length)
        {
            int read = await inner.ReadAsync(target.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return filled == 0 ? 0 : throw new IOException("The connection closed inside a PRELOGIN packet header.");
            }

            filled += read;
        }

        return filled;
    }
}
