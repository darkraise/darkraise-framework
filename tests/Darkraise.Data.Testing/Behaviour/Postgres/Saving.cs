#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Saving rows that hold to PostgreSQL: its jsonb and citext store types, and its schema scope. The rest are in
// Behaviour/Orm/Saving.cs.
public static class Saving
{
    public static async Task Cast_columns_round_trip(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Cast\" (\"Id\" int PRIMARY KEY, \"Document\" jsonb NOT NULL, "
                    + "\"Name\" citext NOT NULL, \"Whole\" numeric(12,2) NOT NULL, \"Price\" numeric(12,2) NOT NULL, "
                    + "\"Label\" varchar(20) NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);

        // jsonb keeps its own normal form, so the documents are written in it.
        var saved = new Cast
        {
            Id = 1,
            Document = "{\"a\": 1}",
            Name = "MiXeD",
            Whole = 42,
            Price = 1234.56m,
            Label = "abc",
        };
        await using (var context = new CastContext(scope.Options<CastContext>()))
        {
            context.Cast.Add(saved);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Cast updated = await FindCastAsync(scope, saved, "after the insert", cancellation).ConfigureAwait(false);

        await using (var context = new CastContext(scope.Options<CastContext>()))
        {
            context.Cast.Attach(updated);
            updated.Document = "{\"b\": 2}";
            updated.Name = "Other";
            updated.Whole = 7;
            updated.Price = 0.5m;
            updated.Label = "xyz";
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        await FindCastAsync(scope, updated, "after the update", cancellation).ConfigureAwait(false);
    }

    public static async Task Schemas_are_dropped(DatabaseServer server, CancellationToken cancellation)
    {
        SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await scope.DisposeAsync().ConfigureAwait(false);

        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseCommand command = connection.CreateCommand("SELECT count(*) FROM pg_namespace WHERE nspname = $1");
            command.Parameters.Add(schema);
            RowReader reader = await command.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "count(*) returns a row");
                Check.Equal(0L, reader.GetInt64(0), "the disposed scope's schema is gone");
            }
        }
    }

    private static async Task<Cast> FindCastAsync(SchemaScope scope, Cast expected, string when, CancellationToken cancellation)
    {
        await using var context = new CastContext(scope.Options<CastContext>());
        Cast? found = await context.Cast.FindAsync([expected.Id], cancellation).ConfigureAwait(false);
        Check.True(found is not null, $"the row is found {when}");
        Check.Equal(expected.Document, found!.Document, $"jsonb {when}");
        Check.Equal(expected.Name, found.Name, $"citext {when}");
        Check.Equal(expected.Whole, found.Whole, $"int over numeric(12,2) {when}");
        Check.Equal(expected.Price, found.Price, $"decimal over numeric(12,2) {when}");
        Check.Equal(expected.Label, found.Label, $"varchar(20) {when}");
        return new Cast
        {
            Id = found.Id,
            Document = found.Document,
            Name = found.Name,
            Whole = found.Whole,
            Price = found.Price,
            Label = found.Label,
        };
    }
}
#endif
