using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;

public sealed class HeicEncodeFileTests
{
    // A folder for "heic_encode_generate.py --judge", which puts the files through libheif, HM and libde265.
    private const string JudgeVariable = "DARKRAISE_HEIC_ENCODE_OUT";

    // The least PSNR of colour and of alpha at quality 50. Kvazaar's streams of the same planes give 38.2 to 38.7 dB for
    // photo, 36.7 and 36.8 for the grays and 36.3 for alpha's colour; red and blue exchanged give at most 21 anywhere, and
    // alpha read in limited range 29.
    [Theory]
    [InlineData("photo", 8, false, 37, null)]
    [InlineData("photo", 8, true, 37, null)]
    [InlineData("photo", 10, false, 37, null)]
    [InlineData("photo", 10, true, 37, null)]
    [InlineData("gray8", 8, false, 35, null)]
    [InlineData("gray16", 10, false, 35, null)]
    [InlineData("alpha", 8, false, 35, 45.0)]
    [InlineData("alpha", 10, true, 35, 45.0)]
    [InlineData("odd", 8, false, 35, null)]
    [InlineData("rgb16", 10, false, 35, null)]
    [InlineData("tiny", 8, false, 45, null)]
    [InlineData("row", 10, false, 35, null)]
    [InlineData("smooth", 8, false, 45, null)]
    [InlineData("wide-grid", 8, true, 45, 45.0)]
    [InlineData("tall-grid", 10, true, 45, null)]
    public void A_file_holds_the_encoders_reconstruction_of_its_source(
        string name,
        int depth,
        bool fast,
        double colour,
        double? alpha
    )
    {
        using PixelBuffer source = Frame(name);
        var options = new HeicEncoderOptions { BitDepth = depth, Fast = fast };
        var pictures = new List<(ushort[] Samples, int Stride)[]>();
        bool hasWholeCtu = false;

        byte[] file = HeicStills.Encode(
            source,
            options,
            picture =>
            {
                pictures.Add(HevcSaoReplay.Reconstruct(picture));
                hasWholeCtu |= picture.Cells.Any(cell => cell.Depth == 0);
            }
        );

        HeicCorpus.Opened opened = HeicCorpus.Open(file);
        HeifImageNode primary = opened.Description.Primary;
        int tiles = primary is HeifGridNode grid ? grid.Tiles.Count : 1;
        var planes = new Dictionary<char, ushort[]>();
        Check(opened, primary, source, pictures[..tiles], "yuv", planes);
        if (opened.Description.Alpha is { } auxiliary)
            Check(opened, auxiliary.Image, source, pictures[tiles..], "a", planes);
        Assert.Equal(alpha is null ? tiles : 2 * tiles, pictures.Count);
        Assert.Equal(name.EndsWith("-grid", StringComparison.Ordinal) ? 5 : 1, tiles);
        if (name == "smooth")
            Assert.True(hasWholeCtu);

        (ImageInfo info, PixelBuffer pixels) = HeicStills.Decode(file);
        using (pixels)
        {
            Assert.Equal((source.Width, source.Height, depth), (info.Width, info.Height, info.BitsPerSample));
            Assert.Equal((source.Width, source.Height), (pixels.Width, pixels.Height));
            Assert.Equal(Delivered(source.Format, depth), pixels.Format);
            double found = HeicStills.Psnr(source, pixels);
            Assert.True(found >= colour, $"The colour has {found:F1} dB.");
            if (alpha is { } least)
            {
                double foundAlpha = HeicStills.Psnr(source, pixels, alpha: true);
                Assert.True(foundAlpha >= least, $"The alpha has {foundAlpha:F1} dB.");
            }
        }

        if (Environment.GetEnvironmentVariable(JudgeVariable) is { Length: > 0 } folder)
            WriteForJudge(folder, $"{name}-{depth}-{(fast ? "fast" : "slow")}", file, opened, source, depth, planes);
    }

    // 16,896 is one step of eight above the largest side, and five tiles.
    [Fact]
    public void A_row_wider_than_any_level_is_read_back()
    {
        using PixelBuffer source = HeicStills.Paint(new SizeI(16896, 2), PixelFormat.Rgb8, HeicStills.Smooth);

        byte[] file = HeicStills.Encode(source, new HeicEncoderOptions { Fast = true });

        (_, PixelBuffer pixels) = HeicStills.Decode(file);
        using (pixels)
        {
            Assert.Equal((16896, 2), (pixels.Width, pixels.Height));
            Assert.InRange(HeicStills.Psnr(source, pixels), 45, double.PositiveInfinity);
        }
    }

    // photo is 227x149, so the last of the four columns and of the three rows hang over it.
    [Fact]
    public void A_grid_of_columns_and_rows_is_read_back()
    {
        using PixelBuffer source = HeicStills.Source("photo");
        HeicPlanes planes = HeicStillEncoder.ToPlanes(source, 8, CancellationToken.None);
        HeifCodedImage colour = HeicStillEncoder.EncodeImage(
            planes,
            new SizeI(source.Width, source.Height),
            new SizeI(64, 64),
            new HevcEncoderSettings(8, 25, HevcSearchEffort.Fast),
            null,
            CancellationToken.None
        );
        using var output = new MemoryStream();

        HeifStillWriter.Write(
            output,
            new HeifStill
            {
                Brands = ["heic", "heic", "mif1"],
                Colour = colour,
                AlphaUrn = HeifAuxiliaryItem.HevcAlphaUrn,
                Nclx = new HeifColourBox(1, 13, 6, FullRange: true),
            }
        );

        Assert.Equal((4, 12), (colour.Columns, colour.Tiles.Count));
        (_, PixelBuffer pixels) = HeicStills.Decode(output.ToArray());
        using (pixels)
        {
            Assert.Equal((227, 149), (pixels.Width, pixels.Height));
            Assert.InRange(HeicStills.Psnr(source, pixels), 37, double.PositiveInfinity);
        }
    }

    // The profile says what the colours are, so the code points beside the matrix say nothing.
    [Fact]
    public void Metadata_is_read_back()
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        byte[] exif = PngQa.ExifWithOrientation(1);
        byte[] xmp = System.Text.Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>"
        );
        byte[] icc = [.. Enumerable.Range(0, 300).Select(i => (byte)((i * 37) + 11))];
        var options = new HeicEncoderOptions { Metadata = new ImageMetadata(IccProfile: icc, Exif: exif, Xmp: xmp) };

        byte[] file = HeicStills.Encode(source, options);

        (ImageInfo info, PixelBuffer pixels) = HeicStills.Decode(file);
        pixels.Dispose();
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(new CicpColour(2, 2, 6, true), info.Cicp);
        using IByteSource read = ByteSource.FromMemory(file);
        ImageMetadata blocks = MetadataReader.Read(read).ToBlocks();
        Assert.Equal(exif, blocks.Exif);
        Assert.Equal(xmp, blocks.Xmp);
        Assert.Equal(icc, blocks.IccProfile);
    }

    // Empty blocks are no blocks.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_a_profile_the_colours_are_sRGB(bool hasEmptyBlocks)
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        ImageMetadata? metadata = hasEmptyBlocks ? new ImageMetadata(IccProfile: [], Exif: [], Xmp: []) : null;

        byte[] file = HeicStills.Encode(source, new HeicEncoderOptions { Metadata = metadata });

        (ImageInfo info, PixelBuffer pixels) = HeicStills.Decode(file);
        pixels.Dispose();
        Assert.Equal(new CicpColour(1, 13, 6, true), info.Cicp);
        Assert.Null(info.IccProfile);
    }

    // A JPEG file's EXIF block starts with an identifier.
    [Theory]
    [InlineData("Exif\0\0II*\0\b\0\0\0\0\0\0\0\0\0", 6)]
    [InlineData("MM\0*\0\0\0\b\0\0\0\0\0\0", 0)]
    public void The_TIFF_header_may_stand_anywhere_in_the_EXIF_block(string block, int header)
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        byte[] exif = System.Text.Encoding.ASCII.GetBytes(block);

        byte[] file = HeicStills.Encode(source, new HeicEncoderOptions { Metadata = new ImageMetadata(Exif: exif) });

        using IByteSource read = ByteSource.FromMemory(file);
        Assert.Equal(exif[header..], MetadataReader.Read(read).ToBlocks().Exif);
    }

    // The EXIF block says 1, and gets the frame's.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void An_orientation_is_read_back(int orientation)
    {
        using PixelBuffer source = HeicStills.Source("alpha");
        source.Orientation = orientation;
        var options = new HeicEncoderOptions { Fast = true, Metadata = new ImageMetadata(Exif: PngQa.ExifWithOrientation(1)) };

        byte[] file = HeicStills.Encode(source, options);

        (ImageInfo info, PixelBuffer pixels) = HeicStills.Decode(file);
        using (pixels)
        {
            Assert.Equal((80, 56, orientation), (info.Width, info.Height, info.Orientation));
            Assert.InRange(HeicStills.Psnr(source, pixels), 34, double.PositiveInfinity);
        }

        using IByteSource read = ByteSource.FromMemory(file);
        Assert.Equal(PngQa.ExifWithOrientation(orientation), MetadataReader.Read(read).ToBlocks().Exif);
    }

    // heic is Main and Main Still Picture's brand, and MIAF's files have no clean aperture.
    [Theory]
    [InlineData("rgb16", 8, "heic heic mif1 miaf")]
    [InlineData("rgb16", 10, "heix heix mif1 miaf")]
    [InlineData("gray8", 8, "heix heix mif1 miaf")]
    [InlineData("tiny", 8, "heic heic mif1")]
    public void The_brands_follow_the_pictures_format(string name, int depth, string brands)
    {
        using PixelBuffer source = HeicStills.Source(name);

        byte[] file = HeicStills.Encode(source, new HeicEncoderOptions { BitDepth = depth });

        string[] names = brands.Split(' ');
        Assert.Equal((byte)(16 + (4 * (names.Length - 1))), file[3]);
        Assert.Equal("ftyp" + names[0], System.Text.Encoding.ASCII.GetString(file, 4, 8));
        Assert.Equal(string.Concat(names[1..]), System.Text.Encoding.ASCII.GetString(file, 16, 4 * (names.Length - 1)));
    }

    [Fact]
    public void Alpha_is_an_auxiliary_image_and_is_left_out_when_opaque()
    {
        using PixelBuffer source = HeicStills.Paint(new SizeI(5, 3), PixelFormat.Rgba8, HeicStills.Smooth);
        HeicAuxiliaryImage alpha = Assert.Single(Auxiliaries(source));
        Assert.Equal((HeicAuxiliaryKind.Alpha, "urn:mpeg:hevc:2015:auxid:1"), (alpha.Kind, alpha.Urn));
        Assert.Equal((6, 4, new RectI(0, 0, 5, 3)), (alpha.Width, alpha.Height, alpha.CleanAperture));

        using PixelBuffer opaque = HeicStills.Paint(
            new SizeI(5, 3),
            PixelFormat.Rgba8,
            (channel, _, _) => 255 - (60 * (3 - channel))
        );
        Assert.Empty(Auxiliaries(opaque));

        static IReadOnlyList<HeicAuxiliaryImage> Auxiliaries(PixelBuffer source)
        {
            using IByteSource file = ByteSource.FromMemory(HeicStills.Encode(source, new HeicEncoderOptions()));
            return new HeicCodec().GetAuxiliaryImages(file, DecodeLimits.Default, CancellationToken.None);
        }
    }

    private static PixelBuffer Frame(string name) =>
        name switch
        {
            "smooth" => HeicStills.Paint(new SizeI(192, 128), PixelFormat.Rgb8, HeicStills.Smooth),
            "wide-grid" => HeicStills.Paint(new SizeI(16897, 65), PixelFormat.Rgba8, HeicStills.Smooth),
            "tall-grid" => HeicStills.Paint(new SizeI(65, 16897), PixelFormat.Rgb8, (c, x, y) => HeicStills.Smooth(c, y, x)),
            _ => HeicStills.Source(name),
        };

    private static PixelFormat Delivered(PixelFormat source, int depth) =>
        (source.ColorModel, source.AlphaMode, depth) switch
        {
            (ColorModel.Gray, _, 8) => PixelFormat.Gray8,
            (ColorModel.Gray, _, _) => PixelFormat.Gray16,
            (_, AlphaMode.None, 8) => PixelFormat.Rgb8,
            (_, AlphaMode.None, _) => PixelFormat.Rgb16,
            (_, _, 8) => PixelFormat.Rgba8,
            _ => PixelFormat.Rgba16,
        };

    // Compares an image of the file, before its clean aperture, with the pictures' reconstructions put together.
    private static void Check(
        HeicCorpus.Opened opened,
        HeifImageNode node,
        PixelBuffer source,
        IReadOnlyList<(ushort[] Samples, int Stride)[]> pictures,
        string names,
        Dictionary<char, ushort[]> planes
    )
    {
        YuvPlanes decoded = opened.Composer.ComposePlanes(node, null, CancellationToken.None).Planes;
        int width = (source.Width + 1) / 2 * 2;
        int height = (source.Height + 1) / 2 * 2;
        Assert.Equal((width, height), (decoded.Width, decoded.Height));
        ushort[]?[] found = [decoded.Y, decoded.U, decoded.V];
        ushort[][] expected = Assemble(pictures, width, height);
        Assert.Equal(expected.Length, found.Count(plane => plane is not null));
        for (int c = 0; c < expected.Length; c++)
        {
            Assert.True(expected[c].AsSpan().SequenceEqual(found[c]), $"Plane {names[c]} is not the encoder's.");
            planes.Add(names[c], expected[c]);
        }
    }

    // Every decoder's planes: the pictures' reconstructions in raster order, cut to the size.
    private static ushort[][] Assemble(IReadOnlyList<(ushort[] Samples, int Stride)[]> pictures, int width, int height)
    {
        SizeI tile = HeicStillEncoder.TileSize(width, height, "frames");
        int columns = (width + tile.Width - 1) / tile.Width;
        ushort[][] planes = [.. pictures[0].Select((_, c) => new ushort[c == 0 ? width * height : width * height / 4])];
        for (int i = 0; i < pictures.Count; i++)
        {
            (ushort[] Samples, int Stride)[] picture = pictures[i];
            for (int c = 0; c < planes.Length; c++)
            {
                int shift = c == 0 ? 0 : 1;
                int stride = width >> shift;
                int left = i % columns * tile.Width >> shift;
                int top = i / columns * tile.Height >> shift;
                int length = Math.Min(tile.Width >> shift, stride - left);
                for (int y = 0; y < Math.Min(tile.Height >> shift, (height >> shift) - top); y++)
                {
                    picture[c]
                        .Samples.AsSpan(y * picture[c].Stride, length)
                        .CopyTo(planes[c].AsSpan(((top + y) * stride) + left));
                }
            }
        }

        return planes;
    }

    // NAME.heic with its planes' hashes, and each coded picture as the Annex B stream NAME-item.hevc with its own.
    private static void WriteForJudge(
        string folder,
        string name,
        byte[] file,
        HeicCorpus.Opened opened,
        PixelBuffer source,
        int depth,
        Dictionary<char, ushort[]> planes
    )
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name);
        File.WriteAllBytes($"{path}.heic", file);
        WriteJson(
            path,
            new JsonObject
            {
                ["width"] = source.Width,
                ["height"] = source.Height,
                ["depth"] = depth,
                ["planes"] = new JsonObject(
                    planes.Select(p => KeyValuePair.Create<string, JsonNode?>(p.Key.ToString(), Hash(16, p.Value)))
                ),
            }
        );
        foreach (HeifCodedNode node in HeicCorpus.Nodes(opened.Description).Values.OfType<HeifCodedNode>())
        {
            using var stream = new MemoryStream();
            foreach (ReadOnlyMemory<byte> unit in HevcConfiguration.Parse(node.Configuration).Units)
                stream.Write([0, 0, 0, 1, .. unit.Span]);
            stream.Write([0, 0, 0, 1, .. opened.Description.Meta.ReadItemData(node.Item)[4..]]);
            File.WriteAllBytes($"{path}-{node.ItemId}.hevc", stream.ToArray());
            YuvPlanes picture = opened.Composer.ComposePlanes(node, null, CancellationToken.None).Planes;
            bool hasChroma = picture.U is not null;
            WriteJson(
                $"{path}-{node.ItemId}",
                new JsonObject
                {
                    ["depth"] = depth,
                    ["chroma"] = hasChroma ? 420 : 400,
                    ["sha256"] = hasChroma ? Hash(depth, picture.Y, picture.U!, picture.V!) : Hash(depth, picture.Y),
                }
            );
        }
    }

    private static void WriteJson(string path, JsonObject value) => File.WriteAllText($"{path}.json", value.ToJsonString());

    // The SHA-256 of the samples, a byte each at 8 bits and two little-endian ones above.
    private static string Hash(int bits, params ReadOnlySpan<ushort[]> planes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (ushort[] plane in planes)
            hash.AppendData(bits == 8 ? [.. plane.Select(s => (byte)s)] : MemoryMarshal.AsBytes(plane.AsSpan()));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
