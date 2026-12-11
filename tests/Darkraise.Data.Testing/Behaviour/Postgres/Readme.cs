#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using static Darkraise.Data.Testing.Behaviour.Postgres.ReadmeQueries;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Samples of src/Darkraise/Data/README.md: DriverDocumentationTests (the driver section) and QueryDocumentationTests
// (Raw SQL, Schema creation) hold each README code block equal to the lines between its markers, and the behaviour
// suite runs them against every postgres server. The Raw SQL and Schema creation samples use the Queries section's
// Library and Book.
public static class Readme
{
    public static async Task Sample(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        List<string> notes = [];
        long inserted;
        DatabaseServerException? missing = null;

        // README:postgres-driver
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            await connection
                .CreateCommand("CREATE TEMP TABLE drt_notes (id int PRIMARY KEY, body text)")
                .ExecuteAsync(cancellation);

            DatabaseCommand insert = connection.CreateCommand("INSERT INTO drt_notes VALUES ($1, $2), ($3, $4)");
            insert.Parameters.Add(1);
            insert.Parameters.Add("first");
            insert.Parameters.Add(2);
            insert.Parameters.Add("second");
            inserted = await insert.ExecuteAsync(cancellation);

            DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM drt_notes WHERE id = ANY($1) ORDER BY id");
            select.Parameters.AddArray<int>([1, 2]);
            RowReader reader = await select.ExecuteReaderAsync(cancellation);
            await using (reader)
            {
                while (await reader.ReadAsync(cancellation))
                    notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
            }

            try
            {
                await connection.CreateCommand("SELECT * FROM drt_missing").ExecuteAsync(cancellation);
            }
            catch (DatabaseServerException error)
            {
                // error.Message: "The server reported 42P01 (undefined_table), severity ERROR."
                // error.MessageText: the server's own text, "relation \"drt_missing\" does not exist".
                missing = error;
            }
        }
        // README:end

        Check.Equal(2L, inserted, "the rows the INSERT reports");
        Check.Equal("1: first|2: second", string.Join('|', notes), "the rows read back");
        Check.True(missing is not null, "a missing table throws DatabaseServerException");
        Check.Equal("42P01", missing!.SqlState, "the missing table's SQLSTATE");
        Check.Equal("The server reported 42P01 (undefined_table), severity ERROR.", missing.Message, "the message");
        Check.Equal("relation \"drt_missing\" does not exist", missing.MessageText, "the server's text");
    }

    public static async Task Raw_sql_sample(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, "
                    + "\"Year\" integer NOT NULL, \"Price\" numeric(12,2))",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                "INSERT INTO \"Books\" (\"Title\", \"Year\", \"Price\") "
                    + "VALUES ('Dune', 1965, 9.5), ('Neuromancer', 1984, NULL), ('Hyperion', 1989, 12)",
                cancellation
            )
            .ConfigureAwait(false);
        DbContextOptions<Library> options = scope.Options<Library>();

        // README:raw-sql
        await using var db = new Library(options);
        int since = 1980;
        List<Book> recent = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" >= {since}") // since is sent as $1
            .OrderBy(b => b.Year) // FROM (SELECT * FROM "Books" WHERE "Year" >= $1) AS "t0" ORDER BY …
            .ToListAsync(cancellation); // Neuromancer, Hyperion, tracked as a set's query is

        List<int> years = await db
            .Database.SqlQuery<int>($"SELECT \"Year\" AS \"Value\" FROM \"Books\" ORDER BY \"Year\"") // sent as written
            .ToListAsync(cancellation); // [1965, 1984, 1989]: a scalar is read from the column "Value"

        decimal rate = 1.1m;
        int repriced = await db.Database.ExecuteSqlAsync(
            $"UPDATE \"Books\" SET \"Price\" = \"Price\" * {rate} WHERE \"Price\" IS NOT NULL",
            cancellation
        ); // 2

        int seeded = await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"Books\" (\"Title\", \"Year\") VALUES ('Solaris', 1961); DELETE FROM \"Books\" WHERE \"Year\" < 1962",
            cancellation
        ); // 2: a text with no hole runs as a script and returns the sum of its statements' counts
        // README:end

        Check.Equal("Neuromancer, Hyperion", string.Join(", ", recent.Select(b => b.Title)), "the recent books");
        Check.True(recent.All(b => db.Entry(b).State == EntityState.Unchanged), "FromSql tracks its rows");
        Check.Equal("1965, 1984, 1989", string.Join(", ", years), "the years");
        Check.Equal(2, repriced, "the books repriced");
        Check.Equal(2, seeded, "the script's rows");
    }

    public static async Task Schema_sample(DatabaseServer server, CancellationToken cancellation)
    {
        string database = SchemaCreation.DatabaseName();
        await using PostgresSource source = SchemaCreation.ManagedSource(server, database);
        try
        {
            // README:schema
            var options = new DbContextOptionsBuilder<Library>()
                .UsePostgres(source, postgres => postgres.ManageDatabase()) // the maintenance database is "postgres"
                .Options;
            await using var db = new Library(options);
            bool created = await db.Database.EnsureCreatedAsync(cancellation); // true: the database, then "Books"
            bool again = await db.Database.EnsureCreatedAsync(cancellation); // false: everything exists, no DDL runs
            db.Books.Add(new Book { Title = "Dune", Year = 1965 });
            await db.SaveChangesAsync(cancellation); // "Id" is an identity column
            bool deleted = await db.Database.EnsureDeletedAsync(cancellation); // true: the database is dropped
            bool gone = await db.Database.EnsureDeletedAsync(cancellation); // false: nothing to drop
            // README:end

            Check.Equal((true, false, true, false), (created, again, deleted, gone), "the four results");
            Check.True(
                !await SchemaCreation.DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database is dropped"
            );
        }
        finally
        {
            await SchemaCreation.DropDatabaseAsync(server, database).ConfigureAwait(false);
        }
    }
}
#endif
