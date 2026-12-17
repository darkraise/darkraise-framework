using Darkraise.Data.Providers.SqlServer;

namespace Darkraise.Tests.Data.Sql;

public sealed class SqlServerVersionTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    public void Tested_versions_pass(int major) => SqlServerProvider.CheckVersion(major, 0);

    [Theory]
    [InlineData(13, "13.0 (SQL Server 2016)")]
    [InlineData(15, "15.0 (SQL Server 2019)")]
    public void Older_versions_are_refused(int major, string named)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            SqlServerProvider.CheckVersion(major, 0)
        );
        Assert.Contains(named, error.Message, StringComparison.Ordinal);
        Assert.Contains("UseSqlServer needs version 16 (SQL Server 2022)", error.Message, StringComparison.Ordinal);
    }
}
