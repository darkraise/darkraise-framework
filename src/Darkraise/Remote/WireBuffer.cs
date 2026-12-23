using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Remote;

// Builds a message from the data types of RFC 4251 section 5, in one rented buffer that grows. Messages may hold a
// password or a shared secret, so nothing is left behind in the pool: what Reset drops, an array that is outgrown and the
// whole array at Dispose are cleared. Span and Memory hold until the next write; what is written is never a part of the
// buffer itself, for growing clears it before it is copied. One thread at a time.
[Experimental("DRREMOTE001")]
internal sealed class WireBuffer : IDisposable
{
    private byte[] _buffer;
    private bool _disposed;

    public WireBuffer(int capacity = 256) => _buffer = RemoteBuffers.Rent(capacity);

    public int Length { get; private set; }

    public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, Length);

    public ReadOnlyMemory<byte> Memory => _buffer.AsMemory(0, Length);

    public void Reset()
    {
        CryptographicOperations.ZeroMemory(_buffer.AsSpan(0, Length));
        Length = 0;
    }

    public void WriteByte(byte value) => Append(1)[0] = value;

    public void WriteBoolean(bool value) => WriteByte(value ? (byte)1 : (byte)0);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32BigEndian(Append(sizeof(uint)), value);

    public void WriteUInt64(ulong value) => BinaryPrimitives.WriteUInt64BigEndian(Append(sizeof(ulong)), value);

    public void WriteBytes(ReadOnlySpan<byte> value) => value.CopyTo(Append(value.Length));

    public void WriteString(ReadOnlySpan<byte> value) => value.CopyTo(AppendString(value.Length));

    // The text as UTF-8.
    public void WriteText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Encoding.UTF8.GetBytes(value, AppendString(Encoding.UTF8.GetByteCount(value)));
    }

    // An mpint of a number that is not negative: its leading zeros are dropped, and one is put before a first byte that
    // would read as a sign.
    public void WriteUnsignedMpint(ReadOnlySpan<byte> bigEndian)
    {
        int first = bigEndian.IndexOfAnyExcept((byte)0);
        ReadOnlySpan<byte> value = first < 0 ? [] : bigEndian[first..];
        int padding = !value.IsEmpty && value[0] >= 0x80 ? 1 : 0;
        Span<byte> target = AppendString(padding + value.Length);
        target[..padding].Clear();
        value.CopyTo(target[padding..]);
    }

    public void WriteNameList(IEnumerable<string> names) => WriteText(string.Join(',', names));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        byte[] buffer = _buffer;
        _buffer = [];
        Length = 0;
        RemoteBuffers.Return(buffer, clear: true);
    }

    // A string's length, and room for its bytes.
    private Span<byte> AppendString(int length)
    {
        Span<byte> target = Append(checked(sizeof(uint) + length));
        BinaryPrimitives.WriteUInt32BigEndian(target, (uint)length);
        return target[sizeof(uint)..];
    }

    private Span<byte> Append(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int start = Length;
        int end = checked(start + count);
        if (end > _buffer.Length)
        {
            byte[] larger = RemoteBuffers.Rent((int)Math.Min(Math.Max(2L * _buffer.Length, end), Array.MaxLength));
            _buffer.AsSpan(0, start).CopyTo(larger);
            RemoteBuffers.Return(_buffer, clear: true);
            _buffer = larger;
        }

        Length = end;
        return _buffer.AsSpan(start, count);
    }
}
