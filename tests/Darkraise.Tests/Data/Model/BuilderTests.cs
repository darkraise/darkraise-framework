using System.Linq.Expressions;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class BuilderTests
{
    public enum OrderStatus
    {
        Open,
        Closed,
    }

    public enum Rating
    {
        Bad,
        Good,
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public int Number { get; set; }

        public string Note { get; set; } = "";

        public OrderStatus Status { get; set; }

        public DateTime Placed { get; set; }

        public Rating? Review { get; set; }
    }

    [Fact]
    public void Each_fluent_call_is_recorded()
    {
        EntityConfiguration<Order> configuration = new();
        EntityTypeBuilder<Order> order = new(configuration);

        Assert.Same(order, order.ToTable("orders", "sales"));
        KeyBuilder key = order.HasKey(nameof(Order.CustomerId), nameof(Order.Number));
        Assert.Same(key, key.HasName("pk_orders"));
        PropertyBuilder<string> note = order.Property(o => o.Note);
        Assert.Same(note, note.HasColumnName("note"));
        Assert.Same(note, note.HasColumnType("varchar(200)"));
        Assert.Same(note, note.IsRequired(false));
        Assert.Same(note, note.HasMaxLength(200));
        Assert.Same(note, note.HasDefaultValueSql("''"));
        PropertyBuilder<OrderStatus> status = order.Property(o => o.Status);
        Assert.Same(status, status.HasConversion<string>());
        PropertyBuilder<int> id = order.Property(o => o.Id);
        Assert.Same(id, id.ValueGeneratedNever());
        IndexBuilder placed = order.HasIndex(o => o.Placed);
        Assert.Same(placed, placed.IsUnique());
        Assert.Same(placed, placed.HasDatabaseName("ix_placed"));
        order.HasIndex("Note");

        Assert.Equal((typeof(Order), "orders", "sales"), (configuration.ClrType, configuration.Table, configuration.Schema));
        Assert.NotNull(configuration.Key);
        Assert.Equal(["CustomerId", "Number"], configuration.Key.PropertyNames);
        Assert.Equal("pk_orders", configuration.Key.Name);
        Assert.Equal(["Note", "Status", "Id"], configuration.Properties.Select(property => property.Name));
        PropertyConfiguration noted = configuration.Properties[0];
        Assert.Equal(
            ("note", "varchar(200)", (bool?)false, (int?)200, "''"),
            (noted.Column, noted.StoreType, noted.Required, noted.MaxLength, noted.DefaultValueSql)
        );
        Assert.Equal((null, null), (noted.Conversion, noted.Generated));
        Assert.Equal(typeof(string), configuration.Properties[1].Conversion);
        Assert.Null(configuration.Properties[1].Generated);
        Assert.Equal(ValueGeneration.Never, configuration.Properties[2].Generated);
        Assert.Null(configuration.Properties[2].Conversion);
        Assert.Equal(2, configuration.Indexes.Count);
        Assert.Equal(["Placed"], configuration.Indexes[0].PropertyNames);
        Assert.Equal(((bool?)true, "ix_placed"), (configuration.Indexes[0].Unique, configuration.Indexes[0].Name));
        Assert.Equal(["Note"], configuration.Indexes[1].PropertyNames);
        Assert.Equal(((bool?)null, (string?)null), (configuration.Indexes[1].Unique, configuration.Indexes[1].Name));
    }

    [Fact]
    public void Repeated_calls_change_one_facet()
    {
        EntityConfiguration<Order> configuration = new();
        EntityTypeBuilder<Order> order = new(configuration);

        order.Property(o => o.Note).HasMaxLength(10);
        order.Property(o => o.Note).HasColumnName("n");
        PropertyConfiguration note = Assert.Single(configuration.Properties);
        Assert.Equal(("Note", "n", (int?)10), (note.Name, note.Column, note.MaxLength));

        order.Property(o => o.Id).ValueGeneratedOnAdd();
        Assert.Equal(ValueGeneration.OnAdd, configuration.Properties[1].Generated);
        order.Property(o => o.Id).ValueGeneratedOnAddOrUpdate();
        Assert.Equal(ValueGeneration.OnAddOrUpdate, configuration.Properties[1].Generated);
        Assert.Equal(2, configuration.Properties.Count);

        order.HasKey("A").HasName("pk_a");
        order.HasKey("B");
        Assert.NotNull(configuration.Key);
        Assert.Equal(["B"], configuration.Key.PropertyNames);
        Assert.Null(configuration.Key.Name);

        order.HasIndex("A").IsUnique();
        order.HasIndex("A").HasDatabaseName("x");
        IndexConfiguration index = Assert.Single(configuration.Indexes);
        Assert.Equal(["A"], index.PropertyNames);
        Assert.Equal(((bool?)true, "x"), (index.Unique, index.Name));
    }

    [Fact]
    public void Lambdas_must_be_member_accesses()
    {
        EntityConfiguration<Order> configuration = new();
        EntityTypeBuilder<Order> order = new(configuration);

        order.HasKey(o => o.Id);
        Assert.Equal(["Id"], configuration.Key!.PropertyNames);
        order.HasKey("Id");
        Assert.Equal(["Id"], configuration.Key!.PropertyNames);
        order.HasKey(o => new { o.CustomerId, o.Number });
        Assert.Equal(["CustomerId", "Number"], configuration.Key!.PropertyNames);
        order.HasIndex(o => new { o.Placed, o.Note });
        Assert.Equal(["Placed", "Note"], Assert.Single(configuration.Indexes).PropertyNames);

        Expression<Func<Order, int>> nested = o => o.Note.Length;
        Expression<Func<Order, string>> constant = o => "x";
        Expression<Func<Order, object?>> sum = o => o.Id + 1;
        Expression<Func<Order, object?>> computed = o => new { Twice = o.Id * 2 };
        Assert.Contains(nested.ToString(), Assert.Throws<ArgumentException>(() => order.Property(nested)).Message);
        Assert.Contains(constant.ToString(), Assert.Throws<ArgumentException>(() => order.Property(constant)).Message);
        Assert.Contains(sum.ToString(), Assert.Throws<ArgumentException>(() => order.HasKey(sum)).Message);
        Assert.Contains(computed.ToString(), Assert.Throws<ArgumentException>(() => order.HasIndex(computed)).Message);
        Expression<Func<Order, object>> boxed = o => o.Id;
        Expression<Func<Order, object>> widened = o => o.Note;
        Assert.Contains(boxed.ToString(), Assert.Throws<ArgumentException>(() => order.Property(boxed)).Message);
        Assert.Contains(widened.ToString(), Assert.Throws<ArgumentException>(() => order.Property(widened)).Message);
        Assert.Equal(["CustomerId", "Number"], configuration.Key!.PropertyNames);
        Assert.Single(configuration.Indexes);
        Assert.Empty(configuration.Properties);
    }

    public static TheoryData<string> Guards =>
        [
            "HasMaxLength(0)",
            "HasMaxLength(-1)",
            "HasKey()",
            "HasKey(\"\")",
            "HasIndex()",
            "HasIndex(\"\")",
            "ToTable(\"\")",
            "ToTable(\"\", schema)",
            "HasColumnName(\"\")",
            "HasColumnType(\"\")",
            "HasDefaultValueSql(null)",
            "HasDatabaseName(\"\")",
            "HasName(\"\")",
        ];

    [Theory]
    [MemberData(nameof(Guards))]
    public void Builder_arguments_are_checked(string call)
    {
        EntityConfiguration<Order> configuration = new();
        EntityTypeBuilder<Order> order = new(configuration);
        Action action = call switch
        {
            "HasMaxLength(0)" => () => order.Property(o => o.Note).HasMaxLength(0),
            "HasMaxLength(-1)" => () => order.Property(o => o.Note).HasMaxLength(-1),
            "HasKey()" => () => order.HasKey(),
            "HasKey(\"\")" => () => order.HasKey(""),
            "HasIndex()" => () => order.HasIndex(),
            "HasIndex(\"\")" => () => order.HasIndex(""),
            "ToTable(\"\")" => () => order.ToTable(""),
            "ToTable(\"\", schema)" => () => order.ToTable("", "sales"),
            "HasColumnName(\"\")" => () => order.Property(o => o.Note).HasColumnName(""),
            "HasColumnType(\"\")" => () => order.Property(o => o.Note).HasColumnType(""),
            "HasDefaultValueSql(null)" => () => order.Property(o => o.Note).HasDefaultValueSql(null!),
            "HasDatabaseName(\"\")" => () => order.HasIndex(nameof(Order.Placed)).HasDatabaseName(""),
            "HasName(\"\")" => () => order.HasKey(nameof(Order.Id)).HasName(""),
            _ => throw new ArgumentOutOfRangeException(nameof(call)),
        };
        Assert.ThrowsAny<ArgumentException>(action);
    }

    [Fact]
    public async Task Property_records_a_named_binder()
    {
        EntityConfiguration<Order> configuration = new();
        new EntityTypeBuilder<Order>(configuration).Property(o => o.Review);

        PropertyConfiguration review = Assert.Single(configuration.Properties);
        Func<BinderSource, ColumnBinder<Order>> named = Assert.IsType<Func<BinderSource, ColumnBinder<Order>>>(
            review.NamedBinder
        );
        PropertyInfo property = typeof(Order).GetProperty(nameof(Order.Review))!;
        ColumnBinder<Order> binder = named(
            new BinderSource(nameof(Order), property.Name, property.GetMethod!, property.SetMethod!, property.PropertyType, false)
        );

        TestRowReader reader = new(
            ["Review"],
            [
                [(int)Rating.Good],
                [null],
            ]
        );
        Order good = new();
        Order none = new() { Review = Rating.Bad };
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        binder.Read(reader, 0, good);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        binder.Read(reader, 0, none);
        Assert.Equal(((Rating?)Rating.Good, (Rating?)null), (good.Review, none.Review));

        RecordingParameterWriter writer = new();
        binder.Write(good, writer);
        binder.Write(none, writer);
        Assert.Equal([(ScalarKind.Int32, (object?)(int)Rating.Good), (ScalarKind.Int32, null)], writer.Written);
    }
}
