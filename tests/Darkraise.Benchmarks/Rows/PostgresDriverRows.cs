using System.Globalization;
using System.Text.Json;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Benchmarks;

// The PostgreSQL driver rows (DriverRows), with SSL Mode=Disable and $n placeholders.
internal static class PostgresDriverRows
{
    public const string ByKeyId = "data.postgres.driver.bykey";
    public const string ListId = "data.postgres.driver.list";
    public const string InsertId = "data.postgres.driver.insert";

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
    public static PostgresSourceOptions Options(byte[] connectionFile)
    {
        using JsonDocument document = DriverRows.Parse(connectionFile);
        JsonElement root = DriverRows.Connection(document, "postgres");
        return new PostgresSourceOptions
        {
            Host = root.GetProperty("host").GetString(),
            Port = root.GetProperty("port").GetInt32(),
            Username = root.GetProperty("user").GetString(),
            Password = root.GetProperty("password").GetString(),
            Database = root.GetProperty("database").GetString(),
            SslMode = PostgresSslMode.Disable,
        };
    }

    private static DatabaseSource Source(byte[] connectionFile) => new PostgresSource(Options(connectionFile));

    private static string Placeholder(int position) => "$" + position.ToString(CultureInfo.InvariantCulture);
}
