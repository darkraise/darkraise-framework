using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.Protocol;

// Writes frontend messages into one growable buffer. Every limit the wire imposes (a message length above
// int.MaxValue, more than 65,535 parameters, U+0000 or invalid UTF-16 in a string) is checked before the first byte of
// the message is written, so a refused message leaves the buffer as it was, except a Bind: a value or EndBind refused
// after BeginBind leaves the partial message, and the caller clears the buffer. Messages never quote a value they
// refuse.
[Experimental("DRDATA001")]
internal sealed class MessageWriter : IDisposable
{
    internal const int InitialBufferSize = 8192;
    private const int MaxParameters = ushort.MaxValue;
    private const int ProtocolVersion3 = 196608;
    private const int SslRequestCode = 80877103;
    private const int CancelRequestCode = 80877102;

    private byte[] _buffer = DatabaseBuffers.Rent(InitialBufferSize);
    private int _length;
    private int _bindStart = -1;
    private int _bindRemaining;

    public ReadOnlyMemory<byte> Written => _buffer.AsMemory(0, _length);

    public int Capacity => _buffer.Length;

    internal static void CheckLength(long length)
    {
        if (length > int.MaxValue)
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"A message of {length} bytes exceeds the protocol's limit of 2147483647 bytes."
                ),
                nameof(length)
            );
        }
    }

    public void Clear()
    {
        _length = 0;
        _bindStart = -1;
    }

    // Empties the buffer and returns an oversized one to the pool.
    public void Reset()
    {
        _length = 0;
        _bindStart = -1;
        if (_buffer.Length > InitialBufferSize)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = DatabaseBuffers.Rent(InitialBufferSize);
        }
    }

    public void Dispose()
    {
        if (_buffer.Length > 0)
        {
            DatabaseBuffers.Return(_buffer);
            _buffer = [];
            _length = 0;
        }
    }

    public void WriteStartupMessage(IReadOnlyList<KeyValuePair<string, string>> parameters)
    {
        long size = 4 + 4 + 1;
        Span<int> counts = parameters.Count <= 32 ? stackalloc int[2 * parameters.Count] : new int[2 * parameters.Count];
        for (int i = 0; i < parameters.Count; i++)
        {
            counts[2 * i] = TextBytes(parameters[i].Key, "A startup parameter name");
            counts[2 * i + 1] = TextBytes(parameters[i].Value, "A startup parameter value");
            size += counts[2 * i] + 1 + counts[2 * i + 1] + 1;
        }

        CheckLength(size);
        Ensure((int)size);
        WriteInt32((int)size);
        WriteInt32(ProtocolVersion3);
        for (int i = 0; i < parameters.Count; i++)
        {
            WriteCString(parameters[i].Key, counts[2 * i]);
            WriteCString(parameters[i].Value, counts[2 * i + 1]);
        }

        WriteByte(0);
    }

    public void WriteSslRequest()
    {
        Ensure(8);
        WriteInt32(8);
        WriteInt32(SslRequestCode);
    }

    public void WriteCancelRequest(int processId, ReadOnlySpan<byte> secretKey)
    {
        int size = 12 + secretKey.Length;
        Ensure(size);
        WriteInt32(size);
        WriteInt32(CancelRequestCode);
        WriteInt32(processId);
        WriteBytes(secretKey);
    }

    public void WriteParse(string statement, string sql, ReadOnlySpan<uint> parameterTypes)
    {
        CheckParameterCount(parameterTypes.Length);
        int nameBytes = TextBytes(statement, "A statement name");
        int sqlBytes = TextBytes(sql, "The SQL text");
        long length = 4 + nameBytes + 1L + sqlBytes + 1 + 2 + 4L * parameterTypes.Length;
        BeginMessage('P', length);
        WriteCString(statement, nameBytes);
        WriteCString(sql, sqlBytes);
        WriteInt16((short)parameterTypes.Length);
        foreach (uint type in parameterTypes)
        {
            WriteUInt32(type);
        }
    }

    // A Bind is written in three steps so that codecs write each value straight into the buffer: BeginBind, one
    // WriteBindValue or WriteBindNull per parameter, EndBind.
    public void BeginBind(string portal, string statement, ReadOnlySpan<short> parameterFormats, int parameterCount)
    {
        CheckParameterCount(parameterCount);
        CheckParameterCount(parameterFormats.Length);
        int portalBytes = TextBytes(portal, "A portal name");
        int statementBytes = TextBytes(statement, "A statement name");
        long head = 4 + portalBytes + 1L + statementBytes + 1 + 2 + 2L * parameterFormats.Length + 2;
        _bindStart = _length;
        BeginMessage('B', head);
        WriteCString(portal, portalBytes);
        WriteCString(statement, statementBytes);
        WriteInt16((short)parameterFormats.Length);
        foreach (short format in parameterFormats)
        {
            WriteInt16(format);
        }

        WriteInt16((short)parameterCount);
        _bindRemaining = parameterCount;
    }

    public void WriteBindNull()
    {
        NextBindValue(0);
        WriteInt32(-1);
    }

    public void WriteBindValue(ReadOnlySpan<byte> value) => value.CopyTo(WriteBindValue(value.Length));

    // Reserves a value of `length` bytes and returns the span to fill.
    public Span<byte> WriteBindValue(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        NextBindValue(length);
        WriteInt32(length);
        Span<byte> value = _buffer.AsSpan(_length, length);
        _length += length;
        return value;
    }

    public void EndBind(ReadOnlySpan<short> resultFormats)
    {
        if (_bindStart < 0 || _bindRemaining != 0)
        {
            throw new InvalidOperationException("EndBind needs a BeginBind and one value per parameter.");
        }

        CheckParameterCount(resultFormats.Length);
        CheckLength((long)_length - _bindStart - 1 + 2 + 2L * resultFormats.Length);
        Ensure(2 + 2 * resultFormats.Length);
        WriteInt16((short)resultFormats.Length);
        foreach (short format in resultFormats)
        {
            WriteInt16(format);
        }

        BinaryPrimitives.WriteInt32BigEndian(_buffer.AsSpan(_bindStart + 1), _length - _bindStart - 1);
        _bindStart = -1;
    }

    public void WriteDescribe(byte kind, string name) => WriteKindAndName('D', kind, name);

    public void WriteClose(byte kind, string name) => WriteKindAndName('C', kind, name);

    public void WriteExecute(string portal, int maxRows)
    {
        int portalBytes = TextBytes(portal, "A portal name");
        BeginMessage('E', 4 + portalBytes + 1L + 4);
        WriteCString(portal, portalBytes);
        WriteInt32(maxRows);
    }

    public void WriteSync() => BeginMessage('S', 4);

    public void WriteTerminate() => BeginMessage('X', 4);

    public void WriteQuery(string sql)
    {
        int sqlBytes = TextBytes(sql, "The SQL text");
        BeginMessage('Q', 4 + sqlBytes + 1L);
        WriteCString(sql, sqlBytes);
    }

    // A cleartext or MD5 password response.
    public void WritePasswordMessage(string password)
    {
        int bytes = TextBytes(password, "The password");
        BeginMessage('p', 4 + bytes + 1L);
        WriteCString(password, bytes);
    }

    public void WriteSaslInitialResponse(string mechanism, ReadOnlySpan<byte> data)
    {
        int mechanismBytes = TextBytes(mechanism, "The SASL mechanism");
        BeginMessage('p', 4 + mechanismBytes + 1L + 4 + data.Length);
        WriteCString(mechanism, mechanismBytes);
        WriteInt32(data.Length);
        WriteBytes(data);
    }

    public void WriteSaslResponse(ReadOnlySpan<byte> data)
    {
        BeginMessage('p', 4L + data.Length);
        WriteBytes(data);
    }

    public void WriteCopyFail(string message)
    {
        int bytes = TextBytes(message, "The copy failure message");
        BeginMessage('f', 4 + bytes + 1L);
        WriteCString(message, bytes);
    }

    private void WriteKindAndName(char type, byte kind, string name)
    {
        if (kind is not ((byte)'S' or (byte)'P'))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "The kind is S (statement) or P (portal).");
        }

        int nameBytes = TextBytes(name, "A statement or portal name");
        BeginMessage(type, 4 + 1 + nameBytes + 1L);
        WriteByte(kind);
        WriteCString(name, nameBytes);
    }

    private static void CheckParameterCount(int count)
    {
        if (count > MaxParameters)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"A statement takes at most 65535 parameters, not {count}.")
            );
        }
    }

    // The UTF-8 length of a string the protocol carries as a C-string; `what` names it without quoting it.
    private static int TextBytes(string value, string what)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException($"{what} contains U+0000, which the protocol cannot carry.");
        }

        try
        {
            return BackendMessage.StrictUtf8.GetByteCount(value);
        }
        catch (EncoderFallbackException)
        {
            // The encoder's own message names the character and its index, a fragment of the value.
            throw new ArgumentException($"{what} is not valid UTF-16.");
        }
    }

    private void NextBindValue(int length)
    {
        if (_bindStart < 0 || _bindRemaining == 0)
        {
            throw new InvalidOperationException("Every parameter of the Bind already has a value.");
        }

        CheckLength((long)_length - _bindStart - 1 + 4 + length + 2);
        Ensure(4 + length);
        _bindRemaining--;
    }

    // Checks the message's length (type byte excluded), then writes its type and length.
    private void BeginMessage(char type, long length)
    {
        CheckLength(length);
        Ensure((int)Math.Min(1L + length, int.MaxValue));
        WriteByte((byte)type);
        WriteInt32((int)length);
    }

    private void Ensure(int additional)
    {
        long needed = (long)_length + additional;
        if (needed <= _buffer.Length)
        {
            return;
        }

        if (needed > Array.MaxLength)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"The messages need {needed} bytes, more than one buffer holds.")
            );
        }

        byte[] grown = DatabaseBuffers.Rent((int)Math.Max(needed, Math.Min(2L * _buffer.Length, Array.MaxLength)));
        _buffer.AsSpan(0, _length).CopyTo(grown);
        DatabaseBuffers.Return(_buffer);
        _buffer = grown;
    }

    private void WriteByte(byte value) => _buffer[_length++] = value;

    private void WriteInt16(short value)
    {
        BinaryPrimitives.WriteInt16BigEndian(_buffer.AsSpan(_length), value);
        _length += 2;
    }

    private void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32BigEndian(_buffer.AsSpan(_length), value);
        _length += 4;
    }

    private void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(_length), value);
        _length += 4;
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_buffer.AsSpan(_length));
        _length += bytes.Length;
    }

    private void WriteCString(string value, int byteCount)
    {
        BackendMessage.StrictUtf8.GetBytes(value, _buffer.AsSpan(_length, byteCount));
        _length += byteCount;
        WriteByte(0);
    }
}
