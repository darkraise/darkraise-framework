using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class Jpeg2000CodecTests
{
    private static readonly Jpeg2000Codec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("rgb-8", 61, 47, "Rgb8", 8)]
    [InlineData("gray-3", 62, 47, "Gray8", 3)]
    [InlineData("gray-12", 62, 47, "Gray16", 12)]
    [InlineData("ht-rgb-8", 61, 47, "Rgb8", 8)]
    [InlineData("jp2-rgba-premultiplied", 61, 47, "Rgba8Premultiplied", 8)]
    [InlineData("jp2-palette-4", 61, 47, "Rgb8", 4)]
    [InlineData("jp2-lab", 61, 47, "Lab16", 8)]
    public void Identify_describes_what_a_decode_delivers(string id, int width, int height, string format, int bits)
    {
        byte[] file = CodestreamBytes.Case(id).File;

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        (ImageInfo decoded, Recorder sink) = Decode(file);

        Assert.Equal(("jpeg2000", width, height, bits), (info.FormatId, info.Width, info.Height, info.BitsPerSample));
        Assert.Equal((1, 1), (info.FrameCount, info.Orientation));
        Assert.Equal(format, ConformancePixelFormats.Name(info.PixelFormat));
        Assert.Empty(info.Warnings);
        Assert.Equal(info, decoded with { Warnings = info.Warnings });
        Assert.Equal(new SizeI(width, height), sink.Header!.Size);
        Assert.Equal(new RectI(0, 0, width, height), sink.Header.Extent);
        Assert.Equal(info.PixelFormat, sink.Header.Format);
    }

    [Theory]
    [InlineData("jp2-icc-gray", "GRAY")]
    [InlineData("jp2-icc-rgb", "RGB ")]
    [InlineData("jp2-icc-cmyk", "CMYK")]
    public void The_profile_reaches_the_description_and_the_header(string id, string space)
    {
        (ImageInfo info, Recorder sink) = Decode(CodestreamBytes.Case(id).File);

        Assert.Equal(space, System.Text.Encoding.ASCII.GetString(info.IccProfile!, 16, 4));
        Assert.Same(info.IccProfile, sink.Header!.IccProfile);
    }

    [Theory]
    [InlineData("truncated-60", "jpeg2000.truncated")]
    [InlineData("jp2-truncated-50", "jpeg2000.truncated")]
    public void A_cut_file_is_decoded_with_a_warning_that_only_the_decode_gives(string id, string warning)
    {
        byte[] file = CodestreamBytes.Case(id).File;

        Assert.Empty(Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct).Warnings);
        (ImageInfo info, Recorder sink) = Decode(file);

        Assert.Equal([warning], info.Warnings.Select(given => given.Code));
        Assert.Equal(info.Height, sink.Rows);
    }

    // Within 1 at 8 bits of what ColorConvertingSink makes of the Lab samples.
    [Theory]
    [InlineData("jp2-lab")]
    [InlineData("jp2-lab-12-ranges")]
    public void A_Lab_picture_is_offered_as_sRGB(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        using var converted = new BufferSink();
        Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest(),
            new ColorConvertingSink(
                converted,
                ColorProfile.SRgb,
                new ColorConversionOptions { TargetFormat = PixelFormat.Rgb16 }
            ),
            Ct
        );
        using PixelBuffer expected = converted.TakeBuffer();
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(file);

        using PixelBuffer eight = registry.DecodeToBuffer(source, target: PixelFormat.Rgb8, cancellationToken: Ct);
        using PixelBuffer sixteen = registry.DecodeToBuffer(source, target: PixelFormat.Rgb16, cancellationToken: Ct);
        using PixelBuffer rgba = registry.DecodeToBuffer(source, target: PixelFormat.Rgba8, cancellationToken: Ct);
        using PixelBuffer lab = registry.DecodeToBuffer(source, cancellationToken: Ct);

        Assert.Equal("Lab16", ConformancePixelFormats.Name(lab.Format));
        Assert.Equal((61, 47), (rgba.Width, rgba.Height));
        for (int y = 0; y < expected.Height; y++)
        {
            ReadOnlySpan<ushort> wanted = MemoryMarshal.Cast<byte, ushort>(expected.GetRow(0, y));
            ReadOnlySpan<ushort> wide = MemoryMarshal.Cast<byte, ushort>(sixteen.GetRow(0, y));
            for (int i = 0; i < 3 * expected.Width; i++)
            {
                Assert.InRange(eight.GetRow(0, y)[i] - wanted[i] / 257.0, -1, 1);
                Assert.InRange((wide[i] - wanted[i]) / 257.0, -1, 1);
                Assert.InRange(rgba.GetRow(0, y)[i / 3 * 4 + i % 3] - eight.GetRow(0, y)[i], -1, 1);
            }
        }
    }

    // Each code comes once a file, whichever parts of it are damaged: here a uuid box and what stands for the end marker.
    [Fact]
    public void Damage_to_a_box_and_to_the_codestream_gives_one_warning()
    {
        byte[] file = CodestreamBytes.Case("jp2-gray").File;
        // Behind the signature and the file type box.
        byte[] damaged = [.. file[..32], 0, 0, 0, 9, .. "uuid"u8, 1, .. file[32..^2], 0x12, 0x34];

        (ImageInfo info, Recorder sink) = Decode(damaged);

        Assert.Equal(["jpeg2000.damaged"], info.Warnings.Select(warning => warning.Code));
        Assert.Equal(info.Height, sink.Rows);
    }

    public static TheoryData<string> Deliveries => [.. Jpeg2000Assets.Deliveries.Keys];

    // The reference tool's reduced decodes, by the hash of the samples their picture file would hold.
    [Theory]
    [MemberData(nameof(Deliveries))]
    public void A_target_size_gives_the_reduced_picture_of_the_reference(string id)
    {
        JsonElement expected = Jpeg2000Assets.Deliveries[id];
        var size = new SizeI(expected.GetProperty("width").GetInt32(), expected.GetProperty("height").GetInt32());
        byte[] file = CodestreamBytes.Case(expected.GetProperty("input").GetString()!).File;
        var sink = new BufferSink();

        ImageInfo info = Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest { TargetSize = size },
            new ConvertingSink(sink, PixelFormat.Rgba16),
            Ct
        );

        using PixelBuffer picture = sink.TakeBuffer();
        Assert.Equal(size, new SizeI(picture.Width, picture.Height));
        Assert.True(info.Width > size.Width && info.Height > size.Height);
        Assert.Equal(expected.GetProperty("pixelFormat").GetString(), ConformancePixelFormats.Name(info.PixelFormat));
        Assert.Equal(expected.GetProperty("sha256").GetString(), HashAsStored(picture));
    }

    // 61x47, halved to 31x24, 16x12, 8x6 and so on: 5 levels.
    [Theory]
    [InlineData(61, 47, 61, 47)]
    [InlineData(100, 100, 61, 47)]
    [InlineData(32, 1, 61, 47)]
    [InlineData(1, 25, 61, 47)]
    [InlineData(31, 24, 31, 24)]
    [InlineData(17, 12, 31, 24)]
    [InlineData(16, 12, 16, 12)]
    [InlineData(1, 1, 2, 2)]
    public void A_target_size_picks_the_smallest_stored_size_that_reaches_it(int width, int height, int gotWidth, int gotHeight)
    {
        (ImageInfo info, Recorder sink) = Decode(
            CodestreamBytes.Case("rgb-8").File,
            new DecodeRequest { TargetSize = new SizeI(width, height) }
        );

        Assert.Equal((61, 47), (info.Width, info.Height));
        Assert.Equal(new SizeI(gotWidth, gotHeight), sink.Header!.Size);
        Assert.Equal(new RectI(0, 0, gotWidth, gotHeight), sink.Header.Extent);
        Assert.Equal(gotHeight, sink.Rows);
    }

    // Columns and rows 1 to 299 for pixels that a coarse component gives its one sample at 255: halved, it has none.
    [Theory]
    [InlineData(1, 1, 300, 300, "255,255 1,255 255,1", 299, 299)]
    [InlineData(5, 5, 8, 8, "1,1 2,2 2,2", 3, 3)]
    // Halved, the coarse sample is still there.
    [InlineData(4, 4, 8, 8, "1,1 2,2 2,2", 2, 2)]
    public void A_target_size_leaves_every_component_a_sample(
        int left,
        int top,
        int right,
        int bottom,
        string steps,
        int width,
        int height
    )
    {
        byte[] file = Sampled(new RectI(left, top, right - left, bottom - top), bottom, 1, steps);

        (_, Recorder sink) = Decode(file, new DecodeRequest { TargetSize = new SizeI(1, 1) });

        Assert.Equal(new SizeI(width, height), sink.Header!.Size);
        Assert.Equal(height, sink.Rows);
    }

    // The component with a column for every pixel has no row, and the one with a row for every pixel no column.
    [Fact]
    public void A_picture_of_which_no_component_has_a_sample_is_malformed()
    {
        byte[] file = Sampled(new RectI(1, 1, 61, 47), 48, 0, "255,255 1,255 255,1");
        using IByteSource source = ByteSource.FromMemory(file);

        Assert.Throws<MalformedFileException>(() => Codec.Identify(source, DecodeLimits.Default, Ct));
        Assert.Throws<MalformedFileException>(() => Decode(file));
        Assert.Throws<MalformedFileException>(() => CodecRegistry.CreateDefault().DecodeToBuffer(source, cancellationToken: Ct));
    }

    // Three rows of tiles: the second component has its one row in the first of them, and the third, which counts the
    // picture's rows, has no column.
    [Fact]
    public void Tiles_without_a_sample_still_deliver_their_rows()
    {
        byte[] file = Sampled(new RectI(1, 0, 61, 48), 16, 0, "255,255 1,255 255,1");

        (ImageInfo info, Recorder whole) = Decode(file);

        Assert.Equal((61, 48, PixelFormat.Rgb8), (info.Width, info.Height, info.PixelFormat));
        Assert.Equal(48, whole.Rows);
        Assert.Equal(Enumerable.Repeat<byte[]>([0, 128, 0], 61 * 48).SelectMany(pixel => pixel), whole.Pixels);
        var region = new RectI(3, 20, 10, 20);
        (_, Recorder part) = Decode(file, new DecodeRequest { Region = region });
        Assert.Equal(20, part.Rows);
        Assert.Equal(whole.Cut(region), part.Pixels);
    }

    public static TheoryData<string> Cases => [.. CodestreamBytes.Ids("decode")];

    // Three regions of every file, one of them from an odd column and row on.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_region_is_the_same_cut_of_the_whole_picture(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        (ImageInfo info, Recorder whole) = Decode(file);
        int x = info.Width / 3 | 1,
            y = info.Height / 3 | 1;
        RectI[] regions =
        [
            new RectI(0, 0, info.Width / 2 + 1, info.Height / 2 + 1),
            new RectI(x, y, Math.Max(info.Width / 2, 1), Math.Max(info.Height / 2, 1)),
            new RectI(info.Width - 1, info.Height - 1, 1, 1),
        ];

        foreach (RectI region in regions)
        {
            RectI extent = RectI.Intersect(region, new RectI(0, 0, info.Width, info.Height));
            if (extent.IsEmpty)
                continue;
            (_, Recorder part) = Decode(file, new DecodeRequest { Region = region });

            Assert.Equal(whole.Header!.Size, part.Header!.Size);
            Assert.Equal(extent, part.Header.Extent);
            Assert.Equal(whole.Cut(extent), part.Pixels);
        }
    }

    [Fact]
    public void A_region_reads_only_the_blocks_it_needs()
    {
        byte[] file = Jpeg2000EncodeTests.Encode(Jpeg2000EncodeTests.Picture(512, 512, PixelFormat.Rgb8));

        // A component has 48, 12, 3, 3 and 3 blocks of detail and one of the smallest picture. The region needs four in
        // each of the finest three bands, whose block edges it straddles, and one in every other band.
        Assert.Equal(3 * 70, Blocks(new DecodeRequest()));
        Assert.Equal(3 * 25, Blocks(new DecodeRequest { Region = new RectI(100, 100, 32, 32) }));

        long Blocks(DecodeRequest request)
        {
            long blocks = 0;
            Jpeg2000Checkpoints.Hook = (checkpoint, _) => blocks += checkpoint == Jpeg2000Checkpoint.Block ? 1 : 0;
            try
            {
                Decode(file, request);
            }
            finally
            {
                Jpeg2000Checkpoints.Hook = null;
            }
            return blocks;
        }
    }

    [Fact]
    public void A_region_with_a_target_size_is_refused()
    {
        var request = new DecodeRequest { Region = new RectI(0, 0, 8, 8), TargetSize = new SizeI(8, 8) };

        Assert.Equal(
            "request",
            Assert.Throws<ArgumentException>(() => Decode(CodestreamBytes.Case("rgb-8").File, request)).ParamName
        );
    }

    [Theory]
    [InlineData(61, 0)]
    [InlineData(0, 47)]
    [InlineData(-8, -8)]
    public void A_region_outside_the_picture_is_refused(int x, int y) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Decode(CodestreamBytes.Case("rgb-8").File, new DecodeRequest { Region = new RectI(x, y, 8, 8) })
        );

    [Fact]
    public void A_file_has_one_frame() =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Decode(CodestreamBytes.Case("rgb-8").File, new DecodeRequest { Frame = 1 })
        );

    [Theory]
    [InlineData("0000000c6a5020200d0a870a", true)]
    [InlineData("ff4fff5100290000", true)]
    [InlineData("ff4fff52", false)]
    [InlineData("0000000c6a502020", false)]
    [InlineData("0000000c4a584c200d0a870a", false)]
    [InlineData("", false)]
    public void The_signature_box_and_the_first_two_markers_are_known(string header, bool known)
    {
        byte[] bytes = Convert.FromHexString(header);

        Assert.Equal(known, Codec.Sniff(bytes));
        Assert.Equal(
            known ? "jpeg2000"
                : bytes.Length < 12 ? null
                : "jxl",
            KnownSignatures.Match(bytes)
        );
    }

    [Theory]
    [InlineData("rgb-8")]
    [InlineData("jp2-rgb")]
    [InlineData("ht-rgb-8")]
    public void The_built_in_registry_opens_every_kind_of_file(string id)
    {
        using IByteSource source = ByteSource.FromMemory(CodestreamBytes.Case(id).File);

        Assert.Equal("jpeg2000", CodecRegistry.CreateDefault().Detect(source)?.Id);
        using PixelBuffer picture = CodecRegistry.CreateDefault().DecodeToBuffer(source, cancellationToken: Ct);
        Assert.Equal((61, 47, PixelFormat.Rgb8), (picture.Width, picture.Height, picture.Format));
    }

    // A picture of tiles of its full width and tileHeight rows, with 8-bit components of the steps "Dx,Dy ..." whose
    // packets hold nothing: every sample is 128. The origin is below 256.
    private static byte[] Sampled(RectI image, int tileHeight, int levels, string steps)
    {
        byte[][] sampling = [.. steps.Split(' ').Select(step => step.Split(',').Select(byte.Parse).ToArray())];
        int tiles = (image.Bottom + tileHeight - 1) / tileHeight;
        byte[] precisions = [.. Enumerable.Repeat((byte)8, sampling.Length)];
        byte[] file = CodestreamBytes.Join([
            CodestreamBytes.Size(image.Right, image.Bottom, image.Right, tileHeight, precisions),
            CodestreamBytes.Coding(levels),
            CodestreamBytes.Quantization(levels, 8),
            .. Enumerable
                .Range(0, tiles)
                .Select(tile => CodestreamBytes.TilePart(tile, 0, 1, [], new byte[sampling.Length * (levels + 1)])),
            CodestreamBytes.End,
        ]);
        (file[19], file[23]) = ((byte)image.X, (byte)image.Y); // XOsiz, YOsiz
        for (int i = 0; i < sampling.Length; i++)
            sampling[i].CopyTo(file, 43 + 3 * i); // XRsiz, YRsiz
        return file;
    }

    internal static (ImageInfo Info, Recorder Sink) Decode(byte[] file, DecodeRequest? request = null)
    {
        var sink = new Recorder();
        return (Codec.Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink, Ct), sink);
    }

    // The samples as a PAM file stores them: big-endian.
    private static string HashAsStored(PixelBuffer picture)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < picture.Height; y++)
        {
            ushort[] row = MemoryMarshal.Cast<byte, ushort>(picture.GetRow(0, y))[..(picture.Width * 4)].ToArray();
            BinaryPrimitives.ReverseEndianness(row, row);
            hash.AppendData(MemoryMarshal.AsBytes<ushort>(row));
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // Keeps the header and the rows, and holds the codec to the sink's contract: one Begin, then every row once, in order.
    internal sealed class Recorder : IPixelSink
    {
        internal ImageHeader? Header { get; private set; }

        internal byte[] Pixels { get; private set; } = [];

        internal int Rows { get; private set; }

        private int RowBytes => Header!.Extent.Width * Header.Format.BytesPerPixel(0);

        public void Begin(ImageHeader header)
        {
            Assert.Null(Header);
            Header = header;
            Pixels = new byte[RowBytes * header.Extent.Height];
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal((0, Rows), (plane, y));
            for (int i = 0; i < rowCount; i++)
                rows.Slice(i * stride, RowBytes).CopyTo(Pixels.AsSpan((y + i) * RowBytes));
            Rows += rowCount;
        }

        internal byte[] Cut(RectI region)
        {
            int pixelBytes = Header!.Format.BytesPerPixel(0);
            return
            [
                .. Enumerable
                    .Range(region.Y, region.Height)
                    .SelectMany(y => Pixels.AsSpan(y * RowBytes + region.X * pixelBytes, region.Width * pixelBytes).ToArray()),
            ];
        }
    }
}
