using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Benchmarks;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using IccProfileBuilder = Darkraise.Imaging.Testing.IccProfileBuilder;

namespace Darkraise.Tests.Benchmarks;

public sealed class ResampleColourRowTests
{
    private static readonly (string Id, string Native, string Corpus, string Options)[] Rows =
    [
        (
            "resample.lanczos3.down",
            "stb-resize",
            "benchmark.resample",
            """{"filter":"Lanczos3","format":"Rgba8","source":"4000x3000","target":"800x600","linearLight":false}"""
        ),
        (
            "resample.bicubic.down.linear",
            "stb-resize",
            "benchmark.resample",
            """{"filter":"Bicubic","format":"Rgba8","source":"4000x3000","target":"800x600","linearLight":true}"""
        ),
        (
            "resample.mitchell.up",
            "stb-resize",
            "benchmark.resample",
            """{"filter":"Mitchell","format":"Rgba8","source":"800x600","target":"2000x1500","linearLight":false}"""
        ),
        (
            "colour.rgb.matrix",
            "lcms2",
            "benchmark.colour",
            """{"profile":"matrix","source":"Rgb8","target":"Rgb8","size":"4000x3000"}"""
        ),
        (
            "colour.cmyk.table",
            "lcms2",
            "benchmark.colour",
            """{"profile":"table","source":"Cmyk8","target":"Rgb8","size":"4000x3000"}"""
        ),
        (
            "colour.rgb.table16",
            "lcms2",
            "benchmark.colour",
            """{"profile":"table","source":"Rgb16","target":"Rgb16","size":"4000x3000"}"""
        ),
    ];

    [Fact]
    public void The_six_rows_are_registered()
    {
        using JsonDocument table = RowsJson();
        List<JsonElement> rows =
        [
            .. table
                .RootElement.GetProperty("rows")
                .EnumerateArray()
                .Where(row =>
                    row.GetProperty("id").GetString() is { } id
                    && (
                        id.StartsWith("resample.", StringComparison.Ordinal) || id.StartsWith("colour.", StringComparison.Ordinal)
                    )
                ),
        ];

        Assert.Equal(Rows.Select(row => row.Id), rows.Select(row => row.GetProperty("id").GetString()));
        foreach (var (row, expected) in rows.Zip(Rows))
        {
            Assert.Equal(expected.Corpus, row.GetProperty("corpus").GetString());
            Assert.Equal(expected.Native, row.GetProperty("native").GetString());
            Assert.Equal(expected.Id[(expected.Id.IndexOf('.') + 1)..], row.GetProperty("operation").GetString());
            Assert.Equal("self", row.GetProperty("compare").GetString());
            Assert.Equal(2.0, row.GetProperty("bar").GetDouble());
            Assert.False(row.GetProperty("gated").GetBoolean());
            using JsonDocument options = JsonDocument.Parse(expected.Options);
            Assert.True(JsonElement.DeepEquals(options.RootElement, row.GetProperty("options")), expected.Id);
            Assert.Contains(BenchCommand.DefaultRows, entry => entry.Id == expected.Id && entry.TakesOptions);
        }

        JsonElement natives = table.RootElement.GetProperty("natives");
        Assert.Equal("tools/benchmarks/resample_bench.c", natives.GetProperty("stb-resize").GetProperty("source").GetString());
        Assert.Equal("tools/benchmarks/colour_bench.c", natives.GetProperty("lcms2").GetProperty("source").GetString());
    }

    [Fact]
    public void Each_row_runs_and_repeats_its_checksum()
    {
        var random = new Random(20261209);
        List<byte[]> resampleInputs = [Pam(1000, 750, "RGB_ALPHA", 255, random), Pam(200, 150, "RGB_ALPHA", 255, random)];
        List<byte[]> colourInputs =
        [
            Pam(1000, 750, "RGB", 255, random),
            Pam(1000, 750, "CMYK", 255, random),
            Pam(1000, 750, "RGB", 65535, random),
            ColorProfile.AdobeRgbCompatible.ToIcc().ToArray(),
            IccProfileBuilder.CmykTable(withB2A: false).Build(),
            IccProfileBuilder.RgbTable(4).Build(),
        ];

        foreach (var (id, _, _, text) in Rows)
        {
            JsonObject options = JsonNode.Parse(text)!.AsObject();
            string sizeKey = options.ContainsKey("size") ? "size" : "source";
            options[sizeKey] = options[sizeKey]!.GetValue<string>() == "800x600" ? "200x150" : "1000x750";
            string target = (string)options[id.StartsWith("resample.", StringComparison.Ordinal) ? "format" : "target"]!;
            string targetSize = id.StartsWith("resample.", StringComparison.Ordinal)
                ? (string)options["target"]!
                : (string)options[sizeKey]!;
            bool resample = id.StartsWith("resample.", StringComparison.Ordinal);

            var checksums = new List<string>();
            for (int run = 0; run < 2; run++)
            {
                string? raw = null;
                RowResult result = resample
                    ? ResampleRows.Run(resampleInputs, options.ToJsonString(), 0, 1, buffer => raw = Inspect(buffer))
                    : ColourRows.Run(colourInputs, options.ToJsonString(), 0, 1, buffer => raw = Inspect(buffer));

                Assert.Equal($"{targetSize} {target} {result.Checksum}", raw);
                Assert.Single(result.PassesMs);
                Assert.Null(result.BytesOut);
                checksums.Add(result.Checksum);
            }

            Assert.Equal(checksums[0], checksums[1]);
        }
    }

    // The size, the format's name and the checksum of the buffer's rows without padding.
    private static string Inspect(PixelBuffer buffer)
    {
        int rowBytes = buffer.Width * buffer.Format.BytesPerPixel(0);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return $"{buffer.Width}x{buffer.Height} {buffer.Format} {Checksum.OfBytes(bytes)}";
    }

    private static byte[] Pam(int width, int height, string tupleType, int maxValue, Random random)
    {
        int depth = tupleType switch
        {
            "RGB" => 3,
            _ => 4,
        };
        string header = $"P7\nWIDTH {width}\nHEIGHT {height}\nDEPTH {depth}\nMAXVAL {maxValue}\nTUPLTYPE {tupleType}\nENDHDR\n";
        int sampleBytes = maxValue > 255 ? 2 : 1;
        byte[] pam = new byte[header.Length + width * height * depth * sampleBytes];
        Encoding.ASCII.GetBytes(header, pam);
        Span<byte> samples = pam.AsSpan(header.Length);
        for (int i = 0; i < samples.Length; i += sampleBytes)
        {
            int value = random.Next(maxValue + 1);
            if (sampleBytes == 2)
                BinaryPrimitives.WriteUInt16BigEndian(samples[i..], (ushort)value);
            else
                samples[i] = (byte)value;
        }

        return pam;
    }

    private static JsonDocument RowsJson()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Darkraise", "Darkraise.csproj")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "tests", "Darkraise.Benchmarks", "rows.json")));
    }
}
