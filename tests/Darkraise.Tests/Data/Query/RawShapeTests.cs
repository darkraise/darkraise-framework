using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Tests.Data.Query;

public sealed class RawShapeTests
{
    public static TheoryData<string> PairNames => ["text", "int against long", "null against int", "origin"];

    [Fact]
    public void Equal_text_and_hole_types_share_shape()
    {
        using RawBookContext context = RawBookContext.Offline();

        ShapeKey key = ShapeKey.Capture(Stats(context, 1, "a"), TerminalOperator.ToList);
        Expression second = Stats(context, 2, "b");

        Assert.Equal(key.Hash, ShapeKey.HashOf(second, TerminalOperator.ToList));
        Assert.True(key.TryMatch(second, TerminalOperator.ToList, out object?[] values));
        Assert.Equal([2, "b"], values);
    }

    [Theory]
    [MemberData(nameof(PairNames))]
    public void Different_text_or_hole_type_differs(string name)
    {
        using RawBookContext context = RawBookContext.Offline();
        DbSet<BookStat> stats = context.BookStats;
        (Expression first, Expression second) = name switch
        {
            "text" => (
                stats.FromSql($"SELECT * FROM book_stats WHERE copies > {1}").Expression,
                stats.FromSql($"SELECT * FROM book_stats WHERE copies < {1}").Expression
            ),
            "int against long" => (
                stats.FromSql($"SELECT * FROM book_stats WHERE copies > {1}").Expression,
                stats.FromSql($"SELECT * FROM book_stats WHERE copies > {1L}").Expression
            ),
            "null against int" => (
                stats.FromSqlRaw("SELECT * FROM book_stats WHERE copies > {0}", [null]).Expression,
                stats.FromSqlRaw("SELECT * FROM book_stats WHERE copies > {0}", 1).Expression
            ),
            _ => (
                stats.FromSql($"SELECT * FROM book_stats WHERE copies > {1}").Expression,
                context.Database.SqlQuery<BookStat>($"SELECT * FROM book_stats WHERE copies > {1}").Expression
            ),
        };

        ShapeKey key = ShapeKey.Capture(first, TerminalOperator.ToList);

        Assert.True(key.Matches(first, TerminalOperator.ToList));
        Assert.False(key.Matches(second, TerminalOperator.ToList));
        Assert.False(ShapeKey.Capture(second, TerminalOperator.ToList).Matches(first, TerminalOperator.ToList));
    }

    [Fact]
    public void Plain_root_and_raw_root_differ()
    {
        using RawBookContext context = RawBookContext.Offline();
        Expression plain = ((IQueryable<BookStat>)context.BookStats).Expression;
        Expression raw = context.BookStats.FromSql($"SELECT * FROM book_stats").Expression;

        Assert.False(ShapeKey.Capture(plain, TerminalOperator.ToList).Matches(raw, TerminalOperator.ToList));
        Assert.False(ShapeKey.Capture(raw, TerminalOperator.ToList).Matches(plain, TerminalOperator.ToList));
    }

    [Fact]
    public void Holes_are_slots_before_operators()
    {
        using RawBookContext context = RawBookContext.Offline();
        int a = 3;
        int b = 5;
        Expression tree = context
            .BookStats.FromSql($"SELECT * FROM book_stats WHERE copies <> {a}")
            .Where(x => x.Copies > b)
            .Expression;

        IReadOnlyList<ValueSlot> slots = ValueSlots.Find(tree);
        ShapeKey key = ShapeKey.Capture(tree, TerminalOperator.ToList);

        Assert.Equal(2, slots.Count);
        Assert.IsType<ConstantExpression>(slots[0].Subtree);
        Assert.Equal(typeof(int), slots[0].Type);
        Assert.True(key.TryMatch(tree, TerminalOperator.ToList, out object?[] values));
        Assert.Equal([3, 5], values);
        RawQueryRootExpression root = Assert.IsAssignableFrom<RawQueryRootExpression>(
            Assert.IsAssignableFrom<MethodCallExpression>(key.Tree).Arguments[0]
        );
        SlotExpression hole = Assert.IsType<SlotExpression>(Assert.Single(root.Holes));
        Assert.Equal(0, hole.Index);
        Assert.IsType<ValuePosition>(hole.Template);
    }

    [Fact]
    public void Constant_slot_compiles_nothing()
    {
        Func<object?[], object?> evaluate = ParameterEvaluator.Build(new ValueSlot(0, Expression.Constant(7), typeof(int)));

        Assert.Equal(7, evaluate([7]));
        Assert.Equal("x", evaluate(["x"]));
        // A compiled lambda is a dynamic method with no declaring type; the short-circuit is a lambda of ParameterEvaluator.
        Assert.Equal(typeof(ParameterEvaluator), evaluate.Method.DeclaringType?.DeclaringType);
    }

    private static Expression Stats(RawBookContext context, int copies, string title) =>
        context.BookStats.FromSql($"SELECT * FROM book_stats WHERE copies > {copies} AND title_text = {title}").Expression;
}
