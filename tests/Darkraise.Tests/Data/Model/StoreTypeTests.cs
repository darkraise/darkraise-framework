using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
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
        Assert.Equal(storeType, PostgresStoreTypeMapping.Instance.StoreType(kind, null));

    [Fact]
    public void Postgres_lengths_and_unknown_kinds()
    {
        Assert.Equal("character varying(16)", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.String, 16));
        Assert.Equal("bytea", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.Bytes, 16));
        Assert.Equal("integer", PostgresStoreTypeMapping.Instance.StoreType(ScalarKind.Int32, 16));
        Assert.Equal(15, Enum.GetValues<ScalarKind>().Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => PostgresStoreTypeMapping.Instance.StoreType((ScalarKind)99, null));
    }
}
