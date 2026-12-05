using System.Data;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class LoggingTests
{
    private const string Secret = "secret-body-7f3a";
    private const int SecretKey = 987654;

    private readonly CapturingLogger log = new();

    private static StatementResult Stamped() =>
        new(
            1,
            [
                [1L],
            ]
        );

    private DbContextOptions<TContext> Options<TContext>(ScriptedSource source, bool sensitive = false, int retries = -1)
        where TContext : DbContext
    {
        DbContextOptionsBuilder<TContext> builder = new DbContextOptionsBuilder<TContext>()
            .UseProvider(new ScriptedProvider(source))
            .UseLogger(log)
            .EnableSensitiveDataLogging(sensitive);
        if (retries >= 0)
            builder.EnableRetryOnFailure(retries).UseRetryClock(() => 0.5, (_, _) => Task.CompletedTask);
        return builder.Options;
    }

    private IEnumerable<string> Lines(LogLevel level) =>
        log.Entries.Where(entry => entry.Level == level).Select(entry => entry.Message);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commands_logged_at_information(bool sensitive)
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Stamped(), Stamped()),
            ScriptStep.Ok(),
            ScriptStep.Rows(new StatementResult(0), Stamped()),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Options<SavingContext>(source, sensitive));
        context.Stamp.AddRange(new Stamp { Id = 1, Label = Secret }, new Stamp { Id = 2, Label = "two" });
        await context.SaveChangesAsync();

        string[] lines = [.. Lines(LogLevel.Information)];
        Assert.All(lines, line => Assert.StartsWith("Executed (", line, StringComparison.Ordinal));
        Assert.Contains(lines, line => line.EndsWith("BEGIN", StringComparison.Ordinal));
        string batch = Assert.Single(lines, line => line.Contains("INSERT", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.EndsWith("COMMIT", StringComparison.Ordinal));
        if (sensitive)
        {
            Assert.Contains("$1=", batch, StringComparison.Ordinal);
            Assert.Contains(Secret, batch, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("[Parameters: ?, ?]", batch, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, batch, StringComparison.Ordinal);
        }

        log.Entries.Clear();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        context.Stamp.Add(new Stamp { Id = 3 });
        await context.SaveChangesAsync();
        await transaction.CommitAsync();

        lines = [.. Lines(LogLevel.Information)];
        Assert.Contains(lines, line => line.EndsWith("BEGIN", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("SAVEPOINT darkraise_save_1", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.EndsWith("COMMIT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Failures_logged()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("23505", 0, constraint: "UX_Note_Body")));
        await using var context = new SavingContext(Options<SavingContext>(source));
        context.Stamp.Add(new Stamp { Id = 1 });

        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        context.ChangeTrackerClear(failed);

        string error = Assert.Single(Lines(LogLevel.Error));
        Assert.StartsWith("Failed (", error, StringComparison.Ordinal);
        Assert.Contains("DatabaseServerException 23505", error, StringComparison.Ordinal);
        Assert.Contains("constraint=UX_Note_Body", error, StringComparison.Ordinal);
        string warning = Assert.Single(Lines(LogLevel.Warning));
        Assert.Contains("failed: rolled back; IsTransient=False, OutcomeUnknown=False", warning, StringComparison.Ordinal);

        log.Entries.Clear();
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    2,
                    [
                        [1L],
                    ]
                )
            )
        );
        context.Stamp.Add(new Stamp { Id = 2 });
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync());
        Assert.Contains(": committed;", Assert.Single(Lines(LogLevel.Warning)), StringComparison.Ordinal);

        log.Entries.Clear();
        source.Enqueue(ScriptStep.Fail(Errors.Broken()));
        context.Stamp.Add(new Stamp { Id = 3 });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Contains(": outcome unknown;", Assert.Single(Lines(LogLevel.Warning)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retry_logged()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Transient()), ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Options<SavingContext>(source, retries: 3));
        context.Stamp.Add(new Stamp { Id = 1 });

        await context.SaveChangesAsync();

        Assert.Contains(
            "Retry 1 of 3 in 1050 ms after DatabaseConnectionException -",
            Lines(LogLevel.Warning).Where(line => line.StartsWith("Retry", StringComparison.Ordinal))
        );
    }

    [Fact]
    public async Task Model_logged_at_debug()
    {
        var source = new ScriptedSource();
        await using var context = new DebugModelContext(Options<DebugModelContext>(source));

        context.Graded.Attach(new Graded { Id = 1 });

        string line = Assert.Single(Lines(LogLevel.Debug));
        Assert.StartsWith("Model built for DebugModelContext:", line, StringComparison.Ordinal);
        Assert.Contains(context.GetModel().ToDebugString(), line, StringComparison.Ordinal);
        Assert.Contains("table Graded", line, StringComparison.Ordinal);
        Assert.Contains("Property Level column Level", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disposal_rollback_logged()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(0), Stamped()),
            ScriptStep.Ok(),
            ScriptStep.Rows(new StatementResult(0), Stamped()),
            ScriptStep.Ok()
        );
        var context = new SavingContext(Options<SavingContext>(source));
        await using (await context.Database.BeginTransactionAsync())
        {
            context.Stamp.Add(new Stamp { Id = 1 });
            await context.SaveChangesAsync();
        }

        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.EndsWith(": ROLLBACK", Lines(LogLevel.Information).Last(), StringComparison.Ordinal);

        log.Entries.Clear();
        await using (await context.Database.BeginTransactionAsync()) { }
        Assert.Empty(Lines(LogLevel.Information));

        await context.Database.BeginTransactionAsync();
        context.Stamp.Add(new Stamp { Id = 2 });
        await context.SaveChangesAsync();
        log.Entries.Clear();
        await context.DisposeAsync();
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.EndsWith(": ROLLBACK", Assert.Single(Lines(LogLevel.Information)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logged_outcome_does_not_read_the_message()
    {
        var trigger = new DatabaseServerException(
            "ERROR P0001: the save committed",
            "P0001",
            "ERROR",
            "the save committed",
            statementIndex: 1
        );
        var source = new ScriptedSource(ScriptStep.Fail(trigger, completedStatements: 1), ScriptStep.Ok());
        await using var context = new SavingContext(Options<SavingContext>(source));
        context.Stamp.AddRange(new Stamp { Id = 1 }, new Stamp { Id = 2 });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Contains(": rolled back;", Assert.Single(Lines(LogLevel.Warning)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rent_failure_not_blamed_on_an_earlier_command()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Stamped()));
        await using var context = new SavingContext(Options<SavingContext>(source));
        context.Stamp.Add(new Stamp { Id = 1 });
        await context.SaveChangesAsync();
        log.Entries.Clear();

        source.RentFailure = Errors.Transient();
        context.Stamp.Add(new Stamp { Id = 2 });
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.DoesNotContain(Lines(LogLevel.Error), line => line.Contains("INSERT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Quoted_values_escaped_and_capped_when_sensitive()
    {
        const string Forged = "x\r\n2026-12-03 [ERR] forged";
        const string Escaped = @"x\r\n2026-12-03 [ERR] forged";
        string wide = new('k', 1000);
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [1, new DateTime(2026, 12, 3), Forged, new DateTime(2026, 12, 3)],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Options<SavingContext>(source, sensitive: true));
        context.Coded.Attach(new Coded { Code = Forged });
        context.Coded.Attach(new Coded { Code = wide });

        InvalidOperationException conflict = Assert.Throws<InvalidOperationException>(() =>
            context.Coded.Attach(new Coded { Code = Forged })
        );
        InvalidOperationException capped = Assert.Throws<InvalidOperationException>(() =>
            context.Coded.Attach(new Coded { Code = wide })
        );
        InvalidOperationException column = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.Mooded.FindAsync(1)
        );

        foreach (InvalidOperationException error in new[] { conflict, column })
        {
            Assert.DoesNotContain("\n", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("\r", error.Message, StringComparison.Ordinal);
            Assert.Contains(Escaped, error.Message, StringComparison.Ordinal);
        }
        Assert.Contains("'…(+744 chars)", capped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(wide, capped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_values_when_sensitive_logging_is_off()
    {
        List<string> texts = await ExerciseAsync(sensitive: false);

        Assert.All(texts, text => Assert.DoesNotContain(Secret, text, StringComparison.Ordinal));
        Assert.All(
            texts,
            text =>
                Assert.DoesNotContain(
                    SecretKey.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    text,
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public async Task Values_when_sensitive_logging_is_on()
    {
        List<string> texts = await ExerciseAsync(sensitive: true);

        Assert.Contains(
            texts,
            text => text.Contains(SecretKey.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
        );
        Assert.Contains(texts, text => text.Contains(Secret, StringComparison.Ordinal));
    }

    // Adds, saves, finds, conflicts (identity and unique) and fails with the distinctive values; returns every log line,
    // exception message and ToString the test produced.
    private async Task<List<string>> ExerciseAsync(bool sensitive)
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [1L],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [SecretKey + 1, Secret, 2L],
                    ]
                )
            ),
            ScriptStep.Fail(Errors.Server("23505", 0, constraint: "UX_Stamp_Label")),
            ScriptStep.Rows(new StatementResult(0))
        );
        await using var context = new SavingContext(Options<SavingContext>(source, sensitive));
        List<string> texts = [];
        var saved = new Stamp { Id = SecretKey, Label = Secret };
        EntityEntry<Stamp> entry = context.Stamp.Add(saved);
        texts.Add(entry.ToString()!);
        texts.Add(context.ToString()!);
        await context.SaveChangesAsync();
        Stamp? found = await context.Stamp.FindAsync(SecretKey + 1);
        texts.Add(found!.ToString()!);

        InvalidOperationException identity = Assert.Throws<InvalidOperationException>(() =>
            context.Stamp.Attach(new Stamp { Id = SecretKey })
        );
        texts.Add(identity.Message);

        context.Stamp.Add(new Stamp { Id = SecretKey + 2, Label = Secret });
        DbUpdateException unique = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        texts.Add(unique.Message);
        texts.Add(unique.ToString());
        context.ChangeTrackerClear(unique);

        saved.Label = "changed";
        DbUpdateConcurrencyException conflict = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );
        texts.Add(conflict.Message);
        texts.AddRange(conflict.Entries.Select(e => e.ToString()!));
        texts.AddRange(log.Entries.Select(e => e.Message));
        texts.AddRange(log.Entries.Where(e => e.Exception is not null).Select(e => e.Exception!.ToString()));
        return texts;
    }

    // An unnamed value of an enum stored as an integer is a valid value (only one outside the underlying type fails),
    // and one stored as text is read by name: the unknown name below is the read side of an unnamed value.
    [Fact]
    public async Task Out_of_range_enum_shown_only_when_sensitive()
    {
        foreach (bool sensitive in new[] { false, true })
        {
            var source = new ScriptedSource(
                ScriptStep.Rows(
                    new StatementResult(
                        1,
                        [
                            [1, 1, (short)300],
                        ]
                    )
                )
            );
            await using var context = new LoggedModelContext(Options<LoggedModelContext>(source, sensitive));

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await context.Graded.FindAsync(1)
            );

            Assert.Equal(sensitive, error.Message.Contains("300", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Read_back_value_shown_only_when_sensitive()
    {
        foreach (bool sensitive in new[] { false, true })
        {
            var source = new ScriptedSource(
                ScriptStep.Rows(
                    new StatementResult(
                        1,
                        [
                            [(short)300],
                        ]
                    )
                )
            );
            await using var context = new LoggedModelContext(Options<LoggedModelContext>(source, sensitive));
            context.Ranked.Add(new Ranked { Id = 1 });

            DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

            Assert.Equal(sensitive, error.Message.Contains("(300)", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Unknown_enum_name_shown_only_when_sensitive()
    {
        foreach (bool sensitive in new[] { false, true })
        {
            var source = new ScriptedSource(
                ScriptStep.Rows(
                    new StatementResult(
                        1,
                        [
                            [1, new DateTime(2026, 12, 3), "Grumpy-9c2e", new DateTime(2026, 12, 3)],
                        ]
                    )
                )
            );
            await using var context = new SavingContext(Options<SavingContext>(source, sensitive));

            InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await context.Mooded.FindAsync(1)
            );

            Assert.Equal(sensitive, error.Message.Contains("Grumpy-9c2e", StringComparison.Ordinal));
        }
    }

    public enum Level : byte
    {
        Low = 1,
    }

    public enum Grade
    {
        Pass = 1,
    }

    public sealed class Graded
    {
        public int Id { get; set; }

        public Level Level { get; set; } = Level.Low;

        public Grade Grade { get; set; } = Grade.Pass;
    }

    public sealed class Ranked
    {
        public int Id { get; set; }

        public Level Rank { get; set; }
    }

    public sealed class LoggedModelContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Graded> Graded => Set<Graded>();

        public DbSet<Ranked> Ranked => Set<Ranked>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Graded>(graded => graded.Property(g => g.Id).ValueGeneratedNever());
            modelBuilder.Entity<Ranked>(ranked =>
            {
                ranked.Property(r => r.Id).ValueGeneratedNever();
                ranked.Property(r => r.Rank).ValueGeneratedOnAdd();
            });
        }
    }

    // Used by one test only: the model table builds a context type's model once per process.
    public sealed class DebugModelContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Graded> Graded => Set<Graded>();
    }

    private sealed class CapturingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public string CategoryName => "test";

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
    }
}

internal static class LoggingTestExtensions
{
    // A failed save leaves its entries as they were; the identity tests go on with the failed entry detached.
    public static void ChangeTrackerClear(this DbContext context, DbUpdateException error)
    {
        foreach (EntityEntry entry in error.Entries)
            entry.State = EntityState.Detached;
    }
}
