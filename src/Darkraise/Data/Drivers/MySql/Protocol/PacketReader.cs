using System.Buffers.Binary;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Data.Drivers.MySql.Protocol;

// Reads logical packets from a stream. A physical packet is a 3-byte little-endian payload length, a sequence id and
// the payload; a payload of exactly MaxPayload bytes continues in the next physical packet. The sequence id is checked
// on every physical packet. Every declared size is checked against the limits before the buffer grows for it: a
// packet whole in one physical packet lies in the read buffer, which grows by doubling clamped to that packet; a
// continued packet is copied, piece by piece, into a separate rental sized to the total declared so far. The payload a
// read returns stays valid until the next read.
[Experimental("DRDATA001")]
internal sealed class PacketReader : IDisposable
{
    internal const int InitialBufferSize = 8192;
    internal const int MaxPayload = 0xFFFFFF;
    private const int HeaderSize = 4;

    private Stream _stream;
    private readonly DatabaseLimits _limits;
    private byte[] _buffer;
    private byte[]? _assembly;
    private int _position;
    private int _filled;
    private bool _disposed;

    public PacketReader(Stream stream, DatabaseLimits limits)
    {
        _stream = stream;
        _limits = limits;
        _buffer = DatabaseBuffers.Rent(InitialBufferSize);
    }

    // Reads from here on come from stream: the TLS stream over the socket once the handshake has switched to it. A byte
    // already read and not yet consumed arrived in plaintext before TLS and could have been injected, so it is refused.
    public void UseStream(Stream stream)
    {
        if (_filled != _position)
        {
            throw new DatabaseProtocolException(
                "The server sent data after its handshake, before TLS was established; the connection is refused."
            );
        }

        _stream = stream;
    }

    // The sequence id the next physical packet must carry. A command starts it at the id after its last written packet.
    public byte SequenceId { get; set; }

    public ValueTask<ReadOnlyMemory<byte>> ReadAsync(PacketKind kind, CancellationToken cancellationToken) =>
        ReadAsync(kind, long.MaxValue, cancellationToken);

    // deadline is a Stopwatch timestamp; long.MaxValue means none.
    public ValueTask<ReadOnlyMemory<byte>> ReadAsync(PacketKind kind, long deadline, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (deadline != long.MaxValue && Stopwatch.GetTimestamp() >= deadline)
        {
            throw new DatabaseTimeoutException(
                "The server did not answer within the command timeout.",
                isTransient: false,
                outcomeUnknown: true
            );
        }

        if (_assembly is { } assembly)
        {
            _assembly = null;
            DatabaseBuffers.Return(assembly);
        }

        int available = _filled - _position;
        if (available >= HeaderSize)
        {
            int length = ReadLength(_buffer.AsSpan(_position));
            if (length < MaxPayload && available - HeaderSize >= length)
            {
                CheckHeader(kind, length, length);
                int start = _position + HeaderSize;
                _position = start + length;
                return new ValueTask<ReadOnlyMemory<byte>>(_buffer.AsMemory(start, length));
            }
        }

        return ReadSlowAsync(kind, cancellationToken);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            DatabaseBuffers.Return(_buffer);
            _buffer = [];
            if (_assembly is { } assembly)
            {
                _assembly = null;
                DatabaseBuffers.Return(assembly);
            }
        }
    }

    // A length-encoded integer. 0xFB (NULL) and 0xFF are not integers.
    public static ulong ReadLengthEncodedInteger(ReadOnlySpan<byte> payload, ref int position, PacketKind kind)
    {
        if (position >= payload.Length)
        {
            throw Malformed(kind, "a length-encoded integer is missing");
        }

        byte first = payload[position];
        int size = first switch
        {
            < 0xFB => 0,
            0xFC => 2,
            0xFD => 3,
            0xFE => 8,
            _ => throw Malformed(
                kind,
                string.Create(CultureInfo.InvariantCulture, $"a length-encoded integer starts with 0x{first:X2}")
            ),
        };
        if (size == 0)
        {
            position++;
            return first;
        }

        if (payload.Length - position - 1 < size)
        {
            throw Malformed(kind, "a length-encoded integer overruns the packet");
        }

        ReadOnlySpan<byte> bytes = payload.Slice(position + 1, size);
        position += 1 + size;
        return size switch
        {
            2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            3 => bytes[0] | ((ulong)bytes[1] << 8) | ((ulong)bytes[2] << 16),
            _ => BinaryPrimitives.ReadUInt64LittleEndian(bytes),
        };
    }

    // A length-encoded string inside a packet already read: bounded by the packet, so no limit applies.
    public static ReadOnlySpan<byte> ReadLengthEncodedBytes(ReadOnlySpan<byte> payload, ref int position, PacketKind kind)
    {
        ulong length = ReadLengthEncodedInteger(payload, ref position, kind);
        if (length > (ulong)(payload.Length - position))
        {
            throw Malformed(kind, "a length-encoded string overruns the packet");
        }

        ReadOnlySpan<byte> bytes = payload.Slice(position, (int)length);
        position += (int)length;
        return bytes;
    }

    // One field of a text row: false for NULL, else the field's offset and length in the payload. The declared length
    // is checked against MaxFieldBytes before the packet bounds.
    public static bool ReadField(
        ReadOnlySpan<byte> payload,
        ref int position,
        DatabaseLimits limits,
        PacketKind kind,
        out int start,
        out int length
    )
    {
        if (position < payload.Length && payload[position] == PacketHeaders.Null)
        {
            position++;
            start = position;
            length = 0;
            return false;
        }

        ulong declared = ReadLengthEncodedInteger(payload, ref position, kind);
        if (declared > (ulong)limits.MaxFieldBytes)
        {
            throw LimitExceeded(nameof(DatabaseLimits.MaxFieldBytes), limits.MaxFieldBytes, declared, kind);
        }

        if (declared > (ulong)(payload.Length - position))
        {
            throw Malformed(kind, "a field overruns the packet");
        }

        start = position;
        length = (int)declared;
        position += length;
        return true;
    }

    // The first packet of a command's answer: OK, ERR, a LOCAL INFILE request or a column count, checked against
    // MaxColumns.
    public static ResultSetHeader ReadResultSetHeader(ReadOnlySpan<byte> payload, DatabaseLimits limits, out int columnCount)
    {
        columnCount = 0;
        if (payload.IsEmpty)
        {
            throw Malformed(PacketKind.ResultSetHeader, "it is empty");
        }

        switch (payload[0])
        {
            case PacketHeaders.Ok:
                return ResultSetHeader.Ok;
            case PacketHeaders.Err:
                return ResultSetHeader.Error;
            case PacketHeaders.LocalInfile:
                return ResultSetHeader.LocalInfile;
        }

        int position = 0;
        ulong count = ReadLengthEncodedInteger(payload, ref position, PacketKind.ResultSetHeader);
        if (count > (ulong)limits.MaxColumns)
        {
            throw LimitExceeded(
                nameof(DatabaseLimits.MaxColumns),
                limits.MaxColumns,
                count,
                PacketKind.ResultSetHeader,
                "columns"
            );
        }

        if (position != payload.Length)
        {
            throw Malformed(PacketKind.ResultSetHeader, "bytes follow its column count");
        }

        columnCount = (int)count;
        return ResultSetHeader.Columns;
    }

    // Under CLIENT_DEPRECATE_EOF a result set ends with an OK packet whose header is 0xFE. A text row can start with
    // 0xFE only as an 8-byte field length, which makes the row at least MaxPayload bytes.
    public static bool IsEndOfRows(ReadOnlySpan<byte> payload) =>
        payload.Length is > 0 and < MaxPayload && payload[0] == PacketHeaders.Eof;

    internal static DatabaseProtocolException Malformed(PacketKind kind, string fault) =>
        new($"The server sent a malformed {Describe(kind)} packet: {fault}.");

    internal static DatabaseProtocolException LimitExceeded(
        string property,
        int value,
        ulong declared,
        PacketKind kind,
        string unit = "bytes"
    ) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{property} is {value}; the server declared {declared} {unit} in a {Describe(kind)} packet."
            )
        );

    internal static string Describe(PacketKind kind) =>
        kind switch
        {
            PacketKind.Handshake => "handshake",
            PacketKind.Authentication => "authentication",
            PacketKind.Ok => "OK",
            PacketKind.Err => "ERR",
            PacketKind.ResultSetHeader => "result set header",
            PacketKind.ColumnDefinition => "column definition",
            PacketKind.Row => "row",
            PacketKind.PrepareOk => "prepare answer",
            _ => throw new UnreachableException(),
        };

    private async ValueTask<ReadOnlyMemory<byte>> ReadSlowAsync(PacketKind kind, CancellationToken cancellationToken)
    {
        await EnsureAsync(HeaderSize, HeaderSize, cancellationToken).ConfigureAwait(false);
        int length = ReadLength(_buffer.AsSpan(_position));
        CheckHeader(kind, length, length);
        _position += HeaderSize;
        if (length < MaxPayload)
        {
            await EnsureAsync(length, length, cancellationToken).ConfigureAwait(false);
            int start = _position;
            _position += length;
            return _buffer.AsMemory(start, length);
        }

        byte[] assembly = DatabaseBuffers.Rent(length);
        long total = length;
        int written = 0;
        try
        {
            while (true)
            {
                int remaining = length;
                while (remaining > 0)
                {
                    if (_position == _filled)
                    {
                        _position = _filled = 0;
                        await FillAsync(cancellationToken).ConfigureAwait(false);
                    }

                    int count = Math.Min(remaining, _filled - _position);
                    _buffer.AsSpan(_position, count).CopyTo(assembly.AsSpan(written));
                    _position += count;
                    written += count;
                    remaining -= count;
                }

                if (length < MaxPayload)
                {
                    break;
                }

                await EnsureAsync(HeaderSize, HeaderSize, cancellationToken).ConfigureAwait(false);
                length = ReadLength(_buffer.AsSpan(_position));
                CheckHeader(kind, length, total + length);
                _position += HeaderSize;
                total += length;
                if (assembly.Length < total)
                {
                    byte[] grown = DatabaseBuffers.Rent((int)total);
                    assembly.AsSpan(0, written).CopyTo(grown);
                    DatabaseBuffers.Return(assembly);
                    assembly = grown;
                }
            }
        }
        catch
        {
            DatabaseBuffers.Return(assembly);
            throw;
        }

        _assembly = assembly;
        return assembly.AsMemory(0, written);
    }

    // Checks the sequence id of the header at the current position and the logical packet's size so far against its
    // cap, then advances the expected sequence id.
    private void CheckHeader(PacketKind kind, int length, long total)
    {
        byte received = _buffer[_position + 3];
        if (received != SequenceId)
        {
            throw new DatabaseProtocolException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server sent a {Describe(kind)} packet with sequence id {received}; sequence id {SequenceId} was expected."
                )
            );
        }

        (string property, int cap) =
            kind == PacketKind.Row
                ? (nameof(DatabaseLimits.MaxRowBytes), _limits.MaxRowBytes)
                : (nameof(DatabaseLimits.MaxMessageBytes), _limits.MaxMessageBytes);
        if (total > cap)
        {
            throw LimitExceeded(property, cap, (ulong)total, kind);
        }

        SequenceId = unchecked((byte)(SequenceId + 1));
    }

    private static int ReadLength(ReadOnlySpan<byte> header) => header[0] | (header[1] << 8) | (header[2] << 16);

    // Makes at least `needed` bytes from the current position available, growing the buffer (doubling, clamped to
    // `cap`, the size of what is being read) only when it cannot hold them.
    private async ValueTask EnsureAsync(int needed, int cap, CancellationToken cancellationToken)
    {
        while (_filled - _position < needed)
        {
            if (_buffer.Length - _position < needed)
            {
                if (_buffer.Length < needed)
                {
                    Grow((int)Math.Min(Math.Max(2L * _buffer.Length, needed), cap));
                }
                else
                {
                    Compact();
                }
            }

            await FillAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // One read from the stream into the free end of the buffer.
    private async ValueTask FillAsync(CancellationToken cancellationToken)
    {
        int read;
        try
        {
            read = await _stream.ReadAsync(_buffer.AsMemory(_filled), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw new DatabaseConnectionException(
                "The connection to the server broke while reading.",
                isTransient: false,
                outcomeUnknown: true,
                e
            );
        }

        if (read == 0)
        {
            throw new DatabaseConnectionException("The server closed the connection.", isTransient: false, outcomeUnknown: true);
        }

        _filled += read;
    }

    private void Grow(int size)
    {
        byte[] grown = DatabaseBuffers.Rent(size);
        _buffer.AsSpan(_position, _filled - _position).CopyTo(grown);
        DatabaseBuffers.Return(_buffer);
        _buffer = grown;
        _filled -= _position;
        _position = 0;
    }

    private void Compact()
    {
        _buffer.AsSpan(_position, _filled - _position).CopyTo(_buffer);
        _filled -= _position;
        _position = 0;
    }
}
