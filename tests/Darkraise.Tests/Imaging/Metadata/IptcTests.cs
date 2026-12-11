using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class IptcTests
{
    private static readonly byte[] Utf8Escape = [0x1B, 0x25, 0x47];

    [Fact]
    public void Reads_standard_and_extended_datasets()
    {
        var big = new byte[40_000];
        Array.Fill(big, (byte)'x');
        byte[] iim =
        [
            .. DataSet(2, 0, [0, 4]),
            .. DataSet(2, 120, "Short caption"u8),
            .. Extended(2, 120, big),
            .. DataSet(2, 25, "kw"u8),
        ];

        var data = Read(iim, new MetadataReadOptions(), []);

        Assert.NotNull(data);
        Assert.Equal([(2, 0), (2, 120), (2, 120), (2, 25)], data.DataSets.Select(d => ((int)d.Record, (int)d.Number)));
        Assert.Equal("Short caption"u8.ToArray(), data.DataSets[1].Value.ToArray());
        Assert.Equal(big, data.DataSets[2].Value.ToArray());
        Assert.Equal(["Short caption", new string('x', 40_000)], data.GetStrings(2, 120));
        Assert.Equal("Short caption", data.GetString(2, 120));
        Assert.Null(data.GetString(2, 5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Honours_coded_character_set(bool utf8Marker)
    {
        byte[] text = Encoding.UTF8.GetBytes("Ünïcode");
        byte[] iim = utf8Marker ? [.. DataSet(1, 90, Utf8Escape), .. DataSet(2, 120, text)] : DataSet(2, 120, text);

        var data = Read(iim, new MetadataReadOptions(), []);

        Assert.Equal(utf8Marker ? "Ünïcode" : Encoding.Latin1.GetString(text), data!.GetString(2, 120));
    }

    [Fact]
    public void ToBytes_sets_utf8()
    {
        byte[] latin1 = Encoding.Latin1.GetBytes("Café");
        byte[] iim =
        [
            .. DataSet(1, 0, [0, 4]),
            .. DataSet(2, 0, [0, 4]),
            .. DataSet(2, 120, latin1),
            .. DataSet(2, 202, [0xE9, 0x01]),
        ];
        var data = Read(iim, new MetadataReadOptions(), [])!;

        byte[] written = data.ToBytes();

        var back = Read(written, new MetadataReadOptions(), [])!;
        Assert.Equal((1, 90), ((int)back.DataSets[0].Record, (int)back.DataSets[0].Number));
        Assert.Equal(Utf8Escape, back.DataSets[0].Value.ToArray());
        Assert.Equal([(1, 90), (1, 0), (2, 0), (2, 120), (2, 202)], back.DataSets.Select(d => ((int)d.Record, (int)d.Number)));
        Assert.Equal("Café", back.GetString(2, 120));
        Assert.Equal(Encoding.UTF8.GetBytes("Café"), back.DataSets[3].Value.ToArray());
        Assert.Equal(new byte[] { 0xE9, 0x01 }, back.DataSets[4].Value.ToArray());
        Assert.Equal(written, back.ToBytes());
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The IPTC digest resource is defined as MD5."
    )]
    public void Irb_keeps_other_resources()
    {
        byte[] oldIim = DataSet(2, 120, "old"u8);
        byte[] thumbnail = [1, 2, 3, 4, 5, 6, 7];
        byte[] resolution = [0, 72, 0, 0, 0, 1, 0, 1, 0, 72, 0, 0, 0, 1, 0, 1];
        byte[] irb =
        [
            .. Resource(0x0404, "", oldIim),
            .. Resource(0x0425, "", MD5.HashData(oldIim)),
            .. Resource(0x040C, "thumb", thumbnail),
            .. Resource(0x03ED, "", resolution),
        ];
        var block = IrbBlock.Parse(irb);
        byte[] newIim = DataSet(2, 120, "a new caption"u8);

        byte[] written = block.With(0x0404, newIim).With(0x0425, IrbBlock.Digest(newIim)).ToBytes();

        var back = IrbBlock.Parse(written);
        Assert.Equal(newIim, back.Get(0x0404)!.Value.ToArray());
        Assert.Equal(MD5.HashData(newIim), back.Get(0x0425)!.Value.ToArray());
        Assert.Equal(thumbnail, back.Get(0x040C)!.Value.ToArray());
        Assert.Equal(resolution, back.Get(0x03ED)!.Value.ToArray());
        Assert.Equal(Resource(0x040C, "thumb", thumbnail), Slice(written, Resource(0x040C, "thumb", thumbnail)));
        Assert.Equal(Resource(0x03ED, "", resolution), Slice(written, Resource(0x03ED, "", resolution)));
        Assert.Equal(irb, block.ToBytes());
        Assert.Null(back.Get(0x0422));
    }

    [Fact]
    public void A_resource_appended_after_an_unpadded_odd_last_resource_stays_aligned()
    {
        byte[] odd = [1, 2, 3];
        byte[] last = Resource(0x03ED, "", odd);
        byte[] irb = last[..^1];
        byte[] iim = DataSet(2, 120, "caption"u8);

        byte[] written = IrbBlock.Parse(irb).With(0x0404, iim).ToBytes();

        var back = IrbBlock.Parse(written);
        Assert.Equal(odd, back.Get(0x03ED)!.Value.ToArray());
        Assert.Equal(iim, back.Get(0x0404)!.Value.ToArray());
    }

    [Fact]
    public void Dataset_cap()
    {
        byte[] iim = [.. Enumerable.Range(0, 11).SelectMany(i => DataSet(2, 25, [(byte)('a' + i)]))];
        var limits = new MetadataLimits { MaxIptcDataSets = 10 };

        Assert.Throws<ImageLimitExceededException>(() =>
            Read(iim, new MetadataReadOptions { Limits = limits, Strict = true }, [])
        );
        var warnings = new List<MetadataWarning>();
        Assert.Null(Read(iim, new MetadataReadOptions { Limits = limits }, warnings));
        var warning = Assert.Single(warnings);
        Assert.Equal(MetadataWarningKind.Iptc, warning.Kind);
        Assert.Equal(nameof(ImageLimitExceededException), warning.ExceptionType);
        Assert.NotNull(Read(iim[..^6], new MetadataReadOptions { Limits = limits }, []));
    }

    [Fact]
    public void Truncated_dataset_is_malformed()
    {
        byte[] iim = DataSet(2, 120, "caption"u8)[..^2];

        Assert.Throws<MalformedFileException>(() => Read(iim, new MetadataReadOptions { Strict = true }, []));
        var warnings = new List<MetadataWarning>();
        Assert.Null(Read(iim, new MetadataReadOptions(), warnings));
        Assert.Equal(nameof(MalformedFileException), Assert.Single(warnings).ExceptionType);
        Assert.Empty(Read([.. DataSet(2, 25, "a"u8), 0, 0, 0], new MetadataReadOptions(), warnings)!.DataSets.Skip(1));
    }

    [Fact]
    public void With_and_without()
    {
        byte[] iim =
        [
            .. DataSet(2, 0, [0, 4]),
            .. DataSet(2, 25, "old1"u8),
            .. DataSet(2, 80, "By"u8),
            .. DataSet(2, 25, "old2"u8),
            .. DataSet(2, 120, "caption one"u8),
            .. DataSet(2, 120, "caption two"u8),
        ];
        var data = Read(iim, new MetadataReadOptions(), [])!;

        var edited = data.With(2, 25, ["a", "b"]).Without(2, 120);

        Assert.Equal([(2, 0), (2, 25), (2, 25), (2, 80)], edited.DataSets.Select(d => ((int)d.Record, (int)d.Number)));
        Assert.Equal(["a", "b"], edited.GetStrings(2, 25));
        Assert.Equal("By"u8.ToArray(), edited.DataSets[3].Value.ToArray());
        Assert.Equal(new byte[] { 0, 4 }, edited.DataSets[0].Value.ToArray());
        Assert.Equal(data.DataSets.Count, Read(iim, new MetadataReadOptions(), [])!.DataSets.Count);

        var added = data.Without(2, 25).With(2, 90, ["Zürich"]);
        Assert.Equal(
            [(1, 90), (2, 0), (2, 80), (2, 90), (2, 120), (2, 120)],
            added.DataSets.Select(d => ((int)d.Record, (int)d.Number))
        );
        Assert.Equal("Zürich", added.GetString(2, 90));
        Assert.Equal("caption one", added.GetString(2, 120));
    }

    private static IptcData? Read(byte[] iim, MetadataReadOptions options, List<MetadataWarning> warnings) =>
        IimCodec.Read(iim, options, warnings);

    private static byte[] DataSet(byte record, byte number, ReadOnlySpan<byte> value)
    {
        var bytes = new byte[5 + value.Length];
        bytes[0] = 0x1C;
        bytes[1] = record;
        bytes[2] = number;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(3), (ushort)value.Length);
        value.CopyTo(bytes.AsSpan(5));
        return bytes;
    }

    private static byte[] Extended(byte record, byte number, byte[] value)
    {
        var bytes = new byte[9 + value.Length];
        bytes[0] = 0x1C;
        bytes[1] = record;
        bytes[2] = number;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(3), 0x8004);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(5), (uint)value.Length);
        value.CopyTo(bytes, 9);
        return bytes;
    }

    // One 8BIM resource: signature, id, a Pascal name padded to an even length, the size, and the data padded to an
    // even length.
    private static byte[] Resource(ushort id, string name, byte[] data)
    {
        var list = new List<byte>("8BIM"u8.ToArray()) { (byte)(id >> 8), (byte)id, (byte)name.Length };
        list.AddRange(Encoding.ASCII.GetBytes(name));
        if ((name.Length + 1) % 2 != 0)
        {
            list.Add(0);
        }

        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)data.Length);
        list.AddRange(size);
        list.AddRange(data);
        if (data.Length % 2 != 0)
        {
            list.Add(0);
        }

        return [.. list];
    }

    private static byte[] Slice(byte[] haystack, byte[] needle)
    {
        int at = haystack.AsSpan().IndexOf(needle);
        Assert.True(at >= 0, "The resource is not in the block byte for byte.");
        return haystack.AsSpan(at, needle.Length).ToArray();
    }

    // Spec §2: a block that does not parse is carried as stored. An IRB whose 0x0404 resource is whole and whose later
    // resource is malformed still gives up that IIM, as the JPEG codec's own walk does, while the IPTC stays unparsed.
    [Fact]
    public void Irb_defect_after_iptc_keeps_the_iim()
    {
        byte[] iim = [0x1C, 2, 120, 0, 7, .. "Caption"u8];
        byte[] broken = [.. "XXXX"u8, 0x04, 0x0C, 0, 0, 0, 0, 0, 0];
        byte[] payload = [.. "Photoshop 3.0\0"u8, .. Resource(0x0404, "", iim), .. broken];
        byte[] app13 = [0xFF, 0xED, (byte)((payload.Length + 2) >> 8), (byte)(payload.Length + 2), .. payload];
        byte[] encoded = GreyJpeg();
        byte[] jpeg = [.. encoded.AsSpan(0, 2), .. app13, .. encoded.AsSpan(2)];
        using IByteSource source = ByteSource.FromMemory(jpeg);

        MetadataSet set = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
        ImageInfo codec = CodecRegistry
            .CreateDefault()
            .Identify(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(set.Iptc);
        Assert.Single(set.Warnings, w => w.Kind == MetadataWarningKind.Iptc);
        Assert.Equal(iim, set.ToBlocks().Iptc);
        Assert.Equal(codec.Iptc, set.ToBlocks().Iptc);
    }

    private static byte[] GreyJpeg()
    {
        using var buffer = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        for (int y = 0; y < 8; y++)
            buffer.GetRow(0, y).Fill(0x80);
        using var output = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode("jpeg", [new EncodeFrame(buffer)], output, new EncoderOptions(), TestContext.Current.CancellationToken);
        return output.ToArray();
    }
}
