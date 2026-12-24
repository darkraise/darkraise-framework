using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The items beside the colour item (spec section 6.1): alpha as an auxl 4:0:0 AV1 item, EXIF and XMP as cdsc items,
// and the colr properties for an ICC profile or none.
public sealed class AvifItemsTests
{
    private const int Width = 64;
    private const int Height = 48;
    private const string AlphaUrn = "urn:mpeg:mpegB:cicp:systems:auxiliary:alpha";

    private static readonly ContainerLimits Limits = new(8, 8, 1 << 24, 1 << 26);

    [Fact]
    public void A_block_that_is_no_EXIF_is_refused_with_the_first_frame()
    {
        using PixelBuffer source = Rgba();
        using var output = new MemoryStream();
        var options = new AvifEncoderOptions { Metadata = new ImageMetadata(Exif: [1, 2, 3, 4, 5, 6, 7, 8]) };
        using IPushEncodeSession session = ((IPushEncodingCodec)new AvifCodec()).BeginPush(output, options, default);

        Assert.Throws<ArgumentException>("exif", () => session.Add(new EncodeFrame(source)));
        Assert.Equal(0, output.Length);
    }

    // A21: AlphaQuality 100 codes alpha at qindex 0, so its reconstruction, and dav1d's decode, equal the source alpha.
    [Fact]
    public void Alpha_item_is_exact_at_100()
    {
        using PixelBuffer source = Rgba();
        var options = new AvifEncoderOptions { AlphaQuality = 100 };

        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        HeifMeta heif = Read(result.File, out _);
        HeifItem alpha = Assert.Single(heif.Items, i => i.References.Any(r => r.Type == "auxl"));
        Assert.Equal("av01", alpha.Type);
        Assert.Equal(heif.PrimaryItemId, Assert.Single(Assert.Single(alpha.References).To));
        HeifProperty[] properties = [.. alpha.Properties.Select(p => p.Property)];
        Assert.Equal(AlphaUrn, properties.OfType<HeifAuxC>().Single().AuxType);
        Assert.Equal([(byte)8], properties.OfType<HeifPixi>().Single().BitsPerChannel);
        Assert.Empty(properties.OfType<HeifColrNclx>());

        Av1Picture plane = Assert.Single(result.Alpha!);
        Assert.Equal(Av1ChromaLayout.Mono, plane.Layout);
        Assert.Equal(SourceAlpha(source), plane.Y.Samples);

        string? tool = AvifContainerTests.ReferenceTool();
        if (tool is null)
            Assert.Skip("the AVIF references are not built (python3 tools/conformance/avif_build.py)");
        (_, ushort[] decodedAlpha) = Decode(tool, result.File, colour444: false);
        Assert.Equal(SourceAlpha(source), decodedAlpha);
    }

    // A20: lossless RGBA codes G, B and R as Y, Cb and Cr and alpha at qindex 0; every reconstruction, and dav1d's
    // decode converted back with the identity matrix, equals the source.
    [Theory]
    [InlineData(6)]
    [InlineData(9)]
    public void Lossless_rgba_exact(int speed)
    {
        using PixelBuffer source = Rgba();
        var options = new AvifEncoderOptions { Lossless = true, Speed = speed };

        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        Av1Picture colour = result.Colour[0];
        Assert.Equal(Av1ChromaLayout.Y444, colour.Layout);
        AssertIdentity(source, colour.Y.Samples, colour.U!.Samples, colour.V!.Samples);
        Assert.Equal(SourceAlpha(source), Assert.Single(result.Alpha!).Y.Samples);

        string? tool = AvifContainerTests.ReferenceTool();
        if (tool is null)
            Assert.Skip("the AVIF references are not built (python3 tools/conformance/avif_build.py)");
        (ushort[][] planes, ushort[] decodedAlpha) = Decode(tool, result.File, colour444: true);
        AssertIdentity(source, planes[0], planes[1], planes[2]);
        Assert.Equal(SourceAlpha(source), decodedAlpha);
    }

    // libavif writes no alpha item for a still whose alpha is entirely opaque.
    [Fact]
    public void Opaque_still_has_no_alpha_item()
    {
        using PixelBuffer source = Rgba(opaque: true);

        AvifEncodeResult result = AvifCodec.EncodeForTest(
            [new EncodeFrame(source)],
            new AvifEncoderOptions(),
            CancellationToken.None
        );

        Assert.Null(result.Alpha);
        Assert.DoesNotContain(Read(result.File, out _).Items, i => i.References.Any(r => r.Type == "auxl"));
    }

    // A25: EXIF and XMP are cdsc items (EXIF behind its 4-byte offset prefix) that MetadataReader reads back unchanged;
    // an ICC profile is a colr prof property beside an nclx naming unspecified primaries and transfer.
    [Fact]
    public void Metadata_items_read_back()
    {
        using PixelBuffer source = Rgba();
        byte[] exif = [.. "Exif\0\0"u8, .. PngQa.ExifWithOrientation(1)];
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>"
        );
        byte[] icc = [.. Enumerable.Range(0, 300).Select(i => (byte)((i * 37) + 11))];
        var options = new AvifEncoderOptions
        {
            Matrix = AvifMatrix.Bt709,
            Metadata = new ImageMetadata(IccProfile: icc, Exif: exif, Xmp: xmp),
        };

        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        HeifMeta heif = Read(result.File, out _);
        HeifItem exifItem = Assert.Single(heif.Items, i => i.Type == "Exif");
        HeifItem xmpItem = Assert.Single(heif.Items, i => i.Type == "mime");
        foreach (HeifItem item in new[] { exifItem, xmpItem })
        {
            HeifReference reference = Assert.Single(item.References);
            Assert.Equal("cdsc", reference.Type);
            Assert.Equal(heif.PrimaryItemId, Assert.Single(reference.To));
        }

        byte[] exifPayload = heif.ReadItemData(exifItem);
        Assert.Equal([0, 0, 0, 6], exifPayload[..4]);
        Assert.Equal(exif, exifPayload[4..]);
        Assert.Equal(xmp, heif.ReadItemData(xmpItem));

        HeifProperty[] colour = [.. heif.Find(heif.PrimaryItemId)!.Properties.Select(p => p.Property)];
        Assert.Equal(icc, colour.OfType<HeifColrIcc>().Single(p => p.Type == "prof").Profile);
        HeifColrNclx nclx = colour.OfType<HeifColrNclx>().Single();
        Assert.Equal((2, 2, 1, true), (nclx.Primaries, nclx.Transfer, nclx.Matrix, nclx.FullRange));

        using IByteSource file = ByteSource.FromMemory(result.File);
        ImageMetadata blocks = MetadataReader.Read(file).ToBlocks();
        Assert.Equal(exif[6..], blocks.Exif);
        Assert.Equal(xmp, blocks.Xmp);
        Assert.Equal(icc, blocks.IccProfile);
    }

    // With no ICC profile the colour item has one nclx: BT.709 primaries, the sRGB transfer and the chosen matrix.
    [Theory]
    [InlineData(AvifMatrix.Bt601, 6)]
    [InlineData(AvifMatrix.Bt2020Ncl, 9)]
    public void Untagged_srgb_by_default(AvifMatrix matrix, int code)
    {
        using PixelBuffer source = Rgba();

        AvifEncodeResult result = AvifCodec.EncodeForTest(
            [new EncodeFrame(source)],
            new AvifEncoderOptions { Matrix = matrix, FullRange = false },
            CancellationToken.None
        );

        HeifProperty[] colour = [.. Read(result.File, out _).Find(1)!.Properties.Select(p => p.Property)];
        Assert.Empty(colour.OfType<HeifColrIcc>());
        HeifColrNclx nclx = colour.OfType<HeifColrNclx>().Single();
        Assert.Equal((1, 13, code, false), (nclx.Primaries, nclx.Transfer, nclx.Matrix, nclx.FullRange));
    }

    [Theory]
    [InlineData(true, AvifMatrix.Bt601)]
    [InlineData(false, AvifMatrix.Identity)]
    public void Lossless_and_identity_stay_full_range(bool lossless, AvifMatrix matrix)
    {
        using PixelBuffer source = Rgba();
        var options = new AvifEncoderOptions
        {
            Lossless = lossless,
            Matrix = matrix,
            FullRange = false,
            Speed = 9,
        };

        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(source)], options, CancellationToken.None);

        Assert.True(AvifCodec.Settings(source.Format, options).FullRange);
        HeifProperty[] colour = [.. Read(result.File, out _).Find(1)!.Properties.Select(p => p.Property)];
        HeifColrNclx nclx = colour.OfType<HeifColrNclx>().Single();
        Assert.Equal((0, true), (nclx.Matrix, nclx.FullRange));
    }

    private static HeifMeta Read(byte[] file, out IsoBmffReader reader)
    {
        reader = IsoBmffReader.Open(ByteSource.FromMemory(file), Limits);
        return HeifMeta.Read(reader, reader.TopLevel().Single(b => b.TypeName == "meta"));
    }

    // dav1d's decode of the file through avif_reference: its alpha and, for a 4:4:4 file, its three colour planes.
    private static (ushort[][] Planes, ushort[] Alpha) Decode(string tool, byte[] file, bool colour444)
    {
        string directory = Directory.CreateTempSubdirectory("darkraise-avif-items-").FullName;
        try
        {
            string avif = Path.Combine(directory, "items.avif");
            string y4m = Path.Combine(directory, "items.y4m");
            string alphaY4m = Path.Combine(directory, "items.alpha.y4m");
            File.WriteAllBytes(avif, file);
            AvifContainerTests.Run(tool, ["decode", avif, "--decoder", "dav1d", "--out", y4m, "--alpha", alphaY4m]);
            ushort[] alpha = Frame(File.ReadAllBytes(alphaY4m), 1);
            if (!colour444)
                return ([], alpha);
            ushort[] colour = Frame(File.ReadAllBytes(y4m), 3);
            int plane = Width * Height;
            return ([colour[..plane], colour[plane..(2 * plane)], colour[(2 * plane)..]], alpha);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // The first frame of an 8-bit 4:4:4 or 4:0:0 y4m file.
    private static ushort[] Frame(byte[] y4m, int planes)
    {
        int header = Array.IndexOf(y4m, (byte)'\n') + 1;
        Assert.StartsWith($"YUV4MPEG2 W{Width} H{Height} ", Encoding.ASCII.GetString(y4m, 0, header), StringComparison.Ordinal);
        Assert.Equal("FRAME\n", Encoding.ASCII.GetString(y4m, header, 6));
        return [.. y4m.AsSpan(header + 6, planes * Width * Height).ToArray().Select(b => (ushort)b)];
    }

    private static void AssertIdentity(PixelBuffer source, ushort[] y, ushort[] u, ushort[] v)
    {
        for (int j = 0; j < Height; j++)
        {
            ReadOnlySpan<byte> row = source.GetRow(0, j);
            for (int i = 0; i < Width; i++)
            {
                int at = j * Width + i;
                Assert.Equal((row[i * 4], row[(i * 4) + 1], row[(i * 4) + 2]), (v[at], y[at], u[at]));
            }
        }
    }

    private static ushort[] SourceAlpha(PixelBuffer source)
    {
        var alpha = new ushort[Width * Height];
        for (int j = 0; j < Height; j++)
        {
            ReadOnlySpan<byte> row = source.GetRow(0, j);
            for (int i = 0; i < Width; i++)
                alpha[j * Width + i] = row[(i * 4) + 3];
        }

        return alpha;
    }

    // A photograph-like RGBA frame whose alpha varies over the whole range, or is opaque.
    private static PixelBuffer Rgba(bool opaque = false)
    {
        PixelBuffer buffer = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        for (int y = 0; y < Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < Width; x++)
            {
                row[(x * 4) + 0] = (byte)((x * 4) + ((x * y) % 7));
                row[(x * 4) + 1] = (byte)((y * 5) + ((x ^ y) & 15));
                row[(x * 4) + 2] = (byte)(((x + y) * 2) + ((x * 13) % 5));
                row[(x * 4) + 3] = opaque ? (byte)255 : (byte)((x * 4) ^ (y * 3));
            }
        }

        return buffer;
    }
}
