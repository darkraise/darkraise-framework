using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class SurfaceTests
{
    private const string Enumerating =
        "Queries of a Darkraise.Data context execute asynchronously: use ToListAsync or AsAsyncEnumerable instead of enumerating the query.";

    [Fact]
    public void Set_is_a_queryable()
    {
        using QueryShop shop = QueryShop.Offline();
        IQueryable<Patron> patrons = shop.Patrons;

        QueryRootExpression root = Assert.IsAssignableFrom<QueryRootExpression>(patrons.Expression);
        Assert.Equal(typeof(Patron), root.EntityType);
        Assert.Equal(typeof(IQueryable<Patron>), root.Type);
        Assert.Equal(ExpressionType.Extension, root.NodeType);
        Assert.Equal("Patron", root.ToString());
        Assert.Same(root, new PassThrough().Visit(root));
        Assert.Same(root, ((IQueryable<Patron>)shop.Patrons).Expression);

        IQueryable<Patron> filtered = patrons.Where(p => p.Age > 1);
        Assert.IsType<ContextQueryable<Patron>>(filtered);
        Assert.Same(patrons.Provider, filtered.Provider);
        Assert.IsType<ContextQueryProvider>(filtered.Provider);
    }

    [Fact]
    public void Synchronous_execution_is_refused()
    {
        var source = new ScriptedSource();
        using QueryShop shop = Shop(source);
        IQueryable<Patron> query = shop.Patrons.Where(p => p.Age > 1);

        Assert.Equal(Enumerating, Assert.Throws<NotSupportedException>(() => query.ToList()).Message);
        Assert.Equal(Enumerating, Assert.Throws<NotSupportedException>(() => shop.Patrons.ToList()).Message);
        Assert.Equal(
            Enumerating,
            Assert
                .Throws<NotSupportedException>(() =>
                {
                    foreach (Patron patron in query)
                        Assert.Fail(patron.Name);
                })
                .Message
        );
        Assert.Equal(Async("First"), Assert.Throws<NotSupportedException>(() => query.First()).Message);
        Assert.Equal(Async("Count"), Assert.Throws<NotSupportedException>(() => shop.Patrons.Count()).Message);
        Assert.Equal(Async("Any"), Assert.Throws<NotSupportedException>(() => query.Any(p => p.IsActive)).Message);
        Assert.Equal(
            "Last is not supported by Darkraise.Data queries.",
            Assert.Throws<NotSupportedException>(() => query.Last()).Message
        );
        Assert.Equal(0, source.Rented);
        Assert.Equal(0, source.RoundTrips);
    }

    [Fact]
    public void Non_generic_CreateQuery_is_refused()
    {
        using QueryShop shop = QueryShop.Offline();
        IQueryable<Patron> patrons = shop.Patrons;

        Assert.Throws<NotSupportedException>(() => patrons.Provider.CreateQuery(patrons.Expression));
    }

    [Fact]
    public void AsNoTracking_is_a_call_in_the_tree()
    {
        using QueryShop shop = QueryShop.Offline();
        IQueryable<Patron> patrons = shop.Patrons;

        IQueryable<Patron> untracked = patrons.AsNoTracking();

        MethodCallExpression call = Assert.IsAssignableFrom<MethodCallExpression>(untracked.Expression);
        Assert.Equal(nameof(DataQueryableExtensions.AsNoTracking), call.Method.Name);
        Assert.Equal(typeof(DataQueryableExtensions), call.Method.DeclaringType);
        Assert.Same(patrons.Expression, call.Arguments[0]);
        Assert.Same(patrons.Provider, untracked.Provider);
    }

    [Fact]
    public void AsNoTracking_on_a_foreign_source()
    {
        IQueryable<Patron> foreign = new List<Patron>().AsQueryable();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => foreign.AsNoTracking());

        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: AsNoTracking applies only to a DbSet<T> or a query composed from one.",
            error.Message
        );
    }

    [Fact]
    public void Include_operators_are_calls_in_the_tree()
    {
        using var shop = new Rel.ShopContext(
            new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres("Host=localhost;Username=none;Database=none").Options
        );
        IQueryable<Rel.Customer> customers = shop.Set<Rel.Customer>();

        IIncludableQueryable<Rel.Customer, Rel.Profile?> profile = customers.Include(c => c.Profile);
        IIncludableQueryable<Rel.Customer, List<Rel.Line>> lines = customers.Include(c => c.Orders).ThenInclude(o => o.Lines);
        IIncludableQueryable<Rel.Customer, Rel.Customer> customer = customers
            .Include(c => c.Profile)
                .ThenInclude(p => p!.Customer);
        IQueryable<Rel.Customer> split = customers.AsSplitQuery().AsSingleQuery();

        MethodCallExpression include = Assert.IsAssignableFrom<MethodCallExpression>(profile.Expression);
        Assert.Equal(nameof(DataQueryableExtensions.Include), include.Method.Name);
        Assert.Equal(typeof(DataQueryableExtensions), include.Method.DeclaringType);
        Assert.Same(customers.Expression, include.Arguments[0]);
        Assert.Equal(ExpressionType.Quote, include.Arguments[1].NodeType);
        Assert.Same(customers.Provider, profile.Provider);
        Assert.Equal(typeof(Rel.Customer), profile.ElementType);
        MethodCallExpression then = Assert.IsAssignableFrom<MethodCallExpression>(lines.Expression);
        Assert.Equal(nameof(DataQueryableExtensions.ThenInclude), then.Method.Name);
        Assert.Equal(
            typeof(IIncludableQueryable<Rel.Customer, IEnumerable<Rel.Order>>),
            then.Method.GetParameters()[0].ParameterType
        );
        MethodCallExpression reference = Assert.IsAssignableFrom<MethodCallExpression>(customer.Expression);
        Assert.Equal(typeof(IIncludableQueryable<Rel.Customer, Rel.Profile?>), reference.Method.GetParameters()[0].ParameterType);
        MethodCallExpression single = Assert.IsAssignableFrom<MethodCallExpression>(split.Expression);
        Assert.Equal(nameof(DataQueryableExtensions.AsSingleQuery), single.Method.Name);
        Assert.Equal(
            nameof(DataQueryableExtensions.AsSplitQuery),
            Assert.IsAssignableFrom<MethodCallExpression>(single.Arguments[0]).Method.Name
        );
        Assert.Equal(Enumerating, Assert.Throws<NotSupportedException>(() => profile.ToList()).Message);

        Assert.Equal(
            "DRDATA001",
            typeof(IIncludableQueryable<,>)
                .GetCustomAttribute<System.Diagnostics.CodeAnalysis.ExperimentalAttribute>()!
                .DiagnosticId
        );
        Type noTracking = Method(nameof(DataQueryableExtensions.AsNoTracking)).Single().GetGenericArguments()[0];
        string[] operators =
        [
            nameof(DataQueryableExtensions.Include),
            nameof(DataQueryableExtensions.ThenInclude),
            nameof(DataQueryableExtensions.AsSplitQuery),
            nameof(DataQueryableExtensions.AsSingleQuery),
        ];
        Assert.Equal(5, operators.SelectMany(Method).Count());
        foreach (MethodInfo method in operators.SelectMany(Method))
        {
            Type entity = method.GetGenericArguments()[0];
            Assert.Equal("TEntity", entity.Name);
            Assert.Equal(noTracking.GenericParameterAttributes, entity.GenericParameterAttributes);
            Assert.Equal(noTracking.GetCustomAttributesData().Count, entity.GetCustomAttributesData().Count);
        }

        IQueryable<Rel.Customer> foreign = new List<Rel.Customer>().AsQueryable();
        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: Include applies only to a DbSet<T> or a query composed from one.",
            Assert.Throws<InvalidOperationException>(() => foreign.Include(c => c.Orders)).Message
        );
        Assert.Equal(
            "The source is not a query of a Darkraise.Data context: AsSplitQuery applies only to a DbSet<T> or a query composed from one.",
            Assert.Throws<InvalidOperationException>(() => foreign.AsSplitQuery()).Message
        );
    }

    private static IEnumerable<MethodInfo> Method(string name) =>
        typeof(DataQueryableExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name);

    [Fact]
    public void Raw_queries_are_roots_in_the_tree()
    {
        using RawBookContext context = RawBookContext.Offline();
        int copies = 2;

        IQueryable<BookStat> fromSql = context.BookStats.FromSql($"SELECT * FROM book_stats WHERE copies > {copies}");
        IQueryable<BookStat> fromSqlRaw = context.BookStats.FromSqlRaw("SELECT * FROM book_stats WHERE copies > {0}", 2L);
        IQueryable<int> sqlQuery = context.Database.SqlQuery<int>($"SELECT {copies} AS \"Value\"");
        IQueryable<TitleYear> sqlQueryRaw = context.Database.SqlQueryRaw<TitleYear>("SELECT 'a' AS \"Title\", 1 AS \"Year\"");

        var root = Assert.IsType<RawQueryRootExpression<BookStat>>(fromSql.Expression);
        Assert.Equal(RawOrigin.FromSql, root.Origin);
        Assert.Equal("SELECT * FROM book_stats WHERE copies > {0}", root.Text);
        Assert.Equal(typeof(BookStat), root.EntityType);
        Assert.Equal(typeof(IQueryable<BookStat>), root.Type);
        ConstantExpression hole = Assert.IsType<ConstantExpression>(Assert.Single(root.Holes));
        Assert.Equal((typeof(int), (object?)2), (hole.Type, hole.Value));
        Assert.IsType<ContextQueryable<BookStat>>(fromSql);
        Assert.Same(((IQueryable)context.BookStats).Provider, fromSql.Provider);

        var raw = Assert.IsType<RawQueryRootExpression<BookStat>>(fromSqlRaw.Expression);
        Assert.Equal(RawOrigin.FromSql, raw.Origin);
        Assert.Equal(typeof(long), Assert.Single(raw.Holes).Type);
        Assert.Equal(RawOrigin.SqlQuery, Assert.IsType<RawQueryRootExpression<int>>(sqlQuery.Expression).Origin);
        var empty = Assert.IsType<RawQueryRootExpression<TitleYear>>(sqlQueryRaw.Expression);
        Assert.Equal(RawOrigin.SqlQuery, empty.Origin);
        Assert.Empty(empty.Holes);
        Assert.Same(((IQueryable)context.BookStats).Provider, sqlQuery.Provider);

        IQueryable<BookStat> nullHole = context.BookStats.FromSqlRaw("SELECT {0}", [null]);
        Assert.Equal(typeof(object), Assert.Single(((RawQueryRootExpression)nullHole.Expression).Holes).Type);
    }

    [Fact]
    public void Raw_query_null_arguments_throw()
    {
        using RawBookContext context = RawBookContext.Offline();
        DbSet<BookStat> stats = context.BookStats;

        Assert.Throws<ArgumentNullException>(() => DataQueryableExtensions.FromSql<BookStat>(null!, $"SELECT 1"));
        Assert.Throws<ArgumentNullException>(() => stats.FromSql(null!));
        Assert.Throws<ArgumentNullException>(() => DataQueryableExtensions.FromSqlRaw<BookStat>(null!, "SELECT 1"));
        Assert.Throws<ArgumentNullException>(() => stats.FromSqlRaw(null!));
        Assert.Throws<ArgumentNullException>(() => stats.FromSqlRaw("SELECT 1", null!));
        Assert.Throws<ArgumentNullException>(() => context.Database.SqlQuery<int>(null!));
        Assert.Throws<ArgumentNullException>(() => context.Database.SqlQueryRaw<int>(null!));
        Assert.Throws<ArgumentNullException>(() => context.Database.SqlQueryRaw<int>("SELECT 1", null!));
        Assert.Equal(
            "The SQL text refers to argument 1 at position 7, but 1 were given.",
            Assert.Throws<ArgumentException>(() => stats.FromSqlRaw("SELECT {1}", 1)).Message
        );
    }

    private static string Async(string op) =>
        $"Queries of a Darkraise.Data context execute asynchronously: use {op}Async instead of {op}.";

    private static QueryShop Shop(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<QueryShop>().UseProvider(new ScriptedProvider(source)).Options);

    private sealed class PassThrough : ExpressionVisitor;
}
