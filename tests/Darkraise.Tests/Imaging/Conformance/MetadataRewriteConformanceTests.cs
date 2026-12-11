using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Conformance;

// MetadataWriter over the rewrite cases of conformance/metadata-rewrite (A3, A5, A13, A31): each output was judged by
// metadata_judge.py against ExifTool when the corpus was generated, so the bytes must reproduce its hash, read back
// with the edit applied and everything else unchanged, and keep the source's pixels.
[Trait("Category", "Conformance")]
public sealed class MetadataRewriteConformanceTests
{
    private static readonly Lazy<IReadOnlyList<MetadataRewriteCase>> Cases = new(() =>
        MetadataRewriteCorpus.Load(MetadataCorpus.ConformancePath("metadata-rewrite/encode.json"))
    );

    // Containers whose pixels the default registry decodes, so an output's pixels are compared here; the judge compared
    // the others' (HEIF, AVIF, JPEG XL) with their reference decoders.
    private static readonly HashSet<string> Decoded = new(StringComparer.Ordinal) { "jpeg", "png", "webp", "gif" };

    // Entries whose values are positions in the file or blocks of their own (XMP, IPTC, Photoshop, ICC in a TIFF), which
    // a rewrite moves or replaces; the blocks are compared through their own models and the maker note on its own.
    private static readonly HashSet<ushort> Layout =
    [
        0x0111,
        0x0144,
        0x014A,
        0x0201,
        0x02BC,
        0x83BB,
        0x8649,
        0x8769,
        0x8773,
        0x8825,
        0x927C,
        0xA005,
    ];

    private const string DublinCore = "http://purl.org/dc/elements/1.1/";

    public static IEnumerable<TheoryDataRow<string>> Ids() => Cases.Value.Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(Ids))]
    public void Rewrite_matches_judged_hash(string id) => Check(Cases.Value.Single(c => c.Id == id));

    internal static void Check(MetadataRewriteCase row)
    {
        Apply(MetadataCorpus.SourceAvailability(row.Source));
        string sourcePath = MetadataCorpus.ConformancePath(row.Source);
        (byte[] output, MetadataWriteResult? result) = MetadataRewriteCorpus.Run(
            row,
            sourcePath,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(row.Hash, MetadataRewriteCorpus.Hash(output, row.HashMode));
        Assert.Equal(row.MakerNote, result?.MakerNote?.ToString());

        using IByteSource source = ByteSource.FromFile(sourcePath);
        using IByteSource written = ByteSource.FromMemory(output);
        MetadataSet before = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
        MetadataSet after = MetadataReader.Read(written, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(row.Container, after.ContainerId);
        // The rewrite adds no warning; one the source already has (an EXIF orientation a HEIF container overrides) stays.
        Assert.Equal(Warnings(before), Warnings(after));

        var touched = new Touched();
        foreach (JsonElement op in row.Edit.GetProperty("ops").EnumerateArray())
            CheckEdited(op, after, touched);

        CheckUntouched(row, before, source, after, written, touched);

        if (row.Command == "rewrite" && Decoded.Contains(row.Container))
            CheckPixels(source, written);
    }

    // What the edit changed, left out of the unchanged comparison.
    private sealed class Touched
    {
        public HashSet<(ExifIfdKind, ushort)> Exif { get; } = [];
        public HashSet<(string, string)> Xmp { get; } = [];
        public HashSet<(byte, byte)> Iptc { get; } = [];
        public bool Gps { get; set; }
        public bool Icc { get; set; }
    }

    private static void CheckEdited(JsonElement op, MetadataSet after, Touched touched)
    {
        JsonElement[] a = op.TryGetProperty("args", out JsonElement list) ? [.. list.EnumerateArray()] : [];
        switch (op.GetProperty("op").GetString())
        {
            case "SetExifEntry":
            {
                var kind = Enum.Parse<ExifIfdKind>(a[0].GetString()!);
                ushort tag = a[1].GetUInt16();
                ExifEntry? entry = Directory(after.Exif, kind)?.Find(tag);
                Assert.True(entry is not null, $"{kind} 0x{tag:X4}: not written");
                Assert.Equal((a[2].GetUInt16(), (ulong)a[3].GetUInt32()), (entry.Type, entry.Count));
                Assert.Equal(a[4].GetString(), Convert.ToHexStringLower(entry.Value.Span));
                touched.Exif.Add((kind, tag));
                break;
            }
            case "SetXmpProperty":
            {
                string ns = a[0].GetString()!;
                string name = a[1].GetString()!;
                XmpProperty? property = after.Xmp?.Get(ns, name);
                Assert.True(property is not null, $"{ns}{name}: not written");
                Assert.Equal(
                    MetadataReadConformanceTests.Json(MetadataEditJson.Xmp(a[2])),
                    MetadataReadConformanceTests.Json(property)
                );
                touched.Xmp.Add((ns, name));
                break;
            }
            case "SetIccProfile":
                Assert.True(after.Icc is not null, "no ICC profile written");
                Assert.Equal(a[0].GetString(), Convert.ToHexStringLower(after.Icc.Bytes.Span));
                touched.Icc = true;
                break;
            case "SetDescription":
                Assert.Equal(a[0].GetString(), after.Properties.Description);
                touched.Exif.Add((ExifIfdKind.Ifd0, 0x010E));
                touched.Xmp.Add((DublinCore, "description"));
                touched.Iptc.Add((2, 120));
                break;
            case "RemoveGps":
                Assert.Null(after.Exif?.Gps);
                Assert.Null(after.Properties.Gps);
                touched.Gps = true;
                break;
            default:
                throw new InvalidDataException($"no read-back check for the edit operation {op.GetProperty("op")}");
        }
    }

    private static void CheckUntouched(
        MetadataRewriteCase row,
        MetadataSet before,
        IByteSource source,
        MetadataSet after,
        IByteSource written,
        Touched touched
    )
    {
        // A block carried into a JPEG keeps its EXIF values but not the TIFF image's own IFD0 and IFD1 tags.
        ExifIfdKind[] kinds =
            row.Command == "rewrite"
                ? [ExifIfdKind.Ifd0, ExifIfdKind.Ifd1, ExifIfdKind.Exif, ExifIfdKind.Gps, ExifIfdKind.Interop]
                : [ExifIfdKind.Exif, ExifIfdKind.Gps, ExifIfdKind.Interop];
        foreach (ExifIfdKind kind in kinds)
        {
            if (kind == ExifIfdKind.Gps && touched.Gps)
                continue;
            ExifDirectory? from = Directory(before.Exif, kind);
            if (from is null)
                continue;
            ExifDirectory? to = Directory(after.Exif, kind);
            Assert.True(to is not null, $"{kind}: lost");
            foreach (ExifEntry entry in from.Entries)
            {
                if (Layout.Contains(entry.Tag) || touched.Exif.Contains((kind, entry.Tag)))
                    continue;
                ExifEntry? kept = to.Find(entry.Tag);
                Assert.True(kept is not null, $"{kind} 0x{entry.Tag:X4}: lost");
                Assert.Equal((entry.Type, entry.Count), (kept.Type, kept.Count));
                Assert.True(
                    Value(entry, source).AsSpan().SequenceEqual(Value(kept, written)),
                    $"{kind} 0x{entry.Tag:X4}: value changed"
                );
            }
        }

        if (before.Exif?.MakerNote is { } note)
        {
            ExifMakerNote? keptNote = after.Exif?.MakerNote;
            Assert.True(keptNote is not null, "maker note lost");
            Assert.Equal(
                (note.Vendor, note.OffsetBase, note.Bytes.Length),
                (keptNote.Vendor, keptNote.OffsetBase, keptNote.Bytes.Length)
            );
            if (row.MakerNote is "Kept" or "Moved")
                Assert.True(note.Bytes.Span.SequenceEqual(keptNote.Bytes.Span), "maker note bytes changed");
        }

        foreach (XmpProperty property in before.Xmp?.Properties ?? [])
        {
            if (touched.Xmp.Contains((property.Namespace, property.Name)) || (touched.Gps && IsGps(property)))
                continue;
            XmpProperty? kept = after.Xmp?.Get(property.Namespace, property.Name);
            Assert.True(kept is not null, $"{property.Namespace}{property.Name}: lost");
            Assert.Equal(MetadataReadConformanceTests.Json(property), MetadataReadConformanceTests.Json(kept));
        }

        if (touched.Gps)
            Assert.DoesNotContain(after.Xmp?.Properties ?? [], IsGps);

        if (before.Iptc is { } iptc)
        {
            Assert.True(after.Iptc is not null, "IPTC lost");
            Assert.Equal(Datasets(iptc, touched), Datasets(after.Iptc, touched));
        }

        if (!touched.Icc && before.Icc is { } icc)
        {
            Assert.True(after.Icc is not null, "ICC profile lost");
            Assert.True(icc.Bytes.Span.SequenceEqual(after.Icc.Bytes.Span), "ICC profile changed");
        }
    }

    private static void CheckPixels(IByteSource source, IByteSource written)
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer expected = registry.DecodeToBuffer(source, cancellationToken: TestContext.Current.CancellationToken);
        using PixelBuffer actual = registry.DecodeToBuffer(written, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((expected.Width, expected.Height, expected.Format), (actual.Width, actual.Height, actual.Format));
        for (int plane = 0; plane < expected.Format.PlaneCount; plane++)
        {
            for (int y = 0; y < expected.Height; y++)
                Assert.True(expected.GetRow(plane, y).SequenceEqual(actual.GetRow(plane, y)), $"plane {plane} row {y} differs");
        }
    }

    private static IEnumerable<string> Warnings(MetadataSet set) =>
        set.Warnings.Select(w => $"{w.Kind}/{w.ExceptionType}: {w.Message}").Order(StringComparer.Ordinal);

    private static ExifDirectory? Directory(ExifData? exif, ExifIfdKind kind) =>
        kind switch
        {
            ExifIfdKind.Ifd0 => exif?.Ifd0,
            ExifIfdKind.Ifd1 => exif?.Ifd1,
            ExifIfdKind.Exif => exif?.ExifIfd,
            ExifIfdKind.Gps => exif?.Gps,
            _ => exif?.Interop,
        };

    private static byte[] Value(ExifEntry entry, IByteSource source) =>
        entry.IsDeferred ? entry.ReadValue(source) : entry.Value.ToArray();

    private static bool IsGps(XmpProperty property) =>
        property.Namespace == "http://ns.adobe.com/exif/1.0/" && property.Name.StartsWith("GPS", StringComparison.Ordinal);

    private static IEnumerable<string> Datasets(IptcData iptc, Touched touched) =>
        iptc
            .DataSets.Where(d => !touched.Iptc.Contains((d.Record, d.Number)))
            .Select(d => $"{d.Record}:{d.Number}={Convert.ToHexStringLower(d.Value.Span)}");

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}
