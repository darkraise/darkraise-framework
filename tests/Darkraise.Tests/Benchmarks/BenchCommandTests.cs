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
        Assert.Equal($"png.decode{Environment.NewLine}png.encode{Environment.NewLine}", output);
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
    [InlineData(
        "run png.decode --warmup 0 --passes 1 --options {\"q\":1} <file>",
        "row png.decode takes no options: {\"q\":1}",
        true
    )]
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

    public static TheoryData<string> ListedIdsAndOneUnlisted()
    {
        var (_, output, _) = Run("list");
        var data = new TheoryData<string>();
        foreach (string id in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            data.Add(id.TrimEnd('\r'));
        data.Add("png.unlisted");
        return data;
    }

    [Theory]
    [MemberData(nameof(ListedIdsAndOneUnlisted))]
    public void Run_EveryListedId_RoutesToItsOwnRow(string id)
    {
        Dictionary<string, string> operations = RowOperations();

        var (exit, output, error) = Run("run", id, "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        if (!operations.TryGetValue(id, out string? operation))
        {
            Assert.Equal(2, exit);
            Assert.Equal("unknown row " + id, error.TrimEnd());
            return;
        }

        Assert.True(exit == 0, error);
        using JsonDocument document = SingleObject(output);
        Assert.Equal(id, document.RootElement.GetProperty("row").GetString());
        JsonValueKind bytesOut = document.RootElement.GetProperty("bytesOut").ValueKind;
        Assert.Equal(operation == "decode", bytesOut == JsonValueKind.Null);
    }

    [Fact]
    public void List_names_exactly_the_rows_json_ids()
    {
        var (_, output, _) = Run("list");

        string[] listed = [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
        Assert.Equal(RowOperations().Keys.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("{\"a\":1}")]
    [InlineData("{")]
    [InlineData("{ }")]
    [InlineData("[]")]
    public void Run_OptionsOtherThanEmptyObject_AreRefused(string options)
    {
        var (exit, output, error) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", options, _file);

        Assert.NotEqual(0, exit);
        Assert.Equal("", output);
        Assert.Equal("row png.decode takes no options: " + options, error.TrimEnd());
    }

    [Fact]
    public void Run_EmptyObjectOptions_Runs()
    {
        var (exit, _, error) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        Assert.True(exit == 0, error);
    }

    [Theory]
    [InlineData("--passes", "1", "2")]
    [InlineData("--warmup", "0", "0")]
    [InlineData("--options", "{}", "{}")]
    public void Run_RepeatedOption_IsRefused(string name, string first, string second)
    {
        var (exit, _, error) = Run(Repeat(name, first, second));

        Assert.Equal(2, exit);
        Assert.Equal("repeated option " + name, error.TrimEnd());
    }

    [Fact]
    public void Run_Failure_NamesTheExceptionType()
    {
        string corrupt = Path.Combine(Path.GetTempPath(), $"darkraise-bench-corrupt-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(corrupt, [.. File.ReadAllBytes(_file).Take(40)]);
        try
        {
            var (exit, output, error) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", corrupt);

            Assert.Equal(1, exit);
            Assert.Equal("", output);
            Assert.Matches(@"^[A-Z][A-Za-z0-9]*Exception: \S", error);
        }
        finally
        {
            File.Delete(corrupt);
        }
    }

    [Theory]
    [InlineData("run png.decode --warmup 0 --passes 1 --options", "usage: darkraise-bench")]
    [InlineData("run png.decode --warmup 0 --options {} <file>", "usage: darkraise-bench")]
    [InlineData("run png.decode --passes 1 --options {} <file>", "usage: darkraise-bench")]
    [InlineData("run", "usage: darkraise-bench")]
    [InlineData("run png.decode --warmup 0 --passes x --options {} <file>", "--passes is not an integer: x")]
    [InlineData("run png.decode --warmup 1.5 --passes 1 --options {} <file>", "--warmup is not an integer: 1.5")]
    public void Run_ErrorInputs_ExitNonZero(string arguments, string message)
    {
        string[] args = [.. arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(a => a == "<file>" ? _file : a)];

        var (exit, _, error) = Run(args);

        Assert.Equal(2, exit);
        if (message.StartsWith("usage:", StringComparison.Ordinal))
        {
            Assert.StartsWith(message, error, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(message, error.TrimEnd());
        }
    }

    private string[] Repeat(string name, string first, string second)
    {
        List<string> args = ["run", "png.decode"];
        foreach ((string option, string value) in new[] { ("--warmup", "0"), ("--passes", "1"), ("--options", "{}") })
        {
            if (option == name)
            {
                args.AddRange([option, first, option, second]);
            }
            else
            {
                args.AddRange([option, value]);
            }
        }

        args.Add(_file);
        return [.. args];
    }

    private static Dictionary<string, string> RowOperations()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        using JsonDocument rows = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json"))
        );
        return rows
            .RootElement.GetProperty("rows")
            .EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetString()!, row => row.GetProperty("operation").GetString()!);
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
