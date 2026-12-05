using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class FailedSaveTests
{
    private static readonly DateTime Utc = new(2026, 12, 3, 1, 2, 3, DateTimeKind.Utc);

    [Theory]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("insert")]
    public async Task Zero_rows_is_a_concurrency_failure(string failing)
    {
        // Statements run deletes, updates, inserts: the updated stamp, then the target's insert, or the target's
        // delete first.
        ScriptStep answer = failing switch
        {
            "update" => ScriptStep.Rows(
                new StatementResult(
                    0,
                    [
                        [0L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )
            ),
            "delete" => ScriptStep.Rows(
                new StatementResult(0),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )
            ),
            _ => ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                ),
                new StatementResult(0)
            ),
        };
        var source = new ScriptedSource(answer, ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var updated = new Stamp { Id = 7301 };
        context.Stamp.Attach(updated);
        updated.Label = "x";
        var target = new Stamp { Id = 7302 };
        if (failing == "delete")
        {
            context.Stamp.Attach(target);
            context.Stamp.Remove(target);
        }
        else
        {
            context.Stamp.Add(target);
        }

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(failing == "update" ? updated : target, Assert.Single(error.Entries).Entity);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.DoesNotContain(source.Sent, trip => trip.Contains("COMMIT"));
        Assert.Contains("Stamp", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("730", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failing_rollback_keeps_the_original_failure()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    0,
                    [
                        [0L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )
            ),
            ScriptStep.Fail(Errors.Broken())
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var updated = new Stamp { Id = 1 };
        context.Stamp.Attach(updated);
        updated.Label = "x";
        context.Stamp.Add(new Stamp { Id = 2 });

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(updated, Assert.Single(error.Entries).Entity);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Server_error_maps_to_its_statement()
    {
        DatabaseServerException unique = Errors.Server("23505", statementIndex: 1);
        var source = new ScriptedSource(ScriptStep.Fail(unique, completedStatements: 1), ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        Stamp[] stamps = [new() { Id = 1 }, new() { Id = 2 }, new() { Id = 3 }];
        context.Stamp.AddRange(stamps);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(stamps[1], Assert.Single(error.Entries).Entity);
        Assert.Same(unique, error.InnerException);

        var all = new ScriptedSource(ScriptStep.Fail(Errors.Server("23505", null)), ScriptStep.Ok());
        await using var second = new SavingContext(Scripted.Options<SavingContext>(all));
        second.Stamp.AddRange(new Stamp { Id = 1 }, new Stamp { Id = 2 });
        DbUpdateException every = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Equal(2, every.Entries.Count);

        var large = new ScriptedSource(
            ScriptStep.Rows([
                .. Enumerable
                    .Range(0, 1000)
                    .Select(_ => new StatementResult(
                        1,
                        [
                            [0L],
                        ]
                    )),
            ]),
            ScriptStep.Fail(Errors.Server("23505", statementIndex: 2), completedStatements: 2),
            ScriptStep.Ok()
        );
        await using var third = new SavingContext(Scripted.Options<SavingContext>(large));
        Stamp[] many = [.. Enumerable.Range(1, 1005).Select(i => new Stamp { Id = i })];
        third.Stamp.AddRange(many);
        DbUpdateException mapped = await Assert.ThrowsAsync<DbUpdateException>(() => third.SaveChangesAsync());
        Assert.Same(many[1002], Assert.Single(mapped.Entries).Entity);
    }

    [Fact]
    public async Task Lone_command_error_maps_to_its_entry()
    {
        var source = new ScriptedSource(ScriptStep.Fail(Errors.Server("23505", null)));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.Equal(1, source.RoundTrips);
    }

    public static TheoryData<string> Failures() => new() { "zero-rows", "unique", "broken", "commit" };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Failed_save_leaves_the_tracker_unchanged(string failure)
    {
        ScriptStep first = failure switch
        {
            "zero-rows" => ScriptStep.Rows(
                new StatementResult(
                    0,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(1)
            ),
            "unique" => ScriptStep.Fail(Errors.Server("23505", 2), completedStatements: 2),
            "broken" => ScriptStep.Fail(Errors.Broken()),
            _ => ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(1)
            ),
        };
        // A broken connection sends no ROLLBACK, so its script has no answer for one.
        var source = new ScriptedSource(first);
        if (failure != "broken")
            source.Enqueue(failure == "commit" ? ScriptStep.Fail(Errors.Server("40001", null)) : ScriptStep.Ok());
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var updated = new Stamp { Id = 1 };
        context.Stamp.Attach(updated);
        updated.Label = "x";
        var added = new Stamp { Id = 2 };
        context.Stamp.Add(added);
        var tag = new Tag { Name = "t" };
        context.Tag.Add(tag);
        Guid tagId = tag.Id;
        context.StateManager.DetectChanges();
        var before = context
            .StateManager.Pending()
            .Select(e => (e.Entity, e.State, e.Snapshot?.ToArray(), e.ToWrite.ToArray()))
            .ToList();

        await Assert.ThrowsAnyAsync<DatabaseException>(() => context.SaveChangesAsync());

        var after = context
            .StateManager.Pending()
            .Select(e => (e.Entity, e.State, e.Snapshot?.ToArray(), e.ToWrite.ToArray()))
            .ToList();
        Assert.Equal(before.Count, after.Count);
        for (int i = 0; i < before.Count; i++)
        {
            Assert.Same(before[i].Entity, after[i].Entity);
            Assert.Equal(before[i].State, after[i].State);
            Assert.Equal(before[i].Item3, after[i].Item3);
            Assert.Equal(before[i].Item4, after[i].Item4);
        }
        Assert.Equal(0L, updated.Version);
        Assert.Equal(0L, added.Version);
        Assert.Equal(tagId, tag.Id);

        int sent = source.RoundTrips;
        IReadOnlyList<string> statements = source.Sent[0];
        var parameters = source.Parameters.Take(3).ToList();
        source.Enqueue(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [9L],
                    ]
                ),
                new StatementResult(1)
            ),
            ScriptStep.Ok()
        );
        Assert.Equal(3, await context.SaveChangesAsync());
        Assert.Equal(statements, source.Sent[sent]);
        Assert.Equal(parameters, source.Parameters.Skip(source.Parameters.Count - 3).ToList());
    }

    public static TheoryData<DateTimeKind, string> BadKinds() =>
        new()
        {
            { DateTimeKind.Local, "Created" },
            { DateTimeKind.Unspecified, "Created" },
            { DateTimeKind.Utc, "Plain" },
            { DateTimeKind.Utc, "Day" },
        };

    [Theory]
    [MemberData(nameof(BadKinds))]
    public async Task Bad_values_fail_before_io(DateTimeKind kind, string property)
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var value = new DateTime(2026, 12, 3, 0, 0, 0, kind);
        object entity =
            property == "Created"
                ? new Note { Body = "b", Created = value }
                : new Mooded
                {
                    Id = 1,
                    Mood = Mood.Calm,
                    Plain = property == "Plain" ? value : default,
                    Day = property == "Day" ? value : default,
                };
        context.AddRange(entity);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(entity, Assert.Single(error.Entries).Entity);
        Assert.Contains(property, error.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<ArgumentException>(error.InnerException);
        Assert.Equal(0, source.RoundTrips);
    }

    [Fact]
    public async Task Unnamed_enum_fails_before_io()
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var mooded = new Mooded { Id = 1, Mood = (Mood)7 };
        context.Mooded.Add(mooded);

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(mooded, Assert.Single(error.Entries).Entity);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(0, source.RoundTrips);
    }

    [Fact]
    public async Task Read_back_failure_rolls_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [null],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [0L],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var first = new Stamp { Id = 1 };
        context.Stamp.AddRange(first, new Stamp { Id = 2 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Same(first, Assert.Single(error.Entries).Entity);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Equal(["ROLLBACK"], source.Sent[^1]);
        Assert.Equal(EntityState.Added, context.Entry(first).State);

        var keys = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [5, Utc],
                    ]
                ),
                new StatementResult(
                    1,
                    [
                        [6, Utc],
                    ]
                )
            ),
            ScriptStep.Ok()
        );
        await using var second = new SavingContext(Scripted.Options<SavingContext>(keys));
        second.Note.Attach(new Note { Id = 5, Body = "tracked" });
        var clash = new Note { Body = "a" };
        second.Note.AddRange(clash, new Note { Body = "b" });
        DbUpdateException conflict = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Same(clash, Assert.Single(conflict.Entries).Entity);
        Assert.Equal(["ROLLBACK"], keys.Sent[^1]);
        Assert.Equal(0, clash.Id);
    }

    [Theory]
    [InlineData("two-rows")]
    [InlineData("null-read-back")]
    public async Task Lone_command_check_failure_after_its_commit(string failure)
    {
        StatementResult result =
            failure == "two-rows"
                ? new StatementResult(
                    2,
                    [
                        [3L],
                        [3L],
                    ]
                )
                : new StatementResult(
                    1,
                    [
                        [null],
                    ]
                );
        var source = new ScriptedSource(ScriptStep.Rows(result));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);

        DbUpdateException error = await Assert.ThrowsAnyAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(failure == "two-rows", error is DbUpdateConcurrencyException);
        if (failure == "null-read-back")
            Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Contains("the save committed", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing of the save was written", error.Message, StringComparison.Ordinal);
        Assert.False(error.IsTransient);
        Assert.False(error.OutcomeUnknown);
        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Detached, context.Entry(stamp).State);
        Assert.Equal(0L, stamp.Version);
        Assert.Equal(0, await context.SaveChangesAsync());
        Assert.Equal(1, source.RoundTrips);
    }

    [Fact]
    public async Task Disposed_reader_is_not_a_value_that_does_not_fit()
    {
        var disposed = new ObjectDisposedException(nameof(RowReader));
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [disposed],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Add(stamp);

        ObjectDisposedException error = await Assert.ThrowsAsync<ObjectDisposedException>(() => context.SaveChangesAsync());

        Assert.Same(disposed, error);
        Assert.Equal(EntityState.Added, context.Entry(stamp).State);
    }

    [Fact]
    public async Task Lone_command_zero_rows_wrote_nothing()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0)));
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 1 };
        context.Stamp.Attach(stamp);
        stamp.Label = "x";

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Contains("Nothing of the save was written", error.Message, StringComparison.Ordinal);
        Assert.Same(stamp, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Modified, context.Entry(stamp).State);
    }

    [Theory]
    [InlineData("lone")]
    [InlineData("commit")]
    public async Task Failure_message_follows_an_unknown_outcome(string where)
    {
        var source =
            where == "lone"
                ? new ScriptedSource(ScriptStep.Fail(Errors.Broken()))
                : new ScriptedSource(
                    ScriptStep.Rows(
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
                    ),
                    ScriptStep.Fail(Errors.Broken())
                );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        context.Stamp.Add(new Stamp { Id = 1 });
        if (where == "commit")
            context.Stamp.Add(new Stamp { Id = 2 });

        DbUpdateException error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.True(error.OutcomeUnknown);
        Assert.DoesNotContain("wrote nothing", error.Message, StringComparison.Ordinal);
        Assert.Contains("unknown", error.Message, StringComparison.Ordinal);

        var known = new ScriptedSource(ScriptStep.Fail(Errors.Server("23505", null)));
        await using var other = new SavingContext(Scripted.Options<SavingContext>(known));
        other.Stamp.Add(new Stamp { Id = 1 });
        DbUpdateException failed = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        Assert.Contains("wrote nothing", failed.Message, StringComparison.Ordinal);
    }
}
