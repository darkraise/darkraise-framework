using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class IncludeTreeTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    [Fact]
    public void Merged_tree()
    {
        using Rel.ShopContext shop = Shop();

        IncludeNode root = Tree(
            shop,
            shop.Set<Rel.Customer>()
                .Include(c => c.Orders)
                    .ThenInclude(o => o.Lines)
                .Include(c => c.Orders)
                .Include(c => c.Profile)
        );

        Assert.Equal(["Orders", "Profile"], root.Children.Select(child => child.Name));
        IncludeNode orders = root.Children[0];
        Assert.True(orders.IsCollection);
        Assert.Same(shop.GetModel().FindEntityType(typeof(Rel.Order)), orders.Target);
        Assert.Equal(["Lines"], orders.Children.Select(child => child.Name));
        Assert.Empty(orders.Children[0].Children);
        Assert.False(root.Children[1].IsCollection);
        Assert.Empty(root.Children[1].Children);
    }

    [Fact]
    public void Merged_tree_keeps_one_filter()
    {
        using Rel.ShopContext shop = Shop();
        using Rel.BlogContext blog = Blog();

        IncludeNode filtered = Tree(
            shop,
            shop.Set<Rel.Customer>()
                .Include(c => c.Orders.OrderBy(o => o.PlacedOn))
                    .ThenInclude(o => o.Customer)
                .Include(c => c.Orders)
                    .ThenInclude(o => o.Lines)
                .Include(c => c.Orders.OrderBy(o => o.PlacedOn))
        );
        IncludeNode orders = Assert.Single(filtered.Children);
        Assert.Single(orders.Filter);
        Assert.Equal(["Customer", "Lines"], orders.Children.Select(child => child.Name));

        IncludeNode chain = Tree(shop, shop.Set<Rel.Order>().Include(o => o.Customer.Profile));
        Assert.Equal("Customer", Assert.Single(chain.Children).Name);
        Assert.Equal("Profile", Assert.Single(chain.Children[0].Children).Name);

        IncludeNode tags = Assert.Single(
            Tree(blog, blog.Set<Rel.Post>().Include(p => p.Tags).ThenInclude(t => t.Posts)).Children
        );
        Assert.True(tags.IsCollection);
        Assert.NotNull(tags.SkipNavigation);
        Assert.Null(tags.Navigation);
        Assert.Equal("Posts", Assert.Single(tags.Children).Name);
    }

    [Fact]
    public void Shape_key()
    {
        using Rel.ShopContext shop = Shop();
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();

        ShapeKey orders = Key(customers.Include(c => c.Orders));
        Assert.True(orders.Matches(customers.Include(c => c.Orders).Expression, TerminalOperator.ToList));
        Assert.False(orders.Matches(customers.Include(c => c.Profile).Expression, TerminalOperator.ToList));
        Assert.False(orders.Matches(customers.Expression, TerminalOperator.ToList));
        Assert.False(
            orders.Matches(customers.Include(c => c.Orders).ThenInclude(o => o.Lines).Expression, TerminalOperator.ToList)
        );
        Assert.False(orders.Matches(customers.Include(c => c.Orders).AsSplitQuery().Expression, TerminalOperator.ToList));

        Assert.False(orders.SplitQuery);
        Assert.True(Key(customers.Include(c => c.Orders).AsSplitQuery()).SplitQuery);
        Assert.False(Key(customers.Include(c => c.Orders).AsSingleQuery()).SplitQuery);
        Assert.True(Key(customers.AsSplitQuery().Where(c => c.Id > 0)).SplitQuery);

        decimal total = 5m;
        ShapeKey filtered = Key(customers.Include(c => c.Orders.Where(o => o.Total > total)));
        Assert.Single(filtered.Slots);
        total = 7m;
        IQueryable<Rel.Customer> other = customers.Include(c => c.Orders.Where(o => o.Total > total));
        Assert.True(filtered.TryMatch(other.Expression, TerminalOperator.ToList, out object?[] values));
        Assert.Equal(new object?[] { 7m }, values);
    }

    public static TheoryData<string> Refusals => [.. RefusalCases.Keys];

    private static readonly Dictionary<string, Func<Rel.ShopContext, (Func<Task>, string)>> RefusalCases = new()
    {
        ["not-a-navigation"] = shop =>
            (
                () => shop.Set<Rel.Order>().Include(o => o.Total).ToListAsync(),
                "o => o.Total: Include takes a navigation of the entity, or a chain of navigations from it."
            ),
        ["not-from-the-entity"] = shop =>
            (
                () => shop.Set<Rel.Order>().Include(o => shop.Set<Rel.Customer>()).ToListAsync(),
                "o => shop.Set(): Include takes a navigation of the entity, or a chain of navigations from it."
            ),
        ["collection-inside-the-chain"] = shop =>
            (
                () => shop.Set<Rel.Customer>().Include(c => c.Orders.Select(o => o.Lines)).ToListAsync(),
                "c => c.Orders.Select(o => o.Lines): Include takes a navigation of the entity, or a chain of navigations from it."
            ),
        ["composite-result"] = shop =>
            (
                () =>
                    shop.Set<Rel.Order>()
                        .Join(shop.Set<Rel.Customer>(), o => o.CustomerId, c => c.Id, (o, c) => new { o, c })
                        .Include(x => x.o.Customer)
                        .ToListAsync(),
                "Order.Join(Customer, o => o.CustomerId, c => c.Id, (o, c) => new { o = o, c = c }).Include(x => x.o.Customer)"
                    + ": Include applies to a query whose element is an entity."
            ),
        ["entity-reached-by-select"] = shop =>
            (
                () => shop.Set<Rel.Order>().Select(o => o.Customer).Include(c => c.Profile).ToListAsync(),
                "Order.Select(o => o.Customer).Include(c => c.Profile): Include is not supported by Darkraise.Data queries."
            ),
        ["two-filters"] = shop =>
            (
                () =>
                    shop.Set<Rel.Customer>()
                        .Include(c => c.Orders.Where(o => o.Total > 1m))
                        .Include(c => c.Orders.Where(o => o.Total > 2m))
                        .ToListAsync(),
                "Customer.Orders is included twice with different filters."
            ),
        ["select-drops"] = shop =>
            (
                () => shop.Set<Rel.Customer>().Include(c => c.Orders).Select(c => new { c.Name }).ToListAsync(),
                "Include applies to the entity the query returns; the Select drops Customer.Orders."
            ),
        ["select-drops-reference"] = shop =>
            (
                () => shop.Set<Rel.Order>().Include(o => o.Customer).Select(o => o.Customer).ToListAsync(),
                "Include applies to the entity the query returns; the Select drops Order.Customer."
            ),
        ["entity-result"] = shop =>
            (
                () => shop.Set<Rel.Customer>().Include(c => c.Profile).Where(c => c.Id > 0).FirstAsync(),
                "Customer.Include(c => c.Profile): Include is not supported by Darkraise.Data queries."
            ),
        ["entity-in-a-projection"] = shop =>
            (
                () =>
                    shop.Set<Rel.Customer>().Include(c => c.Profile).AsSplitQuery().Select(c => new { c, c.Name }).ToListAsync(),
                "Customer.Include(c => c.Profile): Include is not supported by Darkraise.Data queries."
            ),
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Validation(string name)
    {
        var source = new ScriptedSource();
        await using var shop = new Rel.ShopContext(Scripted.Options<Rel.ShopContext>(source));
        (Func<Task> run, string message) = RefusalCases[name](shop);

        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(run);

        Assert.Equal(message, error.Message);
        Assert.Equal(0, source.Rented);
    }

    [Fact]
    public void Scalar_terminals_ignore_includes()
    {
        using Rel.ShopContext shop = Shop();
        IQueryable<Rel.Customer> plain = shop.Set<Rel.Customer>().Where(c => c.Id > 0);
        IQueryable<Rel.Customer> included = shop.Set<Rel.Customer>()
            .Include(c => c.Orders)
                .ThenInclude(o => o.Lines)
            .Include(c => c.Profile)
            .AsSplitQuery()
            .Where(c => c.Id > 0);

        foreach (TerminalOperator terminal in new[] { TerminalOperator.Count, TerminalOperator.LongCount, TerminalOperator.Any })
            AssertSame(shop, plain.Expression, included.Expression, terminal);
        AssertSame(shop, plain.Expression, included.Expression, TerminalOperator.All);
        foreach (
            TerminalOperator terminal in new[]
            {
                TerminalOperator.Sum,
                TerminalOperator.Average,
                TerminalOperator.Min,
                TerminalOperator.Max,
            }
        )
        {
            AssertSame(shop, plain.Select(c => c.Id).Expression, included.Select(c => c.Id).Expression, terminal);
        }
        AssertSame(
            shop,
            plain.Select(c => new { c.Name }).Expression,
            included.Select(c => new { c.Name }).Expression,
            TerminalOperator.Count
        );
    }

    private static void AssertSame(DbContext context, Expression plain, Expression included, TerminalOperator terminal)
    {
        (string expected, IReadOnlyList<object?> values) = context.QueryProvider.TranslateForTest(plain, terminal);
        (string sql, IReadOnlyList<object?> written) = context.QueryProvider.TranslateForTest(included, terminal);
        Assert.Equal(expected, sql);
        Assert.Equal(values, written);
    }

    // Applies the query's Include and ThenInclude calls, innermost first, as the translator meets them.
    private static IncludeNode Tree<T>(DbContext context, IQueryable<T> query)
    {
        var calls = new Stack<MethodCallExpression>();
        Expression node = query.Expression;
        while (node is MethodCallExpression call)
        {
            calls.Push(call);
            node = call.Arguments[0];
        }
        RuntimeEntityType type = context.GetModel().FindEntityType(((QueryRootExpression)node).EntityType)!;
        IncludeNode root = IncludeNode.Root(type);
        IncludeNode? last = null;
        foreach (MethodCallExpression call in calls)
            last = IncludeTree.Apply(root, last, call, sensitive: false);
        return root;
    }

    private static ShapeKey Key<T>(IQueryable<T> query) => ShapeKey.Capture(query.Expression, TerminalOperator.ToList);

    private static Rel.ShopContext Shop() => new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);

    private static Rel.BlogContext Blog() => new(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
}
