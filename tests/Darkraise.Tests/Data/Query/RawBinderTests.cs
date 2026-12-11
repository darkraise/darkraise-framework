using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Query;

public sealed class RawBinderTests
{
    private const string Folded =
        "The result has no column named Title; PostgreSQL folds an unquoted alias to lower case, so write AS \"Title\".";

    private static RawBookContext Scripted(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<RawBookContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static ScriptStep Rows(params object?[][] rows) => ScriptStep.Rows(new StatementResult(-1, rows));

    [Fact]
    public async Task Reordered_and_extra_columns()
    {
        var source = new ScriptedSource(
            Rows(new object?[] { 99, "Dune", 3 }),
            Rows(new object?[] { 1965, "x", "Dune" }, new object?[] { 1815, "y", "Emma" }),
            Rows(new object?[] { 1965, "x", "Dune" })
        );
        await using RawBookContext context = Scripted(source);
        CancellationToken token = TestContext.Current.CancellationToken;

        BookStat stat = Assert.Single(
            await context
                .BookStats.FromSql($"SELECT 99 AS \"Extra\", \"title_text\", \"Copies\" FROM book_stats")
                .ToListAsync(token)
        );
        IQueryable<TitleYear> books = context.Database.SqlQuery<TitleYear>(
            $"SELECT \"Year\", 'x' AS \"Extra\", \"Title\" FROM books"
        );
        List<TitleYear> listed = await books.ToListAsync(token);
        List<TitleYear> streamed = [];
        await foreach (TitleYear book in books.AsAsyncEnumerable().WithCancellation(token))
            streamed.Add(book);

        Assert.Equal(("Dune", 3), (stat.Title, stat.Copies));
        Assert.Equal([("Dune", 1965), ("Emma", 1815)], listed.Select(b => (b.Title, b.Year)));
        Assert.Equal([("Dune", 1965)], streamed.Select(b => (b.Title, b.Year)));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("cased")]
    public async Task Missing_or_cased_column_fails(string name)
    {
        var source = new ScriptedSource(Rows(new object?[] { 1965, "Dune" }));
        await using RawBookContext context = Scripted(source);
        FormattableString sql =
            name == "missing"
                ? (FormattableString)$"SELECT \"Year\", \"Name\" FROM books"
                : (FormattableString)$"SELECT \"Year\", \"title\" FROM books";

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Database.SqlQuery<TitleYear>(sql).ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(Folded, error.Message);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Repeated_column_fails()
    {
        var source = new ScriptedSource(Rows(new object?[] { "Dune", 1965, "Dune" }));
        await using RawBookContext context = Scripted(source);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context
                .Database.SqlQuery<TitleYear>($"SELECT \"Title\", \"Year\", \"Title\" FROM books")
                .ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("The result has the column Title more than once.", error.Message);
        Assert.Equal(0, source.InUse);
    }

    [Fact]
    public async Task Layout_change_rebinds()
    {
        NewProjection plan = new RowTypes().For<TitleYear>(0);
        var binder = new RawBinder(
            PostgresSqlDialect.Instance,
            ["Title", "Year"],
            ordinals => ShaperFactory.Create<TitleYear>(RawBinder.Remap(plan, ordinals))
        );
        ShapingContext shaping = new(null!, Tracking: false, Sensitive: false);
        TestRowReader first = Reader(["Title", "Year"], "Dune", 1965);
        TestRowReader again = Reader(["Title", "Year"], "Emma", 1815);
        TestRowReader swapped = Reader(["Year", "Extra", "Title"], 1949, "x", "Nineteen");

        var byName = (QueryShaper<TitleYear>)binder.ShaperFor(first);
        var cached = (QueryShaper<TitleYear>)binder.ShaperFor(again);
        var rebound = (QueryShaper<TitleYear>)binder.ShaperFor(swapped);

        Assert.Same(byName, cached);
        Assert.NotSame(byName, rebound);
        Assert.Equal(("Dune", 1965), await Read(byName, first, shaping));
        Assert.Equal(("Nineteen", 1949), await Read(rebound, swapped, shaping));
        // The first layout's shaper still reads its own ordinals after the binder moved on.
        Assert.Equal(("Emma", 1815), await Read(byName, again, shaping));
        Assert.NotSame(rebound, binder.ShaperFor(Reader(["Title", "Year"], "Dune", 1965)));
    }

    private static TestRowReader Reader(string[] names, params object?[] row) => new(names, [row]);

    private static async Task<(string, int)> Read(QueryShaper<TitleYear> shaper, TestRowReader reader, ShapingContext shaping)
    {
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        TitleYear book = shaper.Shape(reader, shaping);
        return (book.Title, book.Year);
    }
}
