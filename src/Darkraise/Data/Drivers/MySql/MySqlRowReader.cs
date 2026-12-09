using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;
using Darkraise.Data.Drivers.MySql.Types;

namespace Darkraise.Data.Drivers.MySql;

// Reads the results of one command from the connection's packet reader. A row is located when it is read, each
// field's offset and length kept in arrays sized once per result, and the getters decode straight from the packet
// buffer, so ReadAsync completes synchronously while whole rows are buffered and a row costs no allocation beyond the
// values returned. Binary rows come from COM_STMT_EXECUTE, text rows from COM_QUERY. A getter's failure names the
// column, its server type and the getter, never the value.
[Experimental("DRDATA001")]
internal sealed class MySqlRowReader : RowReader
{
    private const int MaxColumnNameChars = 128;

    private readonly MySqlConnection _connection;
    private readonly bool _binary;

    // The prepared statement whose first result's column definitions are cached; null once that result is read.
    private PreparedStatements.Entry? _statement;
    private ColumnDefinition[] _columns = [];
    private int[] _starts = [];

    // -1 marks NULL.
    private int[] _lengths = [];
    private ReadOnlyMemory<byte> _row;
    private State _state;
    private long _recordsAffected = -1;
    private long _lastInsertId;
    private bool _disposed;

    internal MySqlRowReader(MySqlConnection connection, bool binary, PreparedStatements.Entry? statement = null)
    {
        _connection = connection;
        _binary = binary;
        _statement = statement;
    }

    private enum State
    {
        BeforeRow,
        OnRow,

        // The current result is read to its end and another follows.
        ResultDone,
        Finished,
    }

    public override int FieldCount => _columns.Length;

    public override long RecordsAffected => _recordsAffected;

    public override long LastInsertId => _lastInsertId;

    // Reads the first result's header.
    internal ValueTask StartAsync(CancellationToken cancellationToken) => ReadResultAsync(cancellationToken);

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_state is not (State.BeforeRow or State.OnRow))
        {
            return new ValueTask<bool>(false);
        }

        ValueTask<ReadOnlyMemory<byte>> next = _connection.ReadPacketAsync(PacketKind.Row, cancellationToken);
        return next.IsCompletedSuccessfully ? new ValueTask<bool>(OnPacket(next.Result)) : ReadSlowAsync(next);
    }

    public override async ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (_state is State.BeforeRow or State.OnRow)
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_state != State.ResultDone)
        {
            return false;
        }

        await ReadResultAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public override string GetFieldName(int ordinal) => _columns[CheckOrdinal(ordinal)].Name;

    [SuppressMessage(
        "Usage",
        "CA2201",
        Justification = "RowReader.GetOrdinal documents IndexOutOfRangeException, as ADO.NET does."
    )]
    public override int GetOrdinal(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        for (int i = 0; i < _columns.Length; i++)
        {
            if (string.Equals(_columns[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (int i = 0; i < _columns.Length; i++)
        {
            if (string.Equals(_columns[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new IndexOutOfRangeException($"The result has no column named {name}.");
    }

    public override bool IsNull(int ordinal)
    {
        CheckOrdinal(ordinal);
        CheckRow();
        return _lengths[ordinal] < 0;
    }

    // Only the benchmark columns are read so far: TINYINT as a boolean, DECIMAL, DOUBLE, DATETIME and a CHAR(36) GUID,
    // binary protocol only; every other case keeps NotSupportedException.
    public override bool GetBoolean(int ordinal)
    {
        ReadOnlySpan<byte> data = BenchValue(ordinal, nameof(GetBoolean), ColumnTypes.Tiny);
        return data[0] != 0;
    }

    public override short GetInt16(int ordinal)
    {
        long value = Integer(ordinal, nameof(GetInt16), short.MinValue, short.MaxValue);
        return (short)value;
    }

    public override int GetInt32(int ordinal)
    {
        long value = Integer(ordinal, nameof(GetInt32), int.MinValue, int.MaxValue);
        return (int)value;
    }

    public override long GetInt64(int ordinal) => Integer(ordinal, nameof(GetInt64), long.MinValue, long.MaxValue);

    public override float GetSingle(int ordinal) => throw NotYet(ordinal, nameof(GetSingle));

    public override double GetDouble(int ordinal) =>
        BinaryCodecs.ReadDouble(BenchValue(ordinal, nameof(GetDouble), ColumnTypes.Double));

    public override decimal GetDecimal(int ordinal) =>
        BinaryCodecs.TryReadDecimal(BenchValue(ordinal, nameof(GetDecimal), ColumnTypes.NewDecimal), out decimal value)
            ? value
            : throw OutOfRange(ordinal, nameof(GetDecimal));

    public override string GetString(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetString));
        return TextCodecs.IsString(_columns[ordinal]) ? TextCodecs.ReadString(data) : throw Mismatch(ordinal, nameof(GetString));
    }

    public override byte[] GetBytes(int ordinal) => throw NotYet(ordinal, nameof(GetBytes));

    public override Guid GetGuid(int ordinal)
    {
        if (_columns[CheckOrdinal(ordinal)].CharacterSet == BinaryCodecs.BinaryCharacterSet)
        {
            throw NotYet(ordinal, nameof(GetGuid));
        }

        return BinaryCodecs.TryReadGuidText(BenchValue(ordinal, nameof(GetGuid), ColumnTypes.String), out Guid value)
            ? value
            : throw OutOfRange(ordinal, nameof(GetGuid));
    }

    public override DateOnly GetDateOnly(int ordinal) => throw NotYet(ordinal, nameof(GetDateOnly));

    public override TimeOnly GetTimeOnly(int ordinal) => throw NotYet(ordinal, nameof(GetTimeOnly));

    public override DateTime GetDateTime(int ordinal)
    {
        ReadOnlySpan<byte> data = BenchValue(ordinal, nameof(GetDateTime), ColumnTypes.DateTime);
        if (!BinaryCodecs.IsDateTimeLength(data.Length))
        {
            throw new DatabaseProtocolException(
                $"Column {ColumnName(ordinal)} (DATETIME) holds a binary value of {data.Length} bytes; DATETIME has 0, 4, 7 or 11."
            );
        }

        return BinaryCodecs.TryReadDateTime(data, out DateTime value) ? value : throw OutOfRange(ordinal, nameof(GetDateTime));
    }

    public override DateTimeOffset GetDateTimeOffset(int ordinal) => throw NotYet(ordinal, nameof(GetDateTimeOffset));

    public override TimeSpan GetTimeSpan(int ordinal) => throw NotYet(ordinal, nameof(GetTimeSpan));

    // Reads what remains of the answer, so the connection is idle for its next command; an error read here belongs to
    // a result the caller abandoned and is not rethrown. A drain that fails otherwise leaves the protocol out of step,
    // and the connection breaks.
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            while (_state != State.Finished && !_connection.IsBroken)
            {
                await NextResultAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is DatabaseException or OperationCanceledException)
        {
            // A server error ended the command and left the connection idle; any other failure has broken it.
        }
        finally
        {
            if (_state != State.Finished && !_connection.IsBroken)
            {
                _connection.Break();
            }

            _disposed = true;
            _row = default;
            _connection.ReaderClosed(this);
        }
    }

    private async ValueTask<bool> ReadSlowAsync(ValueTask<ReadOnlyMemory<byte>> next) =>
        OnPacket(await next.ConfigureAwait(false));

    // A row, the OK packet ending the result, or the ERR that ends the command.
    private bool OnPacket(ReadOnlyMemory<byte> packet)
    {
        ReadOnlySpan<byte> payload = packet.Span;
        if (PacketReader.IsEndOfRows(payload))
        {
            EndResult(OkPacket.Parse(payload), rows: true);
            return false;
        }

        if (!payload.IsEmpty && payload[0] == PacketHeaders.Err)
        {
            _state = State.Finished;
            _row = default;
            throw ServerErrors.ToException(ErrPacket.Parse(payload), _connection.Options, statementIndex: null);
        }

        try
        {
            if (_binary)
            {
                LocateBinary(payload);
            }
            else
            {
                LocateText(payload);
            }
        }
        catch (DatabaseProtocolException)
        {
            _state = State.Finished;
            _connection.Break();
            throw;
        }

        _row = packet;
        _state = State.OnRow;
        return true;
    }

    // A binary row: the header 0x00, the null bitmap (column i at bit i + 2), then each non-null value in its type's
    // layout.
    private void LocateBinary(ReadOnlySpan<byte> row)
    {
        int bitmap = (_columns.Length + 9) / 8;
        if (row.IsEmpty || row[0] != 0 || row.Length < 1 + bitmap)
        {
            throw PacketReader.Malformed(PacketKind.Row, "its header or null bitmap is missing");
        }

        DatabaseLimits limits = _connection.Options.Limits;
        int position = 1 + bitmap;
        for (int i = 0; i < _columns.Length; i++)
        {
            int bit = i + 2;
            if ((row[1 + (bit >> 3)] & (1 << (bit & 7))) != 0)
            {
                _lengths[i] = -1;
                continue;
            }

            int layout = BinaryCodecs.Layout(_columns[i].Type);
            int length;
            if (layout > 0)
            {
                length = layout;
            }
            else if (layout == BinaryCodecs.LengthByte)
            {
                if (position >= row.Length)
                {
                    throw PacketReader.Malformed(PacketKind.Row, "a value overruns the packet");
                }

                length = row[position++];
            }
            else
            {
                ulong declared = PacketReader.ReadLengthEncodedInteger(row, ref position, PacketKind.Row);
                if (declared > (ulong)limits.MaxFieldBytes)
                {
                    throw PacketReader.LimitExceeded(
                        nameof(DatabaseLimits.MaxFieldBytes),
                        limits.MaxFieldBytes,
                        declared,
                        PacketKind.Row
                    );
                }

                length = declared > int.MaxValue ? int.MaxValue : (int)declared;
            }

            if (length > row.Length - position)
            {
                throw PacketReader.Malformed(PacketKind.Row, "a value overruns the packet");
            }

            _starts[i] = position;
            _lengths[i] = length;
            position += length;
        }

        if (position != row.Length)
        {
            throw PacketReader.Malformed(PacketKind.Row, "bytes follow its last value");
        }
    }

    private void LocateText(ReadOnlySpan<byte> row)
    {
        DatabaseLimits limits = _connection.Options.Limits;
        int position = 0;
        for (int i = 0; i < _columns.Length; i++)
        {
            bool present = PacketReader.ReadField(row, ref position, limits, PacketKind.Row, out int start, out int length);
            _starts[i] = start;
            _lengths[i] = present ? length : -1;
        }

        if (position != row.Length)
        {
            throw PacketReader.Malformed(PacketKind.Row, "bytes follow its last field");
        }
    }

    // The header of the next result: an OK (no rows), the ERR that ends the command, or a column count and the
    // column definitions.
    private async ValueTask ReadResultAsync(CancellationToken cancellationToken)
    {
        PreparedStatements.Entry? statement = _statement;
        _statement = null;
        ReadOnlyMemory<byte> header = await _connection
            .ReadPacketAsync(PacketKind.ResultSetHeader, cancellationToken)
            .ConfigureAwait(false);
        switch (PacketReader.ReadResultSetHeader(header.Span, _connection.Options.Limits, out int count))
        {
            case ResultSetHeader.Error:
                _state = State.Finished;
                throw ServerErrors.ToException(ErrPacket.Parse(header.Span), _connection.Options, statementIndex: null);
            case ResultSetHeader.LocalInfile:
                _state = State.Finished;
                _connection.Break();
                throw new DatabaseProtocolException(
                    "The server asked for a LOCAL INFILE transfer, which this driver never performs, so the connection is closed."
                );
            case ResultSetHeader.Ok:
                _columns = [];
                EndResult(OkPacket.Parse(header.Span), rows: false);
                return;
        }

        _columns = await ReadColumnsAsync(count, statement, cancellationToken).ConfigureAwait(false);
        if (_starts.Length < count)
        {
            _starts = new int[count];
            _lengths = new int[count];
        }

        _recordsAffected = -1;
        _lastInsertId = 0;
        _state = State.BeforeRow;
    }

    // A prepared statement's first result keeps the cached definitions whose bytes are unchanged, so a warm execute
    // decodes no column name; any other result parses each definition.
    private async ValueTask<ColumnDefinition[]> ReadColumnsAsync(
        int count,
        PreparedStatements.Entry? statement,
        CancellationToken cancellationToken
    )
    {
        ColumnDefinition[]? columns = null;
        byte[][]? bytes = null;
        for (int i = 0; i < count; i++)
        {
            ReadOnlyMemory<byte> definition = await _connection
                .ReadPacketAsync(PacketKind.ColumnDefinition, cancellationToken)
                .ConfigureAwait(false);
            if (statement?.Cached(count, i, definition.Span) is { } cached)
            {
                if (columns is not null)
                {
                    columns[i] = cached;
                    bytes![i] = statement.ColumnBytes[i];
                }

                continue;
            }

            if (columns is null)
            {
                columns = new ColumnDefinition[count];
                if (statement is not null)
                {
                    bytes = new byte[count][];
                    for (int j = 0; j < i; j++)
                    {
                        columns[j] = statement.Columns[j];
                        bytes[j] = statement.ColumnBytes[j];
                    }
                }
            }

            columns[i] = ColumnDefinition.Parse(definition.Span);
            if (bytes is not null)
            {
                bytes[i] = definition.ToArray();
            }
        }

        if (statement is null)
        {
            return columns ?? [];
        }

        if (columns is null)
        {
            return count == 0 ? [] : statement.Columns;
        }

        statement.Store(columns, bytes!);
        return columns;
    }

    private void EndResult(OkPacket ok, bool rows)
    {
        _row = default;
        if (!rows)
        {
            _recordsAffected = (long)Math.Min(ok.AffectedRows, long.MaxValue);
            _lastInsertId = (long)Math.Min(ok.LastInsertId, long.MaxValue);
        }

        _connection.Observe(ok);
        _state = (ok.StatusFlags & ServerStatus.MoreResultsExist) != 0 ? State.ResultDone : State.Finished;
    }

    private int CheckOrdinal(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, _columns.Length);
        return ordinal;
    }

    private void CheckRow()
    {
        if (_state != State.OnRow)
        {
            throw new InvalidOperationException("No row is current; ReadAsync must return true first.");
        }
    }

    private ReadOnlySpan<byte> Value(int ordinal, string getter)
    {
        CheckOrdinal(ordinal);
        CheckRow();
        int length = _lengths[ordinal];
        if (length < 0)
        {
            throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({ColumnTypes.Describe(_columns[ordinal].Type)}) is NULL; {getter} cannot read it. Check IsNull first."
            );
        }

        return _row.Span.Slice(_starts[ordinal], length);
    }

    // The value of a benchmark column of the one server type the getter reads so far, in a binary row.
    private ReadOnlySpan<byte> BenchValue(int ordinal, string getter, byte type)
    {
        if (!_binary || _columns[CheckOrdinal(ordinal)].Type != type)
        {
            throw NotYet(ordinal, getter);
        }

        return Value(ordinal, getter);
    }

    private long Integer(int ordinal, string getter, long min, long max)
    {
        ReadOnlySpan<byte> data = Value(ordinal, getter);
        ColumnDefinition column = _columns[ordinal];
        if (!BinaryCodecs.IsInteger(column.Type))
        {
            throw Mismatch(ordinal, getter);
        }

        bool fits = _binary
            ? BinaryCodecs.TryReadInt64(data, column.Type, column.IsUnsigned, out long value)
            : TextCodecs.TryReadInt64(data, column.IsUnsigned, out value);
        return fits && value >= min && value <= max ? value : throw OutOfRange(ordinal, getter);
    }

    private InvalidCastException Mismatch(int ordinal, string getter) =>
        new(
            $"Column {ColumnName(ordinal)} has the server type {ColumnTypes.Describe(_columns[ordinal].Type)}, which {getter} does not read."
        );

    private InvalidCastException OutOfRange(int ordinal, string getter) =>
        new(
            $"Column {ColumnName(ordinal)} ({ColumnTypes.Describe(_columns[ordinal].Type)}) holds a value that the type {getter} returns cannot hold."
        );

    private NotSupportedException NotYet(int ordinal, string getter)
    {
        CheckOrdinal(ordinal);
        return new NotSupportedException(
            $"{getter} is not supported yet by the MySQL driver (column {ColumnName(ordinal)}, {ColumnTypes.Describe(_columns[ordinal].Type)})."
        );
    }

    private string ColumnName(int ordinal)
    {
        var name = new StringBuilder();
        LogText.Append(name, _columns[ordinal].Name, MaxColumnNameChars);
        return name.ToString();
    }
}
