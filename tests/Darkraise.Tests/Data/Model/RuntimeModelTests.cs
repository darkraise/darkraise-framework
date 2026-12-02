using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class RuntimeModelTests
{
    public enum OrderStatus
    {
        Open,
        Closed,
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Order
    {
        public int CustomerId { get; set; }

        public int Number { get; set; }

        public DateTime CreatedAt { get; set; }

        public string? Note { get; set; }

        public DateTime Placed { get; set; }

        public OrderStatus Status { get; set; }
    }

    [Fact]
    public void Debug_string_lists_every_facet()
    {
        Assert.Equal(
            """
            Entity Darkraise.Tests.Data.Model.RuntimeModelTests+Customer table customers
              Property Id column Id integer not null kind Int32 generated OnAdd
              Property Name column Name text not null kind String
              Key PK_customers (Id)
            Entity Darkraise.Tests.Data.Model.RuntimeModelTests+Order table sales.orders
              Property CustomerId column CustomerId integer not null kind Int32
              Property Number column Number integer not null kind Int32
              Property CreatedAt column CreatedAt timestamp with time zone not null kind DateTime default now()
              Property Note column note character varying(200) null kind String maxlength 200 generated OnAddOrUpdate
              Property Placed column Placed timestamp with time zone not null kind DateTime
              Property Status column Status character varying(16) not null kind String maxlength 16 enum-as-string
              Key PK_orders (CustomerId, Number)
              Index IX_orders_Placed (Placed) unique
              Index IX_orders_Note_Placed (Note, Placed)

            """.ReplaceLineEndings("\n"),
            Model().ToDebugString()
        );
    }

    [Fact]
    public void Find_and_create()
    {
        RuntimeModel model = Model();

        Assert.Equal([typeof(Customer), typeof(Order)], model.EntityTypes.Select(entity => entity.ClrType));
        RuntimeEntityType<Order> order = Assert.IsType<RuntimeEntityType<Order>>(model.FindEntityType(typeof(Order)));
        Assert.Null(model.FindEntityType(typeof(string)));
        Assert.Equal(order.Properties.Select(property => property.Name), order.Binders.Select(binder => binder.PropertyName));
        Assert.Equal(Enumerable.Range(0, order.Properties.Count), order.Properties.Select(property => property.Index));

        Order first = order.Create();
        Order second = order.Create();
        Assert.NotNull(first);
        Assert.NotSame(first, second);
    }

    private static RuntimeModel Model()
    {
        RuntimeProperty[] customer =
        [
            new("Id", 0, typeof(int), "Id", "integer", ScalarKind.Int32, false, null, false, ValueGeneration.OnAdd, null),
            new("Name", 1, typeof(string), "Name", "text", ScalarKind.String, false, null, false, ValueGeneration.Never, null),
        ];
        RuntimeProperty[] order =
        [
            new(
                "CustomerId",
                0,
                typeof(int),
                "CustomerId",
                "integer",
                ScalarKind.Int32,
                false,
                null,
                false,
                ValueGeneration.Never,
                null
            ),
            new("Number", 1, typeof(int), "Number", "integer", ScalarKind.Int32, false, null, false, ValueGeneration.Never, null),
            new(
                "CreatedAt",
                2,
                typeof(DateTime),
                "CreatedAt",
                "timestamp with time zone",
                ScalarKind.DateTime,
                false,
                null,
                false,
                ValueGeneration.Never,
                "now()"
            ),
            new(
                "Note",
                3,
                typeof(string),
                "note",
                "character varying(200)",
                ScalarKind.String,
                true,
                200,
                false,
                ValueGeneration.OnAddOrUpdate,
                null
            ),
            new(
                "Placed",
                4,
                typeof(DateTime),
                "Placed",
                "timestamp with time zone",
                ScalarKind.DateTime,
                false,
                null,
                false,
                ValueGeneration.Never,
                null
            ),
            new(
                "Status",
                5,
                typeof(OrderStatus),
                "Status",
                "character varying(16)",
                ScalarKind.String,
                false,
                16,
                true,
                ValueGeneration.Never,
                null
            ),
        ];
        return new RuntimeModel([
            new RuntimeEntityType<Order>(
                "orders",
                "sales",
                order,
                new RuntimeKey("PK_orders", [order[0], order[1]]),
                [
                    new RuntimeIndex("IX_orders_Placed", [order[4]], true),
                    new RuntimeIndex("IX_orders_Note_Placed", [order[3], order[4]], false),
                ],
                Binders<Order>(order)
            ),
            new RuntimeEntityType<Customer>(
                "customers",
                null,
                customer,
                new RuntimeKey("PK_customers", [customer[0]]),
                [],
                Binders<Customer>(customer)
            ),
        ]);
    }

    private static ColumnBinder<TEntity>[] Binders<TEntity>(RuntimeProperty[] properties)
        where TEntity : class =>
        [
            .. properties.Select(property =>
            {
                PropertyInfo info = typeof(TEntity).GetProperty(property.Name)!;
                return ColumnBinders.Create<TEntity>(
                    new BinderSource(
                        typeof(TEntity).Name,
                        info.Name,
                        info.GetMethod!,
                        info.SetMethod!,
                        info.PropertyType,
                        property.EnumAsString
                    )
                )!;
            }),
        ];
}
