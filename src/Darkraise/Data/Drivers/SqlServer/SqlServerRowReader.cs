using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Data.Drivers.SqlServer.Types;

namespace Darkraise.Data.Drivers.SqlServer;

// Reads the response to one request through the connection's token reader, which decodes each row in place, so
// ReadAsync completes synchronously while whole rows are buffered. Results follow one rule (spec §3.4): each
// COLMETADATA starts a result; a call that sends none is one result with no columns; a result's RecordsAffected sums
// the counts of the DONE and DONEINPROC tokens in its span whose command is not SELECT, counts before the first
// COLMETADATA belonging to the first result, and is -1 when none arrived. A server error is thrown once the response
// has been read to its end, so the connection is idle again. Outside any transaction SQL Server commits each statement
// by itself, so an error read after a statement finished with a count carries OutcomeUnknown. A getter's failure names
// the column and its server type, never the value.
//
// A batch's response holds one call per statement, each ending in a DONEPROC, the last without More. A call is at least
// one result, so the end of a call ends the current result and the next result starts with the next call's tokens; its
// first COLMETADATA is read ahead when the result is entered. A server error names its call in StatementIndex. After a
// batch-aborting error the calls behind it send nothing, so the response may hold fewer calls than the batch.
// Under the wrap the response's end is not the reader's: the commit or rollback request is sent by the
// NextResultAsync that finds no further result, or by DisposeAsync, and its failure is thrown there.
[Experimental("DRDATA001")]
internal sealed class SqlServerRowReader : RowReader
{
    private const int MaxColumnNameChars = 128;

    // The DONE current command of a SELECT (MS-TDS 2.2.7.6), whose count is not an affected count.
    private const ushort SelectCommand = 0xC1;

    private readonly SqlServerConnection _connection;
    private readonly TokenReader _tokens;
    private readonly bool _batch;
    private readonly BatchWrap? _wrap;

    // Neither a transaction nor the wrap holds the response's statements: each one that finishes is committed.
    private readonly bool _autocommit;
    private IReadOnlyList<ColumnMetadata> _columns = [];

    // The columns of the result a COLMETADATA started after the current one ended.
    private IReadOnlyList<ColumnMetadata> _next = [];
    private bool _hasColumns;
    private State _state;
    private long _recordsAffected = -1;
    private ErrorToken? _error;
    private bool _disposed;

    // The text may hold statements that finish without a count, so what it committed is never known.
    private readonly bool _commitsUnseen;

    // A statement finished with a count (a DONE or DONEINPROC with Count and without Error), and did so before _error.
    private bool _counted;
    private bool _errorAfterCount;

    // The statements the response has finished (DONE and DONEINPROC tokens), the index a lost transaction names.
    private int _statements;

    // A batch's finished calls, the index its errors and lost transaction name; the next result is a new call's.
    private int _calls;
    private int _errorCall;
    private bool _nextIsCall;

    internal SqlServerRowReader(
        SqlServerConnection connection,
        TokenReader tokens,
        bool batch = false,
        BatchWrap? wrap = null,
        bool commitsUnseen = false
    )
    {
        _connection = connection;
        _tokens = tokens;
        _batch = batch;
        _wrap = wrap;
        _commitsUnseen = commitsUnseen;
        _autocommit = wrap is null && !connection.InTransaction;
    }

    private enum State
    {
        BeforeRow,
        OnRow,

        // The current result has ended and the next one's COLMETADATA has been read, or the next call is due.
        ResultDone,

        // The response has been read to its end and the wrap's commit or rollback request is due.
        Ended,
        Finished,
    }

    private enum Step
    {
        Continue,
        Row,
        NextResult,
        CallEnd,
        End,
    }

    public override int FieldCount => _columns.Count;

    public override long RecordsAffected => _recordsAffected;

    // SQL Server reports no generated key with a count (spec §3.1).
    public override long LastInsertId => 0;

    // Reads up to the first result's COLMETADATA, or to the end of a response that has none.
    internal ValueTask StartAsync(CancellationToken cancellationToken) => ReadCallHeadAsync(cancellationToken);

    // Reads a call's tokens up to its first COLMETADATA, the current result's columns, or to the end of a call that
    // sends none, whose result has no columns.
    private async ValueTask ReadCallHeadAsync(CancellationToken cancellationToken)
    {
        byte token;
        try
        {
            while (true)
            {
                token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
                if (_connection.AttentionFired)
                {
                    break;
                }

                switch (OnToken(token))
                {
                    case Step.Row:
                        throw new DatabaseProtocolException("The server sent a row before the column metadata of its result.");
                    case Step.NextResult:
                        _columns = _tokens.Columns;
                        _state = State.BeforeRow;
                        return;
                    case Step.CallEnd:
                        EndCall();
                        return;
                    case Step.End:
                        EndResponse();
                        return;
                }
            }
        }
        catch (Exception e) when (Breaks(e) && !_connection.AttentionFired)
        {
            Broke();
            throw;
        }
        catch (Exception e) when (Breaks(e))
        {
            throw Broken(e);
        }

        throw await InterruptedAsync(token).ConfigureAwait(false);
    }

    public override ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_state is not (State.BeforeRow or State.OnRow))
        {
            return new ValueTask<bool>(false);
        }

        try
        {
            while (true)
            {
                ValueTask<byte> next = _tokens.NextTokenAsync(long.MaxValue, cancellationToken);
                if (!next.IsCompletedSuccessfully || _connection.AttentionFired)
                {
                    return ReadSlowAsync(next, cancellationToken);
                }

                if (TryEndRead(next.Result, out bool row))
                {
                    return new ValueTask<bool>(row);
                }
            }
        }
        catch (Exception e) when (Breaks(e) && !_connection.AttentionFired)
        {
            Broke();
            throw;
        }
        catch (Exception e) when (Breaks(e))
        {
            throw Broken(e);
        }
    }

    public override async ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (_state is State.BeforeRow or State.OnRow)
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (_state == State.ResultDone)
        {
            await BeginNextResultAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (_state == State.Ended)
        {
            await EndWrapAsync(reportError: true, cancellationToken).ConfigureAwait(false);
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
        for (int i = 0; i < _columns.Count; i++)
        {
            if (string.Equals(_columns[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (int i = 0; i < _columns.Count; i++)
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
        return _tokens.IsNull(ordinal);
    }

    public override short GetInt16(int ordinal) => (short)Integer(ordinal, nameof(GetInt16), 2);

    public override int GetInt32(int ordinal) => (int)Integer(ordinal, nameof(GetInt32), 4);

    public override long GetInt64(int ordinal) => Integer(ordinal, nameof(GetInt64), 8);

    public override string GetString(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetString));
        ColumnMetadata column = _columns[ordinal];
        if (Codecs.IsUtf16Text(column))
        {
            return Codecs.TryReadUtf16(data, out string? value) ? value : throw Malformed(ordinal, data.Length, "UTF-16 text");
        }

        if (!Codecs.IsAnsiText(column))
        {
            throw Mismatch(ordinal, nameof(GetString));
        }

        Collation collation = column.Collation ?? default;
        Encoding encoding =
            Collations.Encoding(collation)
            ?? throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(column)}) has collation {Describe(collation)}, whose code page the driver does not decode."
            );
        try
        {
            return encoding.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(column)}) holds bytes that are not valid in the code page of its collation {Describe(collation)}."
            );
        }
    }

    public override bool GetBoolean(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBoolean));
        if (!Codecs.IsBit(_columns[ordinal]))
        {
            throw Mismatch(ordinal, nameof(GetBoolean));
        }

        return data.Length == 1 ? data[0] != 0 : throw Malformed(ordinal, data.Length, "a bit");
    }

    public override float GetSingle(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetSingle));
        if (Codecs.FloatWidth(_columns[ordinal]) != 4)
        {
            throw Mismatch(ordinal, nameof(GetSingle));
        }

        return Codecs.TryReadSingle(data, out float value) ? value : throw Malformed(ordinal, data.Length, "a real");
    }

    public override double GetDouble(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDouble));
        int width = Codecs.FloatWidth(_columns[ordinal]);
        if (width == 0)
        {
            throw Mismatch(ordinal, nameof(GetDouble));
        }

        return data.Length == width && Codecs.TryReadDouble(data, out double value)
            ? value
            : throw Malformed(ordinal, data.Length, "a float");
    }

    public override decimal GetDecimal(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDecimal));
        ColumnMetadata column = _columns[ordinal];
        if (Codecs.IsMoney(column))
        {
            return Codecs.TryReadMoney(data, out decimal money) ? money : throw Malformed(ordinal, data.Length, "a money value");
        }

        if (!Codecs.IsDecimal(column))
        {
            throw Mismatch(ordinal, nameof(GetDecimal));
        }

        return Codecs.TryReadDecimal(data, column.Scale, out decimal value, _connection.RoundsDecimals) switch
        {
            Codecs.DecimalRead.Ok => value,
            Codecs.DecimalRead.OutOfRange => throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(column)}) holds a value with more digits than System.Decimal holds; it is not rounded."
            ),
            _ => throw Malformed(ordinal, data.Length, "a decimal"),
        };
    }

    public override byte[] GetBytes(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetBytes));
        return Codecs.IsBinary(_columns[ordinal]) ? data.ToArray() : throw Mismatch(ordinal, nameof(GetBytes));
    }

    public override Guid GetGuid(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetGuid));
        if (_columns[ordinal].Type != ColumnMetadata.Guid)
        {
            throw Mismatch(ordinal, nameof(GetGuid));
        }

        return data.Length == 16 ? new Guid(data) : throw Malformed(ordinal, data.Length, "a uniqueidentifier");
    }

    public override DateOnly GetDateOnly(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateOnly));
        if (_columns[ordinal].Type != ColumnMetadata.DateN)
        {
            throw Mismatch(ordinal, nameof(GetDateOnly));
        }

        return Codecs.TryReadDate(data, out DateOnly value) ? value : throw Malformed(ordinal, data.Length, "a date");
    }

    public override TimeOnly GetTimeOnly(int ordinal) => new(Time(ordinal, nameof(GetTimeOnly)));

    public override TimeSpan GetTimeSpan(int ordinal) => new(Time(ordinal, nameof(GetTimeSpan)));

    // Unspecified: SQL Server stores a wall clock (spec §3.6); a datetime2 as the connection's DateTimeReadKind.
    public override DateTime GetDateTime(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateTime));
        ColumnMetadata column = _columns[ordinal];
        bool read;
        DateTime value;
        switch (column.Type)
        {
            case ColumnMetadata.DateTime2N:
                read = Codecs.TryReadDateTime2(data, column.Scale, out value);
                value = DateTime.SpecifyKind(value, _connection.DateTimeReadKind);
                break;
            case ColumnMetadata.DateN:
                read = Codecs.TryReadDate(data, out DateOnly date);
                value = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
                break;
            case ColumnMetadata.DateTime or ColumnMetadata.DateTim4 or ColumnMetadata.DateTimN:
                read = Codecs.TryReadLegacyDateTime(data, out value);
                break;
            default:
                throw Mismatch(ordinal, nameof(GetDateTime));
        }

        return read ? value : throw Malformed(ordinal, data.Length, "a date and time");
    }

    public override DateTimeOffset GetDateTimeOffset(int ordinal)
    {
        ReadOnlySpan<byte> data = Value(ordinal, nameof(GetDateTimeOffset));
        ColumnMetadata column = _columns[ordinal];
        if (column.Type != ColumnMetadata.DateTimeOffsetN)
        {
            throw Mismatch(ordinal, nameof(GetDateTimeOffset));
        }

        return Codecs.TryReadDateTimeOffset(data, column.Scale, out DateTimeOffset value)
            ? value
            : throw Malformed(ordinal, data.Length, "a datetimeoffset");
    }

    // Reads what remains of the response, so the connection is idle for its next request, within the idle rule's
    // bounds (architecture §3.9, spec §3.5): past MaxDrainBytes read or Cancellation Timeout, the drain's token fires
    // the attention at its next wait, and the server's acknowledgement is awaited for Cancellation Timeout more, past
    // which the connection closes. An error read here belongs to a result the caller abandoned and is not rethrown,
    // nor is the drain's own timeout or cancellation; a read that fails otherwise has broken the connection.
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        // A reader disposed before the response's end abandons the statements it did not read.
        bool abandoned = _state is not (State.Ended or State.Finished);
        using var bound = new CancellationTokenSource();
        TimeSpan timeout = _connection.Options.CancellationTimeout;
        if (abandoned && timeout > TimeSpan.Zero)
        {
            bound.CancelAfter(timeout);
        }

        long limit = _connection.Options.Limits.MaxDrainBytes;
        long start = _connection.ResponsePosition;
        try
        {
            while (_state is not (State.Ended or State.Finished))
            {
                if (_connection.ResponsePosition - start > limit)
                {
                    await bound.CancelAsync().ConfigureAwait(false);
                }

                if (_state == State.ResultDone)
                {
                    await BeginNextResultAsync(bound.Token).ConfigureAwait(false);
                }
                else
                {
                    await ReadAsync(bound.Token).ConfigureAwait(false);
                }
            }
        }
        catch (DatabaseServerException) { }
        catch (Exception e) when (Breaks(e)) { }

        _disposed = true;
        if (_state == State.Ended)
        {
            await EndWrapAsync(reportError: !abandoned, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> ReadSlowAsync(ValueTask<byte> pending, CancellationToken cancellationToken)
    {
        byte token;
        try
        {
            token = await pending.ConfigureAwait(false);
            while (!_connection.AttentionFired)
            {
                if (TryEndRead(token, out bool row))
                {
                    return row;
                }

                token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (Breaks(e) && !_connection.AttentionFired)
        {
            Broke();
            throw;
        }
        catch (Exception e) when (Breaks(e))
        {
            throw Broken(e);
        }

        throw await InterruptedAsync(token).ConfigureAwait(false);
    }

    // The attention is out (spec §3.4 Timeout and cancellation): the rest of the response is read and dropped up to the
    // DONE that carries Attention, from `token` on, and the timeout or cancellation is returned, with OutcomeUnknown when
    // a caller statement finished outside any transaction. The wrap rolls back and an explicit transaction is marked
    // interrupted; a server error the response carried is not the caller's, who asked for the cancellation.
    private async ValueTask<Exception> InterruptedAsync(byte token)
    {
        try
        {
            while (OnToken(token) != Step.End)
            {
                token = await _tokens.NextTokenAsync(long.MaxValue, CancellationToken.None).ConfigureAwait(false);
            }

            if (!_connection.Attention.Acknowledged)
            {
                await _connection.ReadAttentionAckAsync().ConfigureAwait(false);
            }
        }
        catch (Exception e) when (Breaks(e))
        {
            return Broken(e);
        }

        Exception outcome = _connection.Attention.Outcome(
            outcomeUnknown: _autocommit && (_counted || _commitsUnseen),
            finishedSeen: _counted
        );
        ErrorToken? error = _error;
        _error = null;
        _state = State.Finished;
        _connection.ReaderEnded(this);
        if (error is not null && ServerErrors.EndsSession(error))
        {
            _connection.Break();
        }

        _connection.Interrupt(_batch ? _calls : _statements);
        if (_wrap is not null)
        {
            await _wrap.EndAsync(null, null, reportError: false, CancellationToken.None).ConfigureAwait(false);
        }

        return outcome;
    }

    // Whether the token ends the read: a row (true), the end of the current result, or the end of the response.
    private bool TryEndRead(byte token, out bool row)
    {
        row = false;
        switch (OnToken(token))
        {
            case Step.Row:
                _state = State.OnRow;
                row = true;
                return true;
            case Step.NextResult:
                _next = _tokens.Columns;
                _state = State.ResultDone;
                return true;
            case Step.CallEnd:
                EndCall();
                return true;
            case Step.End:
                EndResponse();
                return true;
            default:
                return false;
        }
    }

    private Step OnToken(byte token)
    {
        switch (token)
        {
            case TokenType.Row:
            case TokenType.NbcRow:
                return _hasColumns
                    ? Step.Row
                    : throw new DatabaseProtocolException("The server sent a row before the column metadata of its result.");
            case TokenType.ColMetadata:
                _hasColumns = true;
                return Step.NextResult;
            case TokenType.Done:
            case TokenType.DoneProc:
            case TokenType.DoneInProc:
                DoneToken done = _tokens.Done;
                if ((done.Status & DoneStatus.Attention) != 0)
                {
                    _connection.AcknowledgeAttention();
                    return Step.End;
                }

                if (token != TokenType.DoneProc && (done.Status & DoneStatus.Count) != 0 && done.CurrentCommand != SelectCommand)
                {
                    _recordsAffected = Math.Max(_recordsAffected, 0) + done.RowCount;
                }

                if (token != TokenType.DoneProc)
                {
                    _statements++;
                    _counted |= (done.Status & (DoneStatus.Count | DoneStatus.Error)) == DoneStatus.Count;
                }

                if (token != TokenType.DoneInProc && (done.Status & DoneStatus.More) == 0)
                {
                    return Step.End;
                }

                if (_batch && token == TokenType.DoneProc)
                {
                    _calls++;
                    return Step.CallEnd;
                }

                return Step.Continue;
            case TokenType.EnvChange:
                _connection.ApplyEnvChange(_tokens.EnvChange, _batch ? _calls : _statements, _error);
                return Step.Continue;
            case TokenType.Error:
                if (_error is null)
                {
                    _error = _tokens.Message;
                    _errorCall = _calls;
                    _errorAfterCount = _counted;
                }

                return Step.Continue;
            case TokenType.Info:
                DriverLog.Info(_connection.Options, _tokens.Message);
                return Step.Continue;
            case TokenType.Order:
            case TokenType.ReturnStatus:
            case TokenType.ReturnValue:
                return Step.Continue;
            default:
                throw new DatabaseProtocolException(
                    $"The server sent a {TokenType.Name(token)} token in its answer to a command."
                );
        }
    }

    private async ValueTask BeginNextResultAsync(CancellationToken cancellationToken)
    {
        bool call = _nextIsCall;
        _columns = _next;
        _next = [];
        _nextIsCall = false;
        _recordsAffected = -1;
        _state = State.BeforeRow;
        if (call)
        {
            await ReadCallHeadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // A batch's call ended: the current result with it, and a row before the next call's COLMETADATA is malformed.
    private void EndCall()
    {
        _next = [];
        _nextIsCall = true;
        _hasColumns = false;
        _state = State.ResultDone;
    }

    private void EndResponse()
    {
        if (_wrap is null)
        {
            Finish();
        }
        else
        {
            _state = State.Ended;
        }
    }

    // The wrapped response has been read to its end: the connection is idle, and the wrap's end request runs.
    private async ValueTask EndWrapAsync(bool reportError, CancellationToken cancellationToken)
    {
        _state = State.Finished;
        _connection.ReaderEnded(this);
        ErrorToken? error = _error;
        _error = null;
        if (error is not null && ServerErrors.EndsSession(error))
        {
            _connection.Break();
        }

        Exception? failure = await _wrap!
            .EndAsync(error, _batch ? _errorCall : null, reportError, cancellationToken)
            .ConfigureAwait(false);
        if (failure is not null)
        {
            throw failure;
        }
    }

    // The response has been read to its end: the connection is idle, and a server error it carried is thrown.
    private void Finish()
    {
        _state = State.Finished;
        _connection.ReaderEnded(this);
        if (_error is { } error)
        {
            _error = null;
            if (ServerErrors.EndsSession(error))
            {
                _connection.Break();
            }

            throw ServerErrors.ToException(
                error,
                _connection.Options,
                _batch ? _errorCall : null,
                afterCountedStatement: _autocommit && (_errorAfterCount || _commitsUnseen)
            );
        }
    }

    // A server error leaves the connection idle; any other failure while reading leaves the protocol out of step.
    private static bool Breaks(Exception e) => e is not DatabaseServerException;

    private void Broke()
    {
        _state = State.Finished;
        _connection.Break();
    }

    // A read failed and broke the connection; after an attention, the failure is the timeout or cancellation's.
    private Exception Broken(Exception failure)
    {
        Exception? attention = _connection.Attention.Failed(failure, messageCompleted: true);
        Broke();
        return attention ?? failure;
    }

    private int CheckOrdinal(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, _columns.Count);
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
        if (_tokens.IsNull(ordinal))
        {
            throw new InvalidCastException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(_columns[ordinal])}) is NULL; {getter} cannot read it. Check IsNull first."
            );
        }

        return _tokens.Field(ordinal);
    }

    // An integer column no wider than the getter's type: integer getters widen and never narrow (spec §3.6).
    private long Integer(int ordinal, string getter, int width)
    {
        ReadOnlySpan<byte> data = Value(ordinal, getter);
        int columnWidth = Codecs.IntegerWidth(_columns[ordinal]);
        if (columnWidth == 0 || columnWidth > width)
        {
            throw Mismatch(ordinal, getter);
        }

        return data.Length == columnWidth && Codecs.TryReadInteger(data, out long value)
            ? value
            : throw new DatabaseProtocolException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(_columns[ordinal])}) holds {data.Length} bytes; it has {columnWidth}."
            );
    }

    private long Time(int ordinal, string getter)
    {
        ReadOnlySpan<byte> data = Value(ordinal, getter);
        ColumnMetadata column = _columns[ordinal];
        if (column.Type != ColumnMetadata.TimeN)
        {
            throw Mismatch(ordinal, getter);
        }

        return Codecs.TryReadTime(data, column.Scale, out long ticks) ? ticks : throw Malformed(ordinal, data.Length, "a time");
    }

    private DatabaseProtocolException Malformed(int ordinal, int length, string what) =>
        new($"Column {ColumnName(ordinal)} ({Codecs.Describe(_columns[ordinal])}) holds {length} bytes, which is not {what}.");

    private static string Describe(Collation collation) =>
        string.Create(CultureInfo.InvariantCulture, $"LCID {collation.Lcid}, sort id {collation.SortId}");

    private InvalidCastException Mismatch(int ordinal, string getter) =>
        new(
            $"Column {ColumnName(ordinal)} has the server type {Codecs.Describe(_columns[ordinal])}, which {getter} does not read."
        );

    private string ColumnName(int ordinal)
    {
        var name = new StringBuilder();
        LogText.Append(name, _columns[ordinal].Name, MaxColumnNameChars);
        return name.ToString();
    }
}
