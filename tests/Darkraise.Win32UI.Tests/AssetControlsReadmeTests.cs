namespace Darkraise.Win32UI.Tests;

using System.Text;
using Darkraise.Assets;
using Darkraise.Audio;
using Darkraise.DependencyInjection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class AssetControlsReadmeTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-asset-controls-readme-");

    public AssetControlsReadmeTests() => ThemeManager.Initialize();

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string root = Scenes.ScenesProjectTests.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise.Win32UI", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Asset controls");
        Assert.True(section >= 0, "the README has no 'Asset controls' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == "// README:asset-controls");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public async Task ReadmeAssetControlsSample()
    {
        IReadOnlyList<AssetEntry> entries =
        [
            Write("solid.png", Png(), AssetKind.Image),
            Write(
                "icon.svg",
                Encoding.UTF8.GetBytes(
                    """<svg xmlns="http://www.w3.org/2000/svg" width="8" height="8"><rect width="8" height="8" fill="red"/></svg>"""
                ),
                AssetKind.Image
            ),
        ];

        // README:asset-controls
        var services = new ServiceContainer();
        services.AddAssets(options =>
        {
            options.SvgRasterizer = Direct2DSvgRasterizer.TryCreate();
            options.AudioDecoders = AudioDecoderRegistry.CreateDefault().WithWindowsAudio();
        });
        ThumbnailService thumbnails = services.GetRequiredService<ThumbnailService>();

        ThumbnailGrid grid = View.ThumbnailGrid()
            .ItemCount(entries.Count)
            .ItemLabel(index => Path.GetFileName(entries[index].Path))
            .ThumbnailLoader(
                (index, size, cancellationToken) => thumbnails.GetThumbnailAsync(entries[index], size, cancellationToken)
            )
            .Build();
        // README:end

        Assert.Equal(2, grid.ItemCount);
        Assert.Equal("icon.svg", grid.ItemLabel!(1));
        for (int index = 0; index < entries.Count; index++)
        {
            ThumbnailResult result = await grid.ThumbnailLoader!(index, 64, TestContext.Current.CancellationToken);
            using var pixels = result.Pixels;
            Assert.True(result.Success, result.FailureReason);
        }
    }

    private static byte[] Png()
    {
        using var pixels = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        for (int y = 0; y < 4; y++)
            pixels.GetRow(0, y).Fill(255);
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(pixels)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    private AssetEntry Write(string name, byte[] bytes, AssetKind kind)
    {
        string path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, bytes);
        return new AssetEntry(path, name, kind, bytes.Length, File.GetLastWriteTimeUtc(path));
    }

    // Deterministic CI builds map [CallerFilePath] to a '/_/' root that does not exist, so the path is the repository's.
    private static string ThisFile() =>
        Path.Combine(
            Scenes.ScenesProjectTests.RepositoryRoot(),
            "tests",
            "Darkraise.Win32UI.Tests",
            "AssetControlsReadmeTests.cs"
        );
}
