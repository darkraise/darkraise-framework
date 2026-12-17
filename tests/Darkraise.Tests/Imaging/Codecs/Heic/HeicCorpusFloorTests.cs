using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D13's floor over conformance/heic: every class D6-D8 and the rulings promise has a case, every decoded case keeps
// raw planes for each of its items (HeicCompositionTests needs them), and the corpus stays small. Only cases.json and
// source.json are read, so the test needs no LFS object.
public sealed class HeicCorpusFloorTests
{
    private static readonly string[] Decoded =
    [
        "single",
        "main10",
        "colour-default",
        "colour-vui",
        "colour-nclx",
        "icc",
        "exif",
        "xmp",
        "grid",
        "grid-partial",
        "grid-reversed",
        "iden",
        "alpha",
        "alpha-400",
        "alpha-mpegb",
        "alpha-limited",
        "alpha-prem",
        "alpha-grid",
        "depth",
        "depth-sei",
        "depth-mpegb",
        "depth-10bit",
        "aux-transforms",
        "aux-other",
        "clap",
        "irot",
        "imir",
        "transforms",
        "libheif",
        "heif-enc",
    ];

    private static readonly string[] Refused = ["transform-order", "unsupported", "malformed"];

    [Fact]
    public void Every_promised_class_has_a_case()
    {
        JsonElement[] rows = [.. HeicCorpus.Cases];
        foreach (string name in Decoded)
            Assert.Contains(rows, row => HeicCorpus.Decodes(row) && HeicCorpus.Classes(row).Contains(name));
        foreach (string name in Refused)
            Assert.Contains(rows, row => !HeicCorpus.Decodes(row) && HeicCorpus.Classes(row).Contains(name));
        Assert.Contains(
            rows,
            row =>
                row.GetProperty("expected").TryGetProperty("exception", out JsonElement e)
                && e.GetString() == "MalformedFileException"
        );
        Assert.Contains(
            rows,
            row =>
                row.GetProperty("expected").TryGetProperty("exception", out JsonElement e)
                && e.GetString() == "UnsupportedFormatException"
        );
    }

    [Fact]
    public void Every_decoded_item_keeps_its_raw_planes()
    {
        foreach (JsonElement row in HeicCorpus.Cases.Where(HeicCorpus.Decodes))
        {
            foreach (JsonElement item in row.GetProperty("items").EnumerateArray())
                Assert.True(item.TryGetProperty("raw", out _), $"{row.GetProperty("id")} item {item.GetProperty("item")}");
        }
    }

    [Fact]
    public void The_corpus_stays_under_its_cap()
    {
        using JsonDocument source = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "heic", "source.json")))
        );
        Assert.Equal("commit", source.RootElement.GetProperty("set").GetString());
        // D13: the lane's commit-gate LFS set stays under 25 MB, hevc and hevc-vectors included.
        Assert.InRange(source.RootElement.GetProperty("bytes").GetInt64(), 1, 8_000_000);
    }
}
