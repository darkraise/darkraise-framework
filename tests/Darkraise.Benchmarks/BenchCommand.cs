using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Benchmarks;

internal static class BenchCommand
{
    private const string Usage = "usage: darkraise-bench list | run <row> --warmup <w> --passes <p> --options <json> <file>...";

    private static readonly (string Id, Func<CodecRegistry, IReadOnlyList<byte[]>, int, int, RowResult> Run)[] Rows =
    [
        (PngDecodeRow.Id, PngDecodeRow.Run),
        (PngEncodeRow.Id, PngEncodeRow.Run),
    ];

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        switch (args)
        {
            case ["list"]:
                foreach (var (id, _) in Rows)
                {
                    stdout.WriteLine(id);
                }

                return 0;
            case ["run", string row, .. var rest]:
                return RunRow(row, rest, stdout, stderr);
            default:
                stderr.WriteLine(Usage);
                return 2;
        }
    }

    private static int RunRow(string row, string[] rest, TextWriter stdout, TextWriter stderr)
    {
        int rowIndex = Array.FindIndex(Rows, candidate => candidate.Id == row);
        if (rowIndex < 0)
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

        if (options != "{}")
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

            var registry = CodecRegistry.CreateDefault();
            result = Rows[rowIndex].Run(registry, inputs, warmup.Value, passes.Value);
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
            json.WriteStartArray("passesMs");
            foreach (double pass in result.PassesMs)
            {
                json.WriteNumberValue(pass);
            }

            json.WriteEndArray();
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

            json.WriteString("runtime", RuntimeInformation.FrameworkDescription);
            json.WriteBoolean("aot", !RuntimeFeature.IsDynamicCodeSupported);
            json.WriteStartObject("simd");
            json.WriteBoolean("vector128", Vector128.IsHardwareAccelerated);
            json.WriteBoolean("vector256", Vector256.IsHardwareAccelerated);
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
