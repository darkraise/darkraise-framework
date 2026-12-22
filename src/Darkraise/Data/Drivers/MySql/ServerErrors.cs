using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// Turns an ERR packet into DatabaseServerException (spec §3.3). MySQL's messages quote values in many errors, so by
// default the exception's message holds only the error number, its symbol and the SQLSTATE, and MessageText is null;
// an error on ErrorCodes.Allowlist, whose text names identifiers only, and every error under Include Error Detail
// carry the server's text in both, escaped and capped in the message (LogText) and raw in MessageText.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    internal const string Severity = "ERROR";

    private const int MaxServerTextChars = 4096;

    // An error on a command that was written. A deadlock or a lock wait timeout applied nothing and can clear by
    // itself; 1053 and 4031 are the server ending the session, so the command may have run. committedBefore says a
    // statement of the same wrapped batch committed implicitly, or that the statement may have committed by itself, so
    // part of the work may stand (spec §3.4).
    internal static DatabaseServerException ToException(
        ErrPacket error,
        MySqlSourceOptions options,
        int? statementIndex,
        bool committedBefore = false
    ) =>
        Build(
            error,
            options,
            statementIndex,
            isTransient: !committedBefore && error.ErrorNumber is ErrorCodes.LockDeadlock or ErrorCodes.LockWaitTimeout,
            outcomeUnknown: committedBefore || EndsSession(error.ErrorNumber)
        );

    // The server closes the connection after sending this error.
    internal static bool EndsSession(int errorNumber) =>
        errorNumber is ErrorCodes.ServerShutdown or ErrorCodes.ClientInteractionTimeout;

    // An ERR read before the session setup completed: no command was sent, and only 1040 (too many connections) and
    // 1053 (server shutdown) can clear by themselves.
    internal static DatabaseConnectionException ConnectFailure(ErrPacket error, MySqlSourceOptions options)
    {
        bool transient = error.ErrorNumber is 1040 or ErrorCodes.ServerShutdown;
        string text =
            error.ErrorNumber == 1045
                ? $"Authentication failed: the server reported {Describe(error)}."
                : $"The server refused the connection: {Describe(error)}.";
        return new DatabaseConnectionException(
            text,
            isTransient: transient,
            outcomeUnknown: false,
            Build(error, options, statementIndex: null, isTransient: transient, outcomeUnknown: false)
        );
    }

    // The number, the symbol when the table knows it, and the SQLSTATE: "1062 ER_DUP_ENTRY 23000".
    internal static string Describe(ErrPacket error) =>
        ErrorCodes.SymbolOf(error.ErrorNumber) is string symbol
            ? string.Create(CultureInfo.InvariantCulture, $"{error.ErrorNumber} {symbol} {error.SqlState}")
            : string.Create(CultureInfo.InvariantCulture, $"{error.ErrorNumber} {error.SqlState}");

    private static DatabaseServerException Build(
        ErrPacket error,
        MySqlSourceOptions options,
        int? statementIndex,
        bool isTransient,
        bool outcomeUnknown
    )
    {
        bool text = options.IncludeErrorDetail || ErrorCodes.Allowlist.Contains(error.ErrorNumber);
        var message = new StringBuilder(Describe(error));
        if (text)
        {
            message.Append(": ");
            LogText.Append(message, error.Message, MaxServerTextChars);
        }

        if (statementIndex is int index)
        {
            message.Append(CultureInfo.InvariantCulture, $" (statement {index} of the batch)");
        }

        return new DatabaseServerException(
            message.ToString(),
            error.SqlState,
            Severity,
            text ? error.Message : null,
            isTransient: isTransient,
            outcomeUnknown: outcomeUnknown,
            statementIndex: statementIndex,
            errorNumber: error.ErrorNumber
        );
    }
}
