using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D11: the codec's blocks equal the metadata module's ToBlocks, read with WicTiffCodec's options, entry by entry, apart
// from the five stated differences: no entry of a type classic TIFF lacks, no maker note, no IPTC from Photoshop
// resources, no EXIF that holds only resolution tags, and no IPTC padding when the data sets walk cleanly. The codec
// keeps one entry per tag, which the comparison takes as the module's first.
public sealed class TiffMetadataTests
{
    private static readonly MetadataReadOptions Options = new()
    {
        Limits = MetadataLimits.Default with
        {
            MaxBlockBytes = Math.Min(MetadataLimits.Default.MaxBlockBytes, DecodeLimits.Default.MaxMetadataBytes),
            MaxTotalBytes = Math.Min(MetadataLimits.Default.MaxTotalBytes, DecodeLimits.Default.MaxMetadataBytes),
        },
    };

    private static readonly byte[] Iim =
    [
        0x1C,
        0x02,
        0x00,
        0x00,
        0x02,
        0x00,
        0x04,
        0x1C,
        0x02,
        0x05,
        0x00,
        0x03,
        0x61,
        0x62,
        0x63,
    ];

    public static TheoryData<string, string> IdentifiedRows() =>
        TiffCorpus.Rows(c => c.Outcome == "decode" || TiffCorpus.RefusedAtDecode(c));

    public static TheoryData<string> CraftedFiles() => [.. Crafted.Keys];

    [Theory]
    [MemberData(nameof(IdentifiedRows))]
    public void A_corpus_file_has_the_module_s_blocks(string set, string id) =>
        AssertSameAsModule(TiffCorpus.Input(set, TiffCorpus.Case(set, id)));

    [Theory]
    [MemberData(nameof(CraftedFiles))]
    public void A_crafted_file_has_the_module_s_blocks(string name) => AssertSameAsModule(Crafted[name]());

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_exif_block_holds_page_0_s_photo_tags_and_its_three_directories(bool little, bool bigTiff)
    {
        ImageInfo info = TiffIdentifyTests.Identify(ExifFile(little, bigTiff));
        ExifData exif = Parse(info.Exif)!;

        Assert.Equal([271, 272, 274, 282, 283, 296, 305, 34665, 34853], exif.Ifd0.Entries.Select(e => (int)e.Tag));
        Assert.Equal([33434, 36867, 37510, 40965], exif.ExifIfd!.Entries.Select(e => (int)e.Tag));
        Assert.Equal([1], exif.Interop!.Entries.Select(e => (int)e.Tag));
        Assert.Equal([0, 2], exif.Gps!.Entries.Select(e => (int)e.Tag));
        Assert.Null(exif.Ifd1);
    }

    [Fact]
    public void Exif_that_holds_only_resolution_tags_is_left_out()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(2, 2)).Rational(282, 72, 1).Rational(283, 72, 1).Short(296, 2);
        Assert.Null(TiffIdentifyTests.Identify(tiff.Build()).Exif);

        tiff.Chain[0].Ascii(305, "darkraise");
        Assert.NotNull(TiffIdentifyTests.Identify(tiff.Build()).Exif);
    }

    [Fact]
    public void Iptc_loses_its_padding_only_when_its_data_sets_end_cleanly()
    {
        Assert.Equal(Iim, TiffIdentifyTests.Identify(IptcFile([.. Iim, 0])).Iptc);
        byte[] unclean = [.. Iim, 7];
        Assert.Equal(unclean, TiffIdentifyTests.Identify(IptcFile(unclean)).Iptc);
        byte[] four = [.. Iim, 0, 0, 0, 0, 0];
        Assert.Equal(four, TiffIdentifyTests.Identify(IptcFile(four)).Iptc);
    }

    [Theory]
    [InlineData("exif-pointer-past-the-file")]
    [InlineData("exif-pointer-of-type-short")]
    [InlineData("exif-pointer-to-ifd0")]
    [InlineData("gps-pointer-to-the-exif-directory")]
    [InlineData("interop-pointer-past-the-file")]
    [InlineData("exif-value-past-the-file")]
    [InlineData("icc-past-the-file")]
    public void Broken_metadata_is_left_out_with_a_reason_and_the_page_still_identifies(string name)
    {
        byte[] file = Crafted[name]();
        Assert.Equal(4, TiffIdentifyTests.Identify(file).Width);
        string? reason = Read(file).Ignored;
        Assert.NotNull(reason);
        Assert.Equal([new DecodeWarning("tiff.metadata-ignored", reason)], DecodeWarnings(file));
    }

    [Theory]
    [InlineData("maker-note")]
    [InlineData("bigtiff-long8-entry")]
    [InlineData("unknown-type-entry")]
    [InlineData("duplicate-tags")]
    [InlineData("exif-gps-interop-le")]
    public void Sound_metadata_the_block_does_not_carry_gives_no_reason(string name)
    {
        byte[] file = Crafted[name]();
        Assert.Null(Read(file).Ignored);
        Assert.Empty(DecodeWarnings(file));
    }

    [Fact]
    public void An_exif_value_over_one_mebibyte_is_left_out_as_the_module_leaves_it_out()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Bytes(37510, 7, new byte[1_048_577]);
        byte[] file = tiff.Build();

        AssertSameAsModule(file);
        Assert.DoesNotContain(Parse(TiffIdentifyTests.Identify(file).Exif)!.Ifd0.Entries, e => e.Tag == 37510);
    }

    private static readonly Dictionary<string, Func<byte[]>> Crafted = new()
    {
        ["exif-gps-interop-le"] = () => ExifFile(little: true),
        ["exif-gps-interop-be"] = () => ExifFile(little: false),
        ["exif-gps-interop-bigtiff"] = () => ExifFile(little: true, bigTiff: true),
        ["exif-gps-interop-bigtiff-be"] = () => ExifFile(little: false, bigTiff: true),
        ["xmp-icc-iptc"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4))
                .Bytes(700, 1, Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF/></x:xmpmeta>"))
                .Bytes(34675, 7, [.. Enumerable.Range(0, 300).Select(i => (byte)i)])
                .Bytes(33723, 4, [.. Iim, 0]);
            return tiff.Build();
        },
        ["iptc-unclean"] = () => IptcFile([.. Iim, 9]),
        ["irb-iptc"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Bytes(34377, 7, Irb(Iim)).Ascii(305, "darkraise");
            return tiff.Build();
        },
        ["maker-note"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory exif = tiff.NewDirectory()
                .Ascii(36867, "2026:12:22 10:00:00")
                .Bytes(37500, 7, Encoding.ASCII.GetBytes("ACME\0maker note bytes"));
            tiff.Add(tiff.Page(4, 4)).Ascii(271, "ACME").Pointer(34665, exif);
            return tiff.Build();
        },
        ["bigtiff-long8-entry"] = () =>
        {
            var tiff = new TiffTestFile(little: true, bigTiff: true);
            tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Entry(50_000, 16, [123_456_789_012UL]);
            return tiff.Build();
        },
        ["unknown-type-entry"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Raw(50_001, 14, 1, 0xDEADBEEF);
            return tiff.Build();
        },
        ["duplicate-tags"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Ascii(305, "first").Ascii(305, "second").Ascii(315, "artist");
            return tiff.Build();
        },
        ["unsorted-tags"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory page = tiff.NewDirectory().Ascii(315, "artist").Ascii(305, "software").Ascii(271, "make");
            foreach (TiffTestEntry entry in tiff.Page(4, 4).Entries)
                page.Entries.Add(entry);
            tiff.Add(page.Strip(new byte[16]));
            return tiff.Build();
        },
        ["exif-pointer-past-the-file"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Raw(34665, 4, 1, 0x7FFF_FFF0);
            return tiff.Build();
        },
        ["exif-pointer-of-type-short"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Pointer(34665, tiff.NewDirectory().Ascii(36867, "x"), type: 3);
            return tiff.Build();
        },
        ["exif-pointer-to-ifd0"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory page = tiff.Add(tiff.Page(4, 4)).Ascii(305, "darkraise").Raw(34665, 4, 1, 0);
            tiff.Build();
            return Repointed(tiff, page, 34665, (ulong)page.Offset);
        },
        ["gps-pointer-to-the-exif-directory"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory exif = tiff.NewDirectory().Ascii(36867, "2026:12:22 10:00:00");
            TiffTestDirectory page = tiff.Add(tiff.Page(4, 4)).Pointer(34665, exif).Raw(34853, 4, 1, 0);
            tiff.Build();
            return Repointed(tiff, page, 34853, (ulong)exif.Offset);
        },
        ["interop-pointer-past-the-file"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory exif = tiff.NewDirectory().Ascii(36867, "2026:12:22 10:00:00").Raw(40965, 4, 1, 0x7FFF_FFF0);
            tiff.Add(tiff.Page(4, 4)).Pointer(34665, exif);
            return tiff.Build();
        },
        ["exif-value-past-the-file"] = () =>
        {
            var tiff = new TiffTestFile();
            TiffTestDirectory exif = tiff.NewDirectory().Ascii(36867, "2026:12:22 10:00:00").Raw(33434, 5, 1, 0x7FFF_FFF0);
            tiff.Add(tiff.Page(4, 4)).Pointer(34665, exif);
            return tiff.Build();
        },
        ["icc-past-the-file"] = () =>
        {
            var tiff = new TiffTestFile();
            tiff.Add(tiff.Page(4, 4)).Raw(34675, 7, 100, 0x7FFF_FFF0);
            return tiff.Build();
        },
    };

    // IFD0 with make, model, orientation, resolution and software; an Exif directory with a rational, a date, a user
    // comment and an Interop directory; a GPS directory.
    private static byte[] ExifFile(bool little, bool bigTiff = false)
    {
        var tiff = new TiffTestFile(little, bigTiff);
        TiffTestDirectory interop = tiff.NewDirectory().Ascii(1, "R98");
        TiffTestDirectory exif = tiff.NewDirectory()
            .Rational(33434, 1, 250)
            .Ascii(36867, "2026:12:22 10:00:00")
            .Bytes(37510, 7, Encoding.ASCII.GetBytes("ASCII\0\0\0a comment"))
            .Pointer(40965, interop);
        TiffTestDirectory gps = tiff.NewDirectory().Bytes(0, 1, [2, 3, 0, 0]).Ascii(2, "N");
        tiff.Add(tiff.Page(4, 4))
            .Ascii(271, "ACME")
            .Ascii(272, "Model 1")
            .Short(274, 6)
            .Rational(282, 300, 1)
            .Rational(283, 300, 1)
            .Short(296, 2)
            .Ascii(305, "darkraise")
            .Pointer(34665, exif, type: (ushort)(bigTiff ? 18 : 4))
            .Pointer(34853, gps);
        return tiff.Build();
    }

    private static byte[] IptcFile(byte[] iim)
    {
        var tiff = new TiffTestFile();
        byte[] stored = iim.Length % 4 == 0 ? iim : [.. iim, .. new byte[4 - (iim.Length % 4)]];
        tiff.Add(tiff.Page(4, 4)).Bytes(33723, 4, stored);
        return tiff.Build();
    }

    // A Photoshop resource block holding one IPTC resource (0x0404) with an empty name.
    private static byte[] Irb(byte[] iim)
    {
        var irb = new List<byte>("8BIM"u8.ToArray()) { 0x04, 0x04, 0, 0 };
        irb.AddRange([(byte)(iim.Length >> 24), (byte)(iim.Length >> 16), (byte)(iim.Length >> 8), (byte)iim.Length]);
        irb.AddRange(iim);
        if (irb.Count % 2 != 0)
            irb.Add(0);
        return [.. irb];
    }

    private static byte[] Repointed(TiffTestFile tiff, TiffTestDirectory directory, ushort tag, ulong offset)
    {
        int index = directory.Entries.FindIndex(e => e.Tag == tag);
        directory.Entries[index] = directory.Entries[index] with { Field = offset };
        return tiff.Build();
    }

    private static IReadOnlyList<DecodeWarning> DecodeWarnings(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new TiffCodec().Decode(source, new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None).Warnings;
    }

    private static (ImageMetadata Blocks, string? Ignored) Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        TiffChain chain = TiffChain.Read(source, DecodeLimits.Default, CancellationToken.None);
        return TiffMetadataReader.Read(chain.Reader, chain.First, DecodeLimits.Default, CancellationToken.None);
    }

    private static void AssertSameAsModule(byte[] file)
    {
        ImageInfo info = TiffIdentifyTests.Identify(file);
        ImageMetadata module;
        using (IByteSource source = ByteSource.FromMemory(file))
            module = MetadataReader.Read(source, Options).ToBlocks();

        Assert.Equal(module.IccProfile, info.IccProfile);
        Assert.Equal(module.Xmp, info.Xmp);
        AssertIptc(file, module.Iptc, info.Iptc);

        Directories? expected = Normalize(Parse(module.Exif));
        Directories? actual = Normalize(Parse(info.Exif));
        if (expected is null || expected.OnlyResolution)
        {
            Assert.Null(info.Exif);
            return;
        }

        Assert.NotNull(actual);
        AssertEqual(actual, Unfiltered(Parse(info.Exif)!));
        AssertEqual(expected, actual);
    }

    private static void AssertEqual(Directories expected, Directories actual)
    {
        Assert.Equal(expected.ByteOrder, actual.ByteOrder);
        Assert.Equal(expected.Ifd0, actual.Ifd0);
        Assert.Equal(expected.Exif, actual.Exif);
        Assert.Equal(expected.Gps, actual.Gps);
        Assert.Equal(expected.Interop, actual.Interop);
    }

    // The module reads IPTC from tag 33723, else from the Photoshop resources; the codec from 33723 alone, cutting the
    // LONG padding when the data sets end cleanly.
    private static void AssertIptc(byte[] file, byte[]? module, byte[]? codec)
    {
        if (codec is null)
        {
            Assert.True(module is null || !HasIptcTag(file));
            return;
        }

        Assert.NotNull(module);
        Assert.Equal(module[..codec.Length], codec);
        byte[] padding = module[codec.Length..];
        Assert.True(padding.Length == 0 || padding.Length < 4 && padding.All(b => b == 0), Convert.ToHexString(padding));
    }

    private static bool HasIptcTag(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return TiffChain.Read(source, DecodeLimits.Default, CancellationToken.None).First.Find(33723) is not null;
    }

    private static ExifData? Parse(byte[]? block) =>
        block is null ? null : MetadataReader.Parse(new ImageMetadata(Exif: block), Options).Exif;

    private static Directories? Normalize(ExifData? exif) =>
        exif is null
            ? null
            : new Directories(
                exif.ByteOrder,
                Entries(exif.Ifd0, tag => tag is not (34665 or 34853)),
                exif.ExifIfd is null ? null : Entries(exif.ExifIfd, tag => tag is not (37500 or 40965)),
                exif.Gps is null ? null : Entries(exif.Gps, static _ => true),
                exif.Interop is null ? null : Entries(exif.Interop, static _ => true)
            );

    // The codec's directories with only their pointers taken out: equal to the normalized ones when the codec itself
    // left out every entry the comparison sets aside.
    private static Directories Unfiltered(ExifData exif) =>
        new(
            exif.ByteOrder,
            All(exif.Ifd0, tag => tag is not (34665 or 34853)),
            exif.ExifIfd is null ? null : All(exif.ExifIfd, tag => tag is not 40965),
            exif.Gps is null ? null : All(exif.Gps, static _ => true),
            exif.Interop is null ? null : All(exif.Interop, static _ => true)
        );

    private static List<string> All(ExifDirectory directory, Func<ushort, bool> keep) =>
        [
            .. directory
                .Entries.Where(e => keep(e.Tag))
                .OrderBy(e => e.Tag)
                .Select(e => $"{e.Tag} {e.Type} {e.Count} {Convert.ToHexString(e.Value.Span)}"),
        ];

    // Each tag's first entry of a classic TIFF type, in tag order, as text: tag, type, count and value bytes.
    private static List<string> Entries(ExifDirectory directory, Func<ushort, bool> keep)
    {
        var seen = new HashSet<ushort>();
        return
        [
            .. directory
                .Entries.Where(e => e.Type is >= 1 and <= 13 && keep(e.Tag) && seen.Add(e.Tag))
                .OrderBy(e => e.Tag)
                .Select(e => $"{e.Tag} {e.Type} {e.Count} {Convert.ToHexString(e.Value.Span)}"),
        ];
    }

    private sealed record Directories(
        ExifByteOrder ByteOrder,
        List<string> Ifd0,
        List<string>? Exif,
        List<string>? Gps,
        List<string>? Interop
    )
    {
        public bool OnlyResolution =>
            Exif is null
            && Gps is null
            && Ifd0.TrueForAll(e =>
                e.StartsWith("282 ", StringComparison.Ordinal)
                || e.StartsWith("283 ", StringComparison.Ordinal)
                || e.StartsWith("296 ", StringComparison.Ordinal)
            );
    }
}
