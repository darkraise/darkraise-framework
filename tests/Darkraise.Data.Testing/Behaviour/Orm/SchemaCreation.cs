#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Model;
using Darkraise.Logging;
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
                    scope.Ddl(
                        "",
                        " If an interrupted EnsureCreatedAsync left them, drop them with: DROP TABLE IF EXISTS `Loan`",
                        ""
                    )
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
                    scope.InformationSchema(
                        $"SELECT count(*) FROM information_schema.schemata WHERE schema_name = {Current(scope)}"
                    ),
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

    private static string[] Commands(QsLog log) =>
        [.. log.Lines(LogLevel.Information).Where(line => line.StartsWith("Executed", StringComparison.Ordinal))];

    // The connection's schema, or its database on MySQL.
    private static string Current(ServerScope scope) => scope.Ddl("current_schema()", "DATABASE()", "SCHEMA_NAME()");

    private static Task<long> ModelTablesAsync(ServerScope scope, CancellationToken cancellation) =>
        TablesAsync(scope, "'" + string.Join("', '", ModelTables) + "'", cancellation);

    private static Task<long> TablesAsync(ServerScope scope, string names, CancellationToken cancellation) =>
        QueryCountAsync(
            scope,
            scope.InformationSchema(
                $"SELECT count(*) FROM information_schema.tables WHERE table_schema = {Current(scope)} AND table_name IN ({names})"
            ),
            cancellation
        );

    private static async Task<long> QueryCountAsync(ServerScope scope, string sql, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope.ReadAsync(sql, cancellation).ConfigureAwait(false);
        return (long)rows[0][0]!;
    }

    public static async Task Creates_then_round_trips(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        var due = new DateTime(2026, 12, 5, 9, 30, 0, DateTimeKind.Utc);
        int shelfId;
        Guid reference;
        await using (var context = new SchemaContext(scope.Options<SchemaContext>(b => b.UseLogger(log))))
        {
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the first create");
            Check.True(
                Commands(log).Any(c => c.Contains("TABLE " + Q(scope, "Shelf"), StringComparison.Ordinal)),
                "the create logs its DDL"
            );
            Check.Equal(3L, await ModelTablesAsync(scope, cancellation).ConfigureAwait(false), "model tables created");

            var shelf = new Shelf { Name = "oak" };
            context.Shelves.Add(shelf);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(shelf.Id > 0, $"the identity key read back: {shelf.Id}");
            Check.True(shelf.Ref != Guid.Empty, "the Ref column's default read back");
            context.Loans.Add(
                new Loan
                {
                    ShelfId = shelf.Id,
                    Copy = 1,
                    Due = due,
                }
            );
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await context
                .Database.ExecuteSqlAsync(
                    scope.By<FormattableString>(
                        $"INSERT INTO \"Note\" (\"Text\") VALUES ({"kept"})",
                        $"INSERT INTO `Note` (`Text`) VALUES ({"kept"})",
                        $"INSERT INTO [Note] ([Text]) VALUES ({"kept"})"
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
            shelfId = shelf.Id;
            reference = shelf.Ref;

            context.Shelves.Add(new Shelf { Name = "oak" });
            await Check
                .ThrowsAsync<DbUpdateException>(
                    () => context.SaveChangesAsync(cancellation),
                    "a second shelf named oak against the unique index"
                )
                .ConfigureAwait(false);
        }

        await using (var context = new SchemaContext(scope.Options<SchemaContext>(b => b.UseLogger(log))))
        {
            Shelf shelf = (await context.Shelves.ToListAsync(cancellation).ConfigureAwait(false)).Single();
            Check.Equal(shelfId, shelf.Id, "the shelf's key read by a query");
            Check.Equal(reference, shelf.Ref, "the shelf's generated Ref read by a query");
            Loan loan = (await context.Loans.ToListAsync(cancellation).ConfigureAwait(false)).Single();
            Check.Equal((shelfId, 1, due), (loan.ShelfId, loan.Copy, loan.Due), "the loan read by a query");
            var note = (await context.Notes.ToListAsync(cancellation).ConfigureAwait(false)).Single();
            Check.Equal("kept", note.Text, "the keyless note read by a query");

            int before = Commands(log).Length;
            Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
            string[] second = Commands(log)[before..];
            Check.True(second.Length > 0, "the second create logs its existence query");
            Check.True(
                second.All(c => !c.Contains("CREATE ", StringComparison.Ordinal)),
                $"the second create runs no DDL: {string.Join(" | ", second)}"
            );
        }
    }
}
#endif
