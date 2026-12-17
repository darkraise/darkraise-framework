using System.Numerics;
using System.Text;
using Darkraise.Assets;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models;

namespace Darkraise.AotTests.Modules;

internal static class AssetsChecks
{
    private const string HeroGuid = "0123456789abcdef0123456789abcdef";
    private const string CrateGuid = "aa000000000000000000000000000001";

    private const string TriangleObj = "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Assets", "AssetCatalog classifies a folder by content and OpenAsync lists it from its index", Catalog));
        checks.Add(
            new("Assets", "ThumbnailService renders a model and a later service serves it from the disk cache", Thumbnails)
        );
        checks.Add(new("Assets", "UnitySprites reads a sheet's sprites and UnityMaterials remaps a material by GUID", Unity));
    }

    private static void Catalog(CheckContext context)
    {
        string root = context.CreateTempDirectory();
        string index = Path.Combine(context.CreateTempDirectory(), "assets.index");
        context.WriteFile(root, "sprite.dat", Png(4, 2));
        context.WriteFile(root, "mesh.obj", Encoding.ASCII.GetBytes(TriangleObj));
        context.WriteFile(root, "tone.bin", Wav());
        context.WriteFile(root, "notes.txt", "not an asset"u8);
        context.WriteFile(root, "bin/skipped.png", Png(1, 1));
        var options = new AssetCatalogOptions { IndexPath = index };

        string scanned;
        using (AssetCatalog catalog = AssetCatalog.ScanAsync(root, options).GetAwaiter().GetResult())
        {
            scanned = Describe(catalog.Entries);
            context.Require(
                scanned == "mesh.obj Model 0x0; notes.txt Other 0x0; sprite.dat Image 4x2; tone.bin Audio 0x0",
                $"the scan listed {scanned}"
            );
            IReadOnlyList<AssetEntry> images = catalog.Query(new AssetQuery { Kinds = [AssetKind.Image] });
            context.Require(images.Count == 1 && images[0].RelativePath == "sprite.dat", $"{images.Count} images");
        }

        using AssetCatalog reopened = AssetCatalog.OpenAsync(root, options).GetAwaiter().GetResult();
        string listed = Describe(reopened.Entries);
        context.Require(listed == scanned, $"the index listed {listed}");
    }

    private static void Thumbnails(CheckContext context)
    {
        string cache = context.CreateTempDirectory();
        string path = context.WriteFile(context.CreateTempDirectory(), "mesh.obj", Encoding.ASCII.GetBytes(TriangleObj));
        var entry = new AssetEntry(
            path,
            "mesh.obj",
            AssetKind.Model,
            TriangleObj.Length,
            new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc)
        );

        byte[] rendered = Thumbnail(context, new ModelPreviewProvider(), entry, cache);
        context.Require(rendered.AsSpan().IndexOfAnyExcept((byte)0) >= 0, "the model's thumbnail is blank");

        // A provider with no model reader fails on any file it is asked to render: only the cache can answer.
        byte[] cached = Thumbnail(context, new ModelPreviewProvider(new ModelReaderRegistry([])), entry, cache);
        context.Require(rendered.AsSpan().SequenceEqual(cached), "the cached thumbnail differs from the rendered one");
    }

    private static byte[] Thumbnail(CheckContext context, ModelPreviewProvider provider, AssetEntry entry, string cache)
    {
        var service = new ThumbnailService(
            [provider],
            new ThumbnailServiceOptions { CacheDirectory = cache, MaxConcurrency = 1 }
        );
        ThumbnailResult result = service.GetThumbnailAsync(entry, 16).GetAwaiter().GetResult();
        context.Require(result.Success, $"no thumbnail: {result.FailureReason}");
        using PixelBuffer pixels = result.Pixels!;
        context.Require(pixels is { Width: 16, Height: 16 }, $"the thumbnail is {pixels.Width}x{pixels.Height}");
        var bytes = new List<byte>();
        for (int y = 0; y < pixels.Height; y++)
            bytes.AddRange(pixels.GetRow(0, y));
        return [.. bytes];
    }

    private static void Unity(CheckContext context)
    {
        string root = context.CreateTempDirectory();
        context.WriteFile(root, "ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 6000.0.0f1\n"u8);
        context.WriteFile(root, "Assets/hero.png", Png(4, 2));
        Write(
            context,
            root,
            "Assets/hero.png.meta",
            $"fileFormatVersion: 2\nguid: {HeroGuid}\nTextureImporter:\n  serializedVersion: 13\n  spriteMode: 2\n"
                + "  textureType: 8\n  spriteSheet:\n    serializedVersion: 2\n    sprites:\n"
                + "    - serializedVersion: 2\n      name: hero_0\n      rect:\n        serializedVersion: 2\n"
                + "        x: 0\n        y: 0\n        width: 2\n        height: 1\n      alignment: 0\n"
                + "      pivot: {x: 0.5, y: 0.5}\n      border: {x: 0, y: 0, z: 0, w: 0}\n      outline: []\n"
        );
        Write(
            context,
            root,
            "Assets/Models/box.fbx.meta",
            "fileFormatVersion: 2\nguid: cc000000000000000000000000000001\nModelImporter:\n  serializedVersion: 24600\n"
                + "  externalObjects:\n  - first:\n      type: UnityEngine:Material\n      assembly: UnityEngine.CoreModule\n"
                + $"      name: crate\n    second: {{fileID: 2100000, guid: {CrateGuid}, type: 2}}\n"
                + "  materials:\n    materialImportMode: 2\n    materialName: 0\n    materialSearch: 1\n    materialLocation: 1\n"
        );
        Write(
            context,
            root,
            "Assets/Materials/crate.mat.meta",
            $"fileFormatVersion: 2\nguid: {CrateGuid}\nNativeFormatImporter:\n  mainObjectFileID: 2100000\n"
        );
        Write(
            context,
            root,
            "Assets/Materials/crate.mat",
            "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!21 &2100000\nMaterial:\n  serializedVersion: 8\n"
                + "  m_Name: crate\n  m_SavedProperties:\n    serializedVersion: 3\n"
                + "    m_Colors:\n    - _Color: {r: 1, g: 0, b: 0, a: 0.75}\n"
        );

        using AssetCatalog catalog = AssetCatalog.ScanAsync(root).GetAwaiter().GetResult();
        context.Require(catalog.UnityProjects is [""], $"{catalog.UnityProjects.Count} Unity projects");
        AssetEntry? hero = catalog.FindByGuid(HeroGuid.ToUpperInvariant());
        context.Require(hero is { RelativePath: "Assets/hero.png" }, "the texture's GUID was not found");
        UnitySpriteSheet? sheet = UnitySprites.Read(hero!.Path, hero.Width, hero.Height);
        context.Require(sheet is { Mode: UnitySpriteMode.Multiple, Error: null, Sprites.Count: 1 }, "the sheet was not read");
        UnitySprite sprite = sheet!.Sprites[0];
        context.Require(
            sprite.Name == "hero_0" && sprite.Bounds == new RectI(0, 1, 2, 1),
            $"the sprite is {sprite.Name} at {sprite.Bounds}"
        );

        var model = new Model { Materials = [new ModelMaterial { Name = "crate" }] };
        Model applied = UnityMaterials.Apply(model, Path.Combine(root, "Assets", "Models", "box.fbx"), catalog);
        ModelMaterial crate = applied.Materials[0];
        context.Require(crate.Source == "Assets/Materials/crate.mat", $"the material came from {crate.Source}");
        context.Require(crate.BaseColorFactor == new Vector4(1, 0, 0, 0.75f), $"the base colour is {crate.BaseColorFactor}");
        context.Require(applied.Report.Notes.Count == 0, $"{applied.Report.Notes.Count} load notes");
    }

    private static string Describe(IReadOnlyList<AssetEntry> entries) =>
        string.Join("; ", entries.Select(e => $"{e.RelativePath} {e.Kind} {e.Width}x{e.Height}"));

    private static void Write(CheckContext context, string root, string relativePath, string text) =>
        context.WriteFile(root, relativePath, Encoding.UTF8.GetBytes(text));

    private static byte[] Png(int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
            buffer.GetRow(0, y).Fill(255);
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(buffer)], stream, new EncoderOptions());
        return stream.ToArray();
    }

    // 16-bit mono PCM at 8,000 Hz: four samples.
    private static byte[] Wav()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + 8);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(8000);
            writer.Write(16000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(8);
            writer.Write([0, 0, 0, 64, 0, 0, 0, 192]);
        }

        return stream.ToArray();
    }
}
