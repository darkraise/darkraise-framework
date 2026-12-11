#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using Darkraise.Data.Testing.Model;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// EnsureCreatedAsync and EnsureDeletedAsync over SchemaContext in a server scope: its tables are unqualified, so they
// live in the scope's schema (the first of its search_path) on PostgreSQL and in the scope's database on MySQL.
public static class SchemaCreation
{
    private static readonly string[] ModelTables = ["Shelf", "Loan", "Note"];

    public static async Task Some_tables_refused(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {Q(scope, "Loan")} ({Q(scope, "ShelfId")} int NOT NULL, {Q(scope, "Copy")} int NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SchemaContext(scope.Options<SchemaContext>());

        InvalidOperationException refusal = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => context.Database.EnsureCreatedAsync(cancellation),
                "a create with only Loan present"
            )
            .ConfigureAwait(false);
        Check.Equal(
            $"EnsureCreatedAsync found only some of the model's tables. Existing: {Q(scope, "Loan")}. "
                + $"Missing: {Q(scope, "Note")}, {Q(scope, "Shelf")}. Drop the existing ones or create the missing ones."
                // DDL commits implicitly on MySQL, so an interrupted create can leave such a set: the refusal gives its drop.
                + (
                    scope.Provider == "mysql"
                        ? " If an interrupted EnsureCreatedAsync left them, drop them with: DROP TABLE IF EXISTS `Loan`"
                        : ""
                ),
            refusal.Message,
            "the refusal names the existing and the missing tables in model order (by CLR type name)"
        );
        Check.Equal(1L, await ModelTablesAsync(scope, cancellation).ConfigureAwait(false), "the refusal created nothing");
    }

    public static async Task Deletes_only_model_tables(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new SchemaContext(scope.Options<SchemaContext>());
        Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        await scope
            .ExecuteAsync($"CREATE TABLE {Q(scope, "Other")} ({Q(scope, "Id")} int PRIMARY KEY)", cancellation)
            .ConfigureAwait(false);

        Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the first delete");
        Check.Equal(0L, await ModelTablesAsync(scope, cancellation).ConfigureAwait(false), "model tables after the delete");
        Check.Equal(
            1L,
            await TablesAsync(scope, "'Other'", cancellation).ConfigureAwait(false),
            "a table outside the model survives"
        );
        Check.Equal(
            1L,
            await QueryCountAsync(
                    scope,
                    $"SELECT count(*) FROM information_schema.schemata WHERE schema_name = {Current(scope)}",
                    cancellation
                )
                .ConfigureAwait(false),
            "the scope's schema or database survives"
        );
        Check.True(!await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the second delete");
    }

    public static async Task Concurrent_creates(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var first = new SchemaContext(scope.Options<SchemaContext>());
        await using var second = new SchemaContext(scope.Options<SchemaContext>());

        bool[] created = await Task.WhenAll(
                first.Database.EnsureCreatedAsync(cancellation),
                second.Database.EnsureCreatedAsync(cancellation)
            )
            .ConfigureAwait(false);
        Check.Equal(1, created.Count(c => c), $"one create returns true: {string.Join(", ", created)}");
        Check.Equal(3L, await ModelTablesAsync(scope, cancellation).ConfigureAwait(false), "model tables created");
    }

    // The schema on PostgreSQL's search path, or the connection's database on MySQL.
    private static string Current(ServerScope scope) => scope.Ddl("current_schema()", "DATABASE()");

    private static Task<long> ModelTablesAsync(ServerScope scope, CancellationToken cancellation) =>
        TablesAsync(scope, "'" + string.Join("', '", ModelTables) + "'", cancellation);

    private static Task<long> TablesAsync(ServerScope scope, string names, CancellationToken cancellation) =>
        QueryCountAsync(
            scope,
            $"SELECT count(*) FROM information_schema.tables WHERE table_schema = {Current(scope)} AND table_name IN ({names})",
            cancellation
        );

    private static async Task<long> QueryCountAsync(ServerScope scope, string sql, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope.ReadAsync(sql, cancellation).ConfigureAwait(false);
        return (long)rows[0][0]!;
    }
}
#endif
