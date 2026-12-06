using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class KeylessReadOnlyTests
{
    private static RawBookContext Context(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<RawBookContext>().UseProvider(new ScriptedProvider(source)).Options);

    [Theory]
    [InlineData("Add")]
    [InlineData("AddRange")]
    [InlineData("Attach")]
    [InlineData("Update")]
    [InlineData("Remove")]
    [InlineData("Entry")]
    [InlineData("ContextAddRange")]
    [InlineData("FindAsync")]
    public async Task Writes_throw_before_io(string operation)
    {
        var source = new ScriptedSource();
        await using RawBookContext context = Context(source);
        BookStat stat = new() { Title = "Dune", Copies = 2 };

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            switch (operation)
            {
                case "Add":
                    context.BookStats.Add(stat);
                    break;
                case "AddRange":
                    context.BookStats.AddRange([stat]);
                    break;
                case "Attach":
                    context.BookStats.Attach(stat);
                    break;
                case "Update":
                    context.BookStats.Update(stat);
                    break;
                case "Remove":
                    context.BookStats.Remove(stat);
                    break;
                case "Entry":
                    context.Entry(stat);
                    break;
                case "ContextAddRange":
                    context.AddRange(new object[] { stat });
                    break;
                default:
                    await context.BookStats.FindAsync("Dune");
                    break;
            }
        });

        Assert.Equal("The entity type BookStat has no key, so it is read only.", error.Message);
        Assert.Equal(0, source.Rented);
        Assert.False(context.StateManager.Detector.IsHeld);
        Assert.Null(context.StateManager.Find(stat));
    }

    [Fact]
    public async Task ToView_null_set_query_throws()
    {
        var source = new ScriptedSource();
        await using RawBookContext context = Context(source);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Set<Unmapped>().ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(
            "The entity type Unmapped has no table or view (ToView(null)); read it with FromSql or Database.SqlQuery.",
            error.Message
        );
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Keyless_results_never_tracked()
    {
        // BookStat's columns in model order: Copies, then title_text.
        StatementResult rows = new(-1, [new object?[] { 2, "Dune" }, new object?[] { 5, "Emma" }]);
        var source = new ScriptedSource(ScriptStep.Rows(rows), ScriptStep.Rows(rows));
        await using RawBookContext context = Context(source);

        List<BookStat> stats = await context.BookStats.ToListAsync(TestContext.Current.CancellationToken);
        var wrapped = await context.BookStats.Select(s => new { s }).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Dune", "Emma"], stats.Select(s => s.Title));
        Assert.Equal([5, 2], wrapped.Select(w => w.s.Copies).Reverse());
        Assert.All(stats, stat => Assert.Null(context.StateManager.Find(stat)));
        Assert.All(wrapped, w => Assert.Null(context.StateManager.Find(w.s)));
        Assert.Contains("FROM \"book_stats\" AS \"t0\"", source.Sent[0][0], StringComparison.Ordinal);
    }
}
