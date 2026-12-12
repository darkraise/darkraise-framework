using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// Turns a server ERROR token into a DatabaseServerException (spec §3.3). The message holds the number, class and state,
// which are never values; the server's text, which often quotes values, is carried only with Include Error Detail.
[Experimental("DRDATA001")]
internal static class ServerErrors
{
    private const string GeneralSqlState = "HY000";
    private const int FatalClass = 20;
    private const int MaxServerTextChars = 4096;

    // afterCountedStatement: outside a transaction, another statement of the command finished with a count first, so
    // part of the command's work may stand.
    public static DatabaseServerException ToException(
        ErrorToken error,
        SqlServerSourceOptions options,
        int? statementIndex,
        bool afterCountedStatement = false
    )
    {
        bool text = options.IncludeErrorDetail;
        var message = new StringBuilder();
        message.Append(
            CultureInfo.InvariantCulture,
            $"SQL Server error {error.Number}, class {error.Class}, state {error.State} ({GeneralSqlState})"
        );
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
            GeneralSqlState,
            error.Class >= FatalClass ? "FATAL" : "ERROR",
            text ? error.Message : null,
            isTransient: false,
            outcomeUnknown: afterCountedStatement,
            statementIndex: statementIndex,
            errorNumber: error.Number
        );
    }
}
