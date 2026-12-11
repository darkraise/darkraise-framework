using Darkraise.Data.ChangeTracking;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class FindTests
{
    [Theory]
    [InlineData(EntityState.Added)]
    [InlineData(EntityState.Unchanged)]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task Tracked_key_returns_instance_without_io(EntityState state)
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        var stamp = new Stamp { Id = 4 };
        context.Entry(stamp).State = state;

        Stamp? found = await context.Stamp.FindAsync(4);

        Assert.Same(stamp, found);
        Assert.Same(stamp, await context.FindAsync<Stamp>([4], CancellationToken.None));
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Untracked_key_selects_by_key()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [3, "a", 7L],
                    ]
                )
            ),
            ScriptStep.Rows(new StatementResult(0, [])),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [1, 2, "v"],
                    ]
                )
            )
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));
        using var cancellation = new CancellationTokenSource();

        Stamp? found = await context.Stamp.FindAsync([3], cancellation.Token);

        Assert.NotNull(found);
        Assert.Equal((3, "a", 7L), (found.Id, found.Label, found.Version));
        Assert.Equal(EntityState.Unchanged, context.Entry(found).State);
        Assert.Equal(["SELECT \"Id\", \"Label\", \"Version\" FROM \"Stamp\" WHERE \"Id\" = $1"], source.Sent[0]);
        Assert.Equal([(global::Darkraise.Data.Drivers.ScalarKind.Int32, (object?)3)], source.Parameters[0]);
        Assert.Same(found, await context.Stamp.FindAsync(3));
        Assert.Equal(1, source.RoundTrips);

        Assert.Null(await context.Stamp.FindAsync(5));
        Assert.Equal(2, source.RoundTrips);
        Assert.False(
            context.StateManager.TryGetTracked(
                context.Stamp.GetEntityType(),
                Darkraise.Data.Metadata.ScalarValue.From(5),
                out Stamp? _
            )
        );

        Pair? pair = await context.FindAsync<Pair>(1, 2);
        Assert.NotNull(pair);
        Assert.Equal((1, 2, "v"), (pair.A, pair.B, pair.Value));
        Assert.Equal(["SELECT \"A\", \"B\", \"Value\" FROM \"Pair\" WHERE \"A\" = $1 AND \"B\" = $2"], source.Sent[2]);
        Assert.Equal(
            [(global::Darkraise.Data.Drivers.ScalarKind.Int32, (object?)1), (global::Darkraise.Data.Drivers.ScalarKind.Int32, 2)],
            source.Parameters[2]
        );
        Assert.Equal(EntityState.Unchanged, context.Entry(pair).State);
    }

    public static TheoryData<object?[]> WrongKeys() =>
        new()
        {
            Array.Empty<object?>(),
            new object?[] { 3, 4 },
            new object?[] { 3L },
            new object?[] { "3" },
            new object?[] { null },
        };

    [Theory]
    [MemberData(nameof(WrongKeys))]
    public async Task Wrong_key_values_throw_before_io(object?[] keyValues)
    {
        var source = new ScriptedSource();
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => context.Stamp.FindAsync(keyValues).AsTask());

        Assert.Contains("Stamp", error.Message, StringComparison.Ordinal);
        Assert.Contains("Id: Int32", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, source.RoundTrips);
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Connection_returned_after_each_find()
    {
        var failure = Errors.Server("XX000", null);
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        [3, "a", 0L],
                    ]
                )
            ),
            ScriptStep.Fail(failure)
        );
        await using var context = new SavingContext(Scripted.Options<SavingContext>(source));

        Assert.NotNull(await context.Stamp.FindAsync(3));
        Assert.Equal(0, source.InUse);

        var thrown = await Assert.ThrowsAsync<global::Darkraise.Data.Drivers.DatabaseServerException>(() =>
            context.Stamp.FindAsync(4).AsTask()
        );

        Assert.Same(failure, thrown);
        Assert.Equal(0, source.InUse);
        Assert.Equal(2, source.Rented);
        Assert.Equal(source.Rented, source.Returned);
    }
}
