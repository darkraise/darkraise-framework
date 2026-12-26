using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Data.Drivers.Postgres.Types;

namespace Darkraise.Data.Drivers.Postgres;

// Reads the results of a command or a batch from the connection's read buffer, one statement's result at a time.
// ReadAsync completes synchronously while whole rows are buffered, and the getters decode straight from the buffer, so
// a row costs no allocation beyond the values returned. A getter's failure names the column, its server type and the
// getter, never the value.
[Experimental("DRDATA001")]
internal sealed class PostgresRowReader : RowReader
{
    private const int MaxColumnNameChars = 128;

    private readonly PostgresConnection _connection;
    private readonly MessageReader _messages;
    private readonly int _statements;
    private readonly bool _batch;
    private readonly bool _begin;
    private readonly bool _reset;

    // Set while the BEGIN's answer is being read: an error then is the BEGIN's, which belongs to no statement.
    private bool _beginPending;
    private ColumnDescription[] _columns = [];
    private State _state;
    private long _recordsAffected = -1;
    private int _completed;
    private bool _started;
    private bool _disposed;

    // Set while DisposeAsync drains: its reads skip the caller's token check and wait under the drain's token.
    private bool _draining;

    // The drain's source, created at its first read that may wait: cancelled past MaxDrainBytes or Cancellation Timeout,
    // which sends the cancel. A drain that reads only buffered messages creates none.
    private CancellationTokenSource? _drain;
    private long _drained;

    // reset: the pipeline opens with the pool's state reset, whose answer comes first; begin: a transaction's BEGIN follows
    // the pipeline's Closes, and its answer follows theirs.
    internal PostgresRowReader(
        PostgresConnection connection,
        MessageReader messages,
        int statements,
        bool batch,
        bool begin,
        bool reset
    )
    {
        _connection = connection;
        _messages = messages;
        _statements = statements;
        _batch = batch;
        _begin = begin;
        _reset = reset;
    }

    private enum State
    {
        BeforeRow,
        OnRow,
        ResultDone,
        Finished,
    }

    public override int FieldCount => _columns.Length;

    public override long RecordsAffected => _recordsAffected;

    public override long LastInsertId => 0;

    // The command failed on a statement the server no longer runs as prepared, before anything reached the caller and
    // outside an explicit transaction, so it may be sent again unprepared.
    internal bool StaleStatement { get; private set; }

    // Every statement's result was read to its end; what remains is the end of the statements (an error, ReadyForQuery).
    internal bool EveryResultRead => _state == State.ResultDone && _completed == _statements;

    // Reads the state reset's answer, the CloseComplete messages that lead the pipeline, the BEGIN's ParseComplete,
    // BindComplete and CommandComplete, then the first statement's description. A failed BEGIN made the server skip the
    // statements up to the Sync, so its error is what the caller sees, read to ReadyForQuery like a statement's.
    internal async ValueTask StartAsync(CancellationToken cancellationToken)
    {
        if (_reset)
        {
            await ReadResetAsync(cancellationToken).ConfigureAwait(false);
        }

        _beginPending = _begin;
        BackendMessage first = await FirstAfterClosesAsync(cancellationToken).ConfigureAwait(false);
        if (_begin)
        {
            Expect(first, (byte)'1');
            Expect(await NextAsync(cancellationToken).ConfigureAwait(false), (byte)'2');
            Expect(await NextAsync(cancellationToken).ConfigureAwait(false), (byte)'C');
            _beginPending = false;
            first = await NextAsync(cancellationToken).ConfigureAwait(false);
        }

        await DescribeAsync(first, cancellationToken).ConfigureAwait(false);
        _started = true;
    }

    // The reset's statements answer with their tags (and pg_advisory_unlock_all's row), then ReadyForQuery. The command
    // went out in the same write and has run by now, so an error here, a cancel landing on the reset included, leaves
    // its outcome unknown and the session's state too: the connection breaks (spec §3.4).
    private async ValueTask ReadResetAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            BackendMessage message = await _connection.ReadMessageAsync(cancellationToken).ConfigureAwait(false);
            switch (message.Type)
            {
                case (byte)'Z':
                    return;
                case (byte)'C' or (byte)'T' or (byte)'D':
                    break;
                case (byte)'E':
                    DatabaseServerException error = ServerErrors.ToException(
                        ReadErrorFields(message),
                        _connection.Options,
                        statementIndex: null
                    );
                    _state = State.Finished;
                    _connection.Break();
                    throw new DatabaseConnectionException(
                        "The state reset sent ahead of the command failed, so the connection is closed; the command went out with it and may have run.",
                        isTransient: false,
                        outcomeUnknown: true,
                        error
                    );
                default:
                    _state = State.Finished;
                    throw Unexpected(message);
            }
        }
    }

    private async ValueTask<BackendMessage> FirstAfterClosesAsync(CancellationToken cancellationToken)
    {
        BackendMessage first;
        do
        {
            first = await NextAsync(cancellationToken).ConfigureAwait(false);
        } while (first.Type == (byte)'3');

        return first;
    }

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfCancelled(cancellationToken);
        if (_state is not (State.BeforeRow or State.OnRow))
        {
            return new ValueTask<bool>(false);
        }

        ValueTask<BackendMessage> next = NextAsync(cancellationToken);
        if (!next.IsCompletedSuccessfully)
        {
            return ReadSlowAsync(next, cancellationToken);
        }

        BackendMessage message = next.Result;
        return message.Type == (byte)'G' ? RefuseCopyAsync(cancellationToken) : new ValueTask<bool>(OnMessage(message));
    }

    public override async ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfCancelled(cancellationToken);
        while (_state is State.BeforeRow or State.OnRow)
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_state != State.ResultDone)
        {
            return false;
        }

        BackendMessage next = await NextAsync(cancellationToken).ConfigureAwait(false);
        if (next.Type == (byte)'Z')
        {
            Finish(next);
            return false;
        }

        if (_completed >= _statements)
        {
            throw Unexpected(next);
        }

        await DescribeAsync(next, cancellationToken).ConfigureAwait(false);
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
        return _messages.IsNull(ordinal);
    }

    public override bool GetBoolean(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBoolean), out uint oid);
        return oid == TypeOids.Bool ? BooleanCodec.Read(data) : throw Mismatch(ordinal, nameof(GetBoolean));
    }

    public override short GetInt16(int ordinal)
    {
        ReadOnlySpan<byte> data = Integer(ordinal, nameof(GetInt16), out uint oid);
        return Int16Codec.TryRead(data, oid, out short value) ? value : throw OutOfRange(ordinal, nameof(GetInt16));
    }

    public override int GetInt32(int ordinal)
    {
        ReadOnlySpan<byte> data = Integer(ordinal, nameof(GetInt32), out uint oid);
        return Int32Codec.TryRead(data, oid, out int value) ? value : throw OutOfRange(ordinal, nameof(GetInt32));
    }

    public override long GetInt64(int ordinal)
    {
        ReadOnlySpan<byte> data = Integer(ordinal, nameof(GetInt64), out uint oid);
        return Int64Codec.Read(data, oid);
    }

    public override float GetSingle(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetSingle), out uint oid);
        return oid == TypeOids.Float4 ? FloatCodecs.ReadSingle(data) : throw Mismatch(ordinal, nameof(GetSingle));
    }

    public override double GetDouble(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDouble), out uint oid);
        return oid is TypeOids.Float4 or TypeOids.Float8
            ? FloatCodecs.ReadDouble(data, oid)
            : throw Mismatch(ordinal, nameof(GetDouble));
    }

    public override decimal GetDecimal(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDecimal), out uint oid);
        if (oid != TypeOids.Numeric)
        {
            throw Mismatch(ordinal, nameof(GetDecimal));
        }

        return NumericCodec.TryRead(data, out decimal value) ? value : throw OutOfRange(ordinal, nameof(GetDecimal));
    }

    public override string GetString(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetString), out uint oid);
        return TextCodec.Reads(oid) ? TextCodec.Read(data, oid) : throw Mismatch(ordinal, nameof(GetString));
    }

    public override byte[] GetBytes(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBytes), out uint oid);
        return oid == TypeOids.Bytea ? ByteaCodec.Read(data) : throw Mismatch(ordinal, nameof(GetBytes));
    }

    public override Guid GetGuid(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetGuid), out uint oid);
        return oid == TypeOids.Uuid ? UuidCodec.Read(data) : throw Mismatch(ordinal, nameof(GetGuid));
    }

    public override DateOnly GetDateOnly(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateOnly), out uint oid);
        if (oid != TypeOids.Date)
        {
            throw Mismatch(ordinal, nameof(GetDateOnly));
        }

        return DateTimeCodecs.TryReadDate(data, out DateOnly value) ? value : throw OutOfRange(ordinal, nameof(GetDateOnly));
    }

    public override TimeOnly GetTimeOnly(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetTimeOnly), out uint oid);
        if (oid != TypeOids.Time)
        {
            throw Mismatch(ordinal, nameof(GetTimeOnly));
        }

        return DateTimeCodecs.TryReadTime(data, out TimeOnly value) ? value : throw OutOfRange(ordinal, nameof(GetTimeOnly));
    }

    public override DateTime GetDateTime(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateTime), out uint oid);
        DateTimeKind kind = oid switch
        {
            TypeOids.Timestamptz => DateTimeKind.Utc,
            TypeOids.Timestamp => DateTimeKind.Unspecified,
            _ => throw Mismatch(ordinal, nameof(GetDateTime)),
        };
        return DateTimeCodecs.TryReadTimestamp(data, oid, out long ticks)
            ? new DateTime(ticks, kind)
            : throw OutOfRange(ordinal, nameof(GetDateTime));
    }

    public override DateTimeOffset GetDateTimeOffset(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateTimeOffset), out uint oid);
        if (oid != TypeOids.Timestamptz)
        {
            throw Mismatch(ordinal, nameof(GetDateTimeOffset));
        }

        return DateTimeCodecs.TryReadTimestamp(data, oid, out long ticks)
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : throw OutOfRange(ordinal, nameof(GetDateTimeOffset));
    }

    public override TimeSpan GetTimeSpan(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetTimeSpan), out uint oid);
        TimeSpan value;
        bool fits;
        if (oid == TypeOids.Interval)
        {
            fits = IntervalCodec.TryRead(data, out value);
        }
        else if (oid == TypeOids.Time)
        {
            fits = DateTimeCodecs.TryReadTime(data, out value);
        }
        else
        {
            throw Mismatch(ordinal, nameof(GetTimeSpan));
        }

        return fits ? value : throw OutOfRange(ordinal, nameof(GetTimeSpan));
    }

    // Brings the connection to idle (the idle rule, spec §3.4): what remains of the answer is drained up to
    // MaxDrainBytes and Cancellation Timeout; past either a cancel is sent, and the connection breaks unless the server
    // ends the command within Cancellation Timeout. An error read here is not rethrown when the caller abandoned a
    // result, and the connection is either ready after ReadyForQuery or marked broken. Once every statement's result was
    // read to its end, a server error can only be the end of the implicit transaction failing (a deferred constraint, a
    // serialization failure at commit): the writes were rolled back, so it is rethrown.
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        bool everyResultRead = EveryResultRead;
        try
        {
            if (_state != State.Finished && !_connection.IsBroken)
            {
                _draining = true;
                // Every remaining statement's answer is read through to ReadyForQuery, so the next command starts in step.
                while (
                    _state != State.Finished
                    && !_connection.IsBroken
                    && await NextResultAsync(CancellationToken.None).ConfigureAwait(false)
                ) { }
            }
        }
        catch (Exception e)
            when (e is DatabaseException or NotSupportedException or OperationCanceledException
                && !(everyResultRead && e is DatabaseServerException)
            )
        {
            // A broken connection is marked so by now; a server error, a refused COPY or an answered cancel left it ready.
        }
        finally
        {
            // A drain that ended before ReadyForQuery for any other reason leaves the protocol out of step.
            if (_state != State.Finished && !_connection.IsBroken)
            {
                _connection.Break();
            }

            _draining = false;
            _drain?.Dispose();
            _drain = null;
            _disposed = true;
            _connection.ReaderClosed(this);
        }
    }

    // Records affected is the tag's last number ("SELECT 2", "INSERT 0 5"); a tag without one affected no rows.
    internal static long RecordsFrom(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty || body[^1] != 0)
        {
            throw new DatabaseProtocolException("The server sent a malformed CommandComplete: its tag is not terminated.");
        }

        ReadOnlySpan<byte> tag = body[..^1];
        ReadOnlySpan<byte> last = tag[(tag.LastIndexOf((byte)' ') + 1)..];
        return Utf8Parser.TryParse(last, out long count, out int consumed) && consumed == last.Length && count >= 0 ? count : 0;
    }

    private async ValueTask<bool> ReadSlowAsync(ValueTask<BackendMessage> next, CancellationToken cancellationToken)
    {
        BackendMessage message = await next.ConfigureAwait(false);
        return message.Type == (byte)'G' ? await RefuseCopyAsync(cancellationToken).ConfigureAwait(false) : OnMessage(message);
    }

    // Reads the statement's ParseComplete, BindComplete and description in the order its plan sent them: an unnamed
    // statement is described as a portal, a statement being prepared as a statement (its description is cached), and a
    // prepared one is only bound, with the cached description. first is the statement's first message, already read.
    private async ValueTask DescribeAsync(BackendMessage first, CancellationToken cancellationToken)
    {
        StatementPlan plan = _connection.Plans[_completed];
        switch (plan.Kind)
        {
            case StatementPlanKind.Prepared:
                Expect(first, (byte)'2');
                _columns = plan.Statement!.Columns;
                break;
            case StatementPlanKind.Prepare:
                Expect(first, (byte)'1');
                PreparedStatements.Confirm(plan.Statement!);
                Expect(await NextAsync(cancellationToken).ConfigureAwait(false), (byte)'t');
                _columns = await ReadDescriptionAsync(cancellationToken).ConfigureAwait(false);
                plan.Statement!.Columns = _columns;
                Expect(await NextAsync(cancellationToken).ConfigureAwait(false), (byte)'2');
                break;
            default:
                Expect(first, (byte)'1');
                Expect(await NextAsync(cancellationToken).ConfigureAwait(false), (byte)'2');
                _columns = await ReadDescriptionAsync(cancellationToken).ConfigureAwait(false);
                break;
        }

        _state = State.BeforeRow;
        _recordsAffected = -1;
    }

    private async ValueTask<ColumnDescription[]> ReadDescriptionAsync(CancellationToken cancellationToken)
    {
        BackendMessage description = await NextAsync(cancellationToken).ConfigureAwait(false);
        if (description.Type == (byte)'T')
        {
            return description.ReadRowDescription(_connection.Options.Limits);
        }

        Expect(description, (byte)'n');
        return [];
    }

    // A COPY FROM STDIN waits for data no command sends. The server ignores the pipeline's Sync during the copy, so the
    // CopyFail goes with a Sync of its own, which one ReadyForQuery answers. A statement after the COPY in the same
    // pipeline reaches the server during the copy, and the server ends the session (it has read only that message's
    // type, so protocol synchronization is lost): the connection is closed at once instead.
    private async ValueTask<bool> RefuseCopyAsync(CancellationToken cancellationToken)
    {
        if (_completed + 1 < _statements)
        {
            _state = State.Finished;
            _connection.Break();
            throw new NotSupportedException(
                "COPY FROM STDIN does not run through a batch; the server ends the session when the batch's next statement arrives during the copy, so the connection is closed."
            );
        }

        await _connection.RefuseCopyAsync(_draining ? DrainToken() : cancellationToken).ConfigureAwait(false);
        BackendMessage message;
        do
        {
            message = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
            Drained(message);
        } while (message.Type != (byte)'Z');

        Finish(message);
        throw new NotSupportedException(
            "COPY FROM STDIN does not run through a command or batch; the driver ended it with CopyFail."
        );
    }

    private bool OnMessage(BackendMessage message)
    {
        switch (message.Type)
        {
            case (byte)'D':
                if (_messages.FieldCount != _columns.Length)
                {
                    _connection.Break();
                    throw new DatabaseProtocolException(
                        "The server sent a DataRow whose field count differs from its RowDescription."
                    );
                }

                _state = State.OnRow;
                return true;
            case (byte)'C':
                _recordsAffected = RecordsFrom(message.Body);
                _state = State.ResultDone;
                _completed++;
                return false;
            case (byte)'I':
                _recordsAffected = 0;
                _state = State.ResultDone;
                _completed++;
                return false;
            case (byte)'H' or (byte)'W':
                _connection.Break();
                throw new DatabaseProtocolException(
                    $"The server sent {message.Name}: COPY TO STDOUT and replication do not run through a command, so the connection is closed."
                );
            default:
                throw Unexpected(message);
        }
    }

    // The next message, a server error turned into its exception once the connection is ready again.
    private ValueTask<BackendMessage> NextAsync(CancellationToken cancellationToken)
    {
        ValueTask<BackendMessage> next = ReceiveAsync(cancellationToken);
        if (!next.IsCompletedSuccessfully)
        {
            return NextSlowAsync(next, cancellationToken);
        }

        BackendMessage message = next.Result;
        Drained(message);
        return message.Type == (byte)'E' ? FailAsync(message, cancellationToken) : new ValueTask<BackendMessage>(message);
    }

    private async ValueTask<BackendMessage> NextSlowAsync(ValueTask<BackendMessage> next, CancellationToken cancellationToken)
    {
        BackendMessage message = await next.ConfigureAwait(false);
        Drained(message);
        return message.Type == (byte)'E' ? await FailAsync(message, cancellationToken).ConfigureAwait(false) : message;
    }

    // The caller's token is observed at entry, since a buffered message is served without the wait that otherwise
    // observes it. When a statement is still running and its next message is not buffered, the cancel goes to the server
    // as a wait would send it (Arm on a cancelled token fires it), so the drain reads the server's answer to it instead
    // of waiting out Cancellation Timeout; with a message buffered the rest of the answer may be too, so none is sent.
    private void ThrowIfCancelled(CancellationToken cancellationToken)
    {
        if (_draining || !cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (_state != State.Finished && !EveryResultRead && !_connection.IsBroken && !_messages.HasBufferedMessage)
        {
            CommandCancellation cancellation = _connection.Cancellation;
            cancellation.Arm(cancellationToken);
            cancellation.Disarm();
        }

        throw new OperationCanceledException(cancellationToken);
    }

    // The connection's next message. A drain reads a message buffered whole with no token, and every later message
    // under its own token; once a bound has cancelled that token, every read arms it, waiting or not, so the cancel is
    // sent even to a server that streams faster than the drain reads.
    private ValueTask<BackendMessage> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (!_draining)
        {
            return _connection.ReadMessageAsync(cancellationToken);
        }

        if (BufferedReply())
        {
            return _connection.ReadMessageAsync(CancellationToken.None);
        }

        CancellationToken drain = DrainToken();
        return drain.IsCancellationRequested ? _connection.ReadArmedAsync(drain) : _connection.ReadMessageAsync(drain);
    }

    // Whether the next read is served from the buffer. The connection consumes ParameterStatus, NoticeResponse and
    // NotificationResponse itself and reads on, so a buffered one does not mean the read will not wait.
    private bool BufferedReply() =>
        _drain is null && _messages.HasBufferedMessage && _messages.BufferedType is not ((byte)'S' or (byte)'N' or (byte)'A');

    // Creates the drain's source at its first wait, bounded by Cancellation Timeout and already cancelled when the
    // buffered messages read before passed MaxDrainBytes. No source is reused: a CancelAfter callback already running
    // could cancel the next drain.
    private CancellationToken DrainToken()
    {
        if (_drain is null)
        {
            _drain = new CancellationTokenSource();
            TimeSpan bound = _connection.Options.CancellationTimeout;
            if (bound > TimeSpan.Zero)
            {
                _drain.CancelAfter(bound);
            }

            if (_drained > _connection.Options.Limits.MaxDrainBytes)
            {
                _drain.Cancel();
            }
        }

        return _drain.Token;
    }

    // Counts what a drain reads; past MaxDrainBytes its token is cancelled, so the drain's next read sends the cancel.
    // Nothing is armed between reads, so cancelling here sends nothing by itself.
    private void Drained(BackendMessage message)
    {
        if (_draining && (_drained += 5 + message.Body.Length) > _connection.Options.Limits.MaxDrainBytes)
        {
            _drain?.Cancel();
        }
    }

    private ErrorFields ReadErrorFields(BackendMessage error)
    {
        try
        {
            return _connection.ReadErrorFields(error);
        }
        catch (DatabaseProtocolException)
        {
            _state = State.Finished;
            throw;
        }
    }

    private async ValueTask<BackendMessage> FailAsync(BackendMessage error, CancellationToken cancellationToken)
    {
        ErrorFields fields = ReadErrorFields(error);
        DatabaseServerException exception = ServerErrors.ToException(
            fields,
            _connection.Options,
            _batch && !_beginPending ? _completed : null,
            _connection.CommitsUnseen
        );
        PreparedStatement? stale = _beginPending ? null : StaleEntry(fields);
        if (stale is not null)
        {
            _connection.Statements.Drop(stale);
        }

        bool fatal = ServerErrors.IsFatal(fields);
        if (fatal)
        {
            _state = State.Finished;
            _connection.Break();
            throw exception;
        }

        BackendMessage message;
        do
        {
            message = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
            Drained(message);
        } while (message.Type != (byte)'Z');

        Exception thrown = await _connection.Cancellation.AnsweredAsync(exception).ConfigureAwait(false);
        Finish(message);
        StaleStatement = stale is not null && !_started && message.TransactionStatus() == (byte)'I';
        throw thrown;
    }

    // The prepared entry of the failing statement when the server no longer runs it as prepared: 26000 (statement
    // unknown, as after DEALLOCATE) or 0A000 raised by RevalidateCachedQuery (its result type changed). The routine
    // field, not the message, which lc_messages translates, tells this 0A000 from the others.
    private PreparedStatement? StaleEntry(ErrorFields fields)
    {
        if (_completed >= _connection.Plans.Count)
        {
            return null;
        }

        StatementPlan plan = _connection.Plans[_completed];
        bool stale =
            fields.Code == "26000"
            || (fields.Code == "0A000" && string.Equals(fields.Routine, "RevalidateCachedQuery", StringComparison.Ordinal));
        return stale && plan.Kind == StatementPlanKind.Prepared ? plan.Statement : null;
    }

    private void Finish(BackendMessage ready)
    {
        _state = State.Finished;
        _columns = [];
        byte status;
        try
        {
            status = ready.TransactionStatus();
        }
        catch (DatabaseProtocolException)
        {
            // The reader is finished, so disposing it would neither drain nor break the connection.
            _connection.Break();
            throw;
        }

        _connection.ReaderFinished(status);
    }

    private void Expect(BackendMessage message, byte type)
    {
        if (message.Type != type)
        {
            throw Unexpected(message);
        }
    }

    private DatabaseProtocolException Unexpected(BackendMessage message)
    {
        _connection.Break();
        return new DatabaseProtocolException($"The server sent {message.Name} where the driver did not expect it.");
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

    private ReadOnlySpan<byte> Value(int ordinal, string getter, out uint oid)
    {
        CheckOrdinal(ordinal);
        CheckRow();
        oid = _columns[ordinal].TypeOid;
        if (_messages.IsNull(ordinal))
        {
            throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({TypeOids.Describe(oid)}) is NULL; {getter} cannot read it. Check IsNull first."
            );
        }

        return _messages.GetField(ordinal);
    }

    private ReadOnlySpan<byte> Integer(int ordinal, string getter, out uint oid)
    {
        ReadOnlySpan<byte> data = Value(ordinal, getter, out oid);
        return Int64Codec.Reads(oid) ? data : throw Mismatch(ordinal, getter);
    }

    private InvalidCastException Mismatch(int ordinal, string getter) =>
        new(
            $"Column {ColumnName(ordinal)} has the server type {TypeOids.Describe(_columns[ordinal].TypeOid)}, which {getter} does not read."
        );

    private InvalidCastException OutOfRange(int ordinal, string getter) =>
        new(
            $"Column {ColumnName(ordinal)} ({TypeOids.Describe(_columns[ordinal].TypeOid)}) holds a value that the type {getter} returns cannot hold."
        );

    private string ColumnName(int ordinal)
    {
        var name = new StringBuilder();
        LogText.Append(name, _columns[ordinal].Name, MaxColumnNameChars);
        return name.ToString();
    }
}
