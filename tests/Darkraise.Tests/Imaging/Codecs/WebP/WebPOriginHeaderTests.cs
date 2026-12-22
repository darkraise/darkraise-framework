using System.Text.Json;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// Every file of the WebP codec is either written here (the allowlist, no origin line) or ported from libwebp or
// optimized-routines (an origin line at the pins, and a row of PortedFileHeaderTests' table, which checks the rest of
// its header and its notice).
public sealed class WebPOriginHeaderTests
{
    private const string Folder = "src/Darkraise/Imaging/Codecs/WebP";

    private const string LibWebPOrigin = "// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/";

    private static readonly string[] Written =
    [
        "WebPCodec.cs",
        "WebPEncoderOptions.cs",
        "WebPChunkWalker.cs",
        "WebPFile.cs",
        "WebPCheckpoints.cs",
        "WebPPushSession.cs",
    ];

    private static readonly string[] Partials =
    [
        "src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs",
        "src/Darkraise/IO/Compression/HuffmanCodeBuilder.LibWebP.cs",
    ];

    [Fact]
    public void Every_ported_file_has_its_header()
    {
        string root = RepositoryRoot();
        string mathsOrigin =
            $"// Origin: https://github.com/ARM-software/optimized-routines/blob/{OptimizedRoutinesTag(root)}/math/";
        string[] folder =
        [
            .. Directory.GetFiles(Path.Combine(root, Folder), "*.cs").Select(f => $"{Folder}/{Path.GetFileName(f)}"),
        ];
        foreach (string name in Written)
            Assert.Contains($"{Folder}/{name}", folder);
        HashSet<string> rows = [.. PortedFileHeaderTests.Ported.Select(row => "src/Darkraise/" + row.Path)];

        List<string> faults = [];
        foreach (string file in folder.Concat(Partials).Order(StringComparer.Ordinal))
        {
            string[] lines = File.ReadAllLines(Path.Combine(root, file));
            if (Written.Contains(Path.GetFileName(file)) && file.StartsWith(Folder, StringComparison.Ordinal))
            {
                if (lines.Any(line => line.StartsWith("// Origin:", StringComparison.Ordinal)))
                    faults.Add($"{file}: written here, yet it carries an origin line");
                continue;
            }
            string first = lines.Length > 0 ? lines[0] : "";
            if (
                !first.StartsWith(LibWebPOrigin, StringComparison.Ordinal)
                && !first.StartsWith(mathsOrigin, StringComparison.Ordinal)
            )
                faults.Add($"{file}: line 1 is not a libwebp v1.6.0 or optimized-routines origin line: {first}");
            if (!rows.Contains(file))
                faults.Add($"{file}: no row in PortedFileHeaderTests.Ported");
        }

        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    // The tag of the optimized-routines archive conformance/webp-encode pins (".../refs/tags/<tag>.tar.gz").
    private static string OptimizedRoutinesTag(string root)
    {
        string path = Path.Combine(root, "tests", "assets", "verification", "conformance", "webp-encode", "source.json");
        using JsonDocument source = JsonDocument.Parse(File.ReadAllText(path));
        string url = source
            .RootElement.GetProperty("sources")
            .EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == "optimized-routines")
            .GetProperty("url")
            .GetString()!;
        const string marker = "/refs/tags/";
        string tag = url[(url.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
        return tag[..tag.IndexOf(".tar.gz", StringComparison.Ordinal)];
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
