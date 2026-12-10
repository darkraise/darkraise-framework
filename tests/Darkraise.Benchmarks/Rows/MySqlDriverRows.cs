using System.Text.Json;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Benchmarks;

// The MySQL driver rows (DriverRows), connecting as the reference does (tools/benchmarks/efcore/BenchContext.cs):
// SslMode=None with AllowPublicKeyRetrieval, ? placeholders.
internal static class MySqlDriverRows
{
    public const string ByKeyId = "data.mysql.driver.bykey";
    public const string ListId = "data.mysql.driver.list";
    public const string InsertId = "data.mysql.driver.insert";

    public static Task<RowResult> ByKeyAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => DriverRows.ByKeyAsync(inputs, options, warmup, passes, Source, Placeholder);

    public static Task<RowResult> ListAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => DriverRows.ListAsync(inputs, options, warmup, passes, Source, Placeholder);

    public static Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => DriverRows.InsertAsync(inputs, options, warmup, passes, Source, Placeholder);

    // The connection file run.py writes (benchmark README, Connection file).
    public static MySqlSourceOptions Options(byte[] connectionFile)
    {
        using JsonDocument document = DriverRows.Parse(connectionFile);
        JsonElement root = DriverRows.Connection(document, "mysql");
        return new MySqlSourceOptions
        {
            Server = root.GetProperty("host").GetString(),
            Port = root.GetProperty("port").GetInt32(),
            UserId = root.GetProperty("user").GetString(),
            Password = root.GetProperty("password").GetString(),
            Database = root.GetProperty("database").GetString(),
            SslMode = MySqlSslMode.None,
            AllowPublicKeyRetrieval = true,
        };
    }

    private static DatabaseSource Source(byte[] connectionFile) => new MySqlSource(Options(connectionFile));

    private static string Placeholder(int position) => "?";
}
