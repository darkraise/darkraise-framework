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
public sealed class EntityShaperTests
{
    private const int Rows = 1_000;

    // A per-row allocation of even 8 bytes adds 8 KiB over Rows rows, far above it.
    private const long Margin = 1024;
    private const int Attempts = 3;

    private static readonly DateTime At = new(2026, 12, 4, 10, 30, 0, DateTimeKind.Utc);

    // Every shaped entity is kept here, so neither the JIT's stack allocation nor dead-code removal elides one.
    private static object? sink;

    [Fact]
    public async Task Tracks_unchanged()
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType<Patron> type = PatronType(shop);
        TestRowReader reader = Reader(type, leading: 0, [Row(type, 1, "Ada"), Row(type, 2, "Grace")]);
        QueryShaper<Patron> shaper = ShaperFactory.Create<Patron>(Projection(type, leading: 0));
        ShapingContext context = new(shop.StateManager, Tracking: true, Sensitive: false);

        List<Patron> patrons = [];
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            patrons.Add(shaper.Shape(reader, context));

        Assert.Equal([(1, "Ada"), (2, "Grace")], patrons.Select(p => (p.Id, p.Name)));
        Assert.All(patrons, p => Assert.Equal(EntityState.Unchanged, shop.Entry(p).State));
    }

    [Fact]
    public async Task Identity_resolution()
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType<Patron> type = PatronType(shop);
        Patron tracked = new() { Id = 1, Name = "Ada" };
        shop.Patrons.Attach(tracked);
        tracked.Name = "Edited";
        shop.Entry(tracked).State = EntityState.Modified;
        TestRowReader reader = Reader(type, leading: 0, [Row(type, 1, "Ada")]);
        QueryShaper<Patron> shaper = ShaperFactory.Create<Patron>(Projection(type, leading: 0));

        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Patron shaped = shaper.Shape(reader, new ShapingContext(shop.StateManager, Tracking: true, Sensitive: false));

        Assert.Same(tracked, shaped);
        Assert.Equal("Edited", shaped.Name);
        Assert.Equal(EntityState.Modified, shop.Entry(shaped).State);
    }

    [Fact]
    public async Task No_tracking()
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType<Patron> type = PatronType(shop);
        TestRowReader reader = Reader(type, leading: 0, [Row(type, 1, "Ada")]);
        QueryShaper<Patron> shaper = ShaperFactory.Create<Patron>(Projection(type, leading: 0));
        ShapingContext untracked = new(shop.StateManager, Tracking: false, Sensitive: false);

        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Patron first = shaper.Shape(reader, untracked);
        Patron second = shaper.Shape(reader, untracked);

        Assert.NotSame(first, second);
        Assert.Equal((1, "Ada"), (second.Id, second.Name));
        Assert.Equal(EntityState.Detached, shop.Entry(first).State);
        Assert.Equal(EntityState.Detached, shop.Entry(second).State);
        // Neither untracked instance entered the identity map: a tracking shape of the same row tracks a third one.
        Patron third = shaper.Shape(reader, untracked with { Tracking = true });
        Assert.NotSame(first, third);
        Assert.NotSame(second, third);
        Assert.Equal(EntityState.Unchanged, shop.Entry(third).State);
    }

    [Fact]
    public async Task Built_through_the_visitor()
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType<Patron> type = PatronType(shop);
        EntityProjection projection = Projection(type, leading: 1);
        TestRowReader reader = Reader(type, leading: 1, [Row(type, 7, "Ada")]);
        ShapingContext context = new(shop.StateManager, Tracking: false, Sensitive: false);

        QueryShaper<object> untyped = ShaperFactory.Create<object>(projection);
        QueryShaper<Patron> typed = ShaperFactory.Create<Patron>(projection);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));

        Patron fromUntyped = Assert.IsType<Patron>(untyped.Shape(reader, context));
        Patron fromTyped = typed.Shape(reader, context);
        Assert.Equal(
            (7, "Ada", Status.Gold, (Mood?)Mood.Busy),
            (fromUntyped.Id, fromUntyped.Name, fromUntyped.Tier, fromUntyped.Mood)
        );
        Assert.Equal((7, "Ada", Status.Gold, (Mood?)Mood.Busy), (fromTyped.Id, fromTyped.Name, fromTyped.Tier, fromTyped.Mood));
        Assert.Equal(0, reader.OrdinalLookups);
    }

    [Fact]
    public void Allocations()
    {
        using QueryShop shop = QueryShop.Offline();
        RuntimeEntityType<Patron> type = PatronType(shop);
        TestRowReader reader = Reader(type, leading: 0, [.. Enumerable.Range(1, Rows).Select(id => Row(type, id, "Ada"))]);
        QueryShaper<Patron> shaper = ShaperFactory.Create<Patron>(Projection(type, leading: 0));
        ShapingContext context = new(shop.StateManager, Tracking: false, Sensitive: false);
        List<Patron> list = new(Rows);
        string[] declared =
        [
            nameof(Patron.Id),
            nameof(Patron.Name),
            nameof(Patron.Nickname),
            nameof(Patron.Alias),
            nameof(Patron.Age),
            nameof(Patron.Qty),
            nameof(Patron.Points),
            nameof(Patron.Balance),
            nameof(Patron.Discount),
            nameof(Patron.Score),
            nameof(Patron.Ratio),
            nameof(Patron.IsActive),
            nameof(Patron.Level),
            nameof(Patron.Tier),
            nameof(Patron.Rank),
            nameof(Patron.Mood),
            nameof(Patron.Created),
            nameof(Patron.Stamp),
            nameof(Patron.Day),
            nameof(Patron.Units),
            nameof(Patron.Doc),
            nameof(Patron.Email),
            nameof(Patron.ExternalId),
            nameof(Patron.Photo),
        ];
        Assert.Equal(type.Properties.Count, declared.Length);
        int[] ordinals = [.. declared.Select(name => type.Properties.Single(property => property.Name == name).Index)];

        Shaped(reader, shaper, context, list);
        ByHand(reader, ordinals, list);
        long measured = 0;
        long budget = 0;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            measured = Shaped(reader, shaper, context, list);
            budget = ByHand(reader, ordinals, list);
            if (measured - budget < Margin)
                break;
        }

        Assert.Equal(Rows, list.Count);
        Assert.True(measured - budget < Margin, $"Shaping allocated {measured} bytes, the hand-written loop {budget}.");
    }

    private static long Shaped(TestRowReader reader, QueryShaper<Patron> shaper, ShapingContext context, List<Patron> list)
    {
        list.Clear();
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
            list.Add(shaper.Shape(reader, context));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        sink = list[^1];
        return allocated;
    }

    // The same columns read by hand; o holds each property's ordinal in declaration order.
    private static long ByHand(TestRowReader reader, int[] o, List<Patron> list)
    {
        list.Clear();
        reader.Rewind();
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (Next(reader))
        {
            list.Add(
                new Patron
                {
                    Id = reader.GetInt32(o[0]),
                    Name = reader.GetString(o[1]),
                    Nickname = reader.IsNull(o[2]) ? null : reader.GetString(o[2]),
                    Alias = reader.IsNull(o[3]) ? null : reader.GetString(o[3]),
                    Age = reader.GetInt32(o[4]),
                    Qty = reader.GetInt16(o[5]),
                    Points = reader.GetInt64(o[6]),
                    Balance = reader.GetDecimal(o[7]),
                    Discount = reader.IsNull(o[8]) ? null : reader.GetDecimal(o[8]),
                    Score = reader.GetDouble(o[9]),
                    Ratio = reader.GetSingle(o[10]),
                    IsActive = reader.GetBoolean(o[11]),
                    Level = (Status)reader.GetInt32(o[12]),
                    Tier = Enum.Parse<Status>(reader.GetString(o[13])),
                    Rank = reader.IsNull(o[14]) ? null : (Status)reader.GetInt32(o[14]),
                    Mood = reader.IsNull(o[15]) ? null : Enum.Parse<Mood>(reader.GetString(o[15])),
                    Created = reader.GetDateTime(o[16]),
                    Stamp = reader.GetDateTime(o[17]),
                    Day = reader.GetDateTime(o[18]),
                    Units = reader.GetInt32(o[19]),
                    Doc = reader.GetString(o[20]),
                    Email = reader.GetString(o[21]),
                    ExternalId = reader.GetGuid(o[22]),
                    Photo = reader.IsNull(o[23]) ? null : reader.GetBytes(o[23]),
                }
            );
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        sink = list[^1];
        return allocated;
    }

    // TestRowReader completes every read synchronously, so the passes need no await.
    private static bool Next(TestRowReader reader)
    {
        ValueTask<bool> read = reader.ReadAsync();
        return read.IsCompleted ? read.Result : throw new InvalidOperationException("A test reader read did not complete.");
    }

    private static RuntimeEntityType<Patron> PatronType(QueryShop shop) =>
        Assert.IsType<RuntimeEntityType<Patron>>(shop.GetModel().FindEntityType(typeof(Patron)));

    private static EntityProjection Projection(RuntimeEntityType<Patron> type, int leading) =>
        new(type, [.. Enumerable.Range(leading, type.Properties.Count)], nameof(Patron));

    // Columns are aliased c0… as a derived table's are, after `leading` columns the shaper must skip.
    private static TestRowReader Reader(RuntimeEntityType<Patron> type, int leading, object?[][] rows) =>
        new(
            [
                .. Enumerable.Range(0, leading).Select(i => $"x{i}"),
                .. Enumerable.Range(0, type.Properties.Count).Select(i => $"c{i}"),
            ],
            [.. rows.Select(row => (object?[])[.. Enumerable.Repeat<object?>(0, leading), .. row])]
        );

    // Odd keys hold NULL in every nullable column.
    private static object?[] Row(RuntimeEntityType<Patron> type, int id, string name) =>
        [
            .. type.Properties.Select(property =>
                property.Name == nameof(Patron.Id) ? id
                : property.Name == nameof(Patron.Name) ? name
                : property.IsNullable && id % 2 == 1 && property.Name != nameof(Patron.Mood) ? null
                : property.EnumAsString ? (property.Name == nameof(Patron.Mood) ? nameof(Mood.Busy) : nameof(Status.Gold))
                : Value(property.Kind)
            ),
        ];

    private static object Value(ScalarKind kind) =>
        kind switch
        {
            ScalarKind.Boolean => true,
            ScalarKind.Int16 => (short)1,
            ScalarKind.Int32 => 3,
            ScalarKind.Int64 => 1L,
            ScalarKind.Single => 1.5f,
            ScalarKind.Double => 1.5,
            ScalarKind.Decimal => 1.5m,
            ScalarKind.String => "text",
            ScalarKind.Bytes => new byte[] { 1, 2 },
            ScalarKind.Guid => new Guid([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]),
            ScalarKind.DateTime => At,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
}
