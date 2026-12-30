using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Ico;
using Darkraise.Imaging.Tests.Codecs.Pnm;
using Darkraise.Imaging.Tests.Codecs.Qoi;
using Darkraise.Imaging.Tests.Codecs.Tga;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Architecture;

public sealed class CodecDocumentationTests
{
    private const BindingFlags PublicDeclared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Assembly Core = typeof(ImagingException).Assembly;

    [Fact]
    public void EveryPublicMember_IsDocumented()
    {
        string xmlPath = Path.ChangeExtension(Core.Location, ".xml");
        var documented = XDocument
            .Load(xmlPath)
            .Descendants("member")
            .Where(member => member.Element("summary") is not null || member.Element("inheritdoc") is not null)
            .Select(member => (string)member.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
        string[] ids = [.. Core.GetExportedTypes().Where(InModule).SelectMany(DocIds)];
        Assert.Contains("T:Darkraise.Imaging.Codecs.CodecRegistry", ids);

        string[] missing = [.. ids.Where(id => !documented.Contains(id)).Order(StringComparer.Ordinal)];

        Assert.True(missing.Length == 0, $"{missing.Length} undocumented:\n{string.Join("\n", missing)}");
    }

    [Theory]
    [InlineData("## Codecs", "codecs")]
    [InlineData("## JPEG", "jpeg")]
    [InlineData("## JPEG XL", "jpeg-xl")]
    [InlineData("## PNG", "png")]
    [InlineData("## GIF", "gif")]
    [InlineData("## DDS", "dds")]
    [InlineData("## WebP", "webp")]
    [InlineData("## BMP", "bmp")]
    [InlineData("## ICO and CUR", "ico")]
    [InlineData("## TGA", "tga")]
    [InlineData("## PNM", "pnm")]
    [InlineData("## QOI", "qoi")]
    [InlineData("## Camera raw", "raw")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string marker)
    {
        string[] readme = File.ReadAllLines(Path.Combine(RepositoryRoot(), "src", "Darkraise", "Imaging", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        Assert.True(start >= 0, $"this file has no README:{marker} sample");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeCodecsSample()
    {
        byte[] bytes = PngFixture.Encode(5, 4, 8, 6, false, PngFixture.Samples(5, 4, 8, 6));
        // README:codecs
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer buffer = registry.DecodeToBuffer(ByteSource.FromMemory(bytes), target: PixelFormat.Rgba8);

        using var stream = new MemoryStream();
        registry.Encode("png", [new EncodeFrame(buffer)], stream, new PngEncoderOptions());

        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(stream.ToArray()), target: PixelFormat.Rgba8);
        // README:end

        Assert.Equal(PixelFormat.Rgba8, decoded.Format);
        Assert.Equal((buffer.Width, buffer.Height), (decoded.Width, decoded.Height));
        for (int y = 0; y < buffer.Height; y++)
            Assert.True(
                buffer.GetRow(0, y)[..(buffer.Width * 4)].SequenceEqual(decoded.GetRow(0, y)[..(decoded.Width * 4)]),
                $"row {y} differs"
            );
    }

    [Fact]
    public void ReadmeRawSample()
    {
        byte[] dng = DngTestFile.BuildWithPreview((_, _) => { });
        // README:raw
        var decoder = new RawDecoder();
        using IByteSource source = ByteSource.FromMemory(dng);
        using var pixels = new BufferSink();
        RawCameraColor color = decoder.DecodeCameraSpace(source, DecodeLimits.Default, pixels);
        using PixelBuffer linear = pixels.TakeBuffer();

        using var stored = new BufferSink();
        bool hasPreview = decoder.DecodePreview(source, DecodeLimits.Default, new SizeI(512, 512), stored);
        // README:end

        Assert.Equal((DngTestFile.Width, DngTestFile.Height, PixelFormat.Bgra16), (linear.Width, linear.Height, linear.Format));
        Assert.All(color.PreMul[..3], gain => Assert.True(gain > 0));
        Assert.True(hasPreview);
        using PixelBuffer preview = stored.TakeBuffer();
        Assert.Equal(PixelFormat.Rgb8, preview.Format);
    }

    [Theory]
    [InlineData("jbrd-icc", true)]
    [InlineData("synth-vardct-groups", false)]
    public void ReadmeJpegXlSample(string name, bool isRecompressedJpeg)
    {
        var (corpus, row) = JxlCorpus.Find(name);
        byte[] jxl = corpus.Read(row, "input.jxl").Data!;
        // README:jpeg-xl
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(jxl);
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(source, new DecodeRequest(), sink);
        using PixelBuffer image = sink.TakeBuffer();

        var codec = new JpegXlCodec();
        JpegXlInfo details = codec.ReadInfo(source, DecodeLimits.Default, CancellationToken.None);
        using var jpeg = new MemoryStream();
        bool rebuilt =
            details.HasJpegReconstruction && codec.TryReconstructJpeg(source, jpeg, DecodeLimits.Default, CancellationToken.None);

        using var lossless = new MemoryStream();
        var options = new JpegXlEncoderOptions
        {
            Lossless = true,
            Effort = 3,
            Metadata = new ImageMetadata(info.IccProfile, info.Exif, info.Xmp),
        };
        registry.Encode("jxl", [new EncodeFrame(image)], lossless, options);

        using var smaller = new MemoryStream();
        using IByteSource original = ByteSource.FromMemory(jpeg.ToArray());
        bool recompressed =
            rebuilt && codec.TryRecompressJpeg(original, smaller, null, DecodeLimits.Default, CancellationToken.None);
        // README:end

        Assert.Equal("jxl", info.FormatId);
        Assert.Equal((info.Width, info.Height), (image.Width, image.Height));
        Assert.True(info.IccProfile is not null || !isRecompressedJpeg);
        Assert.Equal(isRecompressedJpeg, rebuilt);
        Assert.Equal(isRecompressedJpeg ? corpus.Read(row, "reconstructed.jpg").Data! : [], jpeg.ToArray());
        using IByteSource again = ByteSource.FromMemory(lossless.ToArray());
        Assert.Equal(info.IccProfile, codec.Identify(again, DecodeLimits.Default, CancellationToken.None).IccProfile);
        using PixelBuffer same = registry.DecodeToBuffer(again);
        Assert.Equal(image.Format, same.Format);
        for (int y = 0; y < image.Height; y++)
            Assert.True(image.GetRow(0, y).SequenceEqual(same.GetRow(0, y)), $"row {y} differs");
        Assert.Equal(isRecompressedJpeg, recompressed);
        Assert.True(recompressed ? smaller.Length < jpeg.Length : smaller.Length == 0, $"{smaller.Length} bytes");
    }

    [Fact]
    public void ReadmeJpegSample()
    {
        byte[] jpeg = GradientJpeg(320, 240);
        // README:jpeg
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var sink = new BufferSink();
        var request = new DecodeRequest { TargetSize = new SizeI(40, 30) };
        ImageInfo info = registry.Decode(ByteSource.FromMemory(jpeg), request, sink);
        using PixelBuffer preview = sink.TakeBuffer();
        string[] notes = [.. info.Warnings.Select(warning => $"{warning.Code}: {warning.Message}")];

        using var stream = new MemoryStream();
        var options = new JpegEncoderOptions { Quality = 85, Progressive = true };
        registry.Encode("jpeg", [new EncodeFrame(preview)], stream, options);
        // README:end

        Assert.Equal((320, 240), (info.Width, info.Height));
        Assert.Equal((40, 30), (preview.Width, preview.Height));
        Assert.Empty(notes);
        byte[] encoded = stream.ToArray();
        Assert.True(encoded.AsSpan().IndexOf([(byte)0xFF, (byte)0xC2]) > 0, "the encode is not progressive");
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(encoded));
        Assert.Equal((40, 30), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void ReadmePngSample()
    {
        byte[] apng = ThreeFrameApng();
        // README:png
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(apng), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var stream = new MemoryStream();
        var options = new PngEncoderOptions { LoopCount = info.Animation?.LoopCount ?? 0 };
        EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
        registry.Encode("png", firstTwo, stream, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        ImageInfo written = registry.Identify(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(2, written.FrameCount);
        Assert.Equal(new[] { delays[0], delays[1] }, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    [Fact]
    public void ReadmeGifSample()
    {
        byte[] gif = ThreeFrameGif();
        // README:gif
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(gif), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var stream = new MemoryStream();
        var options = new GifEncoderOptions
        {
            Quantizer = PaletteQuantizer.Wu,
            Dither = PaletteDither.Ordered,
            LoopCount = info.Animation?.LoopCount ?? 1,
        };
        EncodeFrame[] firstTwo = [new(frames[0], delays[0]), new(frames[1], delays[1])];
        registry.Encode("gif", firstTwo, stream, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        ImageInfo written = registry.Identify(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(2, written.FrameCount);
        Assert.Equal(new[] { delays[0], delays[1] }, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    [Fact]
    public void ReadmeDdsSample()
    {
        byte[] dds = Darkraise.Imaging.Tests.Codecs.Dds.DdsFixture.Dx10(
            61,
            2,
            2,
            Darkraise.Imaging.Tests.Codecs.Dds.DdsFixture.FramesFilled(
                Enumerable.Range(0, 6).SelectMany(_ => new[] { (2, 2), (1, 1) })
            ),
            misc: 4,
            mips: 2
        );
        // README:dds
        using IByteSource source = ByteSource.FromMemory(dds);
        DdsTextureInfo texture = DdsCodec.Describe(source, DecodeLimits.Default, CancellationToken.None);
        int frame = texture.Find(item: 0, face: 2, mip: 1, slice: 0)?.Frame ?? 0;
        using PixelBuffer face = CodecRegistry.CreateDefault().DecodeToBuffer(source, frame);
        // README:end

        Assert.Equal(5, frame);
        Assert.Equal((1, 1), (face.Width, face.Height));
        Assert.Equal(5, face.GetRow(0, 0)[0]);
    }

    [Fact]
    public void ReadmeWebPSample()
    {
        byte[] webp = ThreeFrameWebP();
        // README:webp
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(ByteSource.FromMemory(webp), new DecodeRequest(), frames);
        IReadOnlyList<TimeSpan> delays = info.Animation?.FrameDelays ?? [TimeSpan.Zero];

        using var still = new MemoryStream();
        registry.Encode("webp", [new EncodeFrame(frames[0])], still, new WebPEncoderOptions { Lossless = true });

        using var animation = new MemoryStream();
        var options = new WebPEncoderOptions { Quality = 80, LoopCount = info.Animation?.LoopCount ?? 0 };
        EncodeFrame[] all = [.. delays.Select((delay, i) => new EncodeFrame(frames[i], delay))];
        registry.Encode("webp", all, animation, options);
        // README:end

        Assert.Equal(3, info.FrameCount);
        using PixelBuffer decodedStill = registry.DecodeToBuffer(
            ByteSource.FromMemory(still.ToArray()),
            target: PixelFormat.Rgba8
        );
        for (int y = 0; y < decodedStill.Height; y++)
            Assert.True(
                decodedStill.GetRow(0, y).SequenceEqual(frames[0].GetRow(0, y)),
                $"row {y} of the lossless still differs"
            );
        ImageInfo written = registry.Identify(ByteSource.FromMemory(animation.ToArray()));
        Assert.Equal(3, written.FrameCount);
        Assert.Equal(delays, written.Animation!.FrameDelays);
        Assert.Equal(2, written.Animation.LoopCount);
    }

    [Fact]
    public void ReadmeBmpSample()
    {
        // A 6x4 file at 24 bits that ends one row early.
        byte[] rows = BmpFixture.Rows(6, 4, 24, (x, y) => (uint)(((x % 3) * 0x40) | (y << 12)));
        byte[] bmp = BmpFixture.Build(40, 6, 4, 24, 0, rows)[..^20];
        // README:bmp
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(ByteSource.FromMemory(bmp), new DecodeRequest(), sink);
        using PixelBuffer image = sink.TakeBuffer();
        string[] notes = [.. info.Warnings.Select(warning => $"{warning.Code}: {warning.Message}")];

        using var stream = new MemoryStream();
        var options = new BmpEncoderOptions
        {
            Depth = BmpDepth.Indexed8,
            Rle = true,
            Metadata = new ImageMetadata(IccProfile: info.IccProfile),
        };
        registry.Encode("bmp", [new EncodeFrame(image)], stream, options);
        // README:end

        Assert.Equal((6, 4, PixelFormat.Bgra8), (image.Width, image.Height, image.Format));
        Assert.StartsWith("bmp.truncated: ", Assert.Single(notes));
        Assert.Null(info.IccProfile);
        byte[] encoded = stream.ToArray();
        Assert.Equal((8, 1), (encoded[28], encoded[30]));
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(encoded));
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 6; x++)
            Assert.True(
                decoded.GetRow(0, y).Slice(x * 4, 3).SequenceEqual(image.GetRow(0, y).Slice(x * 4, 3)),
                $"pixel ({x},{y}) differs"
            );
    }

    [Fact]
    public void ReadmeIcoSample()
    {
        byte[] cursor = IcoFiles.Cursor(IcoFiles.Bitmap(16, 16, 32).At(3, 4), IcoFiles.Bitmap(32, 32, 32).At(7, 9));
        // README:ico
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(cursor);
        IconDirectory directory = IconDirectory.Read(source, DecodeLimits.Default, CancellationToken.None);
        using var frames = new FrameBuffers();
        ImageInfo info = registry.DecodeFrames(source, new DecodeRequest(), frames);

        // The directory is in file order and the frames are best first: Frame maps an entry to its frame.
        var hotspots = new PointI[directory.Entries.Count(entry => entry.Frame >= 0)];
        foreach (IconEntry entry in directory.Entries.Where(entry => entry.Frame >= 0))
            hotspots[entry.Frame] = entry.Hotspot;

        using var stream = new MemoryStream();
        EncodeFrame[] all = [.. hotspots.Select((_, frame) => new EncodeFrame(frames[frame]))];
        registry.Encode("cur", all, stream, new CurEncoderOptions { Hotspots = hotspots });
        // README:end

        Assert.True(directory.IsCursor);
        Assert.Equal(2, info.FrameCount);
        Assert.Equal((32, 32), (frames[0].Width, frames[0].Height));
        Assert.Equal((16, 16), (frames[1].Width, frames[1].Height));
        using IByteSource written = ByteSource.FromMemory(stream.ToArray());
        IconDirectory rewritten = IconDirectory.Read(written, DecodeLimits.Default, CancellationToken.None);
        Assert.True(rewritten.IsCursor);
        Assert.Equal(
            [(32, new PointI(7, 9), 0), (16, new PointI(3, 4), 1)],
            rewritten.Entries.Select(entry => (entry.Width, entry.Hotspot, entry.Frame))
        );
    }

    [Fact]
    public void ReadmeTgaSample()
    {
        // 3x2 at 24 bits, stored from the top left.
        byte[] tga = TgaFiles.Build(2, 3, 2, 24, [1, 2, 3, 1, 2, 3, 7, 8, 9, 20, 30, 40, 50, 60, 70, 80, 90, 100]);
        // README:tga
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer image = registry.DecodeToBuffer(ByteSource.FromMemory(tga), extensionHint: ".tga");

        using var stream = new MemoryStream();
        var options = new TgaEncoderOptions { Kind = TgaKind.TrueColor32, Rle = true };
        registry.Encode("tga", [new EncodeFrame(image)], stream, options);
        // README:end

        Assert.Equal((3, 2, PixelFormat.Bgra8), (image.Width, image.Height, image.Format));
        Assert.True(image.GetRow(0, 0)[..12].SequenceEqual<byte>([1, 2, 3, 255, 1, 2, 3, 255, 7, 8, 9, 255]));
        byte[] encoded = stream.ToArray();
        Assert.Equal((10, 32), (encoded[2], encoded[16]));
        Assert.Null(registry.Detect(ByteSource.FromMemory(encoded)));
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(encoded), extensionHint: ".tga");
        for (int y = 0; y < 2; y++)
            Assert.True(decoded.GetRow(0, y)[..12].SequenceEqual(image.GetRow(0, y)[..12]), $"row {y} differs");
    }

    [Fact]
    public void ReadmePnmSample()
    {
        byte[] pgm = PnmFiles.File("P5\n2 2\n65535\n", PnmFiles.Wide(0, 1000, 40000, 65535));
        byte[] pfm = PnmFiles.Pfm(colour: true, 1, 2, "-1.0", bigEndian: false, 0.25f, 0.5f, 0.75f, 1.5f, 2.5f, 3.5f);
        // README:pnm
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer gray = registry.DecodeToBuffer(ByteSource.FromMemory(pgm));
        using PixelBuffer linear = registry.DecodeToBuffer(ByteSource.FromMemory(pfm));
        float topRed = MemoryMarshal.Read<float>(linear.GetRow(0, 0));

        using PixelBuffer colour = registry.DecodeToBuffer(ByteSource.FromMemory(pgm), target: PixelFormat.Rgb8);
        using var stream = new MemoryStream();
        var options = new PnmEncoderOptions { Format = PnmFormat.Ppm, Plain = true };
        registry.Encode("pnm", [new EncodeFrame(colour)], stream, options);
        // README:end

        Assert.Equal(PixelFormat.Gray16, gray.Format);
        Assert.Equal([0, 1000], MemoryMarshal.Cast<byte, ushort>(gray.GetRow(0, 0))[..2].ToArray());
        Assert.Equal(new PixelFormat(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb), linear.Format);
        Assert.Equal(1.5f, topRed);
        string text = System.Text.Encoding.ASCII.GetString(stream.ToArray());
        Assert.StartsWith("P3\n2 2\n255\n0 0 0 ", text);
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(stream.ToArray()));
        Assert.Equal(PixelFormat.Rgb8, decoded.Format);
        for (int y = 0; y < 2; y++)
            Assert.True(decoded.GetRow(0, y)[..6].SequenceEqual(colour.GetRow(0, y)[..6]), $"row {y} differs");
    }

    [Fact]
    public void ReadmeQoiSample()
    {
        byte[] qoi = QoiFiles.File(3, 1, 4, [.. QoiFiles.Rgba(10, 20, 30, 40), .. QoiFiles.Run(2)]);
        // README:qoi
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using PixelBuffer image = registry.DecodeToBuffer(ByteSource.FromMemory(qoi));

        using var stream = new MemoryStream();
        registry.Encode("qoi", [new EncodeFrame(image)], stream, new QoiEncoderOptions { LinearColorspace = true });
        // README:end

        Assert.Equal((3, 1, PixelFormat.Rgba8), (image.Width, image.Height, image.Format));
        byte[] encoded = stream.ToArray();
        Assert.Equal(1, encoded[13]);
        using PixelBuffer decoded = registry.DecodeToBuffer(ByteSource.FromMemory(encoded));
        Assert.True(decoded.GetRow(0, 0)[..12].SequenceEqual(image.GetRow(0, 0)[..12]));
        Assert.True(image.GetRow(0, 0)[..12].SequenceEqual<byte>([10, 20, 30, 40, 10, 20, 30, 40, 10, 20, 30, 40]));
    }

    private static byte[] ThreeFrameWebP()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i + 40));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("webp", frames, output, new WebPEncoderOptions { Lossless = true, LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    private static byte[] ThreeFrameGif()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i + 40));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("gif", frames, output, new GifEncoderOptions { LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    private static byte[] ThreeFrameApng()
    {
        EncodeFrame[] frames = new EncodeFrame[3];
        for (int i = 0; i < 3; i++)
        {
            var buffer = PixelBuffer.Allocate(6, 4, PixelFormat.Rgba8);
            buffer.GetRow(0, 0).Fill(255);
            buffer.GetRow(0, i + 1).Fill((byte)(60 * i));
            frames[i] = new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100 * (i + 1)));
        }
        using var output = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", frames, output, new PngEncoderOptions { LoopCount = 2 });
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
        return output.ToArray();
    }

    // The README's frame sink: one BufferSink per frame, whose buffer the indexer takes on first use.
    private sealed class FrameBuffers : IFrameSink, IDisposable
    {
        private readonly List<BufferSink> _sinks = [];
        private readonly Dictionary<int, PixelBuffer> _taken = [];

        public PixelBuffer this[int index] =>
            _taken.TryGetValue(index, out PixelBuffer? buffer) ? buffer : _taken[index] = _sinks[index].TakeBuffer();

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            var sink = new BufferSink();
            _sinks.Add(sink);
            return sink;
        }

        public void Dispose()
        {
            foreach (PixelBuffer buffer in _taken.Values)
                buffer.Dispose();
            foreach (BufferSink sink in _sinks)
                sink.Dispose();
        }
    }

    private static byte[] GradientJpeg(int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
                (row[x * 3], row[(x * 3) + 1], row[(x * 3) + 2]) = ((byte)x, (byte)y, (byte)(x + y));
        }
        using var output = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(buffer)], output, new JpegEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }

    private static bool InModule(Type type) =>
        type.Namespace is "Darkraise.IO" or "Darkraise.Imaging.Pixels" or "Darkraise.Imaging.Codecs"
        || type.Namespace?.StartsWith("Darkraise.Imaging.Codecs.", StringComparison.Ordinal) == true;

    // Compiler-synthesised record members (Equals, GetHashCode, Deconstruct, operators, <Clone>$) carry no source to
    // document and are left out; property and event accessors are documented through their property or event.
    internal static IEnumerable<string> DocIds(Type type)
    {
        string typeId = TypeName(type);
        yield return "T:" + typeId;
        if (type.IsSubclassOf(typeof(Delegate)))
            yield break;
        var accessors = new HashSet<MethodInfo>();
        foreach (PropertyInfo property in type.GetProperties(PublicDeclared))
        {
            accessors.UnionWith(property.GetAccessors(nonPublic: true));
            if (!Synthesised(property))
                yield return $"P:{typeId}.{property.Name}{Parameters(property.GetIndexParameters())}";
        }
        foreach (EventInfo @event in type.GetEvents(PublicDeclared))
        {
            accessors.UnionWith([@event.AddMethod!, @event.RemoveMethod!]);
            yield return $"E:{typeId}.{@event.Name}";
        }
        foreach (FieldInfo field in type.GetFields(PublicDeclared))
            if (!field.IsSpecialName)
                yield return $"F:{typeId}.{field.Name}";
        foreach (
            ConstructorInfo constructor in type.GetConstructors(
                BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance
            )
        )
            if (!Synthesised(constructor))
                yield return $"M:{typeId}.#ctor{Parameters(constructor.GetParameters())}";
        foreach (MethodInfo method in type.GetMethods(PublicDeclared))
        {
            if (accessors.Contains(method) || Synthesised(method))
                continue;
            string arity = method.IsGenericMethodDefinition ? $"``{method.GetGenericArguments().Length}" : "";
            string conversion = method.Name is "op_Implicit" or "op_Explicit" ? "~" + TypeRef(method.ReturnType) : "";
            yield return $"M:{typeId}.{method.Name}{arity}{Parameters(method.GetParameters())}{conversion}";
        }
    }

    private static bool Synthesised(MemberInfo member) => member.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);

    private static string Parameters(ParameterInfo[] parameters) =>
        parameters.Length == 0 ? "" : $"({string.Join(",", parameters.Select(parameter => TypeRef(parameter.ParameterType)))})";

    private static string TypeName(Type type) => (type.FullName ?? type.Name).Replace('+', '.');

    private static string TypeRef(Type type)
    {
        if (type.IsByRef)
            return TypeRef(type.GetElementType()!) + "@";
        if (type.IsPointer)
            return TypeRef(type.GetElementType()!) + "*";
        if (type.IsArray)
            return TypeRef(type.GetElementType()!)
                + (type.GetArrayRank() == 1 ? "[]" : $"[{string.Join(",", Enumerable.Repeat("0:", type.GetArrayRank()))}]");
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is null ? "`" : "``") + type.GenericParameterPosition;
        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string name = TypeName(definition);
            name = name[..name.IndexOf('`', StringComparison.Ordinal)];
            return $"{name}{{{string.Join(",", type.GetGenericArguments().Select(TypeRef))}}}";
        }
        return TypeName(type);
    }

    // Not [CallerFilePath]: a CI build (ContinuousIntegrationBuild) maps source paths to "/_/".
    private static string ThisFile() =>
        Path.Combine(RepositoryRoot(), "tests", "Darkraise.Tests", "Imaging", "Architecture", "CodecDocumentationTests.cs");

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir.FullName;
    }
}
