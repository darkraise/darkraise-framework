using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Logging;

namespace Darkraise.Data.Drivers.SqlServer;

// The driver's log events, in the PostgreSQL driver's shape (spec §3.5). A line names the server, port, database and
// login, never the password or an SSPI token; SQL text and parameter types go out at debug level, parameter values only
// with Log Parameters, and server text only with Include Error Detail. Exception messages are already value-free unless
// Include Error Detail is on (ServerErrors).
[Experimental("DRDATA001")]
internal static class DriverLog
{
    private const int MaxLoggedSqlChars = 4096;
    private const int MaxServerTextChars = 4096;

    internal static void Opened(SqlServerSourceOptions options, bool encryptsSession)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            string encryption = encryptsSession ? "over TLS" : "with only the login encrypted";
            logger.Log(LogLevel.Debug, $"Opened a connection to {Target(options)} {encryption}.");
        }
    }

    internal static void OpenFailed(SqlServerSourceOptions options, DatabaseException exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Warning, $"Could not open a connection to {Target(options)}: {exception.Message}", exception);
        }
    }

    // A reader left open on a returned connection ended its batch's wrap in a failure no caller sees: the batch's work
    // was rolled back or its outcome is unknown.
    internal static void AbandonedReaderFailed(SqlServerSourceOptions options, Exception exception)
    {
        if (Enabled(options, LogLevel.Warning, out ISimpleLogger? logger))
        {
            logger.Log(
                LogLevel.Warning,
                $"A reader left open on a connection to {Target(options)} returned to the pool failed as it closed: {exception.Message}",
                exception
            );
        }
    }

    internal static void Closed(SqlServerSourceOptions options)
    {
        if (Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            logger.Log(LogLevel.Debug, $"Closed a connection to {Target(options)}.");
        }
    }

    // An INFO token (PRINT output, class 10 and below) is not an error; its text may quote values.
    internal static void Info(SqlServerSourceOptions options, ErrorToken? info)
    {
        if (info is not null && options.IncludeErrorDetail && Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            var line = new StringBuilder();
            line.Append(CultureInfo.InvariantCulture, $"Message {info.Number}, class {info.Class} from {Target(options)}: ");
            LogText.Append(line, info.Message, MaxServerTextChars);
            logger.Log(LogLevel.Debug, line.ToString());
        }
    }

    // parameters is null for the driver's own statements, which have none.
    internal static void Executing(SqlServerSourceOptions options, string sql, SqlServerParameterWriter? parameters)
    {
        if (!Enabled(options, LogLevel.Debug, out ISimpleLogger? logger))
        {
            return;
        }

        var line = new StringBuilder("Executing on ").Append(Target(options)).Append(": ");
        LogText.Append(line, sql, MaxLoggedSqlChars);
        if (parameters is { Count: > 0 })
        {
            line.Append(" Parameters: ");
            parameters.AppendForLog(line, options.LogParameters);
            if (!options.LogParameters)
            {
                line.Append(" (Log Parameters shows their values)");
            }
        }

        logger.Log(LogLevel.Debug, line.ToString());
    }

    private static bool Enabled(SqlServerSourceOptions options, LogLevel level, [NotNullWhen(true)] out ISimpleLogger? logger)
    {
        logger = options.Logger;
        return logger is not null && logger.IsEnabled(level);
    }

    private static string Target(SqlServerSourceOptions options)
    {
        ServerAddress address = options.Address;
        string login = options.IntegratedSecurity ? "with Integrated Security" : $"as {options.UserId}";
        return string.Create(CultureInfo.InvariantCulture, $"{address.Host}:{address.Port}/{options.InitialCatalog} {login}");
    }
}
