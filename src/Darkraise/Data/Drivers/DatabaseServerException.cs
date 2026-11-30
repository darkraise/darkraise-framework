using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// The server reported an error. Unless the source opts in to error detail, the fields that can echo data
/// (<see cref="Detail"/>, <see cref="Hint"/> and data-quoting messages) are left empty.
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
    }

    /// <summary>The five-character SQLSTATE code.</summary>
    public string SqlState { get; }

    /// <summary>The severity the server reported, such as <c>ERROR</c> or <c>FATAL</c>.</summary>
    public string Severity { get; }

    /// <summary>
    /// The server's primary message. Unless the source opts in to error detail it is null for SQLSTATE class 22 (data
    /// exceptions), whose message quotes the value that failed.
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

    /// <summary>The zero-based index of the failing statement in a batch; null outside a batch.</summary>
    public int? StatementIndex { get; }
}
