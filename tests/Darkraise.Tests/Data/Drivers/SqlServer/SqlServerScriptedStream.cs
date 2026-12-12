namespace Darkraise.Tests.Data.Drivers.SqlServer;

// A stream over a fixed sequence of TDS packets whose reads complete synchronously and allocate nothing, so a
// measurement of the driver sees only the driver; writes are kept for the test to inspect.
internal sealed class SqlServerScriptedStream(byte[] data, int maxRead = int.MaxValue) : Stream
{
    public const int HeaderSize = 8;

    private readonly MemoryStream _written = new();
    private int _position;

    public static SqlServerScriptedStream OneByteReads(byte[] data) => new(data, maxRead: 1);

    // One packet: type, status, big-endian length counting the 8-byte header, SPID 0, packet id, window 0.
    public static byte[] Packet(byte type, byte status, params byte[][] parts)
    {
        byte[] payload = Join(parts);
        return Join(Header(type, status, payload.Length + HeaderSize), payload);
    }

    public static byte[] Header(byte type, byte status, int length, byte packetId = 1) =>
        [type, status, (byte)(length >> 8), (byte)length, 0, 0, packetId, 0];

    // A payload split into packets of at most packetSize bytes, the last one carrying EndOfMessage.
    public static byte[] Packets(byte type, byte[] payload, int packetSize = 4096)
    {
        int chunk = packetSize - HeaderSize;
        var packets = new List<byte[]>();
        int offset = 0;
        byte id = 1;
        do
        {
            int count = Math.Min(chunk, payload.Length - offset);
            bool last = offset + count == payload.Length;
            packets.Add(
                Join(Header(type, last ? (byte)0x01 : (byte)0x00, count + HeaderSize, id++), payload[offset..(offset + count)])
            );
            offset += count;
        } while (offset < payload.Length);

        return Join([.. packets]);
    }

    public static byte[] Join(params byte[][] parts)
    {
        byte[] joined = new byte[parts.Sum(p => p.Length)];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(joined, offset);
            offset += part.Length;
        }

        return joined;
    }

    public static byte[] UInt16BigEndian(ushort value) => [(byte)(value >> 8), (byte)value];

    public byte[] Written => _written.ToArray();

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(Span<byte> buffer)
    {
        int count = Math.Min(Math.Min(buffer.Length, maxRead), data.Length - _position);
        data.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new ValueTask<int>(Read(buffer.Span));
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(ReadOnlySpan<byte> buffer) => _written.Write(buffer);

    public override void Write(byte[] buffer, int offset, int count) => _written.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _written.Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _written.Dispose();
        }

        base.Dispose(disposing);
    }
}
