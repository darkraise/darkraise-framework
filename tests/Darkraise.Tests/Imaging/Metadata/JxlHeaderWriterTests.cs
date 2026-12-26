using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Jxl;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The header writer, checked through the header reader: the profile it encodes comes back byte for byte, and every
// header bit outside the colour encoding and the ICC stream is the source's.
public sealed class JxlHeaderWriterTests
{
    private static readonly Lazy<Dictionary<string, string>> CaseFiles = new(LoadCaseFiles);
    private static readonly Lazy<Dictionary<string, byte[]>> Profiles = new(LoadProfiles);

    // Named here so discovery reads no corpus file; lut-300k is read from the corpus inside a row.
    private static readonly string[] ProfileNames = ["cmyk", "display-p3", "gray", "lut-300k", "rgb-lut-ab", "short", "srgb"];

    public static IEnumerable<TheoryDataRow<string, string>> CasesAndProfiles() =>
        from id in CaseFiles.Value.Keys.Order(StringComparer.Ordinal)
        from profile in ProfileNames
        select new TheoryDataRow<string, string>(id, profile);

    [Fact]
    [Trait("Category", "Conformance")]
    public void Every_loaded_profile_is_named() =>
        Assert.Equal(ProfileNames.Order(StringComparer.Ordinal), Profiles.Value.Keys.Order(StringComparer.Ordinal));

    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(CasesAndProfiles))]
    public void Replace_round_trips(string id, string profile)
    {
        byte[] codestream = CorpusCodestream(CaseFiles.Value[id]);
        byte[] icc = Profiles.Value[profile];
        JxlHeaderInfo source = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());

        byte[] rewritten = Rewrite(codestream, source, icc, out int prefixLength);
        JxlHeaderInfo result = JxlHeader.Read(rewritten.AsSpan(), MetadataLimits.Default.ToJxl());

        Assert.Equal(icc, result.Icc);
        Assert.Equal(source.Orientation, result.Orientation);
        Assert.True(result.WantIcc);
        Assert.Equal(prefixLength, result.FirstFrameOffset);
        // Every corpus file already holds an ICC stream, so the colour encoding keeps its bits too.
        var before = JxlHeader.ReadLayout(codestream);
        var after = JxlHeader.ReadLayout(rewritten);
        Assert.Equal(Bits(codestream, 0, before.IccStreamStart), Bits(rewritten, 0, after.IccStreamStart));
    }

    [Fact]
    public void Enum_colour_encoding_becomes_want_icc()
    {
        // Orientation 6, a preview, Display P3 as an enum colour encoding, tone mapping; then frame bytes.
        var bits = new JxlHeaderTests.BitWriter();
        bits.Write(1, 1);
        bits.Write(5, 0);
        bits.Write(3, 1);
        bits.Write(1, 0); // all_default
        bits.Write(1, 1); // extra_fields
        bits.Write(3, 5); // orientation - 1
        bits.Write(1, 0); // have_intrinsic_size
        bits.Write(1, 1); // have_preview
        bits.Write(1, 1); // div8
        bits.Write(2, 0); // ysize_div8 = 16
        bits.Write(3, 1); // ratio 1:1
        bits.Write(1, 0); // have_animation
        bits.Write(1, 0); // bit depth: integer
        bits.Write(2, 0); // 8 bits
        bits.Write(1, 1); // modular_16_bit_buffer_sufficient
        bits.Write(2, 0); // no extra channels
        bits.Write(1, 0); // xyb_encoded
        bits.Write(1, 0); // colour encoding all_default
        bits.Write(1, 0); // want_icc
        bits.Write(2, 1); // colour space gray
        bits.Write(2, 1); // white point D65
        bits.Write(1, 0); // have_gamma
        bits.Write(2, 2); // transfer: 4-bit enum + 2
        bits.Write(4, 13 - 2); // sRGB
        bits.Write(2, 1); // intent relative
        bits.Write(1, 0); // tone mapping all_default
        bits.Write(16, 0x3C00); // intensity_target 1.0
        bits.Write(16, 0); // min_nits
        bits.Write(1, 0); // relative_to_max_display
        bits.Write(16, 0); // linear_below
        bits.Write(2, 0); // no extensions
        bits.Write(1, 1); // CustomTransformData all_default
        byte[] codestream = [0xFF, 0x0A, .. bits.ToBytes(), 0xEE, 0xEE, 0xEE];
        byte[] icc = IccProfileBuilder.Gray(2.2).Build();
        JxlHeaderInfo source = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());

        byte[] rewritten = Rewrite(codestream, source, icc, out _);
        JxlHeaderInfo result = JxlHeader.Read(rewritten.AsSpan(), MetadataLimits.Default.ToJxl());

        Assert.Equal(icc, result.Icc);
        Assert.Equal(6, result.Orientation);
        Assert.True(result.WantIcc);
        Assert.Equal(new byte[] { 0xEE, 0xEE, 0xEE }, rewritten[(int)result.FirstFrameOffset..]);
        var before = JxlHeader.ReadLayout(codestream);
        var after = JxlHeader.ReadLayout(rewritten);
        Assert.Equal(Bits(codestream, 0, before.ColorEncoding.Start), Bits(rewritten, 0, after.ColorEncoding.Start));
        Assert.Equal("01" + "10", Bits(rewritten, after.ColorEncoding.Start, after.ColorEncoding.End)); // gray kept
        Assert.Equal(
            Bits(codestream, before.ColorEncoding.End, before.IccStreamStart),
            Bits(rewritten, after.ColorEncoding.End, after.IccStreamStart)
        );
    }

    [Fact]
    public void All_default_metadata_is_spelled_out()
    {
        var bits = new JxlHeaderTests.BitWriter();
        bits.Write(1, 1);
        bits.Write(5, 0);
        bits.Write(3, 1);
        bits.Write(1, 1); // ImageMetadata all_default
        bits.Write(1, 1); // CustomTransformData all_default
        byte[] codestream = [0xFF, 0x0A, .. bits.ToBytes(), 0xEE];
        byte[] icc = ColorProfile.DisplayP3.ToIcc().ToArray();
        JxlHeaderInfo source = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());

        byte[] rewritten = Rewrite(codestream, source, icc, out _);
        JxlHeaderInfo result = JxlHeader.Read(rewritten.AsSpan(), MetadataLimits.Default.ToJxl());

        Assert.Equal(icc, result.Icc);
        Assert.Equal(1, result.Orientation);
        Assert.True(result.WantIcc);
        // all_default, extra_fields, float, 8 bits, 16-bit buffers, no extra channels, XYB, colour encoding with
        // want_icc and RGB, no extensions.
        Assert.Equal(
            "0" + "0" + "0" + "00" + "1" + "00" + "1" + "0" + "1" + "00" + "00",
            Bits(rewritten, result.ImageMetadataBitRange.Start, result.ImageMetadataBitRange.End)
        );
        Assert.Equal("1", Bits(rewritten, result.ImageMetadataBitRange.End, result.ImageMetadataBitRange.End + 1));
    }

    [Fact]
    public void Long_command_streams_stay_within_libjxls_preamble()
    {
        byte[] icc = ManyTagsProfile(300);
        byte[] encoded = JxlIccPredictor.Predict(icc);
        long pos = 0;
        JxlIccPredictor.DecodeVarInt(encoded, ref pos);
        ulong commands = JxlIccPredictor.DecodeVarInt(encoded, ref pos);
        Assert.InRange((ulong)pos + commands, 0UL, 1024UL);

        byte[] codestream = CorpusCodestream(CaseFiles.Value["jxl-bare-lossless"]);
        JxlHeaderInfo source = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());
        byte[] rewritten = Rewrite(codestream, source, icc, out _);

        Assert.Equal(icc, JxlHeader.Read(rewritten.AsSpan(), MetadataLimits.Default.ToJxl()).Icc);
    }

    [Fact]
    public void Header_info_of_another_codestream_is_refused()
    {
        byte[] codestream = CorpusCodestream(CaseFiles.Value["jxl-bare-lossless"]);
        JxlHeaderInfo source = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());
        var wrong = source with { ImageMetadataBitRange = new JxlBitRange(0, 1) };

        Assert.Throws<ArgumentException>(() => JxlHeaderWriter.Replace(codestream, wrong, ColorProfile.SRgb.ToIcc().ToArray()));
        Assert.Throws<ArgumentException>(() => JxlHeaderWriter.Replace(codestream, source, []));
    }

    private static byte[] Rewrite(byte[] codestream, JxlHeaderInfo source, byte[] icc, out int prefixLength)
    {
        byte[] prefix = JxlHeaderWriter.Replace(codestream, source, icc);
        prefixLength = prefix.Length;
        return [.. prefix, .. codestream.AsSpan((int)source.FirstFrameOffset)];
    }

    private static string Bits(byte[] data, long start, long end)
    {
        var text = new StringBuilder();
        for (long bit = start; bit < end; bit++)
        {
            text.Append((data[bit >> 3] >> (int)(bit & 7)) & 1);
        }

        return text.ToString();
    }

    // A profile whose tags start at scattered offsets with scattered sizes, so each costs several command bytes.
    private static byte[] ManyTagsProfile(int tags)
    {
        int table = 128 + 4 + (tags * 12);
        int size = table + (tags * 8) + 16;
        byte[] icc = new byte[size];
        BinaryPrimitives.WriteUInt32BigEndian(icc, (uint)size);
        "acsp"u8.CopyTo(icc.AsSpan(36));
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(128), (uint)tags);
        for (int i = 0; i < tags; i++)
        {
            int entry = 132 + (i * 12);
            Encoding.ASCII.GetBytes($"z{i:D3}").CopyTo(icc, entry);
            BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(entry + 4), (uint)(table + ((tags - 1 - i) * 8)));
            BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(entry + 8), (uint)(9 + (i % 5)));
        }

        for (int i = table; i < size; i++)
        {
            icc[i] = (byte)(i * 7);
        }

        return icc;
    }

    private static byte[] CorpusCodestream(string file)
    {
        MetadataWriterTests.RequireCorpus(file.Replace('\\', '/'));
        return JxlHeaderTests.Codestream(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "metadata", file)))
        );
    }

    // One case per JPEG XL file of the corpus.
    private static Dictionary<string, string> LoadCaseFiles()
    {
        using var stream = File.OpenRead(VerificationAssets.Path(Path.Combine("conformance", "metadata", "cases.json")));
        using var document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        JsonElement cases = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("cases");
        return cases
            .EnumerateArray()
            .Where(c => c.TryGetProperty("jxl", out JsonElement jxl) && jxl.ValueKind == JsonValueKind.Object)
            .GroupBy(c => c.GetProperty("file").GetString()!, StringComparer.Ordinal)
            .ToDictionary(g => g.First().GetProperty("id").GetString()!, g => g.Key, StringComparer.Ordinal);
    }

    // The plan's five profiles, plus a v4 table profile (lutAToB and lutBToA) and one shorter than an ICC header,
    // which reach the predictor's other branches.
    private static Dictionary<string, byte[]> LoadProfiles()
    {
        byte[] lut = JxlHeader
            .Read(CorpusCodestream(Path.Combine("cases", "jxl-lz77-icc.jxl")).AsSpan(), MetadataLimits.Default.ToJxl())
            .Icc!;
        Assert.InRange(lut.Length, 300_000, 400_000);
        return new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["srgb"] = ColorProfile.SRgb.ToIcc().ToArray(),
            ["display-p3"] = ColorProfile.DisplayP3.ToIcc().ToArray(),
            ["lut-300k"] = lut,
            ["gray"] = IccProfileBuilder.Gray(2.2).Build(),
            ["cmyk"] = IccProfileBuilder.CmykTable(withB2A: true).Build(),
            ["rgb-lut-ab"] = IccProfileBuilder.RgbTable(4).Build(),
            ["short"] = ColorProfile.SRgb.ToIcc()[..100].ToArray(),
        };
    }
}
