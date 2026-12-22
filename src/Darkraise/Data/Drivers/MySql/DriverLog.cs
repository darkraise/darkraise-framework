using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.MySql;

// The driver's log events, in the PostgreSQL driver's shape. A line names the server, port, database and user, never
// the password; SQL text goes out at debug level and parameter values only with Log Parameters. Exception messages are
// already value-free unless Include Error Detail is on (ServerErrors).
[Experimental("DRDATA001")]
internal static class DriverLog
{
    private const int MaxLoggedSqlChars = 4096;

    internal static void Opened(MySqlSourceOptions options, bool overTls)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Debug, $"Opened a connection to {Target(options)}{(overTls ? " over TLS" : "")}.");
        }
    }

    internal static void OpenFailed(MySqlSourceOptions options, DatabaseException exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Warning, $"Could not open a connection to {Target(options)}: {exception.Message}", exception);
        }
    }

    internal static void Closed(MySqlSourceOptions options)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Debug, $"Closed a connection to {Target(options)}.");
        }
    }

    internal static void KillFailed(MySqlSourceOptions options, Exception exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            string detail = exception is DatabaseException ? exception.Message : $"{exception.GetType().Name}.";
            logger.Log(LogLevel.Warning, $"A KILL QUERY to {Target(options)} failed: {detail}");
        }
    }

    // The idle rule at a return to the pool failed; the connection is closed unless the cause says it was kept.
    internal static void ReturnFailed(MySqlSourceOptions options, string cause, Exception? exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            string detail = exception switch
            {
                null => "",
                DatabaseException database => $": {database.Message}",
                _ => $": {exception.GetType().Name}",
            };
            logger.Log(LogLevel.Warning, $"Bringing a connection to {Target(options)} to idle at its return: {cause}{detail}.");
        }
    }

    // A reader disposed before its command's end settled what the caller did not read (spec §3.4): an error it dropped,
    // which rolled a batch's wrap back, or a drain past its bound, which closes the connection.
    internal static void DrainSettled(MySqlSourceOptions options, string outcome)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Warning, $"A reader of a command to {Target(options)} was disposed early: {outcome}.");
        }
    }

    // Spec §3.5's per-rent reset, once per reset; cause names what the previous rent left, when an answer showed it.
    internal static void Reset(MySqlSourceOptions options, string? cause)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(
                LogLevel.Debug,
                $"Resetting the session of a connection to {Target(options)} ahead of its next command (the per-rent reset): it ran statements since its last reset{(cause is null ? "" : $"; {cause}")}."
            );
        }
    }

    // parameters is null for the driver's own statements, which have none.
    internal static void Executing(MySqlSourceOptions options, string sql, MySqlParameterWriter? parameters)
    {
        if (!Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            return;
        }

        var line = new StringBuilder("Executing on ").Append(Target(options)).Append(": ");
        LogText.Append(line, sql, MaxLoggedSqlChars);
        if (parameters is { Count: > 0 })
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

    private static bool Enabled(MySqlSourceOptions options, LogLevel level, [NotNullWhen(true)] out ISimpleLogger? logger)
    {
        logger = options.Logger;
        return logger is not null && logger.IsEnabled(level);
    }

    private static string Target(MySqlSourceOptions options) =>
        string.Create(CultureInfo.InvariantCulture, $"{options.Server}:{options.Port}/{options.Database} as {options.UserId}");
}
