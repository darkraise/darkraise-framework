using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Benchmarks;

public sealed class BenchCommandTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}.png");

    // A sequential and a progressive JPEG: each JPEG row reads the one of its frame type.
    private readonly string[] _jpegFiles =
    [
        Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}.jpg"),
        Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}-progressive.jpg"),
    ];

    // A lossy, a lossless, a lossy-with-alpha still and an animation: each WebP row reads the one of its kind.
    private readonly string[] _webpFiles =
    [
        .. Enumerable.Range(0, 4).Select(k => Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}-{k}.webp")),
    ];

    // A BMP, a TGA, a PPM and a QOI of one image: each simple-format row reads the one of its format.
    private readonly string[] _simpleFiles =
    [
        .. new[] { "bmp", "tga", "ppm", "qoi" }.Select(extension =>
            Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}.{extension}")
        ),
    ];

    // Written only by the test that reads them: a CR3, a RAF and a NEF, of which each raw row reads its own.
    private readonly string[] _rawFiles =
    [
        .. new[] { "cr3", "raf", "nef" }.Select(extension =>
            Path.Combine(Path.GetTempPath(), $"darkraise-bench-{Guid.NewGuid():N}.{extension}")
        ),
    ];

    public BenchCommandTests()
    {
        using var buffer = PixelBuffer.Allocate(4, 3, PixelFormat.Rgba8);
        for (int y = 0; y < 3; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)((y * 40) + (i * 7));
        }

        using (var stream = File.Create(_file))
            CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());
        for (int i = 0; i < _jpegFiles.Length; i++)
        {
            using var stream = File.Create(_jpegFiles[i]);
            CodecRegistry
                .CreateDefault()
                .Encode("jpeg", [new EncodeFrame(buffer)], stream, new JpegEncoderOptions { Progressive = i == 1 });
        }

        using var opaque = PixelBuffer.Allocate(4, 3, PixelFormat.Rgba8);
        using var translucent = PixelBuffer.Allocate(4, 3, PixelFormat.Rgba8);
        for (int y = 0; y < 3; y++)
        {
            buffer.GetRow(0, y)[..16].CopyTo(opaque.GetRow(0, y));
            for (int x = 3; x < 16; x += 4)
                opaque.GetRow(0, y)[x] = 255;
            opaque.GetRow(0, y)[..16].CopyTo(translucent.GetRow(0, y));
        }
        translucent.GetRow(0, 1)[7] = 0;
        for (int k = 0; k < _webpFiles.Length; k++)
        {
            using var stream = File.Create(_webpFiles[k]);
            List<EncodeFrame> frames = k switch
            {
                2 => [new EncodeFrame(translucent)],
                3 =>
                [
                    new EncodeFrame(opaque, TimeSpan.FromMilliseconds(100)),
                    new EncodeFrame(translucent, TimeSpan.FromMilliseconds(100)),
                ],
                _ => [new EncodeFrame(opaque)],
            };
            new WebPCodec().Encode(frames, stream, new WebPEncoderOptions { Lossless = k == 1 }, CancellationToken.None);
        }

        byte[][] simple = BenchRowsTests.SimpleFiles(opaque);
        for (int k = 0; k < _simpleFiles.Length; k++)
            File.WriteAllBytes(_simpleFiles[k], simple[k]);
    }

    public void Dispose()
    {
        File.Delete(_file);
        foreach (string file in _jpegFiles)
            File.Delete(file);
        foreach (string file in _webpFiles)
            File.Delete(file);
        foreach (string file in _simpleFiles)
            File.Delete(file);
        foreach (string file in _rawFiles)
            File.Delete(file);
    }

    [Fact]
    public void List_prints_the_row_ids()
    {
        var (exit, output, _) = Run("list");

        Assert.Equal(0, exit);
        string[] ids =
        [
            "png.decode",
            "png.encode",
            "png.encode.auto",
            "jpeg.decode",
            "jpeg.decode.progressive",
            "jpeg.decode.scaled8",
            "jpeg.encode",
            "jpeg.encode.progressive",
            "gif.decode",
            "gif.encode",
            "webp.decode.lossy",
            "webp.decode.lossless",
            "webp.decode.alpha",
            "webp.decode.anim",
            "webp.encode.lossy",
            "webp.encode.lossless",
            "bmp.decode",
            "bmp.encode",
            "tga.decode",
            "tga.encode",
            "pnm.decode",
            "pnm.encode",
            "qoi.decode",
            "qoi.encode",
            "resample.lanczos3.down",
            "resample.bicubic.down.linear",
            "resample.mitchell.up",
            "colour.rgb.matrix",
            "colour.cmyk.table",
            "colour.rgb.table16",
            "serve.jpeg.tiers",
            "avif.encode.s6",
            "avif.encode.s9",
            "avif.decode",
            "jbig2.generic",
            "jbig2.symbol",
            "jbig2.mmr",
            "raw.dng-ahd",
            "raw.cr3",
            "raw.raf",
            "raw.nef",
            "heic.encode.slow",
            "heic.encode.fast",
            "jpeg2000.decode.lossless",
            "jpeg2000.decode.lossy",
            "jpeg2000.encode.lossless",
            "jxl.encode.lossless.e3",
            "jxl.encode.lossless.e7",
            "jxl.recompress",
            "jxl.encode.d1.e3",
            "jxl.encode.d1.e5",
            "jxl.encode.d1.e7",
            "jxl.decode.lossless",
            "jxl.decode.d1",
            "tiff.decode.lzw",
            "tiff.decode.onebit",
            "data.postgres.driver.bykey",
            "data.postgres.driver.list",
            "data.postgres.driver.insert",
            "data.mysql.driver.bykey",
            "data.mysql.driver.list",
            "data.mysql.driver.insert",
            "data.sqlserver.driver.bykey",
            "data.sqlserver.driver.list",
            "data.sqlserver.driver.insert",
            "data.postgres.orm.coldstart",
            "data.postgres.orm.bykey",
            "data.postgres.orm.list",
            "data.postgres.orm.list-tracked",
            "data.postgres.orm.page",
            "data.postgres.orm.projection",
            "data.postgres.orm.insert",
            "data.postgres.orm.update",
            "data.postgres.orm.projection-wide",
            "data.postgres.orm.blob",
            "data.mysql.orm.coldstart",
            "data.mysql.orm.bykey",
            "data.mysql.orm.list",
            "data.mysql.orm.list-tracked",
            "data.mysql.orm.page",
            "data.mysql.orm.projection",
            "data.mysql.orm.insert",
            "data.mysql.orm.update",
            "data.mysql.orm.projection-wide",
            "data.mysql.orm.blob",
            "data.sqlserver.orm.coldstart",
            "data.sqlserver.orm.bykey",
            "data.sqlserver.orm.list",
            "data.sqlserver.orm.list-tracked",
            "data.sqlserver.orm.page",
            "data.sqlserver.orm.projection",
            "data.sqlserver.orm.insert",
            "data.sqlserver.orm.update",
            "data.sqlserver.orm.projection-wide",
            "data.sqlserver.orm.blob",
            "remote.connect-ed25519",
            "remote.connect-mlkem",
            "remote.sftp-download-aes256gcm",
            "remote.sftp-upload-aes256gcm",
            "remote.sftp-download-chacha20",
            "remote.sftp-upload-chacha20",
            "remote.keystroke",
            "remote.channels",
            "remote.rekey-curve25519",
            "remote.rekey-mlkem",
            "remote.rekey-nistp256",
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

    // The built (JIT) bench carries PublishAot's runtimeconfig, which turns IsDynamicCodeSupported off, so only a child
    // process started from that build shows what the report says off NativeAOT.
    [Fact]
    public async Task The_jit_build_reports_aot_false()
    {
        string configuration = typeof(BenchCommandTests)
            .Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!
            .Configuration;
        string bench = Path.Combine(
            RepositoryRoot(),
            "tests",
            "Darkraise.Benchmarks",
            "bin",
            configuration,
            "net11.0",
            "darkraise-bench.dll"
        );
        Assert.True(File.Exists(bench), bench);
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (
            string argument in new[] { bench, "run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", _file }
        )
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        Assert.True(process.ExitCode == 0, await error);
        using JsonDocument document = SingleObject(await output);
        Assert.Equal(JsonValueKind.False, document.RootElement.GetProperty("aot").ValueKind);
    }

    private static string RepositoryRoot()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root;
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
        if (id is "raw.cr3" or "raw.raf" or "raw.nef")
            foreach ((string path, byte[] file) in _rawFiles.Zip(BenchRowsTests.RawVendorFiles()))
                File.WriteAllBytes(path, file);

        string[] files =
            id.StartsWith("jpeg.", StringComparison.Ordinal) ? _jpegFiles
            : id.StartsWith("webp.", StringComparison.Ordinal) ? _webpFiles
            : id[..4] is "bmp." or "tga." or "pnm." or "qoi." ? _simpleFiles
            : id.StartsWith("jbig2.", StringComparison.Ordinal) ? BenchRowsTests.Jbig2Files
            : id == "raw.dng-ahd" ? [BenchRowsTests.RawFile]
            : id.StartsWith("raw.", StringComparison.Ordinal) ? _rawFiles
            : [_file];
        // The WebP encode, resampling, colour, serve, AVIF, HEIC, JPEG 2000, JPEG XL and TIFF rows take the options
        // rows.json gives them; every other row reached here takes none.
        bool resampleOrColour =
            id.StartsWith("resample.", StringComparison.Ordinal) || id.StartsWith("colour.", StringComparison.Ordinal);
        bool avif = id.StartsWith("avif.", StringComparison.Ordinal);
        bool heic = id.StartsWith("heic.", StringComparison.Ordinal);
        bool servesOrEncodesStills = id.StartsWith("serve.", StringComparison.Ordinal) || avif || heic;
        bool jpeg2000 = id.StartsWith("jpeg2000.", StringComparison.Ordinal);
        bool jpegXl = id.StartsWith("jxl.", StringComparison.Ordinal);
        bool tiff = id.StartsWith("tiff.", StringComparison.Ordinal);
        string options =
            id.StartsWith("webp.encode.", StringComparison.Ordinal)
            || resampleOrColour
            || servesOrEncodesStills
            || jpeg2000
            || jpegXl
            || tiff
                ? RowOptionsText(id)
                : "{}";
        var (exit, output, error) = Run(["run", id, "--warmup", "0", "--passes", "1", "--options", options, .. files]);

        if (!operations.TryGetValue(id, out string? operation))
        {
            Assert.Equal(2, exit);
            Assert.Equal("unknown row " + id, error.TrimEnd());
            return;
        }

        if (resampleOrColour)
        {
            // A resampling or colour row reads PAM images and ICC profiles, so this PNG reaches only its own search
            // for the image its options name.
            Assert.Equal(1, exit);
            Assert.StartsWith("InvalidDataException: no ", error.TrimEnd(), StringComparison.Ordinal);
            return;
        }

        if (avif || heic)
        {
            // An AVIF or HEIC row encodes the first eight photographs its options name, so one PNG reaches only its count.
            Assert.Equal(2, exit);
            string row = avif ? "an AVIF row" : "a HEIC row";
            Assert.Equal($"{row} encodes 8 photographs and was given 1 inputs", error.TrimEnd());
            return;
        }

        if (jpeg2000)
        {
            Assert.Equal(2, exit);
            Assert.Equal("a JPEG 2000 row encodes 8 photographs and was given 1 inputs", error.TrimEnd());
            return;
        }

        if (jpegXl || tiff)
        {
            Assert.Equal(2, exit);
            using var chosen = JsonDocument.Parse(options);
            string photos = chosen.RootElement.GetProperty("photos").GetRawText();
            Assert.Equal(
                $"{(tiff ? "a TIFF row" : "a JPEG XL row")} encodes {photos} photographs and was given 1 inputs",
                error.TrimEnd()
            );
            return;
        }

        if (operation.StartsWith("driver.", StringComparison.Ordinal) || operation.StartsWith("orm.", StringComparison.Ordinal))
        {
            // A data row needs its options and a server's connection file, so an empty object reaches only the
            // row's own option check, which names one of the options rows.json gives it; the cold start takes no
            // option and reaches the connection file, which this PNG is not.
            Assert.Equal(2, exit);
            if (RowOptionNames(id).Length == 0)
            {
                Assert.Equal("the connection file is not JSON", error.TrimEnd());
                return;
            }

            Assert.Contains(error.TrimEnd(), RowOptionNames(id).Select(name => $"option {name} must be a positive integer"));
            return;
        }

        if (id.StartsWith("remote.", StringComparison.Ordinal))
        {
            // A remote row needs its options and the connection file of the SSH server, so an empty object reaches only
            // the row's own option check.
            Assert.Equal(2, exit);
            Assert.StartsWith("option ", error.TrimEnd(), StringComparison.Ordinal);
            return;
        }

        Assert.True(exit == 0, error);
        using JsonDocument document = SingleObject(output);
        Assert.Equal(id, document.RootElement.GetProperty("row").GetString());
        JsonValueKind bytesOut = document.RootElement.GetProperty("bytesOut").ValueKind;
        // The serve row reports no sizes: it is not an encode row, and it serves this PNG as it would its JPEG. The DNG row
        // decodes too.
        Assert.Equal(
            operation.StartsWith("decode", StringComparison.Ordinal) || operation is "tiers" or "dng-ahd",
            bytesOut == JsonValueKind.Null
        );
    }

    [Fact]
    public void List_names_exactly_the_rows_json_ids()
    {
        var (_, output, _) = Run("list");

        string[] listed = [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];
        Assert.Equal(RowOperations().Keys.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    [Theory]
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

    private static string[] RowOptionNames(string id)
    {
        using JsonDocument rows = RowsJson();
        JsonElement row = rows
            .RootElement.GetProperty("rows")
            .EnumerateArray()
            .Single(r => r.GetProperty("id").GetString() == id);
        return [.. row.GetProperty("options").EnumerateObject().Select(option => option.Name)];
    }

    private static string RowOptionsText(string id)
    {
        using JsonDocument rows = RowsJson();
        JsonElement row = rows
            .RootElement.GetProperty("rows")
            .EnumerateArray()
            .Single(r => r.GetProperty("id").GetString() == id);
        return row.GetProperty("options").GetRawText();
    }

    private static JsonDocument RowsJson()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json")));
    }

    private static Dictionary<string, string> RowOperations()
    {
        using JsonDocument rows = RowsJson();
        return rows
            .RootElement.GetProperty("rows")
            .EnumerateArray()
            // A pending row has no managed side, so darkraise-bench does not list it.
            .Where(row => !(row.TryGetProperty("managed", out JsonElement managed) && managed.GetString() == "pending"))
            .ToDictionary(row => row.GetProperty("id").GetString()!, row => row.GetProperty("operation").GetString()!);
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
    public void An_async_row_writes_through_the_given_output_and_reports_allocations_and_warmup()
    {
        BenchRow row = new(
            "test.async",
            async (inputs, options, warmup, passes, output) =>
            {
                await Task.Yield();
                await output.WriteLineAsync("first-row");
                return new RowResult([], "00000000000000aa", null, AllocBytesPerOp: 12.5, WarmupMs: [4, 2.5]);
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
        Assert.Equal([4, 2.5], json.RootElement.GetProperty("warmupMs").EnumerateArray().Select(pass => pass.GetDouble()));
        Assert.Equal(0, json.RootElement.GetProperty("passesMs").GetArrayLength());
    }

    [Fact]
    public void A_row_without_allocations_and_warmup_times_prints_neither_key()
    {
        var (exit, output, _) = Run("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}", _file);

        Assert.Equal(0, exit);
        using JsonDocument json = SingleObject(output);
        Assert.False(json.RootElement.TryGetProperty("allocBytesPerOp", out _));
        Assert.False(json.RootElement.TryGetProperty("warmupMs", out _));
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
