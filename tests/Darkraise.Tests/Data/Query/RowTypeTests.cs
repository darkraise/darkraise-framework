using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Query;

public sealed class RowTypeTests
{
    public enum Shade
    {
        Light = 1,
        Dark = 2,
    }

    public sealed class Shelved
    {
        [Column("t")]
        public string Title { get; set; } = "";

        public Shade Tone { get; set; }

        [NotMapped]
        public List<int>? Notes { get; set; }

        public int Computed => Notes?.Count ?? 7;
    }

    public sealed record Pair(string Title, int Year);

    public struct Point
    {
        public int X { get; set; }
    }

    public sealed class Tagged
    {
        public List<int> Tags { get; set; } = [];
    }

    public sealed class Totals
    {
        public int Count { get; }
    }

    public static TheoryData<string> RefusalNames => ["positional record", "struct", "List<int> property", "get-only"];

    private static RawBookContext Scripted(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<RawBookContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static ScriptStep Rows(params object?[][] rows) => ScriptStep.Rows(new StatementResult(-1, rows));

    [Fact]
    public async Task Ad_hoc_type_by_convention()
    {
        var source = new ScriptedSource(
            Rows(new object?[] { "Dune", 1965 }, new object?[] { "Emma", 1815 }),
            Rows(new object?[] { "x", 2 })
        );
        await using RawBookContext context = Scripted(source);

        List<TitleYear> books = await context
            .Database.SqlQuery<TitleYear>($"SELECT title AS \"Title\", year AS \"Year\" FROM books")
            .ToListAsync(TestContext.Current.CancellationToken);
        List<Shelved> shelved = await context
            .Database.SqlQuery<Shelved>($"SELECT 'x' AS \"t\", 2 AS \"Tone\"")
            .ToListAsync(TestContext.Current.CancellationToken);
        (string composed, _) = context.QueryProvider.TranslateForTest(
            context.Database.SqlQuery<Shelved>($"SELECT * FROM shelves").Where(s => s.Tone == Shade.Dark).Expression,
            TerminalOperator.ToList
        );

        Assert.Equal([("Dune", 1965), ("Emma", 1815)], books.Select(b => (b.Title, b.Year)));
        Shelved one = Assert.Single(shelved);
        Assert.Equal("x", one.Title);
        Assert.Equal(Shade.Dark, one.Tone);
        Assert.Null(one.Notes);
        Assert.Equal(
            "SELECT \"t0\".\"t\", \"t0\".\"Tone\" FROM (SELECT * FROM shelves) AS \"t0\" WHERE \"t0\".\"Tone\" = $1",
            composed
        );
    }

    [Fact]
    public async Task Scalar_reads_Value()
    {
        var source = new ScriptedSource(
            Rows(new object?[] { 5 }, new object?[] { 6 }),
            Rows(new object?[] { null }),
            Rows(new object?[] { null })
        );
        await using RawBookContext context = Scripted(source);

        List<int> values = await context
            .Database.SqlQuery<int>($"SELECT n AS \"Value\" FROM numbers")
            .ToListAsync(TestContext.Current.CancellationToken);
        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Database.SqlQuery<int>($"SELECT NULL::int AS \"Value\"").ToListAsync(TestContext.Current.CancellationToken)
        );
        List<int?> nullable = await context
            .Database.SqlQuery<int?>($"SELECT NULL::int AS \"Value\"")
            .ToListAsync(TestContext.Current.CancellationToken);
        (string composed, _) = context.QueryProvider.TranslateForTest(
            context.Database.SqlQuery<int>($"SELECT n AS \"Value\" FROM numbers").OrderBy(v => v).Expression,
            TerminalOperator.ToList
        );

        Assert.Equal([5, 6], values);
        Assert.Equal("the result from SqlQuery<Int32>: the column holds NULL and the target cannot.", error.Message);
        Assert.Equal([(int?)null], nullable);
        Assert.Equal(
            "SELECT \"t0\".\"Value\" FROM (SELECT n AS \"Value\" FROM numbers) AS \"t0\" ORDER BY \"t0\".\"Value\"",
            composed
        );
    }

    [Fact]
    public async Task Registered_type_uses_model()
    {
        var source = new ScriptedSource(Rows(new object?[] { 3, "Dune" }));
        await using RawBookContext context = Scripted(source);

        List<BookStat> stats = await context
            .Database.SqlQuery<BookStat>($"SELECT \"Copies\", \"title_text\" FROM book_stats")
            .ToListAsync(TestContext.Current.CancellationToken);
        (string composed, _) = context.QueryProvider.TranslateForTest(
            context.Database.SqlQuery<BookStat>($"SELECT * FROM book_stats").Where(s => s.Copies > 1).Expression,
            TerminalOperator.ToList
        );

        BookStat stat = Assert.Single(stats);
        Assert.Equal(("Dune", 3), (stat.Title, stat.Copies));
        Assert.StartsWith("SELECT \"t0\".\"Copies\", \"t0\".\"title_text\" FROM (SELECT * FROM book_stats) AS \"t0\"", composed);
    }

    [Theory]
    [MemberData(nameof(RefusalNames))]
    public async Task Refusals(string name)
    {
        var rowTypes = new RowTypes();
        (Action read, string type, string reason) = name switch
        {
            "positional record" => (
                (Action)(() => rowTypes.For<Pair>(0)),
                "Pair",
                "Pair has no public parameterless constructor"
            ),
            "struct" => (() => rowTypes.For<Point>(0), "Point", "Point is a value type that is not a scalar"),
            "get-only" => (() => rowTypes.For<Totals>(0), "Totals", "Totals has no public settable property"),
            _ => (() => rowTypes.For<Tagged>(0), "Tagged", "the property Tags has the unsupported type List<Int32>"),
        };
        string expected =
            $"SqlQuery<{type}>: {reason}. Register the type with modelBuilder.Entity<{type}>().HasNoKey().ToView(null), "
            + "or give it a public parameterless constructor and settable properties.";

        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(read).Message);
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(read).Message);
        Assert.Equal(0, rowTypes.Count);
        NewProjection first = rowTypes.For<TitleYear>(0);
        NewProjection second = rowTypes.For<TitleYear>(2);
        Assert.Equal(1, rowTypes.Count);
        Assert.Equal(["Title", "Year"], first.Bindings.Select(binding => binding.Property.Name));
        Assert.Equal([2, 3], second.Bindings.Select(binding => ((ScalarProjection)binding.Value).Ordinal));

        var source = new ScriptedSource();
        await using RawBookContext context = Scripted(source);
        Task query = name switch
        {
            "positional record" => context
                .Database.SqlQuery<Pair>($"SELECT 1")
                .ToListAsync(TestContext.Current.CancellationToken),
            "struct" => context.Database.SqlQuery<Point>($"SELECT 1").ToListAsync(TestContext.Current.CancellationToken),
            "get-only" => context
                .Database.SqlQuery<Totals>($"SELECT 5 AS \"Count\"")
                .ToListAsync(TestContext.Current.CancellationToken),
            _ => context.Database.SqlQuery<Tagged>($"SELECT 1").ToListAsync(TestContext.Current.CancellationToken),
        };
        Assert.Equal(expected, (await Assert.ThrowsAsync<InvalidOperationException>(() => query)).Message);
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public async Task Never_tracked()
    {
        var source = new ScriptedSource(Rows(new object?[] { 1, 10 }), Rows(new object?[] { 1, 10 }));
        await using RawBookContext context = Scripted(source);

        Visit raw = Assert.Single(
            await context
                .Database.SqlQuery<Visit>($"SELECT \"Id\", \"PatronId\" FROM \"Visits\"")
                .ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.Null(context.StateManager.Find(raw));

        Visit set = Assert.Single(
            await context
                .Visits.FromSql($"SELECT \"Id\", \"PatronId\" FROM \"Visits\"")
                .ToListAsync(TestContext.Current.CancellationToken)
        );
        Assert.NotNull(context.StateManager.Find(set));
        Assert.NotSame(raw, set);
    }
}
