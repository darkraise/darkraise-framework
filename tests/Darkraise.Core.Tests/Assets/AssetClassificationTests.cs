using System.Text;
using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class AssetClassificationTests : IDisposable
{
    private readonly AssetFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("a.png", AssetKind.Image)]
    [InlineData("a.JPG", AssetKind.Image)]
    [InlineData("a.jpeg", AssetKind.Image)]
    [InlineData("a.gif", AssetKind.Image)]
    [InlineData("a.bmp", AssetKind.Image)]
    [InlineData("a.dds", AssetKind.Image)]
    [InlineData("a.tif", AssetKind.Image)]
    [InlineData("a.TIFF", AssetKind.Image)]
    [InlineData("a.jb2", AssetKind.Image)]
    [InlineData("a.jp2", AssetKind.Image)]
    [InlineData("a.J2K", AssetKind.Image)]
    [InlineData("a.svg", AssetKind.Image)]
    [InlineData("a.dng", AssetKind.Image)]
    [InlineData("a.CR3", AssetKind.Image)]
    [InlineData("a.nef", AssetKind.Image)]
    [InlineData("a.raf", AssetKind.Image)]
    [InlineData("a.x3f", AssetKind.Image)]
    [InlineData("a.raw", AssetKind.Other)]
    [InlineData("a.fff", AssetKind.Other)]
    [InlineData("a.gltf", AssetKind.Model)]
    [InlineData("a.GLB", AssetKind.Model)]
    [InlineData("a.obj", AssetKind.Model)]
    [InlineData("a.fbx", AssetKind.Model)]
    [InlineData("a.wav", AssetKind.Audio)]
    [InlineData("a.ogg", AssetKind.Audio)]
    [InlineData("a.Mp3", AssetKind.Audio)]
    [InlineData("a.png.txt", AssetKind.Other)]
    [InlineData("png", AssetKind.Other)]
    [InlineData("a.cs", AssetKind.Other)]
    public async Task ScanAsync_ContentWithoutASignature_ClassifiesByExtension(string name, AssetKind kind)
    {
        _folder.WriteText(name, "no signature in this text");

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(kind, Assert.Single(catalog.Entries).Kind);
    }

    [Theory]
    [InlineData("a.dat", "png", AssetKind.Image)]
    [InlineData("a.dat", "jpeg", AssetKind.Image)]
    [InlineData("a.dat", "gif", AssetKind.Image)]
    [InlineData("a.dat", "bmp", AssetKind.Image)]
    [InlineData("a.dat", "dds", AssetKind.Image)]
    [InlineData("a.dat", "tiff", AssetKind.Image)]
    [InlineData("a.dat", "jbig2", AssetKind.Image)]
    [InlineData("a.dat", "jpeg2000", AssetKind.Image)]
    [InlineData("a.dat", "glb", AssetKind.Model)]
    [InlineData("a.dat", "fbx", AssetKind.Model)]
    [InlineData("a.dat", "wav", AssetKind.Audio)]
    [InlineData("a.dat", "ogg", AssetKind.Audio)]
    [InlineData("a.dat", "mp3", AssetKind.Audio)]
    [InlineData("a.png", "glb", AssetKind.Model)]
    [InlineData("a.wav", "png", AssetKind.Image)]
    [InlineData("a.txt", "riff-other", AssetKind.Other)]
    [InlineData("a.txt", "id3-word", AssetKind.Other)]
    public async Task ScanAsync_ContentWithASignature_ClassifiesByIt(string name, string content, AssetKind kind)
    {
        _folder.WriteFile(name, Sample(content));

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(kind, Assert.Single(catalog.Entries).Kind);
    }

    // A compiled object file is named .obj too.
    [Theory]
    [InlineData("a.obj", "binary", AssetKind.Other)]
    [InlineData("a.gltf", "binary", AssetKind.Other)]
    [InlineData("a.svg", "binary", AssetKind.Other)]
    [InlineData("a.svg", "utf16", AssetKind.Image)]
    [InlineData("a.fbx", "binary", AssetKind.Model)]
    [InlineData("a.png", "binary", AssetKind.Image)]
    public async Task ScanAsync_ExtensionOfATextFormat_CountsOnlyForTextContent(string name, string content, AssetKind kind)
    {
        _folder.WriteFile(name, Sample(content));

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(kind, Assert.Single(catalog.Entries).Kind);
    }

    [Fact]
    public async Task ScanAsync_EmptyCameraRaw_IsAnImageWithoutASize()
    {
        _folder.WriteText("a.cr3", "");

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        AssetEntry entry = Assert.Single(catalog.Entries);
        Assert.Equal((AssetKind.Image, 0, 0), (entry.Kind, entry.Width, entry.Height));
    }

    [Fact]
    public async Task ScanAsync_Image_CarriesItsDimensions()
    {
        _folder.WriteFile("five-by-three.png", AssetFolder.EncodeImage("png", 5, 3));
        _folder.WriteFile("renamed.dat", AssetFolder.EncodeImage("gif", 7, 2));
        _folder.WriteText("notes.txt", "text");
        _folder.WriteText("broken.png", "not a png");
        _folder.WriteFile("empty.png", 0);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(
            [
                ("broken.png", AssetKind.Image, 0, 0),
                ("empty.png", AssetKind.Image, 0, 0),
                ("five-by-three.png", AssetKind.Image, 5, 3),
                ("notes.txt", AssetKind.Other, 0, 0),
                ("renamed.dat", AssetKind.Image, 7, 2),
            ],
            catalog.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );
    }

    // The bitmap signature is two letters, so text can start with it.
    [Fact]
    public async Task ScanAsync_ImageSignatureOnContentThatIsNoImage_FallsBackToTheExtension()
    {
        _folder.WriteText("notes.txt", "BM is short for bitmap");
        _folder.WriteText("broken.bmp", "BM is short for bitmap");

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(
            [("broken.bmp", AssetKind.Image, 0, 0), ("notes.txt", AssetKind.Other, 0, 0)],
            catalog.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );
    }

    // Through the registry a raw file whose first directory is a picture shows that picture, as a NEF or a DNG keeps a
    // small one there; one whose first directory is old-style JPEG, as in a CR2 or an ARW, is refused and keeps the
    // kind of its extension.
    [Fact]
    public async Task ScanAsync_TiffBasedRaw_ShowsItsFirstDirectory_OrFallsBackToTheExtension()
    {
        _folder.WriteFile("a.nef", AssetFolder.Tiff(1, 2, new byte[2 * 3]));
        _folder.WriteFile("b.cr2", AssetFolder.Tiff(6, 6, new byte[2 * 3]));

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(
            [("a.nef", AssetKind.Image, 2, 1), ("b.cr2", AssetKind.Image, 0, 0)],
            catalog.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );
    }

    // The picture of the sensor counts, not the preview a DNG may keep in its first directory, whatever the file is called. A
    // raw file without a decoder, or one that is damaged, is still an image.
    [Fact]
    public async Task ScanAsync_CameraRaw_IsAnImageOfTheSizeOfItsRawPicture()
    {
        byte[] dng = AssetFolder.Dng();
        _folder.WriteFile("a.dng", dng);
        _folder.WriteFile("b.dat", AssetFolder.Dng(preview: (10, 20, 30)));
        // The directory ends at byte 146: the first file lost samples only, the second a part of the directory.
        _folder.WriteFile("c.dng", dng[..200]);
        _folder.WriteFile("d.dng", dng[..100]);
        _folder.WriteFile("e.raf", [.. "FUJIFILMCCD-RAW 0201"u8, .. new byte[100]]);
        // The second entry, ImageWidth, under the number of a tag that nothing reads.
        dng[8 + 2 + 12]--;
        _folder.WriteFile("f.dng", dng);

        AssetCatalog catalog = await AssetCatalog.ScanAsync(_folder.Root);

        Assert.Equal(
            [
                ("a.dng", AssetKind.Image, 64, 48),
                ("b.dat", AssetKind.Image, 64, 48),
                ("c.dng", AssetKind.Image, 64, 48),
                ("d.dng", AssetKind.Image, 0, 0),
                ("e.raf", AssetKind.Image, 0, 0),
                ("f.dng", AssetKind.Image, 0, 0),
            ],
            catalog.Entries.Select(e => (e.RelativePath, e.Kind, e.Width, e.Height))
        );
    }

    private static byte[] Sample(string content) =>
        content switch
        {
            "png" or "jpeg" or "gif" or "tiff" or "jpeg2000" => AssetFolder.EncodeImage(content, 4, 4),
            // A 2 by 2 bitmap of 24 bits a pixel: the file header, the 40-byte info header, two padded rows.
            "bmp" =>
            [
                .. "BM"u8,
                70,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                54,
                0,
                0,
                0,
                40,
                0,
                0,
                0,
                2,
                0,
                0,
                0,
                2,
                0,
                0,
                0,
                1,
                0,
                24,
                0,
                0,
                0,
                0,
                0,
                16,
                0,
                0,
                0,
                .. new byte[16],
                .. new byte[16],
            ],
            "jbig2" => AssetFolder.Jbig2(4, 4, black: false),
            "dds" => [.. "DDS "u8, 124, 0, 0, 0, .. new byte[120]],
            "glb" => [.. "glTF"u8, 2, 0, 0, 0, 20, 0, 0, 0, .. new byte[8]],
            "fbx" => [.. "Kaydara FBX Binary  "u8, 0, 0x1A, 0, 0xE8, 0x1C, 0, 0],
            "wav" => [.. "RIFF"u8, 36, 0, 0, 0, .. "WAVEfmt "u8, .. new byte[24]],
            "ogg" => [.. "OggS"u8, 0, 2, .. new byte[22]],
            "mp3" => [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 10, .. new byte[10]],
            "riff-other" => [.. "RIFF"u8, 36, 0, 0, 0, .. "AVI LIST"u8, .. new byte[24]],
            "id3-word" => Encoding.ASCII.GetBytes("ID3 tags are described in this note"),
            "binary" => [0x64, 0x86, 0x03, 0x00, 0x5B, 0x1C, 0x00, 0x00, 0x10, 0x02, 0x00, 0x00, 0x09, 0x00, 0x00, 0x00],
            "utf16" =>
            [
                .. Encoding.Unicode.GetPreamble(),
                .. Encoding.Unicode.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(content)),
        };
}
