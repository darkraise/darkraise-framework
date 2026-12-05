using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The conformance/webp manifest against the groups webp_generate.py writes, the Ruling 17 record and source.json.
[Trait("Category", "Conformance")]
public sealed class WebPManifestGuardTests
{
    private const string Register = "docs/dforge/registers/2026-12-05-webp-codec.md";

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static string RepositoryRoot() => Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));

    // The case ids of each matrix group; an entry ending in '-' names a prefix.
    private static IEnumerable<string> Groups()
    {
        foreach (int q in new[] { 0, 50, 100 })
            for (int m = 0; m <= 6; m++)
                yield return $"lossy-q{q}-m{m}";
        for (int s = 1; s <= 4; s++)
            yield return $"lossy-seg{s}";
        foreach (string kind in new[] { "simple", "strong" })
            for (int s = 0; s <= 7; s++)
                yield return $"lossy-filter-{kind}-s{s}";
        foreach (int p in new[] { 1, 2, 4, 8 })
            yield return $"lossy-part{p}";
        foreach (int c in new[] { 0, 1 })
        foreach (string f in new[] { "none", "h", "v", "grad" })
            yield return $"alpha-c{c}-f{f}";
        yield return "alpha-levels";
        foreach (string t in new[] { "predictor", "crosscolor", "subgreen", "palette" })
            yield return $"lossless-{t}";
        foreach (int c in new[] { 0, 4, 10 })
            yield return $"lossless-cache{c}";
        foreach (int p in new[] { 2, 4, 16, 256 })
            yield return $"lossless-pal{p}";
        yield return "size-";
        yield return "vp8x-";
        foreach (int b in new[] { 0, 1 })
        foreach (int d in new[] { 0, 1 })
            yield return $"anim-blend{b}-dispose{d}";
        yield return "anim-edge-";
        yield return "anim-keyframes";
        yield return "anim-identical";
        foreach (string m in new[] { "icc", "exif", "exif-prefix", "xmp", "all" })
            yield return $"meta-{m}";
        foreach (string w in new[] { "lossy", "lossless", "alpha" })
            yield return $"warn-truncated-{w}";
    }

    private static JsonDocument Record() =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepositoryRoot(), "tools", "conformance", "webp_ruling17.json")));

    public static IEnumerable<TheoryDataRow<string>> GroupsAndRows()
    {
        foreach (string group in Groups())
            yield return new TheoryDataRow<string>($"group {group}");
        using JsonDocument record = Record();
        foreach (JsonProperty row in record.RootElement.EnumerateObject())
        {
            if (row.Name != "ruling14" && row.Value.GetProperty("verdict").GetString() == "as expected")
                yield return new TheoryDataRow<string>($"row {row.Name}");
        }
    }

    [Theory]
    [MemberData(nameof(GroupsAndRows))]
    public void Every_group_has_a_case(string item)
    {
        string[] ids = [.. Manifest.Value.Cases.Select(c => c.Id)];
        if (item.StartsWith("group ", StringComparison.Ordinal))
        {
            string group = item["group ".Length..];
            Assert.Contains(ids, id => group.EndsWith('-') ? id.StartsWith(group, StringComparison.Ordinal) : id == group);
            return;
        }
        using JsonDocument record = Record();
        string[] probes =
        [
            .. record
                .RootElement.GetProperty(item["row ".Length..])
                .GetProperty("probes")
                .EnumerateArray()
                .Select(p => p.GetString()!),
        ];
        Assert.Contains(ids, probes.Contains);
    }

    [Fact]
    public void Damaged_cases_carry_only_decodable_warnings()
    {
        foreach (ConformanceCase row in Manifest.Value.Cases.Where(c => c.Warnings is { Count: > 0 }))
        {
            Assert.True(row.Outcome == "decode", $"{row.Id} carries warnings but is refused");
            Assert.True(row.Frames is null, $"{row.Id} carries warnings but is an animation");
        }

        string[] registerRows = File.ReadAllLines(Path.Combine(RepositoryRoot(), Register));
        using JsonDocument source = JsonDocument.Parse(File.ReadAllBytes(Corpus("source.json")));
        JsonElement[] excluded = [.. source.RootElement.GetProperty("excluded").EnumerateArray()];
        Assert.NotEmpty(excluded);
        foreach (JsonElement entry in excluded)
        {
            string id = entry.GetProperty("id").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("reason").GetString()), $"{id} has no reason");
            int number = entry.GetProperty("register").GetInt32();
            Assert.Contains(registerRows, line => line.StartsWith($"| {number} | {id}:", StringComparison.Ordinal));
            Assert.DoesNotContain(Manifest.Value.Cases, c => c.Id == id);
        }
    }

    [Fact]
    public void Frames_rows_carry_delay_ticks()
    {
        ConformanceCase[] animations = [.. Manifest.Value.Cases.Where(c => c.Frames is not null)];
        Assert.NotEmpty(animations);
        int compared = 0;
        foreach (ConformanceCase row in animations)
        {
            Assert.NotNull(row.LoopCount);
            Assert.Equal(row.Frames!.Count, row.DelayTicks?.Count);
            byte[] file = File.ReadAllBytes(Corpus(row.Input));
            if (file.AsSpan().StartsWith("version https://git-lfs"u8))
                continue;
            compared++;
            (int loop, List<long> durationsMs) = ReadAnimation(file);
            Assert.Equal(loop, row.LoopCount);
            Assert.Equal(durationsMs.Select(ms => ms * 10_000), row.DelayTicks!);
        }
        if (compared == 0)
            Assert.Skip("the conformance/webp cases are not fetched from Git LFS");
    }

    // The ANIM loop count and the duration of every ANMF frame libwebp decodes (one holding a VP8 or VP8L bitstream).
    private static (int Loop, List<long> DurationsMs) ReadAnimation(byte[] file)
    {
        int loop = -1;
        var durations = new List<long>();
        for (int at = 12; at + 8 <= file.Length; )
        {
            string fourCc = System.Text.Encoding.ASCII.GetString(file, at, 4);
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            ReadOnlySpan<byte> payload = file.AsSpan(at + 8, Math.Min(size, file.Length - at - 8));
            if (fourCc == "ANIM" && loop < 0)
                loop = BinaryPrimitives.ReadUInt16LittleEndian(payload[4..]);
            if (fourCc == "ANMF" && HoldsBitstream(payload[16..]))
                durations.Add(payload[12] | payload[13] << 8 | payload[14] << 16);
            at += 8 + size + (size & 1);
        }
        return (loop, durations);
    }

    private static bool HoldsBitstream(ReadOnlySpan<byte> frame)
    {
        for (int at = 0; at + 8 <= frame.Length; )
        {
            if (frame.Slice(at, 4).SequenceEqual("VP8 "u8) || frame.Slice(at, 4).SequenceEqual("VP8L"u8))
                return true;
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(frame[(at + 4)..]);
            at += 8 + size + (size & 1);
        }
        return false;
    }
}
