using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Fuzzing;
using Darkraise.Imaging.Transforms;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Acceptance;

// Acceptance tests for the register sweep 2 spec (A1, A2, A6, A7, A12 managed half, A13, A14), written from its statements.
[Collection("VerificationHooks")]
public sealed class RegisterSweep2AcceptanceTests : IDisposable
{
    private static readonly byte[] ByteOrderMark = [0xEF, 0xBB, 0xBF];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"register-sweep-2-qa-{Guid.NewGuid():N}");

    public RegisterSweep2AcceptanceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ExportPreset Png(string name) =>
        new(
            name,
            new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            )
        );

    private static ExportPreset Jpeg(string name) =>
        new(
            name,
            new ExportSettings(
                "jpeg",
                new JpegOptions(85, ChromaSubsampling.Y420),
                null,
                MetadataPolicy.StripAll,
                ExportColorMode.ConvertToSRgb
            )
        );

    // ---------------------------------------------------------------- A1, A2

    [Fact]
    public void A1_a_file_with_a_byte_order_mark_loads_every_preset_and_a_save_writes_no_backup()
    {
        string path = Path.Combine(_dir, "presets-a1.json");
        var writer = new ExportPresetStore(path);
        ImmutableArray<ExportPreset> expected = [Png("first"), Jpeg("second"), Png("third")];
        writer.Save(expected);
        File.WriteAllBytes(path, [.. ByteOrderMark, .. File.ReadAllBytes(path)]);
        Assert.Equal(ByteOrderMark, File.ReadAllBytes(path)[..3]);

        var store = new ExportPresetStore(path);
        var loaded = store.Load();

        Assert.Equal(expected.AsEnumerable(), loaded.AsEnumerable());
        store.Save(loaded);
        Assert.False(File.Exists(path + ".bak"));
    }

    [Fact]
    public void A2_a_file_that_is_not_json_after_the_byte_order_mark_loads_no_presets_and_a_save_keeps_a_backup()
    {
        string path = Path.Combine(_dir, "presets-a2.json");
        byte[] original = [.. ByteOrderMark, .. "{\"presets\": [ this is not json"u8.ToArray()];
        File.WriteAllBytes(path, original);
        var store = new ExportPresetStore(path);

        ImmutableArray<ExportPreset> loaded = default;
        var thrown = Record.Exception(() => loaded = store.Load());

        Assert.Null(thrown);
        Assert.Empty(loaded);
        store.Save([Png("fresh")]);
        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal(original, File.ReadAllBytes(path + ".bak"));
    }

    // ---------------------------------------------------------------- A6

    private static FuzzTarget PngDecode => FuzzTargets.Find("png-decode") ?? throw new InvalidOperationException("no png-decode");

    [Fact]
    public void A6_the_bgra_selectors_write_four_rows_after_begin()
    {
        byte[] file = PngFixture.Encode(4, 4, 8, 6, false, PngFixture.Samples(4, 4, 8, 6));
        foreach (byte selector in new byte[] { 1, 4 })
        {
            using var oracle = new FuzzOracle();
            FuzzVerdict verdict = oracle.Evaluate(
                PngDecode,
                new byte[] { selector }
                    .Concat(file)
                    .ToArray(),
                FuzzOracle.ReplayDeadline
            );

            Assert.Equal(FuzzKind.Pass, verdict.Kind);
            ContractSink? sink = oracle.LastSink;
            Assert.NotNull(sink);
            Assert.Equal(PixelFormat.Bgra8, sink.ChosenFormat);
            Assert.True(sink.BeginSeen);
            Assert.Equal(4, sink.RowsSeen[0]);
        }

        string source = File.ReadAllText(Path.Combine(AcceptanceDirectory(), "Imaging", "Fuzzing", "fuzz-harness.acceptance.cs"));
        int start = source.IndexOf("a7_mode_1_reaches_the_bgra_unpack", StringComparison.Ordinal);
        Assert.True(start >= 0, "the A7 fuzz test is missing");
        string body = source[start..source.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.Contains("FuzzKind.Pass", body, StringComparison.Ordinal);
        Assert.Contains("BeginSeen", body, StringComparison.Ordinal);
        Assert.Contains("RowsSeen[0]", body, StringComparison.Ordinal);
    }

    private static string AcceptanceDirectory()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Darkraise.Acceptance.Tests.csproj")))
            directory = Path.GetDirectoryName(directory);
        return directory
            ?? throw new InvalidOperationException("Darkraise.Acceptance.Tests.csproj not found above the test binaries");
    }

    // ---------------------------------------------------------------- A7

    [Fact]
    public void A7_the_fuzz_replay_test_uses_a_temporary_store_and_writes_nothing_under_the_verification_assets()
    {
        string selfTestStore = VerificationAssets.Path("fuzz/self-test-crash");
        Assert.False(Directory.Exists(selfTestStore));
        string temporary = Path.GetTempPath();
        int before = Directory.GetDirectories(temporary, "fuzz-store-*").Length;

        new FuzzHarnessAcceptanceTests().a9_a_committed_input_that_does_not_pass_fails_its_row();

        Assert.False(Directory.Exists(selfTestStore));
        Assert.Equal(before, Directory.GetDirectories(temporary, "fuzz-store-*").Length);

        string store = Path.Combine(_dir, "fuzz-store");
        string repros = Path.Combine(store, "self-test-crash", "repros");
        Directory.CreateDirectory(repros);
        File.WriteAllBytes(Path.Combine(repros, "empty"), []);
        File.WriteAllBytes(Path.Combine(repros, "crash-input"), [1, 2, 3]);
        FuzzTarget crash = FuzzTargets.Find("self-test-crash")!;
        FuzzTarget bare = FuzzTargets.Find("self-test-hang")!;

        List<TheoryDataRow<string>> rows = [.. FuzzReplayTests.CommittedInputs(store, [crash, bare])];

        Assert.Equal(
            ["self-test-crash/repros/crash-input", "self-test-crash/repros/empty", "self-test-hang"],
            rows.Select(row => row.Data)
        );
        Assert.Null(rows[0].Skip);
        Assert.Null(rows[1].Skip);
        Assert.NotNull(rows[2].Skip);
        FuzzReplayTests.Replay(store, "self-test-crash/repros/empty");
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => FuzzReplayTests.Replay(store, "self-test-crash/repros/crash-input"));
        Assert.False(Directory.Exists(selfTestStore));
    }

    // ---------------------------------------------------------------- A12 (managed half)

    private static byte[] RgbaPng(int width, int height) =>
        PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6));

    [Fact]
    public void A12_a_managed_encode_with_a_different_encoder_gives_a_different_checksum_and_bytes_out_is_the_encoded_length()
    {
        var registry = CodecRegistry.CreateDefault();
        List<byte[]> inputs = [RgbaPng(5, 4), RgbaPng(3, 7)];

        RowResult normal = PngEncodeRow.Run(registry, inputs, 0, 1);
        RowResult altered = PngEncodeRow.Run(
            registry,
            inputs,
            0,
            1,
            (buffer, stream) =>
            {
                using var copy = PixelBuffer.Allocate(buffer.Width, buffer.Height, PixelFormat.Rgba8);
                for (int y = 0; y < buffer.Height; y++)
                {
                    Span<byte> row = copy.GetRow(0, y);
                    buffer.GetRow(0, y)[..row.Length].CopyTo(row);
                }

                copy.GetRow(0, 0)[0] ^= 0xFF;
                registry.Encode("png", [new EncodeFrame(copy)], stream, new PngEncoderOptions());
            }
        );

        Assert.NotEqual(normal.Checksum, altered.Checksum);

        long[] independent = new long[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
        {
            using IByteSource source = ByteSource.FromMemory(inputs[i]);
            using PixelBuffer decoded = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8);
            using var stream = new MemoryStream();
            registry.Encode("png", [new EncodeFrame(decoded)], stream, PngEncodeRow.Options);
            independent[i] = stream.Length;
        }

        Assert.NotNull(normal.BytesOut);
        Assert.Equal(independent, normal.BytesOut);
        Assert.All(independent, length => Assert.True(length > 0));
    }

    // ---------------------------------------------------------------- A13, A14

    private string WriteInput()
    {
        string path = Path.Combine(_dir, $"{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, RgbaPng(6, 5));
        return path;
    }

    private static (int Exit, string Stdout, string Stderr) Bench(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exit = BenchCommand.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void A13_run_routes_every_listed_id_to_its_own_row_and_refuses_an_unknown_id()
    {
        var (listExit, listed, _) = Bench("list");
        Assert.Equal(0, listExit);
        string[] ids = listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(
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
            ],
            ids
        );
        string file = WriteInput();

        // The PostgreSQL driver and orm rows, listed since this sweep, run only against a server's connection file, and the
        // JPEG rows need JPEG input; BenchCommandTests.Run_EveryListedId_RoutesToItsOwnRow checks both.
        foreach (string id in ids.Where(id => id.StartsWith("png.", StringComparison.Ordinal)))
        {
            var (exit, stdout, stderr) = Bench("run", id, "--warmup", "0", "--passes", "1", "--options", "{}", file);

            Assert.True(exit == 0, stderr);
            using JsonDocument document = JsonDocument.Parse(stdout);
            JsonElement bytesOut = document.RootElement.GetProperty("bytesOut");
            if (id.EndsWith(".decode", StringComparison.Ordinal))
            {
                Assert.Equal(JsonValueKind.Null, bytesOut.ValueKind);
            }
            else
            {
                Assert.Equal(JsonValueKind.Array, bytesOut.ValueKind);
                Assert.Equal(1, bytesOut.GetArrayLength());
                Assert.True(bytesOut[0].GetInt64() > 0);
            }
        }

        var (unknownExit, unknownOut, unknownErr) = Bench(
            "run",
            "png.nope",
            "--warmup",
            "0",
            "--passes",
            "1",
            "--options",
            "{}",
            file
        );
        Assert.NotEqual(0, unknownExit);
        Assert.Equal("", unknownOut);
        Assert.Contains("png.nope", unknownErr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ }")]
    [InlineData("{\"a\":1}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("")]
    public void A14_options_other_than_the_literal_braces_are_refused_quoting_the_value(string options)
    {
        string file = WriteInput();

        var (exit, stdout, stderr) = Bench("run", "png.decode", "--warmup", "0", "--passes", "1", "--options", options, file);

        Assert.NotEqual(0, exit);
        Assert.Equal("", stdout);
        Assert.False(string.IsNullOrWhiteSpace(stderr));
        if (options.Length > 0)
            Assert.Contains(options, stderr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--warmup")]
    [InlineData("--passes")]
    [InlineData("--options")]
    public void A14_a_repeated_option_is_refused(string option)
    {
        string file = WriteInput();
        List<string> args = ["run", "png.decode", "--warmup", "0", "--passes", "1", "--options", "{}"];
        args.AddRange([option, option == "--options" ? "{}" : "1"]);
        args.Add(file);

        var (exit, stdout, stderr) = Bench([.. args]);

        Assert.NotEqual(0, exit);
        Assert.Equal("", stdout);
        Assert.Contains(option, stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A14_a_failure_message_names_the_exception_type()
    {
        string missing = Path.Combine(_dir, "missing.png");
        var (missingExit, _, missingErr) = Bench(
            "run",
            "png.decode",
            "--warmup",
            "0",
            "--passes",
            "1",
            "--options",
            "{}",
            missing
        );
        Assert.NotEqual(0, missingExit);
        Assert.Contains("FileNotFoundException", missingErr, StringComparison.Ordinal);

        string junk = Path.Combine(_dir, "junk.png");
        File.WriteAllBytes(junk, Encoding.ASCII.GetBytes("this is not a png file at all"));
        var (junkExit, _, junkErr) = Bench("run", "png.encode", "--warmup", "0", "--passes", "1", "--options", "{}", junk);
        Assert.NotEqual(0, junkExit);
        Assert.Matches(@"\b[A-Za-z]+Exception\b", junkErr);
    }
}
