using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// Turns an ErrorResponse into DatabaseServerException under the redaction rules of spec §3.2: by default the message
// holds the SQLSTATE, its condition name, the severity and the object names only, because the server's text can quote
// a parameter or row value; Detail and Hint are dropped, and MessageText too for class 22 (data exceptions), whose
// text quotes the offending value. Server text in the message is escaped and capped (LogText); the properties keep it
// raw.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    private const int MaxSeverityChars = 32;
    private const int MaxObjectNameChars = 128;
    private const int MaxServerTextChars = 4096;

    // An error on a command that was written: FATAL and PANIC end the session, so the work may have run. committedBefore
    // says that the command may have committed a part by itself.
    internal static DatabaseServerException ToException(
        ErrorFields fields,
        PostgresSourceOptions options,
        int? statementIndex,
        bool committedBefore = false
    )
    {
        bool fatal = IsFatal(fields);
        return Build(
            fields,
            options,
            statementIndex,
            isTransient: !fatal
                && !committedBefore
                && fields.Code is ErrorCodes.SerializationFailure or ErrorCodes.DeadlockDetected,
            outcomeUnknown: fatal || committedBefore
        );
    }

    // An error read before the first ReadyForQuery: no command was sent, and only a few causes clear by themselves.
    internal static DatabaseConnectionException ConnectFailure(ErrorFields fields, PostgresSourceOptions options)
    {
        bool transient = fields.Code is ErrorCodes.TooManyConnections or ErrorCodes.AdminShutdown or ErrorCodes.CannotConnectNow;
        string text = fields.Code.StartsWith("28", StringComparison.Ordinal)
            ? $"Authentication failed: the server reported {Condition(fields.Code)}."
            : $"The server refused the connection: {Condition(fields.Code)}.";
        return new DatabaseConnectionException(
            text,
            isTransient: transient,
            outcomeUnknown: false,
            Build(fields, options, statementIndex: null, isTransient: transient, outcomeUnknown: false)
        );
    }

    // An unrecognised V does not decide: the session ends only when S reads FATAL or PANIC.
    internal static bool IsFatal(ErrorFields fields) =>
        (
            fields.SeverityInvariant is "ERROR" or "FATAL" or "PANIC" or "WARNING" or "NOTICE" or "DEBUG" or "INFO" or "LOG"
                ? fields.SeverityInvariant
                : fields.Severity
        )
            is "FATAL"
                or "PANIC";

    // The unlocalised V field (PostgreSQL 9.6+); S is translated under lc_messages.
    internal static string Severity(ErrorFields fields) => fields.SeverityInvariant ?? fields.Severity;

    // A code newer than the table still names its class when the class is known.
    internal static string Condition(string sqlState) =>
        ErrorCodes.NameOf(sqlState) is string name ? $"{sqlState} ({name})"
        : sqlState.Length == 5 && ErrorCodes.NameOf(string.Concat(sqlState.AsSpan(0, 2), "000")) is string className
            ? $"{sqlState} ({className} class)"
        : $"{sqlState} (unknown condition)";

    private static DatabaseServerException Build(
        ErrorFields fields,
        PostgresSourceOptions options,
        int? statementIndex,
        bool isTransient,
        bool outcomeUnknown
    )
    {
        bool detail = options.IncludeErrorDetail;
        string? messageText = detail || !fields.Code.StartsWith("22", StringComparison.Ordinal) ? fields.Message : null;
        string severity = Severity(fields);
        var message = new StringBuilder();
        message.Append("The server reported ").Append(Condition(fields.Code)).Append(", severity ");
        LogText.Append(message, severity, MaxSeverityChars);
        string separator = " on ";
        foreach ((string label, string? name) in Objects(fields))
        {
            if (name is not null)
            {
                message.Append(separator).Append(label).Append(' ');
                LogText.Append(message, name, MaxObjectNameChars);
                separator = ", ";
            }
        }

        message.Append('.');
        if (statementIndex is int index)
        {
            message.Append(CultureInfo.InvariantCulture, $" Statement {index} of the batch failed.");
        }

        if (detail)
        {
            message.Append(' ');
            LogText.Append(message, fields.Message, MaxServerTextChars);
            if (fields.Detail is not null)
            {
                message.Append(" Detail: ");
                LogText.Append(message, fields.Detail, MaxServerTextChars);
            }
        }

        return new DatabaseServerException(
            message.ToString(),
            fields.Code,
            severity,
            messageText,
            isTransient: isTransient,
            outcomeUnknown: outcomeUnknown,
            detail: detail ? fields.Detail : null,
            hint: detail ? fields.Hint : null,
            position: fields.Position,
            schemaName: fields.Schema,
            tableName: fields.Table,
            columnName: fields.Column,
            constraintName: fields.Constraint,
            statementIndex: statementIndex
        );
    }

    private static (string, string?)[] Objects(ErrorFields fields) =>
        [("schema", fields.Schema), ("table", fields.Table), ("column", fields.Column), ("constraint", fields.Constraint)];
}
