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

    internal static void Evicted(PostgresSourceOptions options, string reason)
    {
        if (Enabled(options, LogLevel.Information, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Information, $"Evicted a pooled connection to {Target(options)}: {reason}.");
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

    internal static void PoolTimedOut(PostgresSourceOptions options, TimeSpan waited)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(
                LogLevel.Warning,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"No pooled connection to {Target(options)} became free within {waited.TotalSeconds:0.###} s."
                )
            );
        }
    }

    internal static void Executing(PostgresSourceOptions options, string sql, PostgresParameterWriter parameters)
    {
        if (!Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            return;
        }

        var line = new StringBuilder("Executing on ").Append(Target(options)).Append(": ").Append(sql);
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

    internal static void Notice(PostgresSourceOptions options, BackendMessage notice)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            ErrorFields fields = notice.ReadErrorFields();
            logger.Log(
                LogLevel.Debug,
                $"The server sent a notice on {Target(options)}: {ServerErrors.Severity(fields)} {ServerErrors.Condition(fields.Code)}."
            );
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
