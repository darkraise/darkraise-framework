#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// What the provider sets on the driver's connection for a context's rent, and that the next plain rent does not keep it.
public static class ProviderBasics
{
    private const string Reads =
        "SELECT CAST('2026-12-17T01:02:03' AS datetime2(7)) AS Value, CAST(0.33333333333333333333333333333333333333 AS decimal(38,38)) AS Fine";

    public static async Task Sqlserver_provider_basics_reads(DatabaseServer server, CancellationToken cancellationToken)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false);
        // One connection, so the context and the plain rents use the same one.
        var source = (SqlServerSource)scope.CreateSource(settings => settings.MaximumPoolSize = 1);
        var wallClock = new DateTime(2026, 12, 17, 1, 2, 3);

        await PlainAsync("before the context's rent").ConfigureAwait(false);
        await using (var context = new ScopeContext(new DbContextOptionsBuilder<ScopeContext>().UseSqlServer(source).Options))
        {
            DateTime read = (
                await context.Database.SqlQueryRaw<DateTime>(Reads).ToListAsync(cancellationToken).ConfigureAwait(false)
            ).Single();
            Check.Equal((wallClock, DateTimeKind.Utc), (read, read.Kind), "a datetime2 read through a context");
            decimal fine = (
                await context
                    .Database.SqlQueryRaw<decimal>(Reads.Replace("Value", "Clock").Replace("Fine", "Value"))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false)
            ).Single();
            Check.Equal(0.3333333333333333333333333333m, fine, "a decimal of 38 digits read through a context");
        }
        await PlainAsync("after the context's rent").ConfigureAwait(false);

        async Task PlainAsync(string when)
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                RowReader reader = await connection
                    .CreateCommand(Reads)
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{when}: a row");
                    DateTime read = reader.GetDateTime(0);
                    Check.Equal((wallClock, DateTimeKind.Unspecified), (read, read.Kind), $"{when}: a datetime2");
                    bool refused = false;
                    try
                    {
                        reader.GetDecimal(1);
                    }
                    catch (InvalidCastException)
                    {
                        refused = true;
                    }
                    Check.True(refused, $"{when}: the driver alone never rounds a decimal");
                }
            }
        }
    }
}
#endif
