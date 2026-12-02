using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class MaterializerTests
{
    public sealed class ShopContext;

    public sealed class Order
    {
        public int Id { get; set; }

        public string Customer { get; set; } = "";

        public string? Note { get; set; }

        public decimal Total { get; set; }

        public DateTime? Shipped { get; set; }
    }

    private static readonly DateTime ShippedAt = new(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Rows_become_entities()
    {
        RuntimeEntityType<Order> order = OrderType();
        TestRowReader reader = new(
            ["total", "SHIPPED", "note", "id", "Customer"],
            [
                [12.5m, ShippedAt, "fragile", 1, "Ada"],
                [0m, null, null, 2, "Grace"],
            ]
        );

        EntityMaterializer<Order> materializer = EntityMaterializer<Order>.For(order, reader);
        Assert.Equal(order.Properties.Count, reader.OrdinalLookups);

        List<Order> orders = [];
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            orders.Add(materializer.Materialize(reader));

        Assert.Equal(order.Properties.Count, reader.OrdinalLookups);
        Assert.Equal(2, orders.Count);
        Assert.Equal((1, "Ada", "fragile", 12.5m, (DateTime?)ShippedAt), Values(orders[0]));
        Assert.Equal((2, "Grace", (string?)null, 0m, (DateTime?)null), Values(orders[1]));
    }

    [Fact]
    [SuppressMessage(
        "Usage",
        "CA2201",
        Justification = "RowReader's getters document IndexOutOfRangeException, as ADO.NET does; the test throws one."
    )]
    public async Task Mapping_failures()
    {
        RuntimeEntityType<Order> order = OrderType();
        string[] names = ["Id", "Customer", "Note", "Total", "Shipped"];

        TestRowReader lacking = new(["Id", "Customer", "Total", "Shipped"], []);
        InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() =>
            EntityMaterializer<Order>.For(order, lacking)
        );
        Assert.StartsWith("Order.Note (column Note, text): ", missing.Message);
        Assert.IsType<IndexOutOfRangeException>(missing.InnerException);

        InvalidOperationException nullKey = await Fails(
            order,
            new TestRowReader(
                names,
                [
                    [null, "Ada", null, 1m, null],
                ]
            )
        );
        Assert.StartsWith("Order.Id (column Id, integer): ", nullKey.Message);
        Assert.Null(nullKey.InnerException);

        InvalidOperationException nullRequired = await Fails(
            order,
            new TestRowReader(
                names,
                [
                    [1, null, null, 1m, null],
                ]
            )
        );
        Assert.StartsWith("Order.Customer (column Customer, text): ", nullRequired.Message);
        Assert.Null(nullRequired.InnerException);

        InvalidOperationException wrongType = await Fails(
            order,
            new TestRowReader(
                names,
                [
                    [1, "Ada", null, "1.5", null],
                ]
            )
        );
        Assert.StartsWith("Order.Total (column Total, numeric): ", wrongType.Message);
        Assert.IsType<InvalidCastException>(wrongType.InnerException);

        InvalidCastException refused = new("refused");
        TestRowReader refusing = new(
            names,
            [
                [1, "Ada", null, 1m, ShippedAt],
            ]
        );
        refusing.ThrowOn(4, refused);
        InvalidOperationException cast = await Fails(order, refusing);
        Assert.StartsWith("Order.Shipped (column Shipped, timestamp with time zone): ", cast.Message);
        Assert.Same(refused, cast.InnerException);

        IndexOutOfRangeException outOfRange = new("index");
        TestRowReader indexing = new(
            names,
            [
                [1, "Ada", null, 1m, null],
            ]
        );
        indexing.ThrowOn(3, outOfRange);
        InvalidOperationException index = await Fails(order, indexing);
        Assert.StartsWith("Order.Total (column Total, numeric): ", index.Message);
        Assert.Same(outOfRange, index.InnerException);

        DatabaseServerException server = new("server", "57014", "ERROR", "canceling statement");
        TestRowReader failing = new(
            names,
            [
                [1, "Ada", null, 1m, null],
            ]
        );
        failing.ThrowOn(1, server);
        Assert.True(await failing.ReadAsync(TestContext.Current.CancellationToken));
        EntityMaterializer<Order> materializer = EntityMaterializer<Order>.For(order, failing);
        Assert.Same(server, Assert.Throws<DatabaseServerException>(() => materializer.Materialize(failing)));
    }

    private static async Task<InvalidOperationException> Fails(RuntimeEntityType<Order> order, TestRowReader reader)
    {
        EntityMaterializer<Order> materializer = EntityMaterializer<Order>.For(order, reader);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        return Assert.Throws<InvalidOperationException>(() => materializer.Materialize(reader));
    }

    private static (int, string, string?, decimal, DateTime?) Values(Order order) =>
        (order.Id, order.Customer, order.Note, order.Total, order.Shipped);

    private static RuntimeEntityType<Order> OrderType()
    {
        ModelBuilder model = new();
        model.Entity<Order>();
        return Assert.IsType<RuntimeEntityType<Order>>(
            model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create()).EntityTypes[0]
        );
    }
}
