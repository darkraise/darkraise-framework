using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Data.Drivers.SqlServer.Types;

namespace Darkraise.Data.Drivers.SqlServer;

// Reads the response to one request through the connection's token reader, which decodes each row in place, so
// ReadAsync completes synchronously while whole rows are buffered. Results follow one rule (spec §3.4): each
// COLMETADATA starts a result; a call that sends none is one result with no columns; a result's RecordsAffected sums
// the counts of the DONE and DONEINPROC tokens in its span whose command is not SELECT, counts before the first
// COLMETADATA belonging to the first result, and is -1 when none arrived. A server error is thrown once the response
// has been read to its end, so the connection is idle again. A getter's failure names the column and its server
// type, never the value.
[Experimental("DRDATA001")]
internal sealed class SqlServerRowReader : RowReader
{
    private const int MaxColumnNameChars = 128;

    // The DONE current command of a SELECT (MS-TDS 2.2.7.6), whose count is not an affected count.
    private const ushort SelectCommand = 0xC1;

    private readonly SqlServerConnection _connection;
    private readonly TokenReader _tokens;
    private IReadOnlyList<ColumnMetadata> _columns = [];

    // The columns of the result a COLMETADATA started after the current one ended.
    private IReadOnlyList<ColumnMetadata> _next = [];
    private bool _hasColumns;
    private State _state;
    private long _recordsAffected = -1;
    private ErrorToken? _error;
    private bool _disposed;

    internal SqlServerRowReader(SqlServerConnection connection, TokenReader tokens)
    {
        _connection = connection;
        _tokens = tokens;
    }

    private enum State
    {
        BeforeRow,
        OnRow,

        // The current result has ended and the next one's COLMETADATA has been read.
        ResultDone,
        Finished,
    }

    private enum Step
    {
        Continue,
        Row,
        NextResult,
        End,
    }

    public override int FieldCount => _columns.Count;

    public override long RecordsAffected => _recordsAffected;

    // SQL Server reports no generated key with a count (spec §3.1).
    public override long LastInsertId => 0;

    // Reads up to the first result's COLMETADATA, or to the end of a response that has none.
    internal async ValueTask StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                byte token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
                switch (OnToken(token))
                {
                    case Step.Row:
                        throw new DatabaseProtocolException("The server sent a row before the column metadata of its result.");
                    case Step.NextResult:
                        _columns = _tokens.Columns;
                        _state = State.BeforeRow;
                        return;
                    case Step.End:
                        Finish();
                        return;
                }
            }
        }
        catch (Exception e) when (Breaks(e))
        {
            Broke();
            throw;
        }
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
                if (!next.IsCompletedSuccessfully)
                {
                    return ReadSlowAsync(next, cancellationToken);
                }

                if (TryEndRead(next.Result, out bool row))
                {
                    return new ValueTask<bool>(row);
                }
            }
        }
        catch (Exception e) when (Breaks(e))
        {
            Broke();
            throw;
        }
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

        BeginNextResult();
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
        if (!Codecs.IsUtf16Text(_columns[ordinal]))
        {
            throw Mismatch(ordinal, nameof(GetString));
        }

        return Codecs.TryReadUtf16(data, out string? value)
            ? value
            : throw new DatabaseProtocolException(
                $"Column {ColumnName(ordinal)} ({Codecs.Describe(_columns[ordinal])}) holds {data.Length} bytes, which is not UTF-16 text."
            );
    }

    public override bool GetBoolean(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetBoolean));

    public override float GetSingle(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetSingle));

    public override double GetDouble(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetDouble));

    public override decimal GetDecimal(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetDecimal));

    public override byte[] GetBytes(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetBytes));

    public override Guid GetGuid(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetGuid));

    public override DateOnly GetDateOnly(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetDateOnly));

    public override TimeOnly GetTimeOnly(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetTimeOnly));

    public override DateTime GetDateTime(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetDateTime));

    public override DateTimeOffset GetDateTimeOffset(int ordinal) =>
        throw Mismatch(CheckOrdinal(ordinal), nameof(GetDateTimeOffset));

    public override TimeSpan GetTimeSpan(int ordinal) => throw Mismatch(CheckOrdinal(ordinal), nameof(GetTimeSpan));

    // Reads what remains of the response, so the connection is idle for its next request. An error read here belongs
    // to a result the caller abandoned and is not rethrown; a read that fails otherwise has broken the connection.
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            while (_state != State.Finished)
            {
                if (_state == State.ResultDone)
                {
                    BeginNextResult();
                }

                await ReadAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (DatabaseServerException) { }
        catch (Exception e) when (Breaks(e)) { }

        _disposed = true;
    }

    private async ValueTask<bool> ReadSlowAsync(ValueTask<byte> pending, CancellationToken cancellationToken)
    {
        try
        {
            byte token = await pending.ConfigureAwait(false);
            while (true)
            {
                if (TryEndRead(token, out bool row))
                {
                    return row;
                }

                token = await _tokens.NextTokenAsync(long.MaxValue, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (Breaks(e))
        {
            Broke();
            throw;
        }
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
            case Step.End:
                Finish();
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
                if (token != TokenType.DoneProc && (done.Status & DoneStatus.Count) != 0 && done.CurrentCommand != SelectCommand)
                {
                    _recordsAffected = Math.Max(_recordsAffected, 0) + done.RowCount;
                }

                return token != TokenType.DoneInProc && (done.Status & DoneStatus.More) == 0 ? Step.End : Step.Continue;
            case TokenType.EnvChange:
                _connection.ApplyEnvChange(_tokens.EnvChange);
                return Step.Continue;
            case TokenType.Error:
                _error ??= _tokens.Message;
                return Step.Continue;
            case TokenType.Info:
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

    private void BeginNextResult()
    {
        _columns = _next;
        _next = [];
        _recordsAffected = -1;
        _state = State.BeforeRow;
    }

    // The response has been read to its end: the connection is idle, and a server error it carried is thrown.
    private void Finish()
    {
        _state = State.Finished;
        _connection.ReaderEnded(this);
        if (_error is { } error)
        {
            _error = null;
            throw ServerErrors.ToException(error, _connection.Options, statementIndex: null);
        }
    }

    // A server error leaves the connection idle; any other failure while reading leaves the protocol out of step.
    private static bool Breaks(Exception e) => e is not DatabaseServerException;

    private void Broke()
    {
        _state = State.Finished;
        _connection.Break();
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
