using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class OutcomeTests
{
    public static TheoryData<string, bool, bool> Cases() =>
        new()
        {
            { "rent", true, false },
            { "broken-batch", true, false },
            { "protocol-batch", false, false },
            { "fatal-batch", true, false },
            { "commit-40001", true, false },
            { "commit-broken", false, true },
            { "lone-broken", false, true },
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Outcome_table(string where, bool isTransient, bool outcomeUnknown)
    {
        ScriptStep batch = ScriptStep.Rows(
            new StatementResult(
                1,
                [
                    [1L],
                ]
            ),
            new StatementResult(
                1,
                [
                    [1L],
                ]
            )
        );
        var source = where switch
        {
            "broken-batch" => new ScriptedSource(ScriptStep.Fail(Errors.Broken())),
            "protocol-batch" => new ScriptedSource(ScriptStep.Fail(Errors.Protocol())),
            "fatal-batch" => new ScriptedSource(
                ScriptStep.Fail(Errors.Server("57P01", null, severity: "FATAL")),
                ScriptStep.Ok()
            ),
            "commit-40001" => new ScriptedSource(batch, ScriptStep.Fail(Errors.Server("40001", null)), ScriptStep.Ok()),
            "commit-broken" => new ScriptedSource(batch, ScriptStep.Fail(Errors.Broken())),
            "lone-broken" => new ScriptedSource(ScriptStep.Fail(Errors.Broken())),
            _ => new ScriptedSource(),
        };
        if (where == "rent")
            source.RentFailure = Errors.Transient();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        context.Stamp.Add(new Stamp { Id = 1 });
        if (where is not ("lone-broken" or "rent"))
            context.Stamp.Add(new Stamp { Id = 2 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(isTransient, error.IsTransient);
        Assert.Equal(outcomeUnknown, error.OutcomeUnknown);
        Assert.IsAssignableFrom<DatabaseException>(error.InnerException);
    }

    [Fact]
    public async Task Find_corrects_a_broken_connection()
    {
        DatabaseConnectionException broken = Errors.Broken();
        var source = new ScriptedSource(ScriptStep.Fail(broken));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));

        DatabaseConnectionException corrected = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await context.Stamp.FindAsync(1)
        );

        Assert.True(corrected.IsTransient);
        Assert.False(corrected.OutcomeUnknown);
        Assert.Same(broken, corrected.InnerException);

        DatabaseConnectionException transient = Errors.Transient();
        var refused = new ScriptedSource(ScriptStep.Fail(transient));
        await using var second = new SavingContext(Scripted.Options<SavingContext>(refused));
        DatabaseConnectionException same = await Assert.ThrowsAsync<DatabaseConnectionException>(async () =>
            await second.Stamp.FindAsync(1)
        );
        Assert.Same(transient, same);

        var timeout = new DatabaseTimeoutException("The command timed out.", isTransient: false, outcomeUnknown: true);
        var slow = new ScriptedSource(ScriptStep.Fail(timeout));
        await using var third = new SavingContext(Scripted.Options<SavingContext>(slow));
        DatabaseTimeoutException timedOut = await Assert.ThrowsAsync<DatabaseTimeoutException>(async () =>
            await third.Stamp.FindAsync(1)
        );
        Assert.NotSame(timeout, timedOut);
        Assert.False(timedOut.IsTransient);
        Assert.False(timedOut.OutcomeUnknown);
        Assert.Same(timeout, timedOut.InnerException);
    }

    [Fact]
    public async Task Setter_failure_after_commit()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(1),
                new StatementResult(
                    1,
                    [
                        [7L],
                    ]
                ),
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
        var removed = new Stamp { Id = 3 };
        context.Stamp.Attach(removed);
        context.Stamp.Remove(removed);
        var updated = new Stamp { Id = 1 };
        context.Stamp.Attach(updated);
        updated.Label = "x";
        var touchy = new Touchy();
        context.Touchy.Add(touchy);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Contains("the save committed", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("boom", error.Message, StringComparison.Ordinal);
        Assert.Same(touchy, Assert.Single(error.Entries).Entity);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(EntityState.Detached, context.Entry(touchy).State);
        Assert.Equal(EntityState.Unchanged, context.Entry(updated).State);
        Assert.Equal(7L, updated.Version);
        Assert.Equal(EntityState.Detached, context.Entry(removed).State);
        Assert.Equal(["COMMIT"], source.Sent[^1]);

        int rented = source.Rented;
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(rented, source.Rented);
    }

    [Fact]
    public async Task Lone_read_back_failure_after_commit()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [null],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Contains("the save committed", error.Message, StringComparison.Ordinal);
        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Detached, context.Entry(stamp).State);
    }

    [Fact]
    public async Task Lone_statement_error_before_ready_is_a_failed_save()
    {
        DatabaseServerException deferred = Errors.Server("23505", null);
        var source = new ScriptedSource(ScriptStep.Fail(deferred, completedStatements: 1));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(deferred, error.InnerException);
        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Equal(EntityState.Added, context.Entry(stamp).State);
    }

    private sealed class TouchyContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Stamp> Stamp => Set<Stamp>();

        public DbSet<Touchy> Touchy => Set<Touchy>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Stamp>(stamp =>
            {
                stamp.Property(s => s.Id).ValueGeneratedNever();
                stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
            });
            modelBuilder.Entity<Touchy>(touchy => touchy.Property(t => t.Body).ValueGeneratedOnAddOrUpdate());
        }
    }
}
