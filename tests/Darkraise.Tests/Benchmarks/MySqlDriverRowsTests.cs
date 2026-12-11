using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Tests.Benchmarks;

public sealed class MySqlDriverRowsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-bench-connection-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Runners_are_registered_and_rows_lose_managed()
    {
        string[] ids = ["data.mysql.driver.bykey", "data.mysql.driver.list", "data.mysql.driver.insert"];
        foreach (string id in ids)
        {
            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == id);
            Assert.True(row.TakesOptions, id);
            Assert.NotNull(row.RunAsync);
        }

        using JsonDocument table = JsonDocument.Parse(File.ReadAllText(RowsJson()));
        JsonElement[] rows = [.. table.RootElement.GetProperty("rows").EnumerateArray()];
        foreach (string id in ids)
        {
            JsonElement row = Assert.Single(rows, r => r.GetProperty("id").GetString() == id);
            Assert.False(row.TryGetProperty("managed", out _), id);
        }
    }

    [Fact]
    public void Connection_file_maps_to_options()
    {
        MySqlSourceOptions options = MySqlDriverRows.Options(Encoding.UTF8.GetBytes(Connection("off")));

        Assert.Equal("h", options.Server);
        Assert.Equal(3307, options.Port);
        Assert.Equal("u", options.UserId);
        Assert.Equal("p", options.Password);
        Assert.Equal("d", options.Database);
        Assert.Equal(MySqlSslMode.None, options.SslMode);
        Assert.True(options.AllowPublicKeyRetrieval);

        File.WriteAllText(_file, Connection("on"));
        var stderr = new StringWriter();
        int exit = BenchCommand.Run(
            ["run", "data.mysql.driver.bykey", "--warmup", "0", "--passes", "1", "--options", "{\"lookups\":1}", _file],
            new StringWriter(),
            stderr
        );
        Assert.Equal(2, exit);
        Assert.Contains("tls", stderr.ToString(), StringComparison.Ordinal);
    }

    private static string Connection(string tls) =>
        "{\"id\":\"mysql-8.4\",\"provider\":\"mysql\",\"host\":\"h\",\"port\":3307,\"user\":\"u\",\"password\":\"p\",\"database\":\"d\",\"tls\":\""
        + tls
        + "\"}";

    private static string RowsJson()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json");
    }
}
