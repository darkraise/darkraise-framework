using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class ModelFailureTests
{
    public sealed class ShopContext;

    public enum Colour
    {
        Red,
        Green,
    }

    [Flags]
    public enum Options
    {
        None = 0,
        A = 1,
    }

    public enum Huge : ulong
    {
        A,
    }

    public sealed class NoCtor(int id)
    {
        public int Id { get; set; } = id;
    }

    public abstract class AbstractEntity
    {
        public int Id { get; set; }
    }

    public sealed class GetOnlyInt
    {
        public int Id { get; set; }

        public int Count { get; }
    }

    public sealed class GetOnlyList
    {
        public int Id { get; set; }

        public List<int> Items { get; } = [];
    }

    public sealed class WithUri
    {
        public int Id { get; set; }

        public Uri? Link { get; set; }
    }

    public sealed class WithHuge
    {
        public int Id { get; set; }

        public Huge Size { get; set; }
    }

    public sealed class WithNullableShade
    {
        public int Id { get; set; }

        public Colour? Shade { get; set; }
    }

    public sealed class NoKey
    {
        public int Value { get; set; }
    }

    public sealed class TwoKeys
    {
        [Key]
        public int A { get; set; }

        [Key]
        public int B { get; set; }
    }

    public sealed class NullableIdKey
    {
        public int? Id { get; set; }
    }

    public sealed class NullableAnnotatedKey
    {
        [Key]
        public int? Code { get; set; }
    }

    public sealed class NullableFluentKey
    {
        public int Id { get; set; }

        public int? Code { get; set; }
    }

    public sealed class Members
    {
        public int Id { get; set; }

        [NotMapped]
        public int Ignored { get; set; }

        public int Doubled => Id * 2;

        public int Amount { get; set; }

        public Colour Shade { get; set; }

        public Options Flags { get; set; }
    }

    public sealed class StringKey
    {
        [Key]
        public string Code { get; set; } = "";
    }

    public sealed class LengthOnInt
    {
        public int Id { get; set; }

        [MaxLength(5)]
        public int Amount { get; set; }
    }

    public sealed class LengthOnShade
    {
        public int Id { get; set; }

        [MaxLength(5)]
        public Colour Shade { get; set; }
    }

    public sealed class Concurrency
    {
        public int Id { get; set; }

        [ConcurrencyCheck]
        public int Version { get; set; }
    }

    public sealed class Stamped
    {
        public int Id { get; set; }

        [Timestamp]
        public byte[] Stamp { get; set; } = [];
    }

    public class BaseEntity
    {
        public int Id { get; set; }
    }

    public sealed class DerivedEntity : BaseEntity
    {
        public int Extra { get; set; }
    }

    public sealed class Referenced
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    // Every reference property here says whether it holds null without nullability information.
    public sealed class Settled
    {
        [Key]
        public string Code { get; set; } = "";

        [Required]
        public string Name { get; set; } = "";

        public string Note { get; set; } = "";

        public int Count { get; set; }
    }

    public class NotMappedBase
    {
        public int Id { get; set; }

        [NotMapped]
        public virtual DateTime Stamp { get; set; }

        [NotMapped]
        public virtual object? Opaque { get; set; }
    }

    public sealed class NotMappedOverride : NotMappedBase
    {
        public override DateTime Stamp { get; set; }

        public override object? Opaque { get; set; }
    }

    public sealed class Columns
    {
        public int Id { get; set; }

        public int A { get; set; }

        public int B { get; set; }
    }

    public sealed class TableOne
    {
        public int Id { get; set; }
    }

    public sealed class TableTwo
    {
        public int Id { get; set; }
    }

    public sealed class Broken
    {
        public int Count { get; }

        public Uri? Link { get; set; }
    }

    public sealed class WithComputed
    {
        public int Id { get; set; }

        public int Doubled => Id * 2;
    }

    private sealed record Case(
        Action<ModelBuilder> Configure,
        string Entity,
        string? Property,
        string[] Fix,
        string? Absent = null,
        NullabilityReader? Nullability = null
    );

    [Theory]
    [InlineData("no-constructor")]
    [InlineData("abstract")]
    [InlineData("get-only-int")]
    [InlineData("get-only-list")]
    [InlineData("uri")]
    [InlineData("ulong-enum")]
    [InlineData("nullable-enum")]
    [InlineData("no-key")]
    [InlineData("several-keys")]
    [InlineData("nullable-key-convention")]
    [InlineData("nullable-key-annotation")]
    [InlineData("nullable-key-fluent")]
    [InlineData("property-not-mapped")]
    [InlineData("property-computed")]
    [InlineData("property-missing-key")]
    [InlineData("key-computed")]
    [InlineData("key-not-mapped")]
    [InlineData("index-not-mapped")]
    [InlineData("index-missing")]
    [InlineData("index-computed")]
    [InlineData("required-false-int")]
    [InlineData("required-false-key")]
    [InlineData("length-fluent-int")]
    [InlineData("length-annotation-int")]
    [InlineData("length-fluent-enum")]
    [InlineData("length-annotation-enum")]
    [InlineData("concurrency-check")]
    [InlineData("timestamp")]
    [InlineData("base-entity")]
    [InlineData("string-conversion-int")]
    [InlineData("string-conversion-flags")]
    [InlineData("int-conversion")]
    [InlineData("nullability-unavailable")]
    [InlineData("repeated-key")]
    [InlineData("same-column")]
    [InlineData("same-table")]
    public void Each_failure(string name)
    {
        Case row = Row(name);
        ModelBuilder model = new();
        row.Configure(model);

        string[] lines = Fail(model, row.Nullability);

        Assert.Equal($"The model of {typeof(ShopContext).FullName} cannot be built:", lines[0]);
        string prefix = $"- ShopContext: {row.Entity}{(row.Property is null ? "" : "." + row.Property)}: ";
        string line = Assert.Single(lines, line => line.StartsWith(prefix, StringComparison.Ordinal));
        string fix = line[(line.IndexOf(" Fix: ", StringComparison.Ordinal) + 6)..];
        Assert.Contains(" Fix: ", line, StringComparison.Ordinal);
        Assert.All(row.Fix, fragment => Assert.Contains(fragment, fix, StringComparison.Ordinal));
        if (row.Absent is not null)
            Assert.DoesNotContain(row.Absent, line, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_failure_in_one_exception()
    {
        ModelBuilder model = new();
        model.Entity<Broken>();

        string[] lines = Fail(model, null);

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("- ShopContext: Broken.Count: the property is get-only", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("- ShopContext: Broken.Link: the type Uri is not a supported", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("- ShopContext: Broken: the entity type has no key.", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Computed_get_only_is_not_a_failure()
    {
        ModelBuilder model = new();
        model.Entity<WithComputed>();

        RuntimeEntityType entity = Assert.Single(
            model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create()).EntityTypes
        );
        Assert.Equal(["Id"], entity.Properties.Select(property => property.Name));
    }

    [Fact]
    public void Without_nullability_a_key_a_value_type_or_a_stated_requirement_builds()
    {
        ModelBuilder model = new();
        model.Entity<Settled>().Property(e => e.Note).IsRequired(false);
        string debug = model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, _ => null).ToDebugString();
        Assert.Contains("  Property Name column Name text not null", debug, StringComparison.Ordinal);
        Assert.Contains("  Property Note column Note text null", debug, StringComparison.Ordinal);
        Assert.Contains("  Key PK_Settled (Code)", debug, StringComparison.Ordinal);
    }

    [Fact]
    public void A_base_not_mapped_property_stays_unmapped_when_overridden()
    {
        ModelBuilder model = new();
        model.Entity<NotMappedOverride>();
        RuntimeModel built = model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
        Assert.Equal(["Id"], built.FindEntityType(typeof(NotMappedOverride))!.Properties.Select(property => property.Name));
    }

    private static string[] Fail(ModelBuilder model, NullabilityReader? nullability) =>
        Assert
            .Throws<InvalidOperationException>(() =>
                model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, nullability ?? NullabilityReaders.Create())
            )
            .Message.Split('\n');

    private static Case Row(string name) =>
        name switch
        {
            "no-constructor" => new(m => m.Entity<NoCtor>(), "NoCtor", null, ["add a public parameterless constructor"]),
            "abstract" => new(m => m.Entity<AbstractEntity>(), "AbstractEntity", null, ["map a non-abstract class"]),
            "get-only-int" => new(m => m.Entity<GetOnlyInt>(), "GetOnlyInt", "Count", ["private set;", "[NotMapped]"]),
            "get-only-list" => new(m => m.Entity<GetOnlyList>(), "GetOnlyList", "Items", ["[NotMapped]"], "private set;"),
            "uri" => new(m => m.Entity<WithUri>(), "WithUri", "Link", ["[NotMapped]"]),
            "ulong-enum" => new(m => m.Entity<WithHuge>(), "WithHuge", "Size", ["[NotMapped]"]),
            "nullable-enum" => new(m => m.Entity<WithNullableShade>(), "WithNullableShade", "Shade", ["Property(e => e.Shade)"]),
            "no-key" => new(m => m.Entity<NoKey>(), "NoKey", null, ["Id", "[Key]", "HasKey("]),
            "several-keys" => new(m => m.Entity<TwoKeys>(), "TwoKeys", null, ["HasKey("]),
            "nullable-key-convention" => new(m => m.Entity<NullableIdKey>(), "NullableIdKey", "Id", ["non-nullable"]),
            "nullable-key-annotation" => new(
                m => m.Entity<NullableAnnotatedKey>(),
                "NullableAnnotatedKey",
                "Code",
                ["non-nullable"]
            ),
            "nullable-key-fluent" => new(
                m => m.Entity<NullableFluentKey>().HasKey(nameof(NullableFluentKey.Code)),
                "NullableFluentKey",
                "Code",
                ["non-nullable"]
            ),
            "property-not-mapped" => new(
                m => m.Entity<Members>().Property(e => e.Ignored),
                "Members",
                "Ignored",
                ["mapped property"]
            ),
            "property-computed" => new(
                m => m.Entity<Members>().Property(e => e.Doubled),
                "Members",
                "Doubled",
                ["mapped property"]
            ),
            "property-missing-key" => new(m => m.Entity<Members>().HasKey("Missing"), "Members", "Missing", ["mapped property"]),
            "key-computed" => new(m => m.Entity<Members>().HasKey(e => e.Doubled), "Members", "Doubled", ["mapped property"]),
            "key-not-mapped" => new(m => m.Entity<Members>().HasKey("Ignored"), "Members", "Ignored", ["mapped property"]),
            "index-not-mapped" => new(m => m.Entity<Members>().HasIndex("Ignored"), "Members", "Ignored", ["mapped property"]),
            "index-missing" => new(m => m.Entity<Members>().HasIndex("Missing"), "Members", "Missing", ["mapped property"]),
            "index-computed" => new(m => m.Entity<Members>().HasIndex(e => e.Doubled), "Members", "Doubled", ["mapped property"]),
            "required-false-int" => new(
                m => m.Entity<Members>().Property(e => e.Amount).IsRequired(false),
                "Members",
                "Amount",
                ["remove IsRequired(false)", "nullable"]
            ),
            "required-false-key" => new(
                m => m.Entity<StringKey>().Property(e => e.Code).IsRequired(false),
                "StringKey",
                "Code",
                ["a key column is never null"]
            ),
            "length-fluent-int" => new(
                m => m.Entity<Members>().Property(e => e.Amount).HasMaxLength(5),
                "Members",
                "Amount",
                ["HasMaxLength or [MaxLength]"]
            ),
            "length-annotation-int" => new(
                m => m.Entity<LengthOnInt>(),
                "LengthOnInt",
                "Amount",
                ["HasMaxLength or [MaxLength]"]
            ),
            "length-fluent-enum" => new(
                m => m.Entity<Members>().Property(e => e.Shade).HasMaxLength(5),
                "Members",
                "Shade",
                ["HasMaxLength or [MaxLength]"]
            ),
            "length-annotation-enum" => new(
                m => m.Entity<LengthOnShade>(),
                "LengthOnShade",
                "Shade",
                ["HasMaxLength or [MaxLength]"]
            ),
            "concurrency-check" => new(m => m.Entity<Concurrency>(), "Concurrency", "Version", ["remove the attribute"]),
            "timestamp" => new(m => m.Entity<Stamped>(), "Stamped", "Stamp", ["remove the attribute"]),
            "base-entity" => new(
                m =>
                {
                    m.Entity<BaseEntity>();
                    m.Entity<DerivedEntity>();
                },
                "DerivedEntity",
                null,
                ["remove BaseEntity from the model"]
            ),
            "string-conversion-int" => new(
                m => m.Entity<Members>().Property(e => e.Amount).HasConversion<string>(),
                "Members",
                "Amount",
                ["remove HasConversion<string>()"]
            ),
            "string-conversion-flags" => new(
                m => m.Entity<Members>().Property(e => e.Flags).HasConversion<string>(),
                "Members",
                "Flags",
                ["[Flags]", "remove HasConversion<string>()"]
            ),
            "int-conversion" => new(
                m => m.Entity<Members>().Property(e => e.Shade).HasConversion<int>(),
                "Members",
                "Shade",
                ["HasConversion<string>()"]
            ),
            "nullability-unavailable" => new(
                m => m.Entity<Referenced>(),
                "Referenced",
                "Name",
                ["NullabilityInfoContextSupport", "[Required]", "IsRequired"],
                Nullability: _ => null
            ),
            "repeated-key" => new(
                m => m.Entity<Referenced>().HasKey(nameof(Referenced.Id), nameof(Referenced.Id)),
                "Referenced",
                null,
                ["once"]
            ),
            "same-column" => new(
                m =>
                {
                    m.Entity<Columns>().Property(e => e.A).HasColumnName("x");
                    m.Entity<Columns>().Property(e => e.B).HasColumnName("x");
                },
                "Columns",
                "B",
                ["its own column"]
            ),
            "same-table" => new(
                m =>
                {
                    m.Entity<TableOne>().ToTable("same");
                    m.Entity<TableTwo>().ToTable("same");
                },
                "TableTwo",
                null,
                ["its own table"]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such case"),
        };
}
