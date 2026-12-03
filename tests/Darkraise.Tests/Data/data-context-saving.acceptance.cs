using System.Data;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data;

public sealed class QNote
{
    public int Id { get; set; }

    public string Body { get; set; } = "";

    public int Rank { get; set; }
}

public sealed class QTag
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class QPair
{
    public int A { get; set; }

    public int B { get; set; }

    public string Value { get; set; } = "";
}

public sealed class QStamp
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public long Version { get; set; }
}

public sealed class QDefaulted
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public DateTime Created { get; set; }

    public int Level { get; set; }
}

public sealed class QOnlyKeys
{
    public int A { get; set; }

    public int B { get; set; }
}

public sealed class QDefaultsOnly
{
    public int Id { get; set; }

    public DateTime Created { get; set; }
}

public sealed class QBlob
{
    public int Id { get; set; }

    public byte[] Data { get; set; } = [];
}

public enum QMoodKind
{
    Calm = 1,
    Cross = 2,
}

public sealed class QMood
{
    public int Id { get; set; }

    public QMoodKind Kind { get; set; }

    public DateTime Plain { get; set; }

    public DateTime Zoned { get; set; }

    public DateTime Day { get; set; }
}

public sealed class QCode
{
    public string? Code { get; set; }

    public string Name { get; set; } = "";
}

public sealed class QTouchy
{
    private string? body;

    public int Id { get; set; }

    public string? Body
    {
        get => body;
        set => body = value == "boom" ? throw new InvalidOperationException("QTouchy.Body refuses boom.") : value;
    }
}

public sealed class QText
{
    public int Id { get; set; }

    public string Doc { get; set; } = "";

    public string Ci { get; set; } = "";

    public decimal Amount { get; set; }

    public int Qty { get; set; }

    public string Name { get; set; } = "";

    public int Plain { get; set; }

    public long Wide { get; set; }

    public DateTime Moment { get; set; }
}

public sealed class QQuoted
{
    public int Id { get; set; }

    public string Odd { get; set; } = "";
}

public sealed class QOutsider
{
    public int Id { get; set; }
}

public sealed class QFreshContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<QOutsider> Outsiders => Set<QOutsider>();
}

public sealed class QaContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<QNote> Notes => Set<QNote>();

    public DbSet<QTag> Tags => Set<QTag>();

    public DbSet<QPair> Pairs => Set<QPair>();

    public DbSet<QStamp> Stamps => Set<QStamp>();

    public DbSet<QDefaulted> Defaulted => Set<QDefaulted>();

    public DbSet<QOnlyKeys> OnlyKeys => Set<QOnlyKeys>();

    public DbSet<QDefaultsOnly> Defaults => Set<QDefaultsOnly>();

    public DbSet<QBlob> Blobs => Set<QBlob>();

    public DbSet<QMood> Moods => Set<QMood>();

    public DbSet<QCode> Codes => Set<QCode>();

    public DbSet<QTouchy> Touchies => Set<QTouchy>();

    public DbSet<QText> Texts => Set<QText>();

    public DbSet<QQuoted> Quoted => Set<QQuoted>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QNote>(note => note.Property(n => n.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<QTag>(tag => tag.Property(t => t.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<QPair>(pair => pair.HasKey(p => new { p.A, p.B }));
        modelBuilder.Entity<QStamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
        });
        modelBuilder.Entity<QDefaulted>(defaulted =>
        {
            defaulted.Property(d => d.Created).HasDefaultValueSql("now()");
            defaulted.Property(d => d.Level).HasDefaultValueSql("5");
        });
        modelBuilder.Entity<QOnlyKeys>(keys => keys.HasKey(k => new { k.A, k.B }));
        modelBuilder.Entity<QDefaultsOnly>(only => only.Property(d => d.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<QBlob>(blob => blob.Property(b => b.Id).ValueGeneratedNever());
        modelBuilder.Entity<QMood>(mood =>
        {
            mood.Property(m => m.Id).ValueGeneratedNever();
            mood.Property(m => m.Kind).HasConversion<string>();
            mood.Property(m => m.Plain).HasColumnType("timestamp without time zone");
            mood.Property(m => m.Zoned).HasColumnType("timestamp with time zone");
            mood.Property(m => m.Day).HasColumnType("date");
        });
        modelBuilder.Entity<QCode>(code => code.HasKey(c => c.Code!));
        modelBuilder.Entity<QTouchy>(touchy =>
        {
            touchy.Property(t => t.Id).ValueGeneratedOnAdd();
            touchy.Property(t => t.Body).HasDefaultValueSql("'x'");
        });
        modelBuilder.Entity<QText>(text =>
        {
            text.Property(t => t.Id).ValueGeneratedNever();
            text.Property(t => t.Doc).HasColumnType("jsonb");
            text.Property(t => t.Ci).HasColumnType("citext");
            text.Property(t => t.Amount).HasColumnType("numeric(10,2)");
            text.Property(t => t.Qty).HasColumnType("numeric");
            text.Property(t => t.Name).HasColumnType("varchar(50)");
            text.Property(t => t.Plain).HasColumnType("int4");
            text.Property(t => t.Wide).HasColumnType("int8");
            text.Property(t => t.Moment).HasColumnType("timestamptz");
        });
        modelBuilder.Entity<QQuoted>(quoted =>
        {
            quoted.ToTable("we\"ird", "sch");
            quoted.Property(q => q.Id).ValueGeneratedNever();
            quoted.Property(q => q.Odd).HasColumnName("od\"d");
        });
    }
}

// Acceptance tests of the data-context-saving spec, written from its Acceptance section and the README's public
// surface. Expected outcomes are literals. A statement that needs a server is in the behaviour suite
// (tests/Darkraise.Data.Testing/Behaviour/Postgres/data-context-saving.acceptance.cs); here each failure path runs
// against the scripted fake driver.
public sealed class DataContextSavingAcceptance
{
    private static readonly DateTime Moment = new(2026, 12, 3, 1, 2, 3, DateTimeKind.Utc);

    private static QaContext Ctx(ScriptedSource source, Action<DbContextOptionsBuilder<QaContext>>? more = null)
    {
        DbContextOptionsBuilder<QaContext> builder = new DbContextOptionsBuilder<QaContext>().UseProvider(
            new ScriptedProvider(source)
        );
        more?.Invoke(builder);
        return new QaContext(builder.Options);
    }

    private static StatementResult Done(long affected = 1) => new(affected);

    private static StatementResult Row(params object?[] values) => new(1, [values]);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static IEnumerable<string> AllSql(ScriptedSource source) => source.Sent.SelectMany(trip => trip);

    private sealed class CapLog : ISimpleLogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public string CategoryName { get; init; } = "qa";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Entries)
                Entries.Add((level, message, exception));
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

        public string[] Lines(LogLevel level)
        {
            lock (Entries)
                return [.. Entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];
        }

        public string[] Everything()
        {
            lock (Entries)
                return [.. Entries.Select(entry => entry.Message + "\n" + entry.Exception)];
        }
    }

    // ------------------------------------------------------------------ A2

    [Fact]
    public async Task a2_guid_key_is_a_version_7_guid_as_soon_as_Add_returns_and_is_inserted_as_assigned()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source);
        var tag = new QTag { Name = "t" };

        db.Tags.Add(tag);

        Assert.NotEqual(Guid.Empty, tag.Id);
        Assert.Equal(7, tag.Id.Version);
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);

        Assert.Equal(1, await db.SaveChangesAsync());
        Assert.Equal(["INSERT INTO \"Tags\" (\"Id\", \"Name\") VALUES ($1, $2)"], source.Sent[0]);
        Assert.Equal([(ScalarKind.Guid, (object?)tag.Id), (ScalarKind.String, "t")], source.Parameters[0]);
    }

    // ------------------------------------------------------------------ A4

    [Fact]
    public async Task a4_an_update_sets_exactly_the_changed_column_and_an_unchanged_entity_sends_nothing()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source);
        var note = new QNote
        {
            Id = 5,
            Body = "a",
            Rank = 1,
        };
        db.Notes.Attach(note);
        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);

        note.Body = "changed";

        Assert.Equal(EntityState.Modified, db.Entry(note).State);
        Assert.Equal(1, await db.SaveChangesAsync());
        Assert.Equal(["UPDATE \"Notes\" SET \"Body\" = $1 WHERE \"Id\" = $2"], source.Sent[0]);
        Assert.Equal([(ScalarKind.String, (object?)"changed"), (ScalarKind.Int32, 5)], source.Parameters[0]);
        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);

        var quiet = new ScriptedSource();
        await using QaContext idle = Ctx(quiet);
        idle.Notes.Attach(new QNote { Id = 9, Body = "same" });
        Assert.Equal(0, await idle.SaveChangesAsync());
        Assert.Equal(0, quiet.RoundTrips);
        Assert.Equal(0, quiet.Rented);
    }

    // ------------------------------------------------------------------ A5

    private static readonly string[] Operations =
    [
        "Add",
        "Attach",
        "Update",
        "Remove",
        "State=Added",
        "State=Unchanged",
        "State=Modified",
        "State=Deleted",
        "State=Detached",
    ];

    private static readonly string[] Starts = ["Detached", "Added", "Unchanged", "Modified", "Deleted"];

    // A Added, U Unchanged, M Modified with every property marked, D Deleted, X Detached; "!" marks a dagger cell.
    private static readonly string[][] StateTable =
    [
        ["A", "A", "A", "A", "M"],
        ["U", "U!", "U", "U", "U"],
        ["M", "A", "M", "M", "M"],
        ["D!", "X", "D", "D", "D"],
        ["A", "A", "A", "A", "A"],
        ["U!", "U!", "U", "U", "U"],
        ["M!", "M!", "M", "M", "M"],
        ["D!", "X", "D", "D", "D"],
        ["X", "X", "X", "X", "X"],
    ];

    private static EntityEntry Entry(QaContext db, object entity) =>
        entity is QNote note ? db.Entry(note) : db.Entry((QTag)entity);

    private static EntityEntry Apply(QaContext db, string operation, object entity)
    {
        if (entity is QNote note)
        {
            return operation switch
            {
                "Add" => db.Notes.Add(note),
                "Attach" => db.Notes.Attach(note),
                "Update" => db.Notes.Update(note),
                "Remove" => db.Notes.Remove(note),
                _ => throw new ArgumentOutOfRangeException(nameof(operation)),
            };
        }
        var tag = (QTag)entity;
        return operation switch
        {
            "Add" => db.Tags.Add(tag),
            "Attach" => db.Tags.Attach(tag),
            "Update" => db.Tags.Update(tag),
            "Remove" => db.Tags.Remove(tag),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }

    private static void Touch(object entity)
    {
        if (entity is QNote note)
            note.Body += "!";
        else
            ((QTag)entity).Name += "!";
    }

    private static void ReachStart(QaContext db, object entity, string start)
    {
        switch (start)
        {
            case "Detached":
                break;
            case "Added":
                Apply(db, "Add", entity);
                break;
            case "Unchanged":
                Apply(db, "Attach", entity);
                break;
            case "Modified":
                Apply(db, "Attach", entity);
                Touch(entity);
                Assert.Equal(EntityState.Modified, Entry(db, entity).State);
                break;
            case "Deleted":
                Apply(db, "Attach", entity);
                Apply(db, "Remove", entity);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(start));
        }
        Assert.Equal(Enum.Parse<EntityState>(start), Entry(db, entity).State);
    }

    private static EntityState Parse(string code) =>
        code[0] switch
        {
            'A' => EntityState.Added,
            'U' => EntityState.Unchanged,
            'M' => EntityState.Modified,
            'D' => EntityState.Deleted,
            _ => EntityState.Detached,
        };

    private static async Task CheckCellAsync(bool guidKey, bool keyDefault, string start, int operation)
    {
        string cell = StateTable[operation][Array.IndexOf(Starts, start)];
        string op = Operations[operation];
        string label = $"{(guidKey ? "Guid" : "int")} key {(keyDefault ? "default" : "set")}: {op} from {start}";
        var source = new ScriptedSource(ScriptStep.Rows(Done()), ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source);
        object entity = guidKey
            ? new QTag { Id = keyDefault ? Guid.Empty : Guid.CreateVersion7(), Name = "n" }
            : new QNote
            {
                Id = keyDefault ? 0 : 5,
                Body = "b",
                Rank = 2,
            };
        ReachStart(db, entity, start);
        EntityState before = Entry(db, entity).State;

        bool defaultNow = keyDefault && (guidKey ? start == "Detached" : start is "Detached" or "Added");
        bool dagger = cell.EndsWith('!');
        EntityState expected = Parse(cell);
        if (defaultNow && start == "Detached" && op is "Attach" or "Update")
            expected = EntityState.Added;

        Action act = () =>
        {
            if (op.StartsWith("State=", StringComparison.Ordinal))
                Entry(db, entity).State = Enum.Parse<EntityState>(op["State=".Length..]);
            else
                Apply(db, op, entity);
        };

        if (defaultNow && dagger)
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(act);
            Assert.True(error.Message.Contains("Id", StringComparison.Ordinal), label + ": the message names the key");
            Assert.True(before == Entry(db, entity).State, label + ": a refused cell changes nothing");
            return;
        }

        act();
        Assert.True(expected == Entry(db, entity).State, $"{label}: expected {expected}, was {Entry(db, entity).State}");
        if (guidKey && keyDefault && start == "Detached" && expected == EntityState.Added)
            Assert.Equal(7, ((QTag)entity).Id.Version);

        if (expected == EntityState.Unchanged)
        {
            Assert.True(0 == await db.SaveChangesAsync(), label + ": an Unchanged entry holds a fresh snapshot");
            Assert.True(0 == source.RoundTrips, label + ": nothing is sent for an Unchanged entry");
        }
        else if (expected == EntityState.Modified)
        {
            Assert.True(1 == await db.SaveChangesAsync(), label + ": a Modified entry writes one row");
            string sql = Assert.Single(Assert.Single(source.Sent));
            Assert.True(
                guidKey
                    ? sql == "UPDATE \"Tags\" SET \"Name\" = $1 WHERE \"Id\" = $2"
                    : sql == "UPDATE \"Notes\" SET \"Body\" = $1, \"Rank\" = $2 WHERE \"Id\" = $3",
                label + ": every property is marked, not only the touched one: " + sql
            );
        }
    }

    [Fact]
    public async Task a5_every_cell_of_the_state_table_holds_for_an_int_key_and_a_guid_key()
    {
        foreach (bool guidKey in new[] { false, true })
        {
            foreach (string start in Starts)
            {
                for (int operation = 0; operation < Operations.Length; operation++)
                {
                    await CheckCellAsync(guidKey, keyDefault: false, start, operation);
                    if (start is "Detached" or "Added")
                        await CheckCellAsync(guidKey, keyDefault: true, start, operation);
                }
            }
        }
    }

    [Fact]
    public async Task a5_entry_of_an_untracked_entity_is_detached_and_tracks_nothing()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        var first = new QNote { Id = 3, Body = "a" };

        Assert.Equal(EntityState.Detached, db.Entry(first).State);
        db.Notes.Attach(new QNote { Id = 3, Body = "other" });

        Assert.Equal(EntityState.Detached, db.Entry(first).State);
        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal(0, source.RoundTrips);
    }

    // Takes every step the context did not use (an unused ROLLBACK answer), so the next script starts at the head.
    private static async Task DrainAsync(ScriptedSource source)
    {
        while (source.Remaining > 0)
        {
            await using DatabaseConnection connection = await source.OpenConnectionAsync();
            await connection.CreateCommand("ROLLBACK").ExecuteAsync();
        }
    }

    // ------------------------------------------------------------------ A6

    [Fact]
    public async Task a6_a_second_instance_with_a_tracked_key_throws_and_changes_nothing()
    {
        foreach (bool sensitive in new[] { false, true })
        {
            foreach (string operation in new[] { "Add", "Attach", "Update" })
            {
                var source = new ScriptedSource();
                await using QaContext db = Ctx(source, builder => builder.EnableSensitiveDataLogging(sensitive));
                var first = new QNote { Id = 424242, Body = "first" };
                var second = new QNote { Id = 424242, Body = "second" };
                db.Notes.Attach(first);

                InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Apply(db, operation, second));

                Assert.Contains("QNote", error.Message, StringComparison.Ordinal);
                Assert.Contains("Id", error.Message, StringComparison.Ordinal);
                Assert.Equal(sensitive, error.Message.Contains("424242", StringComparison.Ordinal));
                Assert.Equal(EntityState.Unchanged, db.Entry(first).State);
                Assert.Equal(EntityState.Detached, db.Entry(second).State);
                Assert.Equal(0, source.RoundTrips);
            }
        }
    }

    [Fact]
    public void a6_a_null_reference_key_throws_naming_the_type_and_the_key()
    {
        var source = new ScriptedSource();
        using QaContext db = Ctx(source);
        var coded = new QCode { Code = null, Name = "x" };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => db.Codes.Attach(coded));

        Assert.Contains("QCode", error.Message, StringComparison.Ordinal);
        Assert.Contains("Code", error.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, db.Entry(coded).State);
        Assert.Throws<InvalidOperationException>(() => db.Codes.Add(coded));
    }

    [Fact]
    public async Task a6_an_added_entity_rekeyed_to_a_tracked_key_fails_the_next_save_before_any_io_and_a_free_key_is_found()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("23505", null)));
        await using QaContext db = Ctx(source);
        var existing = new QNote { Id = 7, Body = "e" };
        db.Notes.Attach(existing);
        var added = new QNote { Body = "x" };
        db.Notes.Add(added);

        added.Id = 7;
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        Assert.Contains("QNote", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
        Assert.Equal(EntityState.Added, db.Entry(added).State);

        added.Id = 99;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(1, source.RoundTrips);

        Assert.Same(added, await db.Notes.FindAsync(99));
        Assert.Equal(1, source.RoundTrips);
    }

    // ------------------------------------------------------------------ A7

    [Fact]
    public async Task a7_find_returns_a_tracked_instance_in_any_state_with_no_io()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        var added = new QNote { Id = 11 };
        var unchanged = new QNote { Id = 12 };
        var modified = new QNote { Id = 13 };
        var deleted = new QNote { Id = 14 };
        db.Notes.Add(added);
        db.Notes.Attach(unchanged);
        db.Notes.Attach(modified);
        modified.Body = "changed";
        db.Notes.Attach(deleted);
        db.Notes.Remove(deleted);

        Assert.Same(added, await db.Notes.FindAsync(11));
        Assert.Same(unchanged, await db.Notes.FindAsync(12));
        Assert.Same(modified, await db.Notes.FindAsync(13));
        Assert.Same(deleted, await db.Notes.FindAsync(14));
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task a7_find_selects_by_key_tracks_the_row_unchanged_and_returns_null_for_no_row()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Row(5, "x", 3)),
            ScriptStep.Rows(new StatementResult(0)),
            ScriptStep.Rows(Row(1, 2, "v"))
        );
        await using QaContext db = Ctx(source);

        QNote? found = await db.Notes.FindAsync(5);

        Assert.NotNull(found);
        Assert.Equal((5, "x", 3), (found.Id, found.Body, found.Rank));
        Assert.Equal(EntityState.Unchanged, db.Entry(found).State);
        string sql = Assert.Single(Assert.Single(source.Sent));
        Assert.StartsWith("SELECT ", sql, StringComparison.Ordinal);
        Assert.EndsWith(" FROM \"Notes\" WHERE \"Id\" = $1", sql, StringComparison.Ordinal);
        Assert.Equal([(ScalarKind.Int32, (object?)5)], source.Parameters[0]);
        Assert.Same(found, await db.Notes.FindAsync(5));
        Assert.Equal(1, source.RoundTrips);

        Assert.Null(await db.Notes.FindAsync(6));
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(0, source.InUse);

        QPair? pair = await db.Pairs.FindAsync(1, 2);
        Assert.NotNull(pair);
        Assert.Equal([(ScalarKind.Int32, (object?)1), (ScalarKind.Int32, 2)], source.Parameters[2]);
        Assert.EndsWith("WHERE \"A\" = $1 AND \"B\" = $2", Assert.Single(source.Sent[2]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task a7_a_wrong_count_or_type_of_key_values_throws_argument_exception_before_any_io()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);

        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await db.Pairs.FindAsync(1));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await db.Pairs.FindAsync(1, 2, 3));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await db.Notes.FindAsync("five"));
        await Assert.ThrowsAnyAsync<ArgumentException>(async () => await db.Notes.FindAsync(5L));

        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
    }

    // ------------------------------------------------------------------ A8

    private static QPair[] AddPairs(QaContext db, int count)
    {
        QPair[] pairs =
        [
            .. Enumerable
                .Range(0, count)
                .Select(i => new QPair
                {
                    A = i,
                    B = 0,
                    Value = "v",
                }),
        ];
        db.Pairs.AddRange(pairs);
        return pairs;
    }

    [Fact]
    public async Task a8_one_statement_is_one_command_and_two_to_a_thousand_take_two_round_trips()
    {
        var one = new ScriptedSource(ScriptStep.Rows(Done()));
        await using (QaContext db = Ctx(one))
        {
            AddPairs(db, 1);
            Assert.Equal(1, await db.SaveChangesAsync());
        }
        Assert.Equal(1, one.RoundTrips);
        Assert.Single(one.Sent[0]);
        Assert.StartsWith("INSERT INTO \"Pairs\"", one.Sent[0][0], StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN", AllSql(one));

        foreach (int count in new[] { 2, 3, 1000 })
        {
            var source = new ScriptedSource(ScriptStep.Rows([.. Enumerable.Repeat(Done(), count)]), ScriptStep.Ok());
            await using QaContext db = Ctx(source);
            AddPairs(db, count);

            Assert.Equal(count, await db.SaveChangesAsync());

            Assert.Equal(2, source.RoundTrips);
            Assert.Equal("BEGIN", source.Sent[0][0]);
            Assert.Equal(count + 1, source.Sent[0].Count);
            Assert.Equal(["COMMIT"], source.Sent[1]);
        }
    }

    [Fact]
    public async Task a8_a_save_of_1001_statements_sends_two_batches_in_one_transaction()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows([.. Enumerable.Repeat(Done(), 1000)]),
            ScriptStep.Rows(Done()),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source);
        AddPairs(db, 1001);

        Assert.Equal(1001, await db.SaveChangesAsync());

        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(1001, source.Sent[0].Count);
        Assert.Equal("BEGIN", source.Sent[0][0]);
        Assert.Single(source.Sent[1]);
        Assert.Equal(["COMMIT"], source.Sent[2]);
        Assert.Equal(1, AllSql(source).Count(sql => sql == "BEGIN"));
    }

    [Fact]
    public async Task a8_a_unique_violation_in_the_second_batch_names_the_failing_statements_entry()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows([.. Enumerable.Repeat(Done(), 1000)]),
            ScriptStep.Fail(Errors.Server("23505", 0, constraint: "UQ_pairs")),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source);
        QPair[] pairs = AddPairs(db, 1001);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        EntityEntry entry = Assert.Single(error.Entries);
        Assert.Same(pairs[1000], entry.Entity);
        Assert.IsType<DatabaseServerException>(error.InnerException);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.DoesNotContain("COMMIT", AllSql(source));
    }

    [Fact]
    public async Task a8_twenty_rows_of_one_mebibyte_are_sent_in_more_than_one_batch_of_one_transaction()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        db.Blobs.AddRange([.. Enumerable.Range(1, 20).Select(i => new QBlob { Id = i, Data = new byte[1024 * 1024] })]);
        List<int> sizes = [];

        while (sizes.Sum() < 20)
        {
            int start = source.Sent.Count;
            foreach (int known in sizes)
                source.Enqueue(ScriptStep.Rows([.. Enumerable.Repeat(Done(), known)]));
            source.Enqueue(ScriptStep.Fail(Errors.Server("XX000", null)), ScriptStep.Ok());
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            await DrainAsync(source);
            int statements = source.Sent[start + sizes.Count].Count;
            sizes.Add(sizes.Count == 0 ? statements - 1 : statements);
        }

        foreach (int size in sizes)
            source.Enqueue(ScriptStep.Rows([.. Enumerable.Repeat(Done(), size)]));
        source.Enqueue(ScriptStep.Ok());
        int begins = AllSql(source).Count(sql => sql == "BEGIN");
        Assert.Equal(20, await db.SaveChangesAsync());

        Assert.True(sizes.Count > 1, $"20 MiB went in {sizes.Count} batch(es)");
        Assert.All(sizes, size => Assert.InRange(size, 1, 8));
        Assert.Equal(begins + 1, AllSql(source).Count(sql => sql == "BEGIN"));
        Assert.Equal(["COMMIT"], source.Sent[^1]);
    }

    [Fact]
    public async Task a8_inside_a_user_transaction_a_save_sends_neither_begin_nor_commit()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done(), Done()), ScriptStep.Ok());
        await using QaContext db = Ctx(source);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        AddPairs(db, 2);

        Assert.Equal(2, await db.SaveChangesAsync());

        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(1, AllSql(source).Count(sql => sql == "BEGIN"));
        Assert.DoesNotContain("COMMIT", AllSql(source));

        await transaction.CommitAsync();
        Assert.Equal(1, AllSql(source).Count(sql => sql == "COMMIT"));
    }

    // ------------------------------------------------------------------ A9

    [Fact]
    public async Task a9_deletes_go_before_updates_before_inserts_each_in_tracking_order()
    {
        var source = new ScriptedSource(ScriptStep.Rows([.. Enumerable.Repeat(Done(), 6)]), ScriptStep.Ok());
        await using QaContext db = Ctx(source);
        QPair Pair(int a) =>
            new()
            {
                A = a,
                B = 0,
                Value = "v",
            };
        db.Pairs.Add(Pair(6));
        QPair update4 = db.Pairs.Attach(Pair(4)).Entity;
        update4.Value = "changed";
        db.Pairs.Remove(db.Pairs.Attach(Pair(2)).Entity);
        db.Pairs.Add(Pair(5));
        QPair update3 = db.Pairs.Attach(Pair(3)).Entity;
        update3.Value = "changed";
        db.Pairs.Remove(db.Pairs.Attach(Pair(1)).Entity);

        Assert.Equal(6, await db.SaveChangesAsync());

        string[] statements = [.. source.Sent[0].Skip(1)];
        Assert.Equal(["DELETE", "DELETE", "UPDATE", "UPDATE", "INSERT", "INSERT"], statements.Select(s => s.Split(' ')[0]));
        Assert.Equal([2, 1, 4, 3, 6, 5], source.Parameters.Select((p, i) => (int)p[i is 2 or 3 ? 1 : 0].Value!));
    }

    // ------------------------------------------------------------------ A10

    [Fact]
    public async Task a10_an_update_or_delete_that_affects_no_row_throws_a_concurrency_failure_and_commits_nothing()
    {
        foreach (long affected in new long[] { 0, 2 })
        {
            foreach (bool delete in new[] { false, true })
            {
                var source = new ScriptedSource(ScriptStep.Rows(Done(), Done(affected), Done()), ScriptStep.Ok());
                await using QaContext db = Ctx(source);
                QPair[] pairs =
                [
                    .. Enumerable
                        .Range(0, 3)
                        .Select(i => new QPair
                        {
                            A = i,
                            B = 0,
                            Value = "v",
                        }),
                ];
                foreach (QPair pair in pairs)
                {
                    db.Pairs.Attach(pair);
                    if (delete)
                        db.Pairs.Remove(pair);
                    else
                        pair.Value = "changed";
                }

                DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                    db.SaveChangesAsync()
                );

                EntityEntry entry = Assert.Single(error.Entries);
                Assert.Same(pairs[1], entry.Entity);
                Assert.Equal(["ROLLBACK"], source.Sent[^1]);
                Assert.DoesNotContain("COMMIT", AllSql(source));
                Assert.Equal(0, source.InUse);
            }
        }
    }

    // ------------------------------------------------------------------ A11

    [Fact]
    public async Task a11_a_server_error_in_statement_i_names_the_entry_of_statement_i()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Server("23505", 1, constraint: "UQ_pairs"), completedStatements: 1),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source);
        QPair[] pairs = AddPairs(db, 3);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Same(pairs[1], Assert.Single(error.Entries).Entity);
        var server = Assert.IsType<DatabaseServerException>(error.InnerException);
        Assert.Equal("23505", server.SqlState);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.DoesNotContain("COMMIT", AllSql(source));
    }

    // ------------------------------------------------------------------ A12

    [Theory]
    [InlineData("zero-row update")]
    [InlineData("unique violation")]
    [InlineData("broken connection")]
    [InlineData("cancelled token")]
    [InlineData("failed commit")]
    [InlineData("broken at commit")]
    public async Task a12_a_failed_save_leaves_every_entry_as_it_was_and_the_same_save_can_run_again(string cause)
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        using var cancel = new CancellationTokenSource();
        var pair = new QPair
        {
            A = 1,
            B = 1,
            Value = "gone",
        };
        db.Pairs.Attach(pair);
        db.Pairs.Remove(pair);
        var note = new QNote { Id = 5, Body = "old" };
        db.Notes.Attach(note);
        note.Body = "new";
        var first = new QTag { Name = "t1" };
        var second = new QTag { Name = "t2" };
        db.Tags.AddRange(first, second);
        var inserted = new QNote { Body = "inserted" };
        db.Notes.Add(inserted);
        Guid[] keys = [first.Id, second.Id];
        StatementResult[] all = [Done(), Done(), Done(), Done(), Row(77)];

        switch (cause)
        {
            case "zero-row update":
                source.Enqueue(ScriptStep.Rows(Done(), Done(0), Done(), Done(), Row(77)), ScriptStep.Ok());
                break;
            case "unique violation":
                source.Enqueue(ScriptStep.Fail(Errors.Server("23505", 3), completedStatements: 3), ScriptStep.Ok());
                break;
            case "broken connection":
                source.Enqueue(ScriptStep.Fail(Errors.Broken(), completedStatements: 3));
                break;
            case "cancelled token":
                source.Enqueue(ScriptStep.BlockUntilCancelled(), ScriptStep.Ok());
                cancel.CancelAfter(TimeSpan.FromMilliseconds(100));
                break;
            case "failed commit":
                source.Enqueue(ScriptStep.Rows(all), ScriptStep.Fail(Errors.Server("40001", null)), ScriptStep.Ok());
                break;
            default:
                source.Enqueue(ScriptStep.Rows(all), ScriptStep.Fail(Errors.Broken()));
                break;
        }

        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync(cancel.Token));
        await DrainAsync(source);

        Assert.Equal(EntityState.Deleted, db.Entry(pair).State);
        Assert.Equal(EntityState.Modified, db.Entry(note).State);
        Assert.Equal(EntityState.Added, db.Entry(first).State);
        Assert.Equal(EntityState.Added, db.Entry(second).State);
        Assert.Equal(EntityState.Added, db.Entry(inserted).State);
        Assert.Equal(0, inserted.Id);
        Assert.True(keys.SequenceEqual([first.Id, second.Id]));
        Assert.Equal(0, source.InUse);

        int sentBefore = source.Sent.Count;
        int parametersBefore = source.Parameters.Count;
        source.Enqueue(ScriptStep.Rows(all), ScriptStep.Ok());
        Assert.Equal(5, await db.SaveChangesAsync());

        string[] statements = [.. source.Sent[sentBefore].Where(sql => sql != "BEGIN")];
        Assert.Equal(["DELETE", "UPDATE", "INSERT", "INSERT", "INSERT"], statements.Select(s => s.Split(' ')[0]));
        Assert.Equal("UPDATE \"Notes\" SET \"Body\" = $1 WHERE \"Id\" = $2", statements[1]);
        var written = source.Parameters.Skip(parametersBefore).ToArray();
        Assert.Equal([(ScalarKind.Guid, (object?)keys[0]), (ScalarKind.String, "t1")], written[2]);
        Assert.Equal([(ScalarKind.Guid, (object?)keys[1]), (ScalarKind.String, "t2")], written[3]);
        Assert.Equal(77, inserted.Id);
        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);
    }

    // ------------------------------------------------------------------ A13

    private static async Task<DatabaseException> SaveFailureAsync(
        ScriptStep[] steps,
        int pairs,
        Func<ScriptedSource, QaContext, Task>? arrange = null
    )
    {
        var source = new ScriptedSource(steps);
        await using QaContext db = Ctx(source);
        if (arrange is not null)
            await arrange(source, db);
        AddPairs(db, pairs);
        return await Assert.ThrowsAnyAsync<DatabaseException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task a13_a_connection_that_breaks_before_the_commit_is_written_is_transient_and_not_unknown()
    {
        DatabaseException broken = await SaveFailureAsync([ScriptStep.Fail(Errors.Broken(), 1)], 2);
        Assert.IsType<DbUpdateException>(broken);
        Assert.True(broken.IsTransient);
        Assert.False(broken.OutcomeUnknown);

        DatabaseException protocol = await SaveFailureAsync([ScriptStep.Fail(Errors.Protocol(), 1)], 2);
        Assert.False(protocol.IsTransient);
        Assert.False(protocol.OutcomeUnknown);

        DatabaseException shutdown = await SaveFailureAsync(
            [ScriptStep.Fail(Errors.Server("57P01", 1, severity: "FATAL"), 1)],
            2
        );
        Assert.True(shutdown.IsTransient);
        Assert.False(shutdown.OutcomeUnknown);
    }

    [Fact]
    public async Task a13_a_commit_answered_with_an_error_is_not_unknown_and_keeps_the_drivers_transience()
    {
        DatabaseException serialization = await SaveFailureAsync(
            [ScriptStep.Rows(Done(), Done()), ScriptStep.Fail(Errors.Server("40001", null))],
            2
        );
        Assert.True(serialization.IsTransient);
        Assert.False(serialization.OutcomeUnknown);

        DatabaseException other = await SaveFailureAsync(
            [ScriptStep.Rows(Done(), Done()), ScriptStep.Fail(Errors.Server("XX000", null))],
            2
        );
        Assert.False(other.IsTransient);
        Assert.False(other.OutcomeUnknown);
    }

    [Fact]
    public async Task a13_a_commit_that_breaks_once_written_and_a_lone_statement_that_breaks_are_unknown_and_not_transient()
    {
        DatabaseException commit = await SaveFailureAsync([ScriptStep.Rows(Done(), Done()), ScriptStep.Fail(Errors.Broken())], 2);
        Assert.False(commit.IsTransient);
        Assert.True(commit.OutcomeUnknown);

        DatabaseException lone = await SaveFailureAsync([ScriptStep.Fail(Errors.Broken())], 1);
        Assert.False(lone.IsTransient);
        Assert.True(lone.OutcomeUnknown);
    }

    [Fact]
    public async Task a13_a_failure_renting_the_connection_keeps_the_drivers_flags()
    {
        DatabaseException transient = await SaveFailureAsync(
            [],
            1,
            (source, _) =>
            {
                source.RentFailure = Errors.Transient();
                return Task.CompletedTask;
            }
        );
        Assert.True(transient.IsTransient);
        Assert.False(transient.OutcomeUnknown);

        DatabaseException refused = await SaveFailureAsync(
            [],
            2,
            (source, _) =>
            {
                source.RentFailure = new DatabaseConnectionException(
                    "refused for good",
                    isTransient: false,
                    outcomeUnknown: false
                );
                return Task.CompletedTask;
            }
        );
        Assert.False(refused.IsTransient);
        Assert.False(refused.OutcomeUnknown);
    }

    [Fact]
    public async Task a13_inside_a_user_transaction_a_break_before_the_users_commit_is_transient_and_not_unknown()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Broken(), 1));
        await using QaContext db = Ctx(source);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        AddPairs(db, 2);

        DatabaseException error = await Assert.ThrowsAnyAsync<DatabaseException>(() => db.SaveChangesAsync());

        Assert.IsType<DbUpdateException>(error);
        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
    }

    [Fact]
    public async Task a13_a_find_whose_connection_breaks_throws_a_connection_exception_with_the_drivers_inside()
    {
        DatabaseConnectionException driver = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(driver));
        await using QaContext db = Ctx(source);

        DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await db.Notes.FindAsync(5)
        );

        Assert.True(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Same(driver, error.InnerException);
        Assert.Equal(0, source.InUse);
    }

    // ------------------------------------------------------------------ A14

    private static void Retry(DbContextOptionsBuilder<QaContext> builder, int count = 3) =>
        builder.EnableRetryOnFailure(count, TimeSpan.FromMilliseconds(5));

    [Fact]
    public async Task a14_a_save_that_fails_transiently_twice_then_succeeds_writes_its_rows_once()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Row(41))
        );
        await using QaContext db = Ctx(source, builder => Retry(builder));
        var note = new QNote { Body = "b" };
        db.Notes.Add(note);

        Assert.Equal(1, await db.SaveChangesAsync());

        Assert.Equal(3, source.RoundTrips);
        Assert.Equal(0, source.Remaining);
        Assert.Equal(41, note.Id);
        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a14_four_transient_failures_make_four_attempts_and_no_fifth()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Row(1))
        );
        await using QaContext db = Ctx(source, builder => Retry(builder));
        db.Notes.Add(new QNote());

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(1, source.Remaining);
    }

    [Fact]
    public async Task a14_unknown_outcome_non_transient_and_cancellation_are_thrown_after_one_attempt()
    {
        ScriptStep[] failures =
        [
            ScriptStep.Fail(Errors.Broken()),
            ScriptStep.Fail(new DatabaseConnectionException("unknown and transient", isTransient: true, outcomeUnknown: true)),
            ScriptStep.Fail(Errors.Server("23505", null)),
            ScriptStep.Throw(new OperationCanceledException()),
        ];
        foreach (ScriptStep failure in failures)
        {
            var source = new ScriptedSource(failure, ScriptStep.Rows(Row(1)));
            await using QaContext db = Ctx(source, builder => Retry(builder));
            db.Notes.Add(new QNote());

            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());

            Assert.Equal(1, source.RoundTrips);
            Assert.Equal(1, source.Remaining);
        }
    }

    [Fact]
    public async Task a14_a_token_cancelled_during_a_retry_delay_ends_the_wait()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Row(1)));
        await using QaContext db = Ctx(source, builder => builder.EnableRetryOnFailure(3, TimeSpan.FromSeconds(30)));
        db.Notes.Add(new QNote());
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancel.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"the wait ended after {clock.Elapsed}");
        Assert.Equal(1, source.RoundTrips);
    }

    [Fact]
    public async Task a14_a_find_that_fails_transiently_once_then_returns_its_row()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Row(5, "x", 3)));
        await using QaContext db = Ctx(source, builder => Retry(builder));

        QNote? found = await db.Notes.FindAsync(5);

        Assert.Equal("x", found?.Body);
        Assert.Equal(2, source.RoundTrips);
    }

    [Fact]
    public async Task a14_without_retries_nothing_is_retried_and_execute_runs_the_delegate_once()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Row(1)));
        await using QaContext db = Ctx(source);
        db.Notes.Add(new QNote());

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(1, source.RoundTrips);

        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();
        DatabaseConnectionException failure = Errors.Transient();
        int runs = 0;
        async Task Fails()
        {
            runs++;
            await Task.Yield();
            throw failure;
        }
        Assert.Same(failure, await Assert.ThrowsAsync<DatabaseConnectionException>(() => strategy.ExecuteAsync(Fails)));
        Assert.Same(
            failure,
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                strategy.ExecuteAsync(_ => Fails(), CancellationToken.None)
            )
        );
        Assert.Equal(2, runs);
        Assert.Equal(
            7,
            await strategy.ExecuteAsync(
                async token =>
                {
                    await Task.Yield();
                    return 7;
                },
                CancellationToken.None
            )
        );
    }

    // ------------------------------------------------------------------ A30

    [Fact]
    public async Task a30_the_last_retrys_failure_is_thrown_unchanged_with_or_without_retries()
    {
        DatabaseConnectionException last = Errors.Transient("the last attempt");
        var retrying = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(last)
        );
        await using QaContext withRetries = Ctx(retrying, builder => Retry(builder, 2));
        withRetries.Notes.Add(new QNote());

        DbUpdateException thrown = await Assert.ThrowsAsync<DbUpdateException>(() => withRetries.SaveChangesAsync());

        Assert.Equal(3, retrying.RoundTrips);
        Assert.Same(last, thrown.InnerException);
        Assert.True(thrown.IsTransient);

        var plain = new ScriptedSource(ScriptStep.Fail(last));
        await using QaContext without = Ctx(plain);
        without.Notes.Add(new QNote());
        DbUpdateException single = await Assert.ThrowsAsync<DbUpdateException>(() => without.SaveChangesAsync());
        Assert.Same(thrown.GetType(), single.GetType());
    }

    // ------------------------------------------------------------------ A15

    private static async Task<InvalidOperationException> RefusedReplayAsync(
        ScriptedSource source,
        Func<QaContext, QaContext, Task> body,
        QaContext? other = null
    )
    {
        await using QaContext own = Ctx(source, builder => Retry(builder));
        int runs = 0;
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            own
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    runs++;
                    await body(own, other ?? own);
                    throw Errors.Transient();
                })
        );
        Assert.Equal(1, runs);
        return error;
    }

    [Fact]
    public async Task a15_a_transaction_outside_execute_async_throws_naming_the_method()
    {
        await using QaContext db = Ctx(new ScriptedSource(), builder => Retry(builder));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.Database.BeginTransactionAsync()
        );

        Assert.Contains("CreateExecutionStrategy().ExecuteAsync", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a15_a_transient_failure_of_the_commit_replays_the_whole_delegate_on_a_fresh_context()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(0), Done()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Done(0), Done()),
            ScriptStep.Ok()
        );
        await using QaContext outer = Ctx(source, builder => Retry(builder));
        int runs = 0;

        await outer
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    runs++;
                    await using QaContext attempt = Ctx(source, builder => Retry(builder));
                    await using IDbContextTransaction transaction = await attempt.Database.BeginTransactionAsync(token);
                    attempt.Notes.Attach(new QNote { Id = 5, Body = "old" }).Entity.Body = "new";
                    Assert.Equal(1, await attempt.SaveChangesAsync(token));
                    await transaction.CommitAsync(token);
                },
                CancellationToken.None
            );

        Assert.Equal(2, runs);
        Assert.Equal(0, source.Remaining);
        Assert.Equal(2, AllSql(source).Count(sql => sql.StartsWith("UPDATE", StringComparison.Ordinal)));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a15_a_connection_that_breaks_while_results_are_read_inside_the_transaction_is_replayed()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Broken(), 1), ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok());
        await using QaContext outer = Ctx(source, builder => Retry(builder));
        int runs = 0;

        await outer
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    runs++;
                    await using QaContext attempt = Ctx(source, builder => Retry(builder));
                    await using IDbContextTransaction transaction = await attempt.Database.BeginTransactionAsync(token);
                    attempt.Notes.Attach(new QNote { Id = 5, Body = "old" }).Entity.Body = "new";
                    await attempt.SaveChangesAsync(token);
                    await transaction.CommitAsync(token);
                },
                CancellationToken.None
            );

        Assert.Equal(2, runs);
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public async Task a15_an_operation_inside_the_delegate_is_not_retried_on_its_own()
    {
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Done())
        );
        await using QaContext outer = Ctx(source, builder => Retry(builder));
        int runs = 0;

        await outer
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    runs++;
                    await using QaContext attempt = Ctx(source, builder => Retry(builder));
                    AddPairs(attempt, 1);
                    await attempt.SaveChangesAsync(token);
                },
                CancellationToken.None
            );

        Assert.Equal(3, runs);
        Assert.Equal(3, source.RoundTrips);
    }

    [Fact]
    public async Task a15_a_save_in_an_uncommitted_transaction_on_the_strategys_own_context_is_not_replayed()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok(), ScriptStep.Ok());

        InvalidOperationException error = await RefusedReplayAsync(
            source,
            async (own, _) =>
            {
                await using IDbContextTransaction transaction = await own.Database.BeginTransactionAsync();
                AddPairs(own, 1);
                await own.SaveChangesAsync();
            }
        );

        Assert.IsAssignableFrom<DatabaseException>(error.InnerException);
    }

    [Fact]
    public async Task a15_a_save_on_a_context_created_before_execute_async_is_not_replayed()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok(), ScriptStep.Ok());
        await using QaContext before = Ctx(source, builder => Retry(builder));

        await RefusedReplayAsync(
            source,
            async (_, other) =>
            {
                IDbContextTransaction transaction = await other.Database.BeginTransactionAsync();
                AddPairs(other, 1);
                await other.SaveChangesAsync();
                await transaction.DisposeAsync();
            },
            before
        );
    }

    [Fact]
    public async Task a15_a_context_first_created_in_the_delegate_and_kept_for_the_replay_is_not_replayed()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok(), ScriptStep.Ok());
        await using QaContext outer = Ctx(source, builder => Retry(builder));
        QaContext? held = null;
        int runs = 0;

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                outer
                    .Database.CreateExecutionStrategy()
                    .ExecuteAsync(async () =>
                    {
                        runs++;
                        held ??= Ctx(source, builder => Retry(builder));
                        await held.Database.BeginTransactionAsync();
                        AddPairs(held, 1);
                        await held.SaveChangesAsync();
                        throw Errors.Transient();
                    })
            );
            Assert.Equal(1, runs);
        }
        finally
        {
            if (held is not null)
                await held.DisposeAsync();
        }
    }

    [Fact]
    public async Task a15_a_save_in_a_transaction_the_delegate_left_open_on_the_strategys_own_context_is_not_replayed()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok(), ScriptStep.Ok());

        await RefusedReplayAsync(
            source,
            async (own, _) =>
            {
                await own.Database.BeginTransactionAsync();
                AddPairs(own, 1);
                await own.SaveChangesAsync();
            }
        );
    }

    // ------------------------------------------------------------------ A16 (fake driver)

    [Fact]
    public async Task a16_a_commit_that_throws_ends_the_transaction_and_returns_the_connection()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Fail(Errors.Transient()));
        await using QaContext db = Ctx(source);
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.BeginTransactionAsync());
        AddPairs(db, 1);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DatabaseConnectionException>(() => transaction.CommitAsync());

        Assert.Null(db.Database.CurrentTransaction);
        Assert.Equal(0, source.InUse);
        await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.RollbackAsync());
        int trips = source.RoundTrips;
        await transaction.DisposeAsync();
        Assert.Equal(trips, source.RoundTrips);
    }

    // ------------------------------------------------------------------ A17

    [Fact]
    public async Task a17_a_second_operation_while_one_is_in_progress_throws_naming_it_and_the_first_completes()
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        var source = new ScriptedSource(ScriptStep.Block(release.Task, ScriptStep.Rows(Row(41)), reached));
        await using QaContext db = Ctx(source);
        var note = new QNote { Body = "first" };
        db.Notes.Add(note);
        Task<int> save = db.SaveChangesAsync();
        await reached.Task;

        Exception[] refused =
        [
            Assert.Throws<InvalidOperationException>(() => db.Notes.Add(new QNote())),
            Assert.Throws<InvalidOperationException>(() => db.Entry(note)),
            Assert.Throws<InvalidOperationException>(() => db.Notes.Remove(note)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await db.Notes.FindAsync(99)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.BeginTransactionAsync()),
        ];
        Assert.All(refused, error => Assert.Contains("SaveChangesAsync", error.Message, StringComparison.Ordinal));

        release.SetResult();
        Assert.Equal(1, await save);
        Assert.Equal(41, note.Id);
        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);
        db.Notes.Add(new QNote());
        Assert.Equal(1, source.Rented);
    }

    [Fact]
    public async Task a17_an_open_stream_blocks_io_but_not_tracking_members_or_calls_that_need_none()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        var tracked = new QNote { Id = 3, Body = "t" };
        db.Notes.Attach(tracked);
        db.Hold.Take("AsAsyncEnumerable");

        var added = new QNote { Id = 4 };
        db.Notes.Add(added);
        db.Notes.Remove(added);
        Assert.Equal(EntityState.Detached, db.Entry(added).State);
        Assert.Same(tracked, await db.Notes.FindAsync(3));
        db.Notes.Attach(new QNote { Id = 8 });
        Assert.Equal(0, await db.SaveChangesAsync());

        tracked.Body = "changed";
        Exception[] refused =
        [
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await db.Notes.FindAsync(99)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.BeginTransactionAsync()),
        ];
        Assert.All(refused, error => Assert.Contains("AsAsyncEnumerable", error.Message, StringComparison.Ordinal));
        Assert.Equal(0, source.RoundTrips);

        db.Hold.Release();
        source.Enqueue(ScriptStep.Rows(Done()));
        Assert.Equal(1, await db.SaveChangesAsync());
    }

    // ------------------------------------------------------------------ A18

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition(), "the condition did not hold within 5 s");
    }

    [Fact]
    public async Task a18_a_context_holds_no_connection_between_operations_failed_ones_included()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Row(41)),
            ScriptStep.Fail(Errors.Server("23505", null)),
            ScriptStep.Rows(Row(5, "x", 3)),
            ScriptStep.Fail(Errors.Server("XX000", null))
        );
        await using QaContext db = Ctx(source);
        var note = new QNote();
        db.Notes.Add(note);
        await db.SaveChangesAsync();
        Assert.Equal((1, 1), (source.Rented, source.Returned));

        db.Notes.Add(new QNote());
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal((2, 2), (source.Rented, source.Returned));

        Assert.NotNull(await db.Notes.FindAsync(5));
        Assert.Equal((3, 3), (source.Rented, source.Returned));
        await Assert.ThrowsAnyAsync<Exception>(async () => await db.Notes.FindAsync(6));
        Assert.Equal((4, 4), (source.Rented, source.Returned));
    }

    [Fact]
    public async Task a18_dispose_async_rolls_back_an_open_transaction_and_returns_its_connection()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Ok());
        QaContext db = Ctx(source);
        await db.Database.BeginTransactionAsync();
        AddPairs(db, 1);
        await db.SaveChangesAsync();
        Assert.Equal(1, source.InUse);

        await db.DisposeAsync();

        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
        await db.DisposeAsync();
    }

    [Fact]
    public async Task a18_dispose_returns_without_waiting_and_the_connection_reaches_the_pool()
    {
        TaskCompletionSource release = Signal();
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done()), ScriptStep.Block(release.Task, ScriptStep.Ok()));
        QaContext db = Ctx(source);
        await db.Database.BeginTransactionAsync();
        AddPairs(db, 1);
        await db.SaveChangesAsync();

        db.Dispose();

        Assert.Equal(1, source.InUse);
        release.SetResult();
        await UntilAsync(() => source.InUse == 0);
    }

    [Fact]
    public async Task a18_dispose_during_an_in_flight_save_does_not_throw_and_the_save_completes()
    {
        TaskCompletionSource release = Signal();
        TaskCompletionSource reached = Signal();
        var source = new ScriptedSource(ScriptStep.Block(release.Task, ScriptStep.Rows(Row(41)), reached));
        QaContext db = Ctx(source);
        var note = new QNote();
        db.Notes.Add(note);
        Task<int> save = db.SaveChangesAsync();
        await reached.Task;

        db.Dispose();
        await db.DisposeAsync();
        release.SetResult();

        Assert.Equal(1, await save);
        Assert.Equal(41, note.Id);
        await UntilAsync(() => source.InUse == 0);

        TaskCompletionSource inTransactionRelease = Signal();
        TaskCompletionSource inTransactionReached = Signal();
        var inTransaction = new ScriptedSource(
            ScriptStep.Block(inTransactionRelease.Task, ScriptStep.Rows(Done(0), Done()), inTransactionReached),
            ScriptStep.Ok()
        );
        QaContext other = Ctx(inTransaction);
        await other.Database.BeginTransactionAsync();
        AddPairs(other, 1);
        Task<int> second = other.SaveChangesAsync();
        await inTransactionReached.Task;

        await other.DisposeAsync();
        other.Dispose();
        inTransactionRelease.SetResult();

        Assert.Equal(1, await second);
        await UntilAsync(() => inTransaction.InUse == 0);
        Assert.Equal(["ROLLBACK"], inTransaction.Sent[^1]);
    }

    [Fact]
    public async Task a18_every_member_of_a_disposed_context_throws_object_disposed()
    {
        var source = new ScriptedSource();
        QaContext db = Ctx(source);
        var note = new QNote { Id = 1 };
        await db.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => db.Notes.Add(note));
        Assert.Throws<ObjectDisposedException>(() => db.Add(note));
        Assert.Throws<ObjectDisposedException>(() => db.Entry(note));
        Assert.Throws<ObjectDisposedException>(() => db.Set<QNote>());
        Assert.Throws<ObjectDisposedException>(() => db.AddRange(note));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => db.SaveChangesAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await db.FindAsync<QNote>(1));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => db.Database.BeginTransactionAsync());
        db.Dispose();
        Assert.Equal(0, source.Rented);
    }

    // ------------------------------------------------------------------ A19

    private static ScriptedProvider Provider() => new(new ScriptedSource());

    private sealed class Factory : ISimpleLoggerFactory
    {
        public Dictionary<string, CapLog> Loggers { get; } = [];

        public ISimpleLogger CreateLogger(string categoryName)
        {
            if (!Loggers.TryGetValue(categoryName, out CapLog? logger))
                Loggers[categoryName] = logger = new CapLog { CategoryName = categoryName };
            return logger;
        }

        public ISimpleLogger<T> CreateLogger<T>() => throw new NotSupportedException();
    }

    [Fact]
    public void a19_add_db_context_registers_the_context_and_its_options_scoped_by_default()
    {
        using var container = new ServiceContainer();
        container.AddDbContext<QaContext>(o => o.UseProvider(Provider()));

        QaContext first;
        using (IServiceScope scope = container.CreateScope())
        {
            first = scope.Resolver.GetRequiredService<QaContext>();
            Assert.Same(first, scope.Resolver.GetRequiredService<QaContext>());
            Assert.NotNull(scope.Resolver.GetRequiredService<DbContextOptions<QaContext>>());
        }
        using (IServiceScope scope = container.CreateScope())
            Assert.NotSame(first, scope.Resolver.GetRequiredService<QaContext>());

        using var transient = new ServiceContainer();
        transient.AddDbContext<QaContext>(o => o.UseProvider(Provider()), ServiceLifetime.Transient);
        using IServiceScope other = transient.CreateScope();
        Assert.NotSame(other.Resolver.GetRequiredService<QaContext>(), other.Resolver.GetRequiredService<QaContext>());

        using var single = new ServiceContainer();
        single.AddDbContext<QaContext>(o => o.UseProvider(Provider()), ServiceLifetime.Singleton);
        Assert.Same(single.GetRequiredService<QaContext>(), single.GetRequiredService<QaContext>());
    }

    [Fact]
    public void a19_the_resolver_overload_reads_registered_services()
    {
        var log = new CapLog { CategoryName = "mine" };
        using var container = new ServiceContainer();
        container.AddSingleton<ISimpleLogger>(log);
        container.AddDbContext<QaContext>(
            (resolver, o) => o.UseProvider(Provider()).UseLogger(resolver.GetRequiredService<ISimpleLogger>())
        );

        using IServiceScope scope = container.CreateScope();

        Assert.Same(log, scope.Resolver.GetRequiredService<DbContextOptions<QaContext>>().Logger);
    }

    [Fact]
    public async Task a19_with_no_logger_the_context_logs_through_the_factorys_data_db_context_category()
    {
        var factory = new Factory();
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        using var container = new ServiceContainer();
        container.AddSingleton<ISimpleLoggerFactory>(factory);
        container.AddDbContext<QaContext>(o => o.UseProvider(new ScriptedProvider(source)));

        using (IServiceScope scope = container.CreateScope())
        {
            QaContext db = scope.Resolver.GetRequiredService<QaContext>();
            AddPairs(db, 1);
            await db.SaveChangesAsync();
        }

        Assert.Contains("Darkraise.Data.DbContext", factory.Loggers.Keys);
        Assert.NotEmpty(factory.Loggers["Darkraise.Data.DbContext"].Lines(LogLevel.Information));
    }

    [Fact]
    public void a19_a_second_registration_of_the_same_context_throws()
    {
        using var container = new ServiceContainer();
        container.AddDbContext<QaContext>(o => o.UseProvider(Provider()));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            container.AddDbContext<QaContext>(o => o.UseProvider(Provider()))
        );

        Assert.Contains("QaContext", error.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ A20

    private static readonly System.Text.RegularExpressions.Regex Elapsed = new(@"\d+(\.\d+)?\s*ms");

    [Fact]
    public async Task a20_every_command_and_batch_is_logged_at_information_with_its_sql_and_elapsed_time()
    {
        var log = new CapLog();
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(), Done()),
            ScriptStep.Ok(),
            ScriptStep.Fail(Errors.Server("23505", 1, constraint: "UQ_pairs"), 1),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source, builder => builder.UseLogger(log));
        AddPairs(db, 2);
        await db.SaveChangesAsync();

        string[] lines = log.Lines(LogLevel.Information);
        Assert.Contains(lines, line => line.Contains("BEGIN", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("INSERT INTO \"Pairs\"", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("COMMIT", StringComparison.Ordinal));
        Assert.All(
            lines.Where(line => line.Contains("INSERT INTO", StringComparison.Ordinal)),
            line => Assert.Matches(Elapsed, line)
        );

        log.Entries.Clear();
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        db.Pairs.Add(new QPair { A = 90, B = 0 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await transaction.RollbackAsync();

        lines = log.Lines(LogLevel.Information);
        Assert.Contains(lines, line => line.Contains("SAVEPOINT darkraise_save_1", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("ROLLBACK TO SAVEPOINT darkraise_save_1", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.EndsWith("ROLLBACK", StringComparison.Ordinal));
    }

    [Fact]
    public async Task a20_a_failed_command_logs_an_error_naming_the_constraint_and_a_failed_save_one_warning()
    {
        var log = new CapLog();
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Server("23505", 1, constraint: "UQ_pairs_value"), 1),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source, builder => builder.UseLogger(log));
        AddPairs(db, 2);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains(log.Lines(LogLevel.Error), line => line.Contains("UQ_pairs_value", StringComparison.Ordinal));
        string warning = Assert.Single(log.Lines(LogLevel.Warning));
        Assert.Contains("rolled back", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsTransient", warning, StringComparison.Ordinal);
        Assert.Contains("OutcomeUnknown", warning, StringComparison.Ordinal);

        var unknown = new ScriptedSource(ScriptStep.Fail(Errors.Broken()));
        var unknownLog = new CapLog();
        await using QaContext other = Ctx(unknown, builder => builder.UseLogger(unknownLog));
        AddPairs(other, 1);
        await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.Contains("unknown", Assert.Single(unknownLog.Lines(LogLevel.Warning)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task a20_each_retry_logs_a_warning()
    {
        var log = new CapLog();
        var source = new ScriptedSource(
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Fail(Errors.Transient()),
            ScriptStep.Rows(Done())
        );
        await using QaContext db = Ctx(
            source,
            builder =>
            {
                Retry(builder);
                builder.UseLogger(log);
            }
        );
        AddPairs(db, 1);

        await db.SaveChangesAsync();

        string[] warnings = log.Lines(LogLevel.Warning);
        string[] retries = [.. warnings.Where(line => line.Contains("retry", StringComparison.OrdinalIgnoreCase))];
        Assert.Equal(2, retries.Length);
        Assert.Contains("1", retries[0], StringComparison.Ordinal);
        Assert.Contains("2", retries[1], StringComparison.Ordinal);
        Assert.All(retries, line => Assert.Contains("ms", line, StringComparison.Ordinal));
        Assert.All(retries, line => Assert.Contains("DatabaseConnectionException", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task a20_a_model_built_logs_its_debug_string_at_debug()
    {
        var log = new CapLog();
        await using var db = new QFreshContext(
            new DbContextOptionsBuilder<QFreshContext>()
                .UseProvider(new ScriptedProvider(new ScriptedSource()))
                .UseLogger(log)
                .Options
        );

        db.Outsiders.Add(new QOutsider { Id = 1 });

        Assert.Contains(log.Lines(LogLevel.Debug), line => line.Contains("QOutsider", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a20_with_sensitive_data_logging_off_no_value_appears_anywhere(bool sensitive)
    {
        const string secret = "s3cr3t-body-x1";
        const int key = 7770001;
        var log = new CapLog();
        var source = new ScriptedSource(
            ScriptStep.Rows(Done()),
            ScriptStep.Rows(Row(key + 1, secret, 1)),
            ScriptStep.Fail(Errors.Server("23505", null, constraint: "UQ_x"))
        );
        await using QaContext db = Ctx(source, builder => builder.UseLogger(log).EnableSensitiveDataLogging(sensitive));
        List<string> texts = [];

        var saved = new QNote
        {
            Id = key,
            Body = secret,
            Rank = 31337,
        };
        db.Notes.Add(saved);
        await db.SaveChangesAsync();
        QNote? found = await db.Notes.FindAsync(key + 1);
        InvalidOperationException conflict = Assert.Throws<InvalidOperationException>(() =>
            db.Notes.Attach(new QNote { Id = key, Body = secret })
        );
        texts.Add(conflict.ToString());
        db.Notes.Add(new QNote { Id = key + 2, Body = secret });
        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        texts.Add(failed.ToString());
        texts.Add(db.Entry(saved).ToString() ?? "");
        texts.Add(db.ToString() ?? "");
        Assert.NotNull(found);
        texts.AddRange(log.Everything());
        string everything = string.Join("\n", texts);

        if (sensitive)
        {
            Assert.Contains(log.Lines(LogLevel.Information), line => line.Contains(secret, StringComparison.Ordinal));
        }
        else
        {
            foreach (string value in new[] { secret, "7770001", "7770002", "7770003", "31337" })
                Assert.DoesNotContain(value, everything, StringComparison.Ordinal);
        }
    }

    // ------------------------------------------------------------------ A21

    private static string Chain(Exception error)
    {
        List<string> messages = [];
        for (Exception? next = error; next is not null; next = next.InnerException)
            messages.Add(next.Message);
        return string.Join(" | ", messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a21_an_enum_value_with_no_name_carries_the_value_only_with_sensitive_logging(bool sensitive)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source, builder => builder.EnableSensitiveDataLogging(sensitive));
        db.Moods.Add(
            new QMood
            {
                Id = 1,
                Kind = (QMoodKind)4242,
                Plain = DateTime.SpecifyKind(Moment, DateTimeKind.Unspecified),
                Zoned = Moment,
                Day = DateTime.SpecifyKind(Moment.Date, DateTimeKind.Unspecified),
            }
        );

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.True(sensitive == Chain(error).Contains("4242", StringComparison.Ordinal), Chain(error));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a21_an_unknown_enum_name_in_a_row_carries_the_name_only_with_sensitive_logging(bool sensitive)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Row(1, Moment, "Bogus-name-7", Moment, Moment)));
        await using QaContext db = Ctx(source, builder => builder.EnableSensitiveDataLogging(sensitive));

        Exception error = await Assert.ThrowsAnyAsync<Exception>(async () => await db.Moods.FindAsync(1));

        Assert.True(sensitive == Chain(error).Contains("Bogus-name-7", StringComparison.Ordinal), Chain(error));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a21_the_identity_conflict_message_carries_the_key_only_with_sensitive_logging(bool sensitive)
    {
        await using QaContext db = Ctx(new ScriptedSource(), builder => builder.EnableSensitiveDataLogging(sensitive));
        db.Notes.Attach(new QNote { Id = 8675309 });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            db.Notes.Attach(new QNote { Id = 8675309 })
        );

        Assert.Equal(sensitive, error.Message.Contains("8675309", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task a21_a_db_update_exception_message_carries_the_key_only_with_sensitive_logging(bool sensitive)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0)));
        await using QaContext db = Ctx(source, builder => builder.EnableSensitiveDataLogging(sensitive));
        db.Notes.Attach(new QNote { Id = 8675310, Body = "a" }).Entity.Body = "b";

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());

        Assert.Equal(sensitive, Chain(error).Contains("8675310", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ A22

    [Theory]
    [InlineData("Zoned", DateTimeKind.Unspecified)]
    [InlineData("Zoned", DateTimeKind.Local)]
    [InlineData("Plain", DateTimeKind.Utc)]
    [InlineData("Plain", DateTimeKind.Local)]
    [InlineData("Day", DateTimeKind.Utc)]
    [InlineData("Day", DateTimeKind.Local)]
    public async Task a22_a_datetime_whose_kind_does_not_match_its_column_fails_before_any_io(string property, DateTimeKind kind)
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source);
        var mood = new QMood
        {
            Id = 1,
            Kind = QMoodKind.Calm,
            Plain = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified),
            Zoned = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Day = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified),
        };
        DateTime bad = DateTime.SpecifyKind(mood.Plain, kind);
        switch (property)
        {
            case "Zoned":
                mood.Zoned = bad;
                break;
            case "Plain":
                mood.Plain = bad;
                break;
            default:
                mood.Day = bad;
                break;
        }
        db.Moods.Add(mood);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Same(mood, Assert.Single(error.Entries).Entity);
        Assert.Contains(property, Chain(error), StringComparison.Ordinal);
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
        Assert.Equal(EntityState.Added, db.Entry(mood).State);
    }

    [Fact]
    public async Task a22_matching_kinds_are_saved()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done()));
        await using QaContext db = Ctx(source);
        db.Moods.Add(
            new QMood
            {
                Id = 1,
                Kind = QMoodKind.Calm,
                Plain = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified),
                Zoned = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                Day = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Unspecified),
            }
        );

        Assert.Equal(1, await db.SaveChangesAsync());
    }

    // ------------------------------------------------------------------ A23

    private static async Task<string> SqlOfAsync(Func<QaContext, Task> act, params ScriptStep[] steps)
    {
        var source = new ScriptedSource(steps);
        await using QaContext db = Ctx(source);
        await act(db);
        return Assert.Single(Assert.Single(source.Sent));
    }

    [Fact]
    public async Task a23_each_statement_form_has_its_golden_text()
    {
        Assert.Equal(
            "INSERT INTO \"Notes\" (\"Body\", \"Rank\") VALUES ($1, $2) RETURNING \"Id\"",
            await SqlOfAsync(
                async db =>
                {
                    db.Notes.Add(new QNote { Body = "b", Rank = 1 });
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Row(1))
            )
        );
        Assert.Equal(
            "INSERT INTO \"Pairs\" (\"A\", \"B\", \"Value\") VALUES ($1, $2, $3)",
            await SqlOfAsync(
                async db =>
                {
                    db.Pairs.Add(
                        new QPair
                        {
                            A = 1,
                            B = 2,
                            Value = "v",
                        }
                    );
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
        Assert.Equal(
            "INSERT INTO \"Defaults\" DEFAULT VALUES RETURNING \"Id\", \"Created\"",
            await SqlOfAsync(
                async db =>
                {
                    db.Defaults.Add(new QDefaultsOnly());
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Row(1, Moment))
            )
        );
        Assert.Equal(
            "UPDATE \"Notes\" SET \"Body\" = $1 WHERE \"Id\" = $2",
            await SqlOfAsync(
                async db =>
                {
                    db.Notes.Attach(new QNote { Id = 5 }).Entity.Body = "x";
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
        Assert.Equal(
            "UPDATE \"Pairs\" SET \"Value\" = $1 WHERE \"A\" = $2 AND \"B\" = $3",
            await SqlOfAsync(
                async db =>
                {
                    db.Pairs.Attach(new QPair { A = 1, B = 2 }).Entity.Value = "x";
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
        Assert.Equal(
            "DELETE FROM \"Notes\" WHERE \"Id\" = $1",
            await SqlOfAsync(
                async db =>
                {
                    db.Notes.Remove(db.Notes.Attach(new QNote { Id = 5 }).Entity);
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
        Assert.Equal(
            "DELETE FROM \"Pairs\" WHERE \"A\" = $1 AND \"B\" = $2",
            await SqlOfAsync(
                async db =>
                {
                    db.Pairs.Remove(db.Pairs.Attach(new QPair { A = 1, B = 2 }).Entity);
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
        Assert.Equal(
            "SELECT \"Id\", \"Body\", \"Rank\" FROM \"Notes\" WHERE \"Id\" = $1",
            await SqlOfAsync(async db => await db.Notes.FindAsync(5), ScriptStep.Rows(Row(5, "x", 3)))
        );
        Assert.Equal(
            "SELECT \"A\", \"B\", \"Value\" FROM \"Pairs\" WHERE \"A\" = $1 AND \"B\" = $2",
            await SqlOfAsync(async db => await db.Pairs.FindAsync(1, 2), ScriptStep.Rows(Row(1, 2, "v")))
        );
        Assert.Equal(
            "INSERT INTO \"sch\".\"we\"\"ird\" (\"Id\", \"od\"\"d\") VALUES ($1, $2)",
            await SqlOfAsync(
                async db =>
                {
                    db.Quoted.Add(new QQuoted { Id = 1, Odd = "o" });
                    await db.SaveChangesAsync();
                },
                ScriptStep.Rows(Done())
            )
        );
    }

    [Fact]
    public async Task a23_parameters_are_cast_to_the_unsized_store_type_unless_the_kind_writes_it_already()
    {
        string sql = await SqlOfAsync(
            async db =>
            {
                db.Texts.Add(
                    new QText
                    {
                        Id = 1,
                        Doc = "{}",
                        Ci = "c",
                        Amount = 1.5m,
                        Qty = 3,
                        Name = "n",
                        Plain = 4,
                        Wide = 5,
                        Moment = Moment,
                    }
                );
                await db.SaveChangesAsync();
            },
            ScriptStep.Rows(Done())
        );

        Assert.Equal(
            "INSERT INTO \"Texts\" (\"Id\", \"Amount\", \"Ci\", \"Doc\", \"Moment\", \"Name\", \"Plain\", \"Qty\", \"Wide\") "
                + "VALUES ($1, $2, $3::citext, $4::jsonb, $5, $6::character varying, $7, $8::numeric, $9)",
            sql
        );
    }

    [Fact]
    public async Task a23_a_column_the_codec_does_not_read_is_cast_when_selected()
    {
        string sql = await SqlOfAsync(
            async db => await db.Texts.FindAsync(1),
            ScriptStep.Rows(Row(1, 1.5m, "c", "{}", Moment, "n", 4, 3, 5L))
        );

        Assert.StartsWith("SELECT \"Id\", \"Amount\", ", sql, StringComparison.Ordinal);
        Assert.Contains("\"Ci\"::text", sql, StringComparison.Ordinal);
        Assert.Matches("\"Qty\"::(integer|int4)", sql);
        Assert.DoesNotContain("\"Amount\"::", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Plain\"::", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Moment\"::", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task a23_updating_an_entity_whose_columns_are_all_keys_sends_nothing_and_leaves_it_unchanged()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        var keys = new QOnlyKeys { A = 1, B = 2 };

        db.OnlyKeys.Update(keys);

        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(EntityState.Unchanged, db.Entry(keys).State);
    }

    // ------------------------------------------------------------------ A25

    [Fact]
    public void a25_the_production_allow_lists_are_those_of_the_base_commit()
    {
        Guards.GuardRules production = Guards.GuardRules.Production;

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Darkraise.Data.Query.ParameterEvaluator"] = "evaluates query parameter values (spec §3.6)",
            },
            production.CompileAllowed
        );
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Darkraise.Data.SetDiscovery"] =
                    "reads each DbSet property once per model built (spec §3.5, entity model spec §3.7)",
            },
            production.InvokeAllowed
        );
        Assert.Empty(production.SuppressAllowed);
        Assert.Empty(Guards.GuardScanner.Scan(typeof(ServiceContainer).Assembly, production));
    }

    // ------------------------------------------------------------------ A27

    [Fact]
    public async Task a27_a_changed_key_or_generated_property_of_a_tracked_entity_throws_before_any_io()
    {
        var source = new ScriptedSource();
        await using QaContext db = Ctx(source);
        var unchanged = new QNote { Id = 5, Body = "a" };
        db.Notes.Attach(unchanged);
        unchanged.Id = 6;

        InvalidOperationException state = Assert.Throws<InvalidOperationException>(() => db.Entry(unchanged).State);
        InvalidOperationException save = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        foreach (InvalidOperationException error in new[] { state, save })
        {
            Assert.Contains("QNote", error.Message, StringComparison.Ordinal);
            Assert.Contains("Id", error.Message, StringComparison.Ordinal);
        }
        unchanged.Id = 5;

        var modified = new QNote { Id = 7, Body = "a" };
        db.Notes.Attach(modified);
        modified.Body = "b";
        Assert.Equal(EntityState.Modified, db.Entry(modified).State);
        modified.Id = 8;
        InvalidOperationException again = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("Id", again.Message, StringComparison.Ordinal);
        modified.Id = 7;

        var stamp = new QStamp
        {
            Id = 1,
            Label = "l",
            Version = 3,
        };
        db.Stamps.Attach(stamp);
        stamp.Version = 4;
        InvalidOperationException generated = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("QStamp", generated.Message, StringComparison.Ordinal);
        Assert.Contains("Version", generated.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => db.Entry(stamp).State);

        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
    }

    // ------------------------------------------------------------------ A28

    [Fact]
    public async Task a28_an_object_range_with_a_type_outside_the_model_throws_and_tracks_nothing()
    {
        await using QaContext db = Ctx(new ScriptedSource());
        var note = new QNote { Id = 1 };
        var tag = new QTag { Name = "t" };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => db.AddRange(note, tag, new QOutsider()));
        InvalidOperationException sequence = Assert.Throws<InvalidOperationException>(() =>
            db.AddRange((IEnumerable<object>)[note, new QOutsider()])
        );

        Assert.Contains("QOutsider", error.Message, StringComparison.Ordinal);
        Assert.Contains("QOutsider", sequence.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Detached, db.Entry(note).State);
        Assert.Equal(EntityState.Detached, db.Entry(tag).State);
        Assert.Equal(Guid.Empty, tag.Id);

        db.AddRange(note, tag);
        Assert.Equal(EntityState.Added, db.Entry(note).State);
        Assert.Equal(EntityState.Added, db.Entry(tag).State);
        Assert.Same(note, await db.Notes.FindAsync(1));
        Assert.Same(tag, await db.Tags.FindAsync(tag.Id));
    }

    // ------------------------------------------------------------------ A29

    [Fact]
    public void a29_the_readme_saving_sample_equals_code_in_the_data_testing_project_that_a_behaviour_test_runs()
    {
        string? found = AppContext.BaseDirectory;
        while (found is not null && !File.Exists(Path.Combine(found, "src", "Darkraise", "Darkraise.csproj")))
            found = Path.GetDirectoryName(found);
        string root = found ?? throw new InvalidOperationException("The repository root was not found.");
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Data", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Saving");
        int open = Array.FindIndex(readme, section, line => line.StartsWith("```csharp", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];
        Assert.Contains("await using var db = new AppDb(options);", sample);

        string[] files = Directory.GetFiles(
            Path.Combine(root, "tests", "Darkraise.Data.Testing"),
            "*.cs",
            SearchOption.AllDirectories
        );
        string[] holders =
        [
            .. files.Where(file =>
            {
                string[] lines = [.. File.ReadAllLines(file).Select(line => line.Trim())];
                int at = Array.IndexOf(lines, sample[0]);
                return at >= 0 && lines.Skip(at).Take(sample.Length).SequenceEqual(sample);
            }),
        ];
        string holder = Assert.Single(holders);

        string className = Path.GetFileNameWithoutExtension(holder);
        Type type = Assert.Single(
            typeof(Darkraise.Data.Testing.BehaviourSuite).Assembly.GetTypes(),
            candidate => candidate.Name == className && candidate.IsAbstract && candidate.IsSealed
        );
        Assert.Contains(
            Darkraise.Data.Testing.BehaviourSuite.All,
            test => test.Run.Method.DeclaringType == type && test.Providers.Contains("postgres")
        );
    }

    // ------------------------------------------------------------------ A31

    [Fact]
    public async Task a31_a_token_cancelled_at_any_step_ends_the_save_with_an_unwrapped_cancellation_and_the_entries_as_before()
    {
        // Cancelled before the save starts.
        var early = new ScriptedSource();
        await using QaContext first = Ctx(early);
        QPair[] pairs = AddPairs(first, 2);
        using var before = new CancellationTokenSource();
        await before.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.SaveChangesAsync(before.Token));
        Assert.All(pairs, pair => Assert.Equal(EntityState.Added, first.Entry(pair).State));
        Assert.Equal(0, early.InUse);

        // Cancelled while the batch is in flight.
        var flying = new ScriptedSource(ScriptStep.BlockUntilCancelled(), ScriptStep.Ok());
        await using QaContext second = Ctx(flying);
        QPair[] inFlight = AddPairs(second, 2);
        using var during = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Exception thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.SaveChangesAsync(during.Token));
        Assert.IsNotType<DbUpdateException>(thrown);
        Assert.All(inFlight, pair => Assert.Equal(EntityState.Added, second.Entry(pair).State));
        Assert.Equal(0, flying.InUse);

        // Seen between batches.
        using var between = new CancellationTokenSource();
        var batches = new ScriptedSource(
            ScriptStep.CancelThen(between, ScriptStep.Rows([.. Enumerable.Repeat(Done(), 1000)])),
            ScriptStep.Ok()
        );
        await using QaContext third = Ctx(batches);
        QPair[] many = AddPairs(third, 1001);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third.SaveChangesAsync(between.Token));
        Assert.Equal(["ROLLBACK"], batches.Sent[^1]);
        Assert.DoesNotContain("COMMIT", AllSql(batches));
        Assert.Equal(EntityState.Added, third.Entry(many[1000]).State);

        // Seen before the COMMIT.
        using var beforeCommit = new CancellationTokenSource();
        var commit = new ScriptedSource(ScriptStep.CancelThen(beforeCommit, ScriptStep.Rows(Done(), Done())), ScriptStep.Ok());
        await using QaContext fourth = Ctx(commit);
        QPair[] two = AddPairs(fourth, 2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fourth.SaveChangesAsync(beforeCommit.Token));
        Assert.Equal(["ROLLBACK"], commit.Sent[^1]);
        Assert.DoesNotContain("COMMIT", AllSql(commit));
        Assert.All(two, pair => Assert.Equal(EntityState.Added, fourth.Entry(pair).State));
    }

    [Fact]
    public async Task a31_a_cancel_the_server_answers_with_57014_is_thrown_unwrapped_and_nothing_is_committed()
    {
        using var cancel = new CancellationTokenSource();
        var cancelled = new OperationCanceledException("cancelled", Errors.Server("57014", null), cancel.Token);
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Done()), ScriptStep.Throw(cancelled));
        await using QaContext db = Ctx(source);
        QPair[] pairs = AddPairs(db, 2);

        Exception thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancel.Token));

        Assert.IsNotType<DbUpdateException>(thrown);
        Assert.IsType<DatabaseServerException>(thrown.InnerException);
        Assert.All(pairs, pair => Assert.Equal(EntityState.Added, db.Entry(pair).State));
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task a31_a_commit_that_completes_despite_the_cancel_returns_normally()
    {
        using var cancel = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Done()), ScriptStep.CancelThen(cancel, ScriptStep.Ok()));
        await using QaContext db = Ctx(source);
        QPair[] pairs = AddPairs(db, 2);

        Assert.Equal(2, await db.SaveChangesAsync(cancel.Token));

        Assert.All(pairs, pair => Assert.Equal(EntityState.Unchanged, db.Entry(pair).State));
    }

    [Fact]
    public async Task a31_a_token_cancelled_after_a_lone_statements_answer_is_buffered_returns_normally()
    {
        using var cancel = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.CancelThen(cancel, ScriptStep.BareCancelBuffered(ScriptStep.Rows(Row(5)))));
        await using QaContext db = Ctx(source);
        var note = new QNote { Body = "lone" };
        db.Notes.Add(note);

        Assert.Equal(1, await db.SaveChangesAsync(cancel.Token));

        Assert.Equal(EntityState.Unchanged, db.Entry(note).State);
        Assert.Equal(5, note.Id);
    }

    [Fact]
    public async Task a31_a_batch_that_completes_despite_a_fired_cancel_and_breaks_the_connection_ends_with_a_cancellation()
    {
        using var cancel = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.CancelThen(cancel, ScriptStep.RowsThenBroken(Done(), Done())));
        await using QaContext db = Ctx(source);
        QPair[] pairs = AddPairs(db, 2);

        Exception thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancel.Token));

        Assert.IsNotAssignableFrom<DatabaseException>(thrown);
        Assert.All(pairs, pair => Assert.Equal(EntityState.Added, db.Entry(pair).State));
    }

    // ------------------------------------------------------------------ A32 (fake driver)

    [Theory]
    [InlineData("57014")]
    [InlineData("25P02")]
    public async Task a32_a_failure_on_the_prefix_does_not_undo_the_first_save_and_a_failed_savepoint_rollback_fails_the_transaction(
        string sqlState
    )
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(0), Done()),
            ScriptStep.Fail(Errors.Server(sqlState, 0)),
            ScriptStep.Fail(Errors.Server("25P02", null)),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        AddPairs(db, 1);
        Assert.Equal(1, await db.SaveChangesAsync());
        db.Pairs.Add(new QPair { A = 50, B = 0 });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.DoesNotContain("ROLLBACK TO SAVEPOINT darkraise_save_1", AllSql(source));
        db.Pairs.Add(new QPair { A = 51, B = 0 });
        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains(sqlState, refused.Message, StringComparison.Ordinal);
        InvalidOperationException commit = await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.CommitAsync());
        Assert.Contains(sqlState, commit.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Notes.FindAsync(99).AsTask());

        await transaction.RollbackAsync();
        await db.DisposeAsync();
    }

    [Fact]
    public async Task a32_a_failed_save_names_its_entry_unshifted_and_the_next_save_carries_the_pending_release()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(0), Done()),
            ScriptStep.Fail(Errors.Server("23505", 3, constraint: "UQ_pairs"), 3),
            ScriptStep.Ok(),
            ScriptStep.Rows(Done(0), Done(0), Done()),
            ScriptStep.Ok()
        );
        await using QaContext db = Ctx(source);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        AddPairs(db, 1);
        Assert.Equal(1, await db.SaveChangesAsync());
        Assert.Equal(1, source.RoundTrips);
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1"], source.Sent[0].Take(2));

        QPair[] batch = [new() { A = 60 }, new() { A = 61 }, new() { A = 62 }];
        db.Pairs.AddRange(batch);
        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Same(batch[1], Assert.Single(error.Entries).Entity);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[1].Take(2));
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_2"], source.Sent[2]);

        db.Pairs.Remove(batch[0]);
        db.Pairs.Remove(batch[1]);
        db.Pairs.Remove(batch[2]);
        db.Pairs.Add(new QPair { A = 70 });
        Assert.Equal(1, await db.SaveChangesAsync());
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_2", "SAVEPOINT darkraise_save_3"], source.Sent[3].Take(2));
        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], source.Sent[^1]);
    }

    // ------------------------------------------------------------------ A33

    [Fact]
    public async Task a33_a_setter_that_throws_after_the_commit_detaches_that_entry_and_the_save_says_it_committed()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Row(2, "boom")), ScriptStep.Ok());
        await using QaContext db = Ctx(source);
        var pair = new QPair { A = 1, B = 1 };
        var touchy = new QTouchy();
        db.Pairs.Add(pair);
        db.Touchies.Add(touchy);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Contains("committed", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(touchy, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Detached, db.Entry(touchy).State);
        Assert.Equal(EntityState.Unchanged, db.Entry(pair).State);
        int trips = source.RoundTrips;
        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal(trips, source.RoundTrips);
    }

    [Fact]
    public async Task a33_a_read_back_value_of_a_one_statement_save_that_does_not_fit_commits_and_detaches_the_entry()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Row((object?)null)));
        await using QaContext db = Ctx(source);
        var stamp = new QStamp { Id = 1, Label = "l" };
        db.Stamps.Add(stamp);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Contains("committed", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Detached, db.Entry(stamp).State);
        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal(1, source.RoundTrips);
    }

    [Fact]
    public async Task a33_a_read_back_key_equal_to_another_tracked_key_rolls_a_save_owned_transaction_back()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Row(7), Row(8)), ScriptStep.Ok());
        await using QaContext db = Ctx(source);
        db.Notes.Attach(new QNote { Id = 7 });
        var first = new QNote { Body = "a" };
        var second = new QNote { Body = "b" };
        db.Notes.AddRange(first, second);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.DoesNotContain("COMMIT", AllSql(source));
        Assert.Equal(EntityState.Added, db.Entry(first).State);
        Assert.Equal(EntityState.Added, db.Entry(second).State);
        Assert.Equal((0, 0), (first.Id, second.Id));
    }

    [Fact]
    public async Task a33_inside_a_user_transaction_a_throwing_setter_keeps_the_savepoint_and_the_message_says_so()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Done(0), Done(), Row(2, "boom")), ScriptStep.Ok());
        await using QaContext db = Ctx(source);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        var pair = new QPair { A = 1, B = 1 };
        var touchy = new QTouchy();
        db.Pairs.Add(pair);
        db.Touchies.Add(touchy);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Contains("open transaction", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EntityState.Detached, db.Entry(touchy).State);
        Assert.Equal(EntityState.Unchanged, db.Entry(pair).State);
        Assert.DoesNotContain("ROLLBACK TO SAVEPOINT darkraise_save_1", AllSql(source));
        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], source.Sent[^1]);
    }

    // ------------------------------------------------------------------ A34

    private const string Unreachable = "Host=127.0.0.1;Port=1;Username=u;Password=p;Database=d";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task a34_enable_retry_on_failure_takes_effect_before_or_after_use_postgres(bool before)
    {
        var builder = new DbContextOptionsBuilder<QaContext>();
        if (before)
            builder.EnableRetryOnFailure(2, TimeSpan.FromMilliseconds(5)).UsePostgres(Unreachable);
        else
            builder.UsePostgres(Unreachable).EnableRetryOnFailure(2, TimeSpan.FromMilliseconds(5));
        await using var db = new QaContext(builder.Options);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.Database.BeginTransactionAsync()
        );

        Assert.Contains("CreateExecutionStrategy().ExecuteAsync", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task a34_use_logger_and_sensitive_data_logging_take_effect_before_or_after_use_postgres(bool before)
    {
        var log = new CapLog();
        var builder = new DbContextOptionsBuilder<QaContext>();
        if (before)
            builder.UseLogger(log).EnableSensitiveDataLogging().UsePostgres(Unreachable);
        else
            builder.UsePostgres(Unreachable).UseLogger(log).EnableSensitiveDataLogging();
        await using var db = new QaContext(builder.Options);
        db.Notes.Attach(new QNote { Id = 8675311 });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            db.Notes.Attach(new QNote { Id = 8675311 })
        );
        db.Pairs.Add(new QPair { A = 1 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Contains("8675311", error.Message, StringComparison.Ordinal);
        Assert.NotEmpty(log.Lines(LogLevel.Warning));
    }

    // ------------------------------------------------------------------ A24

    [Fact]
    public async Task a24_publishing_the_data_test_app_with_native_aot_reports_zero_trim_and_aot_warnings()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux()
                && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
                    == System.Runtime.InteropServices.Architecture.X64,
            "the check publishes for linux-x64"
        );
        string? found = AppContext.BaseDirectory;
        while (found is not null && !File.Exists(Path.Combine(found, "src", "Darkraise", "Darkraise.csproj")))
            found = Path.GetDirectoryName(found);
        string root = found ?? throw new InvalidOperationException("The repository root was not found.");
        string output = Path.Combine(Path.GetTempPath(), "drt-qa-aot-" + Guid.NewGuid().ToString("N"));
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = root,
        };
        foreach (
            string argument in new[]
            {
                "publish",
                Path.Combine("tests", "Darkraise.Data.AotTests", "Darkraise.Data.AotTests.csproj"),
                "-c",
                "Release",
                "-r",
                "linux-x64",
                "-o",
                output,
                "-m:2",
                "--nologo",
                "-v",
                "minimal",
                "-clp:Summary",
                "--disable-build-servers",
            }
        )
            start.ArgumentList.Add(argument);
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
            Task<string> standard = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(25));
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            string text = await standard + await errors;

            Assert.True(process.ExitCode == 0, "the publish failed:\n" + text);
            Assert.DoesNotMatch(@"warning (IL|AOT)\d+", text);
            Assert.Contains("0 Warning(s)", text, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(output, "darkraise-data-tests")), "the native binary is published");
        }
        finally
        {
            if (Directory.Exists(output))
                Directory.Delete(output, recursive: true);
        }
    }
}
