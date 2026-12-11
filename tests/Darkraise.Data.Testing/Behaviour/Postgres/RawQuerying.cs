#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The raw SQL rows that need PostgreSQL: an array hole, a citext column read uncomposed and INSERT ... RETURNING. The
// provider-neutral raw rows are Behaviour/Orm/RawQuerying.cs, whose context and row description these share.
public static class RawQuerying
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task Array_hole_with_nulls(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);
        int?[] values = [1, null, 3];

        List<int?> read = await db
            .Database.SqlQuery<int?>($"SELECT unnest({values}) AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(values, read, "an array hole's elements, nulls included, in order");
    }

    public static async Task Citext_needs_cast_uncomposed(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);

        InvalidOperationException error = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Patrons.FromSql($"SELECT * FROM patron_citext").AsNoTracking().ToListAsync(cancellation),
                "an uncomposed read of a citext column"
            )
            .ConfigureAwait(false);
        string messages = Messages(error);
        Check.True(
            messages.Contains("column Email", StringComparison.Ordinal)
                && messages.Contains("citext", StringComparison.Ordinal)
                && messages.Contains("server type", StringComparison.Ordinal),
            $"the failure names the column and the server type: {messages}"
        );

        List<Patron> composed = await db
            .Patrons.FromSql($"SELECT * FROM patron_citext")
            .Where(p => p.Id > 0)
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), composed.Select(Describe), "the citext column read composed");
    }

    public static async Task Insert_returning_uncomposed(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        string label = "raw";

        List<int> ids = await db
            .Database.SqlQuery<int>($"INSERT INTO \"Tickets\" (\"Label\") VALUES ({label}) RETURNING \"Id\" AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, ids.Count, "ids returned");
        Check.Equal(
            1,
            log.Lines(LogLevel.Information).Count(line => line.Contains("INSERT INTO", StringComparison.Ordinal)),
            "INSERT statements sent"
        );
        Check.Equal(
            1L,
            await SavingFailures
                .ScalarAsync(oracle.PostgresScope, "SELECT count(*) FROM \"Tickets\"", r => r.GetInt64(0), cancellation)
                .ConfigureAwait(false),
            "rows inserted"
        );
        Check.Equal(
            ids[0],
            await SavingFailures
                .ScalarAsync(oracle.PostgresScope, "SELECT \"Id\" FROM \"Tickets\"", r => r.GetInt32(0), cancellation)
                .ConfigureAwait(false),
            "the returned id is the inserted row's"
        );
    }

    private static RawBookContext Context(QueryOracle oracle, ISimpleLogger? logger = null) =>
        Orm.RawQuerying.Context(oracle, logger);

    private static string Describe(Patron p) => Orm.RawQuerying.Describe(p);

    private static string Messages(Exception error)
    {
        List<string> messages = [];
        for (Exception? current = error; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        return string.Join(" | ", messages);
    }
}
#endif
