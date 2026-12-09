using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// The statements every session starts with, in one write (spec §3.2): the character set, session tracking, autocommit
// and completion_type pinned (a server whose init_connect turns autocommit off would otherwise leave a lone write
// uncommitted), and the three settings the driver caches. It runs after the login; the per-rent reset repeats its
// first two statements, and the cached settings stay those of the login.
[Experimental("DRDATA001")]
internal static class SessionSetup
{
    internal const string Names = "SET NAMES utf8mb4 COLLATE utf8mb4_0900_ai_ci";

    internal const string Settings =
        "SET SESSION session_track_state_change=ON, session_track_schema=ON, session_track_transaction_info=STATE, "
        + "autocommit=1, completion_type=NO_CHAIN";

    internal const string Values = "SELECT @@innodb_rollback_on_timeout, @@max_allowed_packet, @@activate_all_roles_on_login";

    // A server error fails the open with the error inside; every answer is read first, so the connection stays in step.
    internal static async ValueTask<SessionValues> RunAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        connection.WriteQuery(Names);
        connection.WriteQuery(Settings);
        connection.WriteQuery(Values);
        await connection.SendWrittenAsync(3, cancellationToken).ConfigureAwait(false);
        ErrPacket? error = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        ErrPacket? settings = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        var rows = new List<string?[]>(1);
        ErrPacket? values = (await connection.ReadAnswerAsync(rows, cancellationToken).ConfigureAwait(false)).Error;
        if ((error ?? settings ?? values) is { } refused)
        {
            throw ServerErrors.ConnectFailure(refused, connection.Options);
        }

        if (rows is not [[string rollback, string maxPacket, string activateRoles]])
        {
            throw Malformed("its answer is not one row of three values");
        }

        return new SessionValues(Number(rollback) != 0, Number(maxPacket), Number(activateRoles) != 0);
    }

    private static long Number(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? value
            : throw Malformed("a value is not a whole number");

    private static DatabaseProtocolException Malformed(string fault) => new($"The session setup's SELECT failed: {fault}.");
}

[Experimental("DRDATA001")]
internal readonly record struct SessionValues(bool RollbackOnTimeout, long MaxAllowedPacket, bool ActivateAllRolesOnLogin);
