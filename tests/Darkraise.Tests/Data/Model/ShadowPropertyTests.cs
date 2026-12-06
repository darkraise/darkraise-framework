using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Model;

public sealed class ShadowPropertyTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Ctx;

    public sealed class Coded
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    [Fact]
    public void Shadow_binder_reads_and_writes_the_array()
    {
        RuntimeEntityType<Rel.Note> note = Note();
        RuntimeProperty customerId = note.Properties[1];
        Assert.Equal(["Id", "CustomerId"], note.Properties.Select(property => property.Name));
        Assert.True(customerId.IsShadow);
        Assert.Equal(1, customerId.Index);
        Assert.Equal(0, customerId.ShadowIndex);
        Assert.Equal(-1, note.Properties[0].ShadowIndex);
        Assert.Equal(1, note.ShadowCount);
        ShadowBinder<Rel.Note> binder = Assert.IsType<ShadowBinder<Rel.Note>>(note.Binders[customerId.Index]);

        ScalarValue[] shadow = note.CreateShadow();
        Assert.Equal([ScalarValue.Null(ScalarKind.Int32)], shadow);
        binder.Set(shadow, ScalarValue.From(5));
        Assert.Equal(ScalarValue.From(5), shadow[customerId.ShadowIndex]);
        Assert.Equal(ScalarValue.From(5), binder.Get(shadow));

        Rel.Note entity = new() { Id = 1 };
        ScalarValue[] snapshot = note.Snapshot(entity, shadow);
        Assert.Equal([ScalarValue.From(1), ScalarValue.From(5)], snapshot);
        Assert.Equal([ScalarValue.From(1), ScalarValue.Null(ScalarKind.Int32)], note.Snapshot(entity));

        Span<ulong> changed = stackalloc ulong[note.ChangeWords];
        note.Compare(entity, shadow, snapshot, changed);
        Assert.Equal(0UL, changed[0]);
        binder.Set(shadow, ScalarValue.From(6));
        note.Compare(entity, shadow, snapshot, changed);
        Assert.Equal(1UL << customerId.Index, changed[0]);
        note.Compare(entity, snapshot, changed);
        Assert.Equal(1UL << customerId.Index, changed[0]);
        Assert.Throws<ArgumentException>(() => note.Snapshot(entity, []));
    }

    [Fact]
    public async Task Materializer_returns_shadow_values()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        RuntimeEntityType<Rel.Note> note = Note();
        TestRowReader reader = new(
            ["CustomerId", "Id"],
            [
                [7, 3],
                [null, 4],
            ]
        );
        EntityMaterializer<Rel.Note> rows = EntityMaterializer<Rel.Note>.For(note, reader);

        Assert.True(await reader.ReadAsync(cancellation));
        MaterializedRow<Rel.Note> first = rows.MaterializeRow(reader);
        Assert.Equal(3, first.Entity.Id);
        Assert.Equal([ScalarValue.From(7)], first.Shadow);
        Assert.Equal(3, rows.Materialize(reader).Id);

        Assert.True(await reader.ReadAsync(cancellation));
        Assert.Equal([ScalarValue.Null(ScalarKind.Int32)], rows.MaterializeRow(reader).Shadow);
    }

    [Fact]
    public void Shadow_key_property_fails_the_build()
    {
        ModelBuilder model = new();
        model.Entity<Coded>().Property<int>("Code");
        model.Entity<Coded>().HasKey("Code");

        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');

        Assert.Equal(2, lines.Length);
        Assert.Equal(
            "- Ctx: Coded.Code: the key names a shadow property, and a key property must be a property of the class. Fix: add the property to the class, or key the entity type by properties of the class.",
            lines[1]
        );
    }

    [Fact]
    public void Declared_shadows_and_shadow_foreign_keys_share_the_property_order()
    {
        ModelBuilder model = new();
        model.Entity<Coded>().Property<string>("Code").HasMaxLength(10);
        model.Entity<Coded>().Property<long?>("Archived");

        RuntimeEntityType<Coded> coded = Assert.IsType<RuntimeEntityType<Coded>>(Build(model).FindEntityType(typeof(Coded)));

        Assert.Equal(["Id", "Archived", "Code", "Name"], coded.Properties.Select(property => property.Name));
        Assert.Equal([-1, 0, 1, -1], coded.Properties.Select(property => property.ShadowIndex));
        RuntimeProperty code = coded.Properties[2];
        Assert.Equal(("character varying(10)", true, 10), (code.StoreType, code.IsNullable, code.MaxLength));
        Assert.IsType<ShadowBinder<Coded>>(coded.Binders[1]);
        Assert.IsNotType<ShadowBinder<Coded>>(coded.Binders[3]);
        Assert.Equal([ScalarValue.Null(ScalarKind.Int64), ScalarValue.Null(ScalarKind.String)], coded.CreateShadow());

        RuntimeModel shop = new Rel.ShopContext(Options()).GetModel();
        RuntimeEntityType customer = shop.FindEntityType(typeof(Rel.Customer))!;
        Assert.Equal(0, customer.ShadowCount);
        RuntimeEntityType note = shop.FindEntityType(typeof(Rel.Note))!;
        Assert.Same(note.Properties[1], Assert.Single(Assert.Single(note.ForeignKeys).Properties));
    }

    private static RuntimeEntityType<Rel.Note> Note() =>
        Assert.IsType<RuntimeEntityType<Rel.Note>>(new Rel.ShopContext(Options()).GetModel().FindEntityType(typeof(Rel.Note)));

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(Ctx), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static DbContextOptions<Rel.ShopContext> Options() =>
        new DbContextOptionsBuilder<Rel.ShopContext>().UsePostgres(ConnectionString).Options;
}
