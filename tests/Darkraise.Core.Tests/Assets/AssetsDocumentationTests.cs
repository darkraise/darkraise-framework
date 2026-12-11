using System.Runtime.CompilerServices;
using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using static Darkraise.Tests.Models.GltfTestFiles;

namespace Darkraise.Tests.Assets;

public sealed class AssetsDocumentationTests : IDisposable
{
    private readonly AssetFolder _folder = new();
    private readonly AssetFolder _output = new();

    public void Dispose()
    {
        _folder.Dispose();
        _output.Dispose();
    }

    [Theory]
    [InlineData("## Cataloguing a folder", "catalog")]
    [InlineData("## Opening a catalogue again", "reopen")]
    [InlineData("## Thumbnails", "thumbnails")]
    [InlineData("## Exporting images", "images")]
    [InlineData("## Cutting a sprite sheet", "slices")]
    [InlineData("## Exporting a model", "model")]
    [InlineData("## Unity projects", "unity")]
    public void ReadmeSample_IsTheRunnableMethod(string heading, string marker)
    {
        string root = Path.GetDirectoryName(ThisFile())!;
        while (!File.Exists(Path.Combine(root, "Darkraise Framework.slnx")))
            root = Path.GetDirectoryName(root)!;
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise", "Assets", "README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == heading);
        Assert.True(section >= 0, $"the README has no '{heading}' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(ThisFile());
        int start = Array.FindIndex(source, line => line.Trim() == $"// README:{marker}");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public async Task ReadmeCatalogSample()
    {
        string root = _folder.Root;
        string indexPath = _output.PathOf("assets.index");
        _folder.WritePng("small.png", 4, 4, (_, _) => (0, 0, 0, 255));
        _folder.WritePng("sprites/large.png", 16, 8, (_, _) => (0, 0, 0, 255));
        _folder.WriteText("notes.txt", "not an asset");

        // README:catalog
        var options = new AssetCatalogOptions { IndexPath = indexPath };
        using AssetCatalog catalog = await AssetCatalog.ScanAsync(root, options);
        IReadOnlyList<AssetEntry> largest = catalog.Query(
            new AssetQuery
            {
                Kinds = [AssetKind.Image],
                Sort = AssetSort.Dimensions,
                Descending = true,
            }
        );
        // README:end

        Assert.Equal(["sprites/large.png", "small.png"], largest.Select(entry => entry.RelativePath));
        Assert.Equal((16, 8), (largest[0].Width, largest[0].Height));
        Assert.Equal(AssetKind.Other, catalog.Entries.Single(entry => entry.RelativePath == "notes.txt").Kind);
        Assert.True(File.Exists(indexPath));
    }

    [Fact]
    public async Task ReadmeReopenSample()
    {
        string root = _folder.Root;
        var options = new AssetCatalogOptions { IndexPath = _output.PathOf("assets.index") };
        _folder.WritePng("a.png", 2, 2, (_, _) => (0, 0, 0, 255));
        using (await AssetCatalog.ScanAsync(root, options)) { }
        _folder.WritePng("b.png", 2, 2, (_, _) => (0, 0, 0, 255));
        IReadOnlyList<AssetEntry>? shown = null;
        using var refreshed = new SemaphoreSlim(0);
        void Show(IReadOnlyList<AssetEntry> entries)
        {
            shown = entries;
            refreshed.Release();
        }

        // README:reopen
        using AssetCatalog catalog = await AssetCatalog.OpenAsync(root, options);
        Show(catalog.Entries);
        catalog.Changed += (_, _) => Show(catalog.Entries);
        await catalog.RefreshAsync();
        catalog.StartWatching();
        // README:end

        Assert.True(await refreshed.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(await refreshed.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(["a.png", "b.png"], shown!.Select(entry => entry.RelativePath));
    }

    [Fact]
    public async Task ReadmeThumbnailsSample()
    {
        AssetEntry entry = _folder.WritePng("wide.png", 256, 128, (_, _) => (10, 20, 30, 255));
        string cacheDirectory = _output.PathOf("thumbnails");
        CancellationToken cancellationToken = CancellationToken.None;

        // README:thumbnails
        var thumbnails = new ThumbnailService(
            [new ImagePreviewProvider(CodecRegistry.CreateDefault()), new ModelPreviewProvider()],
            new ThumbnailServiceOptions { CacheDirectory = cacheDirectory }
        );
        ThumbnailResult result = await thumbnails.GetThumbnailAsync(entry, 128, ThumbnailPriority.Visible, cancellationToken);
        using PixelBuffer? pixels = result.Pixels;
        string? reason = result.FailureReason;
        // README:end

        Assert.Null(reason);
        Assert.Equal((128, 64), (pixels!.Width, pixels.Height));
        Assert.Equal(AssetPreview.Format, pixels.Format);
        Assert.NotEmpty(Directory.EnumerateFiles(cacheDirectory, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ReadmeImagesSample()
    {
        AssetEntry sheet = _folder.WritePng("hero.png", 4, 4, (_, _) => (0, 0, 0, 255));
        AssetEntry broken = _folder.Write("broken.png", [0x89, 0x50, 0x4E, 0x47], AssetKind.Image);
        IReadOnlyList<AssetEntry> images = [sheet, broken];
        string output = _output.Root;

        // README:images
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        ImageExport.WritePng(codecs, sheet.Path, 0, Path.Combine(output, "hero-copy.png"));
        ImageBatchResult batch = await ImageExport.ExportBatchAsync(codecs, images, Path.Combine(output, "batch"));
        // README:end

        Assert.True(File.Exists(Path.Combine(output, "hero-copy.png")));
        Assert.Equal(1, batch.Written);
        Assert.Equal(broken.Path, Assert.Single(batch.Skipped).Path);
        Assert.True(File.Exists(Path.Combine(output, "batch", "hero.png")));
    }

    [Fact]
    public void ReadmeSlicesSample()
    {
        AssetEntry sheet = _folder.WritePng("hero.png", 32, 16, (x, _) => (0, 0, 0, x < 16 ? (byte)255 : (byte)0));
        string output = _output.Root;
        CodecRegistry codecs = CodecRegistry.CreateDefault();

        // README:slices
        IReadOnlyList<RectI> cuts = SpriteSlicing.ByCellSize(32, 16, new SpriteGrid(16, 16));
        string[] targets = [.. cuts.Select((_, i) => Path.Combine(output, SpriteSlicing.SliceFileName("hero", i, cuts.Count)))];
        ImageExport.WriteSlices(codecs, sheet.Path, 0, cuts, targets);
        // README:end

        Assert.Equal([new RectI(0, 0, 16, 16), new RectI(16, 0, 16, 16)], cuts);
        Assert.Equal(["hero_0.png", "hero_1.png"], targets.Select(Path.GetFileName));
        Assert.All(targets, target => Assert.True(File.Exists(target)));
    }

    [Fact]
    public void ReadmeModelSample()
    {
        string modelPath = _folder.WriteFile("triangle.gltf", Triangle(material: false));
        string output = _output.Root;

        // README:model
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(modelPath);
        IReadOnlyList<EmbeddedTexture> textures = ModelExport.EmbeddedTextures(model, "triangle");
        int extracted = ModelExport.WriteTextures(model, textures, Path.Combine(output, "textures"));
        GlbWriteResult glb = ModelExport.WriteGlb(model, Path.Combine(output, "triangle.glb"));
        // README:end

        Assert.Equal(0, extracted);
        Assert.Empty(glb.Notes);
        Assert.Single(ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(output, "triangle.glb")).Meshes);
    }

    [Fact]
    public async Task ReadmeUnitySample()
    {
        const string guid = "0123456789abcdef0123456789abcdef";
        _folder.WriteText("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.0.0f1\n");
        _folder.WritePng("Assets/hero.png", 32, 16, (_, _) => (0, 0, 0, 255));
        _folder.WriteText("Assets/hero.png.meta", SpriteMeta(guid));
        string modelPath = _folder.WriteFile("Assets/triangle.gltf", Triangle(material: true));
        _folder.WriteText(
            "Assets/triangle.gltf.meta",
            "fileFormatVersion: 2\nguid: cc000000000000000000000000000001\nModelImporter:\n  materials:\n"
                + "    materialImportMode: 0\n"
        );
        using AssetCatalog catalog = await AssetCatalog.ScanAsync(
            _folder.Root,
            new AssetCatalogOptions { IndexPath = _output.PathOf("assets.index") }
        );
        ModelReaderRegistry readers = ModelReaderRegistry.CreateDefault();

        // README:unity
        AssetEntry texture = catalog.FindByGuid(guid) ?? throw new FileNotFoundException(guid);
        UnitySpriteSheet? sprites = UnitySprites.Read(texture.Path, texture.Width, texture.Height);
        Model model = UnityMaterials.Apply(readers.ReadFile(modelPath), modelPath, catalog);
        // README:end

        Assert.Equal([""], catalog.UnityProjects);
        Assert.Equal(["hero_0", "hero_1"], sprites!.Sprites.Select(sprite => sprite.Name));
        Assert.Equal(UnityMaterials.DefaultMaterialSource, Assert.Single(model.Materials).Source);
    }

    private static byte[] Triangle(bool material) =>
        OnePrimitive(
            Floats(0, 0, 0, 1, 0, 0, 0, 1, 0),
            (
                material
                    ? """
                    "materials": [ { "name": "crate" } ],
                    "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 }, "material": 0 } ] } ],
                    """
                    : """
                    "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ],
                    """
            )
                + """
                "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ],
                "bufferViews": [ { "buffer": 0, "byteLength": 36 } ]
                """
        );

    private static string SpriteMeta(string guid) =>
        $"fileFormatVersion: 2\nguid: {guid}\nTextureImporter:\n"
        + "  serializedVersion: 13\n"
        + "  spriteMode: 2\n"
        + "  textureType: 8\n"
        + "  spriteSheet:\n"
        + "    serializedVersion: 2\n"
        + "    sprites:\n"
        + Sprite("hero_0", 0)
        + Sprite("hero_1", 16)
        + "    outline: []\n";

    private static string Sprite(string name, int x) =>
        "    - serializedVersion: 2\n"
        + $"      name: {name}\n"
        + "      rect:\n"
        + "        serializedVersion: 2\n"
        + $"        x: {x}\n"
        + "        y: 0\n"
        + "        width: 16\n"
        + "        height: 16\n"
        + "      alignment: 0\n"
        + "      pivot: {x: 0.5, y: 0.5}\n"
        + "      border: {x: 0, y: 0, z: 0, w: 0}\n";

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
