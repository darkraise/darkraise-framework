using System.Text;

namespace Darkraise.Tests.Data.Drivers.MySql;

// A stream over a fixed sequence of MySQL packets whose reads complete synchronously and allocate nothing, so a
// measurement of the driver sees only the driver; writes are kept for the test to inspect.
internal sealed class MySqlScriptedStream(byte[] data, int maxRead = int.MaxValue) : Stream
{
    private readonly MemoryStream _written = new();
    private int _position;

    public static MySqlScriptedStream OneByteReads(byte[] data) => new(data, maxRead: 1);

    // One physical packet: a 3-byte little-endian payload length, the sequence id, then the payload.
    public static byte[] Packet(byte sequenceId, params byte[][] parts)
    {
        byte[] payload = Join(parts);
        return Join(Header(payload.Length, sequenceId), payload);
    }

    public static byte[] Header(int payloadLength, byte sequenceId) =>
        [(byte)payloadLength, (byte)(payloadLength >> 8), (byte)(payloadLength >> 16), sequenceId];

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

    public static byte[] LengthEncoded(ulong value) =>
        value switch
        {
            < 0xFB => [(byte)value],
            <= 0xFFFF => [0xFC, (byte)value, (byte)(value >> 8)],
            <= 0xFFFFFF => [0xFD, (byte)value, (byte)(value >> 8), (byte)(value >> 16)],
            _ => [0xFE, .. BitConverter.GetBytes(value)],
        };

    public static byte[] LengthEncoded(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return Join(LengthEncoded((ulong)bytes.Length), bytes);
    }

    public static byte[] UInt16(ushort value) => [(byte)value, (byte)(value >> 8)];

    public static byte[] UInt32(uint value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];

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
