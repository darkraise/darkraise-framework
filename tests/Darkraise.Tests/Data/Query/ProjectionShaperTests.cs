using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Model;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Model;
using Xunit;

namespace Darkraise.Tests.Data.Query;

[Collection(AllocationCollectionDefinition.Name)]
public sealed class ProjectionShaperTests
{
    private const int Rows = 1_000;
    private const long Margin = 1024;
    private const int Attempts = 3;

    private const string NullFault = ": the column holds NULL and the target cannot.";

    private static readonly DateTime At = new(2026, 12, 4, 10, 30, 0, DateTimeKind.Utc);
    private static readonly Guid Token = new([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]);

    private static object? sink;

    public sealed record NameRecord(int Id, string Name);

    public sealed class ConstructorDto(int id, string? nickname)
    {
        public int Id { get; } = id;

        public string? Nickname { get; } = nickname;
    }

    public sealed class CountDto(int length)
    {
        public int Length { get; } = length;
    }

    public sealed class ValueDto
    {
        public decimal Amount { get; set; }
    }

    public sealed class InitializerDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public Status Level { get; set; }

        public Status Tier { get; set; }

        public Status? Rank { get; set; }

        public Mood? Mood { get; set; }

        public decimal? Discount { get; set; }

        public byte[]? Photo { get; set; }
    }

    [Fact]
    public void Shapes_every_form()
    {
        Each(ScalarKind.Boolean, true);
        Each(ScalarKind.Int16, (short)5);
        Each(ScalarKind.Int32, 6);
        Each(ScalarKind.Int64, 7L);
        Each(ScalarKind.Single, 1.5f);
        Each(ScalarKind.Double, 2.5);
        Each(ScalarKind.Decimal, 3.25m);
        Each(ScalarKind.Guid, Token);
        Each(ScalarKind.DateOnly, new DateOnly(2026, 12, 4));
        Each(ScalarKind.TimeOnly, new TimeOnly(10, 30));
        Each(ScalarKind.DateTime, At);
        Each(ScalarKind.DateTimeOffset, new DateTimeOffset(At));
        Each(ScalarKind.TimeSpan, TimeSpan.FromMinutes(5));
        Assert.Equal("Ada", Scalar<string>(ScalarKind.String, "Ada"));
        Assert.Null(Scalar<string>(ScalarKind.String, null));
        Assert.Equal([1, 2], Scalar<byte[]>(ScalarKind.Bytes, new byte[] { 1, 2 }));
        Assert.Null(Scalar<byte[]>(ScalarKind.Bytes, null));
        Each(ScalarKind.Int32, Status.Gold, column: 3);
        Each(ScalarKind.String, Status.Silver, column: nameof(Status.Silver));
        Assert.Equal(Mood.Busy, Scalar<Mood?>(ScalarKind.String, nameof(Mood.Busy)));
        Assert.Null(Scalar<Mood?>(ScalarKind.String, null));

        using QueryShop shop = QueryShop.Offline();
        Assert.Equal(new { Id = 7, Name = "Ada" }, Shape(shop, shop.Patrons.Select(p => new { p.Id, p.Name }), 7, "Ada"));
        Assert.Equal(new NameRecord(7, "Ada"), Shape(shop, shop.Patrons.Select(p => new NameRecord(p.Id, p.Name)), 7, "Ada"));
        ConstructorDto constructed = Shape(shop, shop.Patrons.Select(p => new ConstructorDto(p.Id, p.Nickname)), 7, null);
        Assert.Equal((7, (string?)null), (constructed.Id, constructed.Nickname));

        InitializerDto initialized = Shape(
            shop,
            shop.Patrons.Select(p => new InitializerDto
            {
                Id = p.Id,
                Name = p.Name,
                Level = p.Level,
                Tier = p.Tier,
                Rank = p.Rank,
                Mood = p.Mood,
                Discount = p.Discount,
                Photo = p.Photo,
            }),
            7,
            "Ada",
            3,
            nameof(Status.Silver),
            2,
            nameof(Mood.Busy),
            1.5m,
            null
        );
        Assert.Equal(
            (7, "Ada", Status.Gold, Status.Silver, (Status?)Status.Silver, (Mood?)Mood.Busy, (decimal?)1.5m, (byte[]?)null),
            (
                initialized.Id,
                initialized.Name,
                initialized.Level,
                initialized.Tier,
                initialized.Rank,
                initialized.Mood,
                initialized.Discount,
                initialized.Photo
            )
        );
        InitializerDto nulls = Shape(
            shop,
            shop.Patrons.Select(p => new InitializerDto { Rank = p.Rank, Mood = p.Mood }),
            null,
            null
        );
        Assert.Equal(((Status?)null, (Mood?)null), (nulls.Rank, nulls.Mood));

        Assert.Equal(
            new { Id = 7, Inner = new { Name = "Ada", Age = 30 } },
            Shape(shop, shop.Patrons.Select(p => new { p.Id, Inner = new { p.Name, p.Age } }), 7, "Ada", 30)
        );

        RuntimeEntityType<Patron> type = Assert.IsType<RuntimeEntityType<Patron>>(shop.GetModel().FindEntityType(typeof(Patron)));
        var holding = Shape(shop, shop.Patrons.Select(p => new { p, p.Id }), [.. EntityRow(type, 9, "Grace"), 9]);
        Assert.Equal((9, "Grace", 9), (holding.p.Id, holding.p.Name, holding.Id));
        Assert.Equal(EntityState.Unchanged, shop.Entry(holding.p).State);
    }

    [Fact]
    public void Null_into_value_type()
    {
        using QueryShop shop = QueryShop.Offline();

        AssertNull(shop, shop.Patrons.Select(p => p.Discount!.Value), "the result from p.Discount.Value");
        AssertNull(shop, shop.Patrons.Select(p => p.Nickname!.Length), "the result from p.Nickname.Length");
        AssertNull(shop, shop.Patrons.Select(p => new CountDto(p.Nickname!.Length)), "CountDto(length) from p.Nickname.Length");
        AssertNull(
            shop,
            shop.Patrons.Select(p => new ValueDto { Amount = p.Discount!.Value }),
            "ValueDto.Amount from p.Discount.Value"
        );

        Assert.Null(Shape(shop, shop.Patrons.Select(p => p.Nickname), [null]));
        Assert.Null(Shape(shop, shop.Patrons.Select(p => new { p.Photo }), [null]).Photo);
    }

    [Fact]
    public void Scalar_allocations()
    {
        TestRowReader reader = new(["c0"], [.. Enumerable.Range(0, Rows).Select(i => new object?[] { i })]);
        QueryShaper<int> shaper = ShaperFactory.Create<int>(new ScalarProjection(ScalarKind.Int32, 0, typeof(int), "p.Age"));
        ShapingContext context = new(new StateManager(), Tracking: false, Sensitive: false);
        List<int> list = new(Rows);

        Shaped(reader, shaper, context, list);
        ByHand(reader, list);
        long measured = 0;
        long budget = 0;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            measured = Shaped(reader, shaper, context, list);
            budget = ByHand(reader, list);
            if (measured - budget < Margin)
                break;
        }

        Assert.Equal(Rows - 1, list[^1]);
        Assert.True(measured - budget < Margin, $"Shaping allocated {measured} bytes, the hand-written loop {budget}.");
    }

    private static long Shaped(TestRowReader reader, QueryShaper<int> shaper, ShapingContext context, List<int> list)
    {
        list.Clear();
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
            list.Add(shaper.Shape(reader, context));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        sink = list;
        return allocated;
    }

    private static long ByHand(TestRowReader reader, List<int> list)
    {
        list.Clear();
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
            list.Add(reader.GetInt32(0));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        sink = list;
        return allocated;
    }

    // A value type is checked as itself, then its nullable form with a value and with NULL.
    private static void Each<T>(ScalarKind kind, T value, object? column = null)
        where T : struct
    {
        column ??= value;
        Assert.Equal(value, Scalar<T>(kind, column));
        Assert.Equal(value, Scalar<T?>(kind, column));
        Assert.Null(Scalar<T?>(kind, null));
    }

    private static T Scalar<T>(ScalarKind kind, object? column)
    {
        TestRowReader reader = new(
            ["c0"],
            [
                [column],
            ]
        );
        Assert.True(Next(reader));
        QueryShaper<T> shaper = ShaperFactory.Create<T>(new ScalarProjection(kind, 0, typeof(T), "p.Value"));
        return shaper.Shape(reader, new ShapingContext(new StateManager(), Tracking: true, Sensitive: false));
    }

    private static void AssertNull<T>(QueryShop shop, IQueryable<T> query, string member)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Shape(shop, query, [null]));
        Assert.Equal(member + NullFault, error.Message);
    }

    // The query's plan as the translator writes it, shaping one row of the outermost select list.
    private static T Shape<T>(QueryShop shop, IQueryable<T> query, params object?[] row)
    {
        ShapeKey key = ShapeKey.Capture(query.Expression, TerminalOperator.ToList);
        Assert.True(key.TryMatch(query.Expression, TerminalOperator.ToList, out object?[] values));
        ProjectionPlan plan = QueryTranslator
            .Translate(
                key,
                NullPattern.Of(key.Slots, values),
                shop.GetModel(),
                shop.GetRowTypes(),
                shop.Options.Provider!.Dialect,
                false
            )
            .Projection;
        TestRowReader reader = new([.. row.Select((_, i) => $"c{i}")], [row]);
        Assert.True(Next(reader));
        return ShaperFactory
            .Create<T>(plan)
            .Shape(reader, new ShapingContext(shop.StateManager, Tracking: true, Sensitive: false));
    }

    private static bool Next(TestRowReader reader)
    {
        ValueTask<bool> read = reader.ReadAsync();
        return read.IsCompleted ? read.Result : throw new InvalidOperationException("A test reader read did not complete.");
    }

    private static object?[] EntityRow(RuntimeEntityType<Patron> type, int id, string name) =>
        [
            .. type.Properties.Select<RuntimeProperty, object?>(property =>
                property.Name == nameof(Patron.Id) ? id
                : property.Name == nameof(Patron.Name) ? name
                : property.IsNullable ? null
                : property.EnumAsString ? nameof(Status.Gold)
                : property.Kind switch
                {
                    ScalarKind.Boolean => true,
                    ScalarKind.Int16 => (short)1,
                    ScalarKind.Int32 => 1,
                    ScalarKind.Int64 => 1L,
                    ScalarKind.Single => 1.5f,
                    ScalarKind.Double => 1.5,
                    ScalarKind.Decimal => 1.5m,
                    ScalarKind.String => "text",
                    ScalarKind.Guid => Token,
                    ScalarKind.DateTime => At,
                    _ => throw new ArgumentOutOfRangeException(nameof(type)),
                }
            ),
        ];
}
