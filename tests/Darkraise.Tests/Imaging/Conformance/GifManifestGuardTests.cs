using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;

namespace Darkraise.Imaging.Tests.Conformance;

// The conformance/gif corpus as the GIF tests read it: the manifest, the ids source.json excludes, and a case's file
// (null while Git LFS has not fetched it).
internal static class GifCorpus
{
    private static readonly Lazy<ConformanceManifest> LazyManifest = new(() => ConformanceManifest.Load(Path("manifest.json")));
    private static readonly Lazy<string[]> LazyExcluded = new(LoadExcluded);

    public static ConformanceManifest Manifest => LazyManifest.Value;

    public static IReadOnlyList<string> Excluded => LazyExcluded.Value;

    public static string Path(string relative) => VerificationAssets.Path(System.IO.Path.Combine("conformance", "gif", relative));

    public static byte[]? Read(ConformanceCase row)
    {
        byte[] bytes = File.ReadAllBytes(Path(row.Input));
        return bytes.AsSpan().StartsWith("version https://git-lfs"u8) ? null : bytes;
    }

    public static byte[]? Read(string id) => Read(Manifest.Cases.Single(c => c.Id == id));

    private static string[] LoadExcluded()
    {
        using JsonDocument source = JsonDocument.Parse(File.ReadAllBytes(Path("source.json")));
        return [.. source.RootElement.GetProperty("excluded").EnumerateArray().Select(e => e.GetProperty("id").GetString()!)];
    }
}

[Trait("Category", "Conformance")]
public sealed class GifManifestGuardTests
{
    private static readonly string[] Probes =
    [
        "d7-a-notrans-global",
        "d7-a-notrans-noglobal",
        "d7-a-trans",
        "d7-b-previous-first",
        "d7-b-disposal-4",
        "d7-b-disposal-5",
        "d7-b-disposal-6",
        "d7-b-disposal-7",
        "d7-c-zero-width",
        "d7-c-zero-height",
        "d7-c-tiny-screen",
        "d7-d1-first-outside",
        "d7-d1-87a-not-screen",
        "d7-d2-later-outside",
        "d7-d3-zero-side",
        "d7-e-no-table",
        "d7-f-index-past",
        "d7-f-transparent-past",
        "d7-g-code-size-0",
        "d7-g-code-size-9",
        "d7-g-code-size-10",
        "d7-g-code-size-11",
        "d7-g-code-size-12",
        "d7-g-code-size-255",
        "d7-h-early-end",
        "d7-h-invalid-code",
        "d7-h-data-past-end",
        "d7-i-version-88a",
        "d7-i-version-90a",
        "d7-j-unknown-block",
        "d7-k-netscape-0",
        "d7-k-netscape-1",
        "d7-k-netscape-3",
        "d7-k-animexts-3",
        "d7-l-gce-no-image",
        "d7-l-plain-text",
        "d7-m-in-extension",
        "d7-m-in-local-table",
        "d7-m-before-code-size",
        "d7-m-in-data",
        "d7-m-partial-sub-block",
    ];

    private static readonly string[] Singles =
    [
        "region-1x1",
        "outside-partly",
        "outside-wholly",
        "codesize-growth-12",
        "clear-mid",
        "no-leading-clear",
        "version-87a",
        "version-89a",
        "loop-none",
        "loop-0",
        "loop-3",
        "delay-0",
        "delay-1",
        "delay-65535",
        "xmp-trailer",
        "xmp-no-trailer",
        "icc",
        "warn-truncated",
        "warn-corrupt-frame-data",
        "warn-unknown-block",
    ];

    private static readonly int[] TableSizes = [2, 4, 8, 16, 32, 64, 128, 256];

    private static readonly int[] Heights = [1, 2, 3, 4, 5, 6, 7, 8, 9, 33];

    [Fact]
    public void Manifest_covers_every_group()
    {
        var cases = GifCorpus.Manifest.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var ids = cases.Union(GifCorpus.Excluded).ToHashSet(StringComparer.Ordinal);

        var expected = new List<string>(Probes);
        expected.AddRange(Singles);
        foreach (string kind in new[] { "global", "local" })
            expected.AddRange(TableSizes.Select(n => $"table-{kind}-{n}"));
        foreach (string kind in new[] { "seq", "interlace" })
            expected.AddRange(Heights.Select(h => $"{kind}-h{h}"));
        for (int a = 0; a < 8; a++)
        for (int b = 0; b < 8; b++)
        for (int t = 0; t < 2; t++)
            expected.Add($"dispose-{a}-{b}-t{t}");

        Assert.Subset(ids, expected.ToHashSet(StringComparer.Ordinal));
        Assert.Contains(ids, id => id.StartsWith("region-edge-", StringComparison.Ordinal));
        Assert.DoesNotContain(GifCorpus.Excluded, cases.Contains);
        Assert.DoesNotContain(GifCorpus.Manifest.Cases, c => c.Pending is not null);
    }

    // A2: the runner's agreement compares frame count, animation and pixel format only, so XMP, ICC and the structural
    // warnings are compared here; Identify must decode no LZW data.
    [Fact]
    public void Identify_agrees_with_decode_on_every_case()
    {
        var codec = new GifCodec();
        var failures = new List<string>();
        int compared = 0;
        foreach (ConformanceCase row in GifCorpus.Manifest.Cases.Where(c => c.Outcome == "decode"))
        {
            if (GifCorpus.Read(row) is not { } file)
                continue;
            compared++;
            using IByteSource source = ByteSource.FromMemory(file);
            int created = GifFrameDecoder.LzwDecodersCreated;
            ImageInfo identified = codec.Identify(source, DecodeLimits.Default, Ct);
            if (GifFrameDecoder.LzwDecodersCreated != created)
                failures.Add($"{row.Id}: Identify created {GifFrameDecoder.LzwDecodersCreated - created} LZW decoders");
            ImageInfo decoded = codec.Decode(source, new DecodeRequest(), new NullSink(), Ct);
            ImageInfo frames = codec.DecodeFrames(source, new DecodeRequest(), new NullFrames(), Ct);
            Compare(row.Id, identified, decoded, "Decode", failures);
            Compare(row.Id, identified, frames, "DecodeFrames", failures);
        }
        if (compared == 0)
            Assert.Skip("the conformance/gif cases are not fetched from Git LFS");
        Assert.Empty(failures);
    }

    private static void Compare(string id, ImageInfo identified, ImageInfo other, string call, List<string> failures)
    {
        string[] structural =
        [
            .. other.Warnings.Where(w => w.Code != "gif.corrupt-frame-data").Select(w => $"{w.Code}: {w.Message}"),
        ];
        string[] identifyWarnings = [.. identified.Warnings.Select(w => $"{w.Code}: {w.Message}")];
        if (identified.FrameCount != other.FrameCount)
            failures.Add($"{id}: {call} FrameCount {other.FrameCount}, Identify {identified.FrameCount}");
        if (!Equals(identified.Animation, other.Animation))
            failures.Add($"{id}: {call} Animation {other.Animation}, Identify {identified.Animation}");
        if (identified.PixelFormat != other.PixelFormat)
            failures.Add($"{id}: {call} PixelFormat {other.PixelFormat}, Identify {identified.PixelFormat}");
        if (!Same(identified.Xmp, other.Xmp))
            failures.Add($"{id}: {call} XMP differs from Identify's");
        if (!Same(identified.IccProfile, other.IccProfile))
            failures.Add($"{id}: {call} ICC profile differs from Identify's");
        if (!structural.SequenceEqual(identifyWarnings))
        {
            failures.Add(
                $"{id}: {call} structural warnings [{string.Join("; ", structural)}], Identify [{string.Join("; ", identifyWarnings)}]"
            );
        }
    }

    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}
