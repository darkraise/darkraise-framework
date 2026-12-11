using System.Collections;
using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class CollectionShapingTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private static readonly DateTimeOffset On = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    // The columns of an order, in the order the rows below write them.
    private static readonly string[] OrderColumns = ["Id", "CustomerId", "PlacedOn", "Total"];

    private static readonly RowIdentity FirstInt = new([0], [ScalarKind.Int32]);

    public sealed record ArrayDto(string Name, Rel.Order[] Orders);

    public sealed class BoundDto
    {
        public string Name { get; set; } = "";

        public List<decimal> Totals { get; set; } = [];
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void An_identity_has_one_kind_per_column()
    {
        Assert.Throws<ArgumentException>(() => new RowIdentity([0, 1], [ScalarKind.Int32]));
        Assert.Throws<ArgumentException>(() => new RowIdentity([], []));
    }

    [Fact]
    public async Task Completes_a_list_member()
    {
        var shape = new { Name = "", Orders = new List<Rel.Order>() };
        // Name, the customer's key, the order.
        TestRowReader reader = Reader([
            ["Ann", 1, 10, 1, On, 5m],
            ["Ann", 1, 11, 1, On, 7m],
            ["Bob", 2, null, null, null, null],
        ]);
        NewProjection plan = New(
            shape,
            new RowIdentity([1], [ScalarKind.Int32]),
            Name(0),
            new CollectionProjection(Orders(2), CollectionKind.List, typeof(List<Rel.Order>), Key(2), "c.Orders")
        );
        var elements = Elements(shape, reader, plan);

        Assert.True(await elements.MoveNextAsync(Token));
        // The first result is yielded on the row that starts the second, with every order of its own rows.
        Assert.Equal("Bob", reader.GetString(0));
        var ann = elements.Current;
        Assert.Equal("Ann", ann.Name);
        Assert.Equal([10, 11], ann.Orders.Select(o => o.Id));
        Assert.Equal([5m, 7m], ann.Orders.Select(o => o.Total));

        Assert.True(await elements.MoveNextAsync(Token));
        var bob = elements.Current;
        Assert.Equal("Bob", bob.Name);
        Assert.Empty(bob.Orders);
        Assert.False(await elements.MoveNextAsync(Token));
    }

    [Fact]
    public async Task Array_and_bound_list()
    {
        NewProjection arrays = new(
            typeof(ArrayDto).GetConstructors().Single(),
            [Name(0), new CollectionProjection(Orders(2), CollectionKind.Array, typeof(Rel.Order[]), Key(2), "c.Orders")],
            [],
            typeof(ArrayDto),
            "new ArrayDto(c.Name, c.Orders.ToArray())"
        )
        {
            Identity = new RowIdentity([1], [ScalarKind.Int32]),
        };
        List<ArrayDto> dtos = await Read<ArrayDto>(
            arrays,
            [
                ["Ann", 1, 10, 1, On, 5m],
                ["Ann", 1, 11, 1, On, 7m],
                ["Bob", 2, null, null, null, null],
            ]
        );
        Assert.Equal([10, 11], Assert.IsType<Rel.Order[]>(dtos[0].Orders).Select(o => o.Id));
        Assert.Empty(dtos[1].Orders);

        // Name, the customer's key, the order's key (hidden), its total.
        NewProjection bound = new(
            typeof(BoundDto).GetConstructors().Single(),
            [],
            [
                (typeof(BoundDto).GetProperty(nameof(BoundDto.Name))!, Name(0)),
                (
                    typeof(BoundDto).GetProperty(nameof(BoundDto.Totals))!,
                    new CollectionProjection(
                        new ScalarProjection(ScalarKind.Decimal, 3, typeof(decimal), "o.Total"),
                        CollectionKind.List,
                        typeof(List<decimal>),
                        Key(2),
                        "c.Orders.Select(o => o.Total).ToList()"
                    )
                ),
            ],
            typeof(BoundDto),
            "new BoundDto { … }"
        )
        {
            Identity = new RowIdentity([1], [ScalarKind.Int32]),
        };
        List<BoundDto> totals = await Read<BoundDto>(
            bound,
            [
                ["Ann", 1, 10, 5m],
                ["Ann", 1, 11, 5m],
                ["Bob", 2, null, null],
            ]
        );
        Assert.Equal(["Ann", "Bob"], totals.Select(dto => dto.Name));
        Assert.Equal([5m, 5m], totals[0].Totals);
        Assert.Empty(totals[1].Totals);
    }

    [Fact]
    public async Task Side_by_side_collections()
    {
        var shape = new
        {
            Id = 0,
            Orders = new List<Rel.Order>(),
            Totals = new List<decimal>(),
        };
        // The customer's key, the order, a line's key (hidden) and its price: each order beside each line.
        object?[][] rows =
        [
            .. from order in new object?[][] { [10, 1, On, 5m], [11, 1, On, 7m] }
            from line in new object?[][] { [100, 2m], [101, 2m], [102, 3m] }
            select (object?[])[1, .. order, .. line],
        ];
        NewProjection plan = New(
            shape,
            FirstInt,
            new ScalarProjection(ScalarKind.Int32, 0, typeof(int), "c.Id"),
            new CollectionProjection(Orders(1), CollectionKind.List, typeof(List<Rel.Order>), Key(1), "c.Orders"),
            new CollectionProjection(
                new ScalarProjection(ScalarKind.Decimal, 6, typeof(decimal), "l.Price"),
                CollectionKind.List,
                typeof(List<decimal>),
                Key(5),
                "c.Lines.Select(l => l.Price).ToList()"
            )
        );

        var result = Assert.Single(await Read(shape, plan, rows));

        Assert.Equal([10, 11], result.Orders.Select(o => o.Id));
        Assert.Equal([2m, 2m, 3m], result.Totals);
    }

    [Fact]
    public async Task Null_element_against_absent_row()
    {
        var shape = new { Id = 0, Notes = new List<string?>() };
        NewProjection plan = New(
            shape,
            FirstInt,
            new ScalarProjection(ScalarKind.Int32, 0, typeof(int), "c.Id"),
            new CollectionProjection(
                new ScalarProjection(ScalarKind.String, 2, typeof(string), "o.Note"),
                CollectionKind.List,
                typeof(List<string>),
                Key(1),
                "c.Orders.Select(o => o.Note).ToList()"
            )
        );

        // The customer's key, the order's key (hidden), its note.
        var results = await Read(
            shape,
            plan,
            [
                [1, 10, "a"],
                [1, 11, null],
                [2, null, null],
            ]
        );

        Assert.Equal(["a", null], results[0].Notes);
        Assert.Empty(results[1].Notes);
    }

    [Fact]
    public async Task Identity_by_key_and_by_row_number()
    {
        var shape = new { Id = 0, Labels = new List<string>() };
        ScalarProjection label = new(ScalarKind.String, 3, typeof(string), "l.Label");

        // The customer's key, a two-part key (hidden), the label.
        NewProjection byKey = New(
            shape,
            FirstInt,
            new ScalarProjection(ScalarKind.Int32, 0, typeof(int), "c.Id"),
            new CollectionProjection(
                label,
                CollectionKind.List,
                typeof(List<string>),
                new RowIdentity([1, 2], [ScalarKind.Int32, ScalarKind.Int32]),
                "labels"
            )
        );
        var keyed = await Read(
            shape,
            byKey,
            [
                [1, 10, 1, "x"],
                [1, 10, 1, "x"],
                [1, 10, 2, "x"],
                [1, 11, 1, "y"],
            ]
        );
        Assert.Equal(["x", "x", "y"], Assert.Single(keyed).Labels);

        // The customer's key, the row number (hidden), an unused column, the label.
        NewProjection byNumber = New(
            shape,
            FirstInt,
            new ScalarProjection(ScalarKind.Int32, 0, typeof(int), "c.Id"),
            new CollectionProjection(
                label,
                CollectionKind.List,
                typeof(List<string>),
                new RowIdentity([1], [ScalarKind.Int64]),
                "labels"
            )
        );
        var numbered = await Read(
            shape,
            byNumber,
            [
                [1, 1L, null, "x"],
                [1, 1L, null, "x"],
                [1, 2L, null, "x"],
                [2, 1L, null, "z"],
            ]
        );
        Assert.Equal(["x", "x"], numbered[0].Labels);
        Assert.Equal(["z"], numbered[1].Labels);
    }

    [Fact]
    public async Task Whole_result_collection()
    {
        CollectionProjection plan = new(Orders(1), CollectionKind.List, typeof(List<Rel.Order>), Key(1), "c.Orders")
        {
            Result = FirstInt,
        };

        // The customer's key, the order.
        List<List<Rel.Order>> results = await Read<List<Rel.Order>>(
            plan,
            [
                [1, 10, 1, On, 5m],
                [1, 11, 1, On, 7m],
                [2, null, null, null, null],
                [3, 12, 3, On, 1m],
            ]
        );

        Assert.Equal(
            [
                [10, 11],
                [],
                [12],
            ],
            results.Select(orders => orders.Select(o => o.Id).ToArray())
        );
    }

    [Theory]
    [MemberData(nameof(CollectionBuilderTests.Scalars), MemberType = typeof(CollectionBuilderTests))]
    public async Task Scalar_kinds(ScalarKind kind, Type type, object? first, object? second)
    {
        CollectionProjection plan = new(
            new ScalarProjection(kind, 2, type, "o.Value"),
            CollectionKind.List,
            typeof(List<>).MakeGenericType(type),
            Key(1),
            "c.Orders.Select(o => o.Value).ToList()"
        )
        {
            Result = FirstInt,
        };

        // The customer's key, the element's key (hidden), the value: the reader refuses a getter of another type.
        object result = Assert.Single(
            await Read<object>(
                plan,
                [
                    [1, 10, first],
                    [1, 11, second],
                ]
            )
        );

        Assert.Equal(typeof(List<>).MakeGenericType(type), result.GetType());
        Assert.Equal([first, second], ((IEnumerable)result).Cast<object?>());
    }

    private static ScalarProjection Name(int ordinal) => new(ScalarKind.String, ordinal, typeof(string), "c.Name");

    private static RowIdentity Key(int ordinal) => new([ordinal], [ScalarKind.Int32]);

    // An order read through a LEFT JOIN from the four columns at first.
    private static EntityProjection Orders(int first)
    {
        using Rel.ShopContext shop = new(new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(Offline).Options);
        RuntimeEntityType order = shop.GetModel().FindEntityType(typeof(Rel.Order))!;
        int[] ordinals =
        [
            .. order.Properties.Select(property =>
            {
                int column = Array.IndexOf(OrderColumns, property.Name);
                Assert.True(column >= 0, $"Order.{property.Name} has no column in these rows.");
                return first + column;
            }),
        ];
        return new EntityProjection(order, ordinals, "o") { Optional = true };
    }

    private static NewProjection New<T>(T shape, RowIdentity identity, params ProjectionPlan[] arguments)
    {
        Assert.NotNull(shape);
        return new(typeof(T).GetConstructors().Single(), arguments, [], typeof(T), "new { … }") { Identity = identity };
    }

    private static TestRowReader Reader(object?[][] rows) =>
        new([.. Enumerable.Range(0, rows[0].Length).Select(i => $"c{i}")], rows);

    private static ElementReader<T> Elements<T>(T shape, TestRowReader reader, ProjectionPlan plan)
    {
        Assert.NotNull(shape);
        return Elements<T>(reader, plan);
    }

    private static ElementReader<T> Elements<T>(TestRowReader reader, ProjectionPlan plan) =>
        new(reader, ShaperFactory.Create<T>(plan), new ShapingContext(new StateManager(), Tracking: false, Sensitive: false));

    private static Task<List<T>> Read<T>(T shape, ProjectionPlan plan, object?[][] rows)
    {
        Assert.NotNull(shape);
        return Read<T>(plan, rows);
    }

    private static async Task<List<T>> Read<T>(ProjectionPlan plan, object?[][] rows)
    {
        ElementReader<T> elements = Elements<T>(Reader(rows), plan);
        List<T> results = [];
        while (await elements.MoveNextAsync(Token))
            results.Add(elements.Current);
        return results;
    }
}
