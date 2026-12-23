using System.Security.Cryptography;
using System.Text;
using Darkraise.Assets;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

public sealed class ThumbnailCacheTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly CountingPreviewProvider _provider = new();
    private readonly string _cache;

    public ThumbnailCacheTests() => _cache = _folder.PathOf(".thumbnails");

    public void Dispose() => _folder.Dispose();

    // A new service each time stands for the app starting again over the same cache folder.
    private ThumbnailService Service(Action<ThumbnailServiceOptions>? configure = null)
    {
        var options = new ThumbnailServiceOptions { CacheDirectory = _cache };
        configure?.Invoke(options);
        return new ThumbnailService([_provider], options);
    }

    private static async Task<Thumbnail> RenderAsync(ThumbnailService service, AssetEntry entry, int maxDimension)
    {
        ThumbnailResult result = await service.GetThumbnailAsync(entry, maxDimension).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.Success, result.FailureReason);
        using PixelBuffer pixels = result.Pixels!;
        var bytes = new List<byte>();
        for (int y = 0; y < pixels.Height; y++)
            bytes.AddRange(pixels.GetRow(0, y));
        return new Thumbnail(pixels.Width, pixels.Height, Convert.ToHexString([.. bytes]));
    }

    private string[] CacheFiles() => Directory.Exists(_cache) ? Directory.GetFiles(_cache, "*", SearchOption.AllDirectories) : [];

    // Noise does not compress, so every cached thumbnail of one size takes about the same room.
    private AssetEntry WriteNoise(string name, int seed)
    {
        var random = new Random(seed);
        return _folder.WritePng(
            name,
            16,
            16,
            (_, _) => ((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), 255)
        );
    }

    [Fact]
    public async Task GetThumbnailAsync_EntriesCachedByAnEarlierService_DecodeNoSourceFile_AndComeBackTheSame()
    {
        AssetEntry[] entries =
        [
            _folder.WritePng("opaque.png", 8, 4, (x, y) => ((byte)(x * 30), (byte)(y * 60), 200, 255)),
            _folder.WritePng("translucent.png", 3, 5, (x, y) => ((byte)(x * 100), 50, (byte)(y * 50), (byte)(x * 127))),
            _folder.WritePng("downscaled.png", 40, 20, (x, y) => ((byte)(x * 6), (byte)(y * 12), 0, (byte)(255 - x))),
        ];
        ThumbnailService scanning = Service();
        var first = new List<Thumbnail>();
        foreach (AssetEntry entry in entries)
            first.Add(await RenderAsync(scanning, entry, 16));
        int decodedByTheScan = _provider.Renders;

        ThumbnailService reopened = Service();
        var second = new List<Thumbnail>();
        foreach (AssetEntry entry in entries)
            second.Add(await RenderAsync(reopened, entry, 16));

        Assert.Equal(3, decodedByTheScan);
        Assert.Equal(3, _provider.Renders);
        Assert.Equal(first, second);
        Assert.Equal((16, 8), (second[2].Width, second[2].Height));
    }

    [Theory]
    [InlineData("nothing", 1)]
    [InlineData("length", 2)]
    [InlineData("modification time", 2)]
    [InlineData("path", 2)]
    [InlineData("requested size", 2)]
    public async Task GetThumbnailAsync_CachedThumbnail_AnswersOnlyTheSamePathLengthTimeAndSize(
        string changed,
        int expectedRenders
    )
    {
        AssetEntry entry = _folder.WritePng("a.png", 8, 8, (x, y) => ((byte)(x * 30), (byte)(y * 30), 0, 255));
        await RenderAsync(Service(), entry, 4);
        AssetEntry again = changed switch
        {
            "length" => entry with { Length = entry.Length + 1 },
            "modification time" => entry with { LastWriteTimeUtc = entry.LastWriteTimeUtc.AddTicks(1) },
            "path" => entry with { Path = _folder.WriteFile("copy.png", File.ReadAllBytes(entry.Path)) },
            _ => entry,
        };

        await RenderAsync(Service(), again, changed == "requested size" ? 2 : 4);

        Assert.Equal(expectedRenders, _provider.Renders);
    }

    // The file name an earlier version gave a thumbnail: the first 16 bytes of the hash of these four, in two parts.
    [Fact]
    public async Task GetThumbnailAsync_ThumbnailOfAnEarlierDrawing_IsDrawnAgain()
    {
        AssetEntry entry = _folder.WritePng("a.png", 8, 8, (x, y) => ((byte)(x * 30), (byte)(y * 30), 0, 255));
        await RenderAsync(Service(), entry, 4);
        string key = $"4|{entry.Length}|{entry.LastWriteTimeUtc.Ticks}|{entry.Path}";
        string name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
        string earlier = Path.Combine(_cache, name[..2], name[2..] + ".drt");
        Directory.CreateDirectory(Path.GetDirectoryName(earlier)!);
        File.Move(Assert.Single(CacheFiles()), earlier);

        await RenderAsync(Service(), entry, 4);

        Assert.Equal(2, _provider.Renders);
    }

    [Fact]
    public async Task GetThumbnailAsync_CachePastItsSizeLimit_EvictsTheLeastRecentlyUsedFirst()
    {
        AssetEntry used = WriteNoise("used.png", 1);
        AssetEntry oldest = WriteNoise("oldest.png", 2);
        AssetEntry old = WriteNoise("old.png", 3);
        foreach (AssetEntry entry in (AssetEntry[])[used, oldest, old])
        {
            await RenderAsync(Service(), entry, 16);
            // The files age in the order written, and the one used again below starts as the oldest of all.
            string written = CacheFiles().MaxBy(File.GetLastWriteTimeUtc)!;
            File.SetLastWriteTimeUtc(
                written,
                DateTime.UtcNow.AddHours(
                    entry == used ? -3
                    : entry == oldest ? -2
                    : -1
                )
            );
        }

        long limit = 6 * CacheFiles().Max(file => new FileInfo(file).Length);
        ThumbnailService service = Service(options => options.CacheSizeLimit = limit);
        await RenderAsync(service, used, 16);
        int rendersBeforeFilling = _provider.Renders;
        int files = CacheFiles().Length;
        bool evicted = false;
        for (int i = 0; i < 20 && !evicted; i++)
        {
            await RenderAsync(service, WriteNoise($"new-{i}.png", 10 + i), 16);
            evicted = CacheFiles().Length <= files;
            files = CacheFiles().Length;
        }

        Assert.True(evicted);
        Assert.Equal(3, rendersBeforeFilling);
        Assert.True(CacheFiles().Sum(file => new FileInfo(file).Length) <= limit);
        int renders = _provider.Renders;
        await RenderAsync(service, used, 16);
        Assert.Equal(renders, _provider.Renders);
        await RenderAsync(service, oldest, 16);
        Assert.Equal(renders + 1, _provider.Renders);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("garbage")]
    [InlineData("truncated")]
    [InlineData("a larger thumbnail")]
    public async Task GetThumbnailAsync_DamagedCacheFile_IsRenderedAgain_AndReplaced(string damage)
    {
        AssetEntry entry = _folder.WritePng("a.png", 8, 8, (x, y) => ((byte)(x * 30), (byte)(y * 30), 90, 255));
        Thumbnail expected = await RenderAsync(Service(), entry, 4);
        string file = Assert.Single(CacheFiles());
        byte[] bytes = File.ReadAllBytes(file);
        if (damage == "a larger thumbnail")
        {
            await RenderAsync(Service(), entry, 8);
            bytes = File.ReadAllBytes(CacheFiles().Single(other => other != file));
        }

        File.WriteAllBytes(
            file,
            damage switch
            {
                "empty" => [],
                "garbage" => [.. Enumerable.Repeat((byte)0xAB, 64)],
                "truncated" => bytes[..(bytes.Length / 2)],
                _ => bytes,
            }
        );
        int renders = _provider.Renders;

        Thumbnail rendered = await RenderAsync(Service(), entry, 4);
        Thumbnail cached = await RenderAsync(Service(), entry, 4);

        Assert.Equal(expected, rendered);
        Assert.Equal(expected, cached);
        Assert.Equal(renders + 1, _provider.Renders);
    }

    [Fact]
    public async Task GetThumbnailAsync_CacheFolderThatCannotBeWritten_StillRenders()
    {
        AssetEntry entry = _folder.WritePng("a.png", 8, 8, (_, _) => (1, 2, 3, 255));
        string notAFolder = _folder.WriteFile("occupied", 1);
        ThumbnailService service = Service(options => options.CacheDirectory = notAFolder);

        Thumbnail first = await RenderAsync(service, entry, 4);
        Thumbnail second = await RenderAsync(service, entry, 4);

        Assert.Equal(first, second);
        Assert.Equal(2, _provider.Renders);
    }

    [Theory]
    [InlineData(8, 1)]
    [InlineData(9, 2)]
    public async Task GetThumbnailAsync_SizeAboveMaxCachedDimension_IsNotCached(int maxDimension, int expectedRenders)
    {
        AssetEntry entry = _folder.WritePng("a.png", 32, 32, (_, _) => (1, 2, 3, 255));
        ThumbnailService service = Service(options => options.MaxCachedDimension = 8);

        await RenderAsync(service, entry, maxDimension);
        await RenderAsync(service, entry, maxDimension);

        Assert.Equal(expectedRenders, _provider.Renders);
        Assert.Equal(expectedRenders == 1 ? 1 : 0, CacheFiles().Length);
    }

    [Fact]
    public void UserCacheDirectory_IsAThumbnailsFolderOfTheApplication_InTheUsersProfile()
    {
        string directory = ThumbnailServiceOptions.UserCacheDirectory("my-app");

        Assert.True(Path.IsPathFullyQualified(directory));
        Assert.EndsWith(Path.Combine("my-app", "thumbnails"), directory);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    public void UserCacheDirectory_NameThatIsNotOneFolderName_Throws(string applicationName)
    {
        Assert.ThrowsAny<ArgumentException>(() => ThumbnailServiceOptions.UserCacheDirectory(applicationName));
    }

    [Fact]
    public async Task AddAssets_Configured_RegistersAServiceWithThoseOptions()
    {
        var container = new ServiceContainer();
        container.AddAssets(options => options.CacheDirectory = _cache);
        AssetEntry entry = _folder.WritePng("a.png", 2, 2, (_, _) => (1, 2, 3, 255));

        await RenderAsync(container.GetRequiredService<ThumbnailService>(), entry, 2);

        Assert.Single(CacheFiles());
    }

    private sealed record Thumbnail(int Width, int Height, string Pixels);

    private sealed class CountingPreviewProvider : IAssetPreviewProvider
    {
        private readonly ImagePreviewProvider _images = new(CodecRegistry.CreateDefault());
        private int _renders;

        public int Renders => Volatile.Read(ref _renders);

        public bool CanPreview(AssetEntry entry) => _images.CanPreview(entry);

        public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _renders);
            return _images.CreatePreview(entry, maxDimension, cancellationToken);
        }
    }
}
