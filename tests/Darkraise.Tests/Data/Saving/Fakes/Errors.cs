using Darkraise.Data.Drivers;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>Driver exceptions with the outcome flags the PostgreSQL driver gives them.</summary>
public static class Errors
{
    /// <summary>A failure known to have changed nothing and worth retrying, as a refused connection.</summary>
    public static DatabaseConnectionException Transient(string message = "The connection was refused.") =>
        new(message, isTransient: true, outcomeUnknown: false);

    /// <summary>A connection lost while reading: not transient, outcome unknown, as <c>MessageReader</c> reports.</summary>
    public static DatabaseConnectionException Broken(string message = "The connection was closed by the server.") =>
        new(message, isTransient: false, outcomeUnknown: true);

    /// <summary>A server error; only 40001 and 40P01 are transient, as <c>ServerErrors.ToException</c> marks them.</summary>
    public static DatabaseServerException Server(
        string sqlState,
        int? statementIndex,
        string severity = "ERROR",
        string? constraint = null
    ) =>
        new(
            $"{severity} {sqlState}: scripted failure",
            sqlState,
            severity,
            "scripted failure",
            isTransient: sqlState is "40001" or "40P01",
            constraintName: constraint,
            statementIndex: statementIndex
        );

    /// <summary>A protocol violation: the connection is unusable and the outcome unknown.</summary>
    public static DatabaseProtocolException Protocol(string message = "The server sent an unexpected message.") =>
        new(message, isTransient: false, outcomeUnknown: true);
}
