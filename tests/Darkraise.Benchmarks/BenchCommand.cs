using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

internal static class BenchCommand
{
    private const string Usage = "usage: darkraise-bench list | run <row> --warmup <w> --passes <p> --options <json> <file>...";

    internal static readonly BenchRow[] DefaultRows =
    [
        new(
            PngDecodeRow.Id,
            (inputs, _, warmup, passes) => PngDecodeRow.Run(CodecRegistry.CreateDefault(), inputs, warmup, passes),
            TakesOptions: false
        ),
        new(
            PngEncodeRow.Id,
            (inputs, _, warmup, passes) => PngEncodeRow.Run(CodecRegistry.CreateDefault(), inputs, warmup, passes),
            TakesOptions: false
        ),
        new(
            PngEncodeRow.AutoId,
            (inputs, _, warmup, passes) => PngEncodeRow.RunAuto(CodecRegistry.CreateDefault(), inputs, warmup, passes),
            TakesOptions: false
        ),
        new(JpegDecodeRow.Id, (inputs, _, warmup, passes) => JpegDecodeRow.Run(inputs, warmup, passes), TakesOptions: false),
        new(
            JpegDecodeRow.ProgressiveId,
            (inputs, _, warmup, passes) => JpegDecodeRow.RunProgressive(inputs, warmup, passes),
            TakesOptions: false
        ),
        new(
            JpegDecodeRow.Scaled8Id,
            (inputs, _, warmup, passes) => JpegDecodeRow.RunScaled8(inputs, warmup, passes),
            TakesOptions: false
        ),
        new(JpegEncodeRow.Id, (inputs, _, warmup, passes) => JpegEncodeRow.Run(inputs, warmup, passes), TakesOptions: false),
        new(
            JpegEncodeRow.ProgressiveId,
            (inputs, _, warmup, passes) => JpegEncodeRow.RunProgressive(inputs, warmup, passes),
            TakesOptions: false
        ),
        new(
            GifDecodeRow.Id,
            (inputs, _, warmup, passes) => GifDecodeRow.Run(CodecRegistry.CreateDefault(), inputs, warmup, passes),
            TakesOptions: false
        ),
        new(
            GifEncodeRow.Id,
            (inputs, _, warmup, passes) => GifEncodeRow.Run(CodecRegistry.CreateDefault(), inputs, warmup, passes),
            TakesOptions: false
        ),
        WebPDecode(WebPDecodeRow.LossyId, WebPInputKind.Lossy),
        WebPDecode(WebPDecodeRow.LosslessId, WebPInputKind.Lossless),
        WebPDecode(WebPDecodeRow.AlphaId, WebPInputKind.Alpha),
        WebPDecode(WebPDecodeRow.AnimId, WebPInputKind.Anim),
        WebPEncode(WebPEncodeRow.LossyId, lossless: false),
        WebPEncode(WebPEncodeRow.LosslessId, lossless: true),
        Simple(BmpDecodeRow.Id, BmpDecodeRow.Run),
        Simple(BmpEncodeRow.Id, BmpEncodeRow.Run),
        Simple(TgaDecodeRow.Id, TgaDecodeRow.Run),
        Simple(TgaEncodeRow.Id, TgaEncodeRow.Run),
        Simple(PnmDecodeRow.Id, PnmDecodeRow.Run),
        Simple(PnmEncodeRow.Id, PnmEncodeRow.Run),
        Simple(QoiDecodeRow.Id, QoiDecodeRow.Run),
        new(
            QoiEncodeRow.Id,
            (inputs, options, warmup, passes) => QoiEncodeRow.Run(CodecRegistry.CreateDefault(), inputs, options, warmup, passes),
            TakesOptions: true
        ),
        new(ResampleRows.LanczosDownId, ResampleRows.Run, TakesOptions: true),
        new(ResampleRows.BicubicDownLinearId, ResampleRows.Run, TakesOptions: true),
        new(ResampleRows.MitchellUpId, ResampleRows.Run, TakesOptions: true),
        new(ColourRows.RgbMatrixId, ColourRows.Run, TakesOptions: true),
        new(ColourRows.CmykTableId, ColourRows.Run, TakesOptions: true),
        new(ColourRows.RgbTable16Id, ColourRows.Run, TakesOptions: true),
        new(ServeRows.TiersId, ServeRows.Run, TakesOptions: true),
        Avif(AvifRows.Speed6Id, speed: 6),
        Avif(AvifRows.Speed9Id, speed: 9),
        new(
            AvifRows.DecodeId,
            (inputs, options, warmup, passes) =>
                AvifRows.RunDecode(CodecRegistry.CreateDefault(), inputs, options, warmup, passes),
            TakesOptions: true
        ),
        Jbig2(Jbig2DecodeRow.GenericId, Jbig2InputKind.Generic),
        Jbig2(Jbig2DecodeRow.SymbolId, Jbig2InputKind.Symbol),
        Jbig2(Jbig2DecodeRow.MmrId, Jbig2InputKind.Mmr),
        new(RawDecodeRow.Id, (inputs, _, warmup, passes) => RawDecodeRow.Run(inputs, null, warmup, passes), TakesOptions: false),
        RawVendor(RawDecodeRow.Cr3Id, RawInputKind.Cr3),
        RawVendor(RawDecodeRow.RafId, RawInputKind.Raf),
        RawVendor(RawDecodeRow.NefId, RawInputKind.Nef),
        Heic(HeicRows.SlowId, fast: false),
        Heic(HeicRows.FastId, fast: true),
        Jpeg2000Decode(Jpeg2000Rows.DecodeLosslessId, lossy: false),
        Jpeg2000Decode(Jpeg2000Rows.DecodeLossyId, lossy: true),
        new(
            Jpeg2000Rows.EncodeLosslessId,
            (inputs, options, warmup, passes) =>
                Jpeg2000Rows.Encode(CodecRegistry.CreateDefault(), inputs, options, warmup, passes),
            TakesOptions: true
        ),
        JpegXl(JpegXlRows.LosslessEffort3Id, lossless: true, effort: 3),
        JpegXl(JpegXlRows.LosslessEffort7Id, lossless: true, effort: 7),
        new(JpegXlRows.RecompressId, JpegXlRows.Recompress, TakesOptions: true),
        JpegXl(JpegXlRows.LossyEffort3Id, lossless: false, effort: 3),
        JpegXl(JpegXlRows.LossyEffort5Id, lossless: false, effort: 5),
        JpegXl(JpegXlRows.LossyEffort7Id, lossless: false, effort: 7),
        JpegXlDecode(JpegXlRows.DecodeLosslessId, lossless: true),
        JpegXlDecode(JpegXlRows.DecodeLossyId, lossless: false),
        Tiff(TiffRows.LzwId, oneBit: false),
        Tiff(TiffRows.OneBitId, oneBit: true),
        new(PostgresDriverRows.ByKeyId, PostgresDriverRows.ByKeyAsync, TakesOptions: true),
        new(PostgresDriverRows.ListId, PostgresDriverRows.ListAsync, TakesOptions: true),
        new(PostgresDriverRows.InsertId, PostgresDriverRows.InsertAsync, TakesOptions: true),
        new(MySqlDriverRows.ByKeyId, MySqlDriverRows.ByKeyAsync, TakesOptions: true),
        new(MySqlDriverRows.ListId, MySqlDriverRows.ListAsync, TakesOptions: true),
        new(MySqlDriverRows.InsertId, MySqlDriverRows.InsertAsync, TakesOptions: true),
        new(SqlServerDriverRows.ByKeyId, SqlServerDriverRows.ByKeyAsync, TakesOptions: true),
        new(SqlServerDriverRows.ListId, SqlServerDriverRows.ListAsync, TakesOptions: true),
        new(SqlServerDriverRows.InsertId, SqlServerDriverRows.InsertAsync, TakesOptions: true),
        new(PostgresOrmRows.ColdStartId, PostgresOrmRows.ColdStartAsync, TakesOptions: true),
        new(PostgresOrmRows.ByKeyId, PostgresOrmRows.ByKeyAsync, TakesOptions: true),
        new(PostgresOrmRows.ListId, PostgresOrmRows.ListAsync, TakesOptions: true),
        new(PostgresOrmRows.ListTrackedId, PostgresOrmRows.ListTrackedAsync, TakesOptions: true),
        new(PostgresOrmRows.PageId, PostgresOrmRows.PageAsync, TakesOptions: true),
        new(PostgresOrmRows.ProjectionId, PostgresOrmRows.ProjectionAsync, TakesOptions: true),
        new(PostgresOrmRows.InsertId, PostgresOrmRows.InsertAsync, TakesOptions: true),
        new(PostgresOrmRows.UpdateId, PostgresOrmRows.UpdateAsync, TakesOptions: true),
        new(PostgresOrmRows.ProjectionWideId, PostgresOrmRows.ProjectionWideAsync, TakesOptions: true),
        new(PostgresOrmRows.BlobId, PostgresOrmRows.BlobAsync, TakesOptions: true),
        new(MySqlOrmRows.ColdStartId, MySqlOrmRows.ColdStartAsync, TakesOptions: true),
        new(MySqlOrmRows.ByKeyId, MySqlOrmRows.ByKeyAsync, TakesOptions: true),
        new(MySqlOrmRows.ListId, MySqlOrmRows.ListAsync, TakesOptions: true),
        new(MySqlOrmRows.ListTrackedId, MySqlOrmRows.ListTrackedAsync, TakesOptions: true),
        new(MySqlOrmRows.PageId, MySqlOrmRows.PageAsync, TakesOptions: true),
        new(MySqlOrmRows.ProjectionId, MySqlOrmRows.ProjectionAsync, TakesOptions: true),
        new(MySqlOrmRows.InsertId, MySqlOrmRows.InsertAsync, TakesOptions: true),
        new(MySqlOrmRows.UpdateId, MySqlOrmRows.UpdateAsync, TakesOptions: true),
        new(MySqlOrmRows.ProjectionWideId, MySqlOrmRows.ProjectionWideAsync, TakesOptions: true),
        new(MySqlOrmRows.BlobId, MySqlOrmRows.BlobAsync, TakesOptions: true),
        new(SqlServerOrmRows.ColdStartId, SqlServerOrmRows.ColdStartAsync, TakesOptions: true),
        new(SqlServerOrmRows.ByKeyId, SqlServerOrmRows.ByKeyAsync, TakesOptions: true),
        new(SqlServerOrmRows.ListId, SqlServerOrmRows.ListAsync, TakesOptions: true),
        new(SqlServerOrmRows.ListTrackedId, SqlServerOrmRows.ListTrackedAsync, TakesOptions: true),
        new(SqlServerOrmRows.PageId, SqlServerOrmRows.PageAsync, TakesOptions: true),
        new(SqlServerOrmRows.ProjectionId, SqlServerOrmRows.ProjectionAsync, TakesOptions: true),
        new(SqlServerOrmRows.InsertId, SqlServerOrmRows.InsertAsync, TakesOptions: true),
        new(SqlServerOrmRows.UpdateId, SqlServerOrmRows.UpdateAsync, TakesOptions: true),
        new(SqlServerOrmRows.ProjectionWideId, SqlServerOrmRows.ProjectionWideAsync, TakesOptions: true),
        new(SqlServerOrmRows.BlobId, SqlServerOrmRows.BlobAsync, TakesOptions: true),
        new(RemoteRows.ConnectEd25519Id, RemoteRows.ConnectAsync, TakesOptions: true),
        new(RemoteRows.ConnectMlKemId, RemoteRows.ConnectAsync, TakesOptions: true),
        new(RemoteRows.DownloadAes256GcmId, RemoteRows.DownloadAsync, TakesOptions: true),
        new(RemoteRows.UploadAes256GcmId, RemoteRows.UploadAsync, TakesOptions: true),
        new(RemoteRows.DownloadChaCha20Id, RemoteRows.DownloadAsync, TakesOptions: true),
        new(RemoteRows.UploadChaCha20Id, RemoteRows.UploadAsync, TakesOptions: true),
        new(RemoteRows.KeystrokeId, RemoteRows.KeystrokeAsync, TakesOptions: true),
        new(RemoteRows.ChannelsId, RemoteRows.ChannelsAsync, TakesOptions: true),
        new(RemoteRows.RekeyCurve25519Id, RemoteRows.RekeyAsync, TakesOptions: true),
        new(RemoteRows.RekeyMlKemId, RemoteRows.RekeyAsync, TakesOptions: true),
        new(RemoteRows.RekeyNistP256Id, RemoteRows.RekeyAsync, TakesOptions: true),
    ];

    private static BenchRow Jbig2(string id, Jbig2InputKind kind) =>
        new(
            id,
            (inputs, _, warmup, passes) => Jbig2DecodeRow.Run(CodecRegistry.CreateDefault(), inputs, kind, warmup, passes),
            TakesOptions: false
        );

    private static BenchRow WebPDecode(string id, WebPInputKind kind) =>
        new(
            id,
            (inputs, _, warmup, passes) => WebPDecodeRow.Run(CodecRegistry.CreateDefault(), inputs, kind, warmup, passes),
            TakesOptions: false
        );

    private static BenchRow WebPEncode(string id, bool lossless) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                WebPEncodeRow.Run(CodecRegistry.CreateDefault(), inputs, options, lossless, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow Avif(string id, int speed) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                AvifRows.Run(CodecRegistry.CreateDefault(), inputs, options, speed, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow RawVendor(string id, RawInputKind kind) =>
        new(id, (inputs, _, warmup, passes) => RawDecodeRow.Run(inputs, kind, warmup, passes), TakesOptions: false);

    private static BenchRow Heic(string id, bool fast) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                HeicRows.Run(CodecRegistry.CreateDefault(), inputs, options, fast, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow Jpeg2000Decode(string id, bool lossy) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                Jpeg2000Rows.Decode(CodecRegistry.CreateDefault(), inputs, options, lossy, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow JpegXl(string id, bool lossless, int effort) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                JpegXlRows.Encode(CodecRegistry.CreateDefault(), inputs, options, lossless, effort, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow JpegXlDecode(string id, bool lossless) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                JpegXlRows.Decode(CodecRegistry.CreateDefault(), inputs, options, lossless, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow Tiff(string id, bool oneBit) =>
        new(
            id,
            (inputs, options, warmup, passes) =>
                TiffRows.Decode(CodecRegistry.CreateDefault(), inputs, options, oneBit, warmup, passes),
            TakesOptions: true
        );

    private static BenchRow Simple(string id, Func<CodecRegistry, IReadOnlyList<byte[]>, int, int, RowResult> run) =>
        new(id, (inputs, _, warmup, passes) => run(CodecRegistry.CreateDefault(), inputs, warmup, passes), TakesOptions: false);

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr) => Run(args, stdout, stderr, DefaultRows);

    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, IReadOnlyList<BenchRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        switch (args)
        {
            case ["list"]:
                foreach (BenchRow entry in rows)
                {
                    stdout.WriteLine(entry.Id);
                }

                return 0;
            case ["run", string row, .. var rest]:
                return RunRow(rows, row, rest, stdout, stderr);
            default:
                stderr.WriteLine(Usage);
                return 2;
        }
    }

    private static int RunRow(IReadOnlyList<BenchRow> rows, string row, string[] rest, TextWriter stdout, TextWriter stderr)
    {
        BenchRow? entry = rows.FirstOrDefault(r => r.Id == row);
        if (entry is null)
        {
            stderr.WriteLine("unknown row " + row);
            return 2;
        }

        int? warmup = null;
        int? passes = null;
        string? options = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        while (index < rest.Length && rest[index].StartsWith("--", StringComparison.Ordinal))
        {
            string name = rest[index];
            if (name is not ("--warmup" or "--passes" or "--options"))
            {
                stderr.WriteLine("unknown option " + name);
                return 2;
            }

            if (!seen.Add(name))
            {
                stderr.WriteLine("repeated option " + name);
                return 2;
            }

            if (index + 1 >= rest.Length)
            {
                stderr.WriteLine(Usage);
                return 2;
            }

            string value = rest[index + 1];
            index += 2;
            if (name == "--options")
            {
                options = value;
                continue;
            }

            if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
            {
                stderr.WriteLine(name + " is not an integer: " + value);
                return 2;
            }

            if (name == "--warmup")
            {
                warmup = number;
            }
            else
            {
                passes = number;
            }
        }

        if (warmup is null || passes is null || options is null)
        {
            stderr.WriteLine(Usage);
            return 2;
        }

        // The native tools accept only the literal {}, so the managed side refuses every other spelling too.
        if (!entry.TakesOptions && options != "{}")
        {
            stderr.WriteLine("row " + row + " takes no options: " + options);
            return 2;
        }

        if (passes < 1)
        {
            stderr.WriteLine("--passes must be at least 1");
            return 2;
        }

        if (warmup < 0)
        {
            stderr.WriteLine("--warmup must be at least 0");
            return 2;
        }

        string[] files = rest[index..];
        if (files.Length == 0)
        {
            stderr.WriteLine("no input files");
            return 2;
        }

        RowResult result;
        try
        {
            var inputs = new List<byte[]>(files.Length);
            foreach (string file in files)
            {
                inputs.Add(File.ReadAllBytes(file));
            }

            result = entry.RunAsync(inputs, options, warmup.Value, passes.Value, stdout).GetAwaiter().GetResult();
        }
        catch (BenchUsageException e)
        {
            stderr.WriteLine(e.Message);
            return 2;
        }
        catch (Exception e)
        {
            stderr.WriteLine(e.GetType().Name + ": " + e.Message);
            return 1;
        }

        stdout.WriteLine(ToJson(row, result));
        return 0;
    }

    private static string ToJson(string row, RowResult result)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("row", row);
            json.WriteString("side", "managed");
            WriteTimes(json, "passesMs", result.PassesMs);
            if (result.WarmupMs is not null)
            {
                WriteTimes(json, "warmupMs", result.WarmupMs);
            }

            json.WriteString("checksum", result.Checksum);
            if (result.BytesOut is null)
            {
                json.WriteNull("bytesOut");
            }
            else
            {
                json.WriteStartArray("bytesOut");
                foreach (long size in result.BytesOut)
                {
                    json.WriteNumberValue(size);
                }

                json.WriteEndArray();
            }

            if (result.AllocBytesPerOp is double alloc)
            {
                json.WriteNumber("allocBytesPerOp", alloc);
            }

            if (result.CpuSecondsPerPass is double cpu)
            {
                json.WriteNumber("cpuSecondsPerPass", cpu);
            }

            json.WriteString("runtime", RuntimeInformation.FrameworkDescription);
            json.WriteBoolean("aot", System.Runtime.JitInfo.GetCompiledMethodCount() == 0);
            json.WriteStartObject("simd");
            json.WriteBoolean("vector128", Vector128.IsHardwareAccelerated);
            json.WriteBoolean("vector256", Vector256.IsHardwareAccelerated);
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static void WriteTimes(Utf8JsonWriter json, string name, double[] times)
    {
        json.WriteStartArray(name);
        foreach (double time in times)
        {
            json.WriteNumberValue(time);
        }

        json.WriteEndArray();
    }
}

internal delegate RowResult RowRunner(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes);

// A data row's runner awaits TimeAsync, and a cold-start runner writes its first-row line to the output it is given.
internal delegate Task<RowResult> AsyncRowRunner(
    IReadOnlyList<byte[]> inputs,
    string options,
    int warmup,
    int passes,
    TextWriter stdout
);

// A runner's refusal of its arguments or input file: the process exits 2, as for a bad command line.
internal sealed class BenchUsageException(string message) : Exception(message);

internal sealed record BenchRow(string Id, AsyncRowRunner RunAsync, bool TakesOptions)
{
    public BenchRow(string Id, RowRunner Run, bool TakesOptions)
        : this(Id, (inputs, options, warmup, passes, _) => Task.FromResult(Run(inputs, options, warmup, passes)), TakesOptions)
    { }
}
