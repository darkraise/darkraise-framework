using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// Turns an ErrorResponse into DatabaseServerException under the redaction rules of spec §3.2: by default the message
// holds the SQLSTATE, its condition name, the severity and the object names only, because the server's text can quote
// a parameter or row value; Detail and Hint are dropped, and MessageText too for class 22 (data exceptions), whose
// text quotes the offending value.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    // An error on a command that was written: FATAL and PANIC end the session, so the work may have run.
    internal static DatabaseServerException ToException(ErrorFields fields, PostgresSourceOptions options, int? statementIndex)
    {
        bool fatal = IsFatal(fields);
        return Build(
            fields,
            options,
            statementIndex,
            isTransient: !fatal && fields.Code is ErrorCodes.SerializationFailure or ErrorCodes.DeadlockDetected,
            outcomeUnknown: fatal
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

    internal static bool IsFatal(ErrorFields fields) => Severity(fields) is "FATAL" or "PANIC";

    // The unlocalised V field (PostgreSQL 9.6+); S is translated under lc_messages.
    internal static string Severity(ErrorFields fields) => fields.SeverityInvariant ?? fields.Severity;

    internal static string Condition(string sqlState) => $"{sqlState} ({ErrorCodes.NameOf(sqlState) ?? "unknown condition"})";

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
        message.Append("The server reported ").Append(Condition(fields.Code)).Append(", severity ").Append(severity);
        string separator = " on ";
        foreach ((string label, string? name) in Objects(fields))
        {
            if (name is not null)
            {
                message.Append(separator).Append(label).Append(' ').Append(name);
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
            message.Append(' ').Append(fields.Message);
            if (fields.Detail is not null)
            {
                message.Append(" Detail: ").Append(fields.Detail);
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
