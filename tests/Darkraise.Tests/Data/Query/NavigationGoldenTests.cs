using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class NavigationGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Later = ": Collection navigations in queries arrive with epic 17.";

    public sealed class Address
    {
        public int Id { get; set; }

        public string City { get; set; } = "";
    }

    public sealed class Person
    {
        public int Id { get; set; }

        public int AddressId { get; set; }

        public Address Address { get; set; } = null!;
    }

    public sealed class Memo
    {
        public int Id { get; set; }

        public int? PersonId { get; set; }

        public Person? Person { get; set; }
    }

    public sealed class MemoContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Address>();
            modelBuilder.Entity<Person>();
            modelBuilder.Entity<Memo>();
        }
    }

    [Fact]
    public void Reference_navigation_joins()
    {
        using Rel.ShopContext shop = Shop();
        string name = "Ann";
        int id = 3;

        AssertGolden(
            shop,
            shop.Set<Rel.Order>().Where(o => o.Customer.Name == name).Select(o => o.Id),
            "SELECT \"t0\".\"Id\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1",
            "Ann"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Note>().Where(n => n.Customer!.Name == name).Select(n => n.Id),
            "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" LEFT JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1",
            "Ann"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Order>()
                .Where(o => o.Customer.Name == name && o.Customer.Id > id)
                .OrderBy(o => o.Customer.Name)
                .Select(o => o.Customer.Name),
            "SELECT \"t1\".\"Name\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Name\" = $1 AND \"t1\".\"Id\" > $2 ORDER BY \"t1\".\"Name\"",
            "Ann",
            3
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Line>().Where(l => l.Order.Customer.Name == name).Select(l => l.LineNo),
            "SELECT \"t0\".\"LineNo\" FROM \"Line\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"OrderId\" = \"t1\".\"Id\""
                + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"CustomerId\" = \"t2\".\"Id\" WHERE \"t2\".\"Name\" = $1",
            "Ann"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Customer>().Where(c => c.Profile!.Bio == name).Select(c => c.Id),
            "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Profile\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                + " WHERE \"t1\".\"Bio\" = $1",
            "Ann"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Order>().Skip(1).Where(o => o.Customer.Name == name).Select(o => o.Id),
            "SELECT \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"CustomerId\" AS \"c1\", \"t0\".\"PlacedOn\" AS \"c2\","
                + " \"t0\".\"Total\" AS \"c3\" FROM \"Order\" AS \"t0\" OFFSET $1) AS \"t1\""
                + " INNER JOIN \"Customer\" AS \"t2\" ON \"t1\".\"c1\" = \"t2\".\"Id\" WHERE \"t2\".\"Name\" = $2",
            1L,
            "Ann"
        );
    }

    [Fact]
    public void Required_navigation_after_an_optional_one_left_joins()
    {
        using var memos = new MemoContext(new DbContextOptionsBuilder<MemoContext>().UsePostgres(Offline).Options);
        string city = "Oslo";

        AssertGolden(
            memos,
            memos.Set<Memo>().Where(m => m.Person!.Address.City == city).Select(m => m.Id),
            "SELECT \"t0\".\"Id\" FROM \"Memo\" AS \"t0\" LEFT JOIN \"Person\" AS \"t1\" ON \"t0\".\"PersonId\" = \"t1\".\"Id\""
                + " LEFT JOIN \"Address\" AS \"t2\" ON \"t1\".\"AddressId\" = \"t2\".\"Id\" WHERE \"t2\".\"City\" = $1",
            "Oslo"
        );
    }

    [Fact]
    public void Null_comparison()
    {
        using Rel.ShopContext shop = Shop();

        AssertGolden(
            shop,
            shop.Set<Rel.Note>().Where(n => n.Customer == null).Select(n => n.Id),
            "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" WHERE \"t0\".\"CustomerId\" IS NULL"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Note>().Where(n => null != n.Customer).Select(n => n.Id),
            "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" WHERE \"t0\".\"CustomerId\" IS NOT NULL"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Customer>().Where(c => c.Profile == null).Select(c => c.Id),
            "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Profile\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                + " WHERE \"t1\".\"CustomerId\" IS NULL"
        );
        AssertGolden(
            shop,
            shop.Set<Rel.Customer>().Where(c => c.Passport != null).Select(c => c.Id),
            "SELECT \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Passport\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                + " WHERE \"t1\".\"Id\" IS NOT NULL"
        );
    }

    [Fact]
    public void Navigation_as_element()
    {
        using Rel.ShopContext shop = Shop();
        const string customers =
            "SELECT \"t1\".\"Id\", \"t1\".\"Name\" FROM \"Note\" AS \"t0\" LEFT JOIN \"Customer\" AS \"t1\""
            + " ON \"t0\".\"CustomerId\" = \"t1\".\"Id\"";
        IQueryable<Rel.Customer?> notes = shop.Set<Rel.Note>().Select(n => n.Customer);
        AssertGolden(shop, notes, customers);

        Rel.Customer?[] shaped = Shape(
            shop,
            notes,
            ["Id", "Name"],
            [
                [1, "Ann"],
                [null, null],
            ]
        );
        Assert.Equal("Ann", shaped[0]!.Name);
        Assert.Null(shaped[1]);

        var pairs = shop.Set<Rel.Note>().Select(n => new { n, n.Customer });
        AssertGolden(
            shop,
            pairs,
            "SELECT \"t0\".\"Id\", \"t0\".\"CustomerId\", \"t1\".\"Id\", \"t1\".\"Name\" FROM \"Note\" AS \"t0\""
                + " LEFT JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
        );
        var shapedPairs = Shape(
            shop,
            pairs,
            ["Id", "CustomerId", "Id", "Name"],
            [
                [7, 1, 1, "Ann"],
                [8, null, null, null],
            ]
        );
        Assert.Equal(7, shapedPairs[0].n.Id);
        Assert.Equal("Ann", shapedPairs[0].Customer!.Name);
        Assert.Equal(8, shapedPairs[1].n.Id);
        Assert.Null(shapedPairs[1].Customer);

        IQueryable<Rel.Customer> required = shop.Set<Rel.Order>().Select(o => o.Customer);
        AssertGolden(
            shop,
            required,
            "SELECT \"t1\".\"Id\", \"t1\".\"Name\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\""
                + " ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
        );
        IQueryable<string> names = shop.Set<Rel.Note>().Select(n => n.Customer).Where(c => c != null).Select(c => c!.Name);
        AssertGolden(
            shop,
            names,
            "SELECT \"t1\".\"Name\" FROM \"Note\" AS \"t0\" LEFT JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
                + " WHERE \"t1\".\"Id\" IS NOT NULL"
        );
    }

    [Fact]
    public async Task EF_Property()
    {
        using Rel.ShopContext shop = Shop();
        int? id = 5;
        int key = 3;

        IQueryable<int> byShadow = shop.Set<Rel.Note>().Where(n => EF.Property<int?>(n, "CustomerId") == id).Select(n => n.Id);
        IQueryable<int> byKey = shop.Set<Rel.Note>().Where(n => EF.Property<int>(n, "Id") == key).Select(n => n.Id);
        AssertGolden(shop, byShadow, "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" WHERE \"t0\".\"CustomerId\" = $1", 5);
        AssertGolden(shop, byKey, "SELECT \"t0\".\"Id\" FROM \"Note\" AS \"t0\" WHERE \"t0\".\"Id\" = $1", 3);

        ShapeKey shape = ShapeKey.Capture(byShadow.Expression, TerminalOperator.ToList);
        Assert.True(shape.Matches(byShadow.Expression, TerminalOperator.ToList));
        Assert.False(shape.Matches(byKey.Expression, TerminalOperator.ToList));
        Assert.DoesNotContain(shape.Slots, slot => slot.Type == typeof(string));

        AssertGolden(
            shop,
            shop.Set<Rel.Order>().Select(o => EF.Property<string>(EF.Property<Rel.Customer>(o, "Customer"), "Name")),
            "SELECT \"t1\".\"Name\" FROM \"Order\" AS \"t0\" INNER JOIN \"Customer\" AS \"t1\" ON \"t0\".\"CustomerId\" = \"t1\".\"Id\""
        );

        string column = "CustomerId";
        IQueryable<int> variable = shop.Set<Rel.Note>().Where(n => EF.Property<int?>(n, column) == id).Select(n => n.Id);
        NotSupportedException refused = await Assert.ThrowsAsync<NotSupportedException>(() => variable.ToListAsync());
        Assert.Equal("EF.Property(n, column): the property name of EF.Property must be a constant.", refused.Message);

        IQueryable<int> unknown = shop.Set<Rel.Note>().Where(n => EF.Property<int?>(n, "Missing") == id).Select(n => n.Id);
        NotSupportedException missing = await Assert.ThrowsAsync<NotSupportedException>(() => unknown.ToListAsync());
        Assert.Equal(
            "EF.Property(n, <String>): the entity type Note has no property or navigation of that name.",
            missing.Message
        );

        IQueryable<int> mistyped = shop.Set<Rel.Note>().Where(n => EF.Property<long>(n, "Id") > 0L).Select(n => n.Id);
        NotSupportedException wrongType = await Assert.ThrowsAsync<NotSupportedException>(() => mistyped.ToListAsync());
        Assert.Equal("EF.Property(n, <String>): the property's type is Int32, not Int64.", wrongType.Message);
        IQueryable<int> wrongEntity = shop.Set<Rel.Note>()
            .Where(n => EF.Property<Rel.Order>(n, "Customer") == null)
            .Select(n => n.Id);
        NotSupportedException entityType = await Assert.ThrowsAsync<NotSupportedException>(() => wrongEntity.ToListAsync());
        Assert.Equal("EF.Property(n, <String>): the property's type is Customer, not Order.", entityType.Message);

        var note = new Rel.Note();
        InvalidOperationException outside = Assert.Throws<InvalidOperationException>(() => EF.Property<int>(note, "CustomerId"));
        Assert.Equal("EF.Property can only be used inside a LINQ query.", outside.Message);
    }

    [Fact]
    public async Task Refusals()
    {
        using Rel.ShopContext shop = Shop();
        using var blog = new Rel.BlogContext(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        var customer = new Rel.Customer { Id = 1 };

        await Refused(shop.Set<Rel.Customer>().Where(c => c.Orders.Any()), "c.Orders" + Later);
        await Refused(shop.Set<Rel.Customer>().Select(c => c.Orders.Count()), "c.Orders" + Later);
        await Refused(shop.Set<Rel.Customer>().Select(c => c.Orders), "c.Orders" + Later);
        await Refused(shop.Set<Rel.Order>().Select(o => o.Customer.Orders), "o.Customer.Orders" + Later);
        await Refused(blog.Set<Rel.Post>().Select(p => p.Tags), "p.Tags" + Later);
        await Refused(
            shop.Set<Rel.Order>().Where(o => o.Customer == customer),
            "o.Customer: an entity cannot be used as a value."
        );
    }

    private static async Task Refused<T>(IQueryable<T> query, string message)
    {
        NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() => query.ToListAsync());
        Assert.Equal(message, error.Message);
    }

    private static Rel.ShopContext Shop() => new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);

    private static void AssertGolden<T>(DbContext context, IQueryable<T> query, string sql, params object?[] values)
    {
        (string generated, IReadOnlyList<object?> written) = context.QueryProvider.TranslateForTest(
            query.Expression,
            TerminalOperator.ToList
        );

        Assert.Equal(sql, generated);
        Assert.Equal(values, written);
    }

    private static T[] Shape<T>(DbContext context, IQueryable<T> query, string[] names, object?[][] rows)
    {
        ShapeKey key = ShapeKey.Capture(query.Expression, TerminalOperator.ToList);
        Assert.True(key.TryMatch(query.Expression, TerminalOperator.ToList, out object?[] values));
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            context.GetModel(),
            context.GetRowTypes(),
            context.Options.Provider!.Dialect,
            sensitive: false
        );
        QueryShaper<T> shaper = ShaperFactory.Create<T>(translated.Projection);
        var reader = new TestRowReader(names, rows);
        var context2 = new ShapingContext(new StateManager(), Tracking: false, Sensitive: false);
        List<T> shaped = [];
        while (reader.ReadAsync().AsTask().GetAwaiter().GetResult())
            shaped.Add(shaper.Shape(reader, context2));
        return [.. shaped];
    }
}
