using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.SqlServer;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Model;

public sealed class SqlServerStoreTypeTests
{
    private static readonly SqlServerStoreTypeMapping Mapping = SqlServerStoreTypeMapping.Instance;

    public sealed class Context;

    public sealed class Row
    {
        public int Id { get; set; }

        public string Text { get; set; } = "";

        public byte[] Bytes { get; set; } = [];

        public int Number { get; set; }
    }

    public sealed class Counted
    {
        public int Id { get; set; }

        public uint Count { get; set; }
    }

    private static RuntimeModel Build(Action<ModelBuilder> configure)
    {
        var builder = new ModelBuilder();
        configure(builder);
        return builder.Build(typeof(Context), Mapping, NullabilityReaders.Create());
    }

    private static string Failure(Action<ModelBuilder> configure) =>
        Assert.Throws<InvalidOperationException>(() => Build(configure)).Message;

    [Theory]
    [InlineData(ScalarKind.Boolean, "bit")]
    [InlineData(ScalarKind.Int16, "smallint")]
    [InlineData(ScalarKind.Int32, "int")]
    [InlineData(ScalarKind.Int64, "bigint")]
    [InlineData(ScalarKind.Single, "real")]
    [InlineData(ScalarKind.Double, "float")]
    [InlineData(ScalarKind.Decimal, "decimal(38,18)")]
    [InlineData(ScalarKind.String, "nvarchar(max)")]
    [InlineData(ScalarKind.Bytes, "varbinary(max)")]
    [InlineData(ScalarKind.Guid, "uniqueidentifier")]
    [InlineData(ScalarKind.DateOnly, "date")]
    [InlineData(ScalarKind.TimeOnly, "time(7)")]
    [InlineData(ScalarKind.TimeSpan, "time(7)")]
    [InlineData(ScalarKind.DateTime, "datetime2(7)")]
    [InlineData(ScalarKind.DateTimeOffset, "datetimeoffset(7)")]
    public void Default_store_types_are_read_uncast(ScalarKind kind, string storeType)
    {
        Assert.Equal(storeType, Mapping.StoreType(kind, null, keyed: false));
        Assert.True(SqlServerSqlDialect.Instance.Reads(kind, storeType));
    }

    [Fact]
    public void Lengths()
    {
        Assert.Equal("nvarchar(4000)", Mapping.StoreType(ScalarKind.String, 4000, keyed: false));
        Assert.Equal("nvarchar(max)", Mapping.StoreType(ScalarKind.String, 4001, keyed: true));
        Assert.Equal("nvarchar(450)", Mapping.StoreType(ScalarKind.String, null, keyed: true));
        Assert.Equal("varbinary(8000)", Mapping.StoreType(ScalarKind.Bytes, 8000, keyed: false));
        Assert.Equal("varbinary(max)", Mapping.StoreType(ScalarKind.Bytes, 8001, keyed: false));
        Assert.Equal("varbinary(900)", Mapping.StoreType(ScalarKind.Bytes, null, keyed: true));
    }

    [Theory]
    [InlineData("NVARCHAR (20)", "nvarchar")]
    [InlineData("[varchar](max)", "varchar")]
    [InlineData("float(24)", "real")]
    [InlineData("float(25)", "float")]
    [InlineData("double precision", "float")]
    [InlineData("numeric(10, 2)", "decimal")]
    [InlineData("national character varying(5)", "nvarchar")]
    [InlineData("timestamp", "rowversion")]
    [InlineData("timestamp without time zone", "datetime2")]
    [InlineData("boolean", "bit")]
    [InlineData("integer", "int")]
    public void Normalized_names(string storeType, string expected) =>
        Assert.Equal(expected, SqlServerTypeNames.Normalize(storeType));

    [Fact]
    public void Date_time_kinds()
    {
        SqlServerSqlDialect dialect = SqlServerSqlDialect.Instance;
        Assert.Equal(DateTimeKind.Utc, dialect.DateTimeKindOf("datetime2(3)"));
        Assert.Equal(DateTimeKind.Unspecified, dialect.DateTimeKindOf("datetime"));
        Assert.Equal(DateTimeKind.Unspecified, dialect.DateTimeKindOf("smalldatetime"));
        Assert.Equal(DateTimeKind.Unspecified, dialect.DateTimeKindOf("date"));
        Assert.Equal(DateTimeKind.Unspecified, dialect.DateTimeKindOf("timestamp without time zone"));
    }

    [Theory]
    [InlineData("text", "varchar(max)")]
    [InlineData("NTEXT", "nvarchar(max)")]
    [InlineData("image", "varbinary(max)")]
    [InlineData("xml", "nvarchar(max)")]
    [InlineData("json", "nvarchar(max)")]
    [InlineData("sql_variant", "the type of the values it holds")]
    public void Types_the_driver_cannot_read_are_refused(string storeType, string instead) =>
        Assert.Contains(
            $"the SQL Server driver reads no {storeType.ToLowerInvariant()} column; map it as {instead}.",
            Failure(model => model.Entity<Row>().Property(r => r.Text).HasColumnType(storeType)),
            StringComparison.Ordinal
        );

    [Fact]
    public void Row_versions()
    {
        RuntimeModel server = Build(model => model.Entity<Row>().Property(r => r.Bytes).IsRowVersion().HasColumnName("Stamp"));
        RuntimeProperty stamp = Assert.Single(server.EntityTypes).RowVersion!;
        Assert.Equal(("Stamp", "rowversion", ScalarKind.Bytes), (stamp.Column, stamp.StoreType, stamp.Kind));
        Assert.False(stamp.IsClientBumped);
        Assert.False(stamp.IsSystemColumn);

        RuntimeModel counter = Build(model => model.Entity<Counted>().Property(r => r.Count).IsRowVersion());
        RuntimeProperty count = Assert.Single(counter.EntityTypes).RowVersion!;
        Assert.Equal(("Count", "bigint", ScalarKind.Int64), (count.Column, count.StoreType, count.Kind));
        Assert.True(count.IsClientBumped);

        string refused = Failure(model => model.Entity<Row>().Property(r => r.Number).IsRowVersion());
        Assert.Contains("a row version on SQL Server is a byte[]", refused, StringComparison.Ordinal);
        Assert.Contains("declare the property as byte[] or uint.", refused, StringComparison.Ordinal);

        Assert.Contains(
            "remove the call: the column is of type rowversion.",
            Failure(model => model.Entity<Row>().Property(r => r.Bytes).IsRowVersion().HasMaxLength(8)),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "the column Text is also mapped by property",
            Failure(model => model.Entity<Row>().Property(r => r.Bytes).IsRowVersion().HasColumnName("Text")),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Collation_names()
    {
        string refused = Failure(model => model.Entity<Row>().Property(r => r.Text).UseCollation("a b"));
        Assert.Contains("the collation 'a b' is not a SQL Server collation name", refused, StringComparison.Ordinal);
        Assert.Contains("such as Latin1_General_100_BIN2.", refused, StringComparison.Ordinal);
    }

    [Fact]
    public void Table_builders()
    {
        RuntimeEntityType Type(Action<ModelBuilder> configure) => Assert.Single(Build(configure).EntityTypes);
        RuntimeEntityType unnamed = Type(model => model.Entity<Row>().ToTable(t => t.HasTrigger("a").HasTrigger("a")));
        RuntimeEntityType named = Type(model => model.Entity<Row>().ToTable("Named", t => t.HasTrigger("a")));
        RuntimeEntityType plain = Type(model => model.Entity<Row>().ToTable("Plain", null));
        Assert.Equal(("Row", true), (unnamed.Table, unnamed.HasTriggers));
        Assert.Equal(("Named", true), (named.Table, named.HasTriggers));
        Assert.Equal(("Plain", null, false), (plain.Table, plain.Schema, plain.HasTriggers));
    }
}
