using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Benchmarks;

public sealed class PostgresDriverRowsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-bench-connection-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Runners_are_registered_and_rows_lose_managed()
    {
        string[] ids = ["data.postgres.driver.bykey", "data.postgres.driver.list"];
        foreach (string id in ids)
        {
            BenchRow row = Assert.Single(BenchCommand.DefaultRows, r => r.Id == id);
            Assert.True(row.TakesOptions, id);
            Assert.NotNull(row.RunAsync);
        }

        var stdout = new StringWriter();
        Assert.Equal(0, BenchCommand.Run(["list"], stdout, new StringWriter()));
        string[] listed = stdout
            .ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .ToArray();
        Assert.Contains(ids[0], listed);
        Assert.Contains(ids[1], listed);
        Assert.DoesNotContain("data.postgres.driver.insert", listed);

        using JsonDocument table = JsonDocument.Parse(File.ReadAllText(RowsJson()));
        JsonElement[] rows = [.. table.RootElement.GetProperty("rows").EnumerateArray()];
        foreach (string id in ids)
        {
            JsonElement row = Assert.Single(rows, r => r.GetProperty("id").GetString() == id);
            Assert.False(row.TryGetProperty("managed", out _), id);
        }

        JsonElement insert = Assert.Single(rows, r => r.GetProperty("id").GetString() == "data.postgres.driver.insert");
        Assert.Equal("pending", insert.GetProperty("managed").GetString());
    }

    [Fact]
    public void Connection_file_maps_to_disable()
    {
        PostgresSourceOptions options = PostgresDriverRows.Options(Encoding.UTF8.GetBytes(Connection("off")));

        Assert.Equal(PostgresSslMode.Disable, options.SslMode);
        Assert.Equal(5555, options.Port);
        Assert.Equal("127.0.0.1", options.Host);
        Assert.Equal("u", options.Username);
        Assert.Equal("p", options.Password);
        Assert.Equal("d", options.Database);

        File.WriteAllText(_file, Connection("on"));
        var stderr = new StringWriter();
        int exit = BenchCommand.Run(
            ["run", "data.postgres.driver.bykey", "--warmup", "0", "--passes", "1", "--options", "{\"lookups\":1}", _file],
            new StringWriter(),
            stderr
        );
        Assert.Equal(2, exit);
        Assert.Contains("tls", stderr.ToString(), StringComparison.Ordinal);
    }

    private static string Connection(string tls) =>
        "{\"id\":\"postgres-18\",\"provider\":\"postgres\",\"host\":\"127.0.0.1\",\"port\":5555,\"user\":\"u\",\"password\":\"p\",\"database\":\"d\",\"tls\":\""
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
