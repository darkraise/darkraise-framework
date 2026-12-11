#if DATA_DRIVER_MYSQL
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// A29: a raw read of a DATETIME column is the UTC wall clock the module stores (decision 6); a TIMESTAMP column passes
// through the session's time_zone and reads as that zone's wall clock, Unspecified, since RowReader exposes no server
// type the binder could go by.
public static class RawDatetime
{
    public static async Task Mysql_raw_datetime_kinds(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                "CREATE TABLE `Clock` (`Id` int PRIMARY KEY, `At` datetime(6) NOT NULL, `Ts` timestamp(6) NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        var wall = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1_234_560);

        // One transaction holds one connection, so the session time zone set in it applies to every statement after it;
        // the pool resets the session before the connection's next rent.
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await context.Database.ExecuteSqlRawAsync("SET time_zone = '+00:00'", cancellation).ConfigureAwait(false);
            await context
                .Database.ExecuteSqlRawAsync(
                    "INSERT INTO `Clock` VALUES (1, '2026-01-02 03:04:05.123456', '2026-01-02 03:04:05.123456')",
                    cancellation
                )
                .ConfigureAwait(false);

            DateTime at = await ReadAsync(context, "At", cancellation).ConfigureAwait(false);
            Check.Equal(DateTimeKind.Utc, at.Kind, "a DATETIME read's Kind");
            Check.Equal(wall.Ticks, at.Ticks, "a DATETIME read's wall clock");
            DateTime ts = await ReadAsync(context, "Ts", cancellation).ConfigureAwait(false);
            Check.Equal(DateTimeKind.Unspecified, ts.Kind, "a TIMESTAMP read's Kind");
            Check.Equal(wall.Ticks, ts.Ticks, "a TIMESTAMP read in the zone it was written in");

            await context.Database.ExecuteSqlRawAsync("SET time_zone = '+05:00'", cancellation).ConfigureAwait(false);
            DateTime shifted = await ReadAsync(context, "Ts", cancellation).ConfigureAwait(false);
            Check.Equal(DateTimeKind.Unspecified, shifted.Kind, "a TIMESTAMP read's Kind in another zone");
            Check.Equal(wall.AddHours(5).Ticks, shifted.Ticks, "a TIMESTAMP read as the session zone's wall clock");
            DateTime stored = await ReadAsync(context, "At", cancellation).ConfigureAwait(false);
            Check.Equal(wall.Ticks, stored.Ticks, "a DATETIME read is the same in any session zone");
            Check.Equal(DateTimeKind.Utc, stored.Kind, "a DATETIME read's Kind in another zone");
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
    }

    private static async Task<DateTime> ReadAsync(SavingContext context, string column, CancellationToken cancellation)
    {
        List<DateTime> values = await context
            .Database.SqlQueryRaw<DateTime>($"SELECT `{column}` AS `Value` FROM `Clock`")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        return values.Single();
    }
}
#endif
