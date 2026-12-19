using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Jxl;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The header reader against the metadata corpus, whose jxl facts came from djxl (the ICC profile), jxlinfo (the
// orientation) and the splice rule of metadata_spike.py (the first-frame offset).
public sealed class JxlHeaderTests
{
    private static readonly Lazy<Dictionary<string, JsonElement>> Cases = new(LoadCases);

    public static IEnumerable<TheoryDataRow<string>> JxlCases() =>
        Cases.Value.Keys.Order(StringComparer.Ordinal).Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(JxlCases))]
    public void Icc_equals_djxl(string id)
    {
        JsonElement row = Cases.Value[id];
        JsonElement expected = row.GetProperty("jxl");
        MetadataWriterTests.RequireCorpus(row.GetProperty("file").GetString()!);
        byte[] file = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "metadata", row.GetProperty("file").GetString()!))
        );

        JxlHeaderInfo info = JxlHeader.Read(Codestream(file).AsSpan(), MetadataLimits.Default.ToJxl());

        string? iccSha256 = expected.GetProperty("iccSha256").GetString();
        Assert.Equal(iccSha256, info.Icc is null ? null : Convert.ToHexStringLower(SHA256.HashData(info.Icc)));
        Assert.Equal(expected.GetProperty("orientation").GetInt32(), info.Orientation);
        Assert.Equal(iccSha256 is not null, info.WantIcc);
        JsonElement firstFrame = expected.GetProperty("firstFrameOffset");
        if (firstFrame.ValueKind != JsonValueKind.Null)
        {
            Assert.Equal(firstFrame.GetInt64(), info.FirstFrameOffset);
        }
    }

    [Fact]
    public void Enum_colour_has_no_icc()
    {
        // Signature; SizeHeader small 8x8 at ratio 1:1; ImageMetadata all_default (sRGB, no ICC);
        // CustomTransformData all_default; zero padding; then frame bytes the reader must not touch.
        var bits = new BitWriter();
        bits.Write(1, 1);
        bits.Write(5, 0);
        bits.Write(3, 1);
        bits.Write(1, 1);
        bits.Write(1, 1);
        byte[] codestream = [0xFF, 0x0A, .. bits.ToBytes(), 0xEE, 0xEE];

        JxlHeaderInfo info = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());

        Assert.False(info.WantIcc);
        Assert.Null(info.Icc);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(4, info.FirstFrameOffset);
        Assert.Equal(new JxlBitRange(25, 26), info.ImageMetadataBitRange);
    }

    [Fact]
    public void Header_fields_before_the_colour_encoding_are_read()
    {
        // ImageMetadata with orientation 6 and a preview, then an enum colour encoding (Display P3, sRGB transfer).
        var bits = new BitWriter();
        bits.Write(1, 1);
        bits.Write(5, 0);
        bits.Write(3, 1);
        long metadataStart = bits.Length + 16;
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
        bits.Write(2, 0); // colour space RGB
        bits.Write(2, 1); // white point D65
        bits.Write(2, 2); // primaries: 4-bit enum + 2
        bits.Write(4, 11 - 2); // P3
        bits.Write(1, 0); // have_gamma
        bits.Write(2, 2); // transfer: 4-bit enum + 2
        bits.Write(4, 13 - 2); // sRGB
        bits.Write(2, 1); // intent relative
        bits.Write(1, 1); // tone mapping all_default
        bits.Write(2, 0); // no extensions
        long metadataEnd = bits.Length + 16;
        bits.Write(1, 1); // CustomTransformData all_default
        byte[] codestream = [0xFF, 0x0A, .. bits.ToBytes()];

        JxlHeaderInfo info = JxlHeader.Read(codestream.AsSpan(), MetadataLimits.Default.ToJxl());

        Assert.Equal(6, info.Orientation);
        Assert.False(info.WantIcc);
        Assert.Equal(new JxlBitRange(metadataStart, metadataEnd), info.ImageMetadataBitRange);
        Assert.Equal(codestream.Length, info.FirstFrameOffset);
    }

    public static IEnumerable<TheoryDataRow<string>> FramedCases() =>
        Cases
            .Value.Where(c => c.Value.GetProperty("jxl").GetProperty("firstFrameOffset").ValueKind != JsonValueKind.Null)
            .Select(c => c.Key)
            .Order(StringComparer.Ordinal)
            .Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(FramedCases))]
    public void Read_stops_before_the_first_frame(string id)
    {
        JsonElement row = Cases.Value[id];
        MetadataWriterTests.RequireCorpus(row.GetProperty("file").GetString()!);
        byte[] file = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "metadata", row.GetProperty("file").GetString()!))
        );
        var (frameStart, frameEnd) = FrameBytes(file, row.GetProperty("jxl").GetProperty("firstFrameOffset").GetInt64());
        using var source = new RecordingByteSource(ByteSource.FromMemory(file));

        MetadataReader.Read(source, new MetadataReadOptions(), TestContext.Current.CancellationToken);

        var late = source.Reads.Where(r => r.Offset < frameEnd && r.Offset + r.Count > frameStart).ToList();
        Assert.True(
            late.Count == 0,
            $"{id}: reads over the frame bytes {frameStart}..{frameEnd}: {string.Join(", ", late.Select(r => $"{r.Offset}+{r.Count}"))}"
        );
    }

    [Fact]
    public void Missing_signature_is_malformed() =>
        Assert.Throws<MalformedFileException>(() =>
            JxlHeader.Read(new byte[] { 0xFF, 0x0B, 0, 0 }.AsSpan(), MetadataLimits.Default.ToJxl())
        );

    [Fact]
    public void Truncated_icc_stream_is_malformed()
    {
        MetadataWriterTests.RequireCorpus("cases/jxl-bare-lossless.jxl");
        byte[] file = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "metadata", "cases", "jxl-bare-lossless.jxl"))
        );
        byte[] codestream = Codestream(file);

        Assert.Throws<MalformedFileException>(() => JxlHeader.Read(codestream.AsSpan(0, 200), MetadataLimits.Default.ToJxl()));
    }

    [Fact]
    public void Icc_over_the_block_limit_is_refused()
    {
        MetadataWriterTests.RequireCorpus("cases/jxl-lz77-icc.jxl");
        byte[] file = File.ReadAllBytes(
            VerificationAssets.Path(Path.Combine("conformance", "metadata", "cases", "jxl-lz77-icc.jxl"))
        );

        Assert.Throws<ImageLimitExceededException>(() =>
            JxlHeader.Read(Codestream(file).AsSpan(), new MetadataLimits { MaxBlockBytes = 4096 }.ToJxl())
        );
    }

    [Fact]
    public void IccBlock_summary()
    {
        var srgb = new IccBlock(ColorProfile.SRgb.ToIcc());
        Assert.True(srgb.TryGetProfile(out ColorProfile? profile));
        Assert.NotNull(profile);

        byte[] noise = new byte[200];
        new Random(1234).NextBytes(noise);
        var random = new IccBlock(noise);
        Assert.False(random.TryGetProfile(out ColorProfile? none));
        Assert.Null(none);
        Assert.Equal(noise, random.Bytes.ToArray());
    }

    // A bare codestream as is; a container's jxlc payload, or its jxlp payloads (after each 4-byte index) joined.
    internal static byte[] Codestream(byte[] file) =>
        [.. Parts(file).SelectMany(part => file.AsSpan((int)part.Start, (int)part.Length).ToArray())];

    // Where the codestream's bytes are in the file: the whole of a bare codestream, else its jxlc or jxlp payloads.
    private static List<(long Start, long Length)> Parts(byte[] file)
    {
        if (file is [0xFF, 0x0A, ..])
        {
            return [(0, file.Length)];
        }

        var parts = new List<(long Start, long Length)>();
        long pos = 0;
        while (pos + 8 <= file.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)pos));
            string type = System.Text.Encoding.ASCII.GetString(file, (int)pos + 4, 4);
            int header = 8;
            if (size == 1)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan((int)pos + 8));
                header = 16;
            }
            else if (size == 0)
            {
                size = file.Length - pos;
            }

            if (type == "jxlc")
            {
                return [(pos + header, size - header)];
            }

            if (type == "jxlp")
            {
                parts.Add((pos + header + 4, size - header - 4));
            }

            pos += size;
        }

        return parts;
    }

    // The file bytes from the first frame to the end of the codestream part that holds it.
    private static (long Start, long End) FrameBytes(byte[] file, long firstFrameOffset)
    {
        long skipped = 0;
        foreach (var (start, length) in Parts(file))
        {
            if (firstFrameOffset < skipped + length)
            {
                return (start + firstFrameOffset - skipped, start + length);
            }

            skipped += length;
        }

        throw new InvalidOperationException($"The first frame at {firstFrameOffset} is past the codestream.");
    }

    private static Dictionary<string, JsonElement> LoadCases()
    {
        using var stream = File.OpenRead(VerificationAssets.Path(Path.Combine("conformance", "metadata", "cases.json")));
        using var document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        JsonElement cases = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("cases");
        return cases
            .EnumerateArray()
            .Where(c => c.TryGetProperty("jxl", out JsonElement jxl) && jxl.ValueKind == JsonValueKind.Object)
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.Clone(), StringComparer.Ordinal);
    }

    // Least significant bit first, as the codestream stores fields.
    internal sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];

        public long Length { get; private set; }

        public void Write(int count, uint value)
        {
            for (int i = 0; i < count; i++)
            {
                if ((Length & 7) == 0)
                {
                    _bytes.Add(0);
                }

                _bytes[^1] |= (byte)(((value >> i) & 1) << (int)(Length & 7));
                Length++;
            }
        }

        public byte[] ToBytes() => [.. _bytes];
    }
}
