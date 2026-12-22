#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Saves and finds through DbContext against each provider; each row creates its tables in its own scope.
public static class Saving
{
    private static string NoteTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"Note\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Topic\" text NOT NULL, "
                + "\"Created\" timestamptz NOT NULL DEFAULT now())",
            "CREATE TABLE `Note` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, `Topic` longtext NOT NULL, "
                + "`Created` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)))",
            "CREATE TABLE [Note] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL, "
                + "[Topic] nvarchar(max) NOT NULL, [Created] datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME())"
        );

    public static async Task Insert_reads_back_keys_and_defaults(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(NoteTable(scope), cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        Note[] notes = [new() { Body = "a" }, new() { Body = "b" }, new() { Body = "c" }];
        context.Note.AddRange(notes);
        Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows saved");
        DateTime now = await ScalarAsync(
                scope,
                scope.Ddl("SELECT now()", "SELECT UTC_TIMESTAMP(6)", "SELECT SYSUTCDATETIME()"),
                r => r.GetDateTime(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(notes.All(n => n.Id > 0), "every generated key is read back");
        Check.Equal(3, notes.Select(n => n.Id).Distinct().Count(), "the keys are distinct");
        Check.True(
            notes.All(n => (now - n.Created).Duration() < TimeSpan.FromMinutes(1)),
            "Created is read back from the default"
        );

        var set = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dated = new Note { Body = "d", Created = set };
        context.Note.Add(dated);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(set, dated.Created, "a set Created is kept");
        DateTime stored = await ScalarAsync(
                scope,
                $"SELECT {Q(scope, "Created")} FROM {Q(scope, "Note")} WHERE {Q(scope, "Id")} = {dated.Id}",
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
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Tag\" (\"Id\" uuid PRIMARY KEY, \"Name\" text NOT NULL)",
                    "CREATE TABLE `Tag` (`Id` char(36) PRIMARY KEY, `Name` longtext NOT NULL)",
                    "CREATE TABLE [Tag] ([Id] uniqueidentifier PRIMARY KEY, [Name] nvarchar(max) NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var tag = new Tag { Name = "t" };
        context.Tag.Add(tag);
        Check.True(tag.Id != Guid.Empty && tag.Id.Version == 7, "Add assigns a version-7 key");
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Guid stored = await ScalarAsync(scope, $"SELECT {Q(scope, "Id")} FROM {Q(scope, "Tag")}", r => r.GetGuid(0), cancellation)
            .ConfigureAwait(false);
        Check.Equal(tag.Id, stored, "the server holds the assigned key");
    }

    public static async Task Generated_on_update_read_back(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Stamp\" (\"Id\" int PRIMARY KEY, \"Label\" text NOT NULL, \"Version\" bigint NOT NULL DEFAULT 1)",
                    "CREATE TABLE `Stamp` (`Id` int PRIMARY KEY, `Label` longtext NOT NULL, `Version` bigint NOT NULL DEFAULT 1)",
                    "CREATE TABLE [Stamp] ([Id] int PRIMARY KEY, [Label] nvarchar(max) NOT NULL, [Version] bigint NOT NULL DEFAULT 1)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        if (scope.By(postgres: true, mysql: false, sqlserver: false))
        {
            await scope
                .ExecuteAsync(
                    "CREATE FUNCTION drt_bump() RETURNS trigger LANGUAGE plpgsql AS "
                        + "'BEGIN NEW.\"Version\" := OLD.\"Version\" + 1; RETURN NEW; END'",
                    cancellation
                )
                .ConfigureAwait(false);
            await scope
                .ExecuteAsync(
                    "CREATE TRIGGER drt_bump BEFORE UPDATE ON \"Stamp\" FOR EACH ROW EXECUTE FUNCTION drt_bump()",
                    cancellation
                )
                .ConfigureAwait(false);
        }
        else
        {
            await scope
                .ExecuteAsync(
                    scope.Ddl(
                        "",
                        "CREATE TRIGGER drt_bump BEFORE UPDATE ON `Stamp` FOR EACH ROW SET NEW.`Version` = OLD.`Version` + 1",
                        "CREATE TRIGGER drt_bump ON [Stamp] AFTER UPDATE AS IF TRIGGER_NESTLEVEL() = 1 "
                            + "UPDATE s SET [Version] = d.[Version] + 1 FROM [Stamp] AS s JOIN deleted AS d ON d.[Id] = s.[Id]"
                    ),
                    cancellation
                )
                .ConfigureAwait(false);
        }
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
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(NoteTable(scope), cancellation).ConfigureAwait(false);
        var log = new CapturingLogger();
        await using var context = new SavingContext(scope.Options<SavingContext>(o => o.UseLogger(log)));

        var note = new Note { Body = "old", Topic = "keep" };
        context.Note.Add(note);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        log.Lines.Clear();
        note.Body = "new";
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);

        string update = scope.Ddl(
            "UPDATE \"Note\" SET \"Body\" = $1 WHERE \"Id\" = $2",
            "UPDATE `Note` SET `Body` = ? WHERE `Id` = ?",
            "UPDATE [Note] SET [Body] = @p0 WHERE [Id] = @p1"
        );
        Check.True(log.Lines.Any(line => line.Contains(update, StringComparison.Ordinal)), "the UPDATE sets only Body");
        string row = await ScalarAsync(
                scope,
                scope.Ddl(
                    $"SELECT \"Body\" || '/' || \"Topic\" FROM \"Note\" WHERE \"Id\" = {note.Id}",
                    $"SELECT CONCAT(`Body`, '/', `Topic`) FROM `Note` WHERE `Id` = {note.Id}",
                    $"SELECT CONCAT([Body], '/', [Topic]) FROM [Note] WHERE [Id] = {note.Id}"
                ),
                r => r.GetString(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("new/keep", row, "the server row");
    }

    public static async Task Delete_then_insert_same_unique_value(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                    "CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(100) NOT NULL UNIQUE)",
                    "CREATE TABLE [Coded] ([Id] int PRIMARY KEY, [Code] nvarchar(100) NOT NULL UNIQUE)"
                ),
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

        int id = await ScalarAsync(
                scope,
                $"SELECT {Q(scope, "Id")} FROM {Q(scope, "Coded")} WHERE {Q(scope, "Code")} = 'x'",
                r => r.GetInt32(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(2, id, "the new row holds the code");
    }

    public static async Task Find_selects_and_tracks(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(NoteTable(scope), cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.WithKeys(
                    "Note",
                    $"INSERT INTO {Q(scope, "Note")} ({Q(scope, "Id")}, {Q(scope, "Body")}, {Q(scope, "Topic")}) VALUES (41, 'sql', 't')"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        Note? found = await context.Note.FindAsync([41], cancellation).ConfigureAwait(false);
        Check.True(found is { Body: "sql", Topic: "t" }, "FindAsync selects the row");
        Check.Equal(EntityState.Unchanged, context.Entry(found!).State, "the found entity is tracked Unchanged");
        Check.True(await context.Note.FindAsync([42], cancellation).ConfigureAwait(false) is null, "a missing key");
    }

    public static async Task Defaults_only_insert(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"DefaultsOnly\" (\"Id\" serial PRIMARY KEY, \"Created\" timestamptz NOT NULL DEFAULT now())",
                    "CREATE TABLE `DefaultsOnly` (`Id` int AUTO_INCREMENT PRIMARY KEY, "
                        + "`Created` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)))",
                    "CREATE TABLE [DefaultsOnly] ([Id] int IDENTITY PRIMARY KEY, [Created] datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME())"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Link\" (\"A\" int, \"B\" int, PRIMARY KEY (\"A\", \"B\"))",
                    "CREATE TABLE `Link` (`A` int, `B` int, PRIMARY KEY (`A`, `B`))",
                    "CREATE TABLE [Link] ([A] int, [B] int, PRIMARY KEY ([A], [B]))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        var log = new CapturingLogger();
        await using var context = new SavingContext(scope.Options<SavingContext>(o => o.UseLogger(log)));

        var defaults = new DefaultsOnly();
        context.DefaultsOnly.Add(defaults);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        string empty = scope.Ddl(
            "INSERT INTO \"DefaultsOnly\" DEFAULT VALUES",
            "INSERT INTO `DefaultsOnly` () VALUES ()",
            "INSERT INTO [DefaultsOnly] OUTPUT INSERTED.[Id], INSERTED.[Created] DEFAULT VALUES"
        );
        Check.True(log.Lines.Any(line => line.Contains(empty, StringComparison.Ordinal)), "an insert that writes no column");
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

    // A14: principals with generated keys and dependents pointing at them save in one go; the dependents take the keys,
    // and every defaulted column left unwritten (a text column among them) holds the database's value afterwards.
    public static async Task Graph_with_generated_keys(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Author\" (\"Id\" serial PRIMARY KEY, \"Name\" text NOT NULL, "
                        + "\"Joined\" timestamptz NOT NULL DEFAULT now())",
                    "CREATE TABLE `Author` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Name` longtext NOT NULL, "
                        + "`Joined` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)))",
                    "CREATE TABLE [Author] ([Id] int IDENTITY PRIMARY KEY, [Name] nvarchar(max) NOT NULL, "
                        + "[Joined] datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME())"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Post\" (\"Id\" serial PRIMARY KEY, \"AuthorId\" int NOT NULL REFERENCES \"Author\" (\"Id\"), "
                        + "\"Title\" text NOT NULL, \"Summary\" text DEFAULT 'none', \"Stars\" int NOT NULL DEFAULT 5)",
                    "CREATE TABLE `Post` (`Id` int AUTO_INCREMENT PRIMARY KEY, `AuthorId` int NOT NULL, "
                        + "`Title` longtext NOT NULL, `Summary` longtext DEFAULT ('none'), `Stars` int NOT NULL DEFAULT 5, "
                        + "FOREIGN KEY (`AuthorId`) REFERENCES `Author` (`Id`))",
                    "CREATE TABLE [Post] ([Id] int IDENTITY PRIMARY KEY, [AuthorId] int NOT NULL REFERENCES [Author] ([Id]), "
                        + "[Title] nvarchar(max) NOT NULL, [Summary] nvarchar(max) DEFAULT 'none', [Stars] int NOT NULL DEFAULT 5)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        Author[] authors =
        [
            .. Enumerable
                .Range(1, 3)
                .Select(a => new Author
                {
                    Name = $"a{a}",
                    Posts = [new Post { Title = $"p{a}a" }, new Post { Title = $"p{a}b", Stars = 2 }],
                }),
        ];
        await using (var context = new SavingContext(scope.Options<SavingContext>()))
        {
            context.Author.AddRange(authors);
            Check.Equal(9, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows saved");
        }

        Post[] posts = [.. authors.SelectMany(a => a.Posts)];
        Check.Equal(3, authors.Select(a => a.Id).Where(id => id > 0).Distinct().Count(), "every author key is generated");
        Check.Equal(6, posts.Select(p => p.Id).Where(id => id > 0).Distinct().Count(), "every post key is generated");
        Check.True(authors.All(a => a.Posts.All(p => p.AuthorId == a.Id)), "each post holds its author's generated key");
        Check.True(authors.All(a => a.Joined != default), "Joined is read back from its default");
        Check.True(posts.All(p => p.Summary == "none"), "the text default is read back");
        Check.Equal("5,2,5,2,5,2", string.Join(",", posts.Select(p => p.Stars)), "Stars: read back where left, kept where set");

        await using (var reader = new SavingContext(scope.Options<SavingContext>()))
        {
            List<Post> stored = await reader
                .Post.AsNoTracking()
                .OrderBy(p => p.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(
                string.Join(";", posts.OrderBy(p => p.Id).Select(p => $"{p.Id}/{p.AuthorId}/{p.Summary}/{p.Stars}")),
                string.Join(";", stored.Select(p => $"{p.Id}/{p.AuthorId}/{p.Summary}/{p.Stars}")),
                "the server rows"
            );
        }
    }

    private static string Q(ServerScope scope, string identifier) =>
        scope.Ddl("\"" + identifier + "\"", "`" + identifier + "`", "[" + identifier + "]");

    private static async Task CheckVersionAsync(ServerScope scope, Stamp stamp, string when, CancellationToken cancellation)
    {
        long version = await ScalarAsync(
                scope,
                $"SELECT {Q(scope, "Version")} FROM {Q(scope, "Stamp")} WHERE {Q(scope, "Id")} = {stamp.Id}",
                r => r.GetInt64(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(version, stamp.Version, $"Version {when}");
    }

    private static async Task<T> ScalarAsync<T>(
        ServerScope scope,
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
