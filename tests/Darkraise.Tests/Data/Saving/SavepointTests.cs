using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class SavepointTests
{
    private static StatementResult Done() => new(0);

    private static StatementResult Stamped() =>
        new(
            1,
            [
                [1L],
            ]
        );

    private static bool IsRollbackTo(string statement) => statement.StartsWith("ROLLBACK TO SAVEPOINT", StringComparison.Ordinal);

    [Fact]
    public async Task Each_save_has_its_own_savepoint()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(), Stamped()),
            ScriptStep.Rows(Done(), Done(), Stamped(), Stamped()),
            ScriptStep.Rows(Done(), new StatementResult(0)),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();

        context.Stamp.Add(new Stamp { Id = 1 });
        Assert.Equal(1, await context.SaveChangesAsync());
        context.Stamp.AddRange(new Stamp { Id = 2 }, new Stamp { Id = 3 });
        Assert.Equal(2, await context.SaveChangesAsync());
        Assert.Null(await context.Stamp.FindAsync(99));
        await transaction.CommitAsync();

        Assert.Equal(4, source.RoundTrips);
        Assert.Equal(3, source.Sent[0].Count);
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1"], source.Sent[0].Take(2));
        Assert.StartsWith("INSERT", source.Sent[0][2], StringComparison.Ordinal);
        Assert.Equal(4, source.Sent[1].Count);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[1].Take(2));
        Assert.Equal(2, source.Sent[2].Count);
        Assert.Equal("RELEASE SAVEPOINT darkraise_save_2", source.Sent[2][0]);
        Assert.StartsWith("SELECT", source.Sent[2][1], StringComparison.Ordinal);
        Assert.Equal(["COMMIT"], source.Sent[3]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_save_rolls_back_to_its_savepoint(bool cancelled)
    {
        using var cancellation = new CancellationTokenSource();
        ScriptStep zeroRows = ScriptStep.Rows(Done(), new StatementResult(0), Stamped());
        DatabaseServerException unique = Errors.Server("23505", 3);
        // The rollback's answer refuses a cancelled token, so it succeeds only when sent with none.
        var source = new ScriptedSource(
            cancelled
                ? ScriptStep.CancelThen(cancellation, ScriptStep.Throw(new OperationCanceledException(cancellation.Token)))
                : zeroRows,
            ScriptStep.BareCancelBuffered(ScriptStep.Ok()),
            ScriptStep.Rows(Done(), Done(), Stamped()),
            ScriptStep.Fail(unique, completedStatements: 3),
            ScriptStep.Ok(),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var updated = new Stamp { Id = 1 };
        context.Stamp.Attach(updated);
        updated.Label = "changed";
        var added = new Stamp { Id = 2 };
        context.Stamp.Add(added);

        if (cancelled)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(cancellation.Token));
        }
        else
        {
            DbUpdateConcurrencyException conflict = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                context.SaveChangesAsync()
            );
            Assert.Same(updated, Assert.Single(conflict.Entries).Entity);
        }

        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[1]);
        Assert.Equal(EntityState.Modified, context.Entry(updated).State);
        Assert.Equal(EntityState.Added, context.Entry(added).State);

        context.Entry(updated).State = EntityState.Detached;
        Assert.Equal(1, await context.SaveChangesAsync());
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[2].Take(2));
        Assert.Equal(EntityState.Unchanged, context.Entry(added).State);

        var first = new Stamp { Id = 4 };
        var second = new Stamp { Id = 5 };
        context.Stamp.AddRange(first, second);
        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(unique, failed.InnerException);
        Assert.Same(second, Assert.Single(failed.Entries).Entity);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_2", "SAVEPOINT darkraise_save_3"], source.Sent[3].Take(2));
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_3"], source.Sent[4]);

        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], source.Sent[^1]);
        Assert.Equal(0, source.InUse);
    }

    [Theory]
    [InlineData("57014")]
    [InlineData("25P02")]
    public async Task Prefix_failure_does_not_undo_an_earlier_save(string sqlState)
    {
        DatabaseServerException cause = Errors.Server(sqlState, 0);
        var source = new ScriptedSource(
            ScriptStep.Rows(Done(), Stamped()),
            ScriptStep.Fail(cause),
            ScriptStep.Fail(Errors.Server("3B001", null)),
            ScriptStep.Ok()
        );
        var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var saved = new Stamp { Id = 1 };
        context.Stamp.Add(saved);
        await context.SaveChangesAsync();
        var pending = new Stamp { Id = 2 };
        context.Stamp.Add(pending);

        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(cause, failed.InnerException);
        Assert.StartsWith("The save of 1 entry (Stamp)", failed.Message, StringComparison.Ordinal);
        Assert.Same(pending, Assert.Single(failed.Entries).Entity);
        Assert.Equal(["RELEASE SAVEPOINT darkraise_save_1", "SAVEPOINT darkraise_save_2"], source.Sent[1].Take(2));
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_2"], source.Sent[2]);
        Assert.Single(source.Sent.SelectMany(trip => trip), IsRollbackTo);
        Assert.Equal(EntityState.Unchanged, context.Entry(saved).State);
        Assert.Equal(EntityState.Added, context.Entry(pending).State);

        int sent = source.RoundTrips;
        InvalidOperationException save = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        InvalidOperationException find = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.Stamp.FindAsync(42)
        );
        InvalidOperationException commit = await Assert.ThrowsAsync<InvalidOperationException>(() => transaction.CommitAsync());
        context.Entry(pending).State = EntityState.Detached;
        InvalidOperationException nothingToSave = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.SaveChangesAsync()
        );
        InvalidOperationException tracked = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.Stamp.FindAsync(1)
        );
        foreach (InvalidOperationException refused in new[] { save, find, commit, nothingToSave, tracked })
        {
            Assert.Same(cause, refused.InnerException);
            Assert.Contains(sqlState, refused.Message, StringComparison.Ordinal);
            Assert.Contains("3B001", refused.Message, StringComparison.Ordinal);
        }
        Assert.Equal(sent, source.RoundTrips);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        await transaction.RollbackAsync();
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Null(context.Database.CurrentTransaction);
        await context.DisposeAsync();
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task First_save_maps_a_statement_index_past_its_savepoint()
    {
        DatabaseServerException unique = Errors.Server("23505", 2);
        var source = new ScriptedSource(ScriptStep.Fail(unique, completedStatements: 2), ScriptStep.Ok(), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var first = new Stamp { Id = 1 };
        var second = new Stamp { Id = 2 };
        context.Stamp.AddRange(first, second);

        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_1"], source.Sent[0].Take(2));
        Assert.Same(second, Assert.Single(failed.Entries).Entity);
        Assert.Equal(["ROLLBACK TO SAVEPOINT darkraise_save_1"], source.Sent[1]);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Cancel_before_the_first_batch_is_written_rolls_nothing_back()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new ScriptedSource(ScriptStep.Rows(Done(), Stamped()), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);
        source.CancelOnBatch = cancellation;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => context.SaveChangesAsync(cancellation.Token));

        Assert.Equal(0, source.RoundTrips);
        source.CancelOnBatch = null;
        Assert.Equal(1, await context.SaveChangesAsync());
        await transaction.CommitAsync();
        Assert.Equal(["BEGIN", "SAVEPOINT darkraise_save_2"], source.Sent[0].Take(2));
        Assert.Equal(["COMMIT"], source.Sent[^1]);
        Assert.DoesNotContain(source.Sent.SelectMany(trip => trip), IsRollbackTo);
    }

    [Fact]
    public async Task Setter_failure_in_user_transaction()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                Done(),
                new StatementResult(
                    1,
                    [
                        [5, "boom"],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var context = new TouchyContext(Scripted.Options<TouchyContext>(source));
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync();
        var touchy = new Touchy();
        context.Touchy.Add(touchy);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Contains("were applied in the open transaction", error.Message, StringComparison.Ordinal);
        Assert.Contains("threw for 1 entry (Touchy)", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("the save committed", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("boom", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Same(touchy, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Detached, context.Entry(touchy).State);
        Assert.DoesNotContain(source.Sent.SelectMany(trip => trip), IsRollbackTo);

        await transaction.CommitAsync();
        Assert.Equal(["COMMIT"], source.Sent[^1]);
    }

    private sealed class TouchyContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Touchy> Touchy => Set<Touchy>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Touchy>(touchy => touchy.Property(t => t.Body).ValueGeneratedOnAddOrUpdate());
    }
}
