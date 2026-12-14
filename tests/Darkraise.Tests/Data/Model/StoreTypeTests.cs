using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class StoreTypeTests
{
    [Theory]
    [InlineData(ScalarKind.Boolean, "boolean")]
    [InlineData(ScalarKind.Int16, "smallint")]
    [InlineData(ScalarKind.Int32, "integer")]
    [InlineData(ScalarKind.Int64, "bigint")]
    [InlineData(ScalarKind.Single, "real")]
    [InlineData(ScalarKind.Double, "double precision")]
    [InlineData(ScalarKind.Decimal, "numeric")]
    [InlineData(ScalarKind.String, "text")]
    [InlineData(ScalarKind.Bytes, "bytea")]
    [InlineData(ScalarKind.Guid, "uuid")]
    [InlineData(ScalarKind.DateOnly, "date")]
    [InlineData(ScalarKind.TimeOnly, "time without time zone")]
    [InlineData(ScalarKind.DateTime, "timestamp with time zone")]
    [InlineData(ScalarKind.DateTimeOffset, "timestamp with time zone")]
    [InlineData(ScalarKind.TimeSpan, "interval")]
    public void Postgres_defaults(ScalarKind kind, string storeType) =>
        Assert.Equal(storeType, PostgresStoreTypeMapping.Instance.StoreType(kind, null, keyed: false));

    [Fact]
    public void Postgres_lengths_and_unknown_kinds()
    {
        Assert.Equal("character varying(16)", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.String, 16, keyed: false));
        Assert.Equal("bytea", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.Bytes, 16, keyed: false));
        Assert.Equal("integer", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.Int32, 16, keyed: false));
        Assert.Equal(15, Enum.GetValues<ScalarKind>().Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => PostgresStoreTypeMapping.Instance.StoreType((ScalarKind)99, null, keyed: false));
    }

    [Fact]
    public void Row_version_is_a_uint_on_xmin()
    {
        PostgresStoreTypeMapping mapping = PostgresStoreTypeMapping.Instance;
        Assert.True(mapping.TryRowVersion(typeof(uint), out RowVersionColumn column));
        Assert.Equal(new RowVersionColumn("xmin", "xid", ScalarKind.Int64), column);
        Assert.False(mapping.TryRowVersion(typeof(byte[]), out _));
        Assert.False(mapping.TryRowVersion(typeof(long), out _));
        Assert.False(mapping.TryRowVersion(typeof(uint?), out _));
        Assert.Equal("a row version on PostgreSQL is a uint mapped to the system column xmin.", mapping.RowVersionRequirement);
    }

    [Fact]
    public void Tokens_need_an_equality_operator()
    {
        PostgresStoreTypeMapping mapping = PostgresStoreTypeMapping.Instance;
        Assert.False(mapping.ComparesForEquality("json", out string alternative));
        Assert.Equal("jsonb", alternative);
        Assert.False(mapping.ComparesForEquality("XML", out alternative));
        Assert.Equal("text", alternative);
        foreach (string storeType in new[] { "jsonb", "text", "integer", "xid" })
            Assert.True(mapping.ComparesForEquality(storeType, out _), storeType);
    }
}
