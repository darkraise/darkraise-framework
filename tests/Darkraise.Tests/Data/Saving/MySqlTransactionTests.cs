using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class MySqlTransactionTests
{
    private const string InsertPlate = "INSERT INTO `Plate` (`Id`, `Label`) VALUES (?, ?)";

    private static DatabaseServerException Deadlock(int statementIndex) =>
        new(
            "ERROR 40001 (1213): Deadlock found when trying to get lock; try restarting transaction",
            "40001",
            "ERROR",
            "Deadlock found when trying to get lock; try restarting transaction",
            isTransient: true,
            statementIndex: statementIndex,
            errorNumber: 1213
        );

    [Fact]
    public async Task Lost_transaction()
    {
        DatabaseServerException deadlock = Deadlock(statementIndex: 2);
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(0), new StatementResult(1)),
            ScriptStep.FailLosingTransaction(deadlock, completedStatements: 2),
            ScriptStep.Ok(),
            ScriptStep.Rows(new StatementResult(1))
        );
        await using var context = new PlateContext(Scripted.Options<PlateContext>(source, mySql: true));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        context.Add(new Plate { Id = 1, Label = "kept" });
        Assert.Equal(1, await context.SaveChangesAsync());
        var lost = new Plate { Id = 2, Label = "lost" };
        context.Add(lost);

        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(deadlock, failed.InnerException);
        Assert.Same(lost, Assert.Single(failed.Entries).Entity);
        Assert.Contains("the transaction was rolled back", failed.Message, StringComparison.Ordinal);
        Assert.Contains("RollbackAsync", failed.Message, StringComparison.Ordinal);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2", InsertPlate], source.Sent[1]);
        Assert.DoesNotContain(
            source.Sent.SelectMany(sent => sent),
            statement => statement.StartsWith("ROLLBACK TO", StringComparison.Ordinal)
        );
        Assert.Equal(EntityState.Added, context.Entry(lost).State);

        // The driver's refusal reaches the caller unchanged, before anything is written, until the rollback.
        InvalidOperationException save = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Contains("Call RollbackAsync", save.Message, StringComparison.Ordinal);
        InvalidOperationException find = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Set<Plate>().FindAsync(99).AsTask()
        );
        Assert.Contains("Call RollbackAsync", find.Message, StringComparison.Ordinal);
        Assert.Equal(2, source.RoundTrips);

        await transaction.RollbackAsync();
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal([InsertPlate], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Broken_session_from_connection_state()
    {
        // MySQL reports a session the server ended with an ordinary error packet: its severity says nothing.
        var killed = new DatabaseServerException(
            "ERROR 70100 (1927): Connection was killed",
            "70100",
            "ERROR",
            "Connection was killed",
            errorNumber: 1927
        );
        var source = new ScriptedSource(ScriptStep.FailBreaking(killed));
        var log = new CapturingLogger();
        DbContextOptions<PlateContext> options = new DbContextOptionsBuilder<PlateContext>()
            .UseProvider(new ScriptedProvider(source) { MySql = true })
            .UseLogger(log)
            .Options;
        await using (var context = new PlateContext(options))
        {
            IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
            await using (transaction)
            {
                await Assert.ThrowsAsync<DatabaseServerException>(() => context.Set<Plate>().FindAsync(1).AsTask());
            }
        }

        Assert.Single(source.Sent);
        Assert.DoesNotContain(
            source.Sent.SelectMany(sent => sent),
            statement => statement.StartsWith("ROLLBACK", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            log.Entries,
            entry => entry.Level == LogLevel.Information && entry.Message.EndsWith(": ROLLBACK", StringComparison.Ordinal)
        );
        Assert.Equal(0, source.InUse);
    }

    private sealed class CapturingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (Entries)
                Entries.Add((level, message));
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

public sealed class Plate
{
    public int Id { get; set; }

    public string Label { get; set; } = "";
}

public sealed class PlateContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Plate>(plate => plate.Property(p => p.Id).ValueGeneratedNever());
    }
}
