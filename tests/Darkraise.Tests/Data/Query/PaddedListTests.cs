using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Tests.Data.Sql;

namespace Darkraise.Tests.Data.Query;

public sealed class PaddedListTests
{
    private const string Where = "SELECT `t0`.`Id` FROM `Rows` AS `t0` WHERE ";

    [Fact]
    public void Bucket_sizes()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());

        Assert.Equal(Where + "FALSE", Prepare(context, Ids(0)).Sql);
        Assert.Equal(Where + "`t0`.`Id` IN (?)", Prepare(context, Ids(1)).Sql);
        Assert.Equal(Where + "`t0`.`Id` IN (?, ?, ?, ?)", Prepare(context, Ids(3)).Sql);

        HashSet<string> texts = [];
        for (int length = 1; length <= 1024; length++)
        {
            QueryText text = Prepare(context, Ids(length));
            int bucket = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)length);
            Assert.Equal(bucket, Placeholders(text.Sql));
            texts.Add(text.Sql);
        }
        Assert.Equal(11, texts.Count);
        Assert.Equal(2048, Placeholders(Prepare(context, Ids(1025)).Sql));

        // The extra places repeat the last value.
        (_, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(Query(context, Ids(3)).Expression, TerminalOperator.ToList)
        );
        Assert.Equal(new object?[] { 0, 1, 2, 2 }, values);
    }

    [Fact]
    public void Null_elements_are_not_counted()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        string?[] names = ["a", null, "b", "c"];

        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(
                context.Rows.Where(r => names.Contains(r.Nick)).Select(r => r.Id).Expression,
                TerminalOperator.ToList
            )
        );

        Assert.Equal(Where + "`t0`.`Nick` IN (?, ?, ?, ?) OR `t0`.`Nick` IS NULL", sql);
        Assert.Equal(new object?[] { "a", "b", "c", "c" }, values);
    }

    [Fact]
    public void Item_holes_drop_with_an_empty_list()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        int[] empty = [];
        int[] one = [5];
        int n = 1;
        int m = 2;

        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(
                context
                    .Rows.Where(r => r.Age > n && empty.Contains(r.Age + m) || one.Contains(r.Age))
                    .Select(r => r.Id)
                    .Expression,
                TerminalOperator.ToList
            )
        );

        Assert.Equal(Where + "`t0`.`Age` > ? AND FALSE OR `t0`.`Age` IN (?)", sql);
        Assert.Equal(new object?[] { 1, 5 }, values);
    }

    [Fact]
    public void Per_shape_cache_keeps_sixteen()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());
        List<(int, int)> sizes = [];
        for (int first = 1; sizes.Count < 17; first *= 2)
        {
            for (int second = 1; second <= 8 && sizes.Count < 17; second *= 2)
                sizes.Add((first, second));
        }
        List<QueryText> texts = [.. sizes.Take(16).Select(size => Prepare(context, size))];

        Assert.Same(texts[0], Prepare(context, sizes[0]));
        QueryText seventeenth = Prepare(context, sizes[16]);

        Assert.Same(texts[0], Prepare(context, sizes[0]));
        Assert.Same(seventeenth, Prepare(context, sizes[16]));
        Assert.Same(texts[15], Prepare(context, sizes[15]));
        Assert.NotSame(texts[1], Prepare(context, sizes[1]));
        Assert.Equal(texts[1].Sql, Prepare(context, sizes[1]).Sql);
    }

    [Fact]
    public void Exact_length_past_the_padded_limit()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());

        Assert.Equal(40_000, Placeholders(Prepare(context, Ids(40_000)).Sql));
        Assert.Equal(65_535, Placeholders(Prepare(context, Ids(65_535)).Sql));
    }

    [Fact]
    public async Task Too_long_a_list_fails_before_any_io()
    {
        using var context = new MySqlExpressionContext(MySqlOffline.Options<MySqlExpressionContext>());

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Query(context, Ids(65_536)).ToListAsync(TestContext.Current.CancellationToken)
        );

        Assert.Contains("65,535", error.Message, StringComparison.Ordinal);
        Assert.Contains("65,536", error.Message, StringComparison.Ordinal);
    }

    private static int[] Ids(int length) => [.. Enumerable.Range(0, length)];

    private static IQueryable<int> Query(MySqlExpressionContext context, int[] ids) =>
        context.Rows.Where(r => ids.Contains(r.Id)).Select(r => r.Id);

    private static QueryText Prepare(MySqlExpressionContext context, int[] ids) =>
        context.QueryProvider.Executor.Prepare<int, List<int>>(Query(context, ids).Expression, TerminalOperator.ToList, out _);

    private static QueryText Prepare(MySqlExpressionContext context, (int First, int Second) sizes)
    {
        int[] first = Ids(sizes.First);
        int[] second = Ids(sizes.Second);
        IQueryable<int> query = context.Rows.Where(r => first.Contains(r.Id) && second.Contains(r.Age)).Select(r => r.Id);
        return context.QueryProvider.Executor.Prepare<int, List<int>>(query.Expression, TerminalOperator.ToList, out _);
    }

    private static int Placeholders(string sql) => sql.Count(c => c == '?');
}
