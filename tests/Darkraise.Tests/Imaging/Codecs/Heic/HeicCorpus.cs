using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// The conformance/heic rows, their files, raw reference planes and the layer objects a test reads them through.
internal static class HeicCorpus
{
    private static readonly Lazy<JsonDocument> s_cases = new(() =>
        JsonDocument.Parse(
            System.IO.File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "heic", "cases.json")))
        )
    );

    public static IEnumerable<JsonElement> Cases => s_cases.Value.RootElement.GetProperty("cases").EnumerateArray();

    public static TheoryData<string> Ids(Func<JsonElement, bool> where)
    {
        var ids = new TheoryData<string>();
        foreach (JsonElement row in Cases.Where(where))
            ids.Add(row.GetProperty("id").GetString()!);
        return ids;
    }

    public static TheoryData<string> Decoded() => Ids(Decodes);

    public static JsonElement Row(string id) => Cases.Single(row => row.GetProperty("id").GetString() == id);

    public static bool Decodes(JsonElement row) => row.GetProperty("expected").GetProperty("outcome").GetString() == "decode";

    public static HashSet<string> Classes(JsonElement row) =>
        row.GetProperty("classes").EnumerateArray().Select(c => c.GetString()!).ToHashSet(StringComparer.Ordinal);

    public static byte[] File(JsonElement row)
    {
        byte[] file = System.IO.File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "heic", row.GetProperty("file").GetString()!))
        );
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));
        return file;
    }

    // A raw reference plane: 16-bit little-endian samples.
    public static ushort[] Raw(JsonElement row, string name)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "heic", "references", row.GetProperty("id").GetString()!, name))
        );
        return MemoryMarshal.Cast<byte, ushort>(bytes).ToArray();
    }

    public static JsonElement Item(JsonElement row, uint item) =>
        row.GetProperty("items").EnumerateArray().Single(entry => entry.GetProperty("item").GetUInt32() == item);

    public sealed record Opened(HeifImageDescription Description, HeifImageComposer Composer, HeifDecodeBudget Budget);

    public static Opened Open(byte[] file, IHeifCodedImageDecoder? decoder = null)
    {
        var budget = new HeifDecodeBudget(new DecodeLimits());
        HeifImageDescription description = HeifImageReader.Read(
            ByteSource.FromMemory(file),
            budget,
            HeicCodec.UnderstoodProperties,
            CancellationToken.None
        );
        return new Opened(
            description,
            new HeifImageComposer(HeicCodec.FormatId, description, decoder ?? new HevcCodedImageDecoder(), budget),
            budget
        );
    }

    // Every node of the primary's tree and of its auxiliaries' trees, by item id.
    public static Dictionary<uint, HeifImageNode> Nodes(HeifImageDescription description)
    {
        var nodes = new Dictionary<uint, HeifImageNode>();
        Walk(description.Primary, nodes);
        foreach (HeifAuxiliaryItem auxiliary in description.Auxiliaries)
            Walk(auxiliary.Image, nodes);
        return nodes;
    }

    private static void Walk(HeifImageNode node, Dictionary<uint, HeifImageNode> nodes)
    {
        nodes[node.ItemId] = node;
        switch (node)
        {
            case HeifGridNode grid:
                foreach (HeifImageNode tile in grid.Tiles)
                    Walk(tile, nodes);
                break;
            case HeifIdentityNode identity:
                Walk(identity.Source, nodes);
                break;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The corpus's plane references are MD5s."
    )]
    public static string Md5(ReadOnlySpan<ushort> samples) =>
        Convert.ToHexStringLower(MD5.HashData(MemoryMarshal.AsBytes(samples)));

    // The planes' MD5s by channel name, as cases.json names them.
    public static Dictionary<string, string> Md5s(YuvPlanes planes)
    {
        var hashes = new Dictionary<string, string> { ["y"] = Md5(planes.Y) };
        if (planes.U is not null)
        {
            hashes["u"] = Md5(planes.U);
            hashes["v"] = Md5(planes.V);
        }

        return hashes;
    }

    // Delivered gray samples widened to 16 bits, as the references hash them.
    public static ushort[] GraySamples(MemoryPixelSink sink)
    {
        if (sink.Header!.Format == Darkraise.Imaging.Pixels.PixelFormat.Gray16)
            return MemoryMarshal.Cast<byte, ushort>(sink.Pixels).ToArray();
        return [.. sink.Pixels.Select(b => (ushort)b)];
    }
}
