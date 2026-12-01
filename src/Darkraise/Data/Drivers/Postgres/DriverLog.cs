using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.Postgres.Protocol;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.Postgres;

// The driver's log events (spec §3.4 Logging). A line names the host, port, database and user, never the password;
// SQL text goes out at debug level, parameter values only with Log Parameters, and a notice as its severity and
// SQLSTATE, since its text can quote a value. Exception messages are already value-free (spec §3.2).
[Experimental("DRDATA001")]
internal static class DriverLog
{
    private const int MaxLoggedSqlChars = 4096;
    private const int MaxSeverityChars = 32;

    internal static void Opened(PostgresSourceOptions options, bool overTls)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Debug, $"Opened a connection to {Target(options)}{(overTls ? " over TLS" : "")}.");
        }
    }

    internal static void OpenFailed(PostgresSourceOptions options, DatabaseException exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Warning, $"Could not open a connection to {Target(options)}: {exception.Message}", exception);
        }
    }

    internal static void Closed(PostgresSourceOptions options)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Debug, $"Closed a connection to {Target(options)}.");
        }
    }

    // A server error's SQLSTATE and condition, any other exception's type, as for a failed cancel: what the pool logs
    // next is the eviction.
    internal static void ReturnFailed(PostgresSourceOptions options, Exception exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            string cause = exception is DatabaseServerException server
                ? ServerErrors.Condition(server.SqlState)
                : exception.GetType().Name;
            logger.Log(
                LogLevel.Warning,
                $"A connection to {Target(options)} could not be brought to idle on its return to the pool: {cause}."
            );
        }
    }

    // The SQLSTATE and condition only: the server's text can quote a value.
    internal static void StatementsRolledBack(PostgresSourceOptions options, DatabaseServerException exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(
                LogLevel.Warning,
                $"The statements' implicit transaction was rolled back when the reader was disposed with its connection: {ServerErrors.Condition(exception.SqlState)}."
            );
        }
    }

    // Says only that the password was not normalised: any part of it would be a fragment of the secret.
    internal static void PasswordNotNormalised(PostgresSourceOptions options)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(
                LogLevel.Warning,
                "The SCRAM password is not ASCII and this runtime cannot normalise it; it is sent unnormalised, which "
                    + "fails unless it is already in SASLprep form."
            );
        }
    }

    // The exception's type only: a socket or TLS failure message can carry no secret, but its type is what helps.
    internal static void CancelFailed(PostgresSourceOptions options, Exception exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Warning, $"A cancel request to {Target(options)} failed: {exception.GetType().Name}.");
        }
    }

    internal static void Executing(PostgresSourceOptions options, string sql, PostgresParameterWriter parameters)
    {
        if (!Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            return;
        }

        var line = new StringBuilder("Executing on ").Append(Target(options)).Append(": ");
        LogText.Append(line, sql, MaxLoggedSqlChars);
        if (parameters.Count > 0)
        {
            if (options.LogParameters)
            {
                line.Append(" Parameters: ");
                parameters.AppendForLog(line);
            }
            else
            {
                line.Append(CultureInfo.InvariantCulture, $" ({parameters.Count} parameters; Log Parameters shows them)");
            }
        }

        logger.Log(LogLevel.Debug, line.ToString());
    }

    // Parsed whatever the level, so a malformed notice fails the same with or without a logger (Decision 17).
    internal static void Notice(PostgresSourceOptions options, BackendMessage notice)
    {
        ErrorFields fields = notice.ReadErrorFields();
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            var line = new StringBuilder("The server sent a notice on ").Append(Target(options)).Append(": ");
            LogText.Append(line, ServerErrors.Severity(fields), MaxSeverityChars);
            line.Append(' ').Append(ServerErrors.Condition(fields.Code)).Append('.');
            logger.Log(LogLevel.Debug, line.ToString());
        }
    }

    private static bool Enabled(PostgresSourceOptions options, LogLevel level, [NotNullWhen(true)] out ISimpleLogger? logger)
    {
        logger = options.Logger;
        return logger is not null && logger.IsEnabled(level);
    }

    private static string Target(PostgresSourceOptions options) =>
        string.Create(CultureInfo.InvariantCulture, $"{options.Host}:{options.Port}/{options.Database} as {options.Username}");
}
