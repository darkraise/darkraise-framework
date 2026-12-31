using System.IO.Compression;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// The .dfp files darkfoto's engine wrote before it moved into the framework (spec §3.4), under
/// <c>assets/verification/corpus/dfp-premove</c>: each <c>&lt;name&gt;.dfp</c> and the
/// <c>&lt;name&gt;.rewrite.dfp</c> the same build wrote after opening it. A build that opens the
/// original and saves it must write the rewrite again.
/// </summary>
internal static class PreMoveDfp
{
    internal static string Directory() => VerificationAssets.Path("corpus/dfp-premove");

    internal static string Original(string name) => Path.Combine(Directory(), $"{name}.dfp");

    internal static string Rewrite(string name) => Path.Combine(Directory(), $"{name}.rewrite.dfp");

    internal static async Task RewriteAsync(EngineRuntime engine, string source, string destination, CancellationToken ct)
    {
        var opened = await engine.Documents.OpenAsync(source, ct: ct);
        try
        {
            await engine.Documents.SaveAsync(opened.Document, destination, ct: ct);
        }
        finally
        {
            await engine.Documents.CloseAsync(opened.Document.Id);
        }
    }

    // Every entry byte for byte, except the preview, which is compared as decoded pixels, and the tiles of zeros in the
    // manifest's tile map: the pre-move build listed them, and a reader takes a tile that is not listed as zeros. Zip entry
    // timestamps are not entry content, so the save time never takes part. Every differing entry is
    // reported together: the pattern says whether the engine or the runtime's zlib changed.
    internal static void AssertSamePackage(string expectedPath, string actualPath)
    {
        using var expected = ZipFile.OpenRead(expectedPath);
        using var actual = ZipFile.OpenRead(actualPath);
        Assert.Equal(expected.Entries.Select(e => e.FullName), actual.Entries.Select(e => e.FullName));
        var differing = new List<string>();
        foreach (var entry in expected.Entries)
        {
            byte[] want = ReadAll(entry);
            byte[] got = ReadAll(actual.GetEntry(entry.FullName)!);
            if (entry.FullName == "preview.png")
            {
                var a = Testing.Png.Decode(want);
                var b = Testing.Png.Decode(got);
                if (
                    (a.Width, a.Height, a.Channels, a.Depth) != (b.Width, b.Height, b.Channels, b.Depth)
                    || !a.Data.AsSpan().SequenceEqual(b.Data)
                )
                    differing.Add(entry.FullName);
            }
            else if (entry.FullName == "manifest.json")
            {
                if (WithoutZeroTiles(want) != JsonNode.Parse(got)!.ToJsonString())
                    differing.Add(entry.FullName);
            }
            else if (!want.AsSpan().SequenceEqual(got))
            {
                differing.Add(entry.FullName);
            }
        }
        Assert.True(differing.Count == 0, $"entries differ: {string.Join(", ", differing)}");
    }

    private static string WithoutZeroTiles(byte[] manifest)
    {
        JsonNode root = JsonNode.Parse(manifest)!;
        root["tileMap"]!["entries"]!
            .AsArray()
            .RemoveAll(tile => (string?)tile!["encoding"] == "Uniform" && (ulong)tile["uniformValue"]! == 0);
        return root.ToJsonString();
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
