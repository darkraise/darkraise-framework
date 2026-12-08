using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class TokenFailureTests
{
    public sealed class ShopContext;

    public sealed class Twice
    {
        public int Id { get; set; }

        [Timestamp]
        public uint First { get; set; }

        public uint Version { get; set; }
    }

    public sealed class Versioned
    {
        public int Id { get; set; }

        [Timestamp]
        public uint Version { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Owner
    {
        public int Id { get; set; }
    }

    public sealed class Owned
    {
        public int Id { get; set; }

        [Timestamp]
        public uint Version { get; set; }

        public Owner? Owner { get; set; }
    }

    public sealed class Line
    {
        public string Text { get; set; } = "";

        [ConcurrencyCheck]
        public int Version { get; set; }
    }

    public sealed class Doc
    {
        public int Id { get; set; }

        public string Version { get; set; } = "";
    }

    public sealed class Counter
    {
        public int Id { get; set; }

        public uint Version { get; set; }
    }

    public sealed class Renamed
    {
        public int Id { get; set; }

        [Timestamp]
        [Column("v")]
        public uint Version { get; set; }
    }

    public sealed class Retyped
    {
        public int Id { get; set; }

        [Timestamp]
        [Column(TypeName = "bigint")]
        public uint Version { get; set; }
    }

    public sealed class Sized
    {
        public int Id { get; set; }

        [Timestamp]
        [MaxLength(4)]
        public uint Version { get; set; }
    }

    public sealed class Ungenerated
    {
        public int Id { get; set; }

        [Timestamp]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public uint Version { get; set; }
    }

    public sealed class Annotated
    {
        public int Id { get; set; }

        [Timestamp]
        [Column("xmin")]
        [DatabaseGenerated(DatabaseGeneratedOption.Computed)]
        public uint Version { get; set; }
    }

    public sealed class Stamped
    {
        public string Text { get; set; } = "";

        [Timestamp]
        public uint Version { get; set; }
    }

    [Theory]
    [InlineData(
        "two",
        "Twice",
        "an entity type has at most one row version.",
        "keep one [Timestamp] or IsRowVersion() property."
    )]
    [InlineData(
        "key",
        "Versioned",
        "a row version cannot be part of a key, a foreign key or an index.",
        "use another property there."
    )]
    [InlineData(
        "foreign-key",
        "Owned",
        "a row version cannot be part of a key, a foreign key or an index.",
        "use another property there."
    )]
    [InlineData(
        "index",
        "Versioned",
        "a row version cannot be part of a key, a foreign key or an index.",
        "use another property there."
    )]
    [InlineData("HasColumnName", "Versioned", "a row version takes no HasColumnName.", "remove the call: the column is xmin.")]
    [InlineData("HasColumnType", "Versioned", "a row version takes no HasColumnType.", "remove the call: the column is xmin.")]
    [InlineData(
        "HasDefaultValueSql",
        "Versioned",
        "a row version takes no HasDefaultValueSql.",
        "remove the call: the column is xmin."
    )]
    [InlineData("HasMaxLength", "Versioned", "a row version takes no HasMaxLength.", "remove the call: the column is xmin.")]
    [InlineData(
        "ValueGeneratedNever",
        "Versioned",
        "a row version takes no ValueGeneratedNever.",
        "remove the call: the column is xmin."
    )]
    [InlineData(
        "ValueGeneratedOnAdd",
        "Versioned",
        "a row version takes no ValueGeneratedOnAdd.",
        "remove the call: the column is xmin."
    )]
    public void Row_version_failures(string row, string entity, string problem, string fix)
    {
        ModelBuilder model = new();
        switch (row)
        {
            case "two":
                model.Entity<Twice>().Property(e => e.Version).IsRowVersion();
                break;
            case "key":
                model.Entity<Versioned>().HasKey(e => e.Version);
                break;
            case "foreign-key":
                model.Entity<Owner>();
                model.Entity<Owned>().HasOne(e => e.Owner).WithMany().HasForeignKey(e => e.Version);
                break;
            case "index":
                model.Entity<Versioned>().HasIndex(e => e.Version);
                break;
            case "HasColumnName":
                model.Entity<Versioned>().Property(e => e.Version).HasColumnName("v");
                break;
            case "HasColumnType":
                model.Entity<Versioned>().Property(e => e.Version).HasColumnType("bigint");
                break;
            case "HasDefaultValueSql":
                model.Entity<Versioned>().Property(e => e.Version).HasDefaultValueSql("0");
                break;
            case "HasMaxLength":
                model.Entity<Versioned>().Property(e => e.Version).HasMaxLength(4);
                break;
            case "ValueGeneratedNever":
                model.Entity<Versioned>().Property(e => e.Version).ValueGeneratedNever();
                break;
            default:
                model.Entity<Versioned>().Property(e => e.Version).ValueGeneratedOnAdd();
                break;
        }

        Assert.Equal($"- ShopContext: {entity}.Version: {problem} Fix: {fix}", FailureLine(model, $"{entity}.Version"));
    }

    [Theory]
    [InlineData("Renamed", "[Column]")]
    [InlineData("Retyped", "[Column(TypeName)]")]
    [InlineData("Sized", "[MaxLength]")]
    [InlineData("Ungenerated", "[DatabaseGenerated]")]
    public void Row_version_annotation_failures(string entity, string annotation)
    {
        ModelBuilder model = new();
        switch (entity)
        {
            case "Renamed":
                model.Entity<Renamed>();
                break;
            case "Retyped":
                model.Entity<Retyped>();
                break;
            case "Sized":
                model.Entity<Sized>();
                break;
            default:
                model.Entity<Ungenerated>();
                break;
        }

        Assert.Equal(
            $"- ShopContext: {entity}.Version: a row version takes no {annotation}. "
                + "Fix: remove the attribute: the column is xmin.",
            FailureLine(model, $"{entity}.Version")
        );
    }

    [Fact]
    public void Row_version_is_always_a_token()
    {
        ModelBuilder model = new();
        model.Entity<Versioned>().Property(e => e.Version).IsConcurrencyToken(false);

        Assert.Equal(
            "- ShopContext: Versioned.Version: a row version takes no IsConcurrencyToken(false). "
                + "Fix: remove the call: a row version is always a token.",
            FailureLine(model, "Versioned.Version")
        );
    }

    // The fluent call wins as for every facet, and an annotation that says what the row version is anyway is no failure.
    [Fact]
    public void Row_version_annotations_that_agree_build()
    {
        ModelBuilder model = new();
        model.Entity<Annotated>();
        model.Entity<Renamed>().Property(e => e.Version).HasColumnName("xmin");
        model.Entity<Ungenerated>().Property(e => e.Version).ValueGeneratedOnAddOrUpdate();
        model.Entity<Versioned>().Property(e => e.Version).IsConcurrencyToken();

        RuntimeModel built = Build(model);
        foreach (Type type in (Type[])[typeof(Annotated), typeof(Renamed), typeof(Ungenerated), typeof(Versioned)])
        {
            RuntimeProperty version = built.FindEntityType(type)!.RowVersion!;
            Assert.Equal("xmin", version.Column);
            Assert.True(version.IsConcurrencyToken);
        }
    }

    [Fact]
    public void Row_version_named_xmin_builds()
    {
        ModelBuilder model = new();
        model.Entity<Versioned>().Property(e => e.Version).HasColumnName("xmin");

        RuntimeProperty version = Build(model).FindEntityType(typeof(Versioned))!.RowVersion!;
        Assert.Equal("xmin", version.Column);
    }

    [Theory]
    [InlineData(
        "keyless",
        "Line",
        "a keyless entity type is never saved, so it takes no concurrency token.",
        "remove the token, or give the type a key."
    )]
    [InlineData("json", "Doc", "a concurrency token is compared with =, which json does not have.", "map the column as jsonb.")]
    [InlineData("xml", "Doc", "a concurrency token is compared with =, which xml does not have.", "map the column as text.")]
    [InlineData(
        "uint",
        "Counter",
        "the type UInt32 is not a supported column type.",
        "map a supported type, or mark the property [NotMapped]; if it is a navigation, add a DbSet<T> property or call modelBuilder.Entity<T>()."
    )]
    public void Token_failures(string row, string entity, string problem, string fix)
    {
        ModelBuilder model = new();
        switch (row)
        {
            case "keyless":
                model.Entity<Line>().HasNoKey();
                break;
            case "json":
                model.Entity<Doc>().Property(e => e.Version).HasColumnType("json").IsConcurrencyToken();
                break;
            case "xml":
                model.Entity<Doc>().Property(e => e.Version).HasColumnType("xml").IsConcurrencyToken();
                break;
            default:
                model.Entity<Counter>();
                break;
        }

        Assert.Equal($"- ShopContext: {entity}.Version: {problem} Fix: {fix}", FailureLine(model, $"{entity}.Version"));
    }

    [Fact]
    public void Keyless_row_version_and_shadow_token_fail()
    {
        const string Problem = "a keyless entity type is never saved, so it takes no concurrency token. ";
        const string Fix = "Fix: remove the token, or give the type a key.";
        ModelBuilder model = new();
        model.Entity<Stamped>().HasNoKey().Property<int>("Mark").IsConcurrencyToken();

        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');
        Assert.Contains("- ShopContext: Stamped.Version: " + Problem + Fix, lines);
        Assert.Contains("- ShopContext: Stamped.Mark: " + Problem + Fix, lines);
    }

    [Fact]
    public void Shadow_row_version_fails()
    {
        ModelBuilder model = new();
        model.Entity<Doc>().Property<long>("Stamp").IsRowVersion();

        Assert.Equal(
            "- ShopContext: Doc.Stamp: a shadow property cannot be a row version. "
                + "Fix: declare the row version as a property of the class.",
            FailureLine(model, "Doc.Stamp")
        );
    }

    [Fact]
    public void Jsonb_token_builds()
    {
        ModelBuilder model = new();
        model.Entity<Doc>().Property(e => e.Version).HasColumnType("JSONB").IsConcurrencyToken();

        RuntimeEntityType doc = Build(model).FindEntityType(typeof(Doc))!;
        Assert.Equal(["Version"], doc.Tokens.Select(property => property.Name));
    }

    private static string FailureLine(ModelBuilder model, string property)
    {
        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');
        return Assert.Single(lines, line => line.Contains(property + ":", StringComparison.Ordinal));
    }

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
}
