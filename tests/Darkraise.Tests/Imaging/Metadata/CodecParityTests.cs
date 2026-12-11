using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The codecs keep their own JPEG, PNG, WebP and GIF walkers; A36 holds them to the module's blocks and orientation.
public sealed class CodecParityTests
{
    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.Ordinal)
    {
        ["jpeg"] = ".jpg",
        ["png"] = ".png",
        ["webp"] = ".webp",
        ["gif"] = ".gif",
    };

    private static ReadOnlySpan<byte> RawProfileKeyword => "Raw profile type "u8;

    public static IEnumerable<TheoryDataRow<string>> Files() =>
        Corpus
            .Value.Cases.Where(c => Extensions.ContainsKey(c.Container))
            .Select(c => c.File)
            .Distinct(StringComparer.Ordinal)
            .Select(f => new TheoryDataRow<string>(f));

    [Theory]
    [MemberData(nameof(Files))]
    public void Codec_and_module_agree(string file)
    {
        switch (Corpus.Value.Availability(file))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
        MetadataReadCase row = Corpus.Value.Cases.First(c => c.File == file);
        byte[] bytes = File.ReadAllBytes(MetadataCorpus.Path(file));
        using IByteSource source = ByteSource.FromMemory(bytes);
        ImageInfo codec;
        try
        {
            codec = CodecRegistry
                .CreateDefault()
                .Identify(
                    source,
                    extensionHint: Extensions[row.Container],
                    cancellationToken: TestContext.Current.CancellationToken
                );
        }
        catch (FileFormatException e) when (row.Id.StartsWith("bad-", StringComparison.Ordinal))
        {
            Assert.Skip($"no codec decodes it: {e.GetType().Name}: {e.Message}");
            return;
        }

        ContainerScan scan = MetadataReader.Scan(source, MetadataReadOptions.Default, TestContext.Current.CancellationToken);
        ImageMetadata blocks = scan.Set.ToBlocks();

        if (IsPlain(scan, bytes, MetadataKinds.Exif))
            Assert.Equal(blocks.Exif ?? [], codec.Exif ?? []);
        if (IsPlain(scan, bytes, MetadataKinds.Xmp))
            Assert.Equal(blocks.Xmp ?? [], codec.Xmp ?? []);
        if (IsPlain(scan, bytes, MetadataKinds.Icc))
            Assert.Equal(blocks.IccProfile ?? [], codec.IccProfile ?? []);
        Assert.Equal(codec.Orientation, scan.Set.Properties.Orientation);
    }

    // A36's exclusions: JPEG extended XMP (the main packet plus its extension segments) and PNG's ImageMagick raw
    // profiles, which the module reads and the codecs do not.
    private static bool IsPlain(ContainerScan scan, byte[] bytes, MetadataKinds kind)
    {
        var locations = scan.Blocks.Where(b => (b.Kind & kind) != 0).ToList();
        if (kind == MetadataKinds.Xmp && locations.Count > 1)
            return false;
        return scan.Set.ContainerId != "png" || !locations.Any(l => IsRawProfile(bytes, l.Offset));
    }

    // A PNG text chunk (length, type, then the keyword) whose keyword names a raw profile.
    private static bool IsRawProfile(byte[] png, long chunk)
    {
        int keyword = checked((int)chunk + 8);
        string type = Encoding.ASCII.GetString(png, (int)chunk + 4, 4);
        return type is "tEXt" or "zTXt" or "iTXt"
            && png.Length >= keyword + RawProfileKeyword.Length
            && png.AsSpan(keyword, RawProfileKeyword.Length).SequenceEqual(RawProfileKeyword);
    }
}
