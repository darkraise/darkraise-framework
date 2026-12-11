#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Orm;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// A graph save whose insert a PL/pgSQL BEFORE trigger skips. A MySQL trigger cannot skip a row (it has no RETURN NULL),
// so the pair runs on PostgreSQL alone, chained and with a round trip per level.
public static class SkippedInserts
{
    public static Task Save_graph_SkippedInsert(DatabaseServer server, CancellationToken cancellation) =>
        SkippedInsertAsync(server, true, cancellation);

    public static Task Save_graph_SkippedInsert_round_trip(DatabaseServer server, CancellationToken cancellation) =>
        SkippedInsertAsync(server, false, cancellation);

    private static async Task SkippedInsertAsync(DatabaseServer server, bool chained, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var postgres = (PostgresServerScope)scope;
        await using (var seed = Relationships.Shop(scope, chained))
            await seed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE FUNCTION {postgres.Schema.Schema}.drt_rel_skip() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TRIGGER drt_rel_skip BEFORE INSERT ON {postgres.Schema.Schema}.\"Line\" FOR EACH ROW EXECUTE FUNCTION {postgres.Schema.Schema}.drt_rel_skip()",
                cancellation
            )
            .ConfigureAwait(false);
        await using (var context = Relationships.Shop(scope, chained))
        {
            Rel.Customer fresh = Relationships.Customer("fresh3", orders: 1, lines: 2);
            context.Add(fresh);
            Relationships.Snapshot before = Relationships.Snapshot.Of(context, fresh);

            DbUpdateConcurrencyException failure = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    "an insert the trigger skips"
                )
                .ConfigureAwait(false);
            Check.True(
                failure.Entries.Count > 0 && failure.Entries.All(e => e.Entity is Rel.Line),
                "the failure names the skipped lines"
            );
            before.CheckUnchanged(context, fresh, "after the skipped insert");
            Check.Equal(
                0L,
                await Relationships
                    .CountAsync(scope, "\"Customer\" WHERE \"Name\" = 'fresh3'", cancellation)
                    .ConfigureAwait(false),
                "no row of the failed save"
            );

            await scope
                .ExecuteAsync($"DROP TRIGGER drt_rel_skip ON {postgres.Schema.Schema}.\"Line\"", cancellation)
                .ConfigureAwait(false);
            Check.Equal(4, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the same save, cause removed");
        }
    }
}
#endif
