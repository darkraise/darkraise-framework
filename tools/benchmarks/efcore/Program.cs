using System.Globalization;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks.Data;

namespace EfCoreBench;

internal static class Program
{
    private const string Usage =
        "usage: efcore-bench <operation> --warmup <w> --passes <p> --options <json> <connection.json> | seed <connection.json>";

    // The probe sets this (spec 3.11): the reference warms for at least this long, the NativeAOT side does not tier.
    public const int WarmupFloorMs = 3000;

    private static readonly string[] Operations =
    [
        "orm.coldstart",
        "orm.bykey",
        "orm.list",
        "orm.list-tracked",
        "orm.page",
        "orm.projection",
        "orm.insert",
        "driver.bykey",
        "driver.list",
        "driver.insert",
    ];

    public static async Task<int> Main(string[] args)
    {
        switch (args)
        {
            case ["seed", string file]:
            {
                int read = ReadConnection(file, Console.Error, out Connection? connection);
                if (read != 0)
                    return read;
                try
                {
                    string version = await Seeder.SeedAsync(connection!).ConfigureAwait(false);
                    Console.Out.WriteLine(Json(json => json.WriteString("serverVersion", version)));
                    return 0;
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    await Console.Error.WriteLineAsync(e.ToString()).ConfigureAwait(false);
                    return 1;
                }
            }
            case [string operation, .. var rest] when Operations.Contains(operation):
                return await RunAsync(operation, rest).ConfigureAwait(false);
            default:
                await Console.Error.WriteLineAsync(Usage).ConfigureAwait(false);
                return 2;
        }
    }

    private static async Task<int> RunAsync(string operation, string[] rest)
    {
        if (
            rest is not ["--warmup", string w, "--passes", string p, "--options", string options, string file]
            || !int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out int warmup)
            || !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int passes)
            || passes < 1
        )
        {
            await Console.Error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        int read = ReadConnection(file, Console.Error, out Connection? connection);
        if (read != 0)
            return read;
        string expected;
        try
        {
            expected = RowChecksum.Expected(operation, options);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            await Console.Error.WriteLineAsync("bad options " + options + ": " + e.Message).ConfigureAwait(false);
            return 2;
        }

        RowOutcome outcome;
        try
        {
            var context = new RowContext(connection!, options, expected, warmup, passes);
            outcome = operation.StartsWith("driver.", StringComparison.Ordinal)
                ? await DriverRows.RunAsync(operation, context).ConfigureAwait(false)
                : await OrmRows.RunAsync(operation, context).ConfigureAwait(false);
        }
        catch (ChecksumMismatchException e)
        {
            await Console.Error.WriteLineAsync(e.Message).ConfigureAwait(false);
            return 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await Console.Error.WriteLineAsync(e.ToString()).ConfigureAwait(false);
            return 1;
        }

        Console.Out.WriteLine(Result("data." + connection!.Provider + "." + operation, outcome));
        return 0;
    }

    internal static int ReadConnection(string path, TextWriter stderr, out Connection? connection)
    {
        connection = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            string provider = root.GetProperty("provider").GetString() ?? "";
            if (provider == "sqlite")
            {
                connection = new Connection(provider, null, 0, null, null, null, root.GetProperty("path").GetString());
                return 0;
            }

            if (provider is not ("postgres" or "mysql" or "sqlserver"))
            {
                stderr.WriteLine("unknown provider " + provider);
                return 2;
            }

            string tls = root.GetProperty("tls").GetString() ?? "";
            if (tls != "off")
            {
                stderr.WriteLine("tls " + tls + " is not supported: the reference runs with tls off");
                return 2;
            }

            connection = new Connection(
                provider,
                root.GetProperty("host").GetString(),
                root.GetProperty("port").GetInt32(),
                root.GetProperty("user").GetString(),
                root.GetProperty("password").GetString(),
                root.GetProperty("database").GetString(),
                null
            );
            return 0;
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            stderr.WriteLine("bad connection file " + path + ": " + e.Message);
            return 2;
        }
    }

    private static string Result(string row, RowOutcome outcome) =>
        Json(json =>
        {
            json.WriteString("row", row);
            json.WriteString("side", "native");
            json.WriteStartArray("passesMs");
            foreach (double pass in outcome.PassesMs)
                json.WriteNumberValue(pass);
            json.WriteEndArray();
            json.WriteString("checksum", outcome.Checksum);
            json.WriteNull("bytesOut");
            json.WriteString("runtime", RuntimeInformation.FrameworkDescription);
            json.WriteBoolean("aot", !RuntimeFeature.IsDynamicCodeSupported);
            json.WriteStartObject("simd");
            json.WriteBoolean("vector128", Vector128.IsHardwareAccelerated);
            json.WriteBoolean("vector256", Vector256.IsHardwareAccelerated);
            json.WriteEndObject();
            if (outcome.AllocBytesPerOp is double alloc)
                json.WriteNumber("allocBytesPerOp", alloc);
            else
                json.WriteNull("allocBytesPerOp");
            json.WriteStartObject("versions");
            json.WriteStartObject("packages");
            foreach ((string name, string version) in PackageVersions())
                json.WriteString(name, version);
            json.WriteEndObject();
            json.WriteStartObject("build");
            json.WriteString("configuration", "Release");
            json.WriteBoolean("readyToRun", false);
            json.WriteBoolean("trimmed", false);
            json.WriteBoolean("serverGc", GCSettings.IsServerGC);
            json.WriteString("tieredCompilation", "default");
            json.WriteString("tieredPgo", "default");
            json.WriteBoolean("invariantGlobalization", false);
            json.WriteEndObject();
            json.WriteNumber("warmupFloorMs", WarmupFloorMs);
            json.WriteEndObject();
        });

    private static IEnumerable<(string Name, string Version)> PackageVersions()
    {
        Assembly[] assemblies =
        [
            typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly,
            typeof(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder).Assembly,
            typeof(MySql.EntityFrameworkCore.Infrastructure.MySQLDbContextOptionsBuilder).Assembly,
            typeof(Microsoft.EntityFrameworkCore.Infrastructure.SqlServerDbContextOptionsBuilder).Assembly,
            typeof(Microsoft.EntityFrameworkCore.Infrastructure.SqliteDbContextOptionsBuilder).Assembly,
            typeof(Npgsql.NpgsqlConnection).Assembly,
            typeof(MySql.Data.MySqlClient.MySqlConnection).Assembly,
            typeof(Microsoft.Data.SqlClient.SqlConnection).Assembly,
            typeof(Microsoft.Data.Sqlite.SqliteConnection).Assembly,
        ];
        foreach (Assembly assembly in assemblies)
        {
            string version =
                assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString()
                ?? "unknown";
            yield return (assembly.GetName().Name ?? "unknown", version);
        }
    }

    internal static string Json(Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            body(json);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}

internal sealed record Connection(
    string Provider,
    string? Host,
    int Port,
    string? User,
    string? Password,
    string? Database,
    string? Path
);

internal sealed record RowContext(Connection Connection, string Options, string Expected, int Warmup, int Passes)
{
    public int Option(string name)
    {
        using JsonDocument document = JsonDocument.Parse(Options);
        return document.RootElement.GetProperty(name).GetInt32();
    }
}

internal sealed record RowOutcome(double[] PassesMs, string Checksum, double? AllocBytesPerOp);

internal sealed class ChecksumMismatchException(string expected, string actual)
    : Exception("checksum differs from the dataset: expected " + expected + ", got " + actual);
