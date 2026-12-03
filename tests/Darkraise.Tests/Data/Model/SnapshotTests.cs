using System.Reflection;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class SnapshotTests
{
    public sealed class ShopContext;

    public enum Colour
    {
        Red,
        Green,
    }

    public sealed class Forms
    {
        public int Id { get; set; }

        public bool Flag { get; set; }

        public short Small { get; set; }

        public long Large { get; set; }

        public float Real { get; set; }

        public double Wide { get; set; }

        public decimal Money { get; set; }

        public Guid Token { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly Clock { get; set; }

        public DateTime Stamp { get; set; }

        public DateTimeOffset Offset { get; set; }

        public TimeSpan Span { get; set; }

        public bool? NFlag { get; set; }

        public short? NSmall { get; set; }

        public int? NNumber { get; set; }

        public long? NLarge { get; set; }

        public float? NReal { get; set; }

        public double? NWide { get; set; }

        public decimal? NMoney { get; set; }

        public Guid? NToken { get; set; }

        public DateOnly? NDay { get; set; }

        public TimeOnly? NClock { get; set; }

        public DateTime? NStamp { get; set; }

        public DateTimeOffset? NOffset { get; set; }

        public TimeSpan? NSpan { get; set; }

        public string Name { get; set; } = "";

        public string? Note { get; set; }

        public byte[] Data { get; set; } = [];

        public byte[]? NData { get; set; }

        public Colour Shade { get; set; }

        public Colour ShadeText { get; set; }

        public Colour? NShade { get; set; }

        public Colour? NShadeText { get; set; }
    }

    // Alias shares A's value; the ordinally smallest name, A, is the one written.
    public enum Tone
    {
        A = 1,
        Alias = A,
        B = 2,
    }

    public sealed class Toned
    {
        public Tone Code { get; set; }

        public Tone? NCode { get; set; }
    }

    public sealed class Seventy
    {
        public int Id { get; set; }

        public int P01 { get; set; }

        public int P02 { get; set; }

        public int P03 { get; set; }

        public int P04 { get; set; }

        public int P05 { get; set; }

        public int P06 { get; set; }

        public int P07 { get; set; }

        public int P08 { get; set; }

        public int P09 { get; set; }

        public int P10 { get; set; }

        public int P11 { get; set; }

        public int P12 { get; set; }

        public int P13 { get; set; }

        public int P14 { get; set; }

        public int P15 { get; set; }

        public int P16 { get; set; }

        public int P17 { get; set; }

        public int P18 { get; set; }

        public int P19 { get; set; }

        public int P20 { get; set; }

        public int P21 { get; set; }

        public int P22 { get; set; }

        public int P23 { get; set; }

        public int P24 { get; set; }

        public int P25 { get; set; }

        public int P26 { get; set; }

        public int P27 { get; set; }

        public int P28 { get; set; }

        public int P29 { get; set; }

        public int P30 { get; set; }

        public int P31 { get; set; }

        public int P32 { get; set; }

        public int P33 { get; set; }

        public int P34 { get; set; }

        public int P35 { get; set; }

        public int P36 { get; set; }

        public int P37 { get; set; }

        public int P38 { get; set; }

        public int P39 { get; set; }

        public int P40 { get; set; }

        public int P41 { get; set; }

        public int P42 { get; set; }

        public int P43 { get; set; }

        public int P44 { get; set; }

        public int P45 { get; set; }

        public int P46 { get; set; }

        public int P47 { get; set; }

        public int P48 { get; set; }

        public int P49 { get; set; }

        public int P50 { get; set; }

        public int P51 { get; set; }

        public int P52 { get; set; }

        public int P53 { get; set; }

        public int P54 { get; set; }

        public int P55 { get; set; }

        public int P56 { get; set; }

        public int P57 { get; set; }

        public int P58 { get; set; }

        public int P59 { get; set; }

        public int P60 { get; set; }

        public int P61 { get; set; }

        public int P62 { get; set; }

        public int P63 { get; set; }

        public int P64 { get; set; }

        public int P65 { get; set; }

        public int P66 { get; set; }

        public int P67 { get; set; }

        public int P68 { get; set; }

        public int P69 { get; set; }
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Line
    {
        public int CustomerId { get; set; }

        public int Number { get; set; }

        public string Text { get; set; } = "";
    }

    private static readonly RuntimeModel Model = BuildModel();

    public static TheoryData<string, string> Properties =>
        new([
            .. typeof(Forms).GetProperties().Select(property => (nameof(Forms), property.Name)),
            .. typeof(Seventy).GetProperties().Select(property => (nameof(Seventy), property.Name)),
        ]);

    [Theory]
    [MemberData(nameof(Properties))]
    public void One_change_one_bit(string entity, string property)
    {
        if (entity == nameof(Forms))
            ChangeOne(Type<Forms>(Model), new Forms(), property);
        else
            ChangeOne(Type<Seventy>(Model), new Seventy(), property);
    }

    [Fact]
    public void Unnamed_enum_text_cannot_be_snapshotted()
    {
        Forms forms = Filled(new Forms());
        forms.ShadeText = (Colour)42;
        string message = Assert.Throws<InvalidOperationException>(() => Type<Forms>(Model).Snapshot(forms)).Message;
        Assert.Contains("Forms.ShadeText", message);
        Assert.DoesNotContain("42", message);
    }

    [Fact]
    public async Task Keys_from_entities_and_rows()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        RuntimeEntityType<Customer> customer = Type<Customer>(Model);
        Assert.False(customer.HasCompositeKey);
        TestRowReader customers = new(
            ["name", "id"],
            [
                ["Ada", 7],
            ]
        );
        EntityMaterializer<Customer> customerRows = EntityMaterializer<Customer>.For(customer, customers);
        Assert.True(await customers.ReadAsync(cancellation));
        Customer ada = new() { Id = 7, Name = "Ada" };
        Assert.Equal(customer.GetKey(ada), customerRows.ReadKey(customers));
        Dictionary<ScalarValue, Customer> byKey = new() { [customer.GetKey(ada)] = ada };
        Assert.Same(ada, byKey[customerRows.ReadKey(customers)]);

        RuntimeEntityType<Line> byNames = LineType(line => line.HasKey(nameof(Line.CustomerId), nameof(Line.Number)));
        RuntimeEntityType<Line> byLambda = LineType(line => line.HasKey(l => new { l.CustomerId, l.Number }));
        RuntimeEntityType<Line> swapped = LineType(line => line.HasKey(nameof(Line.Number), nameof(Line.CustomerId)));
        Line first = new()
        {
            CustomerId = 1,
            Number = 2,
            Text = "a",
        };
        foreach (RuntimeEntityType<Line> line in new[] { byNames, byLambda, swapped })
        {
            Assert.True(line.HasCompositeKey);
            TestRowReader lines = new(
                ["Text", "Number", "CustomerId"],
                [
                    ["a", 2, 1],
                ]
            );
            EntityMaterializer<Line> lineRows = EntityMaterializer<Line>.For(line, lines);
            Assert.True(await lines.ReadAsync(cancellation));
            CompositeKey key = line.GetCompositeKey(first);
            Assert.Equal(key, lineRows.ReadCompositeKey(lines));
            Dictionary<CompositeKey, Line> byComposite = new() { [key] = first };
            Assert.Same(first, byComposite[lineRows.ReadCompositeKey(lines)]);
        }

        Assert.Equal(byNames.GetCompositeKey(first), byLambda.GetCompositeKey(first));
        Assert.Equal((ScalarValue.From(1), ScalarValue.From(2)), Pair(byNames.GetCompositeKey(first)));
        Assert.Equal((ScalarValue.From(2), ScalarValue.From(1)), Pair(swapped.GetCompositeKey(first)));
        Assert.NotEqual(byNames.GetCompositeKey(first), swapped.GetCompositeKey(first));
    }

    [Fact]
    public async Task Values_read_from_rows_equal_snapshots()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        RuntimeEntityType<Forms> forms = Type<Forms>(Model);
        Forms filled = Filled(new Forms());
        Forms empty = Filled(new Forms());
        foreach (PropertyInfo info in typeof(Forms).GetProperties())
            if (
                Nullable.GetUnderlyingType(info.PropertyType) is not null
                || info.Name is nameof(Forms.Note) or nameof(Forms.NData)
            )
                info.SetValue(empty, null);

        foreach (Forms entity in new[] { filled, empty })
        {
            TestRowReader reader = new(
                [.. forms.Properties.Select(property => property.Column)],
                [
                    [
                        .. forms.Properties.Select(property =>
                            RowValue(property, typeof(Forms).GetProperty(property.Name)!.GetValue(entity))
                        ),
                    ],
                ]
            );
            Assert.True(await reader.ReadAsync(cancellation));
            ScalarValue[] snapshot = forms.Snapshot(entity);
            for (int i = 0; i < forms.Binders.Count; i++)
                Assert.True(snapshot[i].Equals(forms.Binders[i].ReadValue(reader, i)), forms.Properties[i].Name);
        }
    }

    [Fact]
    public async Task Key_and_compare_guards()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        RuntimeEntityType<Customer> customer = Type<Customer>(Model);
        TestRowReader customers = new(
            ["Id", "Name"],
            [
                [null, "Ada"],
            ]
        );
        EntityMaterializer<Customer> customerRows = EntityMaterializer<Customer>.For(customer, customers);
        Assert.True(await customers.ReadAsync(cancellation));
        Customer ada = new() { Id = 7, Name = "Ada" };
        Assert.Contains("one property", Assert.Throws<InvalidOperationException>(() => customer.GetCompositeKey(ada)).Message);
        Assert.Contains(
            "one property",
            Assert.Throws<InvalidOperationException>(() => customerRows.ReadCompositeKey(customers)).Message
        );
        Assert.Contains("Customer.Id", Assert.Throws<InvalidOperationException>(() => customerRows.ReadKey(customers)).Message);

        RuntimeEntityType<Line> line = LineType(l => l.HasKey(nameof(Line.CustomerId), nameof(Line.Number)));
        TestRowReader lines = new(
            ["CustomerId", "Number", "Text"],
            [
                [1, 2, "a"],
            ]
        );
        EntityMaterializer<Line> lineRows = EntityMaterializer<Line>.For(line, lines);
        Assert.True(await lines.ReadAsync(cancellation));
        Assert.Contains("composite", Assert.Throws<InvalidOperationException>(() => line.GetKey(new Line())).Message);
        Assert.Contains("composite", Assert.Throws<InvalidOperationException>(() => lineRows.ReadKey(lines)).Message);

        RuntimeEntityType<Forms> forms = Type<Forms>(Model);
        Forms entity = Filled(new Forms());
        ScalarValue[] snapshot = forms.Snapshot(entity);
        ulong[] words = new ulong[forms.ChangeWords];
        Assert.Throws<ArgumentException>(() => forms.Compare(entity, snapshot[1..], words));
        Assert.Throws<ArgumentException>(() => forms.Compare(entity, snapshot, words.AsSpan(0, forms.ChangeWords - 1)));
    }

    [Fact]
    public async Task An_aliased_enum_name_reads_as_its_written_name()
    {
        ModelBuilder model = new();
        model.Entity<Toned>(toned =>
        {
            toned.HasKey(nameof(Toned.Code));
            toned.Property(t => t.Code).HasConversion<string>();
            toned.Property(t => t.NCode).HasConversion<string>();
        });
        RuntimeEntityType<Toned> toned = Type<Toned>(Build(model));
        TestRowReader reader = new(
            [.. toned.Properties.Select(property => property.Column)],
            [
                [nameof(Tone.Alias), nameof(Tone.Alias)],
            ]
        );
        EntityMaterializer<Toned> rows = EntityMaterializer<Toned>.For(toned, reader);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Toned entity = new() { Code = Tone.A, NCode = Tone.A };

        Assert.Equal(toned.GetKey(entity), rows.ReadKey(reader));
        Assert.Equal(ScalarValue.From(nameof(Tone.A)), rows.ReadKey(reader));
        int nullable = toned.Properties.Single(property => property.Name == nameof(Toned.NCode)).Index;
        Assert.True(toned.Snapshot(entity)[nullable].Equals(toned.Binders[nullable].ReadValue(reader, nullable)));
    }

    // The value a row of the column holds for a property value: an enum stored as text is its name, one stored as a
    // number its underlying value.
    private static object? RowValue(RuntimeProperty property, object? value) =>
        value switch
        {
            null => null,
            Colour colour when property.EnumAsString => colour.ToString(),
            Colour colour => (int)colour,
            _ => value,
        };

    private static void ChangeOne<TEntity>(RuntimeEntityType<TEntity> entityType, TEntity entity, string property)
        where TEntity : class
    {
        Filled(entity);
        ScalarValue[] snapshot = entityType.Snapshot(entity);
        Span<ulong> changed = stackalloc ulong[entityType.ChangeWords];
        changed.Fill(ulong.MaxValue);
        entityType.Compare(entity, snapshot, changed);
        Assert.Equal(new ulong[entityType.ChangeWords], changed.ToArray());

        PropertyInfo info = typeof(TEntity).GetProperty(property)!;
        if (info.GetValue(entity) is byte[] bytes)
            bytes[0]++;
        else
            info.SetValue(entity, Changed(info.PropertyType));
        entityType.Compare(entity, snapshot, changed);

        int index = entityType.Properties.Single(mapped => mapped.Name == property).Index;
        ulong[] expected = new ulong[entityType.ChangeWords];
        expected[index / 64] = 1UL << (index % 64);
        Assert.Equal(expected, changed.ToArray());
    }

    // Sets every property to a value no other test value equals.
    private static TEntity Filled<TEntity>(TEntity entity)
    {
        foreach (PropertyInfo info in typeof(TEntity).GetProperties())
            info.SetValue(entity, Initial(info.PropertyType));
        return entity;
    }

    private static object Initial(Type type) =>
        (Nullable.GetUnderlyingType(type) ?? type) switch
        {
            Type t when t == typeof(bool) => true,
            Type t when t == typeof(short) => (short)1,
            Type t when t == typeof(int) => 1,
            Type t when t == typeof(long) => 1L,
            Type t when t == typeof(float) => 1.5f,
            Type t when t == typeof(double) => 1.5,
            Type t when t == typeof(decimal) => 1.5m,
            Type t when t == typeof(Guid) => new Guid([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16]),
            Type t when t == typeof(DateOnly) => new DateOnly(2026, 12, 2),
            Type t when t == typeof(TimeOnly) => new TimeOnly(10, 30),
            Type t when t == typeof(DateTime) => new DateTime(2026, 12, 2, 10, 30, 0, DateTimeKind.Utc),
            Type t when t == typeof(DateTimeOffset) => new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(1)),
            Type t when t == typeof(TimeSpan) => TimeSpan.FromMinutes(5),
            Type t when t == typeof(string) => "a",
            Type t when t == typeof(byte[]) => new byte[] { 1, 2 },
            Type t when t == typeof(Colour) => Colour.Red,
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

    // A nullable becomes null; anything else another value.
    private static object? Changed(Type type) =>
        Nullable.GetUnderlyingType(type) is not null ? null
        : type == typeof(bool) ? false
        : type == typeof(short) ? (short)2
        : type == typeof(int) ? 2
        : type == typeof(long) ? 2L
        : type == typeof(float) ? 2.5f
        : type == typeof(double) ? 2.5
        : type == typeof(decimal) ? 2.5m
        : type == typeof(Guid) ? Guid.Empty
        : type == typeof(DateOnly) ? new DateOnly(2026, 12, 3)
        : type == typeof(TimeOnly) ? new TimeOnly(11, 30)
        : type == typeof(DateTime) ? new DateTime(2026, 12, 3, 10, 30, 0, DateTimeKind.Utc)
        : type == typeof(DateTimeOffset) ? new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.FromHours(2))
        : type == typeof(TimeSpan) ? TimeSpan.FromMinutes(6)
        : type == typeof(string) ? "b"
        : type == typeof(Colour) ? Colour.Green
        : throw new ArgumentOutOfRangeException(nameof(type));

    private static (ScalarValue, ScalarValue) Pair(CompositeKey key)
    {
        Assert.Equal(2, key.Count);
        return (key[0], key[1]);
    }

    private static RuntimeEntityType<TEntity> Type<TEntity>(RuntimeModel model)
        where TEntity : class => Assert.IsType<RuntimeEntityType<TEntity>>(model.FindEntityType(typeof(TEntity)));

    private static RuntimeModel BuildModel()
    {
        ModelBuilder model = new();
        model.Entity<Forms>(forms =>
        {
            forms.Property(f => f.ShadeText).HasConversion<string>();
            forms.Property(f => f.NShade);
            forms.Property(f => f.NShadeText).HasConversion<string>();
        });
        model.Entity<Seventy>();
        model.Entity<Customer>();
        return Build(model);
    }

    private static RuntimeEntityType<Line> LineType(Action<EntityTypeBuilder<Line>> configure)
    {
        ModelBuilder model = new();
        model.Entity<Line>(line => configure(line));
        return Type<Line>(Build(model));
    }

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
}
