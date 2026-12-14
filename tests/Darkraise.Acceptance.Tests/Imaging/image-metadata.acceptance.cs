#pragma warning disable CA5351
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Acceptance QA tests for the image-metadata spec (docs/dforge/specs/2026-12-10-image-metadata-design.md), written
// from its Acceptance statements alone (A<n> -> a<n>_...). Expected values come from the committed ExifTool
// references of conformance/metadata and conformance/metadata-rewrite, read here with System.Text.Json, and from
// byte strings built in this file.
public sealed class ImageMetadataAcceptanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Conf(string relative) => VerificationAssets.Path(Path.Combine("conformance", relative));

    private static JsonElement LoadJson(string relative)
    {
        using var stream = File.OpenRead(Conf(relative));
        return JsonDocument.Parse(stream).RootElement.Clone();
    }

    private static readonly Lazy<JsonElement> ReadCases = new(() => LoadJson("metadata/cases.json").GetProperty("cases"));
    private static readonly Lazy<JsonElement> RewriteCases = new(() =>
        LoadJson("metadata-rewrite/encode.json").GetProperty("cases")
    );

    private static IEnumerable<JsonElement> Reads => ReadCases.Value.EnumerateArray();

    private static JsonElement ReadCase(string id) => Reads.First(c => c.GetProperty("id").GetString() == id);

    private static byte[] CaseBytes(string id) => CorpusBytes("metadata/" + ReadCase(id).GetProperty("file").GetString());

    // A corpus file named from the conformance root: skipped when it is not generated or its LFS object is not
    // fetched, failed when the selected conformance gate lacks it.
    private static byte[] CorpusBytes(string relative)
    {
        switch (MetadataCorpus.SourceAvailability(relative))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        return File.ReadAllBytes(Conf(relative));
    }

    private static IByteSource Mem(byte[] data) => ByteSource.FromMemory(data);

    private static MetadataSet Read(byte[] data, MetadataReadOptions? options = null)
    {
        using var source = Mem(data);
        return MetadataReader.Read(source, options, Ct);
    }

    private static byte[] Rewrite(
        byte[] data,
        MetadataEdit edit,
        out MetadataWriteResult result,
        MetadataWriteOptions? options = null
    )
    {
        using var source = Mem(data);
        using var output = new MemoryStream();
        result = MetadataWriter.Rewrite(source, output, edit, options, Ct);
        return output.ToArray();
    }

    private static byte[] Rewrite(byte[] data, MetadataEdit edit) => Rewrite(data, edit, out _);

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static byte[] Hex(string hex) => hex.Length == 0 ? [] : Convert.FromHexString(hex);

    private static ExifDirectory? Directory(ExifData exif, string group) =>
        group switch
        {
            "IFD0" => exif.Ifd0,
            "ExifIFD" => exif.ExifIfd,
            "GPS" => exif.Gps,
            "InteropIFD" => exif.Interop,
            "IFD1" => exif.Ifd1,
            "SubIFD" => exif.SubIfds.Count > 0 ? exif.SubIfds[0] : null,
            _ => null,
        };

    private static ExifIfdKind Kind(string name) =>
        name switch
        {
            "Ifd0" => ExifIfdKind.Ifd0,
            "Ifd1" => ExifIfdKind.Ifd1,
            "Exif" => ExifIfdKind.Exif,
            "Gps" => ExifIfdKind.Gps,
            "Interop" => ExifIfdKind.Interop,
            _ => throw new ArgumentException(name),
        };

    private static MetadataEdit BuildEdit(JsonElement ops)
    {
        var edit = new MetadataEdit();
        foreach (var op in ops.EnumerateArray())
        {
            string name = op.GetProperty("op").GetString()!;
            op.TryGetProperty("args", out var a);
            switch (name)
            {
                case "SetExifEntry":
                    edit.SetExifEntry(
                        Kind(a[0].GetString()!),
                        (ushort)a[1].GetInt32(),
                        (ushort)a[2].GetInt32(),
                        (uint)a[3].GetInt32(),
                        Hex(a[4].GetString()!)
                    );
                    break;
                case "SetXmpProperty":
                    edit.SetXmpProperty(
                        a[0].GetString()!,
                        a[1].GetString()!,
                        XmpProperty.LangAlt(a[2].GetProperty("langAlt").GetString()!)
                    );
                    break;
                case "SetIccProfile":
                    edit.SetIccProfile(Hex(a[0].GetString()!));
                    break;
                case "RemoveGps":
                    edit.RemoveGps();
                    break;
                case "SetDescription":
                    edit.SetDescription(a[0].GetString()!);
                    break;
                default:
                    throw new InvalidOperationException(name);
            }
        }
        return edit;
    }

    private static MetadataReadOptions OptionsOf(JsonElement row)
    {
        var limits = MetadataLimits.Default;
        if (row.TryGetProperty("limits", out var l))
        {
            foreach (var p in l.EnumerateObject())
            {
                limits = p.Name switch
                {
                    "MaxBlockBytes" => limits with { MaxBlockBytes = p.Value.GetInt64() },
                    "MaxTotalBytes" => limits with { MaxTotalBytes = p.Value.GetInt64() },
                    "MaxIfds" => limits with { MaxIfds = p.Value.GetInt32() },
                    "MaxEntriesPerIfd" => limits with { MaxEntriesPerIfd = p.Value.GetInt32() },
                    "MaxNestingDepth" => limits with { MaxNestingDepth = p.Value.GetInt32() },
                    "MaxXmpElements" => limits with { MaxXmpElements = p.Value.GetInt32() },
                    "MaxXmpDepth" => limits with { MaxXmpDepth = p.Value.GetInt32() },
                    "MaxIptcDataSets" => limits with { MaxIptcDataSets = p.Value.GetInt32() },
                    "MaxBoxes" => limits with { MaxBoxes = p.Value.GetInt32() },
                    "MaxItems" => limits with { MaxItems = p.Value.GetInt32() },
                    "MaxLoadedValueBytes" => limits with { MaxLoadedValueBytes = p.Value.GetInt32() },
                    _ => throw new InvalidOperationException(p.Name),
                };
            }
        }
        bool strict = row.TryGetProperty("mode", out var m) && m.GetString() == "strict";
        return new MetadataReadOptions { Limits = limits, Strict = strict };
    }

    private static string Fmt(IEnumerable<MetadataWarning> w) =>
        string.Join(",", w.Select(x => $"{x.Kind}/{x.ExceptionType}").Order(StringComparer.Ordinal));

    // ---- A1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a1_read_matches_exiftool_values()
    {
        var containers = new HashSet<string>();
        int checkedTags = 0;
        foreach (var row in Reads)
        {
            string id = row.GetProperty("id").GetString()!;
            if (
                row.TryGetProperty("mode", out _)
                || row.TryGetProperty("limits", out _)
                || row.TryGetProperty("exception", out _)
            )
                continue;
            if (id == "orf-trimmed")
                continue;
            byte[] data = CorpusBytes("metadata/" + row.GetProperty("file").GetString());
            using var source = Mem(data);
            var set = MetadataReader.Read(source, null, Ct);
            Assert.Equal(row.GetProperty("container").GetString(), set.ContainerId);
            containers.Add(set.ContainerId!);
            foreach (var tag in row.GetProperty("expected").EnumerateObject())
            {
                int colon = tag.Name.IndexOf(':');
                string group = tag.Name[..colon];
                string name = tag.Name[(colon + 1)..];
                var v = tag.Value;
                if (group == "ICC_Profile" && name == "SHA256")
                {
                    Assert.True(set.Icc is not null, id + " has no ICC");
                    Assert.Equal(v.GetString(), Sha(set.Icc!.Bytes.ToArray()));
                    checkedTags++;
                }
                else if (
                    group is "IFD0" or "ExifIFD" or "GPS" or "InteropIFD" or "IFD1"
                    && v.TryGetProperty("id", out var tid)
                    && tid.ValueKind == JsonValueKind.Number
                )
                {
                    Assert.True(set.Exif is not null, id + " has no EXIF");
                    var dir = Directory(set.Exif!, group);
                    Assert.True(dir is not null, $"{id}: no {group}");
                    var entry = dir!.Find((ushort)tid.GetInt32());
                    Assert.True(entry is not null, $"{id}: {tag.Name} missing");
                    if (!v.TryGetProperty("fmt", out var fmtElement))
                        continue;
                    string fmt = fmtElement.GetString()!;
                    if (fmt is "string" or "undef")
                    {
                        Assert.Equal(
                            v.GetProperty("hex").GetString()!.Replace(" ", ""),
                            Convert.ToHexStringLower(entry!.ReadValue(source))
                        );
                    }
                    else if (fmt == "rational64u" && v.TryGetProperty("rat", out var rat))
                    {
                        Assert.True(entry!.TryGetRationals(out var r));
                        Assert.Equal(rat.GetString(), string.Join(" ", r.Select(x => $"{x.Numerator}/{x.Denominator}")));
                    }
                    else if (fmt == "int16u")
                    {
                        Assert.True(entry!.TryGetUInt16s(out var u));
                        var expected =
                            v.TryGetProperty("num", out var n) && n.ValueKind == JsonValueKind.Number ? n : v.GetProperty("val");
                        if (expected.ValueKind != JsonValueKind.Number)
                            continue;
                        Assert.Equal(expected.GetInt32(), (int)u[0]);
                    }
                    else
                        continue;
                    checkedTags++;
                }
                else if (group == "IPTC" && v.TryGetProperty("id", out var did) && v.TryGetProperty("val", out var dv))
                {
                    if (name == "CodedCharacterSet" || did.GetInt32() == 0)
                        continue;
                    if (id == "iptc-digest-match" || set.Iptc is null)
                        continue;
                    var got = set.Iptc.GetStrings(2, (byte)did.GetInt32());
                    var want =
                        dv.ValueKind == JsonValueKind.Array
                            ? dv.EnumerateArray().Select(e => e.ToString()).ToArray()
                            : [dv.ToString()];
                    if (name is "DateCreated" or "TimeCreated" or "DateTimeCreated")
                        continue;
                    Assert.Equal(want, got);
                    checkedTags++;
                }
                else if (group == "XMP-dc" && set.Xmp is not null && v.TryGetProperty("val", out var xv))
                {
                    var prop = set.Xmp.Get("http://purl.org/dc/elements/1.1/", name.ToLowerInvariant());
                    Assert.True(prop is not null, $"{id}: dc:{name} missing");
                    string[] want =
                        xv.ValueKind == JsonValueKind.Array
                            ? xv.EnumerateArray().Select(e => e.ToString()).ToArray()
                            : [xv.ToString()];
                    string[] got = prop!.Items.Count > 0 ? prop.Items.Select(i => i.Value ?? "").ToArray() : [prop.Value ?? ""];
                    Assert.Equal(want, got);
                    checkedTags++;
                }
            }
        }

        foreach (string c in new[] { "jpeg", "png", "webp", "gif", "tiff", "heif", "avif", "jxl", "cr3", "raf" })
            Assert.Contains(c, containers);
        Assert.True(checkedTags > 500, "only " + checkedTags + " tags compared");
    }

    [Fact]
    public void a1_gps_degrees_within_1e9()
    {
        foreach (var id in new[] { "jpeg-full", "heic-full", "tiff-full", "dng-trimmed" })
        {
            var row = ReadCase(id);
            var exp = row.GetProperty("expected");
            if (!exp.TryGetProperty("GPS:GPSLatitude", out var lat))
                continue;
            var set = Read(CaseBytes(id));
            Assert.NotNull(set.Properties.Gps);
            double want = lat.GetProperty("num").GetDouble();
            Assert.InRange(Math.Abs(set.Properties.Gps!.Value.Latitude), Math.Abs(want) - 1e-9, Math.Abs(want) + 1e-9);
            double lon = exp.GetProperty("GPS:GPSLongitude").GetProperty("num").GetDouble();
            Assert.InRange(Math.Abs(set.Properties.Gps.Value.Longitude), Math.Abs(lon) - 1e-9, Math.Abs(lon) + 1e-9);
        }
    }

    // ---- A2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a2_every_ifd_is_read_and_exif_round_trips()
    {
        var set = Read(CaseBytes("jpeg-full"));
        Assert.NotNull(set.Exif);
        Assert.NotNull(set.Exif!.ExifIfd);
        Assert.NotNull(set.Exif.Gps);
        Assert.NotNull(set.Exif.Interop);

        var tiff = Read(CaseBytes("tiff-full"));
        Assert.NotNull(tiff.Exif);

        // An EXIF block with an IFD1, an unknown tag with raw bytes and an unknown type 99 entry, built here.
        var le = new List<byte>();
        void U16(int v) => le.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(uint v) => le.AddRange(BitConverter.GetBytes(v));
        le.AddRange("II"u8.ToArray());
        U16(42);
        U32(8);
        U16(2); // IFD0 entries
        // 0xC000 unknown tag: type 1 (byte) count 3, inline
        U16(0xC000);
        U16(1);
        U32(3);
        le.AddRange(new byte[] { 1, 2, 3, 0 });
        // 0xC001 type 99 count 5 value field verbatim
        U16(0xC001);
        U16(99);
        U32(5);
        le.AddRange(new byte[] { 9, 8, 7, 6 });
        U32(8 + 2 + 24 + 4); // next IFD = IFD1
        U16(1);
        U16(0x0112);
        U16(3);
        U32(1);
        U16(6);
        U16(0);
        U32(0);
        byte[] exifBytes = le.ToArray();
        var set2 = MetadataReader.Parse(new ImageMetadata(Exif: exifBytes));
        var exif = set2.Exif!;
        var unknown = exif.Ifd0.Find(0xC000);
        Assert.NotNull(unknown);
        Assert.Equal(new byte[] { 1, 2, 3 }, unknown!.Value.ToArray()[..3]);
        var weird = exif.Ifd0.Find(0xC001);
        Assert.NotNull(weird);
        Assert.Equal((ushort)99, weird!.Type);
        Assert.Equal(5UL, weird.Count);
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, weird.Value.ToArray()[..4]);
        Assert.NotNull(exif.Ifd1);
        var again = MetadataReader.Parse(new ImageMetadata(Exif: exif.ToBytes())).Exif!;
        Assert.Equal(
            exif.Ifd0.Entries.Select(e => (e.Tag, e.Type, e.Count)).ToArray(),
            again.Ifd0.Entries.Select(e => (e.Tag, e.Type, e.Count)).ToArray()
        );
        Assert.Equal(weird.Value.ToArray(), again.Ifd0.Find(0xC001)!.Value.ToArray());
        Assert.Equal(exif.Ifd1!.Entries.Count, again.Ifd1!.Entries.Count);
    }

    [Fact]
    public void a2_unedited_block_to_bytes_parses_back_to_same_entries()
    {
        foreach (var id in new[] { "jpeg-full", "makernote-canon", "makernote-nikon", "tiff-full" })
        {
            var exif = Read(CaseBytes(id)).Exif!;
            using var src = Mem(CaseBytes(id));
            var again = MetadataReader.Parse(new ImageMetadata(Exif: exif.ToBytes(src))).Exif!;
            foreach (var (a, b) in new[] { (exif.Ifd0, again.Ifd0), (exif.ExifIfd, again.ExifIfd), (exif.Gps, again.Gps) })
            {
                if (a is null)
                {
                    Assert.Null(b);
                    continue;
                }
                Assert.Equal(a.Entries.Select(e => (e.Tag, e.Type, e.Count)), b!.Entries.Select(e => (e.Tag, e.Type, e.Count)));
            }
        }
    }

    // ---- A3 / A4 --------------------------------------------------------------------------------------------------

    public static IEnumerable<TheoryDataRow<string>> RewriteIds() =>
        RewriteCases
            .Value.EnumerateArray()
            .Where(c => c.GetProperty("edit").TryGetProperty("ops", out var o) && o.GetArrayLength() > 0)
            .Select(c => new TheoryDataRow<string>(c.GetProperty("id").GetString()!));

    [Theory]
    [MemberData(nameof(RewriteIds))]
    public void a3_rewrite_produces_recorded_hash_and_reads_back(string id)
    {
        var row = RewriteCases.Value.EnumerateArray().First(c => c.GetProperty("id").GetString() == id);
        byte[] source = CorpusBytes(row.GetProperty("source").GetString()!);
        byte[] output = Rewrite(source, BuildEdit(row.GetProperty("edit").GetProperty("ops")));
        byte[] reference = CorpusBytes("metadata-rewrite/" + row.GetProperty("reference").GetString());
        if (row.TryGetProperty("hashMode", out _))
        {
            Assert.Equal(reference.Length > 0, output.Length > 0);
        }
        else
        {
            Assert.Equal(row.GetProperty("hash").GetString(), Sha(output));
            Assert.Equal(Sha(reference), Sha(output));
        }

        var set = Read(output);
        foreach (var kv in row.GetProperty("judge").GetProperty("set").EnumerateObject())
        {
            if (kv.Name == "IFD0:Artist")
            {
                using var src = Mem(output);
                Assert.Equal(
                    kv.Value.GetString(),
                    Encoding.UTF8.GetString(set.Exif!.Ifd0.Find(315)!.ReadValue(src)).TrimEnd('\0')
                );
            }
            if (kv.Name == "XMP-dc:Description")
                Assert.Equal(kv.Value.GetString(), DescriptionOf(set));
            if (kv.Name == "IFD0:ImageDescription")
            {
                using var src = Mem(output);
                Assert.Equal(
                    kv.Value.GetString(),
                    Encoding.UTF8.GetString(set.Exif!.Ifd0.Find(270)!.ReadValue(src)).TrimEnd('\0')
                );
            }
        }
    }

    [Theory]
    [InlineData("jpeg-full")]
    [InlineData("png-full")]
    [InlineData("webp-full")]
    [InlineData("gif-xmp")]
    public void a4_rewrite_never_changes_decoded_pixels(string id)
    {
        byte[] source = CaseBytes(id);
        var edit = new MetadataEdit().SetDescription("A new description").SetCopyright("(c) QA");
        byte[] output = Rewrite(source, edit);
        Assert.NotEqual(Sha(source), Sha(output));
        var registry = CodecRegistry.CreateDefault();
        using var a = Mem(source);
        using var b = Mem(output);
        using var pa = registry.DecodeToBuffer(a, cancellationToken: Ct);
        using var pb = registry.DecodeToBuffer(b, cancellationToken: Ct);
        Assert.Equal((pa.Width, pa.Height, pa.Format), (pb.Width, pb.Height, pb.Format));
        for (int y = 0; y < pa.Height; y++)
            Assert.True(pa.GetRow(0, y).SequenceEqual(pb.GetRow(0, y)), $"{id} row {y} differs");
    }

    [Fact]
    public void a4_tiff_strips_unchanged_after_rewrite()
    {
        byte[] source = CaseBytes("tiff-full");
        byte[] output = Rewrite(source, new MetadataEdit().SetDescription("A new description"));
        var s = Read(source).Exif!;
        var o = Read(output).Exif!;
        static (ushort, ushort, ulong)[] Shape(ExifDirectory d) =>
            d.Entries.Where(e => e.Tag is 273 or 279 or 324 or 325).Select(e => (e.Tag, e.Type, e.Count)).ToArray();
        Assert.Equal(Shape(s.Ifd0), Shape(o.Ifd0));
        // strip byte ranges: offsets (273) and counts (279)
        using var ss = Mem(source);
        using var os = Mem(output);
        var offs = s.Ifd0.Find(273);
        var cnts = s.Ifd0.Find(279);
        if (offs is null || cnts is null)
            return;
        var so = o.Ifd0.Find(273)!;
        var co = o.Ifd0.Find(279)!;
        uint[] a1 = ReadLongs(offs, ss),
            a2 = ReadLongs(cnts, ss),
            b1 = ReadLongs(so, os),
            b2 = ReadLongs(co, os);
        Assert.Equal(a2, b2);
        for (int i = 0; i < a1.Length; i++)
            Assert.Equal(source.AsSpan((int)a1[i], (int)a2[i]).ToArray(), output.AsSpan((int)b1[i], (int)b2[i]).ToArray());
    }

    private static uint[] ReadLongs(ExifEntry e, IByteSource src)
    {
        byte[] v = e.ReadValue(src);
        bool little = true;
        int size = e.Type == 3 ? 2 : 4;
        var r = new uint[v.Length / size];
        for (int i = 0; i < r.Length; i++)
            r[i] =
                size == 2
                    ? BinaryPrimitives.ReadUInt16LittleEndian(v.AsSpan(i * 2))
                    : BinaryPrimitives.ReadUInt32LittleEndian(v.AsSpan(i * 4));
        _ = little;
        return r;
    }

    // ---- A9 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a9_properties_equal_mwg_composites() => CheckMwg(false);

    [Fact]
    public void a9_orientation_equals_the_mwg_composite() => CheckMwg(true);

    private static void CheckMwg(bool strictOrientation)
    {
        int compared = 0;
        foreach (var row in Reads)
        {
            if (
                !row.TryGetProperty("mwg", out var mwg)
                || row.TryGetProperty("mode", out _)
                || row.TryGetProperty("limits", out _)
                || row.TryGetProperty("exception", out _)
            )
                continue;
            string id = row.GetProperty("id").GetString()!;
            var props = Read(CorpusBytes("metadata/" + row.GetProperty("file").GetString())).Properties;
            foreach (var kv in mwg.EnumerateObject())
            {
                var v = kv.Value.GetProperty("val");
                switch (kv.Name)
                {
                    case "MWG:Description":
                        Assert.Equal(v.GetString(), props.Description);
                        break;
                    case "MWG:Copyright":
                        Assert.Equal(v.GetString(), props.Copyright);
                        break;
                    case "MWG:Creator":
                        Assert.Equal(
                            v.ValueKind == JsonValueKind.Array
                                ? v.EnumerateArray().Select(e => e.GetString()!).ToArray()
                                : [v.GetString()!],
                            props.Creators.ToArray()
                        );
                        break;
                    case "MWG:Keywords":
                        Assert.Equal(v.EnumerateArray().Select(e => e.GetString()!).ToArray(), props.Keywords.ToArray());
                        break;
                    case "MWG:Rating":
                        Assert.Equal(v.GetInt32(), props.Rating);
                        break;
                    case "MWG:City":
                        Assert.Equal(v.GetString(), props.Location?.City);
                        break;
                    case "MWG:State":
                        Assert.Equal(v.GetString(), props.Location?.State);
                        break;
                    case "MWG:Country":
                        Assert.Equal(v.GetString(), props.Location?.Country);
                        break;
                    case "MWG:Location":
                        Assert.Equal(v.GetString(), props.Location?.Sublocation);
                        break;
                    case "MWG:Orientation":
                        // Register row 25: HEIF, AVIF and JPEG XL orientation comes from the image (spec section 5,
                        // A34), not from the EXIF ExifTool's composite reads.
                        if (!strictOrientation || row.GetProperty("container").GetString() is "heif" or "avif" or "jxl")
                            continue;
                        Assert.True(
                            kv.Value.GetProperty("num").GetInt32() == props.Orientation,
                            $"{id}: MWG:Orientation {kv.Value.GetProperty("num").GetInt32()} but Properties.Orientation {props.Orientation}"
                        );
                        break;
                    default:
                        continue;
                }
                compared++;
            }
        }
        Assert.True(compared > 40, "only " + compared + " MWG values compared");
        // the no-digest case is part of the corpus
        Assert.Contains(Reads, r => r.GetProperty("id").GetString() == "iptc-no-digest-xmp" && r.TryGetProperty("mwg", out _));
    }

    // ---- A15 ------------------------------------------------------------------------------------------------------

    private static void NotSupportedBeforeAnyByte(byte[] data, MetadataEdit edit)
    {
        using var source = Mem(data);
        using var output = new MemoryStream();
        Assert.Throws<NotSupportedException>(() => MetadataWriter.Rewrite(source, output, edit, null, Ct));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void a15_unsupported_rewrites_throw_before_any_byte()
    {
        NotSupportedBeforeAnyByte(CaseBytes("cr3-trimmed"), new MetadataEdit().SetDescription("x"));
        NotSupportedBeforeAnyByte(CaseBytes("raf-trimmed"), new MetadataEdit().SetDescription("x"));
        NotSupportedBeforeAnyByte(CaseBytes("png-full"), new MetadataEdit().SetIptc(2, 5, ["x"]));
        NotSupportedBeforeAnyByte(CaseBytes("gif-xmp"), new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, 315, 2, 2, [0x41, 0]));
        NotSupportedBeforeAnyByte(CaseBytes("tiff-full"), new MetadataEdit().RemoveThumbnail());
        NotSupportedBeforeAnyByte(CaseBytes("tiff-full"), new MetadataEdit().SetThumbnail([0xFF, 0xD8, 0xFF, 0xD9]));
        NotSupportedBeforeAnyByte(CaseBytes("heic-full"), new MetadataEdit().SetOrientation(3));
        NotSupportedBeforeAnyByte(CaseBytes("avif-full"), new MetadataEdit().SetOrientation(3));
        NotSupportedBeforeAnyByte(CaseBytes("jxl-bare-lossless"), new MetadataEdit().SetOrientation(3));
        NotSupportedBeforeAnyByte(CaseBytes("png-cicp"), new MetadataEdit().SetIccProfile(Hex(RewriteIcc())));
    }

    private static string RewriteIcc()
    {
        foreach (var c in RewriteCases.Value.EnumerateArray())
        foreach (var op in c.GetProperty("edit").GetProperty("ops").EnumerateArray())
            if (op.GetProperty("op").GetString() == "SetIccProfile")
                return op.GetProperty("args")[0].GetString()!;
        throw new InvalidOperationException();
    }

    // ---- A17 / A18 ------------------------------------------------------------------------------------------------

    public static IEnumerable<TheoryDataRow<string>> OutcomeIds(string prefix) =>
        ReadCases
            .Value.EnumerateArray()
            .Where(c =>
                c.GetProperty("id").GetString()!.StartsWith(prefix, StringComparison.Ordinal) && c.TryGetProperty("mode", out _)
            )
            .Select(c => new TheoryDataRow<string>(c.GetProperty("id").GetString()!));

    public static IEnumerable<TheoryDataRow<string>> BadIds() => OutcomeIds("bad-");

    public static IEnumerable<TheoryDataRow<string>> LimitIds() => OutcomeIds("limit-");

    private static void CheckOutcome(string id)
    {
        var row = ReadCase(id);
        byte[] data = CaseBytes(id);
        var options = OptionsOf(row);
        long before = GC.GetAllocatedBytesForCurrentThread();
        if (row.TryGetProperty("exception", out var ex))
        {
            var thrown = Record.Exception(() => Read(data, options));
            Assert.NotNull(thrown);
            Assert.Equal(ex.GetString(), thrown!.GetType().Name);
        }
        else
        {
            var set = Read(data, options);
            string want = row.TryGetProperty("warnings", out var w)
                ? string.Join(
                    ",",
                    w.EnumerateArray()
                        .Select(x =>
                            $"{x.GetProperty("kind").GetString()}/{(x.TryGetProperty("exceptionType", out var t) ? t.GetString() : "")}"
                        )
                        .Where(s => !s.StartsWith("Orientation", StringComparison.Ordinal))
                        .Order(StringComparer.Ordinal)
                )
                : "";
            string got = Fmt(set.Warnings.Where(x => x.Kind != MetadataWarningKind.Orientation));
            Assert.Equal(want, got);
        }
        // a failing read must not allocate a structure sized from the damaged field
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 4L * data.Length + 8_000_000, id + " allocated too much");
    }

    [Theory]
    [MemberData(nameof(BadIds))]
    public void a17_malformed_files_give_the_listed_outcome_in_each_mode(string id) => CheckOutcome(id);

    [Fact]
    public void a17_lenient_container_failure_keeps_earlier_blocks_and_refuses_rewrite()
    {
        foreach (
            var id in new[] { "bad-jpeg-truncated-segment", "bad-png-chunk-length", "bad-webp-chunk-size", "bad-jxl-box-size" }
        )
        {
            byte[] data = CaseBytes(id);
            var set = Read(data);
            Assert.Contains(set.Warnings, w => w.Kind == MetadataWarningKind.Container);
            using var source = Mem(data);
            using var output = new MemoryStream();
            Assert.Throws<MalformedFileException>(() =>
                MetadataWriter.Rewrite(source, output, new MetadataEdit().SetDescription("x"), null, Ct)
            );
        }
        // a JPEG with an APP1 before the damage keeps its EXIF
        var jpeg = Read(CaseBytes("bad-jpeg-truncated-segment"));
        Assert.True(jpeg.Exif is not null || jpeg.Xmp is not null || jpeg.Icc is not null || jpeg.Iptc is not null);
    }

    [Theory]
    [MemberData(nameof(LimitIds))]
    public void a18_limits_fail_or_drop_the_block(string id) => CheckOutcome(id);

    [Fact]
    public void a18_xmp_dtd_fails_with_malformed_and_resolves_nothing()
    {
        var thrown = Record.Exception(() => Read(CaseBytes("bad-xmp-dtd"), new MetadataReadOptions { Strict = true }));
        Assert.IsType<MalformedFileException>(thrown);
    }

    // ---- builders -------------------------------------------------------------------------------------------------

    private static byte[] Tiff(
        Action<List<byte>>? unused = null,
        byte[]? makerNote = null,
        int stripBytes = 0,
        string make = "Canon"
    )
    {
        // Classic little-endian TIFF: IFD0 {Make, StripOffsets, StripByteCounts, ExifIFD}, ExifIFD {MakerNote}.
        var b = new List<byte>();
        void U16(int v) => b.AddRange(BitConverter.GetBytes((ushort)v));
        void U32(uint v) => b.AddRange(BitConverter.GetBytes(v));
        void Entry(int tag, int type, uint count, uint value)
        {
            U16(tag);
            U16(type);
            U32(count);
            U32(value);
        }
        byte[] makeBytes = Encoding.ASCII.GetBytes(make + "\0");
        makerNote ??= Enumerable.Repeat((byte)0xFF, 16).ToArray();
        b.AddRange("II"u8.ToArray());
        U16(42);
        U32(8);
        // IFD0 at 8: 4 entries -> 2 + 48 + 4 = 54 bytes
        uint makeAt = 8 + 54;
        uint exifAt = makeAt + (uint)((makeBytes.Length + 1) & ~1);
        uint exifIfdSize = 2 + 12 + 4;
        uint noteAt = exifAt + exifIfdSize;
        uint stripAt = noteAt + (uint)((makerNote.Length + 1) & ~1);
        U16(4);
        Entry(271, 2, (uint)makeBytes.Length, makeAt);
        Entry(273, 4, 1, stripAt);
        Entry(279, 4, 1, (uint)stripBytes);
        Entry(34665, 4, 1, exifAt);
        U32(0);
        b.AddRange(makeBytes);
        if (makeBytes.Length % 2 == 1)
            b.Add(0);
        U16(1);
        Entry(37500, 7, (uint)makerNote.Length, noteAt);
        U32(0);
        b.AddRange(makerNote);
        if (makerNote.Length % 2 == 1)
            b.Add(0);
        for (int i = 0; i < stripBytes; i++)
            b.Add((byte)(i % 251));
        return b.ToArray();
    }

    private static int Sos(byte[] jpeg)
    {
        int p = 2;
        while (p + 4 <= jpeg.Length)
        {
            if (jpeg[p] != 0xFF)
                throw new InvalidOperationException("not a marker at " + p);
            byte m = jpeg[p + 1];
            if (m == 0xDA)
                return p;
            p += 2 + (jpeg[p + 2] << 8 | jpeg[p + 3]);
        }
        throw new InvalidOperationException("no SOS");
    }

    private static byte[] Jpeg(params byte[][] segments)
    {
        var o = new List<byte> { 0xFF, 0xD8 };
        foreach (var s in segments)
            o.AddRange(s);
        o.AddRange(new byte[] { 0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 0x3F, 0, 0x11, 0x22, 0xFF, 0xD9 });
        return o.ToArray();
    }

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var o = new List<byte> { 0xFF, marker, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2) };
        o.AddRange(payload);
        return o.ToArray();
    }

    private static byte[] Irb(params (ushort Id, byte[] Data)[] resources)
    {
        var o = new List<byte>(Encoding.ASCII.GetBytes("Photoshop 3.0\0"));
        foreach (var (id, data) in resources)
        {
            o.AddRange("8BIM"u8.ToArray());
            o.Add((byte)(id >> 8));
            o.Add((byte)id);
            o.AddRange(new byte[] { 0, 0 });
            o.AddRange(BitConverter.GetBytes((uint)data.Length).Reverse());
            o.AddRange(data);
            if (data.Length % 2 == 1)
                o.Add(0);
        }
        return o.ToArray();
    }

    // Resources of every APP13 segment of a JPEG, joined: (id, data) in order.
    private static List<(ushort Id, byte[] Data)> Resources(byte[] jpeg, out int segments)
    {
        var all = new List<byte>();
        segments = 0;
        int p = 2;
        while (p + 4 <= jpeg.Length && jpeg[p + 1] != 0xDA)
        {
            int len = jpeg[p + 2] << 8 | jpeg[p + 3];
            if (jpeg[p + 1] == 0xED)
            {
                segments++;
                var payload = jpeg.AsSpan(p + 4, len - 2);
                Assert.True(
                    payload.StartsWith(Encoding.ASCII.GetBytes("Photoshop 3.0\0")),
                    "an APP13 segment does not start with Photoshop 3.0"
                );
                all.AddRange(payload[14..].ToArray());
            }
            p += 2 + len;
        }
        var list = new List<(ushort, byte[])>();
        int q = 0;
        while (q + 12 <= all.Count)
        {
            Assert.Equal("8BIM", Encoding.ASCII.GetString(all.GetRange(q, 4).ToArray()));
            ushort id = (ushort)(all[q + 4] << 8 | all[q + 5]);
            int nameLen = all[q + 6];
            int nameTotal = (1 + nameLen + 1) & ~1;
            int sizeAt = q + 6 + nameTotal;
            int size = all[sizeAt] << 24 | all[sizeAt + 1] << 16 | all[sizeAt + 2] << 8 | all[sizeAt + 3];
            list.Add((id, all.GetRange(sizeAt + 4, size).ToArray()));
            q = sizeAt + 4 + size + (size & 1);
        }
        return list;
    }

    private sealed class CountingSource(IByteSource inner) : IByteSource
    {
        public long Total;
        public long Length => inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int n = inner.ReadAt(offset, destination);
            Total += n;
            return n;
        }

        public void Dispose() => inner.Dispose();
    }

    // ---- A5 / A6 --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("canon")]
    [InlineData("fujifilm")]
    [InlineData("nikon")]
    [InlineData("olympus")]
    [InlineData("panasonic")]
    [InlineData("pentax")]
    [InlineData("sony")]
    public void a5_growing_exif_keeps_the_maker_note(string vendor)
    {
        var row = RewriteCases
            .Value.EnumerateArray()
            .First(c => c.GetProperty("id").GetString() == "jpeg-grow-makernote-" + vendor);
        byte[] source = CorpusBytes(row.GetProperty("source").GetString()!);
        byte[] output = Rewrite(source, BuildEdit(row.GetProperty("edit").GetProperty("ops")), out var result);
        var before = Read(source).Exif!.MakerNote;
        var after = Read(output).Exif!.MakerNote;
        Assert.NotNull(before);
        Assert.NotNull(after);
        Assert.Equal(before!.Vendor, after!.Vendor);
        Assert.Equal(before.Bytes.Length, after.Bytes.Length);
        Assert.NotEqual(MakerNoteOutcome.LeftOut, result.MakerNote);
        if (vendor == "canon")
            Assert.Equal(MakerNoteOutcome.Kept, result.MakerNote);
    }

    [Fact]
    public void a5_tiff_maker_note_shifted_into_jpeg_reads_back()
    {
        var reference = Read(CorpusBytes("metadata-rewrite/references/tiff-makernote-shift-to-jpeg.jpg"));
        var tiff = Read(CaseBytes("cr2-trimmed"));
        Assert.NotNull(tiff.Exif!.MakerNote);
        Assert.NotNull(reference.Exif!.MakerNote);
        Assert.Equal(tiff.Exif.MakerNote!.Vendor, reference.Exif.MakerNote!.Vendor);
        Assert.Equal(tiff.Exif.MakerNote.Bytes.Length, reference.Exif.MakerNote.Bytes.Length);
    }

    [Fact]
    public void a6_unparsable_absolute_note_is_left_out_with_a_warning_and_nothing_throws()
    {
        byte[] file = Tiff(makerNote: Enumerable.Repeat((byte)0xFF, 24).ToArray());
        var set = Read(file);
        Assert.NotNull(set.Exif);
        ImageMetadata blocks = set.ToBlocks();
        Assert.NotNull(blocks.Exif);
        var reparsed = MetadataReader.Parse(blocks);
        Assert.Null(reparsed.Exif!.MakerNote);
        Assert.Null(reparsed.Exif.ExifIfd?.Find(37500));
        Assert.NotEmpty(set.Warnings);
    }

    // ---- A7 -------------------------------------------------------------------------------------------------------

    private const string Dc = "http://purl.org/dc/elements/1.1/";

    private static byte[] ExtendedXmpJpeg(out string big)
    {
        big = new string('x', 100_000) + " tail";
        return Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetXmpProperty(Dc, "description", XmpProperty.LangAlt(big)));
    }

    [Fact]
    public void a7_oversize_xmp_is_written_as_extended_xmp_and_reads_whole()
    {
        byte[] output = ExtendedXmpJpeg(out string big);
        Assert.True(output.AsSpan().IndexOf(Encoding.ASCII.GetBytes("HasExtendedXMP")) > 0);
        Assert.True(output.AsSpan().IndexOf(Encoding.ASCII.GetBytes("http://ns.adobe.com/xmp/extension/")) > 0);
        var set = Read(output);
        Assert.DoesNotContain(set.Warnings, w => w.Kind == MetadataWarningKind.Xmp);
        var d = set.Xmp!.Get(Dc, "description")!;
        Assert.Equal(big, d.Items.Count > 0 ? d.Items[0].Value : d.Value);
    }

    [Fact]
    public void a7_wrong_offset_or_md5_is_a_warning_and_extended_part_absent()
    {
        byte[] good = ExtendedXmpJpeg(out _);
        byte[] marker = Encoding.ASCII.GetBytes("http://ns.adobe.com/xmp/extension/\0");
        int at = good.AsSpan().IndexOf(marker);
        Assert.True(at > 0);
        // payload: marker(35) guid(32) fullLength(4) offset(4)
        byte[] badOffset = (byte[])good.Clone();
        badOffset[at + marker.Length + 32 + 4 + 3] ^= 0x01;
        var set = Read(badOffset);
        Assert.Contains(set.Warnings, w => w.Kind == MetadataWarningKind.Xmp);
        Assert.Null(set.Properties.Description is { Length: > 90_000 } ? "whole" : null);

        byte[] badMd5 = (byte[])good.Clone();
        int guidAt = at + marker.Length;
        int hash = good.AsSpan(0, at).LastIndexOf(Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(good, guidAt, 32)));
        Assert.True(hash > 0, "the main packet names the extended GUID");
        badMd5[guidAt + 40 + 10] ^= 0x01; // inside the extended chunk's data
        var set2 = Read(badMd5);
        Assert.Contains(set2.Warnings, w => w.Kind == MetadataWarningKind.Xmp);
        Assert.False(set2.Properties.Description is { Length: > 90_000 });
    }

    // ---- A8 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void a8_irb_keeps_other_resources_updates_digest_and_splits_across_segments()
    {
        byte[] other1 = [1, 2, 3, 4, 5, 6, 7];
        byte[] other2 = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        byte[] iim = [0x1C, 2, 0, 0, 2, 0, 4, 0x1C, 2, 5, 0, 3, (byte)'o', (byte)'l', (byte)'d'];
        byte[] irb = Irb((0x0401, other1), (0x0404, iim), (0x0425, new byte[16]), (0x0409, other2));
        // the IRB split over two APP13 segments
        int cut = 14 + 12 + 7 + 1 + 12 + 5;
        byte[] jpeg = Jpeg(
            Segment(0xED, irb[..cut]),
            Segment(0xED, [.. Encoding.ASCII.GetBytes("Photoshop 3.0\0"), .. irb[cut..][..0]])
        );
        // build the second segment properly: continuation carries the signature then the rest of the IRB bytes after 14
        byte[] sig = Encoding.ASCII.GetBytes("Photoshop 3.0\0");
        jpeg = Jpeg(Segment(0xED, irb[..cut]), Segment(0xED, [.. sig, .. irb[cut..]]));
        // The first segment must not repeat the signature twice: payload bytes 14.. of the first plus those of the second
        // concatenate into the IRB, so the first holds sig + irb[14..cut] and the second sig + irb[cut..].
        jpeg = Jpeg(Segment(0xED, irb[..cut]), Segment(0xED, [.. sig, .. irb[cut..]]));
        var set = Read(jpeg);
        Assert.NotNull(set.Iptc);
        Assert.Equal(["old"], set.Iptc!.GetStrings(2, 5));

        byte[] output = Rewrite(jpeg, new MetadataEdit().SetIptc(2, 5, ["new title"]));
        var res = Resources(output, out _);
        Assert.Equal(other1, res.First(r => r.Id == 0x0401).Data);
        Assert.Equal(other2, res.First(r => r.Id == 0x0409).Data);
        byte[] iptc = res.First(r => r.Id == 0x0404).Data;
        Assert.Equal(MD5.HashData(iptc), res.First(r => r.Id == 0x0425).Data);
        Assert.Equal(["new title"], Read(output).Iptc!.GetStrings(2, 5));

        // an IRB over 65,519 bytes spans consecutive APP13 segments, each starting with the signature
        var values = Enumerable.Range(0, 5).Select(i => new string((char)('a' + i), 20_000)).ToList();
        byte[] big = Rewrite(jpeg, new MetadataEdit().SetIptc(2, 5, values));
        _ = Resources(big, out int segments);
        Assert.True(segments >= 2, "segments: " + segments);
        Assert.Equal(values, Read(big).Iptc!.GetStrings(2, 5).ToList());
    }

    private static string? DescriptionOf(MetadataSet set)
    {
        var d = set.Xmp!.Get(Dc, "description")!;
        return d.Items.Count > 0 ? d.Items[0].Value : d.Value;
    }

    // ---- A10 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a10_typed_edit_writes_every_block_the_container_holds()
    {
        byte[] source = CaseBytes("jpeg-full");
        var edit = new MetadataEdit()
            .SetDescription("Typed description")
            .SetTitle("Typed title")
            .SetCreators(["Ann", "Bob"])
            .SetCopyright("(c) typed")
            .SetKeywords(["k1", "k2"])
            .SetRating(3)
            .SetGps(10.5, -20.25, 30);
        byte[] output = Rewrite(source, edit, out var result);
        var set = Read(output);
        Assert.Equal("Typed description", set.Properties.Description);
        Assert.Equal("Typed title", set.Properties.Title);
        Assert.Equal(["Ann", "Bob"], set.Properties.Creators.ToArray());
        Assert.Equal("(c) typed", set.Properties.Copyright);
        Assert.Equal(["k1", "k2"], set.Properties.Keywords.ToArray());
        Assert.Equal(3, set.Properties.Rating);
        Assert.InRange(set.Properties.Gps!.Value.Latitude, 10.5 - 1e-6, 10.5 + 1e-6);
        Assert.InRange(set.Properties.Gps.Value.Longitude, -20.25 - 1e-6, -20.25 + 1e-6);
        Assert.True(set.Exif!.Ifd0.Find(270) is not null);
        Assert.Equal("Typed description", DescriptionOf(set));
        Assert.Equal("Typed description", set.Iptc!.GetString(2, 120));
        Assert.Equal(["k1", "k2"], set.Iptc.GetStrings(2, 25).ToArray());
        Assert.Equal(
            new byte[] { 0x1B, 0x25, 0x47 },
            set.Iptc.DataSets.First(d => d.Record == 1 && d.Number == 90).Value.ToArray()
        );
        var res = Resources(output, out _);
        Assert.Equal(MD5.HashData(res.First(r => r.Id == 0x0404).Data), res.First(r => r.Id == 0x0425).Data);
        Assert.Empty(result.UnplacedProperties);

        // IPTC is written only when the source had it
        byte[] plain = CaseBytes("makernote-canon");
        Assert.Null(Read(plain).Iptc);
        Assert.Null(Read(Rewrite(plain, new MetadataEdit().SetDescription("d"))).Iptc);
    }

    // ---- A11 ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("webp-vp8.webp", false)]
    [InlineData("webp-vp8l-alpha.webp", true)]
    public void a11_simple_webp_gains_vp8x_with_canvas_and_alpha(string name, bool alpha)
    {
        byte[] source = CorpusBytes("metadata-rewrite/sources/" + name);
        Assert.NotEqual("VP8X", Encoding.ASCII.GetString(source, 12, 4));
        byte[] output = Rewrite(source, new MetadataEdit().SetDescription("a description"));
        Assert.Equal("VP8X", Encoding.ASCII.GetString(output, 12, 4));
        byte flags = output[20];
        Assert.Equal(alpha, (flags & 0x10) != 0);
        int w = (output[24] | output[25] << 8 | output[26] << 16) + 1;
        int h = (output[27] | output[28] << 8 | output[29] << 16) + 1;
        var registry = CodecRegistry.CreateDefault();
        using var a = Mem(source);
        using var b = Mem(output);
        using var pa = registry.DecodeToBuffer(a, cancellationToken: Ct);
        using var pb = registry.DecodeToBuffer(b, cancellationToken: Ct);
        Assert.Equal((pa.Width, pa.Height), (w, h));
        Assert.Equal((pa.Width, pa.Height), (pb.Width, pb.Height));
        for (int y = 0; y < pa.Height; y++)
            Assert.True(pa.GetRow(0, y).SequenceEqual(pb.GetRow(0, y)));
    }

    // ---- A12 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a12_tiff_rewrite_is_append_only()
    {
        byte[] source = CaseBytes("tiff-full");
        byte[] output = Rewrite(source, new MetadataEdit().SetDescription("Appended description of some length"));
        Assert.True(output.Length > source.Length);
        int run = 0,
            longest = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] != output[i] && output[i] != 0)
            {
                run++;
                longest = Math.Max(longest, run);
            }
            else
                run = 0;
        }
        Assert.True(longest <= 4, "a changed non-zero run of " + longest + " bytes is longer than a pointer");
    }

    private sealed class SparseSource(byte[] head, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int n = (int)Math.Min(destination.Length, Math.Max(0, length - offset));
            for (int i = 0; i < n; i++)
                destination[i] = offset + i < head.Length ? head[offset + i] : (byte)0;
            return n;
        }

        public void Dispose() { }
    }

    [Fact]
    public void a12_classic_tiff_past_4gib_is_refused_before_any_byte()
    {
        byte[] head = Tiff();
        using var source = new SparseSource(head, 4_294_967_000L);
        using var output = new MemoryStream();
        var thrown = Record.Exception(() =>
            MetadataWriter.Rewrite(source, output, new MetadataEdit().SetDescription(new string('d', 600)), null, Ct)
        );
        Assert.NotNull(thrown);
        Assert.True(thrown is FileFormatException or NotSupportedException, thrown.GetType().Name);
        Assert.Equal(0, output.Length);
    }

    // ---- A16 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a16_thumbnails_are_listed_and_readable()
    {
        byte[] thumb = Jpeg();
        byte[] data = Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetThumbnail(thumb));
        var set = Read(data);
        Assert.Single(set.Thumbnails);
        using (var s0 = Mem(data))
            Assert.Equal(thumb, set.Thumbnails[0].ReadBytes(s0));
        using var source = Mem(data);
        foreach (var t in set.Thumbnails)
        {
            Assert.Equal("jpeg", t.FormatId);
            byte[] bytes = t.ReadBytes(source);
            Assert.Equal(t.Length, bytes.Length);
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, bytes[..2]);
        }
        var heic = Read(CaseBytes("heic-full"));
        using var hs = Mem(CaseBytes("heic-full"));
        foreach (var t in heic.Thumbnails)
            Assert.Equal(t.Length, t.ReadBytes(hs).Length);
    }

    // ---- A20 ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("jpeg-full")]
    [InlineData("tiff-full")]
    [InlineData("png-full")]
    [InlineData("heic-full")]
    [InlineData("jxl-brob")]
    public void a20_cancelled_token_stops_read_and_rewrite(string id)
    {
        byte[] data = CaseBytes(id);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var source = Mem(data);
        Assert.ThrowsAny<OperationCanceledException>(() => MetadataReader.Read(source, null, cts.Token));
        using var output = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            MetadataWriter.Rewrite(
                source,
                output,
                new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, 315, 2, 2, [0x41, 0]),
                null,
                cts.Token
            )
        );
    }

    // ---- A21 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a21_reads_stay_out_of_image_data()
    {
        byte[] small = CaseBytes("jpeg-full");
        int sos = Sos(small);
        byte[] jpeg = [.. small[..(sos + 14)], .. Enumerable.Repeat((byte)0x11, 3_000_000), 0xFF, 0xD9];
        using (var counting = new CountingSource(Mem(jpeg)))
        {
            var set = MetadataReader.Read(counting, null, Ct);
            Assert.NotNull(set.Exif);
            Assert.True(counting.Total < 200_000, "JPEG read " + counting.Total + " bytes");
        }
        byte[] tiff = Tiff(stripBytes: 3_000_000);
        using (var counting = new CountingSource(Mem(tiff)))
        {
            var set = MetadataReader.Read(counting, null, Ct);
            Assert.NotNull(set.Exif);
            Assert.True(counting.Total < 200_000, "TIFF read " + counting.Total + " bytes");
        }
    }

    // ---- A22 / A23 / A24 / A37 ------------------------------------------------------------------------------------

    private static DocumentMetadataFactory Doc(ImageMetadata blocks) => new(blocks);

    private sealed record DocumentMetadataFactory(ImageMetadata Blocks);

    private static async Task<(byte[] Bytes, System.Collections.Immutable.ImmutableArray<OperationWarning> Warnings)> ExportAsync(
        ImageMetadata blocks,
        MetadataPolicy policy
    )
    {
        var size = new SizeI(16, 16);
        var metadata = new DocumentMetadata
        {
            ExifBlock = blocks.Exif ?? [],
            XmpBlock = blocks.Xmp ?? [],
            IptcBlock = blocks.Iptc ?? [],
        };
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfile.DisplayP3.Id,
            GroupLayer.NewRoot(size),
            metadata
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-metadata-{Guid.NewGuid():N}.jpg");
        try
        {
            var settings = new ExportSettings(
                "jpeg",
                new JpegOptions(90, ChromaSubsampling.Y420),
                Resize: null,
                policy,
                ExportColorMode.KeepWorkingProfile
            );
            var result = await service.ExportAsync(revision, path, settings, null, Ct);
            return (await File.ReadAllBytesAsync(path, Ct), result.Warnings);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    private static (string Ns, string Name)[] XmpNames(XmpPacket x) => x.Properties.Select(p => (p.Namespace, p.Name)).ToArray();

    [Fact]
    public async Task a22_strip_location_and_copyright_only()
    {
        ImageMetadata blocks = Read(Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetThumbnail(Jpeg()))).ToBlocks();
        var before = MetadataReader.Parse(blocks);
        Assert.NotNull(before.Exif!.Gps);
        Assert.NotNull(before.Exif.Ifd1);

        var (loc, _) = await ExportAsync(blocks, MetadataPolicy.StripLocation);
        var s = Read(loc);
        Assert.Null(s.Exif!.Gps);
        Assert.Null(s.Exif.MakerNote);
        Assert.Null(s.Exif.Ifd1);
        Assert.Empty(s.Thumbnails);
        Assert.NotNull(s.Exif.Ifd0.Find(271));
        Assert.DoesNotContain(
            s.Xmp!.Properties,
            p => p.Name.StartsWith("GPS", StringComparison.Ordinal) || p.Name.StartsWith("Gps", StringComparison.Ordinal)
        );
        string[] gone = ["CountryCode", "City", "State", "Country", "Location", "LocationCreated", "LocationShown"];
        Assert.DoesNotContain(s.Xmp.Properties, p => gone.Contains(p.Name));
        foreach (byte n in new byte[] { 26, 27, 100 })
            Assert.Empty(s.Iptc!.GetStrings(2, n));
        Assert.NotEmpty(s.Iptc!.GetStrings(2, 120));
        Assert.NotNull(s.Xmp.Get(Dc, "title"));

        var (rights, _) = await ExportAsync(blocks, MetadataPolicy.CopyrightOnly);
        var r = Read(rights);
        Assert.Null(r.Exif!.Gps);
        Assert.Null(r.Exif.Ifd1);
        Assert.Null(r.Exif.MakerNote);
        Assert.Null(r.Exif.ExifIfd);
        Assert.All(r.Exif.Ifd0.Entries, e => Assert.Contains((int)e.Tag, new[] { 315, 33432 }));
        Assert.All(
            XmpNames(r.Xmp!),
            p =>
                Assert.True(
                    p.Ns == "http://ns.adobe.com/xap/1.0/rights/"
                        || (p.Ns == Dc && p.Name is "creator" or "rights")
                        || p.Name is "Credit" or "CreatorContactInfo",
                    p.ToString()
                )
        );
        Assert.NotEmpty(r.Xmp!.Properties);
        Assert.Empty(r.Iptc!.GetStrings(2, 120));
        Assert.Empty(r.Iptc.GetStrings(2, 25));
        Assert.NotEmpty(r.Iptc.GetStrings(2, 116));

        foreach (var policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
        {
            var (bytes, _) = await ExportAsync(blocks, policy);
            Assert.Null(Read(bytes).Exif?.Ifd1);
        }
    }

    [Fact]
    public async Task a23_preserve_keeps_every_entry_but_ifd1()
    {
        ImageMetadata blocks = Read(CaseBytes("jpeg-full")).ToBlocks();
        var before = MetadataReader.Parse(blocks).Exif!;
        var (bytes, _) = await ExportAsync(blocks, MetadataPolicy.Preserve);
        var after = Read(bytes).Exif!;
        Assert.Null(after.Ifd1);
        static string[] T(ExifDirectory? d) =>
            d?.Entries.Where(e => e.Tag != 274).Select(e => e.Tag.ToString(CultureInfo.InvariantCulture)).ToArray() ?? [];
        Assert.Equal(T(before.Ifd0), T(after.Ifd0));
        Assert.Equal(T(before.ExifIfd), T(after.ExifIfd));
        Assert.Equal(T(before.Gps), T(after.Gps));
        var (stripped, _) = await ExportAsync(blocks, MetadataPolicy.StripAll);
        Assert.Null(Read(stripped).Exif);
    }

    [Fact]
    public void a24_presets_store_the_new_policies_by_name()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-qa-presets-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ExportPresetStore(path);
            var jpeg = new JpegOptions(90, ChromaSubsampling.Y420);
            var presets = System.Collections.Immutable.ImmutableArray.Create(
                new ExportPreset(
                    "loc",
                    new ExportSettings(
                        "jpeg",
                        jpeg,
                        Resize: null,
                        MetadataPolicy.StripLocation,
                        ExportColorMode.KeepWorkingProfile
                    )
                ),
                new ExportPreset(
                    "rights",
                    new ExportSettings(
                        "jpeg",
                        jpeg,
                        Resize: null,
                        MetadataPolicy.CopyrightOnly,
                        ExportColorMode.KeepWorkingProfile
                    )
                )
            );
            store.Save(presets);
            string text = File.ReadAllText(path);
            Assert.Contains("StripLocation", text);
            Assert.Contains("CopyrightOnly", text);
            var loaded = new ExportPresetStore(path).Load();
            Assert.Equal(MetadataPolicy.StripLocation, loaded[0].Settings.Metadata);
            Assert.Equal(MetadataPolicy.CopyrightOnly, loaded[1].Settings.Metadata);

            // a preset written before the epic: only Preserve and StripAll names
            File.WriteAllText(path, text.Replace("StripLocation", "StripAll").Replace("CopyrightOnly", "Preserve"));
            var old = new ExportPresetStore(path).Load();
            Assert.Equal(MetadataPolicy.StripAll, old[0].Settings.Metadata);
            Assert.Equal(MetadataPolicy.Preserve, old[1].Settings.Metadata);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task a37_extended_xmp_survives_a_jpeg_export_under_preserve()
    {
        ImageMetadata blocks = Read(CaseBytes("jpeg-extended-xmp")).ToBlocks();
        Assert.True(blocks.Xmp!.Length > 65_502);
        var (bytes, warnings) = await ExportAsync(blocks, MetadataPolicy.Preserve);
        Assert.DoesNotContain(warnings, w => w.Code.Contains("oversize", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(blocks.Xmp, Read(bytes).ToBlocks().Xmp);
        var (without, _) = await ExportAsync(blocks with { Xmp = null }, MetadataPolicy.Preserve);
        Assert.Equal(without.AsSpan(Sos(without)).ToArray(), bytes.AsSpan(Sos(bytes)).ToArray());
    }

    // ---- A27 ------------------------------------------------------------------------------------------------------

    private static string SourceRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir)!;
        return Path.Combine(dir!, "src", "Darkraise");
    }

    [Fact]
    public void a27_metadata_module_layering()
    {
        string root = SourceRoot();
        foreach (
            string file in System.IO.Directory.EnumerateFiles(
                Path.Combine(root, "Imaging", "Metadata"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("Darkraise.Imaging.Documents", text);
            Assert.DoesNotContain("Darkraise.Imaging.Formats", text);
        }
        foreach (string folder in new[] { "Imaging/Codecs", "Imaging/Pixels", "Imaging/Resampling", "Imaging/Color" })
        foreach (
            string file in System.IO.Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories)
        )
            Assert.DoesNotContain("Darkraise.Imaging.Metadata", File.ReadAllText(file));
    }

    [Fact]
    public void a27_codec_pixel_and_container_files_did_not_change()
    {
        string root = Path.GetDirectoryName(SourceRoot())!;
        root = Path.GetDirectoryName(root)!;
        var psi = new System.Diagnostics.ProcessStartInfo(
            "git",
            "diff --name-only 898419eb02a06f402f13fa41868fae9cd8dc6414 d76d72a5c -- src/Darkraise/Imaging/Codecs src/Darkraise/Imaging/Pixels src/Darkraise/IO/Containers"
        )
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(30_000));
        Assert.Equal("", output.Trim());
    }

    // ---- A31 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a31_jxl_icc_and_orientation_and_refusals()
    {
        foreach (var row in Reads.Where(r => r.TryGetProperty("jxl", out _) && !r.TryGetProperty("mode", out _)))
        {
            var jxl = row.GetProperty("jxl");
            string id = row.GetProperty("id").GetString()!;
            var set = Read(CaseBytes(id));
            Assert.Equal(jxl.GetProperty("iccSha256").GetString(), Sha(set.Icc!.Bytes.ToArray()));
            Assert.Equal(jxl.GetProperty("orientation").GetInt32(), set.Properties.Orientation);
        }
        NotSupportedBeforeAnyByte(CaseBytes("jxl-bare-lossless"), new MetadataEdit().Remove(MetadataKinds.Icc));
        NotSupportedBeforeAnyByte(CaseBytes("jxl-jxlp-header"), new MetadataEdit().SetIccProfile(Hex(RewriteIcc())));
    }

    // ---- A32 ------------------------------------------------------------------------------------------------------

    private static void NothingElseChanged(byte[] source, byte[] output)
    {
        int run = 0,
            longest = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] != output[i] && output[i] != 0)
            {
                run++;
                longest = Math.Max(longest, run);
            }
            else
                run = 0;
        }
        Assert.True(longest <= 4, "a changed non-zero run of " + longest + " bytes");
    }

    private static bool Contains(byte[] haystack, byte[] needle) => needle.Length > 0 && haystack.AsSpan().IndexOf(needle) >= 0;

    [Theory]
    [InlineData("metadata-rewrite/sources/dng-gps.dng", true)]
    [InlineData("metadata-rewrite/sources/heic-gps.heic", true)]
    [InlineData("metadata/cases/jpeg-full.jpg", false)]
    [InlineData("metadata/cases/tiff-full.tif", true)]
    public void a32_remove_gps_leaves_no_gps_value_bytes(string file, bool checkZeroed)
    {
        byte[] source = CorpusBytes(file);
        var set = Read(source);
        Assert.NotNull(set.Exif!.Gps);
        using var src = Mem(source);
        var values = set.Exif.Gps!.Entries.Where(e => e.Type == 5 && e.Count > 1).Select(e => e.ReadValue(src)).ToList();
        Assert.NotEmpty(values);
        values.ForEach(v => Assert.True(Contains(source, v)));
        byte[] output = Rewrite(source, new MetadataEdit().RemoveGps());
        Assert.Null(Read(output).Exif?.Gps);
        values.ForEach(v => Assert.False(Contains(output, v), "a GPS value survives in the output"));
        if (checkZeroed && output.Length >= source.Length)
            NothingElseChanged(source, output);
    }

    [Theory]
    [InlineData("metadata/cases/tiff-full.tif")]
    [InlineData("metadata/cases/heic-full.heic")]
    public void a32_remove_xmp_leaves_no_packet(string file)
    {
        byte[] source = CorpusBytes(file);
        var set = Read(source);
        byte[] packet = set.ToBlocks().Xmp!;
        Assert.NotEmpty(packet);
        Assert.True(Contains(source, packet[..Math.Min(80, packet.Length)]));
        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Xmp));
        Assert.Null(Read(output).Xmp);
        Assert.False(Contains(output, packet[..Math.Min(80, packet.Length)]));
        Assert.False(Contains(output, Encoding.UTF8.GetBytes("xmpmeta")));
    }

    // ---- A33 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a33_unreadable_blocks_refuse_the_edit_unless_replaced()
    {
        foreach (
            var (file, edit) in new (byte[], MetadataEdit)[]
            {
                (CaseBytes("bad-xmp-xml"), new MetadataEdit().SetRating(3)),
                (CaseBytes("bad-exif-not-tiff"), new MetadataEdit().SetDescription("d")),
                (CaseBytes("bad-exif-ifd-loop"), new MetadataEdit().SetDescription("d")),
            }
        )
        {
            using var source = Mem(file);
            using var output = new MemoryStream();
            var ex = Assert.Throws<MalformedFileException>(() => MetadataWriter.Rewrite(source, output, edit, null, Ct));
            Assert.Equal(0, output.Length);
            Assert.True(ex.Message.Length > 10);
        }
        // the first file with ReplaceUnreadableBlocks writes and records the replaced block
        byte[] replaced = Rewrite(
            CaseBytes("bad-xmp-xml"),
            new MetadataEdit().SetRating(3),
            out var result,
            new MetadataWriteOptions { ReplaceUnreadableBlocks = true }
        );
        Assert.True((result.ReplacedBlocks & MetadataKinds.Xmp) != 0);
        Assert.Equal(3, Read(replaced).Properties.Rating);
        // removing the unreadable block always works
        byte[] removed = Rewrite(CaseBytes("bad-xmp-xml"), new MetadataEdit().Remove(MetadataKinds.Xmp));
        Assert.Null(Read(removed).Xmp);

        // a looping GPS pointer: IFD0's GPS pointer (34853) aimed at IFD0 itself
        byte[] gpsLoop = JpegGpsLoop(CaseBytes("jpeg-full"));
        using (var source = Mem(gpsLoop))
        using (var output = new MemoryStream())
        {
            Assert.Throws<MalformedFileException>(() =>
                MetadataWriter.Rewrite(source, output, new MetadataEdit().SetDescription("d"), null, Ct)
            );
            Assert.Equal(0, output.Length);
        }
    }

    private static byte[] JpegGpsLoop(byte[] jpeg)
    {
        byte[] copy = (byte[])jpeg.Clone();
        int exifAt = copy.AsSpan().IndexOf("Exif\0\0"u8);
        int tiff = exifAt + 6;
        bool le = copy[tiff] == 'I';
        uint ifd0 = le
            ? BinaryPrimitives.ReadUInt32LittleEndian(copy.AsSpan(tiff + 4))
            : BinaryPrimitives.ReadUInt32BigEndian(copy.AsSpan(tiff + 4));
        int count = le
            ? BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(tiff + (int)ifd0))
            : BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(tiff + (int)ifd0));
        for (int i = 0; i < count; i++)
        {
            int e = tiff + (int)ifd0 + 2 + 12 * i;
            ushort tag = le
                ? BinaryPrimitives.ReadUInt16LittleEndian(copy.AsSpan(e))
                : BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(e));
            if (tag == 34853)
            {
                if (le)
                    BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(e + 8), ifd0);
                else
                    BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(e + 8), ifd0);
                return copy;
            }
        }
        throw new InvalidOperationException("no GPS pointer");
    }

    [Fact]
    public async Task a33_export_carries_or_drops_unreadable_blocks()
    {
        ImageMetadata blocks = Read(CaseBytes("bad-xmp-xml")).ToBlocks();
        var (_, keep) = await ExportAsync(blocks, MetadataPolicy.Preserve);
        Assert.Contains(keep, w => w.Code == "export.metadata-unreadable");
        var (dropped, drop) = await ExportAsync(blocks, MetadataPolicy.StripLocation);
        Assert.Contains(drop, w => w.Code == "export.metadata-not-carried");
        Assert.Null(Read(dropped).ToBlocks().Xmp);
    }

    // ---- A34 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a34_heif_and_jxl_orientation_follow_the_container()
    {
        var heic = Read(CaseBytes("heic-irot-disagree"));
        Assert.Equal(6, heic.Properties.Orientation);
        Assert.Contains(heic.Warnings, w => w.Kind == MetadataWarningKind.Orientation);
        foreach (var row in Reads.Where(r => r.TryGetProperty("jxl", out _) && !r.TryGetProperty("mode", out _)))
        {
            var set = Read(CaseBytes(row.GetProperty("id").GetString()!));
            Assert.Equal(row.GetProperty("jxl").GetProperty("orientation").GetInt32(), set.Properties.Orientation);
        }
        foreach (string id in new[] { "heic-full", "avif-full", "jxl-bare-lossless" })
            NotSupportedBeforeAnyByte(CaseBytes(id), new MetadataEdit().SetOrientation(8));
    }

    // ---- A35 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a35_sniffing_and_jpeg_limits()
    {
        Assert.Equal("tiff", Read(CaseBytes("orf-trimmed")).ContainerId);
        Assert.Equal("tiff", Read(CaseBytes("rw2-trimmed")).ContainerId);
        Assert.Equal("heif", Read(CaseBytes("heif-major-msf1")).ContainerId);
        Assert.Equal("avif", Read(CaseBytes("avif-major-mif1")).ContainerId);
        foreach (string id in new[] { "dng-original-raw", "bigtiff-tile-tables" })
            Assert.NotNull(Read(CaseBytes(id)).Exif);
        var over = Read(
            CaseBytes("tiff-xmp-over-cap"),
            new MetadataReadOptions { Limits = MetadataLimits.Default with { MaxBlockBytes = 8192 } }
        );
        Assert.NotNull(over.Exif);
        Assert.Contains(over.Warnings, w => w.Kind == MetadataWarningKind.Xmp);

        byte[] tiff = Read(CaseBytes("cr2-trimmed")).ToBlocks().Exif!;
        var blocks = MetadataReader.Parse(new ImageMetadata(Exif: tiff));
        Assert.Null(blocks.Exif!.Ifd1);
        Assert.Null(blocks.Exif.Ifd0.Find(273));
        Assert.Null(blocks.Exif.Ifd0.Find(279));

        using var source = Mem(CaseBytes("jpeg-full"));
        using var output = new MemoryStream();
        Assert.Throws<ImageLimitExceededException>(() =>
            MetadataWriter.Rewrite(
                source,
                output,
                new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, 0xC123, 7, 70_000, new byte[70_000]),
                null,
                Ct
            )
        );
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void a35_mpf_second_image_survives_an_edit()
    {
        byte[] source = CaseBytes("jpeg-mpf-two-images");
        byte[] output = Rewrite(
            source,
            new MetadataEdit().SetDescription("mpf edit").SetXmpProperty(Dc, "title", XmpProperty.LangAlt("t"))
        );
        int Second(byte[] f)
        {
            int m = f.AsSpan().IndexOf("MPF\0"u8);
            int t = m + 4;
            bool le = f[t] == 'I';
            ushort U16(int o) =>
                le ? BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(f.AsSpan(o));
            uint U32(int o) =>
                le ? BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(f.AsSpan(o));
            int ifd = t + (int)U32(t + 4);
            int count = U16(ifd);
            for (int i = 0; i < count; i++)
            {
                int e = ifd + 2 + 12 * i;
                if (U16(e) == 0xB002)
                {
                    int list = t + (int)U32(e + 8);
                    return t + (int)U32(list + 16 + 8);
                }
            }
            throw new InvalidOperationException("no MP entry list");
        }
        int at = Second(output);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, output[at..(at + 2)]);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, source[Second(source)..(Second(source) + 2)]);
    }

    // ---- A36 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void a36_codec_blocks_equal_the_modules()
    {
        var registry = CodecRegistry.CreateDefault();
        int compared = 0;
        string[] skip = ["jpeg-extended-xmp", "png-raw-profiles"];
        foreach (var row in Reads)
        {
            string id = row.GetProperty("id").GetString()!;
            string container = row.GetProperty("container").GetString()!;
            if (
                row.TryGetProperty("mode", out _)
                || row.TryGetProperty("limits", out _)
                || skip.Contains(id)
                || container is not ("jpeg" or "png" or "webp" or "gif")
            )
                continue;
            byte[] data = CaseBytes(id);
            ImageInfo info;
            try
            {
                using var s = Mem(data);
                info = registry.Identify(s, cancellationToken: Ct);
            }
            catch (FileFormatException)
            {
                continue;
            }
            var set = Read(data);
            var blocks = set.ToBlocks();
            if (blocks.Exif is not null && info.Exif is not null)
            {
                Assert.Equal(blocks.Exif, info.Exif);
                compared++;
            }
            if (blocks.Xmp is not null && info.Xmp is not null)
            {
                Assert.Equal(blocks.Xmp, info.Xmp);
                compared++;
            }
            if (blocks.IccProfile is not null && info.IccProfile is not null)
            {
                Assert.Equal(blocks.IccProfile, info.IccProfile);
                compared++;
            }
            if (info.Exif is not null)
                Assert.Equal(set.Properties.Orientation, info.Orientation);
        }
        Assert.True(compared >= 10, "compared " + compared);
    }
}
