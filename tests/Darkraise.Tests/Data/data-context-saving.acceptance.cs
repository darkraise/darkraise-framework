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
    public async Task A2_guid_key_is_a_version_7_guid_as_soon_as_Add_returns_and_is_inserted_as_assigned()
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
    public async Task A4_an_update_sets_exactly_the_changed_column_and_an_unchanged_entity_sends_nothing()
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
    public async Task A5_every_cell_of_the_state_table_holds_for_an_int_key_and_a_guid_key()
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
    public async Task A5_entry_of_an_untracked_entity_is_detached_and_tracks_nothing()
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
}
