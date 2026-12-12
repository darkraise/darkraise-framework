using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// Steps through the rows of one or more results. The reader is reused for every row and allocates nothing but the
/// values it returns. A getter throws <see cref="InvalidCastException"/> when the column's value is NULL (check
/// <see cref="IsNull(int)"/> first), cannot be read as the requested type or does not fit it, and
/// <see cref="InvalidOperationException"/> when no row is current.
/// </summary>
[Experimental("DRDATA001")]
public abstract class RowReader : IAsyncDisposable
{
    private protected RowReader() { }

    /// <summary>Moves to the next row of the current result.</summary>
    /// <param name="cancellationToken">Cancels the read and the statement on the server.</param>
    /// <returns>True when a row is current; false at the end of the result.</returns>
    /// <exception cref="DatabaseException">The server, the connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<bool> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Skips what remains of the current result and moves to the next statement's result.</summary>
    /// <param name="cancellationToken">Cancels the read and the statement on the server.</param>
    /// <returns>True when another result is current; false when none remains.</returns>
    /// <exception cref="DatabaseException">The server, the connection or the protocol failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public abstract ValueTask<bool> NextResultAsync(CancellationToken cancellationToken = default);

    /// <summary>The number of columns in the current result.</summary>
    public abstract int FieldCount { get; }

    /// <summary>The name of a column of the current result.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The column name the server reported.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is not a column.</exception>
    public abstract string GetFieldName(int ordinal);

    /// <summary>
    /// The ordinal of the first column of the current result with the given name: an exact match first, then, when none
    /// matches exactly, the first match ignoring case, as ADO.NET's readers do.
    /// </summary>
    /// <param name="name">The column name.</param>
    /// <returns>The zero-based column ordinal.</returns>
    /// <exception cref="IndexOutOfRangeException">No column has that name.</exception>
    public abstract int GetOrdinal(string name);

    /// <summary>
    /// The rows the current statement affected, once its result has been read to the end; -1 before, and -1 for a result
    /// the server sent without a count.
    /// </summary>
    public abstract long RecordsAffected { get; }

    /// <summary>
    /// The value the current statement generated for an auto-increment key, once its result has been read to the end;
    /// 0 before, and 0 when it generated none. For a multi-row insert it is the first generated value. MySQL reports it
    /// in its answer to the statement; PostgreSQL always returns 0 (read generated keys with <c>RETURNING</c>), and so
    /// does SQL Server (read them with <c>OUTPUT</c>).
    /// </summary>
    /// <exception cref="InvalidCastException">The generated value is above <see cref="long.MaxValue"/>.</exception>
    public abstract long LastInsertId { get; }

    /// <summary>Whether a column of the current row is NULL.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>True when the value is NULL.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is not a column.</exception>
    /// <exception cref="InvalidOperationException">No row is current.</exception>
    public abstract bool IsNull(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="bool"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract bool GetBoolean(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="short"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract short GetInt16(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="int"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract int GetInt32(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="long"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract long GetInt64(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="float"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract float GetSingle(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="double"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract double GetDouble(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="decimal"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract decimal GetDecimal(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="string"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract string GetString(int ordinal);

    /// <summary>Reads a column of the current row as a new <see cref="byte"/> array.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract byte[] GetBytes(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="Guid"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract Guid GetGuid(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="DateOnly"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract DateOnly GetDateOnly(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="TimeOnly"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract TimeOnly GetTimeOnly(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="DateTime"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract DateTime GetDateTime(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="DateTimeOffset"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract DateTimeOffset GetDateTimeOffset(int ordinal);

    /// <summary>Reads a column of the current row as <see cref="TimeSpan"/>.</summary>
    /// <param name="ordinal">The zero-based column ordinal.</param>
    /// <returns>The value.</returns>
    public abstract TimeSpan GetTimeSpan(int ordinal);

    /// <summary>
    /// Reads and discards what remains of every result, leaving the connection ready for the next command. A server error
    /// in a result the caller abandoned is not thrown; one read after every result was read to its end is.
    /// </summary>
    /// <returns>A task that completes once the connection is idle.</returns>
    /// <remarks>
    /// Dispose a reader before its connection: a provider may only log the statements'-end error of a reader still open
    /// when its connection is disposed or returned to the pool. Inside <c>await using</c>, an error this method throws
    /// replaces an exception the block threw; calling <see cref="NextResultAsync"/> until it returns false raises the
    /// error inside the block instead.
    /// </remarks>
    /// <exception cref="DatabaseServerException">Every result had been read, and the server then failed the statements' end, as a deferred constraint or a serialization failure at commit does; their writes were rolled back.</exception>
    public abstract ValueTask DisposeAsync();
}
