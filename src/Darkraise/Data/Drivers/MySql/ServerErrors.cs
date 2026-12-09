using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// Turns an ERR packet into DatabaseServerException (spec §3.3). MySQL's messages quote values in many errors, so by
// default the exception's message holds only the error number and the SQLSTATE and MessageText is null; with Include
// Error Detail the server's text is in both, escaped and capped in the message (LogText) and raw in MessageText.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    internal const string Severity = "ERROR";

    private const int MaxServerTextChars = 4096;

    internal static DatabaseServerException ToException(ErrPacket error, MySqlSourceOptions options, int? statementIndex) =>
        Build(error, options, statementIndex, isTransient: false);

    // An ERR read before the session setup completed: no command was sent, and only 1040 (too many connections) and
    // 1053 (server shutdown) can clear by themselves.
    internal static DatabaseConnectionException ConnectFailure(ErrPacket error, MySqlSourceOptions options)
    {
        bool transient = error.ErrorNumber is 1040 or 1053;
        string text =
            error.ErrorNumber == 1045
                ? $"Authentication failed: the server reported {Describe(error)}."
                : $"The server refused the connection: {Describe(error)}.";
        return new DatabaseConnectionException(
            text,
            isTransient: transient,
            outcomeUnknown: false,
            Build(error, options, statementIndex: null, isTransient: transient)
        );
    }

    private static string Describe(ErrPacket error) =>
        string.Create(CultureInfo.InvariantCulture, $"error {error.ErrorNumber}, SQLSTATE {error.SqlState}");

    private static DatabaseServerException Build(
        ErrPacket error,
        MySqlSourceOptions options,
        int? statementIndex,
        bool isTransient
    )
    {
        bool detail = options.IncludeErrorDetail;
        var message = new StringBuilder();
        message.Append("The server reported ").Append(Describe(error)).Append('.');
        if (statementIndex is int index)
        {
            message.Append(CultureInfo.InvariantCulture, $" Statement {index} of the batch failed.");
        }

        if (detail)
        {
            message.Append(' ');
            LogText.Append(message, error.Message, MaxServerTextChars);
        }

        return new DatabaseServerException(
            message.ToString(),
            error.SqlState,
            Severity,
            detail ? error.Message : null,
            isTransient: isTransient,
            outcomeUnknown: false,
            statementIndex: statementIndex,
            errorNumber: error.ErrorNumber
        );
    }
}
