using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Model;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class ModelBuildTests
{
    private const string Prefix = "Darkraise.Tests.Data.Model.ModelBuildTests+";

    public sealed class ShopContext;

    public enum Colour
    {
        Red,
        Green,
    }

    public enum Tiny : byte
    {
        A,
    }

    public enum Small : ushort
    {
        A,
    }

    public enum Wide : uint
    {
        A,
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public string? Email { get; set; }

        public int? Age { get; set; }
    }

    public sealed class Invoice
    {
        public long InvoiceId { get; set; }

        public int Total { get; set; }
    }

    public sealed class Upper
    {
        public Guid ID { get; set; }
    }

    public sealed class Lower
    {
        public short lowerid { get; set; }
    }

    public sealed class Both
    {
        public int BothId { get; set; }

        public int Id { get; set; }
    }

    public sealed class Coded
    {
        public string? Id { get; set; }
    }

    public sealed class Line
    {
        public int OrderId { get; set; }

        public int Number { get; set; }
    }

#nullable disable
    public sealed class Oblivious
    {
        public int Id { get; set; }

        public string Text { get; set; }
    }

#nullable restore

    [Table("t", Schema = "s")]
    public sealed class Annotated
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int Code { get; set; }

        [Column("c", TypeName = "varchar(9)")]
        public string Named { get; set; } = "";

        [Required]
        public string? Must { get; set; }

        [MaxLength(5)]
        public string Brief { get; set; } = "";

        [MaxLength(5)]
        public byte[] Blob { get; set; } = [];

        [MaxLength(5)]
        public Colour Shade { get; set; }

        [NotMapped]
        public int Skipped { get; set; }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Serial { get; set; }

        [DatabaseGenerated(DatabaseGeneratedOption.Computed)]
        public int Total { get; set; }
    }

    [Table("annotated_table", Schema = "annotated")]
    public sealed class Layered
    {
        [Key]
        public int AnnotatedKey { get; set; }

        public int FluentKey { get; set; }

        public int Id { get; set; }

        [Column("annotated_col", TypeName = "varchar(9)")]
        [Required]
        [MaxLength(9)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public string? Both { get; set; }

        [Column("annotated_only", TypeName = "varchar(7)")]
        [Required]
        [MaxLength(7)]
        [DatabaseGenerated(DatabaseGeneratedOption.Computed)]
        public string? AnnotationOnly { get; set; }

        public string Plain { get; set; } = "";
    }

    [Table("ann", Schema = "kept")]
    public sealed class KeyedByAnnotation
    {
        [Key]
        public int Code { get; set; }

        public int Id { get; set; }
    }

    public sealed class Typed
    {
        public int Id { get; set; }

        public bool Flag { get; set; }

        public short S { get; set; }

        public long L { get; set; }

        public float F { get; set; }

        public double D { get; set; }

        public decimal M { get; set; }

        public string Text { get; set; } = "";

        public string Limited { get; set; } = "";

        public string Verbatim { get; set; } = "";

        public byte[] Data { get; set; } = [];

        public Guid G { get; set; }

        public DateOnly Day { get; set; }

        public TimeOnly Time { get; set; }

        public DateTime At { get; set; }

        public DateTimeOffset Offset { get; set; }

        public TimeSpan Span { get; set; }

        public Tiny T1 { get; set; }

        public Small T2 { get; set; }

        public Wide T3 { get; set; }

        public Colour AsText { get; set; }

        public Colour Sized { get; set; }
    }

    public abstract class KeyedBase
    {
        public int Id { get; private set; }

        [MaxLength(8)]
        public string Code { get; private set; } = "";
    }

    public sealed class Order : KeyedBase
    {
        public string Label { get; set; } = "";
    }

    public class NamedBase
    {
        public virtual string Name { get; set; } = "";
    }

    public sealed class Over : NamedBase
    {
        public int Id { get; set; }

        public override string Name => base.Name;
    }

    [Fact]
    public void Conventions()
    {
        ModelBuilder model = new();
        model.AddSet<Customer>("Customers");
        model.Entity<Invoice>();
        model.AddSet<Upper>("A");
        model.AddSet<Upper>("B");
        model.Entity<Lower>();
        model.Entity<Both>();
        model.Entity<Coded>();
        model.Entity<Line>().HasKey(nameof(Line.OrderId), nameof(Line.Number));
        model.Entity<Oblivious>();

        Assert.Equal(
            Lines(
                $"Entity {Prefix}Both table Both",
                "  Property Id column Id integer not null kind Int32 generated OnAdd",
                "  Property BothId column BothId integer not null kind Int32",
                "  Key PK_Both (Id)",
                $"Entity {Prefix}Coded table Coded",
                "  Property Id column Id text not null kind String",
                "  Key PK_Coded (Id)",
                $"Entity {Prefix}Customer table Customers",
                "  Property Id column Id integer not null kind Int32 generated OnAdd",
                "  Property Age column Age integer null kind Int32",
                "  Property Email column Email text null kind String",
                "  Property Name column Name text not null kind String",
                "  Key PK_Customers (Id)",
                $"Entity {Prefix}Invoice table Invoice",
                "  Property InvoiceId column InvoiceId bigint not null kind Int64 generated OnAdd",
                "  Property Total column Total integer not null kind Int32",
                "  Key PK_Invoice (InvoiceId)",
                $"Entity {Prefix}Line table Line",
                "  Property OrderId column OrderId integer not null kind Int32",
                "  Property Number column Number integer not null kind Int32",
                "  Key PK_Line (OrderId, Number)",
                $"Entity {Prefix}Lower table Lower",
                "  Property lowerid column lowerid smallint not null kind Int16 generated OnAdd",
                "  Key PK_Lower (lowerid)",
                $"Entity {Prefix}Oblivious table Oblivious",
                "  Property Id column Id integer not null kind Int32 generated OnAdd",
                "  Property Text column Text text null kind String",
                "  Key PK_Oblivious (Id)",
                $"Entity {Prefix}Upper table Upper",
                "  Property ID column ID uuid not null kind Guid generated OnAdd",
                "  Key PK_Upper (ID)"
            ),
            Build(model).ToDebugString()
        );
    }

    [Fact]
    public void Annotations()
    {
        ModelBuilder model = new();
        model.Entity<Annotated>().Property(a => a.Shade).HasConversion<string>();

        Assert.Equal(
            Lines(
                $"Entity {Prefix}Annotated table s.t",
                "  Property Code column Code integer not null kind Int32",
                "  Property Blob column Blob bytea not null kind Bytes maxlength 5",
                "  Property Brief column Brief character varying(5) not null kind String maxlength 5",
                "  Property Must column Must text not null kind String",
                "  Property Named column c varchar(9) not null kind String",
                "  Property Serial column Serial integer not null kind Int32 generated OnAdd",
                "  Property Shade column Shade character varying(5) not null kind String maxlength 5 enum-as-string",
                "  Property Total column Total integer not null kind Int32 generated OnAddOrUpdate",
                "  Key PK_t (Code)"
            ),
            Build(model).ToDebugString()
        );
    }

    [Fact]
    public void Fluent_beats_annotation_beats_convention()
    {
        ModelBuilder model = new();
        model.Entity<Layered>(layered =>
        {
            layered.ToTable("fluent_table", "fluent");
            layered.HasKey(nameof(Layered.FluentKey)).HasName("pk_x");
            layered
                .Property(l => l.Both)
                .HasColumnName("fluent_col")
                .HasColumnType("varchar(3)")
                .IsRequired(false)
                .HasMaxLength(3)
                .ValueGeneratedNever();
            layered.Property(l => l.Both).HasColumnName("fluent_col2");
            layered.Property(l => l.Plain).ValueGeneratedOnAddOrUpdate();
            layered.HasIndex(nameof(Layered.Plain), nameof(Layered.Both));
        });
        model.Entity<KeyedByAnnotation>().ToTable("renamed");

        Assert.Equal(
            Lines(
                $"Entity {Prefix}KeyedByAnnotation table kept.renamed",
                "  Property Code column Code integer not null kind Int32 generated OnAdd",
                "  Property Id column Id integer not null kind Int32",
                "  Key PK_renamed (Code)",
                $"Entity {Prefix}Layered table fluent.fluent_table",
                "  Property FluentKey column FluentKey integer not null kind Int32 generated OnAdd",
                "  Property AnnotatedKey column AnnotatedKey integer not null kind Int32",
                "  Property AnnotationOnly column annotated_only varchar(7) not null kind String maxlength 7 generated OnAddOrUpdate",
                "  Property Both column fluent_col2 varchar(3) null kind String maxlength 3",
                "  Property Id column Id integer not null kind Int32",
                "  Property Plain column Plain text not null kind String generated OnAddOrUpdate",
                "  Key pk_x (FluentKey)",
                "  Index IX_fluent_table_Plain_fluent_col2 (Plain, Both)"
            ),
            Build(model).ToDebugString()
        );

        ModelBuilder defaultSchema = new();
        defaultSchema.Entity<KeyedByAnnotation>().ToTable("plain", null);
        Assert.StartsWith(
            $"Entity {Prefix}KeyedByAnnotation table plain\n",
            Build(defaultSchema).ToDebugString().ReplaceLineEndings("\n")
        );
    }

    [Fact]
    public void Store_types()
    {
        ModelBuilder model = new();
        model.Entity<Typed>(typed =>
        {
            typed.Property(t => t.AsText).HasConversion<string>();
            typed.Property(t => t.Sized).HasConversion<string>().HasMaxLength(16);
            typed.Property(t => t.Limited).HasMaxLength(40);
            typed.Property(t => t.Verbatim).HasColumnType("varchar(200)");
        });

        RuntimeEntityType entity = Assert.Single(Build(model).EntityTypes);
        Assert.Equal(
            [
                ("Id", "integer", ScalarKind.Int32),
                ("AsText", "text", ScalarKind.String),
                ("At", "timestamp with time zone", ScalarKind.DateTime),
                ("D", "double precision", ScalarKind.Double),
                ("Data", "bytea", ScalarKind.Bytes),
                ("Day", "date", ScalarKind.DateOnly),
                ("F", "real", ScalarKind.Single),
                ("Flag", "boolean", ScalarKind.Boolean),
                ("G", "uuid", ScalarKind.Guid),
                ("L", "bigint", ScalarKind.Int64),
                ("Limited", "character varying(40)", ScalarKind.String),
                ("M", "numeric", ScalarKind.Decimal),
                ("Offset", "timestamp with time zone", ScalarKind.DateTimeOffset),
                ("S", "smallint", ScalarKind.Int16),
                ("Sized", "character varying(16)", ScalarKind.String),
                ("Span", "interval", ScalarKind.TimeSpan),
                ("T1", "smallint", ScalarKind.Int16),
                ("T2", "integer", ScalarKind.Int32),
                ("T3", "bigint", ScalarKind.Int64),
                ("Text", "text", ScalarKind.String),
                ("Time", "time without time zone", ScalarKind.TimeOnly),
                ("Verbatim", "varchar(200)", ScalarKind.String),
            ],
            entity.Properties.Select(property => (property.Name, property.StoreType, property.Kind))
        );
        Assert.Equal(
            ["AsText", "Sized"],
            entity.Properties.Where(property => property.EnumAsString).Select(property => property.Name)
        );
    }

    [Fact]
    public async Task Binders_follow_the_model()
    {
        ModelBuilder model = new();
        model.Entity<Order>().Property(o => o.Code).HasColumnName("code");
        model.Entity<Over>();
        RuntimeModel built = Build(model);

        RuntimeEntityType<Order> order = Assert.IsType<RuntimeEntityType<Order>>(built.FindEntityType(typeof(Order)));
        Assert.Equal(order.Properties.Select(property => property.Name), order.Binders.Select(binder => binder.PropertyName));
        Assert.Equal(["Id", "Code", "Label"], order.Properties.Select(property => property.Name));
        RuntimeProperty code = order.Properties[1];
        Assert.Equal(("code", (int?)8, "character varying(8)"), (code.Column, code.MaxLength, code.StoreType));

        TestRowReader reader = new(
            ["Id", "code", "Label"],
            [
                [7, "c-1", "first"],
            ]
        );
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        Order read = order.Create();
        for (int i = 0; i < order.Binders.Count; i++)
            order.Binders[i].Read(reader, i, read);
        Assert.Equal((7, "c-1", "first"), (read.Id, read.Code, read.Label));
        RecordingParameterWriter written = new();
        foreach (ColumnBinder<Order> binder in order.Binders)
            binder.Write(read, written);
        Assert.Equal([(ScalarKind.Int32, (object?)7), (ScalarKind.String, "c-1"), (ScalarKind.String, "first")], written.Written);

        RuntimeEntityType<Over> over = Assert.IsType<RuntimeEntityType<Over>>(built.FindEntityType(typeof(Over)));
        Assert.Equal(["Id", "Name"], over.Properties.Select(property => property.Name));
        Assert.Equal(over.Properties.Select(property => property.Name), over.Binders.Select(binder => binder.PropertyName));
        TestRowReader names = new(
            ["Name"],
            [
                ["named"],
            ]
        );
        Assert.True(await names.ReadAsync(TestContext.Current.CancellationToken));
        Over overridden = over.Create();
        over.Binders[1].Read(names, 0, overridden);
        Assert.Equal("named", overridden.Name);
    }

    [Fact]
    public void Builds_are_stable()
    {
        static ModelBuilder Configure()
        {
            ModelBuilder model = new();
            model.AddSet<Customer>("Customers");
            model.Entity<Layered>(layered =>
            {
                layered.HasKey(nameof(Layered.FluentKey));
                layered.HasIndex(nameof(Layered.Plain)).IsUnique();
            });
            model.Entity<Typed>().Property(t => t.AsText).HasConversion<string>();
            return model;
        }

        Assert.Equal(Build(Configure()).ToDebugString(), Build(Configure()).ToDebugString());
    }

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());

    private static string Lines(params string[] lines) => string.Join("", lines.Select(line => line + "\n"));
}
