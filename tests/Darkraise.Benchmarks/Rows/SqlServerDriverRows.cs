using System.Globalization;
using System.Text.Json;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Benchmarks;

// The SQL Server driver rows (DriverRows), connecting as the reference does (tools/benchmarks/efcore/BenchContext.cs):
// Encrypt=Optional, with the server's certificate trusted because the rows measure the data path; @p0 placeholders and
// the reference's TOP (n) list query.
internal static class SqlServerDriverRows
{
    public const string ByKeyId = "data.sqlserver.driver.bykey";
    public const string ListId = "data.sqlserver.driver.list";
    public const string InsertId = "data.sqlserver.driver.insert";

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
    ) => DriverRows.ListAsync(inputs, options, warmup, passes, Source, Placeholder, top: true);

    public static Task<RowResult> InsertAsync(
        IReadOnlyList<byte[]> inputs,
        string options,
        int warmup,
        int passes,
        TextWriter stdout
    ) => DriverRows.InsertAsync(inputs, options, warmup, passes, Source, Placeholder);

    // The connection file run.py writes (benchmark README, Connection file).
    public static SqlServerSourceOptions Options(byte[] connectionFile)
    {
        using JsonDocument document = DriverRows.Parse(connectionFile);
        JsonElement root = DriverRows.Connection(document, "sqlserver");
        return new SqlServerSourceOptions
        {
            DataSource =
                root.GetProperty("host").GetString()
                + ","
                + root.GetProperty("port").GetInt32().ToString(CultureInfo.InvariantCulture),
            UserId = root.GetProperty("user").GetString(),
            Password = root.GetProperty("password").GetString(),
            InitialCatalog = root.GetProperty("database").GetString(),
            Encrypt = SqlServerEncrypt.Optional,
            TrustServerCertificate = true,
        };
    }

    private static DatabaseSource Source(byte[] connectionFile) => new SqlServerSource(Options(connectionFile));

    private static string Placeholder(int position) => "@p" + (position - 1).ToString(CultureInfo.InvariantCulture);
}
