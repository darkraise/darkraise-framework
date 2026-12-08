using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class TokenModelTests
{
    public sealed class ShopContext;

    public enum Grade
    {
        Low,
        High,
    }

    public sealed class Marked
    {
        public int Id { get; set; }

        public int Fluent { get; set; }

        [ConcurrencyCheck]
        public string Annotated { get; set; } = "";

        [ConcurrencyCheck]
        public int Cleared { get; set; }

        public int? Optional { get; set; }

        public Grade Level { get; set; }

        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Sequence { get; set; }

        public int Plain { get; set; }
    }

    public sealed class Plain
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class FluentVersioned
    {
        public int Id { get; set; }

        public uint Version { get; set; }
    }

    public sealed class Stamped
    {
        public int Id { get; set; }

        [Timestamp]
        public uint Version { get; set; }
    }

    public sealed class BytesStamped
    {
        public int Id { get; set; }

        [Timestamp]
        public byte[] Version { get; set; } = [];
    }

    public sealed class LongStamped
    {
        public int Id { get; set; }

        [Timestamp]
        public long Version { get; set; }
    }

    public sealed class NullableStamped
    {
        public int Id { get; set; }

        [Timestamp]
        public uint? Version { get; set; }
    }

    public sealed class GetOnlyStamped
    {
        public int Id { get; set; }

        [Timestamp]
        public uint Version { get; } = 0;
    }

    public sealed class BytesFluent
    {
        public int Id { get; set; }

        public byte[] Version { get; set; } = [];
    }

    public sealed class LongFluent
    {
        public int Id { get; set; }

        public long Version { get; set; }
    }

    public sealed class NullableFluent
    {
        public int Id { get; set; }

        public uint? Version { get; set; }
    }

    [Fact]
    public void Fluent_and_annotation_mark_a_token()
    {
        ModelBuilder model = new();
        model.Entity<Marked>(entity =>
        {
            entity.Property(e => e.Id).IsConcurrencyToken();
            entity.Property(e => e.Fluent).IsConcurrencyToken();
            entity.Property(e => e.Cleared).IsConcurrencyToken(false);
            entity.Property(e => e.Optional).IsConcurrencyToken();
            entity.Property(e => e.Level).IsConcurrencyToken();
            entity.Property(e => e.Sequence).IsConcurrencyToken();
            entity.Property<string?>("Region").IsConcurrencyToken();
        });
        model.Entity<Plain>();

        RuntimeModel built = Build(model);
        RuntimeEntityType marked = built.FindEntityType(typeof(Marked))!;
        foreach (string name in new[] { "Id", "Fluent", "Annotated", "Optional", "Level", "Sequence", "Region" })
        {
            RuntimeProperty property = Property(marked, name);
            Assert.True(property.IsConcurrencyToken, name);
            Assert.False(property.IsRowVersion, name);
        }
        Assert.False(Property(marked, "Cleared").IsConcurrencyToken);
        Assert.False(Property(marked, "Plain").IsConcurrencyToken);
        Assert.True(Property(marked, "Region").IsShadow);
        Assert.Equal(ValueGeneration.OnAdd, Property(marked, "Sequence").Generated);

        Assert.Equal(
            ["Annotated", "Fluent", "Level", "Optional", "Region", "Sequence"],
            marked.Tokens.Select(property => property.Name)
        );
        Assert.Equal(marked.Properties.Where(marked.Tokens.Contains), marked.Tokens);
        Assert.Null(marked.RowVersion);

        RuntimeEntityType plain = built.FindEntityType(typeof(Plain))!;
        Assert.Empty(plain.Tokens);
        Assert.Null(plain.RowVersion);
    }

    [Fact]
    public void Row_version_is_xmin()
    {
        ModelBuilder model = new();
        model.Entity<FluentVersioned>().Property(e => e.Version).IsRowVersion();
        model.Entity<Stamped>();

        RuntimeModel built = Build(model);
        foreach (Type type in new[] { typeof(FluentVersioned), typeof(Stamped) })
        {
            RuntimeEntityType entityType = built.FindEntityType(type)!;
            RuntimeProperty version = Property(entityType, "Version");
            Assert.Equal("xmin", version.Column);
            Assert.Equal("xid", version.StoreType);
            Assert.Equal(ScalarKind.Int64, version.Kind);
            Assert.Equal(ValueGeneration.OnAddOrUpdate, version.Generated);
            Assert.False(version.IsNullable);
            Assert.True(version.IsRowVersion);
            Assert.True(version.IsConcurrencyToken);
            Assert.Same(version, entityType.RowVersion);
            Assert.Equal([version], entityType.Tokens);
        }
    }

    [Theory]
    [InlineData("bytes-annotation")]
    [InlineData("long-annotation")]
    [InlineData("nullable-annotation")]
    [InlineData("bytes-fluent")]
    [InlineData("long-fluent")]
    [InlineData("nullable-fluent")]
    public void Row_version_needs_a_uint(string row)
    {
        ModelBuilder model = new();
        string entity;
        switch (row)
        {
            case "bytes-annotation":
                model.Entity<BytesStamped>();
                entity = nameof(BytesStamped);
                break;
            case "long-annotation":
                model.Entity<LongStamped>();
                entity = nameof(LongStamped);
                break;
            case "nullable-annotation":
                model.Entity<NullableStamped>();
                entity = nameof(NullableStamped);
                break;
            case "bytes-fluent":
                model.Entity<BytesFluent>().Property(e => e.Version).IsRowVersion();
                entity = nameof(BytesFluent);
                break;
            case "long-fluent":
                model.Entity<LongFluent>().Property(e => e.Version).IsRowVersion();
                entity = nameof(LongFluent);
                break;
            default:
                model.Entity<NullableFluent>().Property(e => e.Version).IsRowVersion();
                entity = nameof(NullableFluent);
                break;
        }

        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');
        string line = Assert.Single(lines, line => line.Contains($"{entity}.Version", StringComparison.Ordinal));
        Assert.Equal(
            $"- ShopContext: {entity}.Version: a row version on PostgreSQL is a uint mapped to the system column xmin. "
                + "Fix: declare the property as uint.",
            line
        );
    }

    [Fact]
    public void Get_only_row_version_fails()
    {
        ModelBuilder model = new();
        model.Entity<GetOnlyStamped>();

        string[] lines = Assert.Throws<InvalidOperationException>(() => Build(model)).Message.Split('\n');
        string line = Assert.Single(lines, line => line.Contains("GetOnlyStamped.Version", StringComparison.Ordinal));
        Assert.StartsWith(
            "- ShopContext: GetOnlyStamped.Version: the property is get-only, so a row read cannot set it.",
            line,
            StringComparison.Ordinal
        );
    }

    private static RuntimeProperty Property(RuntimeEntityType entityType, string name) =>
        entityType.Properties.Single(property => property.Name == name);

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
}
