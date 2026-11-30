using System.Globalization;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Benchmarks;

public sealed class BenchCommandTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}.png");

    public BenchCommandTests()
    {
        using var buffer = PixelBuffer.Allocate(4, 3, PixelFormat.Rgba8);
        for (int y = 0; y < 3; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)((y * 40) + (i * 7));
        }

        using var stream = File.Create(_file);
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());
    }

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void List_prints_the_row_ids()
    {
        var (exit, output, _) = Run("list");

        Assert.Equal(0, exit);
        string[] ids =
        [
            "png.decode",
            "png.encode",
            "data.postgres.driver.bykey",
            "data.postgres.driver.list",
            "data.postgres.driver.insert",
        ];
        Assert.Equal(string.Concat(ids.Select(id => id + Environment.NewLine)), output);
    }

    [Fact]
    public void Run_decode_prints_one_json_object()
    {
        var (exit, output, error) = Run("run", "png.decode", "--warmup", "0", "--passes", "2", "--options", "{}", _file);

        Assert.True(exit == 0, error);
        using JsonDocument document = SingleObject(output);
        JsonElement root = document.RootElement;
        string[] keys = ["row", "side", "passesMs", "checksum", "bytesOut", "runtime", "aot", "simd"];
        Assert.Equal(keys, root.EnumerateObject().Select(property => property.Name));
        Assert.Equal("png.decode", root.GetProperty("row").GetString());
        Assert.Equal("managed", root.GetProperty("side").GetString());
        double[] passes = [.. root.GetProperty("passesMs").EnumerateArray().Select(value => value.GetDouble())];
        Assert.Equal(2, passes.Length);
        Assert.All(passes, time => Assert.True(time > 0, $"pass took {time} ms"));
        string checksum = root.GetProperty("checksum").GetString()!;
        Assert.Matches("^[0-9a-f]{16}$", checksum);
        Assert.Equal(PngDecodeRow.Run(CodecRegistry.CreateDefault(), [File.ReadAllBytes(_file)], 0, 1).Checksum, checksum);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("bytesOut").ValueKind);
        Assert.StartsWith(".NET ", root.GetProperty("runtime").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.False, root.GetProperty("aot").ValueKind);
        JsonElement simd = root.GetProperty("simd");
        Assert.True(simd.GetProperty("vector128").ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.True(simd.GetProperty("vector256").ValueKind is JsonValueKind.True or JsonValueKind.False);
    }

    [Fact]
    public void Run_encode_reports_bytes_out_per_input()
    {
        var (exit, output, error) = Run("run", "png.encode", "--warmup", "0", "--passes", "2", "--options", "{}", _file, _file);

        Assert.True(exit == 0, error);
        using JsonDocument document = SingleObject(output);
        JsonElement root = document.RootElement;
        Assert.Equal("png.encode", root.GetProperty("row").GetString());
        Assert.Equal(2, root.GetProperty("passesMs").GetArrayLength());
        long[] bytesOut = [.. root.GetProperty("bytesOut").EnumerateArray().Select(value => value.GetInt64())];
        Assert.Equal(2, bytesOut.Length);
        Assert.All(bytesOut, size => Assert.True(size > 0));
    }

    [Theory]
    [InlineData("run png.nope --warmup 0 --passes 1 --options {} <file>", "unknown row png.nope", true)]
    [InlineData("run png.decode --warmup 0 --passes 1 --options {\"q\":1} <file>", "row png.decode takes no options", true)]
    [InlineData("run png.decode --warmup 0 --passes 0 --options {} <file>", "--passes must be at least 1", true)]
    [InlineData("run png.decode --warmup -1 --passes 1 --options {} <file>", "--warmup must be at least 0", true)]
    [InlineData("run png.decode --warmup 0 --passes 1 --options {} --bogus <file>", "unknown option --bogus", true)]
    [InlineData("run png.decode --warmup 0 --passes 1 --options {}", "no input files", true)]
    [InlineData("", "usage: darkraise-bench", false)]
    public void Bad_arguments_exit_two(string arguments, string message, bool exact)
    {
        string[] args = [.. arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(a => a == "<file>" ? _file : a)];

        var (exit, _, error) = Run(args);

        Assert.Equal(2, exit);
        if (exact)
            Assert.Equal(message, error.TrimEnd());
        else
            Assert.StartsWith(message, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_file_exits_one_naming_it()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"darkraise-bench-missing-{Guid.NewGuid():N}.png");

        var (exit, _, error) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", missing);

        Assert.Equal(1, exit);
        Assert.Contains(missing, error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_registered_third_row_runs_its_own_runner()
    {
        var calls = new List<string>();
        var (exit, output, error) = RunWith(
            ThreeRows(
                calls,
                (inputs, options, warmup, passes) =>
                {
                    calls.Add($"third {inputs.Count} {options} {warmup} {passes}");
                    return new RowResult([1.0], "0000000000000000", null);
                }
            ),
            "run",
            "test.third",
            "--warmup",
            "0",
            "--passes",
            "1",
            "--options",
            "{}",
            _file
        );

        Assert.Equal(0, exit);
        Assert.Equal("", error);
        Assert.Equal(["third 1 {} 0 1"], calls);
        using JsonDocument json = SingleObject(output);
        Assert.Equal("test.third", json.RootElement.GetProperty("row").GetString());
    }

    [Fact]
    public void An_async_row_writes_through_the_given_output_and_reports_allocations()
    {
        BenchRow row = new(
            "test.async",
            async (inputs, options, warmup, passes, output) =>
            {
                await Task.Yield();
                await output.WriteLineAsync("first-row");
                return new RowResult([], "00000000000000aa", null, AllocBytesPerOp: 12.5);
            },
            TakesOptions: true
        );

        var (exit, output, error) = RunWith(
            [row],
            "run",
            "test.async",
            "--warmup",
            "0",
            "--passes",
            "1",
            "--options",
            "{}",
            _file
        );

        Assert.Equal(0, exit);
        Assert.Equal("", error);
        string[] lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("first-row", lines[0]);
        using JsonDocument json = JsonDocument.Parse(lines[1]);
        Assert.Equal(12.5, json.RootElement.GetProperty("allocBytesPerOp").GetDouble());
        Assert.Equal(0, json.RootElement.GetProperty("passesMs").GetArrayLength());
    }

    [Fact]
    public void A_row_without_allocations_prints_no_allocation_key()
    {
        var (exit, output, _) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        Assert.Equal(0, exit);
        using JsonDocument json = SingleObject(output);
        Assert.False(json.RootElement.TryGetProperty("allocBytesPerOp", out _));
    }

    [Fact]
    public void Unknown_row_exits_2()
    {
        var calls = new List<string>();
        IReadOnlyList<BenchRow> rows = ThreeRows(calls, (_, _, _, _) => throw new InvalidOperationException("ran"));

        var (exit, output, error) = RunWith(rows, "run", "nope", "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        Assert.Equal(2, exit);
        Assert.Equal("", output);
        Assert.Equal("unknown row nope" + Environment.NewLine, error);
        Assert.Empty(calls);
        var (listExit, list, _) = RunWith(rows, "list");
        Assert.Equal(0, listExit);
        Assert.Equal(string.Concat(rows.Select(r => r.Id + Environment.NewLine)), list);
        Assert.Equal(["png.decode", "png.encode", "test.third"], rows.Select(r => r.Id));
    }

    private static IReadOnlyList<BenchRow> ThreeRows(List<string> calls, RowRunner third) =>
        [
            new BenchRow("png.decode", (_, _, _, _) => Record(calls, "decode"), TakesOptions: false),
            new BenchRow("png.encode", (_, _, _, _) => Record(calls, "encode"), TakesOptions: false),
            new BenchRow("test.third", third, TakesOptions: true),
        ];

    private static RowResult Record(List<string> calls, string name)
    {
        calls.Add(name);
        return new RowResult([1.0], "0000000000000000", null);
    }

    private static (int Exit, string Output, string Error) RunWith(IReadOnlyList<BenchRow> rows, params string[] args)
    {
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        int exit = BenchCommand.Run(args, stdout, stderr, rows);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static (int Exit, string Output, string Error) Run(params string[] args)
    {
        using var stdout = new StringWriter(CultureInfo.InvariantCulture);
        using var stderr = new StringWriter(CultureInfo.InvariantCulture);
        int exit = BenchCommand.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static JsonDocument SingleObject(string output)
    {
        string line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('\r');
        JsonDocument document = JsonDocument.Parse(line);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        return document;
    }
}
