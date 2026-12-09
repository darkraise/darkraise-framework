using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Tests.Assets;

public sealed class ImageExportTests : IDisposable
{
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void WritePng_WritesTheSourcePixelsWithStraightAlpha()
    {
        AssetEntry entry = _folder.WritePng(
            "a.png",
            3,
            2,
            (x, y) => ((byte)(x * 80), (byte)(y * 90), 7, (byte)(x == 1 ? 3 : 255))
        );
        string target = _folder.PathOf("out/a.png");

        ImageExport.WritePng(Codecs, entry.Path, 0, target);

        Assert.Equal<byte>(Pixels(entry.Path), Pixels(target));
        Assert.Equal<byte>([80, 0, 7, 3], Pixels(target)[4..8]);
    }

    [Fact]
    public void WritePng_KeepsASixteenBitSourceAtSixteenBits()
    {
        using var buffer = PixelBuffer.Allocate(2, 1, PixelFormat.Rgba16);
        byte[] samples = [0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xFF, 0xFF, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x80, 0x01];
        samples.CopyTo(buffer.GetRow(0, 0));
        using var stream = new MemoryStream();
        Codecs.Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        string source = _folder.WriteFile("deep.png", stream.ToArray());
        string target = _folder.PathOf("deep-out.png");

        ImageExport.WritePng(Codecs, source, 0, target);

        using IByteSource written = ByteSource.FromFile(target);
        Assert.Equal(16, Codecs.Identify(written).BitsPerSample);
        Assert.Equal<byte>(Pixels(source, PixelFormat.Rgba16), Pixels(target, PixelFormat.Rgba16));
    }

    [Fact]
    public void WritePng_WritesTheFrameAskedFor()
    {
        string source = WriteGif("walk.gif", [(255, 0, 0), (0, 255, 0), (0, 0, 255)]);
        string target = _folder.PathOf("frame.png");

        ImageExport.WritePng(Codecs, source, 1, target);

        Assert.Equal<byte>([0, 255, 0, 255], Pixels(target)[..4]);
    }

    [Fact]
    public void WritePng_LeavesNoFileWhenTheSourceCannotBeDecoded()
    {
        string source = _folder.WriteFile("broken.png", [0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        string target = _folder.PathOf("broken-out.png");

        Assert.ThrowsAny<Exception>(() => ImageExport.WritePng(Codecs, source, 0, target));
        Assert.Empty(Directory.GetFiles(_folder.Root, "broken-out*"));
    }

    [Fact]
    public void WriteSlices_WritesEachCutAsItsOwnPng()
    {
        AssetEntry entry = _folder.WritePng("sheet.png", 4, 2, (x, y) => ((byte)x, (byte)y, 9, 255));
        string[] targets = [_folder.PathOf("s/sheet_0.png"), _folder.PathOf("s/sheet_1.png")];

        ImageExport.WriteSlices(Codecs, entry.Path, 0, [new RectI(0, 0, 2, 2), new RectI(3, 1, 1, 1)], targets);

        Assert.Equal<byte>([0, 0, 9, 255, 1, 0, 9, 255, 0, 1, 9, 255, 1, 1, 9, 255], Pixels(targets[0]));
        Assert.Equal<byte>([3, 1, 9, 255], Pixels(targets[1]));
    }

    [Fact]
    public void BatchTargets_KeepTheFoldersBelowTheProject_AndTellApartNamesThatWouldMeet()
    {
        AssetEntry[] entries = [Entry("hero/walk.png"), Entry("hero/idle.jpg"), Entry("ui/icon.png"), Entry("ui/icon.gif")];

        IReadOnlyList<string> targets = ImageExport.BatchTargets(entries, @"D:\out");

        Assert.Equal<string>(
            [
                Path.Combine(@"D:\out", "hero", "walk.png"),
                Path.Combine(@"D:\out", "hero", "idle.png"),
                Path.Combine(@"D:\out", "ui", "icon.png.png"),
                Path.Combine(@"D:\out", "ui", "icon.gif.png"),
            ],
            targets
        );
    }

    [Fact]
    public async Task ExportBatchAsync_WritesEveryImage_SkipsWhatCannotBeDecoded_AndReportsProgress()
    {
        AssetEntry first = _folder.WritePng("hero/walk.png", 2, 2, (_, _) => (1, 2, 3, 255));
        AssetEntry broken = _folder.Write("hero/broken.png", [1, 2, 3], AssetKind.Image);
        AssetEntry animated = Animated("fx/spark.gif", [(255, 0, 0), (0, 255, 0)]);
        string output = _folder.PathOf("export");
        var progress = new List<int>();

        ImageBatchResult result = await ImageExport.ExportBatchAsync(
            Codecs,
            [first, broken, animated],
            output,
            new Progress(progress)
        );

        Assert.Equal(2, result.Written);
        Assert.False(result.Cancelled);
        Assert.Equal(broken.Path, Assert.Single(result.Skipped).Path);
        Assert.Equal<byte>(Pixels(first.Path), Pixels(Path.Combine(output, "hero", "walk.png")));
        Assert.Equal<byte>([255, 0, 0, 255], Pixels(Path.Combine(output, "fx", "spark.png"))[..4]);
        Assert.False(File.Exists(Path.Combine(output, "hero", "broken.png")));
        Assert.Equal<int>([1, 2, 3], progress);
    }

    [Fact]
    public async Task ExportBatchAsync_StopsBeforeTheNextFile_WhenCancelled()
    {
        AssetEntry[] entries =
        [
            _folder.WritePng("a.png", 1, 1, (_, _) => (1, 1, 1, 255)),
            _folder.WritePng("b.png", 1, 1, (_, _) => (2, 2, 2, 255)),
        ];
        string output = _folder.PathOf("export");
        using var cancel = new CancellationTokenSource();

        ImageBatchResult result = await ImageExport.ExportBatchAsync(
            Codecs,
            entries,
            output,
            new Progress(done =>
            {
                if (done == 1)
                    cancel.Cancel();
            }),
            cancel.Token
        );

        Assert.True(result.Cancelled);
        Assert.Equal(1, result.Written);
        Assert.True(File.Exists(Path.Combine(output, "a.png")));
        Assert.False(File.Exists(Path.Combine(output, "b.png")));
    }

    private static AssetEntry Entry(string relativePath) =>
        new(Path.Combine(@"D:\project", relativePath.Replace('/', '\\')), relativePath, AssetKind.Image, 1, default);

    private AssetEntry Animated(string name, (byte R, byte G, byte B)[] colours)
    {
        string path = WriteGif(name, colours);
        return new AssetEntry(path, name, AssetKind.Image, new FileInfo(path).Length, default);
    }

    private string WriteGif(string name, (byte R, byte G, byte B)[] colours)
    {
        var frames = new List<PixelBuffer>();
        try
        {
            foreach ((byte r, byte g, byte b) in colours)
            {
                var frame = PixelBuffer.Allocate(2, 2, PixelFormat.Rgba8);
                for (int y = 0; y < 2; y++)
                {
                    Span<byte> row = frame.GetRow(0, y);
                    for (int x = 0; x < 2; x++)
                        (row[x * 4], row[(x * 4) + 1], row[(x * 4) + 2], row[(x * 4) + 3]) = (r, g, b, 255);
                }

                frames.Add(frame);
            }

            using var stream = new MemoryStream();
            Codecs.Encode(
                "gif",
                [.. frames.Select(frame => new EncodeFrame(frame, TimeSpan.FromMilliseconds(100)))],
                stream,
                new EncoderOptions()
            );
            return _folder.WriteFile(name, stream.ToArray());
        }
        finally
        {
            foreach (PixelBuffer frame in frames)
                frame.Dispose();
        }
    }

    private static byte[] Pixels(string path) => Pixels(path, PixelFormat.Rgba8);

    private static byte[] Pixels(string path, PixelFormat format)
    {
        using IByteSource source = ByteSource.FromFile(path);
        using PixelBuffer buffer = Codecs.DecodeToBuffer(source, target: format);
        int rowBytes = buffer.Width * (format == PixelFormat.Rgba16 ? 8 : 4);
        var pixels = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(pixels.AsSpan(y * rowBytes));
        return pixels;
    }

    private sealed class Progress(Action<int> report) : IProgress<int>
    {
        public Progress(List<int> seen)
            : this(seen.Add) { }

        public void Report(int value) => report(value);
    }
}
