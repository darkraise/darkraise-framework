using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// The server reported an error. Unless the source opts in to error detail, the fields that can echo data
/// (<see cref="Detail"/>, <see cref="Hint"/> and data-quoting messages) are left empty. MySQL reports an error number,
/// a SQLSTATE and a message only: its <see cref="Severity"/> is always <c>ERROR</c>, and <see cref="Detail"/>,
/// <see cref="Hint"/>, <see cref="Position"/> and the schema, table, column and constraint names are null. SQL Server
/// reports an error number, a class and a message: its <see cref="SqlState"/> comes from a short table of error numbers
/// (TDS carries no SQLSTATE), its <see cref="Severity"/> is <c>FATAL</c> for class 20 and above and <c>ERROR</c>
/// otherwise, and the same fields are null.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DatabaseServerException : DatabaseException
{
    internal DatabaseServerException(
        string message,
        string sqlState,
        string severity,
        string? messageText,
        bool isTransient = false,
        bool outcomeUnknown = false,
        string? detail = null,
        string? hint = null,
        int? position = null,
        string? schemaName = null,
        string? tableName = null,
        string? columnName = null,
        string? constraintName = null,
        int? statementIndex = null,
        int? errorNumber = null,
        Exception? innerException = null
    )
        : base(message, isTransient, outcomeUnknown, innerException)
    {
        SqlState = sqlState;
        Severity = severity;
        MessageText = messageText;
        Detail = detail;
        Hint = hint;
        Position = position;
        SchemaName = schemaName;
        TableName = tableName;
        ColumnName = columnName;
        ConstraintName = constraintName;
        StatementIndex = statementIndex;
        ErrorNumber = errorNumber;
    }

    /// <summary>
    /// The server's error number: MySQL's error code, such as 1062 for a duplicate key, or SQL Server's error number,
    /// such as 2627 for a unique constraint violation. Null for PostgreSQL, whose errors are identified by
    /// <see cref="SqlState"/> alone.
    /// </summary>
    public int? ErrorNumber { get; }

    /// <summary>
    /// The five-character SQLSTATE code. SQL Server sends none, so its driver maps the error number: 2627, 2601, 547 and
    /// 515 give <c>23000</c>; 1205 and 3960 <c>40001</c>; 2628 and 8152 <c>22001</c>; 8115 <c>22003</c>; 245
    /// <c>22018</c>; 8134 <c>22012</c>; 512 <c>21000</c>; 208 <c>42S02</c>; 207 <c>42S22</c>; any other
    /// number <c>HY000</c>.
    /// </summary>
    public string SqlState { get; }

    /// <summary>
    /// The severity the server reported, such as <c>ERROR</c> or <c>FATAL</c>; for SQL Server, <c>FATAL</c> for class 20
    /// and above (the server closes the connection) and <c>ERROR</c> otherwise.
    /// </summary>
    public string Severity { get; }

    /// <summary>
    /// The server's primary message. Unless the source opts in to error detail, each driver withholds the messages that
    /// can quote a value: PostgreSQL's is null for SQLSTATE class 22 (data exceptions); MySQL's is null for every error
    /// except those whose message names only identifiers (such as an unknown table or column), because many MySQL
    /// errors outside class 22 quote values (a duplicate entry, an incorrect or truncated value). SQL Server's is null
    /// for every error except an allowlist whose message arguments are identifiers only (such as 207 invalid column, 208
    /// invalid object, 547 and 515), because many of its messages quote values (a duplicate key, a truncated or
    /// unconvertible value) and a syntax error quotes SQL text.
    /// </summary>
    public string? MessageText { get; }

    /// <summary>The server's detail message, when error detail is included.</summary>
    public string? Detail { get; }

    /// <summary>The server's hint, when error detail is included.</summary>
    public string? Hint { get; }

    /// <summary>The one-based character position in the statement that the error points at.</summary>
    public int? Position { get; }

    /// <summary>The schema of the object the error concerns.</summary>
    public string? SchemaName { get; }

    /// <summary>The table the error concerns.</summary>
    public string? TableName { get; }

    /// <summary>The column the error concerns.</summary>
    public string? ColumnName { get; }

    /// <summary>The constraint the error concerns.</summary>
    public string? ConstraintName { get; }

    /// <summary>
    /// The zero-based index of the failing statement among the statements the caller added to the batch (a driver's
    /// own statements are never counted); null outside a batch.
    /// </summary>
    public int? StatementIndex { get; }
}
