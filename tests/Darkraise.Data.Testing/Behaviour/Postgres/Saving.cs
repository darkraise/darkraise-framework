#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Saves and finds through DbContext against the server; each row creates its tables in its own schema.
public static class Saving
{
    private const string NoteTable =
        "\"Note\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Topic\" text NOT NULL, "
        + "\"Created\" timestamptz NOT NULL DEFAULT now())";

    public static async Task Insert_reads_back_keys_and_defaults(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.{NoteTable}", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        Note[] notes = [new() { Body = "a" }, new() { Body = "b" }, new() { Body = "c" }];
        context.Note.AddRange(notes);
        Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows saved");
        DateTime now = await ScalarAsync(scope, "SELECT now()", r => r.GetDateTime(0), cancellation).ConfigureAwait(false);
        Check.True(notes.All(n => n.Id > 0), "every serial key is read back");
        Check.Equal(3, notes.Select(n => n.Id).Distinct().Count(), "the keys are distinct");
        Check.True(notes.All(n => (now - n.Created).Duration() < TimeSpan.FromMinutes(1)), "Created is read back from now()");

        var set = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dated = new Note { Body = "d", Created = set };
        context.Note.Add(dated);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(set, dated.Created, "a set Created is kept");
        DateTime stored = await ScalarAsync(
                scope,
                $"SELECT \"Created\" FROM \"Note\" WHERE \"Id\" = {dated.Id}",
                r => r.GetDateTime(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(set, stored, "the server holds the set Created");

        Note? found = await context.Note.FindAsync([notes[0].Id], cancellation).ConfigureAwait(false);
        Check.True(ReferenceEquals(notes[0], found), "FindAsync returns the tracked instance");
    }

    public static async Task Guid_key_inserted_as_assigned(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"Tag\" (\"Id\" uuid PRIMARY KEY, \"Name\" text NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var tag = new Tag { Name = "t" };
        context.Tag.Add(tag);
        Check.True(tag.Id != Guid.Empty && tag.Id.Version == 7, "Add assigns a version-7 key");
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Guid stored = await ScalarAsync(scope, "SELECT \"Id\" FROM \"Tag\"", r => r.GetGuid(0), cancellation)
            .ConfigureAwait(false);
        Check.Equal(tag.Id, stored, "the server holds the assigned key");
    }

    public static async Task Generated_on_update_read_back(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {schema}.\"Stamp\" (\"Id\" int PRIMARY KEY, \"Label\" text NOT NULL, "
                    + "\"Version\" bigint NOT NULL DEFAULT 1)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE FUNCTION {schema}.drt_bump() RETURNS trigger LANGUAGE plpgsql AS "
                    + "'BEGIN NEW.\"Version\" := OLD.\"Version\" + 1; RETURN NEW; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TRIGGER drt_bump BEFORE UPDATE ON {schema}.\"Stamp\" FOR EACH ROW EXECUTE FUNCTION {schema}.drt_bump()",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var stamp = new Stamp { Id = 1, Label = "a" };
        context.Stamp.Add(stamp);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await CheckVersionAsync(scope, stamp, "after the insert", cancellation).ConfigureAwait(false);
        for (int update = 1; update <= 2; update++)
        {
            stamp.Label = $"b{update}";
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await CheckVersionAsync(scope, stamp, $"after update {update}", cancellation).ConfigureAwait(false);
        }
        Check.Equal(3L, stamp.Version, "the trigger ran on each update");
    }

    public static async Task Update_sets_only_the_changed_column(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.{NoteTable}", cancellation).ConfigureAwait(false);
        var log = new CapturingLogger();
        await using var context = new SavingContext(Logged(scope, log));

        var note = new Note { Body = "old", Topic = "keep" };
        context.Note.Add(note);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        log.Lines.Clear();
        note.Body = "new";
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Check.True(
            log.Lines.Any(line => line.Contains("UPDATE \"Note\" SET \"Body\" = $1 WHERE \"Id\" = $2", StringComparison.Ordinal)),
            "the UPDATE sets only Body"
        );
        string row = await ScalarAsync(
                scope,
                $"SELECT \"Body\" || '/' || \"Topic\" FROM \"Note\" WHERE \"Id\" = {note.Id}",
                r => r.GetString(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("new/keep", row, "the server row");
    }

    public static async Task Delete_then_insert_same_unique_value(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var first = new Coded { Id = 1, Code = "x" };
        context.Coded.Add(first);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        context.Coded.Remove(first);
        context.Coded.Add(new Coded { Id = 2, Code = "x" });
        Check.Equal(2, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the delete and the insert");

        int id = await ScalarAsync(scope, "SELECT \"Id\" FROM \"Coded\" WHERE \"Code\" = 'x'", r => r.GetInt32(0), cancellation)
            .ConfigureAwait(false);
        Check.Equal(2, id, "the new row holds the code");
    }

    public static async Task Find_selects_and_tracks(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.{NoteTable}", cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync("INSERT INTO \"Note\" (\"Id\", \"Body\", \"Topic\") VALUES (41, 'sql', 't')", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        Note? found = await context.Note.FindAsync([41], cancellation).ConfigureAwait(false);
        Check.True(found is { Body: "sql", Topic: "t" }, "FindAsync selects the row");
        Check.Equal(EntityState.Unchanged, context.Entry(found!).State, "the found entity is tracked Unchanged");
        Check.True(await context.Note.FindAsync([42], cancellation).ConfigureAwait(false) is null, "a missing key");
    }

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
        await using (var context = new SavingContext(scope.Options<SavingContext>()))
        {
            context.Cast.Add(saved);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        }
        Cast updated = await FindCastAsync(scope, saved, "after the insert", cancellation).ConfigureAwait(false);

        await using (var context = new SavingContext(scope.Options<SavingContext>()))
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

    public static async Task Defaults_only_insert(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {schema}.\"DefaultsOnly\" (\"Id\" serial PRIMARY KEY, "
                    + "\"Created\" timestamptz NOT NULL DEFAULT now())",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {schema}.\"Link\" (\"A\" int, \"B\" int, PRIMARY KEY (\"A\", \"B\"))", cancellation)
            .ConfigureAwait(false);
        var log = new CapturingLogger();
        await using var context = new SavingContext(Logged(scope, log));

        var defaults = new DefaultsOnly();
        context.DefaultsOnly.Add(defaults);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.True(log.Lines.Any(line => line.Contains("DEFAULT VALUES", StringComparison.Ordinal)), "INSERT … DEFAULT VALUES");
        Check.True(defaults.Id > 0 && defaults.Created != default, "the key and the default are read back");

        var link = new Link { A = 1, B = 2 };
        context.Link.Add(link);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        log.Lines.Clear();
        context.Link.Update(link);
        Check.Equal(0, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "an all-key update writes nothing");
        Check.Equal(0, log.Lines.Count, "an all-key update sends nothing");
        Check.Equal(EntityState.Unchanged, context.Entry(link).State, "the all-key entity is Unchanged");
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

    private static DbContextOptions<SavingContext> Logged(SchemaScope scope, ISimpleLogger logger) =>
        new DbContextOptionsBuilder<SavingContext>().UsePostgres(scope.Source).UseLogger(logger).Options;

    private static async Task CheckVersionAsync(SchemaScope scope, Stamp stamp, string when, CancellationToken cancellation)
    {
        long version = await ScalarAsync(
                scope,
                $"SELECT \"Version\" FROM \"Stamp\" WHERE \"Id\" = {stamp.Id}",
                r => r.GetInt64(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(version, stamp.Version, $"Version {when}");
    }

    private static async Task<Cast> FindCastAsync(SchemaScope scope, Cast expected, string when, CancellationToken cancellation)
    {
        await using var context = new SavingContext(scope.Options<SavingContext>());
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

    private static async Task<T> ScalarAsync<T>(
        SchemaScope scope,
        string sql,
        Func<RowReader, T> read,
        CancellationToken cancellation
    )
    {
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
                return read(reader);
            }
        }
    }

    private sealed class CapturingLogger : ISimpleLogger
    {
        public List<string> Lines { get; } = [];

        public string CategoryName => "behaviour";

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (IsEnabled(level))
                Lines.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
        }
    }
}
#endif
