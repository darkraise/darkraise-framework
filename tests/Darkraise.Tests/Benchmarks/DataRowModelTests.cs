using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;
using Darkraise.Data;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Metadata;

namespace Darkraise.Tests.Benchmarks;

public sealed class DataRowModelTests
{
    [Fact]
    public async Task The_array_column_holds_64_KiB_on_every_server()
    {
        await using var postgres = new PostgresSource("Host=offline.invalid;Database=offline;Username=u");
        await using var mySql = new MySqlSource("Server=offline.invalid;Database=offline;User ID=u");
        await using var sqlServer = new SqlServerSource("Server=offline.invalid;Database=offline;User ID=u;Password=p");

        Assert.Equal("bytea", ContentType(new DbContextOptionsBuilder<BenchBlobContext>().UsePostgres(postgres), "postgres"));
        Assert.Equal("mediumblob", ContentType(new DbContextOptionsBuilder<BenchBlobContext>().UseMySql(mySql), "mysql"));
        Assert.Equal(
            "varbinary(max)",
            ContentType(new DbContextOptionsBuilder<BenchBlobContext>().UseSqlServer(sqlServer), "sqlserver")
        );
    }

    private static string ContentType(DbContextOptionsBuilder<BenchBlobContext> options, string provider)
    {
        using var context = new BenchBlobContext(options.Options, provider);
        RuntimeEntityType blobs = context.GetModel().FindEntityType(typeof(BenchBlob))!;
        return Assert.Single(blobs.Properties, property => property.Name == nameof(BenchBlob.Content)).StoreType;
    }
}
