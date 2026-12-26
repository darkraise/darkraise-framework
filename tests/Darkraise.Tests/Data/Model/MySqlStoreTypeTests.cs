using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;
using Darkraise.Tests.Data.Sql;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class MySqlStoreTypeTests
{
    public sealed class Context;

    public sealed class Tagged
    {
        public int Id { get; set; }

        public string Code { get; set; } = "";

        public byte[] Hash { get; set; } = [];

        public string Note { get; set; } = "";

        public byte[] Blob { get; set; } = [];

        public string RegionCode { get; set; } = "";

        public Region? Region { get; set; }
    }

    public sealed class Region
    {
        public string Code { get; set; } = "";

        public ICollection<Tagged> Tagged { get; set; } = [];
    }

    public sealed class GuidIdentity
    {
        public int Id { get; set; }

        public Guid Ref { get; set; }
    }

    public sealed class Pair
    {
        public int A { get; set; }

        public int B { get; set; }
    }

    public sealed class TwoIdentities
    {
        public int Id { get; set; }

        public long Serial { get; set; }
    }

    public sealed class Coded
    {
        public string Code { get; set; } = "";
    }

    public sealed class Stamped
    {
        public int Id { get; set; }

        public DateTime At { get; set; }
    }

    public sealed class Versioned
    {
        public int Id { get; set; }

        public string Version { get; set; } = "";
    }

    public sealed class Counted
    {
        public int Id { get; set; }

        public uint Version { get; set; }
    }

    public sealed class Dated
    {
        public int Id { get; set; }

        public DateTime At { get; set; }
    }

    public sealed class DatedContext(DbContextOptions<DatedContext> options) : DbContext(options)
    {
        public DbSet<Dated> Dated => Set<Dated>();
    }

    private static readonly MySqlStoreTypeMapping Mapping = MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36);

    private static RuntimeModel Build(Action<ModelBuilder> configure, StoreTypeMapping? mapping = null)
    {
        var builder = new ModelBuilder();
        configure(builder);
        return builder.Build(typeof(Context), mapping ?? Mapping, NullabilityReaders.Create());
    }

    private static string Failure(Action<ModelBuilder> configure, StoreTypeMapping? mapping = null) =>
        Assert.Throws<InvalidOperationException>(() => Build(configure, mapping)).Message;

    [Theory]
    [InlineData(ScalarKind.Boolean, "tinyint(1)")]
    [InlineData(ScalarKind.Int16, "smallint")]
    [InlineData(ScalarKind.Int32, "int")]
    [InlineData(ScalarKind.Int64, "bigint")]
    [InlineData(ScalarKind.Single, "float")]
    [InlineData(ScalarKind.Double, "double")]
    [InlineData(ScalarKind.Decimal, "decimal(65,28)")]
    [InlineData(ScalarKind.String, "longtext")]
    [InlineData(ScalarKind.Bytes, "longblob")]
    [InlineData(ScalarKind.Guid, "char(36)")]
    [InlineData(ScalarKind.DateOnly, "date")]
    [InlineData(ScalarKind.TimeOnly, "time(6)")]
    [InlineData(ScalarKind.TimeSpan, "time(6)")]
    [InlineData(ScalarKind.DateTime, "datetime(6)")]
    [InlineData(ScalarKind.DateTimeOffset, "datetime(6)")]
    public void Default_store_types(ScalarKind kind, string storeType)
    {
        Assert.Equal(storeType, Mapping.StoreType(kind, null, keyed: false));
        Assert.Equal(storeType, MySqlSqlDialect.Instance.WrittenType(kind));
    }

    [Fact]
    public void Lengths_keys_and_guid_formats()
    {
        Assert.Equal("binary(16)", MySqlStoreTypeMapping.For(MySqlGuidFormat.Binary16).StoreType(ScalarKind.Guid, null, false));
        Assert.Equal("varchar(255)", Mapping.StoreType(ScalarKind.String, null, keyed: true));
        Assert.Equal("varchar(16383)", Mapping.StoreType(ScalarKind.String, 16383, keyed: false));
        Assert.Equal("longtext", Mapping.StoreType(ScalarKind.String, 16384, keyed: false));
        Assert.Equal("varbinary(255)", Mapping.StoreType(ScalarKind.Bytes, null, keyed: true));
        Assert.Equal("varbinary(65535)", Mapping.StoreType(ScalarKind.Bytes, 65535, keyed: false));
        Assert.Equal("longblob", Mapping.StoreType(ScalarKind.Bytes, 65536, keyed: false));
        Assert.Equal("text", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.String, null, keyed: true));

        RuntimeModel model = Build(builder =>
        {
            builder.Entity<Region>().HasKey(r => r.Code);
            builder.Entity<Tagged>(tagged =>
            {
                tagged.HasIndex(t => t.Code);
                tagged.HasIndex(t => t.Hash);
                tagged.HasOne(t => t.Region).WithMany(r => r.Tagged).HasForeignKey(t => t.RegionCode);
            });
        });
        RuntimeEntityType tagged = model.FindEntityType(typeof(Tagged))!;
        Assert.Equal("varchar(255)", tagged.Properties.Single(p => p.Name == nameof(Tagged.Code)).StoreType);
        Assert.Equal("varbinary(255)", tagged.Properties.Single(p => p.Name == nameof(Tagged.Hash)).StoreType);
        Assert.Equal("varchar(255)", tagged.Properties.Single(p => p.Name == nameof(Tagged.RegionCode)).StoreType);
        Assert.Equal("longtext", tagged.Properties.Single(p => p.Name == nameof(Tagged.Note)).StoreType);
        Assert.Equal("longblob", tagged.Properties.Single(p => p.Name == nameof(Tagged.Blob)).StoreType);
        Assert.Equal(
            "varchar(255)",
            model.FindEntityType(typeof(Region))!.Properties.Single(p => p.Name == nameof(Region.Code)).StoreType
        );
    }

    [Fact]
    public void Model_failures()
    {
        string guid = Failure(b => b.Entity<GuidIdentity>().Property(g => g.Ref).ValueGeneratedOnAdd());
        Assert.Contains("GuidIdentity.Ref", guid, StringComparison.Ordinal);
        Assert.Contains("AUTO_INCREMENT", guid, StringComparison.Ordinal);
        Assert.Contains("HasDefaultValueSql", guid, StringComparison.Ordinal);
        Assert.DoesNotContain("integer key", guid, StringComparison.Ordinal);

        string composite = Failure(b =>
            b.Entity<Pair>(pair =>
            {
                pair.HasKey(p => new { p.A, p.B });
                pair.Property(p => p.B).ValueGeneratedOnAdd();
            })
        );
        Assert.Contains("Pair.B", composite, StringComparison.Ordinal);
        Assert.Contains("AUTO_INCREMENT", composite, StringComparison.Ordinal);

        string two = Failure(b => b.Entity<TwoIdentities>().Property(t => t.Serial).ValueGeneratedOnAdd());
        Assert.Contains("TwoIdentities.Serial", two, StringComparison.Ordinal);

        string generatedKey = Failure(b =>
            b.Entity<Coded>(coded =>
            {
                coded.HasKey(c => c.Code);
                coded.Property(c => c.Code).ValueGeneratedOnAdd().HasDefaultValueSql("(uuid())");
            })
        );
        Assert.Contains("Coded.Code", generatedKey, StringComparison.Ordinal);
        Assert.Contains("AUTO_INCREMENT", generatedKey, StringComparison.Ordinal);

        string timestamp = Failure(b => b.Entity<Stamped>().Property(s => s.At).HasColumnType("timestamp(6)"));
        Assert.Contains("Stamped.At", timestamp, StringComparison.Ordinal);
        Assert.Contains("time_zone", timestamp, StringComparison.Ordinal);

        string version = Failure(b => b.Entity<Versioned>().Property(v => v.Version).IsRowVersion());
        Assert.Contains("Versioned.Version", version, StringComparison.Ordinal);

        Build(b => b.Entity<Counted>().Property(c => c.Version).IsRowVersion().HasColumnName("Stamp"));

        foreach (
            Action<ModelBuilder> accepted in new Action<ModelBuilder>[]
            {
                b => b.Entity<GuidIdentity>(),
                b => b.Entity<TwoIdentities>(),
                b => b.Entity<Stamped>().Property(s => s.At).HasColumnType("timestamp(6)"),
            }
        )
            Build(accepted, PostgresStoreTypeMapping.Instance);
        Build(b => b.Entity<Stamped>().Property(s => s.At).HasColumnType("datetime(6)"));
    }

    [Fact]
    public void Identifier_limits()
    {
        Assert.Equal(64, Mapping.MaxIdentifierLength);
        Assert.Equal("MySQL's 64 characters", Mapping.IdentifierLimitText);
        Assert.Equal("PostgreSQL's 63 bytes", PostgresStoreTypeMapping.Instance.IdentifierLimitText);

        string convention = new('a', 62);
        RuntimeModel model = Build(b => b.Entity<Coded>(coded => coded.ToTable(convention).HasKey(c => c.Code)));
        string key = model.FindEntityType(typeof(Coded))!.Key!.Name;
        Assert.Equal(64, key.Length);
        Assert.StartsWith("PK_", key, StringComparison.Ordinal);
        // An accented name is 64 characters but 128 bytes: MySQL keeps it, PostgreSQL shortens it.
        Assert.Equal(64, IdentifierNames.Shorten(new string('é', 64), 64, characters: true).Length);
        Assert.NotEqual(new string('é', 64), IdentifierNames.Shorten(new string('é', 64), 64, characters: false));
        // Characters are runes: 64 astral characters (128 UTF-16 units) fit, and a cut never splits a surrogate pair.
        string faces = string.Concat(Enumerable.Repeat("\U0001F600", 64));
        Assert.Equal(faces, IdentifierNames.Shorten(faces, 64, characters: true));
        string cut = IdentifierNames.Shorten(string.Concat(Enumerable.Repeat("\U0001F600", 70)), 64, characters: true);
        Assert.Equal(64, cut.EnumerateRunes().Count());
        Assert.DoesNotContain(System.Text.Rune.ReplacementChar, cut.EnumerateRunes());
        Assert.StartsWith("\U0001F600", cut, StringComparison.Ordinal);

        string table = new('t', 65);
        string mysql = Assert
            .Throws<InvalidOperationException>(() =>
                SchemaOperations.Create(Build(b => b.Entity<Coded>(c => c.ToTable(table).HasKey(k => k.Code))), Mapping)
            )
            .Message;
        Assert.Contains("over MySQL's 64 characters", mysql, StringComparison.Ordinal);

        string postgresTable = new('t', 64);
        string postgres = Assert
            .Throws<InvalidOperationException>(() =>
                SchemaOperations.Create(
                    Build(
                        b => b.Entity<Coded>(c => c.ToTable(postgresTable).HasKey(k => k.Code)),
                        PostgresStoreTypeMapping.Instance
                    ),
                    PostgresStoreTypeMapping.Instance
                )
            )
            .Message;
        Assert.Contains("over PostgreSQL's 63 bytes", postgres, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public async Task DateTime_kinds(DateTimeKind kind)
    {
        Assert.Equal(DateTimeKind.Utc, MySqlSqlDialect.Instance.DateTimeKindOf("datetime(6)"));
        Assert.Equal(DateTimeKind.Unspecified, MySqlSqlDialect.Instance.DateTimeKindOf("timestamp(6)"));
        await using var context = new DatedContext(MySqlOffline.Options<DatedContext>());
        context.Dated.Add(new Dated { At = new DateTime(2026, 12, 10, 8, 0, 0, kind) });
        // The offline source names an unresolvable host: reaching the server would fail differently.
        DbUpdateException refused = await Assert.ThrowsAsync<DbUpdateException>(() =>
            context.SaveChangesAsync(TestContext.Current.CancellationToken)
        );
        Assert.Contains("which takes Kind Utc", refused.Message, StringComparison.Ordinal);
    }
}
