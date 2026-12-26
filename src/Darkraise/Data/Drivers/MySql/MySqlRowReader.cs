using System.Diagnostics;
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

    // A batch's statements in order, null for one command; the wrap around them, if any.
    private readonly Statement[]? _batch;
    private readonly BatchWrap? _wrap;
    private bool _binary;

    // The batch's statement whose answer is being read; the current result is its last and another statement follows.
    private int _index;
    private bool _nextStatement;

    // Work the last packet left for an asynchronous step: a batch statement's ERR read among its rows, or the wrap's
    // closing write after the last result.
    private ErrPacket? _failure;
    private bool _closing;

    // A COMMIT failure, or a closing write lost with the COMMIT in flight, which DisposeAsync rethrows rather than
    // swallows; _disposing tells a drain bound's expiry from the caller's cancellation.
    private Exception? _commitFailure;
    private bool _disposing;

    // The prepared statement whose first result's column definitions are cached; null once that result is read.
    private PreparedStatements.Entry? _statement;
    private ColumnDefinition[] _columns = [];
    private int[] _starts = [];

    // -1 marks NULL.
    private int[] _lengths = [];
    private ReadOnlyMemory<byte> _row;
    private State _state;
    private long _recordsAffected = -1;
    private ulong _lastInsertId;
    private long _affectedTotal;

    // A result of the current statement was surfaced, so an OK packet that follows is a CALL's trailing OK.
    private bool _resultRead;
    private bool _disposed;

    internal MySqlRowReader(MySqlConnection connection, bool binary, PreparedStatements.Entry? statement = null)
    {
        _connection = connection;
        _binary = binary;
        _statement = statement;
    }

    // The answers of a batch's execute write, led by the wrap's prefix answers when there is a wrap.
    internal MySqlRowReader(MySqlConnection connection, Statement[] batch, BatchWrap? wrap)
    {
        _connection = connection;
        _batch = batch;
        _wrap = wrap;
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

    public override long LastInsertId =>
        _lastInsertId <= long.MaxValue
            ? (long)_lastInsertId
            : throw new InvalidCastException(
                $"The server reported a LastInsertId of {_lastInsertId}, above Int64.MaxValue; LastInsertId cannot hold it."
            );

    // The affected counts of every statement read so far, a CALL's trailing OK included.
    internal long AffectedTotal => _affectedTotal;

    // The caller statement whose answer is being read: a batch's index, 0 for one command.
    private int StatementIndex => _batch is null ? 0 : _index;

    // Reads the first result's header, after the wrap's prefix answers for a wrapped batch.
    internal ValueTask<bool> StartAsync(CancellationToken cancellationToken) =>
        _batch is null ? ReadResultAsync(cancellationToken) : StartBatchAsync(cancellationToken);

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_state is not (State.BeforeRow or State.OnRow))
        {
            return new ValueTask<bool>(false);
        }

        ValueTask<ReadOnlyMemory<byte>> next = _connection.ReadPacketAsync(PacketKind.Row, cancellationToken);
        if (!next.IsCompletedSuccessfully)
        {
            return ReadSlowAsync(next, cancellationToken);
        }

        bool row = OnPacket(next.Result);
        return _failure is null && !_closing ? new ValueTask<bool>(row) : SettleThenAsync(row, cancellationToken);
    }

    // A CALL's trailing OK is not a result: it ends the statement, and a batch moves on to its next statement.
    public override async ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (_state is State.BeforeRow or State.OnRow)
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        while (_state == State.ResultDone)
        {
            if (_nextStatement)
            {
                _nextStatement = false;
                Begin(_index + 1);
            }

            if (await ReadResultAsync(cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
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

    // Every integer type but YEAR (0 false, any other value true; decision 12 of the provider spec) and BIT(1).
    public override bool GetBoolean(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBoolean));
        ColumnDefinition column = _columns[ordinal];
        if (column.Type == ColumnTypes.Bit && column.ColumnLength == 1)
        {
            return data.Length == 1
                ? data[0] != 0
                : throw new DatabaseProtocolException($"Column {ColumnName(ordinal)} (BIT(1)) holds {data.Length} bytes, not 1.");
        }

        if (column.Type == ColumnTypes.Year || !BinaryCodecs.IsInteger(column.Type))
        {
            throw Mismatch(ordinal, nameof(GetBoolean));
        }

        if (_binary)
        {
            return data.ContainsAnyExcept((byte)0);
        }

        // An unsigned BIGINT above long.MaxValue is not zero.
        return !TextCodecs.TryReadInt64(data, column.IsUnsigned, out long value) || value != 0;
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

    public override float GetSingle(int ordinal)
    {
        ReadOnlySpan<byte> data = Typed(ordinal, nameof(GetSingle), ColumnTypes.Float);
        return _binary ? BinaryCodecs.ReadSingle(data) : TextCodecs.ReadSingle(data);
    }

    // DOUBLE, and FLOAT widened.
    public override double GetDouble(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDouble));
        return _columns[ordinal].Type switch
        {
            ColumnTypes.Double => _binary ? BinaryCodecs.ReadDouble(data) : TextCodecs.ReadDouble(data),
            ColumnTypes.Float => _binary ? BinaryCodecs.ReadSingle(data) : TextCodecs.ReadDouble(data),
            _ => throw Mismatch(ordinal, nameof(GetDouble)),
        };
    }

    public override decimal GetDecimal(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDecimal));
        if (_columns[ordinal].Type is not (ColumnTypes.NewDecimal or ColumnTypes.Decimal))
        {
            throw Mismatch(ordinal, nameof(GetDecimal));
        }

        return TextCodecs.TryReadDecimal(data, out decimal value, _connection.RoundsDecimals)
            ? value
            : throw OutOfRange(ordinal, nameof(GetDecimal));
    }

    public override string GetString(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetString));
        return TextCodecs.IsString(_columns[ordinal]) ? TextCodecs.ReadString(data) : throw Mismatch(ordinal, nameof(GetString));
    }

    public override byte[] GetBytes(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBytes));
        return TextCodecs.IsBytes(_columns[ordinal]) ? data.ToArray() : throw Mismatch(ordinal, nameof(GetBytes));
    }

    // Judged by the value (spec §3.6): 36 characters in the D form from a string column, 16 bytes from a binary one.
    public override Guid GetGuid(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetGuid));
        ColumnDefinition column = _columns[ordinal];
        bool binary = TextCodecs.IsBytes(column);
        if (!binary && !TextCodecs.IsString(column))
        {
            throw Mismatch(ordinal, nameof(GetGuid));
        }

        return BinaryCodecs.TryReadGuid(data, binary, out Guid value)
            ? value
            : throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({ColumnTypes.Describe(column.Type)}) holds a value that is not a GUID: GetGuid reads 36 characters in the D form from a string column and 16 bytes from a binary one."
            );
    }

    public override DateOnly GetDateOnly(int ordinal)
    {
        ReadOnlySpan<byte> data = Typed(ordinal, nameof(GetDateOnly), ColumnTypes.Date);
        if (_binary)
        {
            return BinaryCodecs.TryReadDateTime(Temporal(ordinal, data), out DateTime value)
                ? DateOnly.FromDateTime(value)
                : throw OutOfRange(ordinal, nameof(GetDateOnly));
        }

        return TextCodecs.TryReadDate(data, out DateOnly date) ? date : throw OutOfRange(ordinal, nameof(GetDateOnly));
    }

    // TIME within 00:00:00 to 23:59:59.999999.
    public override TimeOnly GetTimeOnly(int ordinal)
    {
        TimeSpan value = Time(ordinal, nameof(GetTimeOnly));
        return value >= TimeSpan.Zero && value.Ticks < TimeSpan.TicksPerDay
            ? TimeOnly.FromTimeSpan(value)
            : throw OutOfRange(ordinal, nameof(GetTimeOnly));
    }

    public override TimeSpan GetTimeSpan(int ordinal) => Time(ordinal, nameof(GetTimeSpan));

    // DATETIME and TIMESTAMP, as Unspecified; a DATETIME as the connection's DateTimeReadKind.
    public override DateTime GetDateTime(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateTime));
        byte type = _columns[ordinal].Type;
        if (type is not (ColumnTypes.DateTime or ColumnTypes.Timestamp))
        {
            throw Mismatch(ordinal, nameof(GetDateTime));
        }

        bool read = _binary
            ? BinaryCodecs.TryReadDateTime(Temporal(ordinal, data), out DateTime value)
            : TextCodecs.TryReadDateTime(data, out value);
        if (!read)
        {
            throw OutOfRange(ordinal, nameof(GetDateTime));
        }

        return type == ColumnTypes.DateTime ? DateTime.SpecifyKind(value, _connection.DateTimeReadKind) : value;
    }

    // DATETIME only, as the UTC wall clock: a TIMESTAMP passes through the session time_zone (spec §3.6, A38).
    public override DateTimeOffset GetDateTimeOffset(int ordinal)
    {
        CheckOrdinal(ordinal);
        if (_columns[ordinal].Type == ColumnTypes.Timestamp)
        {
            throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} (TIMESTAMP) is converted through the session time_zone, so GetDateTimeOffset does not read it: store a DateTimeOffset in a DATETIME column, or read the TIMESTAMP with GetDateTime."
            );
        }

        if (_columns[ordinal].Type != ColumnTypes.DateTime)
        {
            throw Mismatch(ordinal, nameof(GetDateTimeOffset));
        }

        return new DateTimeOffset(GetDateTime(ordinal).Ticks, TimeSpan.Zero);
    }

    // Reads what remains of the answer, so the connection is idle for its next command, within the idle rule's bounds
    // (MaxDrainBytes read and Cancellation Timeout; past either the connection breaks, a wrap with nothing committed).
    // A wrapped batch then commits when no statement failed and rolls back otherwise. An error read here belongs to a
    // result the caller abandoned and is not rethrown; a failed COMMIT is, since it decides the batch's outcome. A
    // drain that fails otherwise leaves the protocol out of step, and the connection breaks.
    public override ValueTask DisposeAsync() => CloseAsync(kill: false);

    // The idle rule at a return to the pool (spec §3.5): as DisposeAsync, except that past either bound KILL QUERY goes
    // out and the rest is read within Cancellation Timeout more; the kill's 1317 leaves the connection idle, and an
    // answer that completed despite the kill breaks it, since the kill may still land on a later command.
    internal ValueTask DrainAtReturnAsync() => CloseAsync(kill: true);

    private async ValueTask CloseAsync(bool kill)
    {
        if (_disposed)
        {
            return;
        }

        _disposing = true;
        TimeSpan bound = _connection.Options.CancellationTimeout;
        using var timeout = new CancellationTokenSource();
        if (kill)
        {
            // The reads stay armed: the shared deadline sends the kill rather than drop the socket mid-packet.
            _connection.BeginDrain(bound > TimeSpan.Zero ? bound : Timeout.InfiniteTimeSpan);
        }
        else
        {
            _connection.EndCommandWaits();
            if (bound > TimeSpan.Zero)
            {
                timeout.CancelAfter(bound);
            }
        }

        long limit = _connection.Options.Limits.MaxDrainBytes;
        long start = _connection.BytesRead;
        long began = Stopwatch.GetTimestamp();
        long killedAt = 0;
        try
        {
            while (!_connection.IsBroken && (_state != State.Finished || _failure is not null || _closing))
            {
                bool past =
                    _connection.BytesRead - start > limit
                    || (kill && bound > TimeSpan.Zero && Stopwatch.GetElapsedTime(began) > bound);
                if (past && !kill)
                {
                    _connection.Break();
                    DriverLog.DrainSettled(
                        _connection.Options,
                        "the rest of its answer ran past Max Drain Bytes or the Cancellation Timeout, so the connection is closed"
                            + (_wrap is null ? "" : " and the batch's transaction ends uncommitted")
                    );
                    break;
                }

                if (past && killedAt == 0)
                {
                    _connection.KillRunningStatement();
                    killedAt = Stopwatch.GetTimestamp();
                }
                else if (killedAt != 0 && bound > TimeSpan.Zero && Stopwatch.GetElapsedTime(killedAt) > bound)
                {
                    // Rows still arrive without a wait past the kill's own bound: the server did not stop the query.
                    _connection.Break();
                    break;
                }

                if (_failure is not null || _closing)
                {
                    await SettleAsync(timeout.Token).ConfigureAwait(false);
                }
                else if (_state is State.BeforeRow or State.OnRow)
                {
                    await ReadAsync(timeout.Token).ConfigureAwait(false);
                }
                else
                {
                    await NextResultAsync(timeout.Token).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when ((e is DatabaseException or OperationCanceledException) && !ReferenceEquals(e, _commitFailure))
        {
            // A server error ended the command and left the connection idle; any other failure has broken it.
            if (_wrap is not null && e is DatabaseServerException dropped)
            {
                DriverLog.DrainSettled(
                    _connection.Options,
                    $"a statement it had not read failed ({dropped.Message}), so the batch's transaction was rolled back"
                        + (_wrap.MayHaveCommitted ? ", though a statement that committed implicitly may stand" : "")
                );
            }
        }
        finally
        {
            if ((_state != State.Finished || _failure is not null || _closing) && !_connection.IsBroken)
            {
                _connection.Break();
            }

            if (_wrap is not null && ReferenceEquals(_connection.Wrap, _wrap))
            {
                _connection.Wrap = null;
            }

            if (kill)
            {
                _connection.EndCommandWaits();
            }

            _disposed = true;
            _row = default;
            _connection.ReaderClosed(this);
        }
    }

    private async ValueTask<bool> ReadSlowAsync(ValueTask<ReadOnlyMemory<byte>> next, CancellationToken cancellationToken)
    {
        bool row = OnPacket(await next.ConfigureAwait(false));
        if (_failure is not null || _closing)
        {
            await SettleAsync(cancellationToken).ConfigureAwait(false);
        }

        return row;
    }

    private async ValueTask<bool> SettleThenAsync(bool row, CancellationToken cancellationToken)
    {
        await SettleAsync(cancellationToken).ConfigureAwait(false);
        return row;
    }

    // Finishes what the last packet left: a batch statement's error (the later answers drained, the wrap rolled back,
    // the error thrown) or the wrap's closing write.
    private ValueTask SettleAsync(CancellationToken cancellationToken)
    {
        if (_failure is { } failure)
        {
            _failure = null;
            return FailAsync(failure, cancellationToken);
        }

        _closing = false;
        return CloseWrapAsync(cancellationToken);
    }

    // A wrapped batch whose answers are all read: the closing write commits. Its failure, a failed COMMIT or a closing
    // write lost with the COMMIT in flight, is kept for DisposeAsync to rethrow rather than swallow.
    private async ValueTask CloseWrapAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _wrap!.CommitAsync(_connection, _disposing, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseException or OperationCanceledException)
        {
            _commitFailure = e;
            throw;
        }
    }

    private async ValueTask<bool> StartBatchAsync(CancellationToken cancellationToken)
    {
        if (_wrap is not null)
        {
            await _wrap.ReadPrefixAsync(_connection, cancellationToken).ConfigureAwait(false);
        }

        Begin(0);
        return await ReadResultAsync(cancellationToken).ConfigureAwait(false);
    }

    // Moves to the batch's statement i, whose answer starts at its own sequence id.
    private void Begin(int index)
    {
        Statement statement = _batch![index];
        _index = index;
        _binary = statement.Binary;
        _statement = statement.Entry;
        _resultRead = false;
        _connection.ExpectAnswer(statement.AnswerSequence);
    }

    // A batch statement's ERR, which ended that statement's answer. MySQL ran the later statements, so their answers
    // are read and dropped before the error surfaces, and the wrap rolls back; the connection comes back idle. An error
    // after which the server closes the connection (1153, 1053, 4031) leaves nothing to read: the connection breaks,
    // and with statements still pipelined behind a 1153 the command fails as a connection failure.
    private async ValueTask FailAsync(ErrPacket error, CancellationToken cancellationToken)
    {
        _state = State.Finished;
        _row = default;
        int index = _index;
        bool committed = _wrap?.MayHaveCommitted == true;
        if (error.ErrorNumber == ErrorCodes.PacketTooLarge)
        {
            _connection.Break();
            Exception server = _connection.ServerError(error, index, committed);
            throw index < _batch!.Length - 1
                ? new DatabaseConnectionException(
                    "The server closed the connection after a statement of the batch exceeded max_allowed_packet; the statements behind it did not run.",
                    isTransient: false,
                    outcomeUnknown: committed,
                    server
                )
                : server;
        }

        if (ServerErrors.EndsSession(error.ErrorNumber))
        {
            throw _connection.ServerError(error, index, committed);
        }

        for (int i = index + 1; i < _batch!.Length; i++)
        {
            ErrPacket? later = (
                await _connection.ReadAnswerAsync(null, _batch[i].AnswerSequence, i, cancellationToken).ConfigureAwait(false)
            ).Error;
            if (
                later is not null
                && (later.ErrorNumber == ErrorCodes.PacketTooLarge || ServerErrors.EndsSession(later.ErrorNumber))
            )
            {
                // The server is gone, so nothing can settle any more whether the first failure had committed.
                _connection.Break();
                committed = _wrap is { } wrap && (wrap.MayHaveCommitted || wrap.Unsettled);
                throw _connection.ServerError(error, index, committed);
            }
        }

        if (_wrap is not null)
        {
            await _wrap.CloseAsync(_connection, commit: false, cancellationToken).ConfigureAwait(false);
            committed = _wrap.MayHaveCommitted;
        }
        else if (error.ErrorNumber == ErrorCodes.QueryInterrupted)
        {
            _connection.Transaction?.State.Interrupt(index);
        }

        if (
            error.ErrorNumber is ErrorCodes.UnknownStatementHandler or ErrorCodes.NeedReprepare
            && _batch[index].Entry is { } entry
        )
        {
            _connection.DropStatement(entry, error.ErrorNumber);
        }

        throw _connection.ServerError(error, index, committed);
    }

    // A row, the OK packet ending the result, or the ERR that ends the command (a batch settles it afterwards).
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
            ErrPacket error = ErrPacket.Parse(payload);
            _connection.ObserveFailure(error, StatementIndex);
            if (_batch is not null)
            {
                _failure = error;
                return false;
            }

            throw _connection.ServerError(error, statementIndex: null);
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
    // column definitions; false for an OK that follows a result of the same statement, a CALL's trailing OK, which only
    // supplies the statement's counts.
    private async ValueTask<bool> ReadResultAsync(CancellationToken cancellationToken)
    {
        PreparedStatements.Entry? statement = _statement;
        _statement = null;
        bool follows = _resultRead;
        _resultRead = true;
        ReadOnlyMemory<byte> header = await _connection
            .ReadPacketAsync(PacketKind.ResultSetHeader, cancellationToken)
            .ConfigureAwait(false);
        switch (PacketReader.ReadResultSetHeader(header.Span, _connection.Options.Limits, out int count))
        {
            case ResultSetHeader.Error:
                _state = State.Finished;
                ErrPacket error = ErrPacket.Parse(header.Span);
                _connection.ObserveFailure(error, StatementIndex);
                if (_batch is not null)
                {
                    await FailAsync(error, cancellationToken).ConfigureAwait(false);
                }

                throw _connection.ServerError(error, statementIndex: null);
            case ResultSetHeader.LocalInfile:
                _state = State.Finished;
                _connection.Break();
                throw new DatabaseProtocolException(
                    "The server asked for a LOCAL INFILE transfer, which this driver never performs, so the connection is closed."
                );
            case ResultSetHeader.Ok:
                _columns = [];
                EndResult(OkPacket.Parse(header.Span), rows: false);
                if (_closing)
                {
                    await SettleAsync(cancellationToken).ConfigureAwait(false);
                }

                return !follows;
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
        return true;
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
            _lastInsertId = ok.LastInsertId;
            _affectedTotal += _recordsAffected;
        }

        _connection.Observe(ok, StatementIndex);
        if ((ok.StatusFlags & ServerStatus.MoreResultsExist) != 0)
        {
            _state = State.ResultDone;
        }
        else if (_batch is not null && _index < _batch.Length - 1)
        {
            _state = State.ResultDone;
            _nextStatement = true;
        }
        else
        {
            _state = State.Finished;
            _closing = _wrap is not null;
        }
    }

    // One statement of a batch: its cached entry (null for a refused one sent through COM_QUERY) and the sequence id its
    // answer starts with.
    internal readonly record struct Statement(PreparedStatements.Entry? Entry, byte AnswerSequence)
    {
        // A statement the server refused to prepare runs through COM_QUERY, whose rows are text.
        public bool Binary => Entry is not null;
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

    // The value of a column of the one server type the getter reads.
    private ReadOnlySpan<byte> Typed(int ordinal, string getter, byte type)
    {
        ReadOnlySpan<byte> data = Value(ordinal, getter);
        return _columns[ordinal].Type == type ? data : throw Mismatch(ordinal, getter);
    }

    // A binary DATE, DATETIME or TIMESTAMP, whose length the protocol fixes.
    private ReadOnlySpan<byte> Temporal(int ordinal, ReadOnlySpan<byte> data) =>
        BinaryCodecs.IsDateTimeLength(data.Length)
            ? data
            : throw new DatabaseProtocolException(
                $"Column {ColumnName(ordinal)} ({ColumnTypes.Describe(_columns[ordinal].Type)}) holds a binary value of {data.Length} bytes; it has 0, 4, 7 or 11."
            );

    private TimeSpan Time(int ordinal, string getter)
    {
        ReadOnlySpan<byte> data = Typed(ordinal, getter, ColumnTypes.Time);
        if (_binary && !BinaryCodecs.IsTimeLength(data.Length))
        {
            throw new DatabaseProtocolException(
                $"Column {ColumnName(ordinal)} (TIME) holds a binary value of {data.Length} bytes; TIME has 0, 8 or 12."
            );
        }

        bool read = _binary ? BinaryCodecs.TryReadTime(data, out TimeSpan value) : TextCodecs.TryReadTime(data, out value);
        return read ? value : throw OutOfRange(ordinal, getter);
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

    private string ColumnName(int ordinal)
    {
        var name = new StringBuilder();
        LogText.Append(name, _columns[ordinal].Name, MaxColumnNameChars);
        return name.ToString();
    }
}
